# Cards, drops, farming and badges — design notes

This document records the constraints and the planned implementation. It is
intentionally explicit about what Steam does and does not expose.

## What Steam exposes

| Data | Source | Auth |
| --- | --- | --- |
| Owned games, playtime | `IPlayerService/GetOwnedGames` | Web API key |
| Achievement progress | `IPlayerService/GetAchievementsProgress` | Web API key |
| Achievement definitions | `ISteamUserStats/GetSchemaForGame` | Web API key |
| Badge level / XP | `IPlayerService/GetBadges` | Web API key |
| Games with trading cards | public badges page `gamecards/{appid}` links | none |
| Cards in inventory | `steamcommunity.com/inventory/{steamid}/753/6` | public profile |
| **Card drops remaining** | `steamcommunity.com/my/badges` | **Steam Community session** |

The last row is the important one: the number of remaining card drops is only
rendered for the logged-in owner. It is not part of the Web API and it is not
present on public profile pages. ArchiSteamFarm logs into Steam and parses the
owner badge page for exactly this reason.

## Card drops — implementation options

### Option A — owner badge page via WebView2 (recommended later)

- Add an optional "Sign in to Steam Community" flow using WebView2.
- The user signs in on Valve's own page; the app never sees the password.
- Persist the session cookies encrypted with DPAPI, scoped to the current user.
- Fetch `https://steamcommunity.com/my/badges?p=N`, parse:
  - game/appid,
  - badge level,
  - `X card drops remaining`.
- Cache the result (for example 30–60 minutes): the badges page is large and
  drops change slowly.
- Provide a "Sign out / clear session" action.

Pros: exact drops, crafting later, no password storage.
Cons: extra login step, session storage, Steam may change the HTML.

### Option B — ASF integration

If ArchiSteamFarm is already configured, the app can call its IPC/commands
instead of implementing login and farming again. This avoids duplicating a
well-tested farming engine. It is a good option for advanced users.

### Option C — public data only

Show "has trading cards", badge level and inventory counts, but not drops
remaining. This is what can be implemented with no sign-in.

## Idle farmer

Cards drop server-side based on playtime. A drop is typically one card per
~30 minutes, with a fixed number of drops per set (often 3–6). This cannot be
made instant and Steam only counts one "played" game at a time.

### Local process idling (Idle Master style)

- A tiny x86 helper (`SAM.Idler.exe`) sets `SteamAppId` / `SteamGameId`, loads
  Valve's `steam_api.dll`, calls `SteamAPI_Init` and pumps callbacks.
- Steam shows the app as running; playtime and card drops are credited.
- No game files, no anti-cheat injection, no Steam password.
- Requires the normal Steam client to be running and logged in.
- One game at a time. Pause automatically if the user launches another game.

### SteamKit2 (ASF style)

- Log into the Steam network directly (username/password/Steam Guard).
- Send the "playing app" state without the Steam client.
- Can run headless and even with Steam offline.
- Requires secure credential/2FA handling and a much larger implementation.

### Recommended shape for this app

1. Tray icon and a "Farming" panel.
2. Queue of games with drops remaining.
3. Idle one game, poll drops every few minutes, stop when the game is exhausted.
4. Auto-advance to the next game; pause/resume; stop all.
5. Log every drop and every failure.
6. Never run while the user is in a competitive/online game.

### Important implementation note

The original SAM.Game.exe keeps a Steam client pipe open for the whole time its
manager window is open. Steam counts that time as playtime and updates the
last-played timestamp; `GetPlayerSummaries` may still show an empty `gameid`,
but the playtime counter in `localconfig.vdf` grows.

A short-lived worker (read/unlock and exit) does **not** keep the app “playing”.
The classic build now launches a persistent `SAM.Worker --action hold` process
for every open game window; it exits when the window (or the main app) closes.
That reproduces the original behavior without downloading or launching the game.
Card/hours farming still needs exact card drops (owner session), but the
“playing”/hours part is implemented.

### Risks

Card idling is widely used and does not inject into game processes, but it is
still a grey area under the Steam Subscriber Agreement. There is no guarantee
against account restrictions. The feature should be opt-in, clearly labelled,
and off by default.

## Badge centre and crafting

### Read-only features (safe, useful immediately)

- Badge level, XP and completion time per game.
- Set size, cards owned, cards missing, duplicates.
- Craftable badges and how much XP crafting would add.
- Foil badge indicators.
- Filters: craftable now, missing 1/2/3 cards, has drops, completed.
- Sort by XP gain, set completion, missing cards.
- Estimated market cost for missing cards (rate-limited price lookups).

### Data

- `IPlayerService/GetBadges` for levels/XP.
- Inventory JSON for owned cards. Public profile is enough.
- `gamecards/{appid}` page for the set composition.
- Market price overview for optional cost estimates.

### Crafting automation

Crafting is a normal community action (`POST /actions/GameBadge` with
`appid`, `series`, `border`, `sessionid`). It requires an authenticated
Steam Community session, which is the same session used for exact card drops.
It does **not** require a mobile confirmation, unlike market trades.

Proposed guard rails:

- Show a confirmation with the badge, cards consumed and XP gained.
- Never craft foil badges automatically.
- "Craft all craftable" shows a summary first.
- Keep a local operation log.
- No buying or selling cards in the first version; only deep links to the
  market. Market transactions need mobile confirmations and real money.

### Recommended milestone order

1. Public card data: "has trading cards", badge level, inventory counts.
2. Optional community sign-in; exact drops remaining and badge set data.
3. Read-only badge centre.
4. Craft one badge with confirmation.
5. Craft all / batch operations.
6. Idle farmer with tray mode.
7. Market helpers (optional, out of scope initially).
