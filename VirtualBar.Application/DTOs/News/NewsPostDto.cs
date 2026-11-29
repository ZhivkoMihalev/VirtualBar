using VirtualBar.Application.DTOs.Distillery;

namespace VirtualBar.Application.DTOs.News;

public sealed class NewsPostDto
{
    public Guid Id { get; set; }

    public string Title { get; set; } = string.Empty;

    public string Content { get; set; } = string.Empty;

    public string? CoverImageUrl { get; set; }

    public Guid AuthorId { get; set; }

    public string AuthorDisplayName { get; set; } = string.Empty;

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public List<NewsPostTranslationDto> Translations { get; set; } = [];

    /// <summary>The live distilleries the post is about, by name (#142).</summary>
    public List<DistilleryLinkDto> Distilleries { get; set; } = [];
}
