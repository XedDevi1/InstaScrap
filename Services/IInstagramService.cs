using InstagramScraper.Models;

namespace InstagramScraper.Services;

/// <summary>
/// Defines the contract for Instagram automation operations.
/// </summary>
public interface IInstagramService : IAsyncDisposable
{
    /// <summary>
    /// Initializes Playwright and launches a browser instance.
    /// Optionally restores a previous session from saved cookies.
    /// </summary>
    Task InitializeAsync();

    /// <summary>
    /// Authenticates with Instagram using the provided credentials.
    /// Handles common post-login prompts (Save Login Info, Notifications).
    /// Persists session cookies for future reuse.
    /// </summary>
    Task AuthenticateAsync(string username, string password);

    /// <summary>
    /// Navigates to the target user's profile and scrapes profile data.
    /// </summary>
    Task<ProfileData> ScrapeProfileAsync(string targetUsername);

    /// <summary>
    /// Saves the profile data to both JSON and human-readable .txt files.
    /// Thread-safe implementation using SemaphoreSlim.
    /// </summary>
    Task SaveProfileAsync(ProfileData profile, string outputDirectory);

    /// <summary>
    /// Extracts the list of follower usernames for the given profile.
    /// Opens the followers modal and scrolls through all entries.
    /// </summary>
    Task<HashSet<string>> GetFollowersAsync(string targetUsername);

    /// <summary>
    /// Extracts the list of following usernames for the given profile.
    /// Opens the following modal and scrolls through all entries.
    /// </summary>
    Task<HashSet<string>> GetFollowingAsync(string targetUsername);

    /// <summary>
    /// Compares two profiles and returns their mutual followers and following.
    /// </summary>
    Task<ComparisonResult> CompareProfilesAsync(string userA, string userB);

    /// <summary>
    /// Saves a comparison result to both JSON and human-readable .txt files.
    /// </summary>
    Task SaveComparisonAsync(ComparisonResult result, string outputDirectory);
}
