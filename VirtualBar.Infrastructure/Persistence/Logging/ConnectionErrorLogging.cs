using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace VirtualBar.Infrastructure.Persistence.Logging;

/// <summary>How the app's <see cref="AppDbContext"/> logs a failed connection open (#194).</summary>
public static class ConnectionErrorLogging
{
    /// <summary>
    /// Turns off EF Core's own <see cref="RelationalEventId.ConnectionError"/> and logs the failure through
    /// <see cref="ConnectionErrorLoggingInterceptor"/> instead: at Debug when the open was cancelled (the client gave
    /// up on the request), at EF Core's own level otherwise. <c>Ignore</c>, not a lower level: a configured level
    /// would replace EF Core's own in the interceptor's event data too, and with it the Debug of an expected error.
    /// </summary>
    public static TBuilder UseConnectionErrorLogging<TBuilder>(this TBuilder options, ILoggerFactory loggerFactory)
        where TBuilder : DbContextOptionsBuilder
    {
        options.ConfigureWarnings(warnings => warnings.Ignore(RelationalEventId.ConnectionError));
        options.AddInterceptors(new ConnectionErrorLoggingInterceptor(
            loggerFactory.CreateLogger<ConnectionErrorLoggingInterceptor>()));
        return options;
    }
}
