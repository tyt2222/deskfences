namespace DeskFences.Models;

public enum SortOrder
{
    Name,
    Date,
    Type
}

public class FenceConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "Nova fence";
    public double X { get; set; } = 100;
    public double Y { get; set; } = 100;
    public double Width { get; set; } = 320;
    public double Height { get; set; } = 220;
    public bool Collapsed { get; set; }
    public bool Pinned { get; set; }
    public bool AutoHeight { get; set; }
    public SortOrder SortBy { get; set; }

    /// <summary>Names of the folders marked as favourite.</summary>
    public List<string> Favorites { get; set; } = new();
    public string Color { get; set; } = "#000000";
    public double Opacity { get; set; } = 0.4;

    /// <summary>Folder mirrored by this fence; null for a regular fence.</summary>
    public string? PortalPath { get; set; }

    public bool IsRecycleBin { get; set; }
}
