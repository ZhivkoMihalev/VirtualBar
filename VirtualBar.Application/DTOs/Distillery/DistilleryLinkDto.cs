namespace VirtualBar.Application.DTOs.Distillery;

/// <summary>A distillery a page links to by name, such as one a news post is about (#142).</summary>
public sealed class DistilleryLinkDto
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;
}
