<p align="center">
  <img src="docs/media/logo.png" alt="CheatSheet Logo" width="84" />
</p>

<h1 align="center">CheatSheet</h1>

<p align="center">
  <a href="https://dotnet.microsoft.com/download/dotnet/8.0"><img src="https://img.shields.io/badge/.NET-8.0-512BD4?logo=dotnet&logoColor=white" alt=".NET 8" /></a>
  <a href="https://github.com/BitMantis01/CheatSheet/releases/latest"><img src="https://img.shields.io/badge/Windows-10%20%2F%2011%20(x64)-0078D6?logo=windows&logoColor=white" alt="Windows 10/11" /></a>
  <a href="https://github.com/BitMantis01/CheatSheet/releases/latest"><img src="https://img.shields.io/github/v/release/BitMantis01/CheatSheet?label=Release&color=0284C7" alt="Release" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-green.svg" alt="MIT License" /></a>
</p>

A lightweight native Windows desktop study assistant and screen-reference utility that captures any region on your screen, asks an AI vision model to explain or solve what is shown, and displays the result in a clean, click-through overlay beside your cursor.

> [!CAUTION]
> **Academic Integrity & Ethical Use Warning**
>
> CheatSheet is intended strictly as a personal **study assistant, homework review tool, and quick screen-reference utility**. **Do NOT use CheatSheet to cheat on exams, proctored tests, certifications, interviews, or graded assessments.** You are solely responsible for complying with your school, university, employer, testing provider, and platform policies.

---

## What It Is & What It's For

Sometimes you hit a problem, formula, stack trace, or dense diagram on screen where copying text doesn't work or alt-tabbing breaks your focus. CheatSheet gives you a fast, zero-clutter **snip-to-AI overlay** right where you're looking:

- **Studying math, physics, or science:** Snip a worked problem or textbook equation to check your steps and see a clean, concise walkthrough with Unicode math symbols.
- **Understanding unfamiliar code & errors:** Capture a compiler error, terminal output, or snippet inside an image/slide to get a quick explanation without leaving your editor.
- **Reviewing dense diagrams & docs:** Select charts, tables, PDF figures, or UI screenshots to summarize key takeaways on the spot.

---

## Demo in Action

Press `Ctrl + Alt + C`, drag the minimal black dashed selection box around a question, wait for `Thinking…`, and read the answer card right beside your cursor — click-through so it never gets in your way. Press `Esc` to dismiss.

![CheatSheet Demo](docs/media/demo.gif)

---

## Screenshots

### Unified Workspace (History, Logs, Settings & Updates)
Review your past 20 captures, copy final answers or full explanations, replay any result on the overlay, inspect live logs, configure settings, and read formatted release notes from a single dark window with an integrated title bar.

![CheatSheet Dashboard](docs/media/dashboard.png)

### Settings (AI & Routing, Overlay & Selection, Shortcuts & System)
Organized into three clean tabs (`AI & Routing`, `Overlay & Selection`, `Shortcuts & System`) to choose a Prompt Mode, configure Gemini, DeepSeek, or OpenAI-Compatible providers (with quick presets for OpenAI, Groq, OpenRouter, and zero-key local Ollama / LM Studio), test connections inline, manage DPAPI-encrypted API keys, tune overlay appearance and dashed selection box style with live preview, and customize hotkeys and Windows Auto-Startup.

![CheatSheet Settings](docs/media/settings.png)

### Overlay Modes (Solid Card vs. Transparent Text-Only)
Switch between a crisp Solid Dark (or Light) card and a clean Transparent Text-Only overlay depending on what's behind your cursor.

![Overlay Modes](docs/media/overlay-modes.png)

---

## Key Features

