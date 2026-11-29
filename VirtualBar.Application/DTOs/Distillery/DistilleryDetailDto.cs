using VirtualBar.Application.DTOs.Products;
using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.Distillery;

/// <summary>
/// The <c>/distillery/:id</c> page (#129): the distillery plus everything aggregated over its non-deleted bottles, every
/// bottle whose own distillery it is, linked to a catalog product or typed by hand. Computed on read, never stored.
/// Its products come from <c>GET /api/products/browse?distilleryId=</c>.
/// </summary>
public sealed class DistilleryDetailDto
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public string? Country { get; set; }

    public string? Region { get; set; }

    /// <summary>The categories the distillery makes, in enum order.</summary>
    public List<SpiritCategory> Categories { get; set; } = [];

    /// <summary>The description and history in the asked language, else Bulgarian, else null (#142).</summary>
    public string? About { get; set; }

    public int? FoundedYear { get; set; }

    public string? WebsiteUrl { get; set; }

    /// <summary>The live photos, the primary (the header) first, then by sort order (#142).</summary>
    public List<DistilleryPhotoDto> Photos { get; set; } = [];

    /// <summary>Its non-deleted catalog products.</summary>
    public int ProductsCount { get; set; }

    /// <summary>Average over all reviews of its bottles, 1 decimal; null when there are none.</summary>
    public double? AverageScore { get; set; }

    public int ReviewsCount { get; set; }

    public List<FlavorTag> TopFlavors { get; set; } = [];

    /// <summary>All distinct owners of its bottles; <see cref="Owners"/> holds at most the top 20.</summary>
    public int OwnersCount { get; set; }

    public List<ProductOwnerDto> Owners { get; set; } = [];

    /// <summary>How many of its bottles are listed for sale now. Returned to everyone; the listings themselves are not.</summary>
    public int ListingsCount { get; set; }
}
