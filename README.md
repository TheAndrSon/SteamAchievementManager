# SAM Studio — Steam Achievement Manager, Material Edition

A modern fork of [gibbed/SteamAchievementManager](https://github.com/gibbed/SteamAchievementManager),
based on release **7.0.41**. Same local Steam interop, rebuilt as a fast WPF
application with a graphite Material Design UI, big-library workflows and an
optional API-free mode.

<p align="center">
  <a href="https://github.com/TheAndrSon/SteamAchievementManager/releases/latest"><b>⬇ Download the latest release</b></a>
</p>

## Which version should I use?

| | **SAM Studio** (API edition) | **SAM Studio Classic** |
| --- | --- | --- |
| Steam Web API key | Needed for full library/progress | **Not needed** |
| Game list | Valve Web API: complete owned library | Original SAM: `games.xml` + local ownership checks |
| Progress counters | Fast, cached, all games | Local schema + local worker |
| Trading-card filter | Yes | No (original SAM had no cards) |
| Card drops / badges | Public card data; exact drops later | No |
| Best for | Large libraries, filters, counters | Drop-in replacement for the original SAM |

Both use the **same UI**, selection, lazy details, bulk actions, missing-unlock,
playtime sessions, Idle Farmer and Achievement Farmer. Both are Windows **x86**
and self-contained.

Direct downloads from the latest release:

- [SAM Studio (API) — Windows x86](https://github.com/TheAndrSon/SteamAchievementManager/releases/latest/download/SAM-Studio-API-Windows-x86-8.1.0-beta.zip)
- [SAM Studio Classic — Windows x86](https://github.com/TheAndrSon/SteamAchievementManager/releases/latest/download/SAM-Studio-Classic-Windows-x86-8.1.0-beta.zip)

> Keep the `worker` folder next to the executable. The app is portable: no
> installer and no separate .NET runtime required.

<p align="center">
  <img src="docs/screenshot-main.png" alt="SAM Studio main window" width="900">
</p>

<p align="center">
  <img src="docs/screenshot-game.png" alt="Game details with lazy achievement loading" width="820">
</p>

<p align="center">
  <img src="docs/screenshot-farmer.png" alt="Achievement Farmer with randomized gradual unlocking" width="820">
</p>

## Quick start

1. Download and extract the ZIP for the version you want.
2. Start **Steam** and sign in.
3. Run `SAM Studio.exe` or `SAM Studio Classic.exe`.
4. Select games, open a game card, press **Load achievements**.
5. Change achievements/stats and use **Store** where available.

The app never launches or downloads a game. While a game window is open, a
local “hold” session keeps the app registered with Steam, so playtime is counted
exactly like the original `SAM.Game.exe`. Close the window to commit the time.

## Idle Farmer

The **Idle Farmer** runs selected games in the background, in batches:

1. Select games in the library (use filters and “Select all” if needed).
2. Open **Tools → Idle Farmer**.
3. Choose concurrent sessions (1–20) and minutes per batch.
4. Press **Start**.

It opens headless hold sessions (no visible game windows), waits for the
configured time, closes the batch, starts the next one, and repeats from the
beginning after the last batch. **Stop** closes all active sessions. Each batch
is a real Steam “playing” session, so hours are credited.

Memory note: each session is a small process. 20 sessions are usually fine;
hundreds of simultaneous sessions are not. Use a reasonable concurrency.

## Achievement Farmer

The **Achievement Farmer** unlocks achievements gradually so the profile does not
look artificial:

1. Select the games you want to farm.
2. Open **Tools → Achievement Farmer**.
3. Set the session duration (5–10 minutes by default) and press **Start**.

For every game it:

- keeps a headless Steam “playing” session for a random duration inside the
  configured range;
- unlocks **1–2** random achievements at **random moments** inside the session,
  never all at once;
- waits 20–90 seconds before the next game, so two games do not unlock at the
  same second;
- skips games with no achievements and games where everything is already
  unlocked;
- after the last game, starts another randomized pass and continues until all
  achievements in the selection are obtained or you press **Stop**.

The farmer is intentionally sequential: one game at a time. That is what makes
the timestamps look natural. Use the **Idle Farmer** for parallel playtime.

Tip: 1-minute sessions are allowed for testing, but keep 5–10 minutes for a
believable history.

## API edition and the Steam Web API key

The API edition uses a key to read the **complete owned library**, achievement
progress and badge levels through Valve's HTTP API. Without a key use the
**Classic** build.

Why the key:

- one `GetOwnedGames` request returns all owned games, including never-installed;
- progress is fetched and cached for hundreds of games;
- schemas are available for games that were never launched;
- filters and `x/y` counters work immediately.

Limits:

- **100,000 calls/day** per key (Valve default);
- the app caches results and clamps automatic refresh for large libraries;
- the manual **Load achievements** button can be used at any time.

How to get it:

1. Sign in at <https://steamcommunity.com/dev/apikey>.
2. **Domain Name** is just a label. Enter `localhost`, `sam.local`, or any
   non-empty domain. Valve does not verify it or contact it.
3. Accept the terms and copy the 32-character key.
4. In the app: **Settings → Steam Web API key → Test → Save**.
5. The key is encrypted with Windows DPAPI in
   `%LOCALAPPDATA%\SAM-Studio\settings.json`.

Never share the key or commit it. It can be revoked and reissued on the same
page. Classic does not use a key and hides the field.

## Features

- Material Design 3 dark graphite theme, small radii, subtle blueprint grid.
- Virtualized grid and compact list with `x/y` counters and trophy badges.
- Search, filters (unearned / completed / cards / installed), hide-empty switch.
- Selection mode with drag-paint selection, select-all-filtered, open selected.
- Lazy game details; loaded data is cached for the session and refreshed in place.
- Per-achievement selection and unlock/reset; “Unlock missing” for one game or
  the whole library.
- Bulk unlock/lock/reset with progress, cancel, report and dry-run.
- Playtime hold sessions and a headless Idle Farmer.
- Achievement Farmer with 1–2 achievements per session at random moments.
- Configurable scroll speed (50–300%, default 100%) with smooth animation.
- RU/EN interface, styled dialogs, custom scrollbar.
- Steam Web API key stored with DPAPI, never committed.

## Classic mechanics

Classic intentionally mirrors the original:

- downloads/caches `https://gib.me/sam/games.xml`;
- asks the running Steam client `ISteamApps008.IsSubscribedApp` for ownership;
- reads names through `ISteamApps001.GetAppData`;
- reads schema from `Steam\appcache\stats\UserGameStatsSchema_<appid>.bin`;
- reads/writes via the local `SAM.Worker` process.

It usually finds more owned entries than the Web API edition because the local
client includes free/shared licenses that `GetOwnedGames` may omit. In testing:
**593 Classic vs 440 API**. Card features are absent by design.

## Build from source

Requirements: Windows 10/11, .NET 8 SDK, x86 target (Steam's `steamclient.dll`
is 32-bit).

```powershell
.\build.ps1
```

Or publish manually:

```powershell
dotnet publish SAM.Worker\SAM.Worker.csproj -c Release -r win-x86 --self-contained true -o artifacts\win-x86\worker
dotnet publish SAM.Desktop\SAM.Desktop.csproj -c Release -r win-x86 --self-contained true -o artifacts\win-x86
```

Run `SAM.Desktop.exe` from `artifacts\win-x86`; for Classic, pass `--classic`
or rename/copy the exe so its name contains `Classic`.

## Limitations

- Exact **card drops remaining** and badge crafting require a signed-in Steam
  Community session and are not implemented yet. Public card ownership is shown
  in the API edition; Classic has no card features.
- Market buy/sell automation is intentionally out of scope for v1.
- Protected/server-authoritative achievements cannot be modified.
- Steam must be running and logged in; this is local-client software, not a
  Steam Web API replacement.
- Use at your own risk. Modifying stats and idling can be a grey area under the
  Steam Subscriber Agreement.

## Attribution and license

Original project and Steam interop: **Rick (gibbed)**, zlib license.
This is an **altered version**, not the original software. The original
copyright notice is kept in derived source files. See [LICENSE.txt](LICENSE.txt).
