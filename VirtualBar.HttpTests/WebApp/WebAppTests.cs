using System.Net;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.WebApp;

/// <summary>
/// The React app served by the API, as the Docker image runs it (#185). The web root holds the app's build, so every
/// page route gets <c>index.html</c>. The API, the uploads and the built files keep their own answers.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class WebAppTests(ApiHosts hosts)
{
    private const string AnyId = "6f1c2b9e-5a4d-4c3b-9e8f-1a2b3c4d5e6f";

    private HttpClient Client => hosts.WithWebApp.CreateClient();

    /// <summary>A route of the app loads the app, whose router shows the page; a deploy reaches every browser.</summary>
    [SqlServerTheory]
    [InlineData("/")]
    [InlineData("/index.html")]
    [InlineData("/marketplace")]
    [InlineData("/catalog?q=lagavulin&sort=TopRated")]
    [InlineData($"/product/{AnyId}")]
    [InlineData($"/bar/{AnyId}")]
    [InlineData("/admin/product-requests")]
    [InlineData("/no/such/page")]
    [InlineData("/apiary")]
    public async Task GetPage_WhenTheWebRootHoldsTheApp_ReturnsIndexHtmlNeverCached(string path)
    {
        var response = await Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(WebAppBuild.IndexHtml, await response.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", CacheControlOf(response));
    }

    /// <summary>Vite names a built file after its content, so a browser may keep it for a year.</summary>
    [SqlServerFact]
    public async Task GetAsset_WhenViteBuiltIt_IsCachedForAYear()
    {
        var response = await Client.GetAsync(WebAppBuild.AssetPath);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(WebAppBuild.AssetContent, await response.Content.ReadAsStringAsync());
        Assert.Equal("public, max-age=31536000, immutable", CacheControlOf(response));
    }

    /// <summary>An API client gets the API's 404 for a route it does not have, never the app's page.</summary>
    [SqlServerTheory]
    [InlineData("/api")]
    [InlineData("/api/nothing-here")]
    [InlineData($"/api/nothing-here/{AnyId}")]
    public async Task GetApi_WhenTheRouteIsUnknown_StillAnswers404(string path)
    {
        var response = await Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.NotEqual(WebAppBuild.IndexHtml, await response.Content.ReadAsStringAsync());
    }

    /// <summary>
    /// An API route that does not exist answers 404 whatever the method, never 405 as if only the method were wrong:
    /// the page route is no candidate for an <c>/api</c> path, so it cannot turn the answer into its own 405 (#229).
    /// </summary>
    [SqlServerTheory]
    [InlineData("POST", "/api")]
    [InlineData("POST", "/api/nothing-here")]
    [InlineData("PUT", $"/api/nothing-here/{AnyId}")]
    [InlineData("DELETE", $"/api/nothing-here/{AnyId}")]
    [InlineData("PATCH", $"/api/bottles/{AnyId}/nothing-here")]
    [InlineData("POST", $"/API/Nothing-Here/{AnyId}/end")]
    public async Task CallApi_WhenTheRouteIsUnknown_Answers404WhateverTheMethod(string method, string path)
    {
        var response = await Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>Without a build in the web root the page route is still mapped, and an unknown API route is a 404 too (#229).</summary>
    [SqlServerFact]
    public async Task CallApi_WhenTheRouteIsUnknownAndTheWebRootHasNoApp_Answers404()
    {
        var response = await hosts.ConfirmationOff.CreateClient().PostAsync("/api/nothing-here", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>
    /// A known API route called with the wrong method keeps its 405, a <c>GET</c> too: the page route, which takes
    /// <c>GET</c>, is no candidate for an <c>/api</c> path, so it cannot turn the answer into a 404 (#229).
    /// </summary>
    [SqlServerTheory]
    [InlineData("DELETE", "/api/products/browse")]
    [InlineData("GET", "/api/auth/login")]
    public async Task CallApi_WhenTheMethodIsWrong_StillAnswers405(string method, string path)
    {
        var response = await Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path));

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    /// <summary>A page route takes only <c>GET</c> and <c>HEAD</c>: a form posted to it is a 405, never the page.</summary>
    [SqlServerFact]
    public async Task PostPage_WhenTheWebRootHoldsTheApp_Answers405()
    {
        var response = await Client.PostAsync("/marketplace", null);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    /// <summary>A missing image or built file is a 404, never the app's page served as an image or a script.</summary>
    [SqlServerTheory]
    [InlineData("/uploads/bottles/missing.png")]
    [InlineData("/assets/index-missing.js")]
    [InlineData("/favicon.ico")]
    public async Task GetFile_WhenItIsMissing_Answers404(string path)
    {
        var response = await Client.GetAsync(path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    /// <summary>Without a build in the web root (<c>dotnet run</c>, the E2E suite) a page route answers 404 as before.</summary>
    [SqlServerFact]
    public async Task GetPage_WhenTheWebRootHasNoApp_Answers404()
    {
        var response = await hosts.ConfirmationOff.CreateClient().GetAsync("/marketplace");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static string CacheControlOf(HttpResponseMessage response) =>
        string.Join(", ", response.Headers.TryGetValues("Cache-Control", out var values) ? values : []);
}
