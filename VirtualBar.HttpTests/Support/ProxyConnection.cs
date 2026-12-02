using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace VirtualBar.HttpTests.Support;

/// <summary>
/// Makes every request arrive from <see cref="Address"/>, as behind a reverse proxy: the in-memory server gives a request
/// no remote address of its own. A startup filter runs before Program.cs's pipeline, so the app sees exactly what it
/// would see behind a proxy (#186).
/// </summary>
internal sealed class ProxyConnection : IStartupFilter
{
    /// <summary>The proxy's address, from a private range.</summary>
    public static readonly IPAddress Address = IPAddress.Parse("10.0.0.1");

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use((context, nextMiddleware) =>
        {
            context.Connection.RemoteIpAddress = Address;
            return nextMiddleware(context);
        });
        next(app);
    };
}
