using System.Text.Json;
using System.Text.RegularExpressions;
using InstagramScraper.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Playwright;
using Polly;
using Polly.Retry;

namespace InstagramScraper.Services;

/// <summary>
/// Playwright-based Instagram scraper with Polly resilience policies.
/// Implements <see cref="IInstagramService"/> for a clean, testable design.
/// </summary>
public sealed partial class InstagramScraperService : IInstagramService
{
    // ── Constants ────────────────────────────────────────────────────
    private const string InstagramLoginUrl = "https://www.instagram.com/accounts/login/";
    private const string InstagramBaseUrl = "https://www.instagram.com";
    private const string SessionFilePath = "session.json";
    private const int DefaultTimeoutMs = 15_000;
    private const int MaxRetries = 3;

    // ── Dependencies ─────────────────────────────────────────────────
    private readonly ILogger<InstagramScraperService> _logger;
    private readonly SemaphoreSlim _fileLock = new(1, 1);
    private readonly AsyncRetryPolicy _retryPolicy;

    // ── Playwright state ─────────────────────────────────────────────
    private IPlaywright? _playwright;
    private IBrowser? _browser;
    private IBrowserContext? _context;
    private IPage? _page;

    public InstagramScraperService(ILogger<InstagramScraperService> logger)
    {
        _logger = logger;

        // Polly: exponential back-off (2s, 4s, 8s) on any exception
        _retryPolicy = Policy
            .Handle<Exception>()
            .WaitAndRetryAsync(
                MaxRetries,
                retryAttempt => TimeSpan.FromSeconds(Math.Pow(2, retryAttempt)),
                onRetry: (exception, timeSpan, retryCount, _) =>
                {
                    _logger.LogWarning(
                        "Retry {RetryCount}/{MaxRetries} after {Delay}s — {Error}",
                        retryCount, MaxRetries, timeSpan.TotalSeconds, exception.Message);
                });
    }

    // ═══════════════════════════════════════════════════════════════════
    //  INITIALIZATION
    // ═══════════════════════════════════════════════════════════════════

    public async Task InitializeAsync()
    {
        _logger.LogInformation("Initializing Playwright…");

        _playwright = await Playwright.CreateAsync();
        _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
        {
            Headless = true,
            Args = new[]
            {
                "--disable-blink-features=AutomationControlled",
                "--no-sandbox"
            }
        });

        // Attempt to restore a previous session
        if (File.Exists(SessionFilePath))
        {
            _logger.LogInformation("Restoring session from {File}…", SessionFilePath);
            try
            {
                var cookiesJson = await File.ReadAllTextAsync(SessionFilePath);
                var dtos = JsonSerializer.Deserialize<List<CookieDto>>(cookiesJson,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                _context = await _browser.NewContextAsync(new BrowserNewContextOptions
                {
                    UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
                                "AppleWebKit/537.36 (KHTML, like Gecko) " +
                                "Chrome/120.0.0.0 Safari/537.36",
                    ViewportSize = new ViewportSize { Width = 1920, Height = 1080 }
                });

                if (dtos is { Count: > 0 })
                {
                    var cookies = dtos.Select(d => d.ToPlaywrightCookie()).ToList();
                    await _context.AddCookiesAsync(cookies);
                    _logger.LogInformation("Restored {Count} cookies from session.", cookies.Count);
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Failed to restore session: {Error}. Starting fresh.", ex.Message);
                _context = null;
            }
        }

        _context ??= await _browser.NewContextAsync(new BrowserNewContextOptions
        {
            UserAgent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) " +
                        "AppleWebKit/537.36 (KHTML, like Gecko) " +
                        "Chrome/120.0.0.0 Safari/537.36",
            ViewportSize = new ViewportSize { Width = 1920, Height = 1080 }
        });

        _page = await _context.NewPageAsync();
        _page.SetDefaultTimeout(DefaultTimeoutMs);

        _logger.LogInformation("Playwright initialized successfully.");
    }

    // ═══════════════════════════════════════════════════════════════════
    //  AUTHENTICATION
    // ═══════════════════════════════════════════════════════════════════

