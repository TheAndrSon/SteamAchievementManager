# SAM Studio 8.0.0 Beta

Two portable Windows x86 builds based on SAM 7.0.41.

## Downloads

- **SAM Studio (API edition)** — `SAM-Studio-API-Windows-x86-8.0.0-beta.zip`
- **SAM Studio Classic** — `SAM-Studio-Classic-Windows-x86-8.0.0-beta.zip`

Extract the ZIP and run the `.exe`. Keep the `worker` folder next to it.
Steam must be running and signed in.

## Which one?

- **API edition** — full owned library, cached achievement progress, card
  ownership filter, and the optional Steam Web API key.
- **Classic** — the original SAM mechanics (`games.xml` + local ownership
  checks + local schema). No API key and no card features.

## Highlights

- Material Design 3 dark graphite UI, grid/compact list, RU/EN.
- Lazy game details; loaded data stays cached until refresh.
- Selection mode with drag-paint, select-all-filtered and open-selected.
- Per-achievement unlock/reset, missing-unlock, bulk dry-run.
- Persistent playtime sessions: an open game window counts hours like the
  original `SAM.Game.exe`.
- Idle Farmer: batches of headless hold sessions, configurable concurrency and
  minutes per batch, automatic cycling through the selected list.
- Configurable scroll speed, Discord-style scrollbar and switch, styled dialogs.

## Known limitations

- Exact Steam card drops and badge crafting need an owner Steam Community
  session; not included yet.
- Protected/server-authoritative achievements cannot be changed.
- Card/market automation is not included.
- Steam ToS risk is the user's responsibility.

## Install

No installer and no separate .NET runtime. Windows 10/11, x86 build.
The `worker` folder is required.
