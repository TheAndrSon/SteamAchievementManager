# SAM Studio 8.1.0 Beta

Two portable Windows x86 builds based on SAM 7.0.41.

## Downloads

- **SAM Studio (API edition)** — `SAM-Studio-API-Windows-x86-8.1.0-beta.zip`
- **SAM Studio Classic** — `SAM-Studio-Classic-Windows-x86-8.1.0-beta.zip`

Extract the ZIP and run the `.exe`. Keep the `worker` folder next to it.
Steam must be running and signed in. No installer and no separate .NET runtime.

## Which one?

- **API edition** — full owned library, cached achievement progress, card
  ownership filter, and the optional Steam Web API key.
- **Classic** — the original SAM mechanics (`games.xml` + local ownership
  checks + local schema). No API key and no card features.

Both builds have the same UI and the same tools. The only difference is how the
library and achievement progress are collected.

## What's new in 8.1.0

### Achievement Farmer

A new gradual unlocking tool:

- select games in the library, open **Tools → Achievement Farmer**, press
  **Start**;
- every game gets a headless Steam "playing" session for a random 5–10 minutes;
- **1–2 random achievements** are unlocked at **random moments** inside the
  session, never all at once;
- a 20–90 second pause separates games, so timestamps do not look scripted;
- games with no achievements or with everything already unlocked are skipped;
- after the last game the farmer starts another randomized pass and continues
  until the selection is done or you press **Stop**.

It runs one game at a time by design. Use the **Idle Farmer** for parallel
playtime.

## Highlights

- Material Design 3 dark graphite UI, grid/compact list, RU/EN.
- Lazy game details; loaded data stays cached until refresh.
- Selection mode with drag-paint, select-all-filtered and open-selected.
- Per-achievement unlock/reset, missing-unlock, bulk dry-run.
- Persistent playtime sessions: an open game window counts hours like the
  original `SAM.Game.exe`.
- Idle Farmer: batches of headless hold sessions, configurable concurrency and
  minutes per batch, automatic cycling through the selected list.
- Achievement Farmer: gradual, randomized unlocking.
- Configurable scroll speed, Discord-style scrollbar, styled dialogs.
- Windows DPAPI-encrypted Steam Web API key (API edition only).

## Known limitations

- Exact Steam card drops and badge crafting need an owner Steam Community
  session; not included yet.
- Protected/server-authoritative achievements cannot be changed.
- Card/market automation is not included.
- Steam ToS risk is the user's responsibility.
