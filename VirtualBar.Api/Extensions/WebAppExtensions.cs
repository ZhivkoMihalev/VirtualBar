using Microsoft.Net.Http.Headers;

namespace VirtualBar.Api.Extensions;

/// <summary>
/// Serves the React app from the web root, where the Docker image puts its build (#185). Without a build there
/// (<c>dotnet run</c>, the HTTP tests, the E2E suite) every request is answered as before.
/// </summary>
public static class WebAppExtensions
{
    /// <summary>
    /// A path outside <c>/api</c> that is not a file: one of the app's routes, such as <c>/marketplace</c> or
    /// <c>/product/{id}</c>, but not <c>/</c> (see <see cref="UseStaticFilesOfWebApp"/>). A missing file
    /// (<c>/favicon.ico</c>, <c>/uploads/…</c>, <c>/assets/…</c>) stays a 404 through <c>nonfile</c>.
    /// <para>
    /// <c>/api</c> is left out through the first segment, a parameter of its own (#229): routing checks its regex
    /// against the literal <c>api</c> of the controllers' routes when it builds its tree, so the page route is no
    /// candidate for any <c>/api</c> path. An unknown API route then answers 404 whatever the method, and a known one
    /// with the wrong method 405. A catch-all over the whole path was a candidate there too: routing chose by method
    /// before checking its regex, so a <c>POST</c> to an unknown route answered the page route's 405, and a
    /// <c>GET</c> to a route that takes only <c>POST</c> a 404.
    /// </para>
    /// </summary>
    private const string PageRoute = "{page:regex(^(?!api$)):nonfile}/{*rest:nonfile}";

    private const string IndexFile = "index.html";

    // Vite names every file it builds into /assets after a hash of its content, so a file there never changes.
    private const string AssetsFolder = "/assets";

    private const string CachedForAYear = "public, max-age=31536000, immutable";

    /// <summary>
    /// Static files with the app's caching: a built file under <c>/assets</c> is cached for a year, while
    /// <c>index.html</c> is never cached, so the next deploy reaches every browser. Uploads keep the default.
    /// The home page <c>/</c> gets <c>index.html</c> here (<c>UseDefaultFiles</c>): the page route below cannot take
    /// it, since a regex constraint refuses an empty path.
    /// </summary>
    public static IApplicationBuilder UseStaticFilesOfWebApp(this IApplicationBuilder app) =>
        app.UseDefaultFiles().UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                if (context.Context.Request.Path.StartsWithSegments(AssetsFolder))
                    context.Context.Response.Headers[HeaderNames.CacheControl] = CachedForAYear;
                else if (context.File.Name == IndexFile)
                    NeverCache(context.Context.Response);
            },
        });

    /// <summary>Answers every page route with <c>index.html</c>, never cached; the app's router takes it from there.</summary>
    public static IEndpointConventionBuilder MapWebApp(this IEndpointRouteBuilder endpoints) =>
        endpoints.MapFallbackToFile(PageRoute, IndexFile, new StaticFileOptions
        {
            OnPrepareResponse = context => NeverCache(context.Context.Response),
        });

    private static void NeverCache(HttpResponse response) =>
        response.Headers[HeaderNames.CacheControl] = "no-cache";
}
