# 📷 Instagram Profile Scraper

A modular, resilient Instagram profile scraper built with **.NET 8**, **Playwright** (headless Chromium), and **Polly** retry policies.  
Scrape any public Instagram profile's metadata — followers, posts, bio, profile picture, and more — directly from your terminal.

---

## 📋 Table of Contents

- [Features](#-features)
- [Tech Stack](#-tech-stack)
- [Project Structure](#-project-structure)
- [Prerequisites](#-prerequisites)
- [Installation](#-installation)
- [Configuration](#-configuration)
- [Usage](#-usage)
  - [Method 1 — Session Cookies (Recommended)](#method-1--session-cookies-recommended)
  - [Method 2 — Username & Password Login](#method-2--username--password-login)
- [Output Formats](#-output-formats)
- [Architecture](#-architecture)
- [Troubleshooting](#-troubleshooting)
- [Disclaimer](#-disclaimer)

---

## ✨ Features

| Feature | Description |
|---|---|
| **Headless Scraping** | Runs Chromium in headless mode via Playwright — no visible browser window |
| **Session Persistence** | Saves & reloads cookies from `session.json` to skip repeated logins |
| **2FA Support** | Detects two-factor authentication prompts and asks for your code in the console |
| **Polly Retry Policies** | 3 retries with exponential back-off (2s → 4s → 8s) for transient failures |
| **Dual Output** | Saves results as both `.json` (structured) and `.txt` (human-readable) |
| **Interactive Console** | Scrape multiple profiles in one session — just type the next username |
| **Thread-Safe File I/O** | Uses `SemaphoreSlim` to ensure safe concurrent file writes |
| **Password Masking** | Password input is masked with `*` characters in the terminal |
| **Debug Screenshots** | Automatically saves screenshots to `debug/` when login issues are detected |

---

## 🛠 Tech Stack

| Package | Version | Purpose |
|---|---|---|
| `.NET` | 8.0 (LTS) | Runtime & framework |
| `Microsoft.Playwright` | 1.58.0 | Headless browser automation |
| `Polly` | 8.6.6 | Retry / resilience policies |
| `Microsoft.Extensions.Logging` | 10.0.5 | Structured logging |
| `Microsoft.Extensions.Logging.Console` | 10.0.5 | Console log output |
| `Microsoft.Extensions.Configuration.Json` | 10.0.5 | JSON-based configuration |

---

## 📁 Project Structure

```
InstagramScraper/
├── InstagramScraper.csproj    # Project file with NuGet packages
├── appsettings.json           # Configuration (credentials, output dir)
├── session.json               # 🔒 Saved browser cookies (auto-generated)
├── Program.cs                 # Entry point — interactive console loop
├── README.md                  # ← You are here
│
├── Models/
│   └── ProfileData.cs         # Immutable record for scraped profile data
│
├── Services/
│   ├── IInstagramService.cs   # Service interface (contract)
│   └── InstagramScraperService.cs  # Full Playwright implementation
│
├── output/                    # 📂 Scraped profiles saved here
│   ├── cristiano_20260405_204534.json
│   └── cristiano_20260405_204534.txt
│
└── debug/                     # 📂 Debug screenshots (auto-generated)
```

---

## 📝 Prerequisites

Before you begin, ensure you have:

1. **[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)** (or later) installed
   ```bash
   dotnet --version
   # Should output: 8.0.x or higher
   ```

2. **A valid Instagram account** — required for authentication (Instagram blocks unauthenticated profile views)

3. **Windows, macOS, or Linux** — Playwright supports all major operating systems

---

## 🚀 Installation

### 1. Clone or download the project

```bash
cd "d:\Instagramm parser"
```

### 2. Restore NuGet packages

```bash
dotnet restore
```

### 3. Build the project

```bash
dotnet build
```

### 4. Install Playwright browsers

This downloads the Chromium browser binary that Playwright uses:

```bash
# Windows (PowerShell)
pwsh bin\Debug\net8.0\playwright.ps1 install chromium

# macOS / Linux
npx playwright install chromium
```

> **Note:** This only needs to be done once. The browser is cached locally.

---

## ⚙ Configuration

Edit `appsettings.json` to pre-configure your credentials and output directory:

```json
{
  "Instagram": {
    "Username": "YOUR_USERNAME_HERE",
    "Password": "YOUR_PASSWORD_HERE"
  },
  "Output": {
    "Directory": "output"
  }
}
```

| Key | Description | Default |
|---|---|---|
| `Instagram:Username` | Your Instagram username | *(prompted at runtime)* |
| `Instagram:Password` | Your Instagram password | *(prompted at runtime)* |
| `Output:Directory` | Folder where scraped data is saved | `output` |

> **💡 Tip:** If you leave the placeholders (`YOUR_USERNAME_HERE`), the app will prompt you for credentials at runtime with masked password input.

---

## 📖 Usage

### Starting the App

```bash
dotnet run
```

You'll see the welcome banner:

```
╔══════════════════════════════════════════════════╗
║         📷  Instagram Profile Scraper            ║
║         ─────────────────────────────            ║
║    Powered by Playwright • Polly • .NET 8        ║
╚══════════════════════════════════════════════════╝
```

---

### Method 1 — Session Cookies (Recommended)

This method bypasses the login flow entirely by using pre-saved browser cookies. **This is the most reliable approach** since Instagram's login page has strong anti-automation measures and may require 2FA.

#### Step 1: Obtain cookies from your browser

1. Open your regular browser (Chrome, Firefox, Edge)
2. Log into [instagram.com](https://www.instagram.com) normally
3. Open **Developer Tools** → **Application** tab → **Cookies** → `https://www.instagram.com`
4. Copy the following cookie values:

| Cookie Name | Required | Description |
|---|---|---|
| `sessionid` | ✅ **Yes** | Your session identifier |
| `ds_user_id` | ✅ **Yes** | Your user ID |
| `csrftoken` | ✅ **Yes** | CSRF protection token |
| `mid` | Recommended | Machine identifier |
| `ig_did` | Recommended | Device identifier |
| `datr` | Recommended | Browser identifier |
| `rur` | Optional | Region routing |

#### Step 2: Create `session.json`

Create a `session.json` file in the project root with this structure:

```json
[
  {
    "name": "sessionid",
    "value": "YOUR_SESSION_ID_VALUE",
    "domain": ".instagram.com",
    "path": "/",
    "httpOnly": true,
    "secure": true,
    "sameSite": "None"
  },
  {
    "name": "ds_user_id",
    "value": "YOUR_USER_ID",
    "domain": ".instagram.com",
    "path": "/",
    "httpOnly": false,
    "secure": true,
    "sameSite": "None"
  },
  {
    "name": "csrftoken",
    "value": "YOUR_CSRF_TOKEN",
    "domain": ".instagram.com",
    "path": "/",
    "httpOnly": false,
    "secure": true,
    "sameSite": "None"
  },
  {
    "name": "mid",
    "value": "YOUR_MID_VALUE",
    "domain": ".instagram.com",
    "path": "/",
    "httpOnly": true,
    "secure": true,
    "sameSite": "None"
  },
  {
    "name": "ig_did",
    "value": "YOUR_IG_DID_VALUE",
    "domain": ".instagram.com",
    "path": "/",
    "httpOnly": true,
    "secure": true,
    "sameSite": "None"
  },
  {
    "name": "datr",
    "value": "YOUR_DATR_VALUE",
    "domain": ".instagram.com",
    "path": "/",
    "httpOnly": true,
    "secure": true,
    "sameSite": "None"
  }
]
```

> Replace every `YOUR_..._VALUE` with the actual cookie value from your browser.

#### Step 3: Run the scraper

```bash
dotnet run
```

The app will detect `session.json` and skip login:

```
✔ Found saved session (session.json). Skipping login.
Verifying session…

Enter target profile username (or 'exit' to quit): cristiano
```

---

### Method 2 — Username & Password Login

If you don't have a `session.json` file, the app will fall back to automated login:

1. Run `dotnet run`
2. Enter your Instagram username when prompted
3. Enter your password (masked with `*` characters)
4. If Instagram requires **2FA**, the app will:
   - Detect the verification code prompt
   - Ask you to enter the code in the terminal
5. After successful login, cookies are saved to `session.json` automatically

```
Instagram Username: your_username
Instagram Password: ********
```

> **⚠ Note:** Instagram's login page uses aggressive anti-bot measures. If automated login fails repeatedly, use **Method 1** instead.

---

### Scraping Profiles

Once authenticated (by either method), you enter the interactive loop:

```
Enter target profile username (or 'exit' to quit): cristiano
```

- Type any Instagram **username** (without `@`, though `@cristiano` also works)
- The scraper navigates to the profile, waits for the page to hydrate, and extracts data
- Results are displayed in the console and saved to the `output/` folder
- Type another username to scrape more profiles, or type `exit` to quit

#### Example session:

```
Enter target profile username (or 'exit' to quit): cristiano

══════════════════════════════════════════════════
   INSTAGRAM PROFILE REPORT
══════════════════════════════════════════════════

Username       : @cristiano
Full Name      : Cristiano Ronaldo
Bio            :
External URL   : N/A

── Statistics ──────────────────────────────
Posts          : 4,035
Followers      : 673M
Following      : 643

── Media ───────────────────────────────────
Profile Pic    : https://scontent-waw2-1.cdninstagram.com/...

── Metadata ────────────────────────────────
Scraped At     : 2026-04-05 20:45:34 UTC

══════════════════════════════════════════════════

✔ Profile saved to ./output/

Enter target profile username (or 'exit' to quit): exit

Exiting… Goodbye! 👋
```

---

## 📄 Output Formats

Each scraped profile generates **two files** in the `output/` directory:

### JSON Output

**Filename:** `{username}_{yyyyMMdd_HHmmss}.json`

```json
{
  "username": "cristiano",
  "fullName": "Cristiano Ronaldo",
  "bio": "",
  "externalUrl": "",
  "postCount": "4,035",
  "followerCount": "673M",
  "followingCount": "643",
  "profilePictureUrl": "https://scontent-waw2-1.cdninstagram.com/...",
  "scrapedAtUtc": "2026-04-05T20:45:34.583607Z"
}
```

### TXT Output

**Filename:** `{username}_{yyyyMMdd_HHmmss}.txt`

A human-readable report with labeled fields (see the console example above).

---

## 🏗 Architecture

### Interface-Driven Design

```
IInstagramService (interface)
    │
    ├── InitializeAsync()       → Launches Playwright, loads cookies
    ├── AuthenticateAsync()     → Login with credentials, handle 2FA
    ├── ScrapeProfileAsync()    → Navigate & extract profile data
    ├── SaveProfileAsync()      → Write JSON + TXT files
    └── DisposeAsync()          → Cleanup browser resources
    │
    └── InstagramScraperService (implementation)
```

### Data Flow

```
┌──────────────┐     ┌───────────────┐     ┌──────────────┐
│  Program.cs  │────▶│ IInstagram    │────▶│  ProfileData │
│  (Console)   │     │   Service     │     │   (Record)   │
└──────────────┘     └───────────────┘     └──────┬───────┘
                            │                      │
                     ┌──────▼───────┐        ┌─────▼──────┐
                     │  Playwright  │        │  output/   │
                     │  (Chromium)  │        │  .json     │
                     └──────────────┘        │  .txt      │
                                             └────────────┘
```

### Key Design Decisions

| Decision | Rationale |
|---|---|
| `record` for `ProfileData` | Immutability, value equality, concise syntax |
| JavaScript DOM evaluation | Instagram's CSS classes are obfuscated & change often; JS extraction is more reliable |
| Polly `WaitAndRetryAsync` | Instagram often has transient timeouts & load delays |
| `SemaphoreSlim` for file writes | Thread safety if extended to concurrent scraping |
| Session cookie persistence | Avoids repeated logins and 2FA challenges |
| Dual output (.json + .txt) | JSON for programmatic use, TXT for human readability |

---

## 🔧 Troubleshooting

### Session expired

**Symptom:** Scraping fails with redirect to login page.  
**Fix:** Delete `session.json` and obtain fresh cookies from your browser.

```bash
del session.json
# Then re-create it using Method 1
```

### Login timeout

**Symptom:** `Timeout 15000ms exceeded` when trying to log in.  
**Fix:** Instagram's login page has aggressive anti-bot detection. Use **Method 1** (session cookies) instead.

### Selectors not finding data

**Symptom:** Stats or bio show as `0` or empty even though the profile has data.  
**Fix:** Instagram occasionally changes their DOM structure. Check the `debug/` folder for screenshots. You may need to update the JavaScript selectors in `InstagramScraperService.cs`.

### Playwright browser not found

**Symptom:** `Browser not found` error on startup.  
**Fix:** Run the browser install command:

```bash
pwsh bin\Debug\net8.0\playwright.ps1 install chromium
```

### Rate limiting

**Symptom:** Multiple consecutive requests fail.  
**Fix:** Instagram may rate-limit your account. Wait a few minutes between scraping sessions. The Polly retry policy handles transient failures automatically.

---

## ⚠ Disclaimer

> This tool is provided **for educational and research purposes only**.  
> Automated scraping of Instagram may violate their [Terms of Service](https://help.instagram.com/581066165581870).  
> Use responsibly and at your own risk. The authors are not responsible for any misuse or consequences arising from the use of this software.  
> **Never store credentials in plain text in production environments.** Use a secrets manager or environment variables.
