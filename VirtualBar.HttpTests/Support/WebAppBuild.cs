namespace VirtualBar.HttpTests.Support;

/// <summary>
/// A stand-in for the React app's build, as the Docker image puts it into the web root (#185): its
/// <c>index.html</c> and one of the hashed files Vite writes into <c>/assets</c>.
/// </summary>
public static class WebAppBuild
{
    public const string IndexHtml = "<!doctype html><html><body><div id=\"root\"></div></body></html>";

    public const string AssetPath = "/assets/index-Bx7f3k2Q.js";

    public const string AssetContent = "console.log('VirtualBar')";

    /// <summary>Writes the build into <paramref name="webRoot"/>.</summary>
    public static void WriteTo(string webRoot)
    {
        File.WriteAllText(Path.Combine(webRoot, "index.html"), IndexHtml);

        var asset = Path.Combine(webRoot, AssetPath.TrimStart('/'));
        Directory.CreateDirectory(Path.GetDirectoryName(asset)!);
        File.WriteAllText(asset, AssetContent);
    }
}
