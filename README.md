# Steam Achievement Manager — Material Edition

A fork of [gibbed/SteamAchievementManager](https://github.com/gibbed/SteamAchievementManager)
based on release **7.0.41**. The goal is a faster, more comfortable desktop
experience with a graphite Material Design UI and large-library workflows.

> **Status: early public preview.**
> The new shell, Steam library discovery, Web API progress, local achievement
> reads/writes, bulk unlock/lock/reset and lazy details are in place. Exact card
> drops, badge crafting and the idle farmer are the next milestones.

<p align="center">
  <img src="docs/screenshot-main.png" alt="SAM Material Edition main window" width="900">
</p>

<p align="center">
  <img src="docs/screenshot-game.png" alt="Game details with lazy achievement loading" width="820">
</p>

## Why this fork

The original SAM is reliable but the WinForms picker eagerly downloads a huge
game list and opens each game straight into a blocking achievement request.
This fork keeps the proven Steam interop core and rebuilds the experience:

- **Material Design 3, dark graphite theme**, small corner radii and a subtle
  blueprint-grid background.
- **Fast library start**: installed games come from local Steam manifests;
  owned games and progress come from the Steam Web API and are cached.
- **Virtualized grid and compact list** with `x/y` achievement counters,
  completion progress and selection.
- **Lazy details**: opening a game no longer requests stats. The game window
  shows a “Load achievements” action; data is fetched only when asked.
- **Playtime session**: while a game window is open, a persistent local Steam
  pipe keeps the app “playing”, so Steam counts hours exactly like the original
  SAM.Game.exe. The session is closed with the window.
- **Mass selection**: click “Select games”, drag across cards or compact rows to
  paint the selection, select all filtered games, open selected game windows, or
  run bulk unlock / lock / reset with per-game progress and a safe dry-run mode.
- **Full achievement cache**: “Load achievements” fills in-memory details for
  every game, with a centred blurred progress dialog, real counters and cancel.
- **Card-aware filters**: games with trading cards are detected from the public
  badge pages. Exact “card drops remaining” needs an owner session and is the
  next card milestone.
- **Cache controls**: choose a `hh:mm` refresh interval, refresh on demand, or
  let the app refresh progress in the background. Existing data is updated, not
  cleared.
- **Granular actions**: select individual achievements in a game and unlock or
  reset only those; “Unlock missing” only touches unearned achievements.
- **RU/EN** interface with runtime switching.
- **Styled dialogs, custom scrollbars and smooth wheel scrolling** built for the
  graphite theme.
- **Encrypted API key storage** using Windows DPAPI; the key never enters the
  repository.

## Two builds

The repository produces two executables from the same WPF shell:

| Build | Executable | Data source |
| --- | --- | --- |
| **SAM Studio** (API edition) | `SAM Studio.exe` | Steam Web API + local Steam worker |
| **SAM Studio Classic** | `SAM Studio Classic.exe` | original SAM mechanics: `games.xml` + local ownership checks + local schema + worker |

Classic starts with `--classic` or when the executable name contains `Classic`.
It has no Web API key field, no card filters and no API-dependent progress; the
UI, lazy details, selection, bulk actions, missing-unlock, hide-empty and scroll
settings are shared.

## Current state

| Area | State |
| --- | --- |
| New WPF shell, theme, background patterns, RU/EN | Done |
| Local Steam discovery (libraries, manifests, schemas, active user) | Done |
| Steam Web API owned games, achievement progress, badges | Done |
| Grid / compact list, search, filters, selection | Done |
| Lazy game details via Web API | Done |
| Local achievement write through `steamclient.dll` (worker) | Done |
| Playtime session while a game window is open | Done |
| Bulk unlock / lock / reset with progress and dry-run | Done |
| Per-achievement selection and actions | Done |
| Full library achievement preload with cancel | Done |
| Progress cache prompt, interval and background refresh | Done |
| Scroll-speed setting (50–300%, default 100%) | Done |
| Classic API-free build (`games.xml` + ownership checks) | Done |
| Games with trading cards filter | Done (public data, API edition) |
| Exact card drops remaining + badge crafting | Needs Steam Community sign-in |
| Tray mode / hours idler | Planned |

## Build

Requirements: Windows 10/11, .NET 8 SDK.

```powershell
.\build.ps1
```

The script publishes the x86 worker into `artifacts\win-x86\worker` and the
self-contained desktop app into `artifacts\win-x86`. For a manual build:

```powershell
dotnet publish SAM.Worker\SAM.Worker.csproj `
  -c Release -r win-x86 --self-contained true `
  -o artifacts\win-x86\worker

dotnet publish SAM.Desktop\SAM.Desktop.csproj `
  -c Release -r win-x86 --self-contained true `
  -o artifacts\win-x86
```

The app must be **x86** because it talks to the 32-bit `steamclient.dll`.
The published folder is self-contained and does not require a separate .NET
runtime installation.

Run from source during development:

```powershell
dotnet run --project SAM.Desktop\SAM.Desktop.csproj
```

`dotnet run` uses the SDK host; publishing `win-x86` is the supported way to
get a runnable build on machines that only have a 64-bit runtime.

## Steam Web API key

The API edition uses a Steam Web API key to read the **full owned library**,
achievement totals/progress and badge levels through Valve's HTTP API instead of
checking every app through the local client. The key is optional; without it use
**SAM Studio Classic**, which mirrors the original SAM.

Why it is needed in the API edition:

- one `GetOwnedGames` request returns the complete owned library, including games
  that were never installed;
- achievement progress can be fetched for hundreds of games and cached;
- the UI can show `x/y` counters and “has unearned” filters immediately.

Limits:

- default Valve limit is **100,000 calls/day** per key;
- the app uses one request per game for progress in the fallback path and caches
  results, so a 440-game refresh is ~440 calls;
- automatic refresh is clamped for large libraries to stay inside the limit;
  the manual “Load achievements” button can run at any time.

How to get it:

1. Sign in at <https://steamcommunity.com/dev/apikey>.
2. **Domain Name** is only a label. Enter `localhost`, `sam.local` or any domain
   you control; Valve does not verify it and does not call it. It must simply be
   non-empty.
3. Accept the terms and copy the 32-character key.
4. Open **Settings** in the API edition and paste it into **Steam Web API key**.
5. The app encrypts it with Windows DPAPI for the current user and stores it in
   `%LOCALAPPDATA%\SAM-Studio\settings.json`.

Do not commit the key or send it to anyone. It can be revoked and reissued on
the same page.

## Privacy requirements

For progress and card features the Steam profile should be public, at least
for **Game details**. If it is private, the app shows a warning: achievement
writes through the local Steam client still work, but progress counters,
card drops and inventory cannot be read.

## Cards and drops — important limitation

Steam does **not** expose “card drops remaining” through the public Web API or
public community pages. Only the logged-in owner sees that value on
`steamcommunity.com/my/badges`. The current build detects games that have a
trading-card badge; exact drops and badge crafting need an owner session.

Planned options:

1. Optional Steam Community sign-in through WebView2, with the session stored
   encrypted; parse the owner badge page exactly like ArchiSteamFarm does.
2. ASF integration if ASF is already configured.
3. Without sign-in: show “has trading cards” and badge level only.

Card farming is a separate subsystem: it idles a game through `steam_api.dll`
(or SteamKit2), one game at a time, and cannot be instant — a drop is typically
one card per ~30 minutes of “play”. See
[docs/CARDS_AND_FARMING.md](docs/CARDS_AND_FARMING.md) for the full design.

## Project layout

- `SAM.API/` — original native Steam client interop, ported to .NET 8.
- `SAM.Core/` — Steam discovery, Valve KeyValues, Web API client, storage.
- `SAM.Desktop/` — new WPF application.
- `SAM.Game/`, `SAM.Picker/` — original WinForms UI, kept for reference.
- `docs/` — screenshots and design notes.

## Attribution and license

Original project and Steam interop: **Rick (gibbed)**, zlib license.
This is an **altered version** of the original software, not the original
itself. See [LICENSE.txt](LICENSE.txt). The original copyright notice is kept
in every derived source file.
