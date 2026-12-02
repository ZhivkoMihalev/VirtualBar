using System.Net;
using System.Net.Http.Json;
using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Proxy;

/// <summary>
/// The app behind a reverse proxy, as on Azure (#186). Every request reaches it from the proxy's address; with
/// <c>ForwardedHeaders:Enabled</c> the auth rate limit counts each client's address, which the proxy appends to
/// <c>X-Forwarded-For</c>. Each test uses client addresses of its own, because a host keeps its counters for the run.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class ForwardedHeadersTests(ApiHosts hosts)
{
    private const int Limit = ApiHosts.AuthPermitLimitBehindProxy;

    /// <summary>
    /// Two clients behind one proxy get a limit each: the first one using up its own does not lock the second out of
    /// logging in (#186).
    /// </summary>
    [SqlServerFact]
    public async Task AuthRateLimit_WhenTwoClientsComeThroughOneProxy_CountsEachClientSeparately()
    {
        var client = hosts.BehindProxy.CreateClient();
        var first = NewClientAddress();
        var second = NewClientAddress();

        for (var i = 0; i < Limit; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await LoginAsync(client, forwardedFor: first)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await LoginAsync(client, forwardedFor: first)).StatusCode);
        Assert.NotEqual(HttpStatusCode.TooManyRequests, (await LoginAsync(client, forwardedFor: second)).StatusCode);
    }

    /// <summary>
    /// A client that writes its own <c>X-Forwarded-For</c> cannot leave its partition: the proxy appends the client's
    /// real address after it, and only that last address counts (#186).
    /// </summary>
    [SqlServerFact]
    public async Task AuthRateLimit_WhenAClientSendsItsOwnForwardedFor_StillCountsTheAddressTheProxyAppended()
    {
        var client = hosts.BehindProxy.CreateClient();
        var real = NewClientAddress();

        for (var i = 0; i < Limit; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await LoginAsync(client, forwardedFor: real)).StatusCode);

        var spoofed = await LoginAsync(client, forwardedFor: $"{NewClientAddress()}, {real}");

        Assert.Equal(HttpStatusCode.TooManyRequests, spoofed.StatusCode);
    }

    /// <summary>
    /// Off by default: the forwarded headers are not read, so every client behind the proxy shares the proxy's limit.
    /// Without a proxy the header comes from the client itself, which must not choose its own partition.
    /// </summary>
    [SqlServerFact]
    public async Task AuthRateLimit_WhenForwardedHeadersAreOff_IgnoresTheHeader()
    {
        var client = hosts.BehindProxyWithoutForwardedHeaders.CreateClient();

        for (var i = 0; i < Limit; i++)
            Assert.NotEqual(
                HttpStatusCode.TooManyRequests,
                (await LoginAsync(client, forwardedFor: NewClientAddress())).StatusCode);

        var another = await LoginAsync(client, forwardedFor: NewClientAddress());

        Assert.Equal(HttpStatusCode.TooManyRequests, another.StatusCode);
    }

    private static Task<HttpResponseMessage> LoginAsync(HttpClient client, string forwardedFor)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = AuthApi.NewEmail("proxy"), password = AuthApi.Password }),
        };
        request.Headers.Add("X-Forwarded-For", forwardedFor);
        request.Headers.Add("X-Forwarded-Proto", "https");
        return client.SendAsync(request);
    }

    // A random address in 100.64.0.0/10 (shared address space): about four million of them, so no two tests share one.
    private static string NewClientAddress() =>
        $"100.{Random.Shared.Next(64, 128)}.{Random.Shared.Next(0, 256)}.{Random.Shared.Next(1, 255)}";
}
