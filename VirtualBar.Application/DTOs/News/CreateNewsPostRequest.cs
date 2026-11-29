namespace VirtualBar.Application.DTOs.News;

public sealed class CreateNewsPostRequest
{
    public string? CoverImageUrl { get; set; }

    public List<NewsPostTranslationRequest> Translations { get; set; } = [];

    /// <summary>The distilleries the post is about (#142); empty for none, at most 10, repeats dropped.</summary>
    public List<Guid> DistilleryIds { get; set; } = [];
}
