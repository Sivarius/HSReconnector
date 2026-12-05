# HSReconnector

**[Русская версия](README.ru.md)** · **[Download v1.0.0 (Windows x64, no install)](https://github.com/Sivarius/HSReconnector/releases/latest)**

A portable Windows app that **reconnects you to your current Hearthstone match in one click** —
skip queued battle animations (battlecries, shuffles, Yogg…), or recover from a lag spike
without restarting the game client. Works in every game mode, including Battlegrounds.

> Hearthstone Deck Tracker dropped its plugin system on November 30, 2026, which killed the
> **HDT-Reconnector** plugin. HSReconnector is a standalone successor: no Deck Tracker, no
> plugin loader — just run the exe.

## How it works

1. **Passive log reading.** Modern Hearthstone (including the post-Unity builds) writes logs
   by default into `<install>\Logs\Hearthstone_YYYY_MM_DD_HH_MM_SS\`. The app tails two files:
   - `Hearthstone.log` — the match-server line
     `Network.GotoGameServe() - address= 5.42.177.91:3724, game=1459...` (the tag lost its
     trailing "r" after the Unity migration; the parser tolerates both forms);
   - `LoadingScreen.log` — scene transitions (`currMode=GAMEPLAY`, `BACON`, `HUB`, ...).
   No `log.config` needed. Nothing is ever written into the game's directory.
2. **OS-level connection cut.** On trigger, the app finds the ESTABLISHED TCP connection
   owned by `Hearthstone.exe` pointing at the captured match server
   (`GetExtendedTcpTable`) and kills it with `SetTcpEntry(MIB_TCP_STATE_DELETE_TCB)`.
   Requires administrator rights (UAC prompt). No injection, no hooks, no game-file
   modification — to the client it looks like an ordinary network blip.
3. The client auto-reconnects into the running match and fast-forwards all pending
   animations. The button status returns to ready as soon as the client's reconnect line
   appears in the log (max 20 s).

## Usage

1. Run `HSReconnector.exe` and accept the UAC prompt (needed for `SetTcpEntry`).
2. Enter a match.
3. Reconnect: the global hotkey (**Ctrl+Alt+R** by default) or the **⟳ RECONNECT** overlay
   button on top of the game window. The button is drag-and-droppable and clicking it never
   steals focus from the game.

The button only shows when a match server is known and you're in a match (or the connection
is alive). While the client is reconnecting (up to 20 s) the button is locked.

Tray menu: *Reconnect now · Settings · Open game log · Exit*. The settings window (dark,
**English by default, switchable to Russian live**) has a language selector, a hotkey editor,
overlay on/off, autostart with Windows, and an emergency fallback mode (cut the newest
Hearthstone TCP connection when the server address is unknown — off by default,
Battle.net/web ports 443/80/1119 are always excluded).

## Known limitations

- **Exclusive fullscreen** hides the overlay (Windows can't draw over it) — use the hotkey,
  or switch the game to windowed/borderless mode.
- **Gaming accelerators / VPNs** that proxy Hearthstone traffic break the process-to-socket
  match — exclude the game from the accelerator.
- Several reconnects in a row can crash the client — a long-standing game bug, present with
  the original plugin too.
- **Honest ToS note:** this manipulates your own network from outside the game process, the
  same approach the original plugin used for years. No game tampering — the risk call is yours.

## Build

Requires the .NET 9 SDK.

```
dotnet build src/HSReconnector -c Release
dotnet test  src/HSReconnector.Tests -c Release
publish.cmd   # -> publish\HSReconnector.exe (single-file, self-contained)
```

Diagnostic run without UAC (reads your real logs and probes the TCP chain):

```
dotnet run --project src/HSReconnector.Harness -c Release
```

App log: `%LocalAppData%\HSReconnector\hsreconnector.log` · settings: `%LocalAppData%\HSReconnector\settings.json`.

## Credits

- **[haoruan/HDT-Reconnector](https://github.com/haoruan/HDT-Reconnector)** (Apache-2.0) —
  the original HDT plugin: TCP-kill mechanics, iphlpapi struct layouts, log-tail approach.
- **[testd1111/HS-Reconnector](https://github.com/testd1111/HS-Reconnector)** (MIT) — a
  standalone reference implementation: overlay exstyles, install-dir detection, tray patterns.

See `THIRD_PARTY_NOTICES.md`. License: Apache-2.0.
