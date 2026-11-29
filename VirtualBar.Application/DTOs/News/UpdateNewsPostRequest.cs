namespace VirtualBar.Application.DTOs.News;

public sealed class UpdateNewsPostRequest
{
    public string? CoverImageUrl { get; set; }

    public List<NewsPostTranslationRequest> Translations { get; set; } = [];

    /// <summary>
    /// The distilleries the post is about (#142). They replace the stored ones, like the cover, so a client echoes them:
    /// empty removes every tag. At most 10, repeats dropped.
    /// </summary>
    public List<Guid> DistilleryIds { get; set; } = [];
}