    public async Task AuthenticateAsync(string username, string password)
    {
        if (_page is null) throw new InvalidOperationException("Call InitializeAsync first.");

        await _retryPolicy.ExecuteAsync(async () =>
        {
            _logger.LogInformation("Navigating to Instagram login page…");
            await _page.GotoAsync(InstagramLoginUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.DOMContentLoaded,
                Timeout = 60_000
            });

            // Wait for the page to fully settle
            _logger.LogInformation("Waiting for page to stabilize…");
            await _page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions
            {
                Timeout = 30_000
            });

            // Accept cookie consent if present — this can cause a full page re-render
            var cookieDismissed = false;
            cookieDismissed |= await DismissDialogReturnAsync("button:has-text('Allow essential and optional cookies')", "cookie consent");
            cookieDismissed |= await DismissDialogReturnAsync("button:has-text('Allow all cookies')", "cookie consent (alt)");
            cookieDismissed |= await DismissDialogReturnAsync("button:has-text('Decline optional cookies')", "cookie consent (decline)");

            // After cookie consent, Instagram re-renders — wait for the page to settle again
            if (cookieDismissed)
            {
                _logger.LogInformation("Cookie consent dismissed. Waiting for page re-render…");
                await _page.WaitForTimeoutAsync(3000);
                await _page.WaitForLoadStateAsync(LoadState.NetworkIdle, new PageWaitForLoadStateOptions
                {
                    Timeout = 30_000
                });
            }

            // Try to find the login form — with a reload fallback
            var usernameInput = _page.Locator("input[name='username']");
            var isInputVisible = false;

            try
            {
                await usernameInput.WaitForAsync(new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = 10_000
                });
                isInputVisible = true;
            }
            catch (TimeoutException)
            {
                _logger.LogWarning("Login form not found after cookie consent. Reloading page…");

                // Save a debug screenshot
                await SaveDebugScreenshotAsync("debug_before_reload");

                await _page.ReloadAsync(new PageReloadOptions
                {
                    WaitUntil = WaitUntilState.NetworkIdle,
                    Timeout = 30_000
                });
                await _page.WaitForTimeoutAsync(2000);
            }

            if (!isInputVisible)
            {
                // Second attempt after reload
                _logger.LogInformation("Searching for login form after reload…");
                await usernameInput.WaitForAsync(new LocatorWaitForOptions
                {
                    State = WaitForSelectorState.Visible,
                    Timeout = 30_000
                });
            }

            // Fill credentials
            _logger.LogInformation("Entering credentials for @{Username}…", username);
            await usernameInput.FillAsync(username);

