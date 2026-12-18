using System.Data.Common;
using Firefly.Api.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Npgsql;

namespace Firefly.Api.Tests;

internal sealed class StatisticsTestDatabase : IAsyncDisposable
{
    private SqliteConnection? _sqlite;
    public FireflyDbContext Context { get; private set; } = null!;
    public StatisticsCommands Commands { get; } = new();
    private bool _postgres;

    public static async Task<StatisticsTestDatabase> Create()
    {
        var database = new StatisticsTestDatabase();
        var options = new DbContextOptionsBuilder<FireflyDbContext>().AddInterceptors(database.Commands);
        var connection = Environment.GetEnvironmentVariable("FIREFLY_TEST_POSTGRES");
        if (!string.IsNullOrWhiteSpace(connection))
        {
            var builder = new NpgsqlConnectionStringBuilder(connection)
            {
                Database = $"firefly_statistics_tests_{Guid.NewGuid():N}"
            };
            options.UseNpgsql(builder.ConnectionString);
            database._postgres = true;
        }
        else
        {
            database._sqlite = new("Data Source=:memory:");
            await database._sqlite.OpenAsync();
            options.UseSqlite(database._sqlite);
        }
        database.Context = new(options.Options);
        await database.Context.Database.EnsureCreatedAsync();
        database.Commands.Sql.Clear();
        return database;
    }

    public async ValueTask DisposeAsync()
    {
        Commands.Fail = false;
        if (_postgres) await Context.Database.EnsureDeletedAsync();
        await Context.DisposeAsync();
        if (_sqlite != null) await _sqlite.DisposeAsync();
    }
}

internal sealed class StatisticsCommands : DbCommandInterceptor
{
    public List<string> Sql { get; } = [];
    public bool Fail { get; set; }
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command,
        CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (Fail) throw new InvalidOperationException("Simulated database failure.");
        Sql.Add(command.CommandText);
        return base.ReaderExecutingAsync(command, eventData, result, cancellationToken);
    }
}
