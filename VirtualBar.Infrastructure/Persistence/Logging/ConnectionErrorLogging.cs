using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace VirtualBar.Infrastructure.Persistence.Logging;

/// <summary>How the app's <see cref="AppDbContext"/> logs a failed connection open (#194).</summary>
public static class ConnectionErrorLogging
{
    /// <summary>
    /// Lowers EF Core's own <see cref="RelationalEventId.ConnectionError"/> to Debug and logs the failure through
    /// <see cref="ConnectionErrorLoggingInterceptor"/> instead: at Debug when the open was cancelled (the client gave
    /// up on the request), as an error otherwise.
    /// </summary>
    public static TBuilder UseConnectionErrorLogging<TBuilder>(this TBuilder options, ILoggerFactory loggerFactory)
        where TBuilder : DbContextOptionsBuilder
    {
        options.ConfigureWarnings(warnings => warnings.Log((RelationalEventId.ConnectionError, LogLevel.Debug)));
        options.AddInterceptors(new ConnectionErrorLoggingInterceptor(
            loggerFactory.CreateLogger<ConnectionErrorLoggingInterceptor>()));
        return options;
    }
}
