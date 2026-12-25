namespace ChinoRepoManager.Core.Config;

/// <summary>One tag changing its path; <paramref name="Merges"/>: a tag with the new path exists and takes it over.</summary>
public sealed record TagMoveStep(string From, string To, bool Merges);

/// <summary>Moves a tag to another level or under another top-level tag, together with everything that refers to it.</summary>
public static class TagMove
{
    /// <param name="newParent">Top-level tag to move under; null to make the tag top-level.</param>
    public static bool CanMove(AppConfig config, string path, string? newParent)
    {
        if (config.FindTag(path) is not { } tag) return false;
        if (newParent is null) return !tag.IsTopLevel;
        return config.FindTag(newParent) is { IsTopLevel: true } parent && parent != tag &&
               !TagPath.Comparer.Equals(tag.Parent, parent.Name);
    }

    /// <summary>
    /// What a move would do, without doing it. A top-level tag takes its second-level tags along, all side by
    /// side under the new parent. Empty when the move is not possible.
    /// </summary>
    public static IReadOnlyList<TagMoveStep> Plan(AppConfig config, string path, string? newParent)
    {
        if (!CanMove(config, path, newParent)) return [];
        var tag = config.FindTag(path)!;
        var parent = newParent is null ? null : config.FindTag(newParent)!.Name;
        List<TagDefinition> moving = [tag];
        if (tag.IsTopLevel) moving.AddRange(config.Tags.Where(t => TagPath.Comparer.Equals(t.Parent, tag.Name)));

        var taken = config.Tags.Except(moving).Select(t => t.Path).ToHashSet(TagPath.Comparer);
        var steps = new List<TagMoveStep>();
        foreach (var t in moving)
        {
            var to = TagPath.Combine(parent, t.Name);
            steps.Add(new TagMoveStep(t.Path, to, !taken.Add(to)));
        }
        return steps;
    }

    public static void Apply(AppConfig config, IReadOnlyList<TagMoveStep> steps)
    {
        // Look all of them up first: a definition's path changes with its parent.
        var tags = steps.Select(s => (Step: s, Tag: config.FindTag(s.From))).ToList();
        foreach (var (step, tag) in tags)
        {
            if (tag is null) continue;
            if (step.Merges) config.Tags.Remove(tag);
            else tag.Parent = TagPath.Split(step.To).Parent;
        }
        config.RenameTagRefs(steps.ToDictionary(s => s.From, s => s.To, TagPath.Comparer));
        config.Ui.CollapsedTags.RemoveAll(t => config.FindTag(t) is not { IsTopLevel: true });
    }
}
