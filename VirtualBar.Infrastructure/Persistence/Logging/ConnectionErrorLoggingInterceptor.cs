using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace VirtualBar.Infrastructure.Persistence.Logging;

/// <summary>
/// Logs a failed connection open in place of EF Core's own <see cref="RelationalEventId.ConnectionError"/>, which
/// <see cref="ConnectionErrorLogging.UseConnectionErrorLogging"/> lowers to Debug (#194). EF Core logs that event as an
/// error even when the open failed because its cancellation token was cancelled, which is what happens when a client
/// gives up on a request while its query opens a connection. This interceptor logs that case at Debug and every other
/// failure as an error, as EF Core did: a failure outside a request, at startup or in a background job, stays an error.
/// A cancelled command or query needs nothing of the kind: EF Core already logs those at Debug.
/// </summary>
public sealed class ConnectionErrorLoggingInterceptor(ILogger<ConnectionErrorLoggingInterceptor> logger)
    : DbConnectionInterceptor
{
    private const string Message = "An error occurred using the connection to database '{Database}' on server '{Server}'.";

    /// <inheritdoc />
    public override void ConnectionFailed(DbConnection connection, ConnectionErrorEventData eventData) =>
        Log(LogLevel.Error, connection, eventData);

    /// <inheritdoc />
    public override Task ConnectionFailedAsync(
        DbConnection connection,
        ConnectionErrorEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Log(cancellationToken.IsCancellationRequested ? LogLevel.Debug : LogLevel.Error, connection, eventData);
        return Task.CompletedTask;
    }

    private void Log(LogLevel level, DbConnection connection, ConnectionErrorEventData eventData) =>
        logger.Log(level, eventData.Exception, Message, connection.Database, connection.DataSource);
}
