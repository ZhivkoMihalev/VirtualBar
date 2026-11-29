namespace VirtualBar.Application.Common;

/// <summary>
/// The bounds of a distillery's admin-written profile and of the news tags that point to it (#142), in one place for
/// the validation, the database model and the documentation.
/// </summary>
public static class DistilleryProfileLimits
{
    /// <summary>The languages a description can be written in; Bulgarian is required as soon as there is any text.</summary>
    public static readonly IReadOnlyList<string> Languages = ["bg", "en"];

    public const string RequiredLanguage = "bg";

    public const int MaxAboutLength = 10_000;

    public const int MaxWebsiteUrlLength = 500;

    public const int MinFoundedYear = 1500;

    public const int MaxPhotos = 20;

    public const long MaxPhotoBytes = 10 * 1024 * 1024;

    /// <summary>How many distilleries one news post can name.</summary>
    public const int MaxNewsDistilleries = 10;

    /// <summary>
    /// An absolute <c>https://</c> URL with a host, at most <see cref="MaxWebsiteUrlLength"/> characters. Any other scheme
    /// (<c>http:</c>, <c>javascript:</c>, <c>data:</c>) is refused, since the page renders it as a link.
    /// </summary>
    public static bool IsValidWebsiteUrl(string url) =>
        url.Length <= MaxWebsiteUrlLength
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && uri.Host.Length > 0;
}
