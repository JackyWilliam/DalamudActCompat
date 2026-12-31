# Dalamud ACT Compat

[简体中文](README.md) | [English](README_EN.md)

[Website (中文)](https://dact.localhost2019.com/) · [Latest release](https://github.com/JackyWilliam/DalamudActCompat/releases/latest) · [Third-party compatibility](docs/third-party-compatibility.md) · [Report an issue](https://github.com/JackyWilliam/DalamudActCompat/issues) · [Support on Afdian](https://ifdian.net/a/raynor)

**Use an in-game combat meter, Cactbot overlays, and common ACT extensions directly in FFXIV through Dalamud—without running ACT separately.**

Dalamud ACT Compat (DACT) combines `FFXIV_ACT_Plugin`, `OverlayPlugin`, and an in-game UI in one Dalamud plugin. Traditional ACT extensions such as Triggernometry, PostNamazu, and FoxTTS run in separate Host processes. If an extension hangs, you can restart its Host instead of immediately restarting the game.

> **DACT is a free project.** Neither the plugin nor its one-time activation keys are sold. Do not buy or resell them; report anyone charging for DACT or its keys through [Issues](https://github.com/JackyWilliam/DalamudActCompat/issues), the QQ group, or Discord.

The project is currently released and validated primarily on **Windows with XIVLauncherCN and Dalamud API 15**. It is not an official project of Square Enix, Dalamud, ACT, FFLogs, or any bundled third-party extension.

## What you can do with it

| Feature | What it is for |
| --- | --- |
| 1.0 Control Center | Global search in the header (Ctrl+Shift+K), cloud status, feedback, and help; a sidebar for Home, Combat Meter, Encounter history, Overlays, Extensions, Friends, AI assistant, Account & cloud, and Settings |
| Skins | Deep Ocean (default), Eorzea (sponsor tier 3), ultimate nameplate skins unlocked by clearing each ultimate, and hidden palettes to discover in the client; each has its own controls and popups, and can be previewed before applying |
| In-game combat meter | View 4/8/24-player DPS, rDPS, HPS, total damage, highest-hit actions, hit rates, deaths, and a local FFLogs percentile estimate |
| Meter styles | Choose one of Classic, Horizontal, or Role Split; customize ordered slots in Page preview; Horizontal shows one card per player, with its own color and opacity |
| Encounter history | Store runs and individual pulls, then inspect party data and raw logs; Progression records how far each attempt got and the most common wipes |
| Cactbot / HTML overlays | Install Cactbot resources and create, resize, lock, or click through in-game overlays |
| Common ACT extensions | Use Triggernometry, PostNamazu, ACT.FoxTTS, and Cafe.Matcha; a SilverDasher package you import yourself is also supported (it is not included) |
| Imported extensions | Preflight DLL/ZIP packages and load compatible ACT plugins in a generic Host after permission review |
| Accounts and cloud sync | Register with an activation key, optionally sign in automatically, create up to three friend invitations, and back up configuration with end-to-end encryption; each account can be signed in on up to five PCs |
| Friends and chat | A Friends page and chat windows you can pop out: presence, messages and offline messages, with unread indicators, incoming bubbles, quick replies, and four notification sounds |
| AI assistant | Diagnose problems, review encounters, and answer usage questions; off by default, uses your own API key, which stays on your PC |
| Feedback | Send problems or suggestions from the header with screenshots, diagnostics, and AI conversations; replies arrive in Friends · DACT announcements |
| Shared RPets sign-in | Synchronize sign-in, account switching, and sign-out with the separately installed RPets plugin |
| Isolation and diagnostics | Inspect the parser, shared Host, Matcha Host, and generic Host separately, then stop or restart only the failing component |

DACT does not promise compatibility with every ACT plugin. Extensions that depend on old .NET Framework behavior, injection, arbitrary memory access, specialized ACT UI, or unimplemented APIs may not work.

## Installation

### 1. Add the custom plugin repository

In game, enter `/xlsettings`. Open **Experimental → Custom Plugin Repositories**, add the following URL, and save:

```text
https://raw.githubusercontent.com/JackyWilliam/DalamudActCompatRepo/main/pluginmaster.json
```

### 2. Install the plugin

Enter `/xlplugins`, search for **DACT**, and select Install.

Dalamud installs an approximately 31 MiB core package, then the plugin fetches only missing Host, Cactbot, and bundled-extension resources. Verified same-version caches are reused and interrupted downloads resume. A failed Cactbot or bundled-extension update retains the previous verified resources; the Host must match the plugin version, so a failed Host download is reported with a retry instead of using an older Host. Do not manually extract resource packs into the plugin directory.

### 3. Obtain a one-time activation key

Registering a DACT account requires a one-time activation key, which you can claim yourself: join the [Discord server](https://discord.gg/mZHFwXe7Gk), message the DACT bot (listed under Bot on the right) and run `/dact-code` (or run `/dact` and press 获取激活码, Get activation key). Your Discord account must be at least 30 days old. Each Discord can register one account with a claimed key, and that account can only be linked to the Discord that claimed it, so a claimed key is useless to anyone else.

If you do not meet that, join QQ group **1098561701** and ask an administrator, or ask a friend who already has an account for an invitation.

When you link Discord for the first time, the linking window asks you to type the passphrase `DACT is free, resellers go to hell` (the Chinese 「本插件完全免费，小店死个妈」 works too); punctuation and spacing do not matter.

> An activation key expires after use. Do not post a received key in an Issue or any other public location.

### 4. Complete first-time setup

1. Read the third-party extension notice. Check each author, source, version, permission set, and SHA-256 before deciding whether to install and authorize it.
2. Enter `/actcompat` to open the Control Center.
3. On Home, keep Enable parsing and Start parser automatically enabled, and confirm the parser shows Running. The first time 1.0 opens, a short what's-new tour appears; you can skip it at any time.
4. Enter `/actcompat meter`, then deal valid damage to a striking dummy or duty enemy to populate the meter.
5. Configure Cactbot, Triggernometry, PostNamazu, or other optional extensions from the Overlays and Extensions pages only when needed.

The question-mark button in the header opens the complete in-game guide. It supports Chinese and English keyword search and lets you copy commands. The header search field (Ctrl+Shift+K by default; rebind or turn it off in Settings) searches settings, pages, and help together.

> **Updating from 0.4.x to 1.0 requires signing in once more.** To record the five-device limit by PC name, every account is signed out once when 1.0 is released. Configuration, friends, and cloud backups are unaffected.

Starting with 1.0, Friends lives in the Control Center sidebar: find accounts, handle friend requests, and open chats, which can also be popped out into their own windows. The status popup controls presence and optional duty sharing. Notification settings provide independent bubble and sound switches, position and background opacity controls, and four sounds with previews. Each pair of friends retains the latest 20 history messages and latest three pending offline messages across both participants. Friend requests are separate from registration invitation codes.

> After signing in with your FFLogs website account, DACT can upload Network logs itself: the latest log, selected fights from it, a live upload, or a single pull from the encounter history. Parsing and uploading run in a helper process outside the game; the first use downloads Microsoft's official V8 runtime from NuGet (about 15 MB, verified by hash). Open FFLogs upload logs still opens the local Network log directory and copies its path for manual uploads. Diagnostic logs are for troubleshooting and do not replace combat logs.

## Interface preview

![Control Center overview](docs/images/readme/control-center-overview.png)

| Global search | Friends and chat |
| --- | --- |
| [![Global search](docs/images/readme/global-search.png)](docs/images/readme/global-search.png) | [![Friends](docs/images/readme/friends.png)](docs/images/readme/friends.png) |
| **Encounter history · Progression** | **AI assistant** |
| [![Encounter history](docs/images/readme/encounter-history.png)](docs/images/readme/encounter-history.png) | [![AI assistant](docs/images/readme/ai-assistant.png)](docs/images/readme/ai-assistant.png) |
| **Combat Meter** | **Cactbot and HTML overlays** |
| [![Combat Meter settings](docs/images/readme/combat-meter-settings.png)](docs/images/readme/combat-meter-settings.png) | [![Overlay settings](docs/images/readme/overlay-settings.png)](docs/images/readme/overlay-settings.png) |
| **Extensions** | **Settings** |
| [![Extension management](docs/images/readme/extension-management.png)](docs/images/readme/extension-management.png) | [![Settings](docs/images/readme/general-settings.png)](docs/images/readme/general-settings.png) |
| **Appearance and skins** | **Runtime status** |
| [![Appearance and skins](docs/images/readme/skins.png)](docs/images/readme/skins.png) | [![Runtime status](docs/images/readme/runtime-status.png)](docs/images/readme/runtime-status.png) |

> Screenshots show v1.0.0.0 in the default Deep Ocean skin with the plugin's built-in sample encounter and sample account (Chinese UI). Select a thumbnail to view the full image.

## Control Center

| Page | What you can do there |
| --- | --- |
| Home | Status cards for the parser, extensions, cloud sync, and friends; quick actions for the meter, encounter history, runtime status, and log directory; toggle parsing, autostart, unfocused web-overlay hiding, and Simplified mode |
| Combat Meter | Select one of three mutually exclusive templates; configure 8/24-player modes, DPS/HPS ordering, opacity, and FFLogs; select slots directly in the style editor's page preview |
| Encounter history | Recent encounters, Progression, and log files |
| Overlays | Install Cactbot, manage alerts, timelines, and custom HTML overlays, and hide web overlays when the game is unfocused |
| Extensions | Enable extensions, open their configuration, inspect sources and updates, import DLL/ZIP packages, and grant permissions |
| Friends | Friend list, requests, and adding friends; chat and incoming-message notification settings |
| AI assistant | Diagnose problems, review encounters, usage Q&A, and AI settings (provider, API key, model) |
| Account & cloud | Register or sign in, choose automatic sign-in, manage friend invitations, and upload, preview, restore, or roll back end-to-end encrypted configuration |
| Settings | Auto-detect or manually select China/Global; appearance and skins, scene presets; the global search shortcut; restart the parser, copy diagnostics, change language and shortcuts, or start a separately confirmed factory reset |

Game region defaults to the native client-region value exposed by the game's Framework: the China client uses the China packet family and the international client uses Global. Dalamud language and installation paths are not used, so a Chinese language pack on the international client remains Global. If the game region cannot be read, DACT defaults to Global and allows a manual override. Changing the setting refreshes the running parser and extension Hosts without changing client-language action names or log parsing. The FFLogs estimate follows the same setting, using the CN partition for China and the latest worldwide partition for Global.

## Common commands

| Command | Action |
| --- | --- |
| `/actcompat` | Open or close the Control Center |
| `/actcompat on` / `/actcompat off` | Explicitly open / close the Control Center |
| `/actcompat meter on` / `/actcompat meter off` | Open / close the Combat Meter; `meter toggle` switches between the two, `meter` alone opens it in the middle of the screen |
| `/actcompat simple on` / `/actcompat simple off` | Enter / leave Simplified mode; its home page only toggles the meter or exits the mode |
| `/actcompat history` | Open recent encounters |
| `/actcompat logs` | Open the saved log-file list |
| `/actcompat status` | Inspect the parser and Host runtime state |
| `/actcompat cactbot` | Open the selected Cactbot overlay |
| `/actcompat overlay [template]` | Open the selected or named HTML overlay |
| `/actcompat clear` | Clear the current encounter display without deleting history or raw logs |

Diagnostic and development commands also include `/actcompat host`, `stop`, `sample`, `install "<DLL or ZIP path>"`, and `factory-reset`. An unknown subcommand opens the authoritative in-game command page.

## Understanding combat data

- **DPS** uses each player's own active action time.
- **EncDPS** uses the full encounter duration, closer to the traditional whole-encounter ACT metric.
- **rDPS** is estimated locally from combat events and party-buff attribution. It is not the authoritative FFLogs result.
- **HPS** uses the full pull duration from engagement to end, including transitions and untargetable periods.
- **Highest hit** keeps the largest single hit in the current encounter, replaces it only with a larger hit, and resets for the next encounter.
- **FFLogs percentile estimate** covers the latest raid tier (Normal and Savage) and every Ultimate; it applies the current encounter data to cached curves for immediate reference. It is not an uploaded parse ranking.
- **`--`** means that no valid value is available yet; it does not mean zero.

After combat ends, the live meter retains the previous result until meaningful data from the next pull replaces it from zero. Duty wipes follow the same rule. Encounter History keeps the whole duty visit in one folder and stores each pull as a separate child record. ACT segments created during phase transitions are merged internally instead of appearing as separate pulls.

Reset current encounter ends and clears only the current display. It does not delete saved history or raw Network logs. Player-ID masking also changes only the UI and does not rewrite log contents.

## Extensions, permissions, and restarts

Enabling an extension and granting permissions are separate conditions. An enabled extension does not automatically have access to networking, file writes, game commands, native memory, or high-risk scripts.

| Component | Runtime | First action after an update or failure |
| --- | --- | --- |
| Triggernometry, PostNamazu, ACT.FoxTTS, user-imported SilverDasher | Shared Host | `/actcompat status` → Restart shared Host |
| Cafe.Matcha | Dedicated Matcha Host | `/actcompat status` → Restart Matcha Host |
| User-imported ACT extensions | Generic Host | `/actcompat status` → Restart generic Host |
| FFXIV_ACT_Plugin, OverlayPlugin | In-game parser | Control Center → Settings → Restart parser |

Traditional ACT extensions run with the current Windows user's privileges. Separate Hosts prevent most extension crashes from directly terminating FFXIV, but they are not operating-system sandboxes. A malicious DLL in the same Host may still call desktop APIs or interfere with another extension. Install only trusted packages and grant only the permissions you need.

See [Third-party ACT extension compatibility](docs/third-party-compatibility.md) for maintenance sources, bundled versions, installation models, and the currently verified scope.

## Troubleshooting

### `/actcompat` does nothing or is reported as unknown

Open `/xlplugins` and confirm that Dalamud ACT Compat is installed, enabled, and has no load error. In this state, the plugin's own restart and diagnostics controls cannot work; resolve the Dalamud load error first.

### The Combat Meter is missing or always empty

1. Enter `/actcompat meter` and temporarily disable Auto hide out of combat.
2. Confirm that the parser is Running on Home and in `/actcompat status`.
3. Deal several valid hits to a striking dummy or duty enemy. Entering a duty, selecting a target, or opening the window does not create combat data.
4. If it remains empty, restart the parser and create a new sample encounter.

### Only one extension, TTS, trigger, or marker feature fails

Confirm that the extension itself is enabled and has the required permissions. Then use `/actcompat status` to restart only its assigned Host. Do not repeatedly reinstall downstream extensions while the parser is stopped.

### An overlay shows its page but receives no combat data

Loading a webpage does not mean its data protocol is connected. Confirm that the parser and OverlayPlugin are running, inspect the overlay's modern OverlayPlugin / ACTWS detection state, and select Detect again.

### What to include in a bug report

The easiest way is the feedback button in the Control Center header: attach screenshots, diagnostics, and AI conversations, and replies arrive in Friends · DACT announcements. For a GitHub issue, provide the DACT version, occurrence time, reproduction steps, expected and actual behavior, the first failed component in `/actcompat status`, and the complete Copy diagnostics output. Missing or incorrect combat data also requires the matching `Network_*.log`. Review character names, server names, and local paths before sharing.

## How it runs

```text
FFXIV / Dalamud process
└─ Dalamud ACT Compat
   ├─ FFXIV_ACT_Plugin + OverlayPlugin
   ├─ Control Center, Combat Meter, history, and overlays
   ├─ account, friends, and cloud sync UI ── local pipe ── DactAccount.exe (separate process, closed source)
   └─ bounded IPC
      ├─ Shared Host: Triggernometry / PostNamazu / FoxTTS / user-imported SilverDasher
      ├─ Matcha Host: Cafe.Matcha
      └─ Generic Host: compatible user-imported ACT extensions
```

The parser and OverlayPlugin remain in the game process so they can consume Dalamud data and render the UI directly. Traditional ACT extensions live in separate processes so they can be throttled, diagnosed, stopped, and restarted independently. IPC exposes defined messages and game-command operations instead of arbitrary function pointers.

## Development and build

You need Windows, the .NET 10 SDK, Git submodules, and Dalamud API 15 development files.

```powershell
git clone --recurse-submodules https://github.com/JackyWilliam/DalamudActCompat.git
cd DalamudActCompat
dotnet restore DalamudActCompat.slnx
dotnet build DalamudActCompat.slnx -c Release
```

This repository is updated once per release with that version's complete source and its build and packaging scripts; development and testing happen elsewhere. `tools/collect-release.ps1` turns the build output into the release archives; pass `-AllowUnsigned` to package your own build, which cannot use account features.

- [Account program and its protocol (Chinese)](docs/account-program.md)
- [Third-party licenses and notices](THIRD_PARTY_NOTICES.md)
- [Name and icons](TRADEMARKS.md)

## License

Copyright (C) 2026 DalamudActCompat contributors.

Dalamud ACT Compat is distributed under [GPL-3.0](LICENSE.md). Sign-in, friends chat, and cloud backup run in a separate program, `DactAccount.exe`, which is closed source and not covered by GPL-3.0; see [its license](vendor/DactAccount/LICENSE.txt). The license grants no trademark rights in the DACT name and icons, and a modified version must be clearly distinguishable from the official one; see [Name and icons](TRADEMARKS.md). Bundled third-party components remain under their respective licenses; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) and the `LICENSES/` directory in release archives.
