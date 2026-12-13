using Firefly.Api.Models.DatabaseModels;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Firefly.Api.Models;

public class FireflyDbContext : IdentityDbContext<
    ApplicationUser,
    IdentityRole<Guid>,
    Guid,
    IdentityUserClaim<Guid>,
    ApplicationUserRole,
    IdentityUserLogin<Guid>,
    IdentityRoleClaim<Guid>,
    IdentityUserToken<Guid>>
{
    public FireflyDbContext(DbContextOptions<FireflyDbContext> options) : base(options)
    {
    }

    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();
    public DbSet<TransportMode> TransportModes => Set<TransportMode>();
    public DbSet<Trip> Trips => Set<Trip>();
    public DbSet<TripStop> TripStops => Set<TripStop>();
    public DbSet<TripCountry> TripCountries => Set<TripCountry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.HasPostgresExtension("pg_trgm");

        modelBuilder.Entity<ApplicationUser>(b =>
        {
            b.Property(u => u.IsPublic).HasDefaultValue(true);

            b.HasMany(u => u.UserRoles)
                .WithOne(ur => ur.User)
                .HasForeignKey(ur => ur.UserId)
                .IsRequired();

            b.HasIndex(u => u.UserName)
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");

            b.HasIndex(u => u.Email)
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");
        });

        modelBuilder.Entity<IdentityRole<Guid>>(b =>
        {
            b.HasMany<ApplicationUserRole>()
                .WithOne(ur => ur.Role)
                .HasForeignKey(ur => ur.RoleId)
                .IsRequired();
        });

        modelBuilder.Entity<RefreshToken>(b =>
        {
            b.HasKey(r => r.Id);
            b.Property(r => r.Token).HasMaxLength(64).IsRequired();

            b.HasIndex(r => r.Token).IsUnique();
            b.HasIndex(r => new { r.UserId, r.IsRevoked });
            b.HasIndex(r => r.ExpiryDate);

            b.HasOne(r => r.User)
                .WithMany()
                .HasForeignKey(r => r.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TransportMode>(b =>
        {
            b.HasKey(t => t.Id);
            b.Property(t => t.Code).HasMaxLength(32).IsRequired();
            b.Property(t => t.Name).HasMaxLength(64).IsRequired();
            b.HasIndex(t => t.Code).IsUnique();
            b.HasIndex(t => t.SortOrder);
        });

        modelBuilder.Entity<Trip>(b =>
        {
            b.HasKey(t => t.Id);
            b.Property(t => t.Title).HasMaxLength(150).IsRequired();
            b.Property(t => t.Description).HasMaxLength(2000);

            b.HasIndex(t => new { t.UserId, t.CreatedAt });
            b.HasIndex(t => new { t.UserId, t.StartDate });
            b.HasIndex(t => t.Title)
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");

            b.HasOne(t => t.User)
                .WithMany(u => u.Trips)
                .HasForeignKey(t => t.UserId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<TripStop>(b =>
        {
            b.HasKey(s => s.Id);
            b.Property(s => s.Name).HasMaxLength(150).IsRequired();
            b.Property(s => s.Description).HasMaxLength(1000);
            b.Property(s => s.LocationName).HasMaxLength(250);
            b.Property(s => s.CountryCode).HasMaxLength(2);
            b.Property(s => s.CountryName).HasMaxLength(100);
            b.Property(s => s.ExternalPlaceId).HasMaxLength(200);

            b.HasIndex(s => new { s.TripId, s.OrderIndex });

            b.HasOne(s => s.Trip)
                .WithMany(t => t.Stops)
                .HasForeignKey(s => s.TripId)
                .OnDelete(DeleteBehavior.Cascade);

            b.HasOne(s => s.TransportMode)
                .WithMany()
                .HasForeignKey(s => s.TransportModeId)
                .OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<TripCountry>(b =>
        {
            b.HasKey(tc => new { tc.TripId, tc.CountryCode });
            b.Property(tc => tc.CountryCode).HasMaxLength(2).IsRequired();
            b.Property(tc => tc.CountryName).HasMaxLength(100);

            b.HasIndex(tc => tc.CountryCode);

            b.HasOne(tc => tc.Trip)
                .WithMany(t => t.Countries)
                .HasForeignKey(tc => tc.TripId)
                .OnDelete(DeleteBehavior.Cascade);
        });
    }
}