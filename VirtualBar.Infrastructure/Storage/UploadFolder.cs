using Microsoft.AspNetCore.Hosting;

namespace VirtualBar.Infrastructure.Storage;

/// <summary>
/// A folder under <c>wwwroot/uploads</c>, and the safe way to turn a stored upload URL back into its file. A URL
/// resolves only when it names a file inside that folder, so a URL with <c>..</c>, another folder or a rooted path never
/// reaches a file anywhere else (#134). Used by the bottle images, the distillery photos (#142) and the product images
/// (#126).
/// </summary>
public static class UploadFolder
{
    /// <summary>The URL prefix of every upload in <paramref name="folder"/>, e.g. <c>/uploads/bottles/</c>.</summary>
    public static string UrlPrefixOf(string folder) => $"/uploads/{folder}/";

    /// <summary>
    /// Whether <paramref name="url"/> names a file straight under <paramref name="folder"/>'s uploads: the prefix and a
    /// file name, with no further path, no <c>..</c> and nothing else. Only the text is checked, not the disk.
    /// </summary>
    public static bool IsFileUrl(string folder, string url)
    {
        var prefix = UrlPrefixOf(folder);
        if (!url.StartsWith(prefix, StringComparison.Ordinal))
            return false;

        var fileName = url[prefix.Length..];
        return fileName.Length > 0
            && fileName.IndexOfAny(['/', '\\', ':']) < 0
            && fileName != "."
            && fileName != "..";
    }

    /// <summary>The full path of <c>wwwroot/uploads/&lt;folder&gt;</c>.</summary>
    public static string DirectoryOf(IWebHostEnvironment env, string folder) =>
        Path.GetFullPath(Path.Combine(
            env.WebRootPath ?? Path.Combine(env.ContentRootPath, "wwwroot"), "uploads", folder));

    /// <summary>
    /// The full path of the uploaded file <paramref name="url"/> names, or null when the URL is not an upload of
    /// <paramref name="folder"/> or would resolve outside it.
    /// </summary>
    public static string? FilePathOf(IWebHostEnvironment env, string folder, string url)
    {
        var prefix = UrlPrefixOf(folder);
        if (!url.StartsWith(prefix, StringComparison.Ordinal))
            return null;

        var directory = DirectoryOf(env, folder);
        var filePath = Path.GetFullPath(Path.Combine(directory, url[prefix.Length..]));

        return filePath.StartsWith(directory + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? filePath : null;
    }
}
