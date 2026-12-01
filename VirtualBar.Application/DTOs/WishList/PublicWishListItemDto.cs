using VirtualBar.Domain.Enums;

namespace VirtualBar.Application.DTOs.WishList;

public sealed class PublicWishListItemDto
{
    public Guid Id { get; set; }

    public string? BottleName { get; set; }

    public Guid? DistilleryId { get; set; }

    public string? DistilleryName { get; set; }

    public SpiritCategory? Category { get; set; }

    public Guid? ProductId { get; set; }

    public string? ProductName { get; set; }

    /// <summary>
    /// The product's brand, or its live distillery when it has none (#159); null when <see cref="ProductName"/> is.
    /// </summary>
    public string? ProductBrand { get; set; }

    public string? ImageUrl { get; set; }

    public Guid UserId { get; set; }

    public string UserDisplayName { get; set; } = "";

    public DateTime CreatedAt { get; set; }
}
