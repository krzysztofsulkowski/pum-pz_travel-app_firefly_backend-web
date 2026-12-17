using Firefly.Api.Models;
using Firefly.Api.Models.DatabaseModels;
using Microsoft.EntityFrameworkCore;

namespace Firefly.Api.Seeders;

public class TransportModeSeeder
{
    private readonly FireflyDbContext _context;

    public TransportModeSeeder(FireflyDbContext context)
    {
        _context = context;
    }

    public async Task SeedTransportModesAsync()
    {
        var defaults = new List<TransportMode>
        {
            new() { Code = "car", Name = "Samochód", IsRoadRoutable = true, SortOrder = 1, IsActive = true },
            new() { Code = "walk", Name = "Pieszo", IsRoadRoutable = true, SortOrder = 2, IsActive = true },
            new() { Code = "bike", Name = "Rower", IsRoadRoutable = true, SortOrder = 3, IsActive = true },
            new() { Code = "bus", Name = "Autobus", IsRoadRoutable = true, SortOrder = 4, IsActive = true },
            new() { Code = "train", Name = "Pociąg", IsRoadRoutable = false, SortOrder = 5, IsActive = true },
            new() { Code = "plane", Name = "Samolot", IsRoadRoutable = false, SortOrder = 6, IsActive = true },
            new() { Code = "ferry", Name = "Prom / Statek", IsRoadRoutable = false, SortOrder = 7, IsActive = true },
            new() { Code = "other", Name = "Inny", IsRoadRoutable = false, SortOrder = 8, IsActive = true }
        };

        var existingCodes = await _context.TransportModes
            .Select(t => t.Code)
            .ToListAsync();

        var existingSet = new HashSet<string>(existingCodes, StringComparer.OrdinalIgnoreCase);
        var toAdd = defaults.Where(d => !existingSet.Contains(d.Code)).ToList();

        if (toAdd.Count > 0)
        {
            _context.TransportModes.AddRange(toAdd);
            await _context.SaveChangesAsync();
        }
    }
}
