# CheatSheet

A lightweight Windows desktop overlay utility that captures a screen region, solves or explains what is inside with AI vision models, and displays the answer near your cursor.

## Features

- **Instant Region Capture**: Global hotkey triggers a subtle, customizable selection box across monitors.
- **Multi-Provider AI Routing**: Supports **Gemini** and **DeepSeek** vision models with optional automatic fallback on errors or rate limits.
- **Stealth Floating Overlay**: Configurable opacity, max width, font size, cursor offset, Dark/Light theme, and transparent text-only mode.
- **History & Logs Dashboard**: Inspect the latest 20 captures, copy answers or full explanations, replay results on the overlay, and filter application logs.
- **DPAPI-Encrypted Secrets**: API keys and the optional GitHub update token are encrypted locally with Windows DPAPI.
- **One-Click Self-Updates**: Check, download, SHA-256 verify, swap, and restart directly from GitHub Releases.

## Default Shortcuts

| Action | Default Shortcut |
| --- | --- |
| Capture screen region | `Ctrl + Alt + C` |
| Dismiss active overlay | `Ctrl + Alt + X` (or `Esc` while active) |

Both global hotkeys can be customized in **Settings → Hotkeys**.

## Download & Run

1. Open the repository's **Releases** page on GitHub.
2. Download `CheatSheet.exe` (self-contained single-file Windows x64 executable — no separate .NET runtime required).
3. Run `CheatSheet.exe`. On first launch, configure at least one AI provider API key in **Settings**.
4. Optionally enable **Start automatically with Windows** in **Settings → Startup**.

## Configuring One-Click Updates (Private Repository)

Because `BitMantis01/CheatSheet` is a private repository, in-app update checks and downloads require a read-only GitHub token:

1. In GitHub, go to **Settings → Developer settings → Personal access tokens → Fine-grained tokens → Generate new token**.
2. Under **Repository access**, select **Only select repositories** → `BitMantis01/CheatSheet`.
3. Under **Repository permissions**, set **Contents** to **Read-only**.
4. Generate and copy the token.
5. In CheatSheet, open **Settings → Updates (GitHub Releases)**:
   - Confirm **GitHub Repository** is `BitMantis01/CheatSheet`.
   - Paste the token into **GitHub Access Token**.
   - Click **Save**.
6. Click **Check for Updates** from the Dashboard header, Settings, or system tray menu. When a token is saved, CheatSheet also performs a quiet background check shortly after startup and highlights the Dashboard button if a newer version is available.

## Building & Testing Locally

Requires the **.NET 8 SDK** on Windows.

```powershell
dotnet restore CheatSheet.sln
dotnet build CheatSheet.sln -c Release
dotnet test tests/CheatSheet.Tests/CheatSheet.Tests.csproj -c Release
```

## Cutting a Release

Push a version tag matching `v*` to trigger the GitHub Actions workflow (`.github/workflows/release.yml`), which runs tests, publishes the single-file `CheatSheet.exe`, generates `CheatSheet.exe.sha256`, and creates the GitHub Release:

```powershell
git tag v1.0.1
git push --tags
```
