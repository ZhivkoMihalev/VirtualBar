namespace VirtualBar.Domain.Entities;

public sealed class Distillery : BaseEntity
{
    public string Name { get; set; } = "";

    public string? Country { get; set; }

    public string? Region { get; set; }

    /// <summary>The year the distillery was founded; written by an admin, never by the seeder (#142).</summary>
    public int? FoundedYear { get; set; }

    /// <summary>The distillery's own website, an absolute <c>https://</c> URL; written by an admin (#142).</summary>
    public string? WebsiteUrl { get; set; }

    public ICollection<Bottle> Bottles { get; set; } = [];

    public ICollection<DistilleryCategory> Categories { get; set; } = [];

    /// <summary>The description and history, one row per language (#142).</summary>
    public ICollection<DistilleryTranslation> Translations { get; set; } = [];

    /// <summary>The photos an admin uploaded; the primary one is the page's header (#142).</summary>
    public ICollection<DistilleryPhoto> Photos { get; set; } = [];
}
