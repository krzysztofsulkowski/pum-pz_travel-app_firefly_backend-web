using System.Net;
using Firefly.Api.Extensions;
using Firefly.Api.Models;
using Firefly.Api.Models.DatabaseModels;
using Firefly.Api.Models.Dto;
using Firefly.Api.Models.Dto.Community;
using Firefly.Api.Models.Dto.Trips;
using Firefly.Api.Services.Auth;
using Firefly.Api.Services.Errors;
using Firefly.Api.Services.Interfaces;
using Firefly.Api.Services.Results;
using Firefly.Api.Services.Trips;
using Microsoft.EntityFrameworkCore;

namespace Firefly.Api.Services;

public class CommunityService(FireflyDbContext context, ICurrentUserService currentUser, ILogger<CommunityService> logger) : ICommunityService
{
    public Task<ServiceResult<PagedResult<PublicProfileDto>>> SearchAsync(CommunitySearchQueryDto query, CancellationToken cancellationToken)
        => Read(async () =>
        {
            var search = query?.Query?.Trim();
            if (!ValidPage(query) || search == null || search.Length is < 2 or > 100)
                return ServiceResult<PagedResult<PublicProfileDto>>.Failure(CommonErrors.BadRequest("Podaj nazwę o długości 2–100 znaków i poprawne stronicowanie."), HttpStatusCode.BadRequest);
            var pattern = search.ToContainsPattern();
            var users = context.Users.AsNoTracking().Where(u => u.IsPublic && u.UserName != null && EF.Functions.ILike(u.UserName, pattern, "\\"));
            var count = await users.CountAsync(cancellationToken);
            var items = await users.OrderBy(u => u.NormalizedUserName).ThenBy(u => u.Id)
                .Skip((query!.Page - 1) * query.PageSize).Take(query.PageSize)
                .Select(u => new PublicProfileDto { Id = u.Id, UserName = u.UserName!, AvatarUrl = u.AvatarUrl })
                .ToListAsync(cancellationToken);
            return ServiceResult<PagedResult<PublicProfileDto>>.Success(new()
            { Items = items, TotalCount = count, Page = query.Page, PageSize = query.PageSize });
        }, cancellationToken);

    public Task<ServiceResult<PublicProfileDto>> GetProfileAsync(Guid userId, CancellationToken cancellationToken)
        => Read(async () =>
        {
            var profile = await context.Users.AsNoTracking().Where(u => u.Id == userId && u.IsPublic)
                .Select(u => new PublicProfileDto { Id = u.Id, UserName = u.UserName ?? string.Empty, AvatarUrl = u.AvatarUrl })
                .FirstOrDefaultAsync(cancellationToken);
            if (profile != null) return ServiceResult<PublicProfileDto>.Success(profile);
            return await ProfileAccess<PublicProfileDto>(userId, cancellationToken)
                ?? ServiceResult<PublicProfileDto>.NotFound(CommonErrors.NotFound("User", userId));
        }, cancellationToken);

    public Task<ServiceResult<PagedResult<TripListItemDto>>> GetTripsAsync(Guid userId, CommunityPageQueryDto query, CancellationToken cancellationToken)
        => Read(async () =>
        {
            if (!ValidPage(query))
                return ServiceResult<PagedResult<TripListItemDto>>.Failure(CommonErrors.BadRequest("Nieprawidłowe stronicowanie."), HttpStatusCode.BadRequest);
            var access = await ProfileAccess<PagedResult<TripListItemDto>>(userId, cancellationToken);
            if (access != null) return access;
            var trips = PublicTrips(userId);
            var count = await trips.CountAsync(cancellationToken);
            var items = await trips.OrderByDescending(t => t.CreatedAt).ThenBy(t => t.Id)
                .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
                .Select(TripProjections.ListItem).ToListAsync(cancellationToken);
            access = await ProfileAccess<PagedResult<TripListItemDto>>(userId, cancellationToken);
            if (access != null) return access;
            return ServiceResult<PagedResult<TripListItemDto>>.Success(new()
            { Items = items, TotalCount = count, Page = query.Page, PageSize = query.PageSize });
        }, cancellationToken);

    public Task<ServiceResult<TripDetailsDto>> GetTripAsync(Guid userId, Guid tripId, CancellationToken cancellationToken)
        => Read(async () =>
        {
            var trip = await PublicTrips(userId).Where(t => t.Id == tripId)
                .Select(TripProjections.Details).FirstOrDefaultAsync(cancellationToken);
            if (trip != null) return ServiceResult<TripDetailsDto>.Success(trip);
            return await ProfileAccess<TripDetailsDto>(userId, cancellationToken)
                ?? ServiceResult<TripDetailsDto>.NotFound(CommonErrors.NotFound("Trip", tripId));
        }, cancellationToken);

    public Task<ServiceResult<PublicTripRouteDto>> GetRouteAsync(Guid userId, Guid tripId, CancellationToken cancellationToken)
        => Read(async () =>
        {
            var route = await PublicTrips(userId).Where(t => t.Id == tripId)
                .Select(t => new PublicTripRouteDto { TripId = t.Id, RouteGeometry = t.RouteGeometry })
                .FirstOrDefaultAsync(cancellationToken);
            if (route != null) return ServiceResult<PublicTripRouteDto>.Success(route);
            return await ProfileAccess<PublicTripRouteDto>(userId, cancellationToken)
                ?? ServiceResult<PublicTripRouteDto>.NotFound(CommonErrors.NotFound("Trip", tripId));
        }, cancellationToken);

    private IQueryable<Trip> PublicTrips(Guid userId) => context.Trips.AsNoTracking()
        .Where(t => t.UserId == userId && t.User.IsPublic);

    private async Task<ServiceResult<T>?> ProfileAccess<T>(Guid userId, CancellationToken cancellationToken)
    {
        var visible = await context.Users.AsNoTracking().Where(u => u.Id == userId)
            .Select(u => (bool?)u.IsPublic).SingleOrDefaultAsync(cancellationToken);
        return visible switch
        {
            true => null,
            false => ServiceResult<T>.Failure(new ServiceError("Community.ProfilePrivate", "Profil jest prywatny."), HttpStatusCode.Forbidden),
            null => ServiceResult<T>.NotFound(CommonErrors.NotFound("User", userId))
        };
    }

    private static bool ValidPage(CommunityPageQueryDto? query) => query != null &&
        query.Page is >= 1 and <= 1000000 && query.PageSize is >= 1 and <= 100;

    private async Task<ServiceResult<T>> Read<T>(Func<Task<ServiceResult<T>>> action, CancellationToken cancellationToken)
    {
        try
        {
            if (!currentUser.IsAuthenticated || currentUser.UserId == Guid.Empty)
                return ServiceResult<T>.Failure(CommonErrors.Unauthorized(), HttpStatusCode.Unauthorized);
            cancellationToken.ThrowIfCancellationRequested();
            return await action();
        }
        catch (UnauthorizedAccessException)
        {
            return ServiceResult<T>.Failure(CommonErrors.Unauthorized(), HttpStatusCode.Unauthorized);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
        catch (Exception ex)
        {
            logger.LogError(ex, "Błąd podczas odczytu danych społeczności.");
            return ServiceResult<T>.Failure(CommonErrors.DataProcessingError("Błąd pobierania danych społeczności."), HttpStatusCode.InternalServerError);
        }
    }
}