            var passwordInput = _page.Locator("input[name='password']");
            await passwordInput.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 10_000
            });
            await passwordInput.FillAsync(password);

            // Click Log In
            var loginButton = _page.Locator("button[type='submit']");
            await loginButton.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 10_000
            });
            await loginButton.ClickAsync();

            _logger.LogInformation("Login submitted. Waiting for navigation…");
            await _page.WaitForURLAsync(url => !url.Contains("/accounts/login"), new PageWaitForURLOptions
            {
                Timeout = 60_000
            });
        });

        // ── Handle post-login prompts ──────────────────────────────

        // Short wait for any post-login dialogs to appear
        await _page!.WaitForTimeoutAsync(3000);

        // 2FA challenge detection
        await Handle2FAAsync();

        // "Save Your Login Info?" prompt
        await DismissDialogAsync("button:has-text('Not Now')", "Save Login Info prompt");
        await DismissDialogAsync("button:has-text('Not now')", "Save Login Info prompt (alt)");

        // "Turn on Notifications?" prompt
        await DismissDialogAsync("button:has-text('Not Now')", "Notifications prompt");
        await DismissDialogAsync("button:has-text('Not now')", "Notifications prompt (alt)");

        // Persist cookies
        await SaveSessionAsync();

        _logger.LogInformation("Authentication completed and session saved.");
    }

    // ═══════════════════════════════════════════════════════════════════
    //  SCRAPING
    // ═══════════════════════════════════════════════════════════════════

    public async Task<ProfileData> ScrapeProfileAsync(string targetUsername)
    {
        if (_page is null) throw new InvalidOperationException("Call InitializeAsync first.");

        ProfileData profile = new();

        await _retryPolicy.ExecuteAsync(async () =>
        {
            var profileUrl = $"{InstagramBaseUrl}/{targetUsername}/";
            _logger.LogInformation("Navigating to {Url}…", profileUrl);

            await _page.GotoAsync(profileUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.NetworkIdle,
                Timeout = 30_000
            });

            // Wait for the profile header to hydrate
            _logger.LogInformation("Waiting for profile header to load…");
            await _page.WaitForSelectorAsync("header section", new PageWaitForSelectorOptions
            {
                Timeout = DefaultTimeoutMs
            });

            // Stabilization delay for JS hydration
            await _page.WaitForTimeoutAsync(2500);

            // ── Extract profile data via JavaScript for reliability ──
            // Instagram DOM: header > section[1] > div[0] has children:
            //   [0] = username row, [1] = full name, [2] = stats row
            // header > section[1] > div[1] = bio/links section

            _logger.LogInformation("Extracting profile data…");

            // Full Name
            var fullName = await EvalProfileJsAsync(
                @"(() => {
                    const sections = document.querySelectorAll('header section');
                    if (sections.length < 2) return '';
                    const infoCol = sections[1].querySelector(':scope > div > div:nth-child(2)');
                    return infoCol?.innerText?.trim() || '';
                })()", "Full Name");

            // Stats via link-based selectors (most reliable)
            var followers = await EvalProfileJsAsync(
                @"document.querySelector('a[href$=""/followers/""]')?.innerText?.trim() || ''",
                "Followers");
            var following = await EvalProfileJsAsync(
                @"document.querySelector('a[href$=""/following/""]')?.innerText?.trim() || ''",
                "Following");

            // Posts: first stat div in the stats row (no link for posts)
            var posts = await EvalProfileJsAsync(
                @"(() => {
                    const sections = document.querySelectorAll('header section');
                    if (sections.length < 2) return '';
                    const statsRow = sections[1].querySelector(':scope > div > div:nth-child(3)');
                    if (!statsRow) return '';
                    const firstStat = statsRow.querySelector(':scope > div:first-child');
                    return firstStat?.innerText?.trim() || '';
                })()", "Posts");

            // Clean stats text: extract just the number portion
            posts = CleanStatValue(posts);
            followers = CleanStatValue(followers);
            following = CleanStatValue(following);

            // Fallback: og:description meta tag
            if (string.IsNullOrWhiteSpace(posts) || string.IsNullOrWhiteSpace(followers))
            {
                _logger.LogWarning("Primary stats extraction incomplete. Trying og:description fallback…");
                posts = string.IsNullOrWhiteSpace(posts)
                    ? (await GetMetaContentAsync("property", "og:description", @"([\d,.]+[KkMm]?)\s+Posts?") ?? "0")
                    : posts;
                followers = string.IsNullOrWhiteSpace(followers)
                    ? (await GetMetaContentAsync("property", "og:description", @"([\d,.]+[KkMm]?)\s+Followers?") ?? "0")
                    : followers;
                following = string.IsNullOrWhiteSpace(following)
                    ? (await GetMetaContentAsync("property", "og:description", @"([\d,.]+[KkMm]?)\s+Following") ?? "0")
                    : following;
            }

            // Bio / links section (section[1] > div[1])
            var bio = await EvalProfileJsAsync(
                @"(() => {
                    const sections = document.querySelectorAll('header section');
                    if (sections.length < 2) return '';
                    const children = sections[1].querySelectorAll(':scope > div');
                    if (children.length < 2) return '';
                    return children[1]?.innerText?.trim() || '';
                })()", "Bio");

            // Profile picture URL
            var profilePicUrl = await SafeGetAttributeAsync(
                "header img[alt*='profile picture'], header img[alt*='Profile photo']",
                "src", "Profile Picture URL");

            // External link (from header links that aren't Instagram URLs)
            var externalUrl = await EvalProfileJsAsync(
                @"(() => {
                    const links = document.querySelectorAll('header a[href]');
                    for (const a of links) {
                        const href = a.href || '';
                        if (href && !href.includes('instagram.com') && !href.startsWith('#')) {
                            return href;
                        }
                    }
                    return '';
                })()", "External URL");

            profile = new ProfileData
            {
                Username = targetUsername,
                FullName = fullName ?? string.Empty,
                Bio = bio ?? string.Empty,
                ExternalUrl = externalUrl ?? string.Empty,
                PostCount = posts ?? "0",
                FollowerCount = followers ?? "0",
                FollowingCount = following ?? "0",
                ProfilePictureUrl = profilePicUrl ?? string.Empty,
                ScrapedAtUtc = DateTime.UtcNow
            };
        });

        _logger.LogInformation("Successfully scraped profile @{Username}.", targetUsername);
        return profile;
    }

    // ═══════════════════════════════════════════════════════════════════
    //  PERSISTENCE
    // ═══════════════════════════════════════════════════════════════════

    public async Task SaveProfileAsync(ProfileData profile, string outputDirectory)
    {
        await _fileLock.WaitAsync();
        try
        {
            Directory.CreateDirectory(outputDirectory);

            var safeUsername = SanitizeFilename(profile.Username);
            var timestamp = profile.ScrapedAtUtc.ToString("yyyyMMdd_HHmmss");

            // ── JSON output ──────────────────────────────────────
            var jsonPath = Path.Combine(outputDirectory, $"{safeUsername}_{timestamp}.json");
            var jsonOptions = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
            var json = JsonSerializer.Serialize(profile, jsonOptions);
            await File.WriteAllTextAsync(jsonPath, json);
            _logger.LogInformation("JSON saved → {Path}", jsonPath);

            // ── TXT output ───────────────────────────────────────
            var txtPath = Path.Combine(outputDirectory, $"{safeUsername}_{timestamp}.txt");
            await File.WriteAllTextAsync(txtPath, profile.ToReadableText());
            _logger.LogInformation("TXT  saved → {Path}", txtPath);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    // ═══════════════════════════════════════════════════════════════════
    //  FOLLOWERS / FOLLOWING EXTRACTION
    // ═══════════════════════════════════════════════════════════════════

    public async Task<HashSet<string>> GetFollowersAsync(string targetUsername)
    {
        if (_page is null) throw new InvalidOperationException("Call InitializeAsync first.");

        return await _retryPolicy.ExecuteAsync(async () =>
        {
            // Navigate to profile first
            var profileUrl = $"{InstagramBaseUrl}/{targetUsername}/";
            _logger.LogInformation("Navigating to {Url} for followers extraction…", profileUrl);

            await _page.GotoAsync(profileUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.NetworkIdle,
                Timeout = 30_000
            });
            await _page.WaitForTimeoutAsync(2000);

            // Click the followers link
            var followersLink = _page.Locator($"a[href='/{targetUsername}/followers/']");
            await followersLink.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 10_000
            });
            await followersLink.ClickAsync();
            _logger.LogInformation("Opened followers modal for @{Username}.", targetUsername);

            await _page.WaitForTimeoutAsync(2000);

            // Extract usernames by scrolling the modal
            var usernames = await ScrollAndExtractUsernamesAsync("Followers", targetUsername);

            // Close the modal
            await CloseModalAsync();

            _logger.LogInformation("Extracted {Count} followers from @{Username}.", usernames.Count, targetUsername);
            return usernames;
        });
    }

    public async Task<HashSet<string>> GetFollowingAsync(string targetUsername)
    {
        if (_page is null) throw new InvalidOperationException("Call InitializeAsync first.");

        return await _retryPolicy.ExecuteAsync(async () =>
        {
            // Navigate to profile first
            var profileUrl = $"{InstagramBaseUrl}/{targetUsername}/";
            _logger.LogInformation("Navigating to {Url} for following extraction…", profileUrl);

            await _page.GotoAsync(profileUrl, new PageGotoOptions
            {
                WaitUntil = WaitUntilState.NetworkIdle,
                Timeout = 30_000
            });
            await _page.WaitForTimeoutAsync(2000);

            // Click the following link
            var followingLink = _page.Locator($"a[href='/{targetUsername}/following/']");
            await followingLink.WaitForAsync(new LocatorWaitForOptions
            {
                State = WaitForSelectorState.Visible,
                Timeout = 10_000
            });
            await followingLink.ClickAsync();
            _logger.LogInformation("Opened following modal for @{Username}.", targetUsername);

            await _page.WaitForTimeoutAsync(2000);

            // Extract usernames by scrolling the modal
            var usernames = await ScrollAndExtractUsernamesAsync("Following", targetUsername);

            // Close the modal
            await CloseModalAsync();

            _logger.LogInformation("Extracted {Count} following from @{Username}.", usernames.Count, targetUsername);
            return usernames;
        });
    }

    // ═══════════════════════════════════════════════════════════════════
    //  PROFILE COMPARISON
    // ═══════════════════════════════════════════════════════════════════

    public async Task<ComparisonResult> CompareProfilesAsync(string userA, string userB)
    {
        _logger.LogInformation("Starting comparison between @{UserA} and @{UserB}…", userA, userB);

        // Extract followers and following for User A
        _logger.LogInformation("── Extracting data for @{User} ──", userA);
        var followersA = await GetFollowersAsync(userA);
        await _page!.WaitForTimeoutAsync(1500);
        var followingA = await GetFollowingAsync(userA);
        await _page!.WaitForTimeoutAsync(1500);

        // Extract followers and following for User B
        _logger.LogInformation("── Extracting data for @{User} ──", userB);
        var followersB = await GetFollowersAsync(userB);
        await _page!.WaitForTimeoutAsync(1500);
        var followingB = await GetFollowingAsync(userB);

        // Compute intersections
        var mutualFollowers = followersA.Intersect(followersB).OrderBy(u => u).ToList();
        var mutualFollowing = followingA.Intersect(followingB).OrderBy(u => u).ToList();

        _logger.LogInformation(
            "Comparison complete: {MF} mutual followers, {MFo} mutual following.",
            mutualFollowers.Count, mutualFollowing.Count);

        return new ComparisonResult
        {
            UserA = userA,
            UserB = userB,
            MutualFollowers = mutualFollowers,
            MutualFollowing = mutualFollowing,
            UserAFollowersCount = followersA.Count,
            UserAFollowingCount = followingA.Count,
            UserBFollowersCount = followersB.Count,
            UserBFollowingCount = followingB.Count,
            ComparedAtUtc = DateTime.UtcNow
        };
    }

    public async Task SaveComparisonAsync(ComparisonResult result, string outputDirectory)
    {
        await _fileLock.WaitAsync();
        try
        {
            Directory.CreateDirectory(outputDirectory);

            var safeA = SanitizeFilename(result.UserA);
            var safeB = SanitizeFilename(result.UserB);
            var timestamp = result.ComparedAtUtc.ToString("yyyyMMdd_HHmmss");
            var baseName = $"compare_{safeA}_vs_{safeB}_{timestamp}";

            // ── JSON output ──────────────────────────────────────
            var jsonPath = Path.Combine(outputDirectory, $"{baseName}.json");
            var jsonOptions = new JsonSerializerOptions
            {
                WriteIndented = true,
                PropertyNamingPolicy = JsonNamingPolicy.CamelCase
            };
            var json = JsonSerializer.Serialize(result, jsonOptions);
            await File.WriteAllTextAsync(jsonPath, json);
            _logger.LogInformation("Comparison JSON saved → {Path}", jsonPath);

            // ── TXT output ───────────────────────────────────────
            var txtPath = Path.Combine(outputDirectory, $"{baseName}.txt");
            await File.WriteAllTextAsync(txtPath, result.ToReadableText());
            _logger.LogInformation("Comparison TXT  saved → {Path}", txtPath);
        }
        finally
        {
            _fileLock.Release();
        }
    }

    /// <summary>
    /// Scrolls the currently open followers/following modal dialog
    /// and extracts all visible usernames until no new ones appear.
    /// </summary>
    private async Task<HashSet<string>> ScrollAndExtractUsernamesAsync(string listType, string profileUsername)
    {
        var usernames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var excludedPaths = new HashSet<string> { "explore", "accounts", "p", "reel", "reels", "stories", "direct", profileUsername };

        // JavaScript to extract usernames from the modal dialog
        const string extractJs = """
            (() => {
                const dialog = document.querySelector('div[role="dialog"]');
                if (!dialog) return JSON.stringify([]);
                
                const links = dialog.querySelectorAll('a[href^="/"]');
                const users = new Set();
                links.forEach(a => {
                    const href = a.getAttribute('href');
                    const match = href.match(/^\/([^\/]+)\/$/);
                    if (match) users.add(match[1]);
                });
                return JSON.stringify([...users]);
            })()
            """;

        // JavaScript to scroll the modal dialog
        const string scrollJs = """
            (() => {
                const dialog = document.querySelector('div[role="dialog"]');
                if (!dialog) return false;
                
                // Find the scrollable container inside the dialog
                const divs = dialog.querySelectorAll('div');
                for (const d of divs) {
                    if (d.scrollHeight > d.clientHeight && d.clientHeight > 100) {
                        d.scrollTop = d.scrollHeight;
                        return true;
                    }
                }
                return false;
            })()
            """;

        var previousCount = 0;
        var stableRounds = 0;
        const int maxStableRounds = 3; // Stop after 3 rounds with no new users

        for (var round = 0; round < 100; round++) // safety cap at 100 scroll rounds
        {
            // Extract current usernames
            var json = await _page!.EvaluateAsync<string>(extractJs);
            var found = JsonSerializer.Deserialize<List<string>>(json) ?? [];

            foreach (var user in found)
            {
                if (!excludedPaths.Contains(user))
                    usernames.Add(user);
            }

            _logger.LogInformation("{ListType} @{User}: {Count} usernames extracted (round {Round})…",
                listType, profileUsername, usernames.Count, round + 1);

            if (usernames.Count == previousCount)
            {
                stableRounds++;
                if (stableRounds >= maxStableRounds)
                {
                    _logger.LogInformation("{ListType} extraction complete — no new users after {Rounds} scroll rounds.",
                        listType, maxStableRounds);
                    break;
                }
            }
            else
            {
                stableRounds = 0;
                previousCount = usernames.Count;
            }

            // Scroll down
            var scrolled = await _page.EvaluateAsync<bool>(scrollJs);
            if (!scrolled)
            {
                _logger.LogWarning("Could not find scrollable container in {ListType} modal.", listType);
                break;
            }

            // Wait for new entries to load
            await _page.WaitForTimeoutAsync(1500);
        }

        return usernames;
    }

    /// <summary>
    /// Closes the currently open modal dialog.
    /// </summary>
    private async Task CloseModalAsync()
    {
        try
        {
            // Try pressing Escape to close
            await _page!.Keyboard.PressAsync("Escape");
            await _page.WaitForTimeoutAsync(1000);
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Modal close via Escape failed: {Error}", ex.Message);
        }
    }

    // ═══════════════════════════════════════════════════════════════════
    //  DISPOSAL
    // ═══════════════════════════════════════════════════════════════════

    public async ValueTask DisposeAsync()
    {
        _logger.LogInformation("Shutting down Playwright…");

        if (_page is not null)
            await _page.CloseAsync();
        if (_context is not null)
            await _context.CloseAsync();
        if (_browser is not null)
            await _browser.CloseAsync();

        _playwright?.Dispose();
        _fileLock.Dispose();

        _logger.LogInformation("Cleanup completed.");
    }

    // ═══════════════════════════════════════════════════════════════════
    //  PRIVATE HELPERS
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>
    /// Handles a potential 2FA challenge by prompting the user for a code via the console.
    /// </summary>
    private async Task Handle2FAAsync()
    {
        try
        {
            // Check if a security code input is visible
            var securityCodeInput = _page!.Locator("input[name='verificationCode'], input[name='security_code']");
            var isVisible = await securityCodeInput.IsVisibleAsync();

            if (!isVisible) return;

            _logger.LogWarning("2FA challenge detected! A verification code is required.");
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.Write("\n⚠  Enter your 2FA verification code: ");
            Console.ResetColor();

            var code = Console.ReadLine()?.Trim();
            if (string.IsNullOrWhiteSpace(code))
            {
                _logger.LogError("No 2FA code provided. Authentication may fail.");
                return;
            }

            await securityCodeInput.FillAsync(code);

            // Look for a confirm / submit button
            var confirmButton = _page.Locator("button:has-text('Confirm'), button[type='submit']").First;
            if (await confirmButton.IsVisibleAsync())
                await confirmButton.ClickAsync();

            _logger.LogInformation("2FA code submitted. Waiting for confirmation…");
            await _page.WaitForTimeoutAsync(5000);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("2FA handling skipped or failed: {Error}", ex.Message);
        }
    }

    /// <summary>
    /// Attempts to click a dialog/prompt button if visible. Silently does nothing if not found.
    /// </summary>
    private async Task DismissDialogAsync(string selector, string dialogName)
    {
        try
        {
            var button = _page!.Locator(selector).First;
            if (await button.IsVisibleAsync())
            {
                await button.ClickAsync();
                _logger.LogInformation("Dismissed: {Dialog}", dialogName);
                await _page.WaitForTimeoutAsync(1000);
            }
        }
        catch
        {
            // Not present — that's fine
        }
    }

    /// <summary>
    /// Same as DismissDialogAsync but returns true if a dialog was actually dismissed.
    /// </summary>
    private async Task<bool> DismissDialogReturnAsync(string selector, string dialogName)
    {
        try
        {
            var button = _page!.Locator(selector).First;
            if (await button.IsVisibleAsync())
            {
                await button.ClickAsync();
                _logger.LogInformation("Dismissed: {Dialog}", dialogName);
                await _page.WaitForTimeoutAsync(1500);
                return true;
            }
        }
        catch
        {
            // Not present — that's fine
        }

        return false;
    }

    /// <summary>
    /// Saves a debug screenshot to help diagnose issues.
    /// </summary>
    private async Task SaveDebugScreenshotAsync(string name)
    {
        try
        {
            Directory.CreateDirectory("debug");
            var path = Path.Combine("debug", $"{name}_{DateTime.UtcNow:yyyyMMdd_HHmmss}.png");
            await _page!.ScreenshotAsync(new PageScreenshotOptions
            {
                Path = path,
                FullPage = true
            });
            _logger.LogInformation("Debug screenshot saved → {Path}", path);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Could not save debug screenshot: {Error}", ex.Message);
        }
    }

    /// <summary>
    /// Persists browser context cookies to a JSON file.
    /// </summary>
    private async Task SaveSessionAsync()
    {
        if (_context is null) return;

        try
        {
            var cookies = await _context.CookiesAsync();
            var dtos = cookies.Select(c => new CookieDto
            {
                Name = c.Name,
                Value = c.Value,
                Domain = c.Domain,
                Path = c.Path,
                Expires = c.Expires,
                HttpOnly = c.HttpOnly,
                Secure = c.Secure,
                SameSite = c.SameSite.ToString()
            }).ToList();

            var json = JsonSerializer.Serialize(dtos, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(SessionFilePath, json);
            _logger.LogInformation("Session cookies persisted to {File} ({Count} cookies).", SessionFilePath, dtos.Count);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Failed to save session: {Error}", ex.Message);
        }
    }

    /// <summary>
    /// Safely extracts inner text from a locator. Returns null on failure.
    /// </summary>
    private async Task<string?> SafeGetTextAsync(string selector, string fieldName)
    {
        try
        {
            var element = _page!.Locator(selector).First;
            if (await element.IsVisibleAsync())
            {
                var text = await element.InnerTextAsync();
                return text?.Trim();
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Could not extract {Field}: {Error}", fieldName, ex.Message);
        }

        return null;
    }

    /// <summary>
    /// Safely extracts an attribute from a locator. Returns null on failure.
    /// </summary>
    private async Task<string?> SafeGetAttributeAsync(string selector, string attribute, string fieldName)
    {
        try
        {
            var element = _page!.Locator(selector).First;
            if (await element.IsVisibleAsync())
                return await element.GetAttributeAsync(attribute);
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Could not extract {Field}: {Error}", fieldName, ex.Message);
        }

        return null;
    }

    /// <summary>
    /// Extracts numeric text from a stats list item (e.g., "1,234 posts").
    /// </summary>
    private async Task<string> ExtractStatTextAsync(ILocator element, string fieldName)
    {
        try
        {
            var text = await element.InnerTextAsync();
            // Try to get just the numeric part (supports abbreviations like 1.2M, 54K)
            var match = CountPattern().Match(text ?? string.Empty);
            if (match.Success)
                return match.Groups[1].Value;

            return text?.Trim() ?? "0";
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Could not extract stat {Field}: {Error}", fieldName, ex.Message);
            return "0";
        }
    }

    /// <summary>
    /// Extracts content from a meta tag and applies a regex pattern to find a specific value.
    /// </summary>
    private async Task<string?> GetMetaContentAsync(string attribute, string value, string pattern)
    {
        try
        {
            var meta = _page!.Locator($"meta[{attribute}='{value}']");
            var content = await meta.GetAttributeAsync("content");
            if (content is null) return null;

            var match = Regex.Match(content, pattern);
            return match.Success ? match.Groups[1].Value : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Removes invalid filename characters from a string.
    /// </summary>
    private static string SanitizeFilename(string name)
    {
        var invalidChars = Path.GetInvalidFileNameChars();
        return string.Concat(name.Where(c => !invalidChars.Contains(c)));
    }

    [GeneratedRegex(@"([\d,.\s]+[KkMm]?)")]
    private static partial Regex CountPattern();

    /// <summary>
    /// Evaluates a JavaScript expression on the page and returns the string result.
    /// </summary>
    private async Task<string?> EvalProfileJsAsync(string expression, string fieldName)
    {
        try
        {
            var result = await _page!.EvaluateAsync<string>(expression);
            _logger.LogDebug("JS extracted {Field}: {Value}", fieldName, result);
            return result;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("JS extraction failed for {Field}: {Error}", fieldName, ex.Message);
            return null;
        }
    }

    /// <summary>
    /// Extracts just the numeric/abbreviated value from stat text like "673M followers" → "673M".
    /// </summary>
    private static string? CleanStatValue(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;

        // Remove label words (posts, followers, following)
        var cleaned = Regex.Replace(raw, @"\s*(posts?|followers?|following)\s*", "", RegexOptions.IgnoreCase).Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? raw.Trim() : cleaned;
    }

    // ═══════════════════════════════════════════════════════════════════
    //  COOKIE DTO — simple intermediary for JSON round-tripping
    // ═══════════════════════════════════════════════════════════════════

    /// <summary>
    /// Simple DTO for serializing/deserializing cookies to session.json.
    /// Avoids Playwright's Cookie/BrowserContextCookiesResult type mismatch.
    /// </summary>
    private sealed record CookieDto
    {
        public string Name { get; init; } = string.Empty;
        public string Value { get; init; } = string.Empty;
        public string Domain { get; init; } = string.Empty;
        public string Path { get; init; } = "/";
        public float Expires { get; init; } = -1;
        public bool HttpOnly { get; init; }
        public bool Secure { get; init; }
        public string SameSite { get; init; } = "None";

        public Cookie ToPlaywrightCookie() => new()
        {
            Name = Name,
            Value = Value,
            Domain = Domain,
            Path = Path,
            Expires = Expires,
            HttpOnly = HttpOnly,
            Secure = Secure,
            SameSite = SameSite?.ToLowerInvariant() switch
            {
                "strict" => SameSiteAttribute.Strict,
                "lax" => SameSiteAttribute.Lax,
                "none" => SameSiteAttribute.None,
                _ => SameSiteAttribute.None
            }
        };
    }
}
