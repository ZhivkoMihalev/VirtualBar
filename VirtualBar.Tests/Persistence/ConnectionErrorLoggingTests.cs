using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using VirtualBar.Infrastructure.Persistence;
using VirtualBar.Infrastructure.Persistence.Logging;

namespace VirtualBar.Tests.Persistence;

/// <summary>
/// How <see cref="AppDbContext"/> logs a connection that fails to open (#194): EF Core logs it as an error even when
/// the open was cancelled because the client gave up on the request. With
/// <see cref="ConnectionErrorLogging.UseConnectionErrorLogging"/>, as Program.cs configures it, a cancelled open is
/// logged at Debug and any other failure stays an error.
/// </summary>
public sealed class ConnectionErrorLoggingTests
{
    // A database file that cannot be opened: its folder does not exist, and read-only mode never creates it.
    private const string UnopenableDatabase = "Data Source=/nonexistent-virtualbar-folder/virtualbar.db;Mode=ReadOnly";

    private sealed record LogEntry(string Category, LogLevel Level, string Message, Exception? Exception);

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
                    entries.Add(new LogEntry(category, logLevel, formatter(state, exception), exception));
            }
        }
    }

    /// <summary>Cancels the request's token as the connection starts to open: the client leaves at that moment.</summary>
    private sealed class ClientLeavesWhileOpening(CancellationTokenSource request) : DbConnectionInterceptor
    {
        public override async ValueTask<InterceptionResult> ConnectionOpeningAsync(
            DbConnection connection,
            ConnectionEventData eventData,
            InterceptionResult result,
            CancellationToken cancellationToken = default)
        {
            await request.CancelAsync();
            return result;
        }
    }

    private static AppDbContext CreateDbContext(ListLoggerProvider logs, params IInterceptor[] interceptors)
    {
        var loggerFactory = LoggerFactory.Create(builder => builder.AddProvider(logs).SetMinimumLevel(LogLevel.Trace));
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite(UnopenableDatabase)
            .UseLoggerFactory(loggerFactory)
            .AddInterceptors(interceptors)
            .UseConnectionErrorLogging(loggerFactory)
            .Options;
        return new AppDbContext(options);
    }

    private static List<LogEntry> ConnectionErrors(ListLoggerProvider logs) =>
        logs.Entries.Where(e => e.Message.StartsWith("An error occurred using the connection")).ToList();

    /// <summary>
    /// The client gives up while the query opens its connection (#194): nothing is logged as an error, and the
    /// failure is still in the log at Debug, with its exception.
    /// </summary>
    [Fact]
    public async Task OpenAsync_WhenCancelledWhileOpening_LogsNoErrorAndLogsDebugWithException()
    {
        var logs = new ListLoggerProvider();
        using var request = new CancellationTokenSource();
        await using var db = CreateDbContext(logs, new ClientLeavesWhileOpening(request));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => db.Bottles.ToListAsync(request.Token));

        Assert.DoesNotContain(logs.Entries, e => e.Level >= LogLevel.Error);
        var debug = Assert.Single(
            ConnectionErrors(logs),
            e => e.Category == typeof(ConnectionErrorLoggingInterceptor).FullName);
        Assert.Equal(LogLevel.Debug, debug.Level);
        Assert.NotNull(debug.Exception);
    }

    /// <summary>A connection that fails to open while nobody cancelled is still logged as an error, once: by the
    /// interceptor, while EF Core's own line is at Debug (#194).</summary>
    [Fact]
    public async Task OpenAsync_WhenFailsWithoutCancellation_LogsOneError()
    {
        var logs = new ListLoggerProvider();
        await using var db = CreateDbContext(logs);

        await Assert.ThrowsAnyAsync<Exception>(() => db.Bottles.ToListAsync(CancellationToken.None));

        var error = Assert.Single(ConnectionErrors(logs), e => e.Level >= LogLevel.Error);
        Assert.Equal(typeof(ConnectionErrorLoggingInterceptor).FullName, error.Category);
        Assert.Equal(LogLevel.Error, error.Level);
        Assert.Contains("virtualbar.db", error.Message);
        Assert.NotNull(error.Exception);
    }

    /// <summary>A synchronous open has no token to cancel: its failure is always an error.</summary>
    [Fact]
    public void Open_WhenFails_LogsOneError()
    {
        var logs = new ListLoggerProvider();
        using var db = CreateDbContext(logs);

        Assert.ThrowsAny<Exception>(() => db.Bottles.ToList());

        var error = Assert.Single(ConnectionErrors(logs), e => e.Level >= LogLevel.Error);
        Assert.Equal(typeof(ConnectionErrorLoggingInterceptor).FullName, error.Category);
        Assert.NotNull(error.Exception);
    }
}
