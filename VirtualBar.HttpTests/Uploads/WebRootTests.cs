using VirtualBar.HttpTests.Support;

namespace VirtualBar.HttpTests.Uploads;

/// <summary>
/// The temporary web root every upload lands in (<see cref="ApiFactory.WebRoot"/>). No host starts here, so the test
/// needs no SQL Server and runs everywhere.
/// </summary>
[Collection(ApiCollection.Name)]
public sealed class WebRootTests
{
    private const string UnusedConnectionString = "Server=unused;Database=unused";

    /// <summary>
    /// An upload test lists the web root before its request, which may be the one that starts the host. The folder came
    /// into being only with the host, so those tests failed whenever they ran first, for example on their own (#68).
    /// </summary>
    [Fact]
    public void WebRoot_WhenTheHostHasNotStarted_ExistsUntilTheFactoryIsDisposed()
    {
        string webRoot;

        using (var factory = new ApiFactory(UnusedConnectionString, new Dictionary<string, string>()))
        {
            webRoot = factory.WebRoot;
            Assert.True(Directory.Exists(webRoot));
        }

        Assert.False(Directory.Exists(webRoot));
    }
}
