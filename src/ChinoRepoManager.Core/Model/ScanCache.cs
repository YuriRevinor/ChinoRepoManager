namespace ChinoRepoManager.Core.Model;

/// <summary>Last discovery and status results, stored as cache.json so the list shows at once on start.</summary>
public sealed class ScanCache
{
    public int Version { get; set; } = 1;
    public DateTime SavedAt { get; set; }
    public List<RepoEntry> Repos { get; set; } = [];
    public Dictionary<string, RepoStatus> Statuses { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