- **Native & Lightweight:** Built in C# / .NET 8 WPF (~25–35 MB RAM typical usage) with **zero browser engine** (no Electron or WebView2).
- **Global & Active-Overlay Hotkeys:** Capture any region on any monitor with `Ctrl + Alt + C` and dismiss with `Ctrl + Alt + X` or `Esc`. While an answer overlay is visible, temporary hotkeys let you copy the answer (`Ctrl + Alt + Y`), toggle the explanation (`Ctrl + Alt + E`), or pin/unpin the overlay position (`Ctrl + Alt + P`) — registered only while active so they never hijack shortcuts when idle.
- **5 Prompt Modes:** Switch between **Study Solver**, **Translate**, **Code Explainer**, **Summarize**, and **Custom** directly from the sidebar rail, the system tray `Mode` submenu, or Settings (with configurable Target Language for Translate and custom instructions for Custom mode).
- **Customizable Minimal Selection Box:** Choose outline style (dashed/dotted/solid), color, thickness, opacity, and optional subtle fill with an inline live preview.
- **Click-Through Cursor-Following Overlay:** Pure non-activating, click-through overlay (`WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW`) with configurable opacity, max width, font size, cursor offset, Dark/Light themes, and **Transparent Text-Only** mode.
- **Flexible Main & Fallback AI Routing:** Configure a primary **Gemini**, **DeepSeek**, or **OpenAI-Compatible** vision model (OpenAI, Groq, OpenRouter, or zero-key local Ollama / LM Studio) plus an optional automatic fallback triggered on HTTP 503, rate limits, timeouts, or provider errors. Use the inline **Test** buttons in Settings to verify endpoints and keys before saving.
- **Past-20 History & Live Logs Dashboard:** Browse the last 20 captures, copy answers or explanations with one click, replay past answers on the overlay, and monitor live application logs.
- **Windows Auto-Startup:** Optionally launch quietly minimized to the system tray at Windows sign-in so global hotkeys are immediately ready.
- **One-Click Verified Self-Updater:** Checks GitHub Releases automatically with **no token required**, renders formatted Markdown release notes in-app, downloads the update, validates the PE executable header and **SHA-256 checksum**, swaps in place, and restarts.

---

## Quick Setup (No Coding / No .NET Install Required)

