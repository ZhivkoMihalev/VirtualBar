using VirtualBar.Application.Interfaces;

namespace VirtualBar.Api.Extensions;

/// <summary>
/// Endpoints only the E2E suite calls (#215), mapped only with the setting <c>E2E:Enabled</c>, which
/// <c>Program.cs</c> refuses outside Development. Without it the routes do not exist: production never has them.
/// </summary>
public static class E2eEndpoints
{
    /// <summary>The setting that maps these endpoints.</summary>
    public const string EnabledSetting = "E2E:Enabled";

    /// <summary>
    /// <c>POST /api/e2e/auctions/{id}/end</c>: ends a running auction now and closes it as the job would, so a spec can
    /// go on to the winner's steps; an auction otherwise runs at least a day. Any logged-in user; <c>204</c>, or
    /// <c>404</c> <c>{ error }</c> when no running auction has that id.
    /// </summary>
    public static IEndpointRouteBuilder MapE2eEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/e2e/auctions/{id:guid}/end", async (
                Guid id, IE2eAuctionService e2eAuctionService, CancellationToken cancellationToken) =>
            {
                var result = await e2eAuctionService.EndNowAsync(id, cancellationToken);
                return result.Success ? Results.NoContent() : Results.NotFound(new { error = result.Error });
            })
            .RequireAuthorization()
            .ExcludeFromDescription();

        return endpoints;
    }
}
