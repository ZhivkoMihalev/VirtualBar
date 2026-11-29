namespace VirtualBar.Domain.Entities;

/// <summary>
/// A canonical key a product had before an admin edit changed it (#126). The seeder treats a retired key as present,
/// so it never inserts the original seed row again as a duplicate of the product just corrected. It is never used to
/// link a bottle: the old fields may have been a real mistake, not another spelling of the same product.
/// </summary>
public sealed class ProductRetiredKey : BaseEntity
{
    public Guid ProductId { get; set; }

    public Product Product { get; set; } = null!;

    public string CanonicalKey { get; set; } = string.Empty;
}
