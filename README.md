# GhostDeck - for MSI laptops

![GhostDeck - one byte brings Silent back](docs/images/banner.png)

<sub>*(formerly “MSI Profile Switcher” - renamed to keep the project clearly independent of MSI; see [docs/ABOUT_THE_NAME.md](docs/ABOUT_THE_NAME.md))*</sub>

[![Digitally signed releases](https://img.shields.io/badge/releases-digitally%20signed-2ea043?logo=windows&logoColor=white)](#digitally-signed-releases)
[![Latest release](https://img.shields.io/github/v/release/wygodad/ghostdeck?label=latest&color=3c7dff)](https://github.com/wygodad/ghostdeck/releases/latest)
[![Downloads](https://img.shields.io/github/downloads/wygodad/ghostdeck/total?color=3c7dff)](https://github.com/wygodad/ghostdeck/releases)
[![Downloads of the latest release](https://img.shields.io/github/downloads/wygodad/ghostdeck/latest/total?label=downloads%40latest&color=3c7dff)](https://github.com/wygodad/ghostdeck/releases/latest)
[![Build](https://img.shields.io/github/actions/workflow/status/wygodad/ghostdeck/ci.yml?branch=main&label=build)](https://github.com/wygodad/ghostdeck/actions/workflows/ci.yml)
[![.NET 10 Desktop Runtime](https://img.shields.io/badge/runtime-.NET%2010%20Desktop-512bd4?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![No kernel driver](https://img.shields.io/badge/kernel%20driver-none-2ea043)](#how-it-works-short-version)
[![15 languages](https://img.shields.io/badge/UI-15%20languages-8d63ff)](#features)
[![License](https://img.shields.io/github/license/wygodad/ghostdeck?color=98a0ae)](LICENSE)

A lightweight, **independent** Windows **tray app** to switch MSI laptop power profiles - **Silent / Balanced / Extreme / Super Battery** - instantly via global hotkeys, the tray menu, or auto-switch on AC/battery, with an on-screen overlay showing the active profile. **Every release is digitally signed** - Windows shows the verified publisher instead of "Unknown", and a tampered file fails the check ([details](#digitally-signed-releases)).

Built because **MSI Center 2.0 removed the _Silent_ profile**. This app talks to the Embedded Controller (EC) through MSI's own **WMI interface**, carried by Windows' built-in ACPI driver - **no kernel driver, no disabling of Windows security** - and it does not need MSI Center running. A freshly installed Windows has no description of that interface yet (it normally arrives with MSI Center): there GhostDeck offers to add **its own description** of it, with your consent, keeps it only if the laptop answers through it, and removes it with one button - see **[docs/MSI-WMI-SCHEMA.md](docs/MSI-WMI-SCHEMA.md)**.

> ⚠️ **Hardware-specific.** Developed and tested on **MSI Raider GE78HX 13V** (board MS-17S1, i9-13950HX, EC firmware `17S1IMS1.114`), and confirmed by owners on the **Vector 17 HX A14V** (`17S2IMS2`, a different board with the same EC layout). EC registers are model/firmware-specific - read [docs/TECHNICAL.md](docs/TECHNICAL.md) before trying it on another model. **Use at your own risk.**

📋 **169 MSI models recognised** - **71 models confirmed on real hardware** by their owners (GE78HX/Vector boards, Cyborg 15 C13WEO / C2WF, Creator 16 AI Studio A1VHG, Vector GP68 HX 13V, Raider GE78 HX 14VHG / Vector 17 HX A14VHG, Raider GE78 HX Smart Touchpad 13V, Prestige 16 AI Studio B1VFG / B1VGG, Raider 16 Max HX B2WJ, Raider 16 HX B2WI, Prestige 14 AI Studio, Prestige 16 Studio / Summit E16 Flip, Prestige A16 AI+ / Summit A16 AI+, Katana GF66 12U, Sword 15 A12UC, Stealth 14 Studio A13VF / A13VE, Stealth 16 Studio A13VG, Raider GE68 HX / Vector 16 HX A13V, Raider GE68 HX 14VGG, Raider GE68HX 13V, Crosshair 15 B12U, Crosshair A16 HX, Crosshair A16 HX E8WGXK, Crosshair 16 HX AI, Crosshair 17 HX AI, Crosshair 18 HX AI, Sword 16 HX, Sword 17 HX B14VGKG, GE67 HX, GE66 Raider, GP66 Leopard, GS66 Stealth, GS66 Stealth 10UE / 10UH, all three Cyborg 15s, Cyborg A15 AI, all three GF63 Thins, GF65 Thin 10UE, Raider GE76 12UE/12UGS, GE76 Raider 11U / GP76 Leopard 11UG, Vector GP77 13VG, Raider A18 HX, Raider A16 HX B8WH, Vector A18 HX, Vector 16 HX AI / Raider 16 HX AI, Vector A16 HX A8WIG / A8WHG, Titan 18 HX Dragon / Titan 18 HX AI A2XWJG, Titan 18 HX A14V, Raider 18 HX A14V, Bravo 15 B5DD, Bravo 15 B7ED, Bravo 15 C7V, Katana A15 AI B8VG, Bravo 17, Katana GF66 11U, Pulse/Katana 17 B13V, Katana 15 HX B14W, Katana 17 B12UCXK / B12VGK / B12VEK, Katana 17 HX B14WGK / B14WFK, Modern 14 C12M, Pulse 16 AI C1V, Pulse 17 AI C1V, Pulse A16 AI+ C3HWFKG, Creator M16 / Pulse 15 / Katana 15 B13 / Crosshair 16 A13V, Creator M14 A13VE, Alpha 17 C7VF/C7VG, Thin 15 B12U, Vector 17 HX AI A2XWHG, Summit E14 Flip Evo / Prestige 14 H, Stealth 16 AI+ B3W, Stealth A16 AI+ A3XWHG / A3XWIG, Stealth A18 AI+ A3XWHG / A3XWJG, Stealth 18 HX AI A2XW, Venture 16 AI A2HMG), the rest are experimental (opt-in). See the **[full supported-models list](docs/SUPPORTED_MODELS.md)**, or browse it live in the app's **Models** tab.

> [!TIP]
> **❓ Five minutes well spent: the [FAQ](docs/FAQ.md).** Honest, sourced answers to the questions everyone asks sooner or later: [why there is no watt slider](docs/FAQ.md#can-i-set-an-exact-wattage-a-power-slider--pl1--pl2) - and the one real route to get one - [running GhostDeck next to MSI Center](docs/FAQ.md#why-dont-my-changes-show-up-in-msi-center-can-i-run-both), [why the MUX switch needs a reboot on every brand](docs/FAQ.md#can-ghostdeck-switch-the-mux---discrete-gpu-direct-mode-独显直连) (and what is quietly cooking there…), [whether any of this can damage your laptop](docs/FAQ.md#is-there-any-risk-of-damaging-my-laptop), and [what to do when an antivirus grumbles](docs/FAQ.md#my-antivirus--virustotal-flags-ghostdeckexe---is-it-malware).
>
> **[→ Browse the full FAQ](docs/FAQ.md)**

![Silent, Balanced, Extreme, Super Battery - the profiles MSI Center dropped](docs/images/banner-profiles.png)

## Contents

- [Features](#features)
- [Comparison with MSI software](#comparison-with-msi-software)
- [Crosshair](#crosshair)
- [MSI True Color (experimental)](#msi-true-color-experimental)
- [Screenshots](#screenshots)
- [Download](#download) · [Digitally signed releases](#digitally-signed-releases)
- [Supported models](#supported-models)
- [CLI / automation](#cli--automation)
- [Build from source](#build-from-source)
- [How it works (short version)](#how-it-works-short-version)
- [FAQ](#faq) · [Documentation](#documentation)
- [Testing the model gate (developer)](#testing-the-model-gate-developer) · [License](#license)

## Features

- 🖥️ Tray icon (color = active profile) with a profile menu, plus a **tabbed main window** (Dashboard / Scenarios / Status / Fan curve / Models / Report / Updates) with a **light / dark theme**; Settings is organized into **icon sub-tabs** (a Start page with tiles + General / Power / Automation / Gaming / Hotkeys / System) and reopens on the sub-tab you used last (or always on Start, your choice). On a narrow window the sub-tab strip shrinks to icons instead of pushing a scrollbar, and clicking the tab you are already on takes you back to its first page. Every slider takes the mouse wheel and the arrow keys (Ctrl = ten steps) and a double-click puts it back to its default; the drop-down lists are GhostDeck's own, so browsing one with the arrows never applies a value until you press Enter
- 🧩 **Dashboard** - your own screen built from widgets on a grid: profile tiles, CPU and GPU temperature rings, fan rings with RPM, CPU usage, clock and **power in watts** (as a number, a dial, or a trail of the last 2 to 30 minutes with the reading at the cursor), the **fan curve with its live operating point and the last minutes as a trail**, scenes, quick toggles with the Scenarios icons, memory and disks, the charge limit, **history charts** of temperatures, fan target and fan speed over the last 5 to 60 minutes (the cursor shows the moment and the values), and a Community tile. **Widgets have their own settings** (⋯ → *Settings…*, with a live picture; all but the Community tile): colours from a palette of twelve, a label, a segmented or continuous dial, the scale and the warning thresholds of a ring, which lines a chart draws, which profiles, switches, scenes or disks a widget shows, and a choice of looks for Scenes (list, tiles, buttons) and the Charge limit (segments, battery bar, a single cell). **The same widget can stand several times**, each copy with its own settings (a Dashboard holds up to 200 widgets), so a Silent button, a large CPU dial in orange and a small one in teal are three tiles of your making. The CPU usage ring turns red from 90 % (its threshold is yours to move, or *No warnings*). **Edit layout** lets you drag, resize and remove widgets, add from a panel that lists what you have not added yet first, pick the grid density (Auto, 4, 5, 6 or 8 columns) and how often the tab refreshes (1.5, 3 or 5 s), and put the shipped layout back with *Restore default*; **Layouts…** keeps layouts under names and writes a layout, or one widget's style, to a file you can share: data only, checked whole before anything changes ([DASHBOARD-FILES.md](docs/DASHBOARD-FILES.md)). A ⋯ on every tile opens its settings, details, size, a duplicate and removal. The layout is stored as the order of the widgets, their sizes and their settings, never as positions, so it reflows on any window width, and a widget a newer version added stays in place as a grey card on an older one. The tab is **one painted surface** with no child windows and a tick (every 1.5 s unless you pick 3 or 5) that repaints only what moved, so a dozen widgets cost what one page costs and the memory does not grow with the layout. The header switches between **Dashboard**, a **Catalogue** of every widget (picture, description, rating, Add) and **Statistics**. The Dashboard is the first tab and the one GhostDeck opens on; Settings → General brings Scenarios back as the start tab
- 📈 **Community statistics** *(opt-in, anonymous)* - see what other GhostDeck users do: which widgets are popular and how they are rated (the catalogue sorts by *Popular* or A-Z, marks the top three POPULAR and says "in X % of dashboards"; each widget's card has the same numbers), a **Statistics view** with active installs week by week, a **dot map of the world** (the map and the countries list highlight each other), languages and laptop models, when the numbers were generated and a *Refresh* button, and a Community tile on the Dashboard; `--stats-demo` shows it all on a built-in sample. In return the app sends **one small report a week**: app version, language, board family, Windows version, screen scale, the features you use, your Dashboard widgets with the colour and dial style picked for them, your ratings, profile switches and the time share per profile, CPU and GPU model - **no identifier, no address, no names, no file or game names**. A card asks once and shows the exact report before you decide; the switch and *Show what will be sent* are in Settings → System. A consent is to a text: when the report gains a field (as in 1.46.0), the card comes back with what changed and *Keep sharing* / *Stop sharing*, and until you answer nothing is sent and the community numbers wait with it. The results come back as a **signed file** the app verifies before showing a number; countries with only a few installs are never shown ([TECHNICAL.md §87](docs/TECHNICAL.md), [FAQ](docs/FAQ.md))
- ⚡ **Apex switch** *(boards whose entry records a fourth performance value)* - the state above Extreme's normal turbo, the one some MSI Center versions bury as a switch inside their top scenario: a toggle on the Extreme tile makes Extreme write the Apex value instead, with an APEX badge on the tile and in the OSD while it is on. Whether it buys real performance is measured, not promised: on a Raider 16 Max HX the Power test clocked **+34 % more delivered work than Balanced** with Apex, against +16 % for plain Extreme - on other boards it may only spin the fans faster, and the Power test measures Apex as its own step so you can check yours. A one-time consent card explains the noise and heat cost, the switch is remembered per model, and a **panic reset always returns to plain Balanced**
- 🪟 **Windows power: CPU turbo boost + power mode** - two settings Windows keeps to itself, brought next to the profiles they belong with (Settings → Power). The **CPU turbo boost** switch edits the normally hidden *Processor performance boost mode* of the active power plan - a cooler, quieter machine under load at the cost of peak speed; the previous plugged-in and battery values are saved per plan, shown in the card and come back with one click. **Two lists pick the exact turbo mode** Windows offers (Enabled, Aggressive, Efficient Enabled and the rest), plugged in and on battery separately, grouped with icons and each with a plain description of what it does; a help card lays every mode out in a table, and the **By profile** table can set them per GhostDeck profile ([guide](docs/WINDOWS-POWER.md)). The turbo switch also has a hotkey (off by default), and one link on the card reveals the hidden setting in Windows' own power options (and hides it again). The **Windows power mode** (best efficiency / balanced / best performance) is set directly or left on **Auto: profile**, which follows the GhostDeck profile through a mapping you can edit. **Restore Windows settings** puts back everything the app changed and lists exactly what. Documented Windows power APIs only, no EC involved - so it works on **any** laptop, including ones whose EC the app cannot reach; CLI `--turbo on|off|status`
- 🎬 **Scenes** - one-click macros that set any mix of **profile + fan-curve preset + CPU turbo boost + refresh rate + screen brightness + HDR + overlay + charge limit + keyboard backlight + webcam + microphone + Windows-key lock + touchpad + Fan Boost** in a single stroke ("Gaming": Extreme, 240 Hz, 80 % brightness, HDR on · "Work": Silent, 60 Hz, 45 %, HDR off). Run them from cards on the Scenarios tab, the tray menu, a **per-scene hotkey**, the tray scroll wheel or the CLI (`--scene "Name"`); an example set is one click away. Every step of a scene runs on its own, so one that fails never stops the rest, and the failed ones are named on screen, in the change history and on the command line. Scenes **export to a JSON file and import from one** (all of them, or one from its card's right-click menu), so a set moves to another computer or to a friend. Each scene can have **a colour of its own**, used on its card, in the Dashboard's Scenes widget, in the tray menu and in the message shown when the scene is applied
- ⏰ **Scene schedule** - different settings for **work hours, nights and weekends**: rules (weekdays + a time window, overnight ranges fine) apply a scene when the window starts, also right after boot. Edge-triggered, so your manual tweaks inside a window are respected; first matching rule wins (Settings → Automation). An **automation pause** puts the schedule and the battery rules to sleep for a few hours or days ("away until the 24th"), after which they come back on their own
- 🔋 **Battery-level rules** - e.g. **below 30 % → Super Battery, above 80 % → Balanced**: two direction-aware thresholds (the low one fires while discharging, the high one while charging, once per crossing), each running any profile or scene (Settings → Power)
- 🌡️ **Temperature in the tray** *(opt-in)* - show CPU, GPU and/or SSD temperature as their own icons next to the profile ghost, each marked in a colour of its own (a bar under the digits, a dot or a corner - your pick) so you can tell them apart at a glance, with your own warning / hot thresholds and colours; the temperature icons answer the mouse exactly like the main icon (click, middle-click, wheel, the same right-click menu)
- 🖱️ **Tray-icon mouse actions** - **scroll the wheel** over the tray icon to switch profiles (or scenes / backlight), **middle-click** for Fan Boost; left, middle and wheel are all configurable in Settings (open a tab, toggle overlay, panic reset, …), and the same card (Settings → System → Tray menu) picks which entries the right-click menu shows (Status, Fan curve, Models, Report, Change log, Send feedback, the overlay, the crosshair)
- 🎨 **Right-click menus in the app's colours** - the tray menu and the scene cards' menu follow the dark or light theme like the rest of GhostDeck, submenus included, and scale with the display
- ⌨️ Global, **rebindable** hotkeys (default `Ctrl+Alt+F1–F4`, `Ctrl+Alt+P` = cycle)
- 💡 **Keyboard-backlight level** (off / low / mid / high) on supported models (single-colour and zone keyboards - brightness only, never colours; per-key RGB laptops keep their own Fn key - [why](docs/LIGHTING.md)) - a brick on Scenarios, a cycle hotkey, a wheel mode, a CLI switch and a scene field; follows the Fn key. On the backup WMI path it works where the block is on record (GF65 Thin 10UE)
- 📷 **Webcam switch** - the EC-level camera cut-off the Fn key uses (the camera drops off USB, below Windows privacy settings), as a brick / hotkey / CLI switch / scene field - plus an advanced **hard camera block** that even the Fn key can't override (a panic reset always restores the camera)
- 🔁 **Fn / Windows key swap** - swap the two keys **in hardware** on boards where msi-ec documents the `fn_win_swap` register (163 firmware prefixes): pick the side the Fn key sits on in Settings → System or with `--fnswap left|right`; on supported models where the sides are not on record there is one *Swap Fn and Windows* button (`--fnswap toggle`); the setting lives in the EC itself, so it survives reboots
- 🚫 **Windows-key lock** - block both Win keys while gaming so the Start menu never steals focus: a brick on Scenarios, a scene field, a hotkey shipped as `Ctrl+Alt+F8` (off by default) and `--winlock on|off`. Software hook, works on **any** laptop; fine print: Win+L is blocked too while active, Ctrl+Alt+Del never is, and a **panic reset always unlocks**
- ☀️ **Screen brightness in scenes & CLI** - the internal panel's brightness as a scene field (Gaming 80 % · Work 45 % · Travel 25 %) or `--brightness <0-100>`; driver-free Windows WMI, works on any laptop (external monitors excluded)
- 🎞️ **OverDrive switch** - less blur behind moving things on the built-in screen, in Settings → Power → *Display*, on laptops and screens that have it; your choice is set again after a restart and after sleep ([FAQ](docs/FAQ.md))
- 🌈 **HDR in scenes & CLI** - switch HDR on for games and films and off for work, automatically as part of a scene or with `--hdr on|off` (Windows DisplayConfig API; shown only on HDR-capable displays)
- 🖱️ **Touchpad switch** - turn the precision touchpad off for gaming from a scene, a brick, a hotkey (`Ctrl+Alt+F9`, off by default) or `--touchpad on|off` - device-level, works on any laptop; the hotkey and a **panic reset always re-enable it**
- 🎤 **Microphone switch** - mute and unmute the default Windows recording device for every app at once: a brick on Scenarios, a hotkey (`Ctrl+Alt+F11`, off by default) and `--mic on|off`. It is the Windows mute flag itself, so it follows a mute made elsewhere and works on **any** laptop; when Windows uses a separate device for calls, that one is muted too
- 🔔 On-screen overlay (OSD) on every profile change; everything else the app has to tell you (an update, an announcement, an alert, the end of travel mode, a setting changed outside the app) arrives as a **GhostDeck card** that takes no focus and that Focus Assist cannot silence
- 🎮 **Detachable gaming overlay (HUD)** - a small always-on-top panel with **FPS / frametime**, a small **frametime chart of the last 10 seconds** that marks the stutters, temps / fan RPM / profile / load / GPU% / iGPU% / VRAM / clocks / **CPU watts** / CPU model / RAM / **disk writes in MB/s** / battery, in a **card or bar** layout. Pick which metrics to show, drag it anywhere (position remembered) or snap to a corner, **choose the monitor** it stays on (it waits on the main one while that monitor is unplugged), toggle with a hotkey (default `Ctrl+Shift+O`). Rendered per-pixel with **independent background & content opacity**, smooth anti-aliased text, a readability shadow, optional click-through lock (`Ctrl+Shift+L`)
- ⌖ **Crosshair** - a crosshair drawn at the centre of the screen (on the monitor you choose) over any game in windowed or borderless mode, without touching the game (no injection, no hooks into the process). **Eleven built-in shapes** (cross, gap cross, dot, circle, T, X, chevron, reticle, …) or **your own PNG** (transparency kept, up to 512 px / 1 MB), each with colour, size, line thickness, dark rim, opacity, softness, rotation and an X/Y offset; optional click effect (spread / pulse / flash), hide-while-aiming on the right button, follow-the-pointer mode. **Named presets** without limit, a short **share code** (`GDX1.…`) to pass a crosshair to a friend, PNG / SVG export; a live preview on a dark and a light background. Toggle it with a hotkey (`Ctrl+Alt+F12`, disabled by default), the Scenarios tile, the tray menu, a scene, `--crosshair on|off` or `ghostdeck://crosshair/on`
- 🎮 **A crosshair or a scene for each game** - Settings → Gaming → *Games*: add a game, pick a crosshair **or** a scene for it, and it comes on by itself when you start the game. After the game the laptop goes back to what was on before (a switch per game). Games come from the ones you played recently, from Steam, GOG, Epic, Ubisoft, EA and Battle.net or your own folders (**only after you agree**, nothing is sent anywhere), from the programs running now, or from a file you point to. The report after a game has a button of its own for this: it glows amber while the game has no crosshair, and one click opens your crosshairs
- 🎨 **MSI True Color profiles (experimental)** - switch the display colour profile of MSI's own True Color application (sRGB, Gamer, Movie, Anti-Blue, Office, AdobeRGB, Display P3) from GhostDeck: by hand on a Settings card, from the tray menu, as a **scene field** (so a scene brings its colour profile back, the way MSI Center's scenarios did), `--truecolor movie` or `ghostdeck://truecolor/movie`. GhostDeck asks the running True Color to do it through an undocumented MSI interface; it writes nothing to True Color's files or settings and never calculates colours itself. **Off by default, opt-in under Settings → System** with a consent card; confirmed on **True Color 5.1.24.0** only (one GE78HX, 17 October 2026), on any other version the switch stays off until you run the one-click test on your own machine. No guarantee, use at your own risk; details in the [FAQ](docs/FAQ.md) and [TECHNICAL.md §80](docs/TECHNICAL.md)
- 🎯 **FPS & frametime of any game** - measured **driver-free** from Windows' own ETW `Present` events (the same source Intel PresentMon uses): no DLL injection, nothing touches the game, **anti-cheat-safe**. Live FPS + frametime in the overlay, and a **Status → Gaming** tab with a 60 s frametime chart (stutter markers), 1% lows and a stutter counter. After a game: median and 95 % frametime, 0.1% low, and a chart of [how even its frames were](docs/images/gaming_frame_spread.png), with a switch that makes the rare slow frames visible. The monitor runs **only** while the overlay or the Gaming tab is open - zero idle cost. Optional **low-FPS alert** (on-screen message when the game stays under your threshold) and an **FPS snapshot hotkey** (`Ctrl+Shift+F12`) that saves the last 30 s plus temps and fans to a text file on the Desktop
- 🏁 **Game-session report** - when a game exits, GhostDeck pairs the FPS story with the EC story nobody else has: *"1 h 42 min · avg 87 FPS · 1% low 54 · CPU max 91 °C"* in a sleek **borderless popup** (frametime sparkline and **frame pacing**: median, 95% frametime, 0.1% low and a frametime histogram; how much was written to the disks during the game) with one-click **save as PNG** and **data export (JSON/CSV)**, plus a summary card on Status → Gaming and a change-history entry
- 🌍 **15 languages** - EN / PL / DE / FR / ES / 中文（简体） / PT-BR / RU / 日本語 / 한국어 / 中文（繁體） / TR / VI / ID / IT - native-speaker corrections welcome as issues ([Core/Lang.cs](Core/Lang.cs))
- 🎨 Custom color per profile
- 🔀 **Your own profile order** - Standard, By power (Super Battery up to Extreme) or any order you like; the tiles, the tray menu, the profile lists and "next profile" (cycle hotkey, tray wheel) all follow it
- 📊 **Status** - live CPU/GPU temperature rings, fan rings that show the **curve target** on a 0-150 % scale (with a ? that says so), **fan RPM** computed the way MSI Center computes it and right down to a slow fan on every model, CPU usage & **approx. clock**, **processor power in watts** (the package's own energy counters as Windows reports them, with a ? bubble; on processors that expose them), **GPU load % / VRAM** of the discrete card, **integrated-GPU load and shared memory** on two-card laptops, RAM, **battery %**, plus **NVMe/SSD temperature**, **estimated battery time left**, the **GPU core clock against its own ceiling** (a busy card held under its ceiling *is* the firmware limiting it - read from Windows itself, no vendor software, with a click-open ? bubble naming the adapter) and a live **EC profile-byte matrix** (what each profile writes vs. the current values). Extra metrics are read **driver-free** (Windows PDH/WMI - no kernel driver, anti-cheat-safe). When Windows stops answering the hardware readings for more than 10 s, the tray, the overlay and Status show a dash instead of a stale number, and Status says why
- 🌀 **Fan curve editor** - drag a custom CPU/GPU curve and run it on **Balanced / Extreme / Super Battery** (MSI Center only allows one in Extreme); fully reversible. Speeds go up to **150 %**, the same scale MSI Center's own sliders use - some boards genuinely spin faster above "100 %" (built-in presets stay at or below 100 %; the range above is only ever reached by dragging a slider there yourself). *Silent is the exception:* its power cap lives in the same EC byte the curve needs, so turning a curve on in Silent necessarily leaves Silent for Balanced - the app warns and switches for you. **Single-fan-curve boards** (where MSI Center shows one slider, e.g. Thin GF63 12VE) automatically get a single full-width curve editor, and the unused GPU tables are never written
- 🎛️ **Four views of the same curve** - **Chart** (drag the nodes; a **live operating point** shows where the fan really sits, faint **audibility zones**, **intent tiles** Quiet / Balanced / Cool / Max derived from the factory default, up to three **comparison layers** of saved presets, and a **coupled points table** with typed-in percentages), **Equalizer** (one fader per node, mouse wheel for fine steps), **Deck** (rotary dials, live VU bars and a **crossfader** that blends the whole curve between two shapes) and **In action** - your curve with **the last hour of real readings** drawn over it, so you can see what the fans actually did rather than what the curve asks; readings that sit too close for separate labels share one label with their range and count, and hovering or pinning a group lists every reading under the chart. Everything explained in **[docs/FAN-CURVE.md](docs/FAN-CURVE.md)**
- 🔬 **Fan sweep** - holds the fans at 30 / 45 / 60 / 80 / 100 % (plus the model's top, up to 150 %, where the curve goes past 100 %) for 6 s each and records the tachometers, then restores your curve, fan mode and profile: a duty → rpm table **measured on your own machine**, behind a consent dialog that names every address it writes. It says in plain language what the numbers show - whether each fan followed the command, whether the top step added any speed, whether one lags, how fast they settle - keeps the last 30 runs so you can compare, and copies a report ready to paste into an issue. On the backup WMI path the sweep, the two-table test and the *In action* view read the tachometers through the device's data blocks, so an older laptop is judged by its real fan speed too
- 🧪 **Two-table test** - every MSI laptop keeps **two** fan-curve tables in its controller, one per fan, even when the chassis has a single fan - and that one fan listens to both. The test writes six pairs of flat curves into both tables (25/25, 25/45, 45/25, 45/45, 0/45, 45/0 %; one table always keeps the fans turning), holds each for 20 s and tells you which table each fan follows and how the firmware combines the two. Mains-only, refuses a hot laptop, stops itself at 92 °C, restores both tables and your fan mode. It has its own sub-tab on the *Report my model* page (the fourth card on its start screen): explanation, consent, progress, result, the report on your clipboard and a GitHub form for it; the same run also sits in the Fan curve page's diagnostics panel and history, next to the sweep. On a two-fan laptop a card comes first, saying the test will not give new values there (each fan already follows its own table), with Run anyway and Cancel; a fan that stops at 25 % counts as a low reading, not a missing one
- 🧷 **Write to both fan tables (experimental, opt-in)** - on a single-fan laptop the untouched second table is what keeps the fan from slowing below its factory minimum (measured on the Cyborg 15: the firmware follows the **higher** of the two tables). This switch, next to the curve switch and only on single-fan models, writes your one curve into both tables so the fan follows your curve alone - and can slow below that minimum, or stop. Off by default, behind a consent card that spells out what changes and what it means; switching it off puts the original second table back. The whole story, with pictures: **[docs/TWO-FAN-TABLES.md](docs/TWO-FAN-TABLES.md)**
- 🗂️ **Fan-curve presets** - save curves under a name, switch them from the editor or the tray menu, **assign a preset per profile** (auto-applied on every switch; Silent stays stock), and **export / import / share** presets as JSON - a Share button opens a prefilled GitHub Discussion with your model and curve
- 📈 **History charts** - local trend of CPU/GPU temperature, fan curve target, fan RPM and **game FPS** over the last 5-60 minutes (Status → History) with a crosshair value readout; memory-only, nothing is stored or sent anywhere - unless you hit **Export…** to save the window as **CSV/JSON** for your own analysis, or **PNG** to save the charts as a picture with the model, firmware and time on it, ready for a report or a post
- 💽 **Disk writes** - Status → Disks shows how much is written to each drive: the rate now, the last hour, today, seven days as bars you can move back week by week, the total since the drive was new, its wear figure and what is left of its rated endurance, this week against the one before, the record day, the hour of the day at which the most is written, a map of the last seven days hour by hour, and the drive's temperature. These totals come from the drive's own counter and are always on. Turn on **Track files and programs** (off by default) and it also lists **which programs, folders and files the bytes go to**, for the last hour up to all time, how much of it is programs and how much Windows itself, which programs are new since yesterday and the single files written to most, with an optional **alert** when one program writes more than a limit to one disk in an hour or a day. The alert can also watch **a whole disk's day**, which works without tracking, and a **weekly card** can sum up the week that ended (both in Settings → Automation, off by default). One button **saves the view as a picture or copies it as text** for a report or a forum, with your user name taken out of the folder paths; a camera on each drive's card does it for that card alone, and one on the weekly card saves the week. History stays on your computer: thirty days in detail, older days by folder, a card to delete it month by month and a CSV export. Three Dashboard widgets show today's figure, the hours as bars and the programs that write the most. Details: [TECHNICAL.md §91](docs/TECHNICAL.md), questions: [FAQ](docs/FAQ.md#what-does-status--disks-show-does-watching-the-writes-wear-the-ssd-itself)
- ⌨️ **Command line** - `GhostDeck.exe --profile Silent`, `--fanboost on [seconds]`, `--curve "<preset>"`, `--scene "<name>"`, `--refresh 240`, `--charge 80`, `--travel 7`, `--brightness 45`, `--hdr on`, `--touchpad off`, `--kbd high`, `--webcam off`, `--fnswap left`, `--winlock on`, `--mic off`, `--turbo on|off|status`, `--overlay on|off`, `--crosshair on|off`, `--truecolor movie`, `--cycle`, `--panic`, `--diag`, `--stats-demo` and `--status` (rich JSON: temps, fans/RPM, CPU watts, battery, disks, states) for Task Scheduler, Stream Deck and scripts - same safety gates as the UI. A scene, overlay or crosshair command starts the app when it is not running, and every command answers with its real result and exit code
- 📌 **Taskbar jump list** - right-click the GhostDeck button on the taskbar (or the icon once you pin GhostDeck there) for the profiles in your own order, every scene, Fan Boost on / off and the panic reset; a pinned GhostDeck also takes the icon style chosen in Settings
- 🔗 **`ghostdeck://` links** - `ghostdeck://scene/Gaming`, `ghostdeck://profile/silent` or `ghostdeck://fanboost/on/300` from a browser, a Stream Deck "open" action, AutoHotkey or a plain shortcut: the same commands as the CLI, no plugin and no administrator prompt while the app runs (Settings → System)
- 🌪️ **Fan Boost** - force both fans to full speed with one click, a tray entry or a global hotkey (default `Ctrl+Alt+F5`), independent of the active profile; shown as a compact toggle "brick" on the Scenarios tab *(equivalent of MSI's Cooler Boost)*, with an optional **auto-off timer** (30 s to 15 min, or your own value) so a quick cooling blast never turns into a forgotten hurricane; the timer also covers a Fan Boost turned on by the Fn key, by MSI's app or already on when GhostDeck starts. Or let it run **until the laptop has cooled**: off once the hotter of CPU and GPU has stayed below a temperature you pick (55-80 °C), with the timer as the upper limit
- 🛡️ **Firmware-change guard** - after a BIOS/EC update the app detects the changed firmware, blocks automatic writes and asks you to re-verify the model before it touches the EC again
- 🌡️ **Temperature alert** *(opt-in)* - an OSD toast and/or a GhostDeck card (each switchable) when the CPU or GPU stays above a chosen threshold (70-100 °C) for a chosen time (5-60 s), with a cool-down between alerts and an entry in the change history; the card carries two buttons, **Turn on Fan Boost** and **Switch to Silent**, so the reaction is one click; the **OSD display time is adjustable** (1-15 s, alerts stay up at least 5 s). A separate **SSD temperature alert** *(opt-in)* watches the hottest drive (55-80 °C) through the Windows storage APIs, so it works on every machine - even unsupported models
- 🆘 **Panic reset hotkey** (default `Ctrl+Alt+F10`) - one press returns the machine to a safe stock state: Fan Boost off, Balanced profile, fans back on the automatic curve, camera, touchpad and Windows keys back; each step runs on its own and a failed one is named rather than hidden
- 💾 **Settings backup** - export every preference (colors, hotkeys, rules, overlay, alerts) to a JSON file and import it after a reinstall or on another machine; machine-specific state (firmware guard, window position) stays local. The app also **keeps copies of its settings on its own** (at start when a preference changed, before every import, by hand), 50 to 150 of them, and puts one back with a click; a settings file it cannot read is kept for a look, never replaced without a word, and a file it cannot write is announced in a card with Windows' reason. An older GhostDeck no longer erases what a newer one saved (settings fields it does not know are kept). After an import every page is built again, so scenes and presets show at once
- 🧭 **Backup WMI path for older firmware** - laptops of the Dragon Center generation (Delta 15, GF65 Thin, GS75 and relatives) ship firmware that refuses MSI's EC control interface, so GhostDeck used to be a thermometer there. On a model whose block layout is on record the app now works through the device's **WMI data blocks**: profiles, temperatures, fan duty and RPM, the fan curve on the GF65 Thin 10UE, GE66 Raider 10SF, Delta 15 A5EFK, GS66 Stealth 10UE / 10UH, GF63 Thin 9SC and Bravo 15 B5DD, the keyboard backlight on the GF65 Thin 10UE, and the fan sweep and two-table test with their tachometers. Profile switching starts locked and a built-in **path test** (about a minute and a half: read, one reversible setting, the four profiles under short loads, restore, with a text report on the desktop) unlocks it on your machine once it passes - every write on this path goes through one gate and an allow-list of slots and values. A laptop with the known block layout but no entry yet runs in **monitoring only** mode (temperatures and fan speeds) and *Report my model* captures the blocks per scenario, so the model can be added through the signed database without a release
- 🧱 **Fresh Windows without MSI Center** - a new Windows install has no description of the laptop's control interface (it normally arrives with MSI Center), and GhostDeck used to say "unsupported" there until MSI Center had been installed once. Now a card offers to add **GhostDeck's own description** of that interface: two WMI class definitions, written from public documentation, under GhostDeck's own names. Nothing of MSI's is redistributed or changed; no driver, service, file or registry value is added; and where MSI's description is present GhostDeck uses it and adds nothing. The classes stay only if the laptop answers a real read through them, and Settings → System (or `--wmi-description remove`) takes them out again. Measured on the development machine next to MSI's own description: of the 256 EC bytes read through both, 254 were identical, and the other two are live values that also change between two reads through MSI's own classes
- 🩺 **One-click diagnostic package** (Settings → System) - a single zip with a read-only EC dump, settings, change history and error log, ready to attach to a bug report; the names of your games and the folder and file paths are left out
- 📊 **Power test** (Report / verify ⚑ → Power test) - measures your profiles instead of asking you to judge them by ear. The same load runs **on the processor and the discrete graphics chip** in Silent, Balanced and Extreme while temperatures, fan speed, fan RPM, clock and the work the processor actually completes are sampled every second, so a model report carries a comparison table rather than impressions - and a profile that only lifts a budget the two chips **share** shows up too, which a CPU-only load cannot see. The **baseline is measured twice** (Balanced opens and closes the run), so a run carried by heat soak or running order reports its own drift instead of pretending, and a phase whose clock stepped halfway is named in an "Inside the phases" section. A **CPU W** column shows in watts what each profile lets the processor draw. On boards whose entry records a **fourth performance value** (the switch some MSI Center versions put inside the top scenario) it also probes whether that value can be set from outside, reading the register back after the write and again after the revert. Every address it may touch is listed before you start, it needs mains power and your consent, and your profile is restored at the end. Takes about seven minutes. For a laptop that heats up or changes state during any run there is the **extended run** (about twelve minutes): a warm-up nobody scores, then **Balanced before and after every profile**, so each profile is read against its own two neighbours and the report says per profile whether its figure is readable; a **processor only** box leaves the graphics chip idle when that is the question, and a standard run that drifted says so and has the extended run selected for the next start. The report is on the clipboard and in a file, and *Saved to* in every report wizard is a link that opens it; a report too long for GitHub's form (the extended run with the fourth-mode step) goes to the clipboard without part of its per-second samples and says so, while the file keeps all of it. Unlike the other two report wizards it does **not** need MSI Center - and the whole Report page now opens on a **start screen** that says what each of the four tests answers and what it needs
- 🔌 Optional **auto-switch** on AC / battery (off by default, so it won't fight MSI software)
- ♻️ **Startup / wake restore** *(opt-in, Settings → Power)* - the EC resets to factory state on every cold boot (and sometimes wakes in Super Battery on its own); GhostDeck can re-assert both your **profile** and your **custom fan curve** a few seconds after startup and resume, so the machine always comes back exactly as you left it. **Startup profile**: keep "last used", or pick one fixed profile that every app start applies (waking from sleep still returns the profile you had)
- 🖥️ **Refresh-rate auto-switch** *(opt-in)* - drop the panel to 60 Hz on battery and jump back to 144/240 Hz on AC, automatically; pickers list only the modes your panel reports and always target the **built-in panel**, even with an external monitor set as primary. Pure Windows display API, so it works on **every** laptop - even unrecognised models
- 🔋 **Battery charge limit** - the three presets MSI offers (60 / 80 / 100 %) plus **any value from 20 to 100 %** on a slider - with a **travel mode** - one click charges to 100 % for a trip and the previous limit returns automatically after 3-30 days - plus a **battery health panel** (design vs full-charge capacity, wear %, charge cycles) in Settings → Power
- 🚀 **Start with Windows** (elevated scheduled task - no UAC nag at logon, on battery as well as plugged in)
- 🔄 Syncs the UI if the profile is changed externally (e.g. by MSI Center)
- 📚 **Models tab in five sub-tabs** - Start (your laptop and what works on it, with your own variant marked when several retail models share the firmware; the database in numbers, a growth chart, the models closest to tested, recent changes), List (filters, NEW badges, expandable details, nothing cut off), Features (coverage and a dot matrix), Series (tested share per series) and Community (everyone who helped and the timeline), all computed from the model database and updated with it
- 🗄️ **Signed model-database updates** - support for newly verified models and fan curves arrives **without waiting for a release**: the app fetches a **digitally signed** model database from the repo at every start, when you open the Models tab, or on demand from Settings → System, and applies it straight away when it is newer. Signature verified on every load, older files rejected, anything invalid falls back to the built-in tables - a bad download can never break the app
- 🔐 **Checked, not trusted** - the app runs as administrator, so it verifies what it acts on: the update it downloads (publisher signature and version), the model database it fetches (signature), a settings backup you import (checked and rehearsed on a copy first), and every command sent over its command channel is answered with its real result. The code behind these paths went through an independent security review in October 2026 ([SECURITY.md](.github/SECURITY.md))
- 🕘 **Complete change history** - every change the app made or noticed, kept in a file the app never trims and shown on Status → Change log with a time range, a search field that filters as you type, sortable columns and rows that come in as you scroll; *Copy shown* copies the rows in view, *Open history file* opens the whole file, and *Clear the history* copies everything to the app's backups folder first ([guide](docs/CHANGE-HISTORY.md))
- ⬇️ **In-app updates** - a daily update check (can be disabled) with a GhostDeck card whose *Install* opens the Updates tab with the download already running, plus **one-click install from the Updates tab**: it downloads the new release, **verifies its signature and version** before anything is replaced, shows a progress bar and restarts itself on the new version (the previous `.exe` is kept as a `.bak`; a swap that fails puts it back and says so on the next start); falls back to the download page if the download fails, and refuses a file that is not a newer, signed GhostDeck release. An update that needs a **newer .NET** than your computer has **asks first**: install .NET together with the update (Microsoft's own installer, signature checked), download it yourself, or cancel - the only time GhostDeck ever installs anything ([FAQ](docs/FAQ.md#does-ghostdeck-install-anything-on-my-computer)). The tab also lists the **last 20 releases with download counts and full release notes readable inline** (click an entry to expand), and recovers from a lost connection on its own (retry button + automatic re-check)
- 🔏 **Digitally signed releases** - every release published since v1.24.0 carries a verified publisher signature ("WYGODA DAWID FENIX INSPIRE"), so Windows can confirm who built it and that nobody tampered with it - see [Download](#download) for what that means in practice
- 📣 **Announcements & feedback** - occasional in-app notices (a GhostDeck card + a dismissible banner) fetched read-only from the repo on the same daily check; a **Send feedback…** tray entry opens GitHub Discussions. Nothing is collected by these (a plain download, same privacy footprint as the update check); both can be turned off with the update-check toggle. The only thing the app ever sends is the optional weekly statistics report described above, and only after you turn it on

![Keep it cool. Keep it quiet. Keep control.](docs/images/banner-thermal.png)

## Comparison with MSI software

GhostDeck is a small, focused tool - it deliberately does one thing (power/fan profiles) well, rather than replacing MSI Center. The table shows where it helps most: the **Silent** profile MSI removed, a fan curve outside just Extreme, no background services, and full transparency of what it writes to the EC.

| Feature | MSI Center 2.0 | GhostDeck |
|---|:---:|:---:|
| **Silent profile** | ❌ *(removed in 2.0)* | ✅ |
| Balanced / Extreme / Super Battery modes | ✅ | ✅ |
| Apex (the state above turbo) as a plain switch | ⚠️ *(inside the top scenario, selected models)* | ✅ *(toggle on the Extreme tile, gain measurable via the Power test)* |
| Full fan speed (Fan Boost / MSI Cooler Boost) | ✅ | ✅ *(+ auto-off timer, off once cooled)* |
| Battery charge limit | ✅ *(60/80/100)* | ✅ *(60/80/100 **or any value 20-100 %**)* |
| Charge-limit travel mode (auto-revert after a trip) | ❌ | ✅ *(3-30 days, CLI 1-90)* |
| Custom fan curve | Limited¹ | ✅ *(Balanced / Extreme / Super Battery)*¹ |
| Measured fan characteristic (duty → RPM sweep) | ❌ | ✅ *(30-150 %, per-machine history, plain-language findings)* |
| Two-table test (which fan-curve table the firmware follows) | ❌ | ✅ *(six flat pairs into both tables, verdict per fan)* |
| Global **rebindable** hotkeys | Limited² | ✅ |
| Scenes (one-click multi-setting macros) | ❌ | ✅ *(profile + curve + Hz + overlay + more)* |
| Dashboard of widgets you arrange yourself | ✅ *(fixed layout)* | ✅ *(drag, resize, add from a catalogue, grid density; settings, colours and looks per widget, copies, history charts, named layouts and files to share; one painted surface)* |
| What other users run (popular widgets, ratings, a world map) | ❌ | ✅ *(opt-in, anonymous, signed results)* |
| Tray-icon wheel / middle-click actions | ❌ | ✅ *(configurable)* |
| CPU / GPU temperature in the notification area | ❌ | ✅ *(opt-in, own thresholds + colours)* |
| Keyboard-backlight level (EC register) | ✅ | ✅ *(supported single-colour models)* |
| Webcam switch + hard camera block | ✅ *(switch)* | ✅ *(switch + firmware-level block)* |
| Panel OverDrive (less blur in motion) | ✅ | ✅ *(same laptops and screens)* |
| Screen brightness as part of a scene | ❌ | ✅ |
| Time-based scene schedule (work hours / nights / weekends) | ❌ | ✅ |
| Battery-level rules (below X % / above Y %) | ❌ | ✅ |
| Auto-switch profile on AC / battery | ❌ | ✅ |
| Auto refresh-rate switch on AC / battery | ❌ | ✅ *(any model)* |
| CPU turbo boost switch (previous values saved and restorable) | ❌ | ✅ *(exact mode per power source and per profile, any laptop, CLI)* |
| On-screen overlay (OSD) | ✅ *(profile / Fn keys)* | ✅ *(every function)*⁶ |
| Detachable gaming overlay (HUD) | ❌ | ✅ *(FPS / frametime / frametime chart / temps / RPM / GPU% / iGPU% / VRAM / clocks / CPU watts / CPU model / RAM / battery; card or bar)* |
| Crosshair overlay | ✅ *(Fn+↓, one style)* | ✅ *(11 shapes or your own PNG; colour, size, rim, blur, rotation, offset; presets, share codes, click effect, hide while aiming)* |
| A crosshair or a scene of its own for each game | ❌ | ✅ *(comes on with the game, goes back after it)* |
| Display colour profile (MSI True Color) per scenario | ✅ *(MSI Center scenarios)* | ⚠️ *(experimental, opt-in; asks MSI's own True Color app; confirmed on True Color 5.1.24.0, other versions after your own test)* |
| FPS + frametime counter (any game, no injection) | ❌ | ✅ *(ETW, anti-cheat-safe)* |
| Game-session report (FPS + temps/fans together) | ❌ | ✅ *(on game exit)* |
| Live EC profile-byte view / transparency | ❌ | ✅ |
| Change & EC-write history log | ❌ | ✅ |
| Temperature alert (threshold + duration) | ❌ | ✅ *(opt-in, OSD + card)* |
| SSD temperature alert | ❌ | ✅ *(opt-in)* |
| What writes to the SSD: per drive, per program and folder | ❌ | ✅ *(Status → Disks: drive totals always; programs, folders and files opt-in; history with no time limit, CSV, a picture to share, alerts on large writes, a weekly card)* |
| Panic reset hotkey (back to a safe stock state) | ❌ | ✅ *(Ctrl+Alt+F10)* |
| Settings backup (export / import, copies kept by the app with one-click restore) | ❌ | ✅ |
| Fan-curve presets + per-profile auto-apply | ❌ | ✅ *(share/import as JSON)* |
| Local history charts (last 60 min) | ❌ | ✅ *(temps + fans, memory-only)* |
| Command-line interface (automation) | ❌ | ✅ |
| Taskbar jump list (profiles, scenes, Fan Boost on right-click) | ❌ | ✅ |
| `ghostdeck://` links for Stream Deck, AutoHotkey, browsers | ❌ | ✅ *(no plugin)* |
| Hardware monitoring | ✅ | Limited³ *(temps, fans, disks, battery health)* |
| One-click diagnostic package for bug reports | ❌ | ✅ |
| Measured comparison of the power profiles under load | ❌ | ✅ *(Power test: same CPU + GPU load in each profile, sampled every second, baseline measured twice; an extended run with Balanced around every profile for laptops that heat up, and processor-only)* |
| Works with any / no MSI Center version | ❌ | ✅ *(on a fresh Windows that never had it, GhostDeck offers to add its own description of the control interface)* |
| Older firmware without the EC control interface (Dragon Center generation) | ✅ *(Dragon Center only)* | ✅ *(backup WMI path on models with a block layout on record; path test unlocks writes)* |
| Installed size | ~950 MB⁴ + background services | ~2.5 MB⁵ *(single portable .exe, no services)* |
| RGB / per-key lighting / other MSI-Center features | ✅ | ❌ |
| In-app self-update | ✅ | ✅ *(one-click install, signature and version verified, restart)* |
| Open source | ❌ | ✅ |

1. MSI Center only allows a custom fan curve in **Extreme**; this app runs one on **Balanced / Extreme / Super Battery**, fully reversible. **Silent** is a hardware exception: its power cap and the fan-curve mode share the same EC byte (`0xD4`), so enabling a curve in Silent necessarily switches the profile to Balanced (the app warns first).
2. MSI Center's shortcuts are limited; here every hotkey is global and rebindable.
3. Monitors CPU/GPU temperature, fan RPM, CPU & RAM usage via EC/WMI, plus GPU load % and VRAM per graphics card (discrete and integrated), an approximate CPU clock, the processor's package power in watts (Energy Meter counters, where the processor exposes them) and battery % via driver-free Windows PDH counters, and game FPS / frametime via Windows ETW `Present` events - not MSI Center's full telemetry.
4. MSI Center 2.0.x as the UWP app plus the files it installs to `C:\Program Files (x86)\MSI` on first launch.
5. A single `.exe` - no installer, no background service; it runs on Microsoft's .NET Desktop Runtime, which most computers already have.
6. MSI Center shows an overlay for profile / Fn-key changes; this app shows one for **every** action it performs - profile switch **and** Fan Boost (and future functions) - so you always get feedback on what changed.

> The comparison is against **MSI Center 2.0** (the version that dropped Silent). This app is an **unofficial, independent** project - **not affiliated with, endorsed, sponsored or supported by MSI**. "MSI", "MSI Center" and "Cooler Boost" are trademarks of Micro-Star International Co., Ltd.; they are used here only descriptively to state compatibility.

![GhostDeck](docs/images/banner-hologram.png)

## Crosshair

A crosshair drawn at the centre of the screen, over any game running in windowed or borderless mode. It is a small window of GhostDeck's own, like the gaming overlay: it never takes the focus, every click passes through to the game, and nothing is injected into the game or read from it. MSI Center's `Fn+↓` crosshair cannot be taken over (that key goes from the laptop's controller straight to MSI's service), so GhostDeck draws its own, with its own hotkey.

![The eleven built-in shapes on a dark and a light strip](docs/images/crosshair_shapes.png)

**Eleven built-in shapes or your own picture.** Cross, cross with gap, gap cross with dot, dot, circle, circle with dot, T, X, chevron, square with dot and reticle, picked as tiles; or load a PNG with transparency (BMP and JPG work too, up to 512 × 512 px and 1 MB). Every shape has a colour (the GhostDeck palette or any colour), a size, a line thickness, a **dark rim** that keeps it readable on a bright and a dark scene alike, opacity, **softness** (a blur), **rotation** and an **X / Y offset** for games that aim a little below the centre. The position can also follow the mouse pointer.

![Three looks: the default, a bold rim, a soft rotated one](docs/images/crosshair_looks.png)

**Optional reactions to the mouse**, both off by default: a click effect on the left button (spread, pulse or flash, 180 ms) and hide-while-aiming on the right button (held, or toggled per click). They watch the mouse through a low-level hook like the Windows-key lock, installed only while one of them is on.

![The three click effects, frame by frame](docs/images/crosshair_effects.png)

**Presets, share codes, export.** Save as many presets as you like; a preset stays selected while you edit it and *Save* writes the look back. Hand a crosshair to a friend as a short **share code** (`GDX1.…`, *Copy code* / *Paste code*; the picture itself travels as an exported PNG), or export it as **PNG** or **SVG**. Switch the crosshair with a hotkey (`Ctrl+Alt+F12`, enable it under Settings → Hotkeys), the tile on Scenarios, the tray menu (a submenu with your presets once you have saved one), a tray-click action, the taskbar jump list, a scene (off / on / on with a preset), `GhostDeck.exe --crosshair on|off|preset "Name"|code GDX1.…` or `ghostdeck://crosshair/on`. The settings backup carries the presets and the picture. Settings → Gaming opens on a Start view with one tile per feature, then the *Gaming overlay*, *Crosshair* and *Games* views.

**Each game with its own.** Settings → Gaming → *Games* keeps a list of your games. Give a game a **crosshair** or a **scene** (one of the two; a scene can carry a crosshair of its own) and it comes on when the game starts. Your own crosshair setting is not changed by it: after the game the screen looks as before, and what a scene switched goes back too.

![The Games view: the list, adding a game, a crosshair for a game, a scene without a crosshair, the scene editor, the report after a game](docs/images/games-six-views.png)

You do not have to open Settings for it: the report after a game has a button that asks for a crosshair while the game has none. Click it, pick one, done. After a click on it the report stays until you close it.

![The report after a game: the amber button, the list of crosshairs, the one that was picked](docs/images/games-after-game-crosshair.gif)

Two honest notes: a game in **exclusive full-screen** mode may hide any window over the screen, so use windowed or borderless mode; and in **ranked online games** prefer the crosshair built into the game. We found no documented ban for a plain window over the screen, but some anti-cheat clients (FACEIT, for example) block programs they do not recognise, and game rules can be broader than the technology. More in the [FAQ](docs/FAQ.md) and [TECHNICAL.md §79](docs/TECHNICAL.md).

## MSI True Color (experimental)

MSI's own **True Color** application holds the display colour profiles (sRGB, Gamer, Movie, Anti-Blue, Office, AdobeRGB, Display P3), and MSI Center used to switch them together with its scenario. GhostDeck can switch them too: on a card under Settings → System, from the tray menu, as a **scene field**, with `GhostDeck.exe --truecolor movie` or a `ghostdeck://truecolor/movie` link. It asks the **running** True Color application to do it, through the window message True Color's own helper uses, and reads back the profile True Color recorded; it writes nothing to True Color's files or settings, never calculates colours itself and never starts True Color for you.

![Settings → System → MSI True Color: the installed version, the switch, the seven profile tiles, the recorded profile and what GhostDeck last asked for](docs/images/settings_truecolor.png)

The feature is **off by default**. The first enable shows a consent card, and the card itself keeps the same disclaimer in plain view: experimental, with no guarantee that it works; you use it at your own risk and the author is not responsible for the effects of using an undocumented MSI interface; tested on 17 October 2026 on one MSI Raider GE78HX 13VH with True Color 5.1.24.0 and Windows 11 Home 26H2 (build 26300.9711), built-in display only. On any **other True Color version the switch stays off** - the card offers a one-click test instead: one switch to another profile for five seconds and back, then one question. A *yes* unlocks the switch on that computer, and a line in the project's confirmed-version list is all it takes to unlock it for everyone once a version is reported working.

![Another True Color version: the switch stays off and the card offers the test](docs/images/settings_truecolor_unconfirmed.png)

![The question after the test; a yes unlocks the switch on this computer](docs/images/truecolor_verify.png)

External monitors and HDR were not tested (the message carries no monitor parameter). Details and the limits: [FAQ](docs/FAQ.md), [TECHNICAL.md §80](docs/TECHNICAL.md), [CLI](docs/CLI.md).

## Screenshots

| | |
|:---:|:---:|
| ![Tray menu](docs/images/tray-menu.png) | ![Scenarios](docs/images/scenarios.png) |
| **Tray menu** - switch profile, run a scene, Status, Language, Settings | **Scenarios** - profile tiles, quick-control bricks (Fan Boost, overlay, charge limit, refresh rate, webcam, Windows-key lock, touchpad, panic reset) and one-click **scenes** |
| ![Scenes](docs/images/scenes.png) | ![Schedule rule](docs/images/schedule_rule.png) |
| **Scenes** - every setting the scene touches as a chip; the profile pill wears that profile's color | **Scene schedule** - a rule is a scene + weekdays + a time window (overnight ranges fine) |
| ![Dashboard](docs/images/dashboard.png) | ![Dashboard edit mode](docs/images/dashboard_edit.png) |
| **Dashboard** - your own grid of widgets: profiles, rings, the live fan curve, scenes, toggles, memory, the Community tile | **Edit layout** - drag, resize, remove, pick the grid density and the refresh interval, open the layouts and the *Add widget* panel |
| ![Add widget panel](docs/images/dashboard_edit_panel.png) | ![The tile menu](docs/images/dashboard_tile_menu.png) |
| **Add widget panel** - in edit mode, every widget type with its sizes; what is not on the Dashboard yet comes first | **The ⋯ menu of a tile** - details, settings, a copy, the size, remove; the same menu on every widget |
| ![Catalogue](docs/images/dashboard_catalog.png) | ![Statistics](docs/images/dashboard_stats.png) |
| **Catalogue** - every widget with its picture, description, rating and share of dashboards (sample numbers) | **Statistics** - what the community uses: installs week by week, a dot map of the world, languages and laptop models (sample numbers) |
| ![Widget card](docs/images/dashboard_widget_card.png) | ![Statistics consent](docs/images/stats_consent.png) |
| **Widget card** - the widget painted live, your stars and the community's numbers; two clicks from any tile | **Anonymous statistics** - the consent card: what is sent, what never is, what comes back; the exact report is one click away |
| ![What will be sent](docs/images/stats_report_styles.png) | ![The same report as JSON](docs/images/stats_report_json.png) |
| **What will be sent** - the week's report exactly as it would go out, in words: version, language, board, features in use, each widget type with its size, colour and dial, your ratings | **The same report as JSON** - the raw body, so nothing is taken on trust |
| ![Consent asked again](docs/images/stats_reconsent_card.png) | ![Settings → System → Statistics](docs/images/settings_system_stats.png) |
| **Asked again when the report changes** - a consent is to a text; when the report gains a field (1.46: a widget's colour and dial), the card comes back with what changed, *Keep sharing* or *Stop sharing*, and nothing is sent until you answer | **Settings → System → Statistics** - the switch, *What we collect* and *Show what will be sent* |
| ![A Dashboard of your own](docs/images/dashboard_custom.png) | ![Widget settings](docs/images/dashboard_widget_settings.png) |
| **A Dashboard of your own** - copies of a widget with different settings: two profiles in one tile and one alone, dials in your colours, the charge limit as a battery bar and as a single cell, one switch as a tile | **Widget settings** - the picture follows every change; colours, the dial, the label, the scale and the warning thresholds of a temperature ring; a style can be written to a file and loaded |
| ![History widgets](docs/images/dashboard_history.png) | ![The reading at the cursor](docs/images/dashboard_history_pointer.png) |
| **History widgets** - temperatures, fan target and fan speed over the last 5 to 60 minutes, wide or square, your lines and colours | **The reading at the cursor** - the moment and the values, as on the Status charts; a sleeping graphics card is a gap in the line |
| ![Scenes in three looks](docs/images/dashboard_scenes_looks.png) | ![Layouts](docs/images/dashboard_layouts.png) |
| **Scenes in three looks** - the list, tiles and buttons, in any size, with all scenes or the ones you pick | **Layouts** - keep the Dashboard under a name, load it back, write it to a file or read one; one Undo after a load |
| ![Scenes widget settings](docs/images/dashboard_scenes_settings.png) | ![History widget settings](docs/images/dashboard_history_settings.png) |
| **Scenes widget settings** - the look, which scenes, a label; the picture follows every change | **History widget settings** - the lines, their colours, the range of minutes, the label |
| ![Charge limit widget settings](docs/images/dashboard_charge_settings.png) | ![Settings → Gaming](docs/images/settings_gaming_start.png) |
| **Charge limit widget settings** - segments, a battery bar or a single cell, the colours | **Settings → Gaming** - the start tiles of the overlay and the crosshair, each with its switch and its live state, and of the games list |
| ![Scene editor](docs/images/scene_editor.png) | ![Settings General](docs/images/settings_general.png) |
| **Scene editor** - a name, an icon and a colour, then switch on only the settings the scene should apply (brightness, HDR, the crosshair with one of your presets, an MSI True Color profile, Windows-key lock and touchpad included); everything else stays as it is | **Settings → General** - pick which bricks and sections the Scenarios tab shows; the gear on Scenarios jumps here and highlights this card |
| ![Status](docs/images/status.png) | ![Settings](docs/images/settings.png) |
| **Status** - temperature/fan rings, fan RPM, per-disk S.M.A.R.T. temperatures, battery time, RAM | **Settings** - Start dashboard: icon sub-tabs and the live state of every group on its tile |
| ![Settings Power](docs/images/settings_power.png) | ![Settings System](docs/images/settings_system.png) |
| **Settings → Power** - Windows power (turbo boost and power mode), charge limit with travel mode, battery-level rules, battery health, Fan Boost auto-off timer, refresh rate and HDR | **Settings → System** - tray-icon mouse actions, tray temperature icons, camera privacy block, Windows-key lock, touchpad, Fn/Win keyboard layout, diagnostics, backup |
| ![Settings Hotkeys](docs/images/settings_hotkeys.png) | ![Updates](docs/images/updates.png) |
| **Settings → Hotkeys** - every action rebindable, including one shortcut per scene | **Updates** - one-click install, 20 releases with download counts and inline notes |
| ![An update that needs a newer .NET](docs/images/net_update_card.png) | ![.NET was not installed](docs/images/net_update_failed_card.png) |
| **An update that needs a newer .NET asks first** - install .NET with the update, download it yourself, or cancel; nothing is installed without that click | **If installing .NET does not succeed** - the running version stays as it was, and Microsoft's page is one click away |
| ![Right-click menus in the dark theme](docs/images/themed_menus.png) | ![The temperature card with its two buttons](docs/images/thermal_card_actions.png) |
| **Right-click menus** - the tray menu, its submenus and the scene card's menu in the app's colours, dark or light | **Temperature alert** - the card offers Fan Boost and the Silent profile, one click each |
| ![Status → Disks](docs/images/disks_view.png) | ![The programs that wrote most](docs/images/disks_programs.png) |
| **Status → Disks** - a card per drive with the rate, the temperature, the last hour, seven days as bars, the week against the one before and the record day; under it, the hour at which the most is written and the last seven days hour by hour | **Programs** - the ten programs that wrote most, each with the folders it writes to; "new" marks one that was not on yesterday's list |
| ![The average day and who writes to each drive](docs/images/disks_hours_who.png) | ![The single files written to most](docs/images/disks_single_files.png) |
| **The average day** - at what hour the most is written, and how much of it comes from programs and from Windows itself | **Single files** - the eight files written to most in seven days, each with its program and folder |
| ![The last seven days hour by hour](docs/images/disks_week_map.png) | ![The view as a picture](docs/images/disks_saved_picture.png) |
| **The week map** - one square per hour of the last seven days, brighter where more was written; point at a square to read it | **Save or copy this view** - the picture for a report or a forum; the user's name is not in the folder paths |
| ![A drive's card with its buttons](docs/images/disks_card_buttons.png) | ![One drive and one week as pictures](docs/images/disks_card_pictures.png) |
| **On a drive's card** - arrows to earlier weeks, and a camera for this card alone; under the cards, last week's summary and the whole view | **What the cameras save** - one drive's card, and the week that ended |
| ![A whole disk passed its daily limit](docs/images/disks_alert_disk_card.png) | ![The weekly card](docs/images/disks_week_card.png) |
| **A limit for a whole disk** - everything written to it since midnight, all programs together, with the three that wrote most | **The week in a card** - once a week when you turn it on: each disk's total against the week before, its days, the programs |
| ![Disk write alert](docs/images/disks_alert_card.png) | ![Disk write widgets](docs/images/disks_dash_widgets.png) |
| **Disk write alert** - the program, the disk and the file written to most, with a button that leaves the program out next time | **Dashboard widgets** - today's figure, the hours as bars, the programs that write the most |
| ![The dark theme on the title bar and the scroll bar](docs/images/dark_chrome_before_after.png) | ![Disk write alert settings](docs/images/disks_alert_settings.png) |
| **Dark theme** - the title bar and the scroll bars are dark too (before and after) | **Settings → Automation** - the alert's three limits, the list of programs and folders it leaves alone, and the switch of the weekly card |
| ![Automation pause](docs/images/automation_pause.png) | ![Scenes: Import and Export](docs/images/scenes_import_export.png) |
| **Automation pause** - the scene schedule and the battery rules sleep for hours or days and come back on their own | **Scenes to a file** - *Import…* and *Export…* next to *Add scene*; one scene from its card's right-click menu |
| ![Settings → System → Backup](docs/images/settings-backup-copies.png) | ![Restore a copy](docs/images/settings-backup-restore-card.png) |
| **Backup** - export and import of the settings file, rotating copies in the app folder (at every start and on demand), *Restore*, *Delete*, how many copies to keep | **Restore** - one card says which copy comes back before anything is overwritten |
| ![Tray menu settings](docs/images/tray_menu_settings.png) | ![Models - Start, light theme](docs/images/models_start_light.png) |
| **Settings → System → Tray menu** - what the left click, the middle click and the wheel do on the tray icon, and which entries the menu shows | **Light theme** - every page has a light face too (here Models - Start) |
| ![Report my model](docs/images/report_my_model.png) | ![Models - Start](docs/images/models_start.png) |
| **Report my model** - guided in-app EC capture → pre-filled GitHub issue | **Models - Start** - your laptop and what works on it (your own variant marked inside the shared entry name), the database in numbers, a growth chart you can point at, the models closest to tested, recent changes |
| ![Models - List](docs/images/models_list.png) | ![Models - Features](docs/images/models_features.png) |
| **Models - List** - filter chips, a NEW badge, nothing cut off; a row opens every prefix, the dates, and each person thanked with every one of their reports | **Models - Features** - how many models have each feature, and a dot per model |
| ![Models - Series](docs/images/models_series.png) | ![Models - Community](docs/images/models_community.png) |
| **Models - Series** - how much of each series owners have tested; a click opens the list | **Models - Community** - everyone who helped, and the timeline of new models and promotions |
| ![Report start screen](docs/images/report_start_four_tests.png) | ![GPU clock on Status](docs/images/status_gpu_clock.png) |
| **Report start screen** - four tiles say what each test answers, what it needs and what it writes | **GPU clock on Status** - core clock against its ceiling, no vendor software; the ? bubble explains the figure |
| ![CPU power widget in three looks](docs/images/cpu_power_widgets.png) | ![CPU power on Status](docs/images/status_cpu_power.png) |
| **CPU power widget** - the processor package's watts from Windows' own energy counters, as a number, a dial lit to a scale, or a trail of the last 2 to 30 minutes with a scale and the reading at the cursor | **CPU power on Status** - the box under the battery time, with a ? bubble on where the figure comes from; the same value is an overlay row and a power-test column |
| ![Power test, the extended run](docs/images/power_test_extended.png) | ![CPU power in the overlay](docs/images/overlay_cpu_power.png) |
| **Power test - the extended run** - *Run length* and *Processor only*; the step list shows a warm-up and Balanced before and after every profile, so each profile is read against its own neighbours | **CPU power in the overlay** - the watts as a row of the gaming overlay, off until you pick it |
| ![Two-table test](docs/images/two_table_subtab.png) | ![Two-table test result](docs/images/two_table_test_result.png) |
| **Two-table test** - which of its two fan-curve tables the firmware follows and how it combines them: six pairs of flat values, 20 s each, the findings per fan | **The findings** - "follows the higher of the two", "follows table 2 only", with the rpm behind each sentence and the pairs table |
| ![Two-fan laptop card](docs/images/two_table_twofan_card.png) | ![Write to both fan tables](docs/images/both_tables_switch.png) |
| **On a two-fan laptop** - the test is made for a single fan behind two tables; a card says so and offers to run anyway | **Write to both fan tables** (experimental) - the switch on the Fan curve page for boards where the firmware takes the higher of the two tables; the note above the chart says what it changes |
| ![Both tables consent](docs/images/both_tables_consent.png) | ![Fan curve - Equalizer](docs/images/fan_curve_equalizer.png) |
| **Both tables, first enable** - one card names the addresses, the risk and the way back | **Fan curve - Equalizer** - one slider per node, the same curve as the chart |
| ![Fan curve](docs/images/fan_curve.png) | ![Fan curve in action](docs/images/fan_curve_in_action.png) |
| **Fan curve - Chart** - drag the nodes, with the live operating point, audibility zones, intent tiles, comparison layers and a coupled table | **Fan curve - In action** - your curve with the last hour of real readings over it, grouped where they crowd, plus the fan sweep and what its numbers say |
| ![Fan curve deck](docs/images/fan_curve_deck.png) | ![Status EC bytes](docs/images/status_ec.png) |
| **Fan curve - Deck** - one rotary dial per node and a crossfader that blends the whole curve between two shapes | **Status (EC bytes)** - live profile-byte matrix, legend and fan-curve tables |
| ![Change log](docs/images/status-change-log.png) | ![Fan Boost timer](docs/images/fanboost_timer_osd.png) |
| **Change log** - everything the app ever wrote, with search, a time range and sortable columns (Status → Change log) | **Fan Boost auto-off** - the OSD note when the boost timer hands the fans back |
| ![Temperature in the tray](docs/images/tray-temps.png) | ![Compact sub-tabs](docs/images/subtabs-compact.png) |
| **Temperature in the tray** - CPU, GPU and SSD as their own icons next to the clock, the digits coloured by your own thresholds | **Narrow window** - the sub-tab strip drops to icons instead of pushing a scrollbar; the tab you are on keeps its label |
| ![Settings Automation](docs/images/settings_automation.png) | ![Travel mode](docs/images/travel_mode.png) |
| **Settings → Automation** - CPU/GPU and SSD temperature alerts with their own thresholds, the automation pause, the scene schedule, the disk write alert and the weekly disk summary | **Travel mode** - charge to 100 % for a trip; the previous limit returns on its own after the chosen number of days |
| ![Windows power](docs/images/windows_power.png) | ![By profile editor](docs/images/windows_power_mapping.png) |
| **Windows power** - the CPU turbo boost switch, the exact turbo mode plugged in and on battery with a plain description, the saved values in plain view, the Windows power mode as four segments, and *By profile* | **By profile editor** - the power mode and the turbo mode for each power source a profile sets when it switches on |
| ![Turbo mode list](docs/images/windows_power_list.png) | ![Windows power help](docs/images/windows_power_help.png) |
| **The turbo mode list** - the modes Windows offers on this machine, grouped with icons (less, turbo, more, max) and a plain description of each | **Help card** - the modes in a table with the legend of the icons, and what the switch and the power mode do |
| ![Apex switch](docs/images/apex_scenario.png) | ![Apex, first enable](docs/images/apex_modal.png) |
| **Apex switch** - on boards with a fourth performance value the Extreme tile carries its own toggle | **Apex, first enable** - one card explains what Apex is and what the switch does before it is turned on for the first time |
| ![Restore Windows settings](docs/images/windows_power_restore.png) | ![Name prompt](docs/images/preset_name_prompt.png) |
| **Restore Windows settings** - one card lists what comes back before anything is written | **Name prompt** - a preset name that is already taken is answered right under the field |
| ![Wrapped OSD toast](docs/images/osd_wrapped_toast.png) | ![Firmware guard](docs/images/firmware_guard.png) |
| **Notifications that explain themselves** - when something outside the app changes a setting (here: the battery charge limit), the toast says what happened, who does that, and what to do; long messages wrap instead of stretching across the screen | **Firmware guard** - after a BIOS update changes the EC firmware version the app pauses its automatic writes and says so in one card, with the way back |
| ![Profile order](docs/images/profile_order.png) | ![Own profile order](docs/images/profile_order_custom.png) |
| **Profile order** - two presets (Standard, By power) and an up and a down arrow per profile; the tiles, the tray menu, the profile lists and "next profile" follow | **Your own order** - while the rows match neither preset, a note under the presets says that an own order is in use |
| ![Temperature in the tray settings](docs/images/temperature_tray_settings.png) | ![Tray icon marker styles](docs/images/tray_marker_styles.png) |
| **Settings → System → Temperature in the tray** - CPU, GPU and SSD icons (the SSD one is the hottest drive), the icon marker with a colour per source, and the warm / hot thresholds with their colours | **Icon marker** - a bar under the digits (default), a dot, a corner or none, shown magnified and at real size on a dark and a light taskbar |
| ![The frametime chart in the gaming overlay](docs/images/overlay_frametime_chart.png) | ![Settings, the items of the overlay](docs/images/overlay_settings_items.png) |
| **Frametime chart in the gaming overlay** - the last ten seconds: a smooth game, one stutter, and a game that slowed down | **Settings → Gaming** - the overlay's items; *Frametime chart (10 s)* is off until you tick it |
| ![The chart in four more situations](docs/images/overlay_frametime_cases.png) | ![The chart alone, with FPS, without a background, in the bar](docs/images/overlay_frametime_layouts.png) |
| **The chart in other situations** - a loading pause, a steady 30 FPS, a game that has just started, and no game | **As much or as little as you like** - the chart alone, with FPS, without the overlay's background, and in the bar |
| ![Finding installed games](docs/images/games-find-installed.png) | ![The colour of a scene](docs/images/scene-colours.png) |
| **Finding installed games** - you say which stores and folders to look in, then all games are on one list; the search takes any part of the name | **A colour for each scene** - picked in the scene editor, then on the scene cards, in the tray menu and on the games list |
| ![Status with the integrated GPU](docs/images/status_igpu.png) | ![Gaming overlay](docs/images/overlay_items.png) |
| **Status on a two-card laptop** - "GPU load" is the discrete card alone, and the integrated card sits next to it with the shared memory it uses | **Gaming overlay** - every item switched on: the CPU model, CPU% next to GPU% and iGPU%, frametime, disk writes in MB/s, time left and the charge limit |
| ![How even the frames were](docs/images/gaming_frame_spread_all.png) | ![Session summary](docs/images/gaming_session_popup_disk.png) |
| **How even the frames were** - the frame times of the whole game as a histogram, smooth against stutter, with the rare frames made visible and the real counts in the bubbles | **Session summary** - at the end of a game: average FPS, 1 % low, CPU max, fan average, the frametime strip, median / 95 % / 0.1 % low, what was written to the disks, the stutters; save or open the chart from the card |
| ![Frame spread help](docs/images/gaming_frame_spread_help.png) | ![Fan sweep consent](docs/images/fan_sweep_consent.png) |
| **The help behind the ?** - what a frame time is, why 16 ms is 60 fps, what counts as a stutter | **Fan sweep** - the consent card before the fans are driven through 30 to 150 % |
| ![Fan Boost timer in the change log](docs/images/fanboost_timer_log.png) | ![Your own PNG as a crosshair](docs/images/crosshair_image.png) |
| **Change log entries** - every automatic action is written down, here the Fan Boost timer handing the fans back | **Your own crosshair image** - a PNG of your own in place of the built-in shapes, previewed on a dark and a light half |
| ![Taskbar jump list: profiles, scenes, Fan Boost, panic reset](docs/images/jumplist.png) | ![Settings: the ghostdeck:// links switch](docs/images/settings_links.png) |
| **Taskbar jump list** - right-click the taskbar button: the profiles in your order, every scene, Fan Boost on / off, the panic reset | **`ghostdeck://` links** - the switch in Settings → System that lets a browser, a Stream Deck or a shortcut send the same commands as the CLI |
| ![Settings → Gaming → Crosshair](docs/images/settings_crosshair.png) | ![The eleven crosshair shapes](docs/images/crosshair_shapes.png) |
| **Settings → Gaming → Crosshair** - shape tiles, your own PNG, a preview on a dark and a light half; colour, size, rim, softness, rotation and offset on the look card, with presets and a share code | **The eleven built-in shapes** at 140 % scaling, each with the dark rim that keeps it readable on a bright and a dark scene |
| ![Settings → System → MSI True Color](docs/images/settings_truecolor.png) | ![MSI True Color, first enable](docs/images/truecolor_consent.png) |
| **Settings → System → MSI True Color** - experimental: the installed version and whether it is confirmed, the switch, the seven profile tiles with the profile True Color recorded, and what GhostDeck last asked for | **MSI True Color, first enable** - one card says what the switch does, that it uses an undocumented MSI interface, and where it was tested |
| ![Status on the backup WMI path](docs/images/backup_path_status.png) | ![Backup path test](docs/images/path_test_running.png) |
| **Backup WMI path** - firmware that refuses MSI's EC control interface: the model named from the BIOS string, profiles and fan readings through the device's data blocks, and the note saying what this path cannot do | **Path test** - read, one reversible setting, the four profiles under short loads, the optional fan-curve check, restore; a pass unlocks profile switching on that machine and leaves a text report on the desktop |
| ![Path test, before the start](docs/images/path_test_intro.png) | ![Path test result on a GF65 Thin](docs/images/path_test_result_gf65.png) |
| **Before the path test** - what it reads, what it writes and puts back, and what a pass unlocks | **A result** - the four profiles read back as written, the state restored, the fan-curve check, on a GF65 Thin |
| ![The card that asks before GhostDeck adds its own description of the laptop's commands](docs/images/own_wmi_ask.png) | ![Two descriptions, one interface](docs/images/own_wmi_two_descriptions.svg) |
| **Fresh Windows without MSI Center** - the card that asks before GhostDeck adds its own description of the laptop's control interface: two WMI class definitions, removable at any time under Settings → System | **Two descriptions, one interface** - MSI's classes and GhostDeck's own carry the same two interface identifiers, so both lead through Windows' own driver to the same firmware and the same controller ([the whole record](docs/OWN-WMI-DESCRIPTION.md)) |
| ![Monitoring only](docs/images/monitoring_only_status.png) | ![Backup path hint card](docs/images/blocks_hint_card.png) |
| **Monitoring only** - a laptop with the known block layout but no entry yet: temperatures, fan duty and RPM, and the note pointing to the Report tab | **The card at start** on such a laptop - one report captured from the data blocks is what adds the model, through the signed database |

Every message from the tray is a GhostDeck card (an update, an announcement, the end of travel mode, a charge limit changed outside the app, the temperature and SSD alerts, refused shortcuts, a refused link):

![The eight tray messages as GhostDeck cards](docs/images/cards.png)

## Download

Grab the latest **`GhostDeck-win-x64-net10.exe`** from the [**Releases**](../../releases) page.
It's a single file, no install. GhostDeck 1.50.0+ requires the **[.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0)** (1.35.0 to 1.48.x: .NET 8) - many machines already have it, and Windows offers the download if it is missing. Run it and approve the UAC prompt (EC access requires administrator).

> **Updating from 1.47 or 1.48?** The Updates tab does it. If the computer does not have .NET 10 yet, a card offers to install it together with the update, to open Microsoft's download page, or to cancel ([FAQ](docs/FAQ.md#does-ghostdeck-install-anything-on-my-computer)).
>
> **Updating from 1.46 or earlier?** Download 1.50.0 by hand from the Releases page. The release file is named differently from 1.50.0 on, so the in-app updater in these versions opens the release page instead of replacing your copy. If the new version does not start and a Microsoft window asks for .NET instead, install the .NET 10 Desktop Runtime from Microsoft's page linked above ([FAQ](docs/FAQ.md#after-updating-a-microsoft-window-asks-me-to-install-net-instead-of-starting-ghostdeck)).
>
> **Upgrading from v1.34.x or earlier?** Install v1.35.0 or later by hand, as above.

**Requirements:** Windows 11 or Windows 10, **64-bit (x64) only** - there is no 32-bit or ARM64 build. Needs the .NET 10 Desktop Runtime (x64), see above. Profile, fan and EC features need an **MSI laptop**; on any other machine, or on an unrecognised firmware, the app starts read-only.

### Digitally signed releases

**Every release since v1.24.0 is digitally signed.** In plain terms: before publishing, the exe gets a cryptographic seal tied to the developer's registered business, verified by Microsoft (Azure Artifact Signing). That gives you three guarantees:

- **You know who made it** - right-click the exe → Properties → **Digital Signatures** shows **"WYGODA DAWID FENIX INSPIRE"** (the developer's registered company). Windows shows the same name in the UAC prompt instead of "Unknown publisher".
- **Nobody tampered with it** - if even one byte of the file were modified after signing (by malware, a broken download, or a fake mirror), the signature check fails visibly.
- **Publisher identity and integrity** - Authenticode lets Windows and security tools identify who published the file and verify that nobody altered it after signing.

**If a file presented as an official v1.24.0+ release does not carry this signature, don't run it.**

#### What is signed, and how you can check it yourself

Three different things carry a signature, for three different reasons. None of them replaces another:

| What | Signed with | What it proves | How to check |
|---|---|---|---|
| **The release .exe** | Authenticode (Azure Artifact Signing) | The file you downloaded came from us and nothing altered it on the way | Right-click the exe → Properties → **Digital Signatures** → "WYGODA DAWID FENIX INSPIRE" |
| **`data/models.json`** - the model database | ECDSA P-256, public key in [`tools/model-signing.pub`](tools/model-signing.pub) | The model list the app downloads between releases is ours; a swapped or older file is refused | The app verifies it on every load and falls back to its built-in tables if anything is off |
| **Commits and tags** in this repository | SSH signing key registered on the GitHub account | The history CI builds from really is the maintainer's, not someone using the same name in `user.email` | GitHub shows **Verified** next to the commit; `git verify-commit <sha>` locally |

The third one closes the last gap in the chain: a signed binary is only as trustworthy as the source
it was built from. Commits are signed from 2026-08-16 onward - anything older predates the key and
is unsigned, which is expected and not a warning sign.

![Power & fan control for MSI laptops - no kernel driver](docs/images/banner-glitch.png)

## Supported models

Each model is **✅ tested** (verified on real hardware) or **⚗️ experimental** (built from the [msi-ec](https://github.com/BeardOverflow/msi-ec) register maps but not yet verified - the "Silent" power-cap behaviour is unconfirmed). On an **unrecognized firmware** the app runs **read-only** (Status works, writes disabled), so it never writes wrong registers on an untested machine.

Experimental models are **opt-in per machine** (since 1.36.0): when the detected laptop is experimental, *Settings → System → "Startup & tray"* shows an **"Enable writes for this model (\<firmware\> - unverified)"** switch that unlocks writes for that machine alone - a firmware change puts it back on read-only until you consent again. Experimental entries write only documented MSI shift/fan registers (low risk), but switching may not give the same low-power "Silent" until an owner confirms it.

**169 models** are recognised, grouped into EC families using hardware mapping information documented by [msi-ec](https://github.com/BeardOverflow/msi-ec), with fan and temperature register layouts cross-checked against [MControlCenter](https://github.com/dmitry-s93/MControlCenter):

| Tier | Models | EC firmware / registers | Fan curve |
|---|---|---|---|
| ✅ **Tested** | **Alpha 17 C7VF / C7VG**, **Bravo 15 B5DD**, **Bravo 15 B7ED**, **Bravo 15 C7V, Katana A15 AI B8VG**, **Bravo 17 C7VE / D7VF / D7VFK**, **Creator 16 AI Studio A1VHG**, **Creator M14 A13VE**, **Creator M16 B13VF, Pulse 15 B13VGK, Katana 15 B13UDXK / B13VFK / B13VGK, Crosshair 16 A13V**, **Crosshair 15 B12UEZ / B12UGSZ**, **Crosshair 16 HX AI D2XW**, **Crosshair 17 HX AI D2XW**, **Crosshair 18 HX AI A2XW**, **Crosshair A16 HX (D7W/D8W)**, **Crosshair A16 HX E8WGXK**, **Cyborg 15 A12VF / A13VF / A13VE**, **Cyborg 15 AI A1VFK / A1VEK**, **Cyborg 15 B13WFKG / B2RWFKG / B2RWEKG**, **Cyborg 15 C13WEO / C2WF**, **Cyborg A15 AI B2HWGKG / B2HWEKG**, **GE66 Raider, GP66 Leopard**, **GE76 Raider 11U / 11UH, GP76 Leopard 11UG**, **GF63 Thin 11UC / 11SC**, **GF63 Thin 9SC**, **GF65 Thin 10UE**, **GS66 Stealth**, **GS66 Stealth 10UE / 10UH**, **Katana 15 HX B14WEK / B14WFK / B14WGK**, **Katana 17 B12UCXK / B12VGK / B12VEK**, **Katana 17 HX B14WGK / B14WFK**, **Katana GF66 11UE / 11UG**, **Katana GF66 12U, Sword 15 A12UC**, **Modern 14 C12M**, **Prestige 14 AI Studio C1UDXG**, **Prestige 16 AI Studio B1VFG / B1VGG**, **Prestige 16 Studio A13VE, Summit E16 Flip A13VFT**, **Prestige A16 AI+ A3HMG, Summit A16 AI+ A3HMTG**, **Pulse 16 AI C1VGKG/C1VFKG**, **Pulse 17 AI C1VGKG / C1VFKG**, **Pulse A16 AI+ C3HWFKG**, **Pulse/Katana 17 B13V/GK**, **Raider 16 Max HX B2WJ, Raider 16 HX B2WI**, **Raider A16 HX B8WH**, **Raider A18 HX A7VIG**, **Raider GE67 HX 12U**, **Raider GE68 HX 14VGG**, **Raider GE68 HX 14VIG, Vector 16 HX A13V**, **Raider GE68HX 13V**, **Raider GE76 12UE / 12UGS**, **Raider GE78 HX 14VHG, Vector 17 HX A14VHG**, **Raider GE78 HX Smart Touchpad 13V**, **Raider GE78HX 13V, Vector 17 HX A14V**, **Stealth 14 Studio A13VF / A13VE**, **Stealth 16 AI+ B3WI / B3WH**, **Stealth 16 Studio A13VG**, **Stealth 18 HX AI A2XW**, **Stealth A16 AI+ A3XWHG / A3XWIG**, **Stealth A18 AI+ A3XWHG / A3XWJG**, **Summit E14 Flip Evo A12MT, Prestige 14 H B13U**, **Sword 16 HX B13V / B14V**, **Sword 17 HX B14VGKG**, **Thin 15 B12UCX / B12VE**, **Thin GF63 12VE / 12VF / 12UCX**, **Titan 18 HX A14V, Raider 18 HX A14V**, **Titan 18 HX Dragon Edition, Titan 18 HX AI A2XWJG**, **Vector 16 HX AI, Raider 16 HX AI A2XWHG / A2XWIG**, **Vector 17 HX AI A2XWHG**, **Vector A16 HX A8WIG / A8WHG**, **Vector A18 HX A9WHG, Raider A18 HX A9WIG / A9WJG**, **Vector GP68 HX 13V**, **Vector GP77 13VG**, **Venture 16 AI A2HMG** | `17KKIMS1.*`, `158KEMS1.*`, `158PIMS1.*`, `158NIMS1.*`, `17LNIMS1.*`, `15F3EMS3.*`, `14P1IWS1.*`, `1585EMS1.*`, `1583EMS1.*`, `15P4EMS1.*`, `17T4EMS1.*`, `1841EMS1.*`, `15PLIMS1.*`, `265LIMS1.*`, `15K1IMS1.*`, `15K2EMS1.*`, `15Q3EMS1.*`, `15T1EMS1.*`, `15QLIMS1.*`, `1543EMS1.*`, `17K3EMS1.*`, `16R6EMS1.*`, `16R3EMS1.*`, `16W2EMS1.*`, `16V1EMS1.*`, `16V3EMS1.*`, `1587EMS1.*`, `17L5EMS2.*`, `17L7EMS1.*`, `1581EMS1.*`, `1584EMS1.*`, `14J1IMS1.*`, `14N2EMS1.*`, `15A2EMS1.*`, `1594EMS1.*`, `159KIMS1.*`, `15P3EMS1.*`, `17T3EMS1.*`, `15PKIMS1.*`, `17L5EMS1.*`, `2651EMS1.*`, `265KIMS1.*`, `182KIMS1.*`, `1545IMS1.*`, `15M2IMS2.*`, `15M1IMS2.*`, `15M2IMS1.*`, `17K4EMS1.*`, `17S1IMS2.*`, `17S2IMS1.*`, `17S1IMS1.*` / `17S2IMS2.*`, `14K1EMS1.*`, `2631EMS1.*`, `15F2EMS1.*`, `1833EMS1.*`, `15FLIMS1.*`, `183KIMS1.*`, `14F1EMS1.*`, `15P2EMS1.*`, `17T2EMS1.*`, `16R8IMS2.*`, `16R8IMS1.*`, `1822EMS1.*`, `1824EMS1.*`, `15M3EMS1.*`, `17S3EMS1.*`, `15MMIMS1.*`, `182LIMS1.*`, `15M1IMS1.*`, `17K7EMS1.*`, `2612EMS1.*` - shift `0xD2` / fan `0xD4` | ✅ editable |
| ⚗️ **G2 family** (66) | Raider / Vector / Titan HX (13V–14V), Stealth 16-18, Sword / Pulse / Crosshair 16, Katana, Cyborg, Bravo, Modern / Prestige / Summit | shift `0xD2` / fan `0xD4` / super-batt `0xEB` | ◉ editable after opt-in (unverified) |
| ⚗️ **G1 family** (32) | older GS / GF / GE / GP, Modern, Alpha, Bravo, Delta, Creator | shift `0xF2` / fan `0xF4` / charge `0xEF` | - profiles only |

Some G1 boards (Delta 15 A5EFK, GF65 Thin 10UE, GS75 and relatives of the Dragon Center generation) ship firmware that refuses MSI's EC control interface altogether. Those run over the **backup WMI path** - the device's data blocks - on a model whose block layout is on record, and the in-app **path test** unlocks profile switching on that machine once it passes (passed so far on the GF65 Thin 10UE, [#230](../../issues/230), the GE66 Raider 10SF, [#303](../../issues/303), the Delta 15 A5EFK, [#48](../../issues/48), the GF63 Thin 9SC, [#344](../../issues/344), the GS66 Stealth, [#291](../../issues/291), and the GS66 Stealth 10UH, [#354](../../issues/354)); the fan curve is on there too, and on the GF65 Thin 10UE the keyboard backlight as well. On this path the firmware number is read from the MSI_Software data block, which also tells apart two EC lines of one board (GF65 Thin 10SD / 10SDR / 10SE / 10SER, [#339](../../issues/339)). A machine with the known block layout but no entry runs in *monitoring only* mode and *Report my model* captures the blocks for a new entry. Plain-language guide with pictures: [docs/BACKUP-PATH.md](docs/BACKUP-PATH.md); also the [FAQ](docs/FAQ.md#status-says-monitoring-only-or-that-msis-ec-control-interface-is-not-available-can-ghostdeck-still-switch-profiles) and [TECHNICAL.md §81](docs/TECHNICAL.md#81-the-backup-wmi-path-data-blocks-when-the-method-interface-is-refused-issues-48-117-230).

The G2 fan-curve tables use the fixed addresses (CPU `0x6A`/`0x72`, GPU `0x82`/`0x8A`) that MControlCenter writes across the whole family; on experimental models the curve is editable once you opt in, but stays flagged **unverified** until you compare it with MSI Center on your own model. See the **[full per-firmware list of all 169 models](docs/SUPPORTED_MODELS.md)** (source of truth: [`Devices.cs`](Core/Devices.cs)). A handful of models whose msi-ec config documents no "Silent" fan value are deliberately left out (Silent is this app's core function - guessing it would be unsafe).

**Got a different MSI - or own an experimental one and can confirm it works?** The easiest way is right inside the app: tray menu → **Report / verify** (the ⚑ button in the window header does the same), where a start screen says what each of the four tests answers. **Profiles** walks you through a read-only EC capture in each scenario of MSI Center (2.0.49 and later, MSI Center Pro on business laptops too; the steps name the matching tiles), builds the report, copies it to your clipboard, saves it to a file (*Saved to* opens it), and opens a pre-filled GitHub issue - just paste and submit. On a laptop the app does not recognise, the forms come pre-filled with the model name Windows reports.

**No MSI Center on the machine?** The third sub-tab, **Power test**, needs none. It runs the same load on the processor and the graphics chip in Silent, Balanced and Extreme, samples the controller every second, and hands you a comparison table: whether Silent really caps power, and what Extreme actually buys you, in numbers rather than impressions, with the processor's watts beside them. On a board whose entry records a fourth performance value it also probes whether that value can be set from outside MSI Center. It takes about seven minutes, the laptop gets hot and loud while it works, and your profile comes back at the end. If the report says the run drifted, pick the **extended run** (about twelve minutes): a warm-up first, then Balanced measured before and after every profile. Details in [docs/TECHNICAL.md](docs/TECHNICAL.md) §60.

Prefer to do it by hand? Open a **[Model support request](../../issues/new?template=model-support.yml)** with your EC firmware (shown in the app's Status window) and the output of the diagnostic scripts in [`scripts/diagnostics/`](scripts/diagnostics). The procedure is in [docs/TECHNICAL.md](docs/TECHNICAL.md) §11.

![ghostdeck --profile silent](docs/images/banner-terminal.png)

## CLI / automation

Every core action is scriptable - handy for Task Scheduler, Stream Deck, AutoHotkey or plain shortcuts. With the app running, any prompt will do: the command is handed to the running app, which already has administrator rights, so there is no UAC prompt. Without the app running, the command talks to the EC itself and asks for administrator rights once (UAC).

> The examples below call the executable `GhostDeck.exe`. The release file is named `GhostDeck-win-x64-net10.exe` (up to 1.48.x: `GhostDeck-win-x64.exe`), so either rename your copy or use that name in the commands.

```powershell
GhostDeck.exe --profile Silent        # or Balanced / Extreme / SuperBattery
GhostDeck.exe --cycle                 # next profile
GhostDeck.exe --fanboost on 120       # full fan speed; optional auto-off in N seconds (needs the app running)
GhostDeck.exe --curve "My quiet"      # apply a saved fan-curve preset ("auto" = stock fans)
GhostDeck.exe --scene "Gaming"        # apply a saved scene (needs the app running)
GhostDeck.exe --refresh max           # panel refresh rate (a number or "max"; any laptop)
GhostDeck.exe --charge 80             # battery charge limit (20-100, "off" = stop managing)
GhostDeck.exe --travel 7              # charge to 100% for a trip; the previous limit returns after 7 days ("off" = end now)
GhostDeck.exe --turbo off             # CPU turbo boost via the Windows power plan (on / off / status; any laptop)
GhostDeck.exe --brightness 45         # internal-panel brightness (any laptop)
GhostDeck.exe --hdr on                # HDR / advanced color (HDR-capable displays)
GhostDeck.exe --touchpad off          # precision touchpad, device level (any laptop)
GhostDeck.exe --mic off               # mute the default Windows recording device (any laptop)
GhostDeck.exe --kbd high              # keyboard-backlight level (supported models)
GhostDeck.exe --webcam off            # EC-level webcam switch (same as the Fn camera key)
GhostDeck.exe --fnswap left           # which side the Fn key is on (EC-persisted swap)
GhostDeck.exe --winlock on            # block both Windows keys (needs the app running)
GhostDeck.exe --overlay on            # gaming overlay (needs the app running)
GhostDeck.exe --crosshair on          # crosshair; also: --crosshair preset "Name" / --crosshair code GDX1.…
GhostDeck.exe --truecolor movie       # MSI True Color profile (experimental, opt-in in Settings → System); "status" reads
GhostDeck.exe --panic                 # safe state: Fan Boost off, Balanced, fans auto
GhostDeck.exe --diag                  # diagnostic zip, works even when the UI won't start
GhostDeck.exe --wmi-description status  # is a description of the laptop's control interface in Windows: MSI's, GhostDeck's own ("add" / "remove" need administrator)
GhostDeck.exe --status                # rich JSON: profile, temps, fans/RPM, battery, disks, states
```

If the tray app is running, the command is executed by it (with the exact same safety gates as the UI - tier, experimental opt-in); otherwise a one-shot mode talks to the EC directly and exits. A command that lives in the app (`--scene`, `--overlay`, `--crosshair`, `--winlock`, the `--fanboost` timer) starts the app when it is not running and hands the command over. Exit codes: `0` OK, `1` failed, `2` bad usage.

**Links and the taskbar.** The same commands work as `ghostdeck://` links - `ghostdeck://scene/Gaming`, `ghostdeck://profile/silent`, `ghostdeck://fanboost/on/300`, `ghostdeck://refresh/max`, `ghostdeck://panic` - from a browser, the Run dialog, a Stream Deck "open" action, AutoHotkey or a shortcut (Settings → System → *ghostdeck:// links*, on by default). Only state-changing commands are reachable this way; `--status`, `--diag` and the maintainer commands are not. And a right-click on the GhostDeck taskbar button (or on the pinned icon) opens a jump list with the profiles in your order, every scene, Fan Boost on / off and the panic reset.

Full reference - every command, the `--status` JSON schema and ready-made recipes (Task Scheduler, Stream Deck, AutoHotkey, game-launcher wrappers): **[docs/CLI.md](docs/CLI.md)**.

## Build from source

Requires the **.NET 10 SDK**.

```bash
dotnet publish -c Release -r win-x64 --self-contained false ^
  -p:PublishSingleFile=true -p:DebugType=none -o publish
```

The app icon is generated by `tools/gen-icon.ps1` (already committed as `app.ico`).

## How it works (short version)

Each profile is a small set of EC register writes sent through `root\wmi` → **`MSI_ACPI.Set_Data`** (a 32-byte `Package_32` buffer: `Bytes[0]` = address, `Bytes[1]` = value). The key lever is the **fan-mode register `0xD4`** (Silent = `0x1D`), which the EC firmware ties to the power cap - in testing it dropped package power from ~104 W to ~30 W under load.

The chain has three independent layers: the **MSI WMI schema** (a small signed resource file, `msiapcfg.dll`, that describes the `MSI_ACPI` class - deployed by MSI's own software, it arrives with MSI Center), Microsoft's built-in **`wmiacpi.sys`** transport, and the **firmware implementation** in the EC. GhostDeck never needs MSI Center running. Where MSI's schema is in Windows (one MSI Center installation is enough, it stays behind even after everything MSI is uninstalled), GhostDeck uses it and changes nothing. Where Windows has none, GhostDeck can add **its own description of the same interface**: two WMI class definitions under its own names, written from public documentation and handed to Windows' own MOF compiler from memory. MSI's file is not redistributed, no file or registry value is written, and nothing of MSI's is touched. It is added only with your consent, kept only when the laptop answers a real read through it, and removed under Settings → System - full story, measurements and sources: **[docs/MSI-WMI-SCHEMA.md](docs/MSI-WMI-SCHEMA.md)**.

Full reverse-engineering write-up, register map, measurements and the diagnostic scripts: **[docs/TECHNICAL.md](docs/TECHNICAL.md)**.

Full per-firmware list of every recognised model: **[docs/SUPPORTED_MODELS.md](docs/SUPPORTED_MODELS.md)** (also shown live in the app's **Models** tab).

EC register map credit: [**BeardOverflow/msi-ec**](https://github.com/BeardOverflow/msi-ec).

## FAQ

See **[docs/FAQ.md](docs/FAQ.md)** - fan control outside Extreme, exact-wattage / PL1-PL2 sliders (and the BIOS route), running alongside MSI Center (and why changes don't show in its UI), **"unsupported" after a clean Windows install**, **what to do when your laptop is not in the list**, **older laptops and the backup WMI path**, **keyboard backlight and why per-key RGB laptops don't get it**, RGB/colour control, auto-clearing RAM, safety, and the admin/UAC prompt.

## Documentation

Everything this project knows about MSI's Embedded Controller, and about itself, is written down
rather than kept in someone's head. All of it lives in [`docs/`](docs/):

| Document | What is in it |
|---|---|
| **[TECHNICAL.md](docs/TECHNICAL.md)** | The main reference: EC registers and per-profile recipes, how each feature works and why it was built that way, the invariants that must not be "fixed", and one numbered section per shipped change. |
| **[FAN-CURVE.md](docs/FAN-CURVE.md)** | The Fan curve page end to end: the curve arithmetic (and why its interpolation is a model, never a measurement), all four views, the fan sweep and its safeguards, **how each finding is composed and where its thresholds come from**, and the page's DPI and scrolling rules. |
| **[TWO-FAN-TABLES.md](docs/TWO-FAN-TABLES.md)** | One fan, two fan-curve tables: why a single-fan laptop will not slow its fan below a certain speed, how it was measured, the two-table test (what it answers, how to read it, what it is usually for) and the experimental "write to both fan tables" switch, with its consent card and what switching it off restores. |
| **[SUPPORTED_MODELS.md](docs/SUPPORTED_MODELS.md)** | Every recognised firmware with its support tier and what is enabled on it. **Generated from the code** - CI fails if it drifts. |
| **[MSI-WMI-SCHEMA.md](docs/MSI-WMI-SCHEMA.md)** | What a clean Windows install is missing, and GhostDeck's own description of the hardware interface that fills the gap, measured end to end. |
| **[OWN-WMI-DESCRIPTION.md](docs/OWN-WMI-DESCRIPTION.md)** | The engineering record of that description: the public sources (the Linux kernel documentation of the interface, Microsoft's driver documentation), the exact text that is added to Windows, every method, how it is added and removed, the rules the app follows at start, and the measurements. |
| **[WINDOWS-POWER.md](docs/WINDOWS-POWER.md)** | The Windows power card: the CPU turbo switch, choosing the exact turbo mode per power source (every mode explained), the power mode, what each profile sets, restoring, and showing the hidden setting in Windows. |
| **[BACKUP-PATH.md](docs/BACKUP-PATH.md)** | Older MSI laptops (the Dragon Center generation) whose firmware refuses the EC control interface: what the backup WMI path is, what you will see, what to do, and a technical section with diagrams of both paths and of the path test. |
| **[CHANGE-HISTORY.md](docs/CHANGE-HISTORY.md)** | The change history: the three files it lives in and their limits, what the Status → Change log tab shows (range, search, sort, rows that come in as you scroll), *Clear the history* with a copy first, the backups folder, the diagnostics package, and a diagram of how an entry flows. |
| **[RENDERING.md](docs/RENDERING.md)** | How the UI is drawn: sharp text at high DPI, the buffered Status canvas, the per-pixel overlay, and the scrolling rules every page must obey (§5.1). |
| **[LIGHTING.md](docs/LIGHTING.md)** | Keyboard backlight: what the EC exposes, and why per-key RGB laptops are out of scope. |
| **[CLI.md](docs/CLI.md)** | Every command-line switch, for scripts, Stream Deck and Task Scheduler. |
| **[BUILD.md](docs/BUILD.md)** | Building from source, and how a release is produced and signed. |
| **[FAQ.md](docs/FAQ.md)** | The questions people actually ask, answered with sources. |
| **[ABOUT_THE_NAME.md](docs/ABOUT_THE_NAME.md)** | Why the project stopped being called "MSI Profile Switcher". |

Release notes live in **[CHANGELOG.md](CHANGELOG.md)**, and each version also gets an illustrated
tour on the **[wiki](https://github.com/wygodad/ghostdeck/wiki)** (reachable from the app: Updates ->
Wiki on any release).

## Testing the model gate (developer)

To preview the **experimental** / **unsupported** UI on any machine, set the `MSIPS_FORCE_FIRMWARE` environment variable to a firmware string before launching. The app then **simulates** that firmware and performs **no EC writes** (UI preview only):

```powershell
# Run from an ADMIN PowerShell so the variable reaches the elevated app:
$env:MSIPS_FORCE_FIRMWARE = "16V1EMS1.100"   # an experimental model
# or "ZZZZ" for an unsupported firmware
& .\GhostDeck.exe
# (close it, clear the variable, relaunch to return to normal)
```

The Status window / tray show a `(test)` marker while simulating.

## License

**[GPL-3.0-or-later](LICENSE)** © 2026 Dawid Wygoda

GhostDeck is free software: you may redistribute it and modify it under the terms of the GNU
General Public License, either version 3 or (at your option) any later version. A modified
version you distribute must keep those freedoms and make its source available.

Releases through **v1.34.x were published under the MIT license** for material the project had
the right to license under those terms, and existing MIT grants to such material remain in
effect. **From v1.35.0 onward GhostDeck is distributed under GPL-3.0-or-later.**

The name **GhostDeck** and the project's visual assets are not covered by the code license,
see [TRADEMARK.md](TRADEMARK.md) and [LICENSE-ASSETS.md](LICENSE-ASSETS.md). Where GhostDeck's
hardware knowledge came from is recorded in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md);
licenses of the components bundled in the executable are in [licenses/](licenses/).
