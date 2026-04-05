using InstagramScraper.Services;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

// ═══════════════════════════════════════════════════════════════════════
//  Instagram Profile Scraper — Entry Point
//  Lifecycle: Initialize → Authenticate → Prompt → Scrape → Save → Loop
// ═══════════════════════════════════════════════════════════════════════

Console.OutputEncoding = System.Text.Encoding.UTF8;
PrintBanner();

// ── Configuration ────────────────────────────────────────────────────
var config = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
    .Build();

var igUsername = config["Instagram:Username"] ?? string.Empty;
var igPassword = config["Instagram:Password"] ?? string.Empty;
var outputDir = config["Output:Directory"] ?? "output";

// Check if we have a saved session — skip login if so
var hasSession = File.Exists("session.json");

if (hasSession)
{
    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine("  ✔ Found saved session (session.json). Skipping login.");
    Console.ResetColor();
}
else
{
    // Prompt for credentials if not set in config
    if (string.IsNullOrWhiteSpace(igUsername) || igUsername == "YOUR_USERNAME_HERE")
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.Write("  Instagram Username: ");
        Console.ResetColor();
        igUsername = Console.ReadLine()?.Trim() ?? string.Empty;
    }

    if (string.IsNullOrWhiteSpace(igPassword) || igPassword == "YOUR_PASSWORD_HERE")
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.Write("  Instagram Password: ");
        Console.ResetColor();
        igPassword = ReadPassword();
    }

    if (string.IsNullOrWhiteSpace(igUsername) || string.IsNullOrWhiteSpace(igPassword))
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine("\n  ✖ Username and password are required.");
        Console.ResetColor();
        return;
    }
}

// ── Logging ──────────────────────────────────────────────────────────
using var loggerFactory = LoggerFactory.Create(builder =>
{
    builder.SetMinimumLevel(LogLevel.Information);
    builder.AddConsole(options =>
    {
        options.FormatterName = "simple";
    });
});

var logger = loggerFactory.CreateLogger<InstagramScraperService>();

// ── Service Lifecycle ────────────────────────────────────────────────
await using var scraper = new InstagramScraperService(logger);

try
{
    // 1. Initialize (loads session.json cookies if available)
    await scraper.InitializeAsync();

    // 2. Authenticate only if no saved session
    if (!hasSession)
    {
        await scraper.AuthenticateAsync(igUsername, igPassword);
    }
    else
    {
        // Verify session is still valid by navigating to Instagram
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("  Verifying session…");
        Console.ResetColor();
    }

    // 3. Interactive scraping loop
    while (true)
    {
        Console.WriteLine();
        Console.ForegroundColor = ConsoleColor.Green;
        Console.Write("  Enter username (or 'user1 user2' to compare, 'exit' to quit): ");
        Console.ResetColor();

        var input = Console.ReadLine()?.Trim();

        if (string.IsNullOrWhiteSpace(input))
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("  ⚠ Please enter a valid username.");
            Console.ResetColor();
            continue;
        }

        if (input.Equals("exit", StringComparison.OrdinalIgnoreCase) ||
            input.Equals("quit", StringComparison.OrdinalIgnoreCase))
        {
            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("\n  Exiting… Goodbye! 👋");
            Console.ResetColor();
            break;
        }

        // Check if it's a comparison (two usernames separated by space)
        var parts = input.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                         .Select(p => p.TrimStart('@'))
                         .ToArray();

        if (parts.Length == 2)
        {
            // ── COMPARISON MODE ──────────────────────────────────
            try
            {
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine($"\n  🔍 Comparing @{parts[0]} ↔ @{parts[1]}…");
                Console.WriteLine("  This may take a while (scrolling through followers/following lists).\n");
                Console.ResetColor();

                var result = await scraper.CompareProfilesAsync(parts[0], parts[1]);

                // Display results
                Console.ForegroundColor = ConsoleColor.Magenta;
                Console.WriteLine(result.ToReadableText());
                Console.ResetColor();

                // Save
                await scraper.SaveComparisonAsync(result, outputDir);

                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"  ✔ Comparison saved to ./{outputDir}/");
                Console.ResetColor();
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"  ✖ Comparison failed: {ex.Message}");
                Console.ResetColor();
            }
        }
        else
        {
            // ── SINGLE PROFILE SCRAPE ────────────────────────────
            var target = parts[0];

            try
            {
                var profile = await scraper.ScrapeProfileAsync(target);

                Console.ForegroundColor = ConsoleColor.Magenta;
                Console.WriteLine(profile.ToReadableText());
                Console.ResetColor();

                await scraper.SaveProfileAsync(profile, outputDir);

                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"  ✔ Profile saved to ./{outputDir}/");
                Console.ResetColor();
            }
            catch (Exception ex)
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"  ✖ Failed to scrape @{target}: {ex.Message}");
                Console.ResetColor();
            }
        }
    }
}
catch (Exception ex)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"\n  ✖ Fatal error: {ex.Message}");
    Console.ResetColor();
    logger.LogCritical(ex, "Unhandled exception during execution.");
}

// ═══════════════════════════════════════════════════════════════════════
//  Helper Functions
// ═══════════════════════════════════════════════════════════════════════

static void PrintBanner()
{
    Console.ForegroundColor = ConsoleColor.Magenta;
    Console.WriteLine("""

    ╔══════════════════════════════════════════════════╗
    ║         📷  Instagram Profile Scraper            ║
    ║         ─────────────────────────────            ║
    ║    Powered by Playwright • Polly • .NET 8        ║
    ╚══════════════════════════════════════════════════╝
    """);
    Console.ResetColor();
}

/// <summary>
/// Reads a password from the console, masking input with asterisks.
/// </summary>
static string ReadPassword()
{
    var password = new System.Text.StringBuilder();
    while (true)
    {
        var keyInfo = Console.ReadKey(intercept: true);
        if (keyInfo.Key == ConsoleKey.Enter)
        {
            Console.WriteLine();
            break;
        }

        if (keyInfo.Key == ConsoleKey.Backspace && password.Length > 0)
        {
            password.Remove(password.Length - 1, 1);
            Console.Write("\b \b");
        }
        else if (!char.IsControl(keyInfo.KeyChar))
        {
            password.Append(keyInfo.KeyChar);
            Console.Write('*');
        }
    }

    return password.ToString();
}