1. **Download `CheatSheet.exe`** from the [Latest Release](https://github.com/BitMantis01/CheatSheet/releases/latest).
   It is a self-contained single-file Windows x64 executable — no separate .NET runtime installation is needed.
2. **Run `CheatSheet.exe`.**
   > **Windows SmartScreen note:** Because `CheatSheet.exe` is an unsigned open-source release, Windows may display *"Windows protected your PC"*. Click **More info → Run anyway** if you trust this repository (you can also verify the SHA-256 checksum published alongside the release or build from source below).
3. **Add an API key in Settings** (the Settings tab opens automatically inside the main window on first launch):
   - **Gemini (free tier available, no credit card required):** Get a key at [Google AI Studio](https://aistudio.google.com), paste it into **Gemini API Key**.
   - **DeepSeek (optional, great as main or fallback):** Get a key at [DeepSeek Platform](https://platform.deepseek.com), paste it into **DeepSeek API Key**.
   - **OpenAI-Compatible (optional, cloud or local):** Pick a quick preset (**OpenAI**, **Groq**, **OpenRouter**, or **Ollama (Local)**) or enter any Chat Completions endpoint URL (e.g. LM Studio). Localhost endpoints work without an API key; click **Test** inline to verify connectivity.
   - Keys are encrypted locally with Windows **DPAPI** before being written to disk.
4. **Capture and review:** Press `Ctrl + Alt + C`, drag over any question or diagram, read the answer and explanation beside your cursor, and press `Esc` to dismiss.

---

## Supported AI Models

| Provider | Model ID | Notes |
| --- | --- | --- |
| **Gemini** | `gemini-4-hydrogen` | Default primary model; fast, accurate multimodal reasoning |
| **Gemini** | `gemini-3.5-flash-lite` | Lightweight preset optimized for speed |
| **Gemini** | `gemma-4-31b-it` | Open-weights multimodal Gemma preset via Gemini API |
| **DeepSeek** | `deepseek-flash` | Default fallback model (also usable as primary) |
| **OpenAI-Compatible** | Quick presets (`OpenAI`, `Groq`, `OpenRouter`, `Ollama (Local)`) | Any Chat Completions vision endpoint, including zero-key local Ollama / LM Studio |

You can also type any compatible custom model ID directly into the **Main** or **Fallback** model combo box in **Settings → AI & Routing**.

---

## Controls & Keyboard Shortcuts

| Action | Default Shortcut | Notes |
| --- | --- | --- |
| Capture screen region | `Ctrl + Alt + C` | Global hotkey; works across monitors (customizable) |
| Dismiss active overlay | `Ctrl + Alt + X` | Global hotkey (customizable) |
| Quick dismiss while active | `Esc` | Intercepted only while selection/overlay is active; untouched when idle |
| Copy answer (active overlay) | `Ctrl + Alt + Y` | Temporary hotkey active only while an answer overlay is shown |
| Toggle explanation (active overlay) | `Ctrl + Alt + E` | Temporary hotkey active only while an answer overlay is shown |
| Pin / unpin position (active overlay) | `Ctrl + Alt + P` | Temporary hotkey active only while an answer overlay is shown |
| Cancel active drag capture | Right-click or `Esc` | Exits selection mode without sending an image |
| Open Dashboard / Settings / Check Updates | Tray icon menu | Right-click the CheatSheet icon in the Windows system tray |

---

## One-Click Updates

Updates work **out of the box with zero configuration** on the public `BitMantis01/CheatSheet` repository:

- Shortly after startup, CheatSheet runs a quiet background check against GitHub Releases (using unauthenticated requests and direct `browser_download_url` downloads) and shows an accent indicator dot on the **Updates** tab in the sidebar if a newer version is available.
- You can also open the **Updates** tab in the sidebar or click **Check for Updates** from the **system tray menu** anytime to check and read formatted Markdown release notes directly in the app.
- Downloaded binaries are verified to be valid Windows PE executables and checked against the release's `CheatSheet.exe.sha256` checksum before swapping and restarting.
- **GitHub Access Token (Optional):** Not needed for the public CheatSheet repo. Only provide a Fine-Grained Personal Access Token (`Contents: Read`) if you point **GitHub Repository** at a private fork or hit GitHub's unauthenticated API rate limit.

---

## Privacy & Security

- **Screenshots stay in memory:** Captured regions are encoded as in-memory PNG bytes and sent straight to your configured AI provider — CheatSheet never saves screenshots to disk.
- **DPAPI-encrypted local secrets:** Your Gemini API key, DeepSeek API key, and optional GitHub token are encrypted with Windows **DPAPI** (bound to your Windows user profile) before being stored.
- **No server-side storage on Gemini:** Requests to the Gemini Interactions API explicitly set `store: false`.
- **Verified HTTPS-only updates:** Update downloads and redirects enforce strict **HTTPS**, strip `Authorization` headers on cross-host redirects, verify the Windows PE header, and validate the release's **SHA-256** checksum before replacing the executable.
- **Local files stored in `%AppData%\CheatSheet\`:**
  - `settings.json` — Preferences, model selections, hotkeys, and DPAPI-encrypted keys
  - `history.json` — Text-only history of your past 20 answers & explanations (no images)
  - `app.log` — Rotating application log (1 MB cap)
  - `error.log` — Fallback log written only on unhandled crashes
- **AI provider data policy note:** Images you capture are sent directly to your configured provider (Google Gemini, DeepSeek, or an OpenAI-Compatible endpoint you choose) using your own API key — or stay on your machine when pointing at a local Ollama / LM Studio endpoint. Check your provider's terms — free-tier API plans may review or use submitted data under their respective policies. Avoid capturing passwords, private tokens, or confidential documents.

---

## Building from Source & Release Automation

Requires the **.NET 8 SDK** on Windows.

```powershell
dotnet restore CheatSheet.sln
dotnet build CheatSheet.sln -c Release
dotnet test tests/CheatSheet.Tests/CheatSheet.Tests.csproj -c Release
```

### Release Automation
Pushing a semantic version tag matching `v*` (e.g. `v1.0.1` or `v1.1.0-beta.1`) triggers [`.github/workflows/release.yml`](.github/workflows/release.yml), which:

1. Validates the tag against strict semantic versioning (`^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$`).
2. Restores dependencies and runs the full unit test suite.
3. Publishes a compressed, self-contained, single-file `win-x64` `CheatSheet.exe` with debug symbols stripped.
4. Generates `CheatSheet.exe.sha256` and publishes both assets to a new GitHub Release.

---

## Issues & Contributions Policy

- **Bug reports & feature requests:** Everyone is welcome to open an [Issue](https://github.com/BitMantis01/CheatSheet/issues/new/choose) using the provided bug report or feature request templates.
- **Pull requests:** Direct pull requests are restricted to repository contributors. External pull requests are automatically closed by repository workflow with a pointer to open an Issue instead.

---

## License

Released under the [MIT License](LICENSE) — Copyright (c) 2026 BitMantis01.
