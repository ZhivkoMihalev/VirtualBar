namespace VirtualBar.Application.Common;

/// <summary>
/// The <see cref="Result{T}.Reason"/> values the product admin endpoints send. They are part of the API contract: the
/// frontend recognises them to show a translated message, so never rename one.
/// </summary>
public static class ProductErrorReasons
{
    /// <summary>
    /// An edit would give the product the canonical key of another live product (#126): the two are the same bottle,
    /// so the admin merges them instead.
    /// </summary>
    public const string DuplicateProduct = "DuplicateProduct";
}
