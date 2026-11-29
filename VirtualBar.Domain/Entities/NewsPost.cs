namespace VirtualBar.Domain.Entities;

public sealed class NewsPost : BaseEntity
{
    public string? CoverImageUrl { get; set; }

    public Guid AuthorId { get; set; }

    public AppUser Author { get; set; } = null!;

    public ICollection<NewsPostTranslation> Translations { get; set; } = [];

    /// <summary>The distilleries the post is about; the post also shows on each one's page (#142).</summary>
    public ICollection<NewsPostDistillery> Distilleries { get; set; } = [];
}
