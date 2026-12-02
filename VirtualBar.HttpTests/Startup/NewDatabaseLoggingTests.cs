using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using VirtualBar.HttpTests.Support;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Persistence.Logging;

namespace VirtualBar.HttpTests.Startup;

/// <summary>
/// How the app's <see cref="AppDbContext"/>, configured with <see cref="ConnectionErrorLogging.UseConnectionErrorLogging"/>
/// as Program.cs does, logs a database that does not exist, on SQL Server (#194). On a new database, startup first
/// checks whether it exists, opening a connection EF Core expects to fail: that is no error, and the Docker image's
/// smoke test fails on any error logged at startup. A query against a missing database is still an error.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class NewDatabaseLoggingTests
{
    private sealed record LogEntry(string Category, LogLevel Level, string Message);

    private sealed class ListLoggerProvider : ILoggerProvider
    {
        public List<LogEntry> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new ListLogger(categoryName, Entries);

        public void Dispose()
        {
        }

        private sealed class ListLogger(string category, List<LogEntry> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                lock (entries)
                    entries.Add(new LogEntry(category, logLevel, formatter(state, exception)));
            }
        }
    }

    private static AppDbContext CreateDbContextOnMissingDatabase(ListLoggerProvider logs)
    {
        var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(TestSqlServer.ForDatabase($"VirtualBar_HttpTests_Missing_{Guid.NewGuid():N}"))
            .UseLoggerFactory(loggerFactory)
            .UseConnectionErrorLogging(loggerFactory)
            .Options;
        return new AppDbContext(options);
    }

    /// <summary>
    /// The check startup makes on a new database (migrating calls the same one) logs no error (#194): the Docker image's
    /// first start failed its smoke test on it.
    /// </summary>
    [SqlServerFact]
    public async Task CanConnect_WhenDatabaseDoesNotExistYet_LogsNoError()
    {
        var logs = new ListLoggerProvider();
        await using var db = CreateDbContextOnMissingDatabase(logs);

        Assert.False(await db.Database.CanConnectAsync(CancellationToken.None));

        Assert.DoesNotContain(logs.Entries, e => e.Level >= LogLevel.Error);
    }

    /// <summary>A query on a database that does not exist is a real failure: logged as an error, once (#194).</summary>
    [SqlServerFact]
    public async Task Query_WhenDatabaseDoesNotExist_LogsOneConnectionError()
    {
        var logs = new ListLoggerProvider();
        await using var db = CreateDbContextOnMissingDatabase(logs);

        await Assert.ThrowsAnyAsync<Exception>(() => db.Bottles.ToListAsync(CancellationToken.None));

        var error = Assert.Single(
            logs.Entries,
            e => e.Level >= LogLevel.Error && e.Message.StartsWith("An error occurred using the connection"));
        Assert.Equal(typeof(ConnectionErrorLoggingInterceptor).FullName, error.Category);
    }
}
