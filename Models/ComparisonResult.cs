namespace InstagramScraper.Models;

/// <summary>
/// Result of comparing two Instagram profiles' followers and following lists.
/// </summary>
public sealed record ComparisonResult
{
    public string UserA { get; init; } = string.Empty;
    public string UserB { get; init; } = string.Empty;
    public List<string> MutualFollowers { get; init; } = [];
    public List<string> MutualFollowing { get; init; } = [];
    public int UserAFollowersCount { get; init; }
    public int UserAFollowingCount { get; init; }
    public int UserBFollowersCount { get; init; }
    public int UserBFollowingCount { get; init; }
    public DateTime ComparedAtUtc { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Returns a human-readable comparison report.
    /// </summary>
    public string ToReadableText()
    {
        var separator = new string('═', 55);
        var lines = new List<string>
        {
            separator,
            "   MUTUAL FOLLOWERS & FOLLOWING REPORT",
            separator,
            "",
            $"  Compared: @{UserA}  ↔  @{UserB}",
            "",
            $"  @{UserA}: {UserAFollowersCount} followers, {UserAFollowingCount} following",
            $"  @{UserB}: {UserBFollowersCount} followers, {UserBFollowingCount} following",
            "",
            $"  ── Mutual Followers ({MutualFollowers.Count}) ──────────────────",
        };

        if (MutualFollowers.Count == 0)
        {
            lines.Add("    (none found)");
        }
        else
        {
            for (var i = 0; i < MutualFollowers.Count; i++)
                lines.Add($"    {i + 1,3}. @{MutualFollowers[i]}");
        }

        lines.Add("");
        lines.Add($"  ── Mutual Following ({MutualFollowing.Count}) ──────────────────");

        if (MutualFollowing.Count == 0)
        {
            lines.Add("    (none found)");
        }
        else
        {
            for (var i = 0; i < MutualFollowing.Count; i++)
                lines.Add($"    {i + 1,3}. @{MutualFollowing[i]}");
        }

        lines.Add("");
        lines.Add($"  Compared At: {ComparedAtUtc:yyyy-MM-dd HH:mm:ss} UTC");
        lines.Add(separator);

        return string.Join(Environment.NewLine, lines);
    }
}
