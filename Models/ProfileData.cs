namespace InstagramScraper.Models;

/// <summary>
/// Immutable record representing the scraped Instagram profile data.
/// </summary>
public sealed record ProfileData
{
    public string Username { get; init; } = string.Empty;
    public string FullName { get; init; } = string.Empty;
    public string Bio { get; init; } = string.Empty;
    public string ExternalUrl { get; init; } = string.Empty;
    public string PostCount { get; init; } = "0";
    public string FollowerCount { get; init; } = "0";
    public string FollowingCount { get; init; } = "0";
    public string ProfilePictureUrl { get; init; } = string.Empty;
    public DateTime ScrapedAtUtc { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Returns a human-readable text representation of the profile.
    /// </summary>
    public string ToReadableText()
    {
        var separator = new string('═', 50);
        return $"""
        {separator}
           INSTAGRAM PROFILE REPORT
        {separator}

        Username       : @{Username}
        Full Name      : {FullName}
        Bio            : {Bio}
        External URL   : {(string.IsNullOrWhiteSpace(ExternalUrl) ? "N/A" : ExternalUrl)}

        ── Statistics ──────────────────────────────
        Posts          : {PostCount}
        Followers      : {FollowerCount}
        Following      : {FollowingCount}

        ── Media ───────────────────────────────────
        Profile Pic    : {ProfilePictureUrl}

        ── Metadata ────────────────────────────────
        Scraped At     : {ScrapedAtUtc:yyyy-MM-dd HH:mm:ss} UTC

        {separator}
        """;
    }
}
