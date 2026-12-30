# Changelog

All notable changes to this project are documented here.
Format loosely based on [Keep a Changelog](https://keepachangelog.com/).

## [Unreleased]
### Added
- **Apex switch on the Raider A16 HX B8WH** (`265KIMS1`, model database 20270205, [#360](../../issues/360), thanks @warenbe):
  the owner's capture with Apex on in MSI Center shows the value, so the Extreme tile gets its APEX switch, off until you
  turn it on, and Apex turned on in MSI Center shows as Extreme instead of Balanced.
- **New model: Vector 16 HX AI A2XWGG** (`15M4EMS1`, model database 20270207, [#477](../../issues/477),
  [#478](../../issues/478), thanks @josebot1195-ux): the owner's capture with all four scenarios switched matches the
  standard recipes, and the curve report puts both fan curves at the usual addresses. Fan speed is read from both
  fans. The entry was experimental until the owner's power test (below).

### Changed
- **Crosshair 16 HX E14WGK is a tested model** (`2653EMS1`, model database 20270213) - @AiM-lab-owl's extended power test
  ([#488](../../issues/488)) and hardware checks ([#486](../../issues/486)): every profile read back as written, Silent ran
  the fans at about 2765 instead of 3985 rpm with no loss of work, Extreme did 115 % of Balanced's work. A repeat curve
  report ([#487](../../issues/487)) confirms both fan curves again. The 73rd tested model.
- **Vector 16 HX AI A2XWGG is a tested model** (model database 20270209) - @josebot1195-ux's power test
  ([#482](../../issues/482)): every profile read back as written, Silent ran the processor at 45 W against Balanced's
  55 W with the fans at about 3070 / 3390 instead of 3950 rpm, Extreme at 65 W. The 72nd tested model.
- **GE76 Raider 10UE: backup path test passed** (`17K2EMS1`, [#471](../../issues/471), thanks @nxxxzsorteo-cell): every profile
  read back as written and Super Battery held the processor to 21 % of Extreme's work.
- **Graphics mode switch confirmed on eight more boards** (model databases 20270204, 20270206, 20270208, 20270209, 20270211 and 20270212): Vector 16 HX
  A13V / Raider GE68 HX 14VIG (`15M1IMS2`, [#473](../../issues/473), thanks @dodi6161), Vector GP68 HX 13V (`15M1IMS1`,
  [#474](../../issues/474), thanks @mara-zhu), Sword 16 HX B13V / B14V (`15P2EMS1`, [#472](../../issues/472), thanks
  @skandy121), Pulse 16 AI C1VGKG / C1VFKG (`15P3EMS1`, [#475](../../issues/475), thanks @TingKaiChang-fify),
  Katana 15 B12VEK / B12VFK / B12VGK / B12UDXK (`1585EMS2`, [#479](../../issues/479), thanks @VyMero),
  Vector 16 HX AI A2XWGG (`15M4EMS1`, [#481](../../issues/481), thanks @josebot1195-ux), Vector 16 HX AI / Raider 16 HX AI
  A2XWHG / A2XWIG (`15M3EMS1`, [#483](../../issues/483), thanks @pumpkin-bot) and Stealth A18 AI+ A3XWHG / A3XWJG
  (`183KIMS1`, [#484](../../issues/484), thanks @D4rXiD3). Each owner
  took the switch through all six directions with GhostDeck 1.51.0. On these boards the
  consent no longer has the *I may be the first* box, and the bar on the Scenarios tab and the Dashboard widget are there
  without a test of one's own. The list reaches the app with the model database, so no update is needed.

### Fixed
- **Vector 16 HX A13V / Raider GE68 HX 14VIG: the camera switch and *Hard camera block* are gone** (`15M1IMS2`, model
  database 20270205, [#104](../../issues/104), thanks @dodi6161). They do not reach the camera on this board, and the block
  showed as on although nobody had turned it on.
- **Raider GE78 HX 14VHG / Vector 17 HX A14VHG: the camera switch and *Hard camera block* are gone** (`17S1IMS2`, model
  database 20270207, [#470](../../issues/470), thanks @Switchering), for the same reason: the owner's test shows that
  neither has any effect on the camera.

## [1.51.0] - 2026-12-27
### Added
- **Graphics mode switch, experimental** ([#70](https://github.com/wygodad/ghostdeck/issues/70),
  [discussion #88](https://github.com/wygodad/ghostdeck/discussions/88)): Hybrid, Dedicated card only or Integrated card only,
  the switch MSI Center calls GPU Switch, without MSI Center. Settings → *Experimental* → *Graphics mode (MUX)* shows which switch
  the laptop reports and the mode it is in. Switching is off by default: turning it on means reading a safety guide, saving a
  recovery bundle and typing a phrase. Every switch asks once more, then Windows shuts down, the laptop switches on by
  itself, starts twice and comes up in the new mode, and after the start a card says whether it worked. GhostDeck writes two
  bits of one firmware setting and two controller registers, the sequence the vendor's software uses, and nothing changes
  the mode automatically. Laptops with the older two-mode switch see their mode and nothing is changed there. Developed on
  a Raider GE78 HX 13V, which has been through all six directions; on any other model that reports the same switch the
  consent says that nobody has confirmed it there yet.
  A laptop that has been through every direction between its modes (the card shows the progress as a bar) unlocks a bar on
  the Scenarios tab and a Dashboard widget, *Graphics mode (MUX)* (tiles, a single tile or a list). *Send a report* opens a
  filled-in form once the full test is complete (it names the firmware the test was made on), and a checked report puts the model on the confirmed list for everyone
  and names its owner on the Models tab, where the confirmed switch is a feature of its own (a filter, a tile and a column). The list
  travels in the signed model database (from 20270203), so a model is added without a release. `--gpu-mode status` reads the state as JSON
  ([GPU-SWITCH.md](docs/GPU-SWITCH.md), [TECHNICAL.md §95](docs/TECHNICAL.md), [FAQ](docs/FAQ.md)).
- **A fresh Windows no longer needs MSI Center installed first** ([discussion #56](https://github.com/wygodad/ghostdeck/discussions/56)).
  A new Windows install has no description of the laptop's control interface (it arrives with MSI Center), so GhostDeck said
  "unsupported" there. Now a card offers to add **GhostDeck's own description** of that interface: two WMI class definitions
  under GhostDeck's own names, written from public documentation and handed to Windows' MOF compiler from memory. No file, no
  registry value, no driver and no service; nothing of MSI's is redistributed, read or changed, and where MSI's description is
  present GhostDeck uses it and adds nothing. After *Add* the app makes a real read through the new classes: if the laptop
  answers it works from that moment, with no restart, and if not the definitions are removed again. A card under Settings →
  System shows the state and has *Remove*; `--wmi-description <status|add|remove>` does the same from a command line. Measured
  on the development machine next to MSI's classes: of 256 EC registers read through both, 254 were identical and the other two
  are live values that also changed between two reads through MSI's classes. Not measured on a Windows
  that never had MSI's description, which is why every machine is proven by a real read before anything is kept.
  Definitions you agreed to that Windows loses later (a repaired WMI repository) are put back at the next start without a
  second question, kept only once the laptop has answered through them, and noted in the change history; *Remove* ends that.
  Not covered: older laptops on the backup WMI path, which use other classes of MSI's description and on a fresh Windows
  still need MSI's software installed once. The bug report form has a new answer for MSI Center, *Never installed on this
  Windows* ([OWN-WMI-DESCRIPTION.md](docs/OWN-WMI-DESCRIPTION.md), [MSI-WMI-SCHEMA.md](docs/MSI-WMI-SCHEMA.md),
  [TECHNICAL.md §19.11 and §93](docs/TECHNICAL.md), [FAQ](docs/FAQ.md), [BACKUP-PATH.md](docs/BACKUP-PATH.md)).
- **A frametime chart in the gaming overlay** (roadmap #8): a new item *Frametime chart (10 s)* under Settings → Gaming, off by
  default, in the card and in the bar. It draws the last ten seconds of the game's frametimes: a low, level line is a smooth
  game, a spike with a red dot is a stutter, and a line that moved up and stayed there is a game that got slower. The FPS
  number is an average over three seconds, so a single long frame hardly moves it. No extra readings: the chart uses the
  frames the FPS counter already collects ([TECHNICAL.md §29.4](docs/TECHNICAL.md), [FAQ](docs/FAQ.md)).
- **A crosshair or a scene for each game** (roadmap #1 and #120): Settings → Gaming → *Games*. Add a game, pick a crosshair
  or a scene for it, and it comes on by itself when the game starts. After the game the laptop goes back to what was on
  before: the settings the scene changed go back, the rest stays as you left it. For a scene there is a switch per game
  that turns this off. Games are picked from the ones played recently, the
  installed ones (Steam, GOG, Epic, Ubisoft, EA, Battle.net and your own folders, only after you agree), the programs
  running now, or a file ([TECHNICAL.md §92](docs/TECHNICAL.md), [FAQ](docs/FAQ.md)).
- **A crosshair button in the report after a game**: amber, with *Pick a crosshair* above it, while the game has none. One
  click opens your crosshairs, and the report then stays until you close it.
- **A colour for a scene**: picked in the scene editor and used on the scene's card, in the Dashboard's Scenes widget, in
  the tray menu and in the message when the scene is applied. The editor's crosshair row now shows the crosshairs as
  pictures and scrolls when there are many.
- **A monitor for the gaming overlay** (roadmap #20): *Monitor* under Settings → Gaming → *Gaming overlay* lists the connected monitors, and
  dragging the overlay to another one changes the same setting. While that monitor is not connected the overlay shows on
  the main one, and it goes back by itself when the monitor is connected again. *Corners* now means the corners of the
  monitor the overlay is on ([TECHNICAL.md §20.7](docs/TECHNICAL.md), [FAQ](docs/FAQ.md)).
- **A monitor for the crosshair** (roadmap #120): Settings → Gaming → *Crosshair* has a *Monitor* list of its own, the
  main monitor by default. It no longer follows the overlay's saved place, so the overlay can sit on a second monitor
  while the crosshair stays over the game.
- **OverDrive switch for the built-in screen** - Settings → Power → *Display*, on laptops whose controller and screen both
  have the function. OverDrive makes the pixels change colour faster, so moving things leave less of a blurry trail; the "?"
  next to the switch explains it, including the thin edge that fast movement can get on some screens. GhostDeck changes
  nothing until you move the switch; after that your choice is set again when it starts and after sleep, or as soon as
  the laptop's screen comes on when the lid was closed. The diagnostic
  package now names the built-in screen's model ([TECHNICAL.md §94](docs/TECHNICAL.md), [FAQ](docs/FAQ.md)).
- **Fn and Windows key swap on 22 more firmware versions** - on models where it is not on record which side each key is on,
  Settings → System → *Keyboard layout* now has one button, *Swap Fn and Windows*. Press it again to swap them back. From a
  command line: `--fnswap toggle` ([TECHNICAL.md §47](docs/TECHNICAL.md)). On every model the swap is now read back, and a
  laptop that did not take it is reported instead of a success.

### Fixed
- **The main window no longer opens where it cannot be reached** - its saved place was kept as long as the window touched
  any screen, even with a few pixels of its border. After a second monitor moved to the other side of the laptop the window
  opened almost entirely off the screen. The saved place is now kept only while the title bar can be grabbed on some screen;
  otherwise the window opens in the middle of the main one.
- **The gaming overlay stays on the monitor you left it on** - its place was saved, but every time the overlay was shown
  or one of its settings changed it was pushed back onto the main monitor. A monitor to the left of or above the main one
  was not remembered at all. On monitors with different scaling the panel is now also measured at the scale of the
  monitor it is on.
- **The gaming overlay no longer pauses when it refreshes the drive temperatures** - the overlay
  asked Windows for the drive list on the window thread once every ten seconds (twenty with the
  GhostDeck window closed), and that query takes about half a second on a busy desktop. Unless the
  SSD alert or the SSD tray icon happened to refresh the list first, the overlay and the GhostDeck
  window froze for that long. The overlay, and the battery-time text of the tray icon, now show
  the last known values and refresh them in the background, as the Status tab already did.

- **Letters with a tail are no longer cut in the text boxes of GhostDeck's cards and in the scene names** on the Scenarios tab.

- **A profile or a fan curve picked while Fan Boost runs now stays after it.** Switching Fan Boost off put back the fan
  mode from before it, so Silent picked in the meantime lost its quiet fans and its power limit, although GhostDeck still
  showed Silent. The same happened with a curve switched on during Fan Boost, and with a profile another program set.
- **Closing GhostDeck during a fan test waits until the fans are back.** The measurement on the *Fan curve* page and the
  check of the second fan table put the fan curve back when they end; the program could be gone before they did. The
  profile the test had to leave, Silent for example, comes back too, and an update installed from the *Updates* tab waits
  the same way.
- **A scene switches HDR on every display and the microphone on every device it is meant for.** With two HDR displays and
  one of them already on, the other one stayed off.
- **A curve assigned to a profile that the laptop refuses is named in the change history**, instead of being left out
  without a word.
- **The profile from before sleep does not replace one you pick in the first seconds after waking the laptop.**
- **The battery time disappears as soon as you plug in the charger**, in the overlay, on Status and in the tray icon's
  text. It stayed for up to 15 seconds.
- **The overlay opens also when the laptop does not answer at that moment.** It then shows dashes and fills in with the
  next reading.
- **The Windows power card (Settings → Power) fits its lists and buttons again when the page's scroll bar appears or goes.**
  The right end of the power mode buttons could be cut off until the next refresh.

### Changed
- **The diagnostic package leaves out the games and the paths**: `settings.json` in the package says how many games there
  are, not which ones or where they are installed. The lines about games in the change history lose their text, the file
  name of an FPS snapshot loses the game's name, and the error log goes in without file and folder paths.
- **Ten more owners in the model credits** (model database 20270127) - their captures or power tests confirmed how
  GhostDeck's profiles work on their laptops: @Sheidy007 (Stealth 17 Studio A13VI, [#82](../../issues/82) /
  [#83](../../issues/83)), @remi-scarlet-1 and @robynny169 (Stealth 16 AI Studio A1VFG, [#96](../../issues/96) /
  [#211](../../issues/211)), @vadivelcv (Modern 14 H D13M, [#155](../../issues/155)), @userman21-d (Modern 14 B11MOU,
  [#170](../../issues/170)), @rgv890 (Katana 15 B12UDXK, [#184](../../issues/184) / [#253](../../issues/253)),
  @knyaz-ostrov (Katana GF76 12UE, [#217](../../issues/217) / [#218](../../issues/218)), @Jasper0122333 (Prestige 16 AI
  Evo B1MG, [#261](../../issues/261)), @Trl-gger (Vector GP66 12UGS, [#267](../../issues/267)) and @urbanitesinaframe
  (Creator 17 B11UE, [#346](../../issues/346)).
- **Stealth A18 AI+ A3XWHG / A3XWJG is a tested model** (model database 20270128) - two power tests from @D4rXiD3
  ([#464](../../issues/464)): every profile read back as written, Silent ran the processor at 53 W against Balanced's
  91 W on slower fans, Extreme at 122 W.
- **Venture 16 AI A2HMG recognised** (experimental, model database 20270128) - a new firmware, `2612EMS1`, from
  @a4havi-lab's capture ([#435](../../issues/435)): the power modes of Balanced, Extreme and Super Battery are the ones
  GhostDeck writes. MSI Center's ECO-Silent also sets a quieter fan mode there; GhostDeck's Super Battery leaves the fans
  on automatic. The laptop has one fan, so the curve editor shows one curve.
- **Bravo 15 B5DD: the backup path test passed and the fan-curve editor is on** (model database 20270128) - @merdow's
  test ([#453](../../issues/453)): every profile read back as written, Super Battery at 61 % of Extreme's work, and the
  fan followed the raised table (about 2300 to 5100 rpm).
- **Bravo 15 B5DD is a tested model** (model database 20270129) - after the passed path test @merdow confirmed the two
  things the test cannot measure ([#453](../../issues/453)): Silent is clearly quieter than Balanced under a light
  load, and switching profiles is stable. The 70th tested model.
- **Venture 16 AI A2HMG is a tested model** (model database 20270130) - @a4havi-lab's power test
  ([#467](../../issues/467)): every profile read back as written, Silent ran the processor at 20 W against Balanced's 35 W
  with the fan at about 2390 instead of 3210 rpm, Extreme at 42 W. The 71st tested model.
- **Raider GE68 HX 14VIG / Vector 16 HX A13V: Super Battery writes the eco mode** (`15M1IMS2`, model database 20270131,
  [#104](../../issues/104)) - the value MSI Center uses for ECO-Silent (`0xC2` with the battery limiter) in place of
  `0xC6`, which is MSI Center's Manual mode. It is the value of this board's family; its effect on this firmware has not been
  measured.
- **GF63 Thin 9SCSR on the backup WMI path** (`16R4EMS2`, model database 20270131, [#469](../../issues/469), thanks
  @ling2e) - the data-block layout from the owner's report; profile switching unlocks once the path test passes.
- **Vector 17 HX A14VHG** (`17S1IMS2`, model database 20270131, [#470](../../issues/470), thanks @Switchering) - the name
  added to the tested Raider GE78 HX 14VHG; the owner's capture matches Silent, Balanced and Extreme.
- **GE76 Raider 10UE on the backup WMI path** (`17K2EMS1`, model database 20270202, [#471](../../issues/471), thanks
  @nxxxzsorteo-cell) - the data-block layout from the owner's report, whose four scenarios match the recipes; profile
  switching unlocks once the path test passes. The fan speed is shown in percent only, because the rpm slots read 0 there.
- **17 more models marked as single-fan** (model database 20270201) - MSI Center lists them with one fan, and on the five
  whose captures show a turning fan only one tachometer reads. The Fan curve page now shows one graph for them instead of two and
  writes table 1, as MSI Center does. Table 2 stays as it was, so the fan can be louder than the curve shows; a note above
  the graph says so and points to the *Write to both fan tables* switch, which puts the one curve into both
  ([FAQ](docs/FAQ.md)). Firmware: `13Q2EMS1`,
  `13Q3EMS1`, `14C4EMS1`, `14C6EMS1`, `14D2EMS1`, `14D3EMS1`, `14P1IMS1`, `14P1IWS1`, `15A1EMS1`, `15A3EMS1`, `15H1IMS1`,
  `15H3IMS1`, `15QLIMS1`, `16R6EMS1`, `16R7IMS1`, `16RKIMS1`, `16RKIMS2`.

## [1.50.0] - 2026-12-23

> **Updating from 1.46 or earlier?** Download this version by hand from the Releases page. From this version the release
> file is named `GhostDeck-win-x64-net10.exe`, so the updater in 1.46 and earlier opens the release page instead of
> replacing your copy. If the new version does not start, install the
> [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) from Microsoft. From 1.47 the Updates tab
> handles this itself.

### Added
- **Status → Disks answers six more questions.** Under a drive's bars: how the week compares with the one before it, in
  percent, and the day the drive was written to most, with its date. New cards show at what hour of the day the most is
  written (the average of the last seven days) and who writes to each drive (programs, Windows itself, program not
  identified). In the list for the last hour and for today, a program that was not among yesterday's ten, although it has
  written enough to be, is marked "new".
  A card under the list names the eight single files written to most in seven days, each with its program and folder. All
  of it is read from the history the app already keeps; "who writes", the mark and the files need *Track files and
  programs*.
- **Status → Disks: the last seven days hour by hour.** A card per drive with one square for every hour of the last seven
  days: the more was written, the brighter the square, in fixed steps from under 100 MB to over 20 GB. Pointing at a
  square names its day, hour and amount.
- **Each drive's temperature** on its card in Status → Disks, beside the rate of writing, when the drive reports it; amber
  from 70 °C.
- **Save or copy this view**, a button in Status → Disks: the drives, their days and hours and the programs as a picture
  (PNG), or the main figures (totals, days, records, programs) as text in the clipboard, for a report or a forum post.
  Your Windows user name is replaced by "…" in the folder paths; other folder names are shown as they are. A camera in the
  corner of each drive's card does the same for that one card.
- **The disk write alert can watch a whole disk.** A third limit in Settings → Automation, for everything written to one
  disk since midnight by all programs together: 30, 50, 100, 200, 500 or 1000 GB, off by default. It needs no file
  tracking; with tracking on, the card also names the three programs that wrote most. Each disk is reported once a day.
- **A weekly disk summary**, a card for the calendar week that ended: what was written to each disk, the change against
  the week before, the seven days as bars and the three programs that wrote most. Off by default (Settings → Automation →
  *Weekly disk summary*); it waits while a game or another program fills the whole screen. *Last week's summary* in Status →
  Disks opens it at any time, and the camera on the card saves it as a picture (PNG).
- **What is written to the disks, in the gaming overlay**: a new row *Disk write* in MB/s, all drives together (Settings →
  Gaming, off by default).
- **What was written to the disks during a game**, in the report after the game: the amount and the average per second,
  all drives and all programs together. The JSON and CSV exports have the amount too (`diskWrittenBytes`,
  `disk_written_bytes`).

### Changed
- **GhostDeck runs on .NET 10.** Microsoft ended support for .NET 8 on 10 November 2026; .NET 10 is its long-term support
  release, with fixes until November 2028. GhostDeck now needs the .NET 10 Desktop Runtime instead of .NET 8. Updating
  from 1.47 or 1.48 in the app: if the computer does not have .NET 10 yet, a card offers to install it together with the
  update, to open Microsoft's download page, or to cancel and keep the current version. The download stays one small
  file, now named `GhostDeck-win-x64-net10.exe` ([FAQ](docs/FAQ.md#why-does-ghostdeck-150-need-net-10)).
- **Ready for the next .NET move.** Before an update that needs a newer .NET, the app now checks the place Microsoft's
  .NET itself starts from (an install location set in `DOTNET_ROOT` counts too) and needs both parts of the runtime in a
  released version, so a preview build of .NET no longer counts as installed. When Microsoft's .NET installer finishes but
  asks for a Windows restart, the update waits until Windows has restarted: a card asks for the restart, the current version
  keeps running, and after the restart *Check now* and *Install* go straight through.
- **New FAQ entry:** what to do when, after an update, a Microsoft window asks to install .NET instead of GhostDeck
  starting ([FAQ](docs/FAQ.md#after-updating-a-microsoft-window-asks-me-to-install-net-instead-of-starting-ghostdeck)).
- **Columns of the disk charts have rounded tops**, on Status → Disks and in the Dashboard widget *Disk writes, hours*.
- **The arrows that move a drive's bars by a week are rounded buttons** that light up under the pointer, and so is
  "Today" beside them.
- **Settings → Automation is about equally long in both columns**: the alerts and the automation pause on the left; the
  scene schedule, the disk write alert and the weekly summary on the right.
- **FAQ: why a custom fan curve can't run in Silent** ([#437](../../discussions/437)) - with a table of the values and an
  animation.
- **GF63 Thin 9SC is a single-fan model in the curve editor** (`16R3EMS1`, model database 20270126,
  [#368](../../issues/368)) - the laptop has one fan, so the editor shows one curve and writes it to the first fan table,
  and the switch *Write to both fan tables (experimental)* is offered under it, as on every other single-fan model.
- **Stealth A18 AI+ A3XWHG / A3XWJG is recognised** (`183KIMS1`, model database 20270125, [#369](../../issues/369), thanks
  @D4rXiD3) - added as experimental from the owner's per-scenario capture, with fan speeds in rpm. The fan curve is
  unverified. A Power test would make the model tested.
- **Bravo 15 C7V / Katana A15 AI B8VG** (`158NIMS1`, model database 20270125, [#463](../../issues/463), thanks @xSUSASos) -
  the first power test from firmware `158NIMS1.10E`: every profile read back as written; added to the model's credit.
- **Creator Z17 A12UGST: Extreme writes the value MSI Center Pro uses** (`17N1EMS1`, model database 20270124,
  [#461](../../issues/461), thanks @ZuwaiiVR) - `0xD2 = C0` instead of `C4`; the owner's capture confirms the other three
  profiles. The model stays experimental until a Power test with the new value.
- **Raider GE77 HX 12UGS / Vector GP76HX 12UHS shows its fan speeds** (`17K5IMS1`, model database 20270124,
  [#460](../../issues/460), thanks @MasonHXTI) - in rpm, on Status and in the power test report.
- **Vector A18 HX A9WHG** (`182LIMS1`, model database 20270124, [#62](../../issues/62), thanks @stark23x) - another owner's
  capture matches the recipes; added to the model's credit.
- **Vector GP76HX 12UHS** (`17K5IMS1`, model database 20270123, [#460](../../issues/460)) - the name added to the Raider
  GE77 HX 12UGS entry, which has the same EC firmware line. The entry stays experimental until a Power test.
- **GF65 Thin 9SE / 9SD on the backup WMI path** (`16W1EMS1`, model database 20270122, [#458](../../issues/458), thanks
  @paiva310-del) - the owner's block report shows the Dragon Center-era layout, so the app recognises the laptop now.
  Profile switching unlocks after the path test.
- **Creator Z17 A12UGST** (`17N1EMS1`, model database 20270122, [#456](../../issues/456), thanks @ZuwaiiVR) - a second
  owner's curve report confirms the fan-curve addresses; added to the model's credit.
- **Bravo 15 B5DD on the backup WMI path** (`158KEMS1`, model database 20270121, [#453](../../issues/453), thanks
  @merdow) - the owner's block report shows the Dragon Center-era layout, so the app recognises the laptop now; the
  values of Silent, Balanced and Extreme match the recipes. Profile switching unlocks after the path test.
- **Stealth 18 HX AI A2XW** (`1833EMS1`, model database 20270121, [#455](../../issues/455), thanks @mzdyb) - another
  owner's curve report confirms the fan-curve addresses; added to the model's credit.
- **Raider GE78 HX Smart Touchpad 13V is a tested model** (`17S2IMS1`, model database 20270120,
  [#449](../../issues/449), [#450](../../issues/450), [#451](../../issues/451), thanks @necrospiritus) - the capture
  matches the recipes, the fan curve is verified and the fan speeds are shown. In the power test every profile read back
  as written; with the graphics card fully loaded, Silent holds the processor at about 500 MHz and 8 W.
- **Raider GE78HX 13V** (`17S1IMS1`, model database 20270120, [#446](../../issues/446), [#447](../../issues/447),
  [#448](../../issues/448), thanks @alex625051) - another owner's capture, curve report and clean power test match; added
  to the model's credit.
- **Three models confirmed by owners' captures** (model database 20270119): Delta 15 A5EFK (`15CKEMS1`,
  [#441](../../issues/441), thanks @yavorskyivan2009-oss) - the first capture with the real Silent, all four recipes match;
  Stealth 15M A11UEK (`1563EMS1`, [#442](../../issues/442), thanks @azurebamboo) - all four match; Titan GT77HX 13VH
  (`17Q2IMS1`, [#438](../../issues/438), thanks @Halbouny) - Balanced, Extreme and Super Battery match. The owners join the
  models' credits.
- **Names and credits** (model database 20270118): Thin GF63 12VE / 12UCX gains the name 12VF (`16R8IMS1`,
  [#434](../../issues/434), thanks @enderbird), GF65 Thin 10SD / 10SDR / 10SE gains the name 10SER (`16W1EMS2`,
  [#436](../../issues/436), thanks @drivesave01plm-gif) - both owners' captures match the recipes in all four
  scenarios - and the second name of the Raider 16 Max HX B2WJ entry reads Raider 16 HX B2WI (`2651EMS1`,
  [#406](../../issues/406), thanks @eksprestren).
- **Prestige A16 AI+ A3HMG, Summit A16 AI+ A3HMTG is a tested model** (`159KIMS1`, model database 20270117,
  [#425](../../issues/425), thanks @Khamigen) - the entry gains the Summit name and the fan speed readout. The owner's
  power test read every profile back as written: Silent ran at 31 W, Balanced at 41-52 W and Extreme at 68 W.
- **Thin GF63 12VE / 12UCX** (`16R8IMS1`, model database 20270116, [#432](../../issues/432), thanks @isaac-68) - the
  entry gains the name 12UCX; the owner's extended power test read every profile back as written with 0 % drift, Silent
  did 88 % of Balanced's work at 20 W instead of 25 W, and Extreme added 24 % at 44 W. The owner joins the model's credit.
- **New model: Crosshair 16 HX E14WGK** (`2653EMS1`, model database 20270115, [#428](../../issues/428),
  [#430](../../issues/430), thanks @AiM-lab-owl) - the owner's capture with all four scenarios switched matches the
  standard recipes, and the curve report puts both fan curves at the usual addresses. Fan speed is read from both
  fans. The entry is experimental until a power test.
- **Crosshair A16 HX E8WGXK is a tested model** (`265LIMS1`, model database 20270114, [#426](../../issues/426), thanks
  @kern068) - the owner's power test read every profile back as written (4 % drift); Silent did 95 % of Balanced's work
  at 76 W instead of 85 W on slower fans, and Extreme added 8 % at 114 W.
- **Delta 15 A5EFK** (`15CKEMS1`, model database 20270113, [#367](../../issues/367), thanks @tanjamado) - a third
  owner's MSI Center capture with the scenarios switched matches the recipes for Balanced, Extreme and Super Battery, and
  the backup path test passed on that laptop; the owner joins the model's credit.
- **GS66 Stealth 10UE / 10UH is a tested model** (`16V3EMS1`, model database 20270112, [#354](../../issues/354), thanks
  @bankarbengt) - its backup path test had passed with the fan-curve step, and the owner has now confirmed Silent
  noticeably quieter than Balanced under a light load and switching stable with all four profiles. Fan Boost stays
  unavailable on this model ([BACKUP-PATH.md](docs/BACKUP-PATH.md)).
- **Titan 18 HX Dragon Edition, Titan 18 HX AI A2XWJG** (`1824EMS1`, model database 20270109,
  [#417](../../issues/417), thanks @Kracin-mgdn) - the entry gains the name A2XWJG, which the laptop itself reports; the
  owner's extended power test read every profile back as written with 0 % drift, Silent did Balanced's work on slower
  fans and Extreme added 18 % at 90 W until the test's 99 °C guard stopped it. The owner joins the model's credit.
- **Pulse A16 AI+ C3HWFKG** (`15PKIMS1`, model database 20270111, [#424](../../issues/424), thanks @AiM-lab-owl) - a
  capture with all four scenarios switched matches the recipes; added to the owner's credit for this model.
- **Katana 17 B12UCXK / B12VGK / B12VEK is tested** (`17L5EMS2`, model database 20270110, [#419](../../issues/419) /
  [#420](../../issues/420) / [#421](../../issues/421), thanks @AiM-lab-owl) - a capture with all four scenarios switched
  matches the recipes, and a clean power test shows Silent capping power (90 % of Balanced's work, 30 vs 37 W) and Extreme
  adding 5 %. The fan speed readout is on for this model, as 16-bit pairs. The owner joins the model's credit.
- **New model: Alpha 15 A3DDK** (`16U6EMS1`, model database 20270108, [#403](../../issues/403)) - a
  board of the Dragon Center generation that is in neither the database nor msi-ec until now, added with that generation's
  block layout and standard recipes so its backup path test can run; profile switching stays locked until it passes.
- **GS66 Stealth 10UE / 10UH** (`16V3EMS1`, model database 20270107, [#415](../../issues/415), thanks @paehler) - a second
  owner's block report with all four scenarios switched in Dragon Center matches the recipes, Super Battery included; the
  owner joins the model's credit.
- **GF63 Thin 9SC: the fan curve is on** (`16R3EMS1`, model database 20270106, [#368](../../issues/368), thanks
  @kilimon) - a second owner's backup path test on 1.48.0 passed after a cold boot with no MSI software, and its curve step
  showed the fan following the raised table (3106 to 3701 rpm while the processor cooled), so the fan-curve editor is now
  available on this model ([BACKUP-PATH.md](docs/BACKUP-PATH.md)). The owner joins the model's credit.

### Fixed
- **Status → Disks: a disk without a drive letter stands after the others**, not before disk C.
- **The report after a game no longer writes its last line under the buttons** when the figures are long: the line gets
  smaller letters, or goes without the number of frames, which Status → Gaming shows.
- **Check now without a connection says that GitHub could not be reached**, instead of "You're on the latest version".
  Such a check no longer counts as the day's check either: when one is due, the next start of the app tries again.
- **A download that stops halfway ends with an error after a minute without data**, for the update and for Microsoft's
  .NET installer alike, instead of staying at the same percent.
- **The switch *Write to both fan tables (experimental)* keeps the second fan table safe when the laptop does not answer
  once.** Switching it on reads the second table first and saves a copy of it in the settings file; if either fails, the
  switch stays off, a message says why and nothing is written to the laptop. Switching it off forgets the saved table only
  once it is back in the laptop; if that write fails, the copy is kept and switching on and off again tries once more. The
  switch also no longer stays on screen in the *In action* view.
- **The two-table test and the fan sweep give the fans back even when the laptop refuses a write.** The fan tables and the
  fan mode go back separately, in up to three tries. If the tables cannot be written at all, the fan goes back to its
  automatic mode, in which the laptop does not use the test's flat curves. If something could not be put back, a message
  says so and what to do.
- **Both tests put back what the laptop held.** With the fan-curve switch off, the curves read from the laptop before the
  test come back, not the points drawn in the editor. The two-table test does not start when the fan tables or the
  temperatures cannot be read first, and neither test starts when the switch from Silent to Balanced did not go through.
- **Status → Disks: the dates over an earlier week's bars are no longer cut in a narrow window** when they carry the year,
  as they do from 1 January.
- **A disk write alert's card that waited behind another card past midnight says the date**, not only the time, so its
  "today" is not taken for the day it is read on.
- **The fan sweep on a single-fan laptop no longer reports a missing reading for fan 2.**
- **The switch *Write to both fan tables (experimental)* no longer covers the *Report fan curve* button** where its label
  is long (Polish at 100 % scale, for example): when the row is too narrow, the switch moves to its own row above.
- **Status → Disks at 125, 140, 150 and 175 % scaling** - the tails of letters such as g, p and y were cut by a pixel.
- **A GS66 Stealth 10UH with a BIOS named `E16V3INV` is recognised on the backup path** ([#415](../../issues/415), thanks
  @paehler) - the backup path read the board code only from BIOS versions ending in `MS` (`E16V3IMS.111`), so a unit whose
  BIOS reads `E16V3INV.102` (EC `16V3ENV1`) showed as unsupported. Any three letters after the board code are accepted now,
  and the board code leads such a unit to its model as before.

## [1.48.0] - 2026-12-05
### Added
- **Status → Disks: how much is written to each drive, and by what.** A sixth view on the Status page has a card per physical drive: the rate now, the last hour as a line, the figures for the last hour, today and since the drive was new, seven days as bars you can move back week by week, the drive's own wear figure and what is left of its rated endurance. A day's figure is coloured by how much it is (up to 30 GB, 30 to 100 GB, above). These totals come from the drive's own counter, are always on and cost next to nothing. With the switch *Track files and programs* (off by default) the view also lists the ten programs that wrote most and, drive by drive, the folders and files the bytes went to, for the last hour, today, 7 days, 30 days, a year or all time. The Windows registry has a row of its own: its files are written by Windows for whoever changes the registry, so the row names the programs that change it, each with its share and the key it changes most (from short samples, and the row's card says so). Thirty days are kept in detail, older days by folder with no time limit; a card shows what the history takes on the disk, deletes it month by month and exports a range as CSV. Nothing is sent anywhere. See [TECHNICAL.md](docs/TECHNICAL.md) §91 and the [FAQ](docs/FAQ.md).
- **Disk write alert.** Settings → Automation has a new card, off by default: GhostDeck tells you when one program writes more than a limit to one disk in the last hour (5 GB by default) or since midnight (20 GB). The message names the program, the disk and the file written to most; it comes as the on-screen message, as a card with *Show details* and *Don't alert for this program*, and always as a line in the change history. When the program is not known, the folder written to is named instead. A program or a folder you do not want to hear about goes on a list of exceptions, from the card, from the row menus on Status → Disks or in the settings, where *+ Add* offers the programs seen writing. The alert needs file tracking; it stops nothing and sends nothing.
- **Three Dashboard widgets for disk writes.** *Disk writes* (what was written to a disk since midnight, in the colour of the day's level), *Disk writes, hours* (a bar per clock hour for the last 6 to 48 hours) and *Writes the most* (the programs that wrote most in the last hour, today or seven days). The first two work without file tracking; a click on any of them opens Status → Disks.

### Changed
- **The dark theme reaches the title bar and the scroll bars.** The title bar of the main window, the report window, the EC view and the test dialog is dark in the dark theme, and scrolling pages have Windows' dark scroll bars. The light theme keeps the system's look.
- **GhostDeck asks the hardware less often.** The tray, the overlay, the Status page and the live fan view each read the same sensor bytes on their own; they now share one reading (at most 2.5 s old, the curve tables on Status 15 s), and the pages of a minimized window stop their periodic reads. On Windows 11 every such read also made Windows change a value in the registry, so this is fewer writes to the system drive as well: measured on the author's laptop, GhostDeck's own reads were behind almost all changes to the `SOFTWARE` hive. Writes, read-modify-write steps and the tests still read the hardware every time.
- **Right-click menus have taller lines.** The tray menu and the other menus in GhostDeck's colours use a 10 pt font with more room above and below every line, and their marks sit in the middle of the line.
- **Stealth A16 AI+ A3XWHG / A3XWIG** (`15FLIMS1`, model database 20270101, [#399](../../issues/399), thanks
  @Fleishmann83) - a second owner's power test on firmware .107 read every profile back as written with 0 % drift; the
  entry gains the name A3XWIG, which that owner gives for the machine, and the owner joins the model's credit.
- **Vector GP77 13VG is a tested model** (`17K7EMS1`, model database 20261226, [#380](../../issues/380),
  [#381](../../issues/381), [#382](../../issues/382), thanks @stimul14): two clean power tests read every profile back
  as written (2 % and 1 % drift); Silent did Balanced's work on fans at about 2700 rpm against 3800-4300, and Extreme
  matched Balanced under the combined CPU and graphics load. The owner's two-table test shows that the CPU fan follows
  the higher of the two curve tables and the GPU fan its own table only.
- **Bravo 15 C7V / Katana A15 AI B8VG** (`158NIMS1`, model database 20261222, [#375](../../issues/375), thanks
  @SixPathsofPain) - a clean power test on firmware 1.10F, the first report from that firmware: every profile read back
  as written and the run ended 0 % slower than it started; the owner joins the model's credit.
- **GS66 Stealth** (`16V1EMS1`, model database 20261223, [#377](../../issues/377), thanks @AFencehopp3r) - a third owner's
  Dragon Center capture matches the recipes in all four scenarios, Silent included; added to the model's credit.
- **Stealth 16 AI+ B3WI / B3WH** (`2631EMS1`, model database 20261224, [#376](../../issues/376), thanks @AiM-lab-owl) -
  a clean extended power test under a CPU and graphics load: Silent 108 % of Balanced's work, Extreme 100 %, Apex 115 %;
  the run joins the owner's issues in the model's credit.
- **GE66 Raider / GP66 Leopard** (`1543EMS1`, model database 20261225, [#385](../../issues/385), thanks @NicoDemo-3) -
  a third owner's capture on MSI Center 2.0.76, real Silent included, matches the recipes in all four scenarios, with
  all three hardware checks confirmed; added to the model's credit.
- **Cyborg 15 C13WEO / C2WF** (`15T1EMS1`, model database 20261227, [#387](../../issues/387), [#388](../../issues/388),
  thanks @Achillesfeel) - the app's own profiles read back as written, and the owner's measurement under one CPU load
  puts them apart: Silent 18.2 W, Balanced 32.9 W, Extreme 71.4 W. His two-table test shows the one fan following the
  higher of the two curve tables, the second single-fan board where that is measured
  ([TWO-FAN-TABLES.md](docs/TWO-FAN-TABLES.md)).
- **Vector GP77 13VG** (`17K7EMS1`, model database 20261228, [#390](../../issues/390), thanks @fabrika41rus) - the first
  capture from this laptop with the scenarios switched (MSI Center 2.0.48, real Silent included) matches the recipes in
  all four scenarios, which until now came from its sibling models; added to the model's credit.
- **Vector GP77 13VG** (`17K7EMS1`, model database 20261230, [#392](../../issues/392), [#394](../../issues/394), thanks
  @fabrika41rus) - the same owner's power test on firmware .102 is clean (every profile read back as written, 3 % drift)
  and shows Silent at 95 % of Balanced's work on fans at about 2700 rpm; the fan-curve report finds the test curve at the
  shipped addresses on this firmware too.
- **Pulse A16 AI+ C3HWFKG** (`15PKIMS1`, model database 20261229, [#393](../../issues/393), [#395](../../issues/395), thanks
  @AiM-lab-owl) - a second owner confirms the fan curve and runs a clean extended power test: Silent 86 % of Balanced's
  work at 31 W instead of 48 W, Extreme 127 % at 87 W, in line with the first owner's run; added to the model's credit.
- **Alpha 17 C7VF / C7VG** (`17KKIMS1`, model database 20261231, [#402](../../issues/402), thanks @yuan7s) - a second
  owner's capture on MSI Center 2.0.48, real Silent included, matches the recipes in all four scenarios; added to the
  model's credit.
- **New model: Crosshair A16 HX E8WGXK** (`265LIMS1`, model database 20270102, [#404](../../issues/404),
  [#405](../../issues/405), thanks @kern068): the owner's capture on MSI Center 2.0.48, real Silent included, matches the
  standard recipes in all four scenarios, and the fan curve is verified on both fans. Experimental until a power test.
- **Raider 16 Max HX B2WJ / B2WI** (`2651EMS1`, model database 20270103, [#406](../../issues/406), thanks @eksprestren) -
  a second owner's capture on MSI Center 2.0.48, real Silent included, matches the recipes, with all three hardware
  checks confirmed; the B2WI name joins the entry (same B2WX series) and the owner joins the model's credit.
- **GF63 Thin 11UC / 11SC: fan curve verified** (`16R6EMS1`, model database 20270104, [#407](../../issues/407), thanks
  @boudywho) - the curve report on firmware .106 finds the test curve byte for byte at the shipped addresses; the owner
  joins the model's credit.
- **GS65 Stealth Thin 8RE / 8RF on the backup WMI path** (`16Q2EMS1`, model database 20270104,
  [#408](../../issues/408), thanks @tinguspingus8) - the owner's block report shows the Dragon Center-era layout, so the
  entry gains it. All four scenarios of that capture held the same values (fan mode `0x8C`), so the recipes stay
  msi-ec's and profile switching stays locked; the next step is a report with Dragon Center switching the modes.
- **Katana 17 HX B14WGK / B14WFK is a tested model** (`17L7EMS1`, model database 20270105, [#409](../../issues/409),
  [#410](../../issues/410), thanks @AiM-lab-owl) - a third owner on firmware .106 confirms all three hardware checks
  (Silent quieter or lower power than Balanced, Extreme full power, stable switching); the recipes rest on the two
  earlier captures, and the owner's curve report confirms the curve addresses a third time. The owner joins the model's
  credit.

### Fixed
- **Fan Boost off hands the fans back also when the first write fails.** Switching Fan Boost off writes the fan mode back so the fans come down. When that write did not go through, the switch-off was reported as done and the fans could stay at full speed. The mode now stays owed and is tried again by the timer and by the "once cooled" rule, up to six times, and a manual switch-off says what is missing; a fan mode set on purpose in between (a profile, a curve, the stock fans) settles it. A switch-off that finds Fan Boost off already writes nothing.
- **The SSD temperature alert follows one drive.** The time a drive has spent above the limit belongs to that drive: another drive of the same model that takes its number does not inherit it, and changing the limit starts the count again.
- **The backup path test starts after a cold boot without Dragon Center** ([#368](../../issues/368), thanks @kilimon) -
  before its first write the test reads the shift mode and accepted only a value a Dragon Center or MSI Center scenario
  leaves (`0xC?`). On a laptop where no MSI software has run since boot the firmware holds its boot value `0x80` there,
  so the test refused to start, with nothing written (GF63 Thin 9SC without Dragon Center). It now accepts `0x80` as a
  starting point too and, like any value it finds, writes it back at the end.
- **A long power-test report fits GitHub's form** ([#376](../../issues/376), thanks @AiM-lab-owl) - the extended run on a
  laptop with a fourth performance mode (Apex) wrote a report of about 75,000 characters, more than the 65,536 GitHub
  accepts in an issue, so it could not be pasted. The saved file still holds the whole report; the copy on the clipboard
  now leaves out the per-second samples of the warm-up and of the repeated Balanced phases when the report would not fit
  (their figures stay in the tables), says which ones and names the file. The page shows a note when that happens, and
  the form's report field explains it. Shorter reports are copied unchanged. See
  [TECHNICAL.md](docs/TECHNICAL.md) §60.13.

## [1.47.0] - 2026-11-24
### Added
- **An update that needs a newer .NET asks first.** When a GhostDeck release needs a newer version of Microsoft's .NET Desktop Runtime than the one on your computer, the update no longer goes ahead on its own. A card offers to install .NET together with the update, to open Microsoft's download page, or to cancel and keep the current version. This is the only case in which GhostDeck installs anything, and it only happens after that click. See the FAQ "Does GhostDeck install anything on my computer?".
- **Fan Boost turns itself off once the laptop has cooled.** Settings → Power has a second rule next to the timer: *Turn Fan Boost off once cooled*, below 55 to 80 °C. Fan Boost then stays on until the hotter of the processor and the graphics card has held below that temperature for about ten seconds (and for at least half a minute in any case), and hands the fans back to the profile. The timer keeps working beside it and is the upper limit when both are set; the on-screen message and the change history say which of the two ended it. The "?" next to the setting explains that both the processor and the graphics card are watched, so Fan Boost does not stop while the graphics card is still hot.
- **The temperature alert card has buttons.** The card that reports a high temperature now offers *Turn on Fan Boost* and *Switch to Silent*, each only where it applies (no Fan Boost button while it is already on or on the backup WMI path, no Silent button in Silent). The cross in the corner closes the card without doing either.
- **Automation pause.** Settings → Automation has a new card: the scene schedule and the battery rules do nothing for 2 hours, until tomorrow morning, for 3 to 30 days or for a number of days of your own, and come back on their own; *Resume now* ends it early. When the pause ends, the schedule window that is running at that moment is applied, as at startup. Alerts, travel mode, Fan Boost and the profile switch on AC / battery are not paused; an amber note on the card lists what is paused, what keeps working and what happens when the pause ends.
- **Scenes to a file and back.** The Scenarios tab has *Import…* and *Export…* next to *Add scene*, and a scene card's right-click menu has *Export…* for that one scene. The file is plain JSON. Imported scenes are added next to yours, never over them: each gets a free name, hotkeys are not carried over, and what the file names but this computer does not have (a fan-curve preset or a crosshair preset by that name, the display a refresh rate was picked for) is left out of the scene.
- **History charts as a picture.** Status → History has a *PNG* button next to *Export…*: it saves the charts as you see them (theme and time range included) under one line with the app version, model, firmware, time and range, ready for a report or a forum post.

### Changed
- **Right-click menus follow the theme.** The tray icon's menu and the scene card's menu were drawn in the light Windows style whatever the theme; they are now drawn in GhostDeck's colours in both themes, submenus included. The on / off dots and the profile colour chips in the tray menu are drawn at the menu's size, so they no longer stay small at high display scaling. Thanks @ymg2006 for the idea ([#371](../../pull/371)).
- **GS66 Stealth is a tested model** (`16V1EMS1`, model database 20261221, [#291](../../issues/291), thanks
  @MyatThuyaAung and @SFIsaksen): its path test passed on the backup WMI path, and the owner confirmed Silent quieter than
  Balanced under a light load and switching stable over days. The fan-curve editor stays off for this model
  ([BACKUP-PATH.md](docs/BACKUP-PATH.md)).
- **New model: Vector GP77 13VG** (`17K7EMS1`, model database 20261220, [#372](../../issues/372),
  [#373](../../issues/373), thanks @stimul14): a new board of the GE76 / GP76 line, added with that line's standard
  recipes, since the owner's capture was taken without switching scenarios; the fan curve is verified on both fans.
  Experimental until an owner check or a power test.
- **Raider A16 HX B8WH is a tested model** (`265KIMS1`, model database 20261219, [#360](../../issues/360), thanks
  @warenbe): the owner's power test is clean (0 % drift, every profile read back as written), Silent caps the board
  (84 W vs 105 W and half the fan speed of Balanced), Extreme adds 7 % at 136 W.
- **GL65 / GP65 Leopard 10S and GL65 Leopard 9SD on the backup WMI path** (`16U7EMS1`, model database 20261218,
  [#362](../../issues/362), thanks @nogitjusthub): the owner's Dragon Center capture matched the standard recipes in all four
  scenarios, real Silent included; the laptop is no longer shown as unsupported, and profile switching unlocks after
  the path test ([BACKUP-PATH.md](docs/BACKUP-PATH.md)).
- **New model from msi-ec: Prestige 16 AI+ MercedesAMG B2VMG** (`15A3EBA1`, model database 20261217,
  [#359](../../issues/359)): msi-ec lists it next to the Prestige 16 AI+ Evo on the same board, so it is recognised
  as an experimental model with the same profiles, curve layout, keyboard backlight and Fn/Win swap.
- **New model: Raider A16 HX B8WH** (`265KIMS1`, model database 20261216, [#360](../../issues/360),
  [#361](../../issues/361), thanks @warenbe): the owner's capture matched the standard recipes in all four scenarios,
  real Silent included, with Super Battery leaving `0xEB` at 00 as on the Raider A18 HX; the fan curve is verified on
  both fans. Experimental until a power test.
- **Crosshair 17 HX AI D2XW: fan curve verified** (`17T4EMS1`, model database 20261216, [#356](../../issues/356),
  [#357](../../issues/357), [#358](../../issues/358), thanks @juniorventer1200-byte): a second owner's test curve sits at
  the shipped addresses on both fans, and his power test is clean (Silent does Balanced's work on far slower fans).
- **GS66 Stealth 10UE / 10UH on the backup WMI path** (`16V3EMS1`, model database 20261214, [#354](../../issues/354),
  thanks @bankarbengt): the owner's block report showed the Dragon Center-era layout and the scenarios matching the
  entry for Silent, Balanced and Extreme; the laptop is no longer shown as unsupported, and profile switching unlocks
  after the path test ([BACKUP-PATH.md](docs/BACKUP-PATH.md)). The owner's path test passed the same day, its fan-curve
  step too (the fan followed the raised table, 2840 -> 4736 rpm), so the curve editor is on for the model from model
  database 20261215.
- **Delta 15 A5EFK: the two-table test and the fan sweep on the backup path** (`15CKEMS1`, model database 20261213,
  [#352](../../issues/352), thanks @stilnovina30): fan 1 follows table 1 alone, fan 2 follows table 2 with table 1
  adding to it, a table 2 of all zeros sends fan 2 to full speed; 100 % is about 3930 / 3800 rpm and nothing above
  100 % adds speed ([BACKUP-PATH.md](docs/BACKUP-PATH.md)).
- **Crosshair A16 HX (D7W/D8W) confirmed by a fourth owner** (`15PLIMS1`, model database 20261212, [#351](../../issues/351),
  thanks @PaulRohan63): the capture matches the entry byte for byte on MSI Center 2.0.52.

### Fixed
- **Backup WMI path: the fan-curve report explains itself instead of failing** ([#354](../../issues/354), thanks
  @bankarbengt). On the older laptops GhostDeck reaches through the firmware's data blocks, *Report my model → Fan
  curve* ended in a bare "Couldn't read the EC" error, because it reads controller registers those laptops do not
  expose. It now opens a card that says the curve is checked there by the backup path test (with *Also check the fan
  curve* ticked) and opens that test with one click ([BACKUP-PATH.md](docs/BACKUP-PATH.md)).
- **Dashboard, Profiles widget: the SELECT / ACTIVE line no longer runs past the tile's bottom edge.** In a short
  widget at 150 % and up, a name on two lines ("SUPER BATTERY") left no room for it, and the line was cut. When one
  tile has no room, the line now goes from all the plain tiles together, so they stay alike; the active tile keeps
  its highlighted border, and the Extreme tile with the APEX switch decides on its own.
- **Backup WMI path: the fan curve is checked after it is applied, and written again if the controller replaced it**
  ([#48](../../issues/48), [#352](../../issues/352)). On a Delta 15 the controller held its factory tables seconds
  after GhostDeck had applied the owner's curve, so the fans ran on the factory curve with the curve mode on. After a
  curve is applied on this path (a profile with a curve, a preset, the curve switch, the editor) the tables are read
  back at 2, 4 and 8 s and written again when they differ, at most twice, in the background; a curve that had to be
  written again, or that the controller would not keep, is named in the change history with the values it holds.
  Other models are not affected ([TECHNICAL.md §81](docs/TECHNICAL.md)).
- **Backup WMI path: a cold boot without Dragon Center no longer shows the laptop as unsupported**
  ([#230](../../issues/230), thanks @scorvus99). The model is settled by the BIOS version, the EC version in the
  `MSI_Software` block and the Windows model name; the controller's mode and fan values are no longer judged on top of
  that, so the laptop is recognised with whatever the firmware boots with, and Dragon Center does not have to have run.
  Nothing is written at start; the path test keeps its gate and puts the values it found back
  ([BACKUP-PATH.md](docs/BACKUP-PATH.md), [TECHNICAL.md §81](docs/TECHNICAL.md)).
- **Two-table test: the "0 % in table N" finding said "lowered" whatever the direction.** On the Delta 15 a table 2
  of all zeros raised fan 2 from 2175 to 3834 rpm and the report still said "lowered"; the sentence now says "changed"
  ([#352](../../issues/352)).

## [1.46.0] - 2026-11-13
### Added
- **Fan RPM on the Creator 16 AI Studio A1VHG** (`15F3EMS3`, model database 20261208, [#347](../../issues/347), thanks
  @bengervais) - read as a 16-bit pair at `0xC8:C9` / `0xCA:CB`, the registers the firmware's own `Get_Fan` method reads
  on this board, as the owner's DSDT excerpt and load test showed. MSI Center's fan routine reads every board's
  tachometers as such pairs ([TECHNICAL.md §16](docs/TECHNICAL.md)).
- **Processor power in watts** (roadmap #116, asked for in discussion #150). Windows publishes the processor's own
  energy accounting as the Energy Meter performance counters; GhostDeck reads the package domain, the whole chip,
  the way it already reads the CPU clock, with no driver. It shows on Status (a box under the battery time, with a
  ? bubble), in the overlay (*CPU power*, off until you pick it), as a Dashboard widget (*CPU power*, in the
  catalogue, with three looks: a number, a dial lit to a scale you pick or an automatic one, or a trail of the last
  2 to 30 minutes with a scale, grid lines and the reading at the cursor, as on the history widgets), in `--status`
  (`cpuWatts`) and as a new **CPU W** column of the power test, so a run shows in
  watts what each profile lets the processor draw. On a processor without these counters nothing appears
  ([TECHNICAL.md §89](docs/TECHNICAL.md), [FAQ](docs/FAQ.md)).
- **Power test: the extended run, and processor only.** Some laptops heat up or change state during any
  five-minute run, and the standard test then reports drift and no readable comparison, however often it is
  repeated ([#210](../../issues/210) twice). *Run length → Extended* (about twelve minutes) warms the machine up
  for two minutes on a phase nobody scores, then measures Balanced **before and after every profile** (Warm-up,
  Balanced, Silent, Balanced, Extreme, Balanced, the fourth mode and Balanced again where the board has one),
  90 s per phase, so each profile is read against its own two neighbours and the report says per profile whether
  its figure is readable. A **processor only** box leaves the graphics chip idle, to tell a limit that comes with
  the graphics load from one that does not. A standard run that drifted now says so in its verdict and pre-selects
  the extended run for *Start over*. The step list on the page shows every phase, the repeated Balanced included
  ([TECHNICAL.md §60.12](docs/TECHNICAL.md), [FAQ](docs/FAQ.md)).
- **GF63 Thin 9SC is a tested model** (`16R3EMS1`, model database 20261211, [#344](../../issues/344), thanks
  @Heroofdarkness7788): its path test passed on the backup WMI path, and the owner confirmed Silent audibly quiet and
  switching stable. The fan-curve editor stays off for this model ([BACKUP-PATH.md](docs/BACKUP-PATH.md)).
- **Statistics: which colours and dial styles people pick.** With the anonymous statistics on, the weekly report now
  says two more things about each widget type on the Dashboard: the main colour of its first copy (one of the twelve
  palette colours, or the default) and, for a ring, whether its dial is segmented or continuous. Nothing else of a
  widget's settings is sent: no label, scale, threshold, or picked profile, switch, scene or disk. The consent card
  names the two fields, and *Show what will be sent* shows them beside each widget's size, the colour as a disc and the dial in words.
  **If you turned the statistics on before this version, you are asked again**: a card after the first start says what
  the report gained, with *Keep sharing* and *Stop sharing*; no report goes out until you answer, and the community
  numbers (the Statistics view, the catalogue's badges, the Community tile) wait with it
  ([TECHNICAL.md §87](docs/TECHNICAL.md)).

### Changed
- **Fan RPM is read as a 16-bit pair on every model** (model database 20261209). The 33 models that read the
  tachometer as a single byte now carry the pair as well, so a fan slowed below ~1880 rpm by a flat curve shows its
  real speed instead of an impossible number; the Katana GF76 11UC / 11UD gains its GPU fan ([#325](../../issues/325)).
  The single-byte field stays beside the pair for apps older than 1.37.0 ([TECHNICAL.md §16](docs/TECHNICAL.md)).
- **Fan speed uses MSI Center's own formula**: 480000 / register value instead of 478000, on every path. Each readout is
  about 0.4 % higher than before (3380 instead of 3366 rpm at the same value); HWiNFO64 keeps showing the lower figure.
  On the backup WMI path the tachometer is now read as the byte pair `MSI_AP[3]:[2]` / `[5]:[4]`, as the vendor's app
  reads it, so a slow fan shows its real speed there too, and the hidden test dialog's RPM finder looks for byte pairs
  ([#347](../../issues/347), thanks @bengervais; [TECHNICAL.md §16](docs/TECHNICAL.md), [FAQ](docs/FAQ.md)).

- **Message cards are easier to read**: the body text of every GhostDeck card (the firmware guard, the Apex and
  statistics consents, the test consents, the settings-copy questions, alerts) is 15 px semibold instead of 13.5 px
  regular. A card is a translucent layered window, which only allows grey-scale anti-aliasing, and the thin strokes of
  the regular face read as shimmering at 125-150 %. The card grows with the text, about 6 % taller
  ([RENDERING.md §11](docs/RENDERING.md)).

- **Raider A18 HX A7VIG confirmed by a second owner** (`182KIMS1`, model database 20261210, [#349](../../issues/349),
  [#350](../../issues/350), thanks @Shadeqrn): the capture matches the entry byte for byte and the power test is clean;
  on this board Silent keeps the processor's speed and runs the fans far slower.

### Fixed
- **A long card title no longer runs past the card's edge** ([#348](../../issues/348), thanks @M-Essa11). The heading of a
  GhostDeck card was drawn on one line; the title of the 1.45.0 announcement did not fit, so it was cut at the right
  edge. The heading now wraps like the body and the card grows with it.
- **Fan sweep, two-table test and the "In action" view see the tachometers on the backup WMI path.** They asked only
  for the EC register addresses, which play no part on that path, so a Delta 15 or GF65 Thin was judged by its duty
  readback alone, as a laptop without tachometers; now they ask for the path in use and read the `MSI_AP` pairs, and the
  reports name them (`MSI_AP[3]:[2]` / `[5]:[4]`).

## [1.45.0] - 2026-11-11
### Added
- **Dashboard: widgets have their own settings** (all but the Community tile). *Settings…* in a tile's ⋯ menu opens a card with the widget's
  picture, which follows every change at once; the Dashboard changes on Save. Rings: the dial's colour (twelve colours
  or the default), a segmented or a continuous dial, a label and its colour, the scale of the temperature rings, the
  thresholds at which a temperature or the CPU usage changes colour and the colour of each, the RPM line of the fan
  rings. CPU clock: MHz or GHz. Fan curve: which lines, their colours, the trail of the last minutes and its colour.
  Memory and disks: which rows, the colour of the bars. Every widget with a title can carry your own label. *Defaults*
  puts a widget back as it comes ([TECHNICAL.md §88](docs/TECHNICAL.md)).
- **Dashboard: the same widget several times** (a Dashboard holds up to 200 widgets). *Duplicate* in the ⋯ menu, or *Add* in the catalogue for a
  type that is already there; every copy has its own settings and size. Two CPU temperatures, one as a small dial and
  one large in another colour, are two tiles like any other.
- **Dashboard: widgets that show only what you pick.** Profiles, Quick toggles, Scenes and Memory and disks have a
  *Show* list. A widget with one profile or one switch fits a single cell, so a Silent button, a Balanced button and a
  Fan Boost switch can each be a tile of their own.
- **Dashboard: three looks for Scenes and for the Charge limit.** Scenes: the list, tiles (a large icon, the name, the
  profile as a coloured line) or compact buttons, and a wide 4x1 size. Charge limit: the segments, a battery bar with
  the charge of the moment and a mark at the limit, or a single cell that steps to the next value on a click.
- **Dashboard: three history widgets.** *Temperature history*, *Fan target history* and *Fan speed history* are the
  charts of Status → History as widgets: the last 5, 15, 30 or 60 minutes, a line for the CPU and one for the GPU, each
  with its colour, in a wide (4x2) or a square (2x2) size. The cursor over a chart shows the moment and the values, as
  on the Status tab. They draw from the history GhostDeck already keeps in memory, so they add no hardware read; the
  history starts empty at every launch and is never written to disk.
- **Dashboard: layouts with names, and files to share.** *Layouts…* in edit mode keeps the layout of the moment under
  a name (up to twelve), loads one from the list, writes the layout to a file and reads one; *Undo the load* brings back
  the layout a load replaced. A widget's settings card writes that widget's style to a file and loads one. A file holds data only (widget
  types, sizes, settings); it is checked whole before anything changes, and a file that fails any check changes nothing
  ([DASHBOARD-FILES.md](docs/DASHBOARD-FILES.md)).
- **Dashboard: how often it refreshes.** 1.5, 3 or 5 seconds, in edit mode. Slower means fewer reads of the controller
  while the tab is open (40, 20 or 12 a minute).

### Changed
- **Dashboard catalogue: what is not on the Dashboard comes first.** The *Add widget* panel and the Catalogue view
  list the widgets you have not added yet under their own caption, then the ones already there. A widget on the
  Dashboard carries a badge with a tick and the number of copies, and its *Add* button is an outline; the filled
  buttons are the ones still to add. The frame of a row under the cursor stands clear of its texts.
- **Dashboard: 8 columns on a new installation.** The *Columns* switch in edit mode starts at 8. An existing
  installation keeps what it has, Auto included.
- **Dashboard: the CPU usage ring turns red from 90 %.** Like the temperature rings change colour as they heat up. The
  threshold and its colour are in the widget's settings, and *No warnings* switches it off.
- **Dashboard: long scene names.** A name too long for one line takes a second, whole line in every look of the Scenes
  widget; one that needs more than two ends with three dots. In the list the second line used to be cut by the row
  below.
- **Dashboard: memory does not grow with the layout.** The tab keeps pictures only of the part the window shows, so a
  Dashboard of two hundred widgets costs the same memory as one that fits the screen.
- **A settings file that cannot be written is said.** When Windows refuses to write `settings.json` (a full disk, a
  locked file), a card says so with the system's reason, once until a save works again. Before, a change made in that
  state worked until the app closed and was gone at the next start, with a line in the log as the only trace.
- **A card taller than the screen is drawn smaller.** On a low screen at a large scale a card with many fields no
  longer reaches under the taskbar; long lists inside a card go on pages.
- **Statistics: a widget type counts once.** With copies allowed, the weekly report names each widget type once,
  whatever the number of copies, and carries none of a widget's settings ([TECHNICAL.md §87](docs/TECHNICAL.md)).
- **Statistics view: a Refresh button and fresher numbers.** The view now asks for the signed summary when its copy is ten
  minutes old (it was an hour), and a **Refresh** button in the header asks at once. Next to it the view says when the
  numbers at hand were generated and when you last asked.
- **Statistics view: the map and the countries list point at each other.** Pointing at a country in the list turns it
  white on the map and puts its name and count above it; pointing at a country on the map lights its row in the list.
  With the pointer elsewhere the view walks the list by itself, from the largest country down and round again, one
  country every seven seconds.
- **Crosshair A16 HX (D7W/D8W)** (`15PLIMS1`, model database 20261204, [#341](../../issues/341), thanks @dennyblr1-hash) -
  another owner's capture matches the recipes in Balanced, Extreme and Super Battery; added to the model's credit.
- **Vector A16 HX A8WIG / A8WHG** (`15MMIMS1`, model database 20261205, [#342](../../issues/342), thanks @CollKamm) -
  a second clean power test agrees with the first: Silent 75 % of Balanced's work at 65 vs 88 °C, Extreme +4 %. The
  A8WHG name joins the entry (same board and firmware) and the owner joins the model's credit.
- **Stealth 14 Studio A13VF / A13VE** (`14K1EMS1`, model database 20261205, [#343](../../issues/343), thanks
  @kalenwilson87-lab) - another owner's capture matches the recipes in all four scenarios; the A13VE name joins the entry
  (same board and firmware) and the owner joins the model's credit.
- **GF63 Thin 9SC on the backup WMI path** (`16R3EMS1`, model database 20261206, [#344](../../issues/344), thanks
  @Heroofdarkness7788) - the owner's block report gave the layout. The fan mode moved as in the recipes, the performance
  mode stayed the same in all four scenarios; profile switching unlocks after the path test, as on the other models of
  this generation. The owner's path test passed: every profile read back as written, Super Battery 42 % of Extreme's work.
- **GF63 Thin 10U / 10SC / 10UC on the backup WMI path** (`16R5EMS1`, model database 20261207,
  [#345](../../issues/345)) - the owner's block report gave the layout; profile switching unlocks after the path test.

### Fixed
- **Fan sweep findings: a fan that ignores the command** ([#329](../../issues/329), thanks @SorgZZ): when the controller
  held a fan at one value through every step, the summary could still say the fan follows its command, rising with every
  step, and that nothing was out of the ordinary. It now says in amber that the controller kept the fan at that value
  while the command went from the first step to the last, and no longer calls the run clean.
- **Statistics view with the statistics off**: the *Turn statistics on* and *What we collect* buttons kept an empty slot
  for an icon, so their captions sat off-centre to the right. They now carry icons (the statistics chart and the info
  sign), like the other buttons of the tab.

## [1.44.0] - 2026-11-08
### Added
- **Dashboard tab** (roadmap, the dashboard plan): your own screen built from widgets on a grid - profile tiles, CPU and
  GPU temperature rings, CPU and GPU fan rings, CPU usage and clock, the fan curve with its live operating point, scenes,
  quick toggles, memory and disks, the charge limit. **Edit layout** frames the widgets: drag to reorder, a pill cycles the
  size, a cross removes, a panel adds, *Restore default* puts the shipped layout back, and a *Columns* row picks the grid
  density (Auto, 4, 5, 6 or 8). Outside edit mode a ⋯ on every tile opens details and rating, the next size, remove and
  edit. The layout lives in settings.json as order and sizes only, so it reflows on any window width; a widget this
  version does not know stays in the layout as a grey card. The tab is one painted surface: no child windows, a 1.5 s
  tick that repaints only the widgets whose value moved. The Dashboard is the first tab and the one GhostDeck opens on; Settings →
  General brings Scenarios back as the **start tab**.
- **Catalogue and widget card**: the header switches between **Dashboard**, **Catalogue** (every widget as a card with its
  picture, description and an Add button) and **Statistics**. The **widget card** shows the widget itself painted live, the
  description, five stars for your rating and the community's numbers; it opens from a tile's ⋯, a Catalogue card or the
  panel. Ratings are kept in settings.json and go out with the weekly report (below); the same star again clears one.
- **Anonymous weekly statistics (opt-in)**: a consent card once after a start, the switch and *What we collect* / *Show
  what will be sent* (readable tiles and the raw JSON, coloured) in Settings → System. One report a week: app version,
  language, board family, Windows version, screen scale, features in use, the widgets on the Dashboard and their ratings,
  profile switches and the share of time per profile, CPU and GPU model; **no identifier, no address, no names, no file or
  game names**. The report carries a proof of work (about half a second, once a week) and a random salt; the server drops
  repeats and holds back weeks that jump suspiciously. The results come back as a **signed summary** (ECDSA, a key of its
  own) that the app verifies before showing anything and keeps the last good copy of; it is refreshed every six hours and
  when you open the Statistics view. The first report goes out right after the consent, the next ones once a week, checked
  hourly, so a laptop that sleeps instead of restarting still reports.
- **What the community uses**: with the statistics on, the catalogue sorts **Popular / A-Z**, marks the three most placed
  widgets POPULAR and shows each one's average rating, votes and "in X % of dashboards"; the **Statistics view** shows
  active installs with the change, widgets typical vs yours, the most placed and the fastest rising, 26 weeks of installs,
  a **dot map of the world** with the countries list (countries with only a few installs left out), languages and laptop
  models, with a short entrance and hover details; the **Community tile** (4x1, 4x2) puts the four numbers and the bars
  on the Dashboard and opens the view. `--stats-demo` shows all of it on a built-in sample, also in a running instance.
- **Sword 16 HX B13V / B14V** (`15P2EMS1`, model database 20261120, [#307](../../issues/307), thanks @Allsoon) - another
  owner's capture matches the recipes in Balanced, Extreme and Super Battery; added to the model's credit.
- **GE66 Raider, GP66 Leopard** (`1543EMS1`, model database 20261121, [#309](../../issues/309), thanks @hjka007) - a
  second owner's capture matches the profile, fan and Super Battery settings in every scenario; added to the model's
  credit.
- **GE66 Raider 10SF: backup path test passed, fan curve on** (`1541EMS1`, model database 20261122,
  [#303](../../issues/303), thanks @chopin312) - every profile read back as written, Super Battery at 41 % of Extreme's
  work, and the fan followed the raised curve table, so the fan-curve editor is now available for this model on the
  backup path.
- **Delta 15 A5EFK: backup path test passed, fan curve on** (`15CKEMS1`, model database 20261123,
  [#48](../../issues/48), thanks @FabioBros28 and @SavAlexander) - the first passed run on this model: every profile read
  back as written, Super Battery at 75 % of Extreme's work, and the controller followed the raised curve table, so the
  fan-curve editor is now available on the backup path. @SavAlexander's diagnostic package gave the model's block layout.
- **Raider GE66 12UGS** (`1544EMS1`, model database 20261124, [#318](../../issues/318), thanks @Lukanlos) - shares its
  firmware with the Vector GP66 12UGS; the owner's capture matches the recipes in all four scenarios, real Silent
  included, so the entry carries both names and his name joins the credit.
- **Katana 17 B12UCXK / B12VGK / B12VEK** (`17L5EMS2`, model database 20261124, [#319](../../issues/319), thanks
  @bel5656) - the first capture from this board in which the scenarios came through matches the recipes 1:1, real
  Silent included; added to the model's credit.
- **Thin GF63 12VE** (`16R8IMS1`, model database 20261125, [#320](../../issues/320), [#321](../../issues/321),
  [#322](../../issues/322), thanks @xXSonicSoundsXx) - a second owner's capture, curve check and power test confirm the
  tested entry again; added to the model's credit.
- **Katana GF76 11UC / 11UD: fan curve verified** (`17L2EMS1`, model database 20261126, [#325](../../issues/325),
  [#326](../../issues/326), thanks @SHAFIJAN and @VictorNIK-ghost) - a second owner's capture matches the recipes
  1:1 with the real Silent, and his curve check found both test curves at the expected addresses. Both owners join
  the credit.
- **Monster Tulpar T7 V25.1** (`17K3EF81`, model database 20261127, [#327](../../issues/327), thanks @mrhozudogru) - a
  Monster-branded laptop on the MSI MS-17K3 board (the GE76 Raider / GP76 Leopard board) with its own EC firmware
  line; the owner's capture matches the standard recipes 1:1, so it joins the database as an experimental model
  (160 recognised).
- **GF65 Thin 10UE** (`16W2EMS1`, model database 20261127, [#331](../../issues/331), thanks @OpenFlameDmitry) - a
  second owner's Dragon Center capture; added to the model's credit.
- **Keyboard backlight on the backup WMI path** ([#230](../../issues/230), thanks @scorvus99) - on the GF65 Thin 10UE
  the backlight level (off / low / mid / high) now works through the data blocks too, from the box its owner found with
  the Fn backlight key (model database 20261128). Like the profiles, it unlocks once the path test has passed.
- **Katana 17 B12UCXK / B12VGK / B12VEK** (`17L5EMS2`, model database 20261130, [#332](../../issues/332),
  [#333](../../issues/333), thanks @Kamiliukass) - another owner's capture matches the recipes in Balanced, Extreme and
  Super Battery, and the curve check found the test curve at the shipped addresses again; added to the model's credit.
- **Vector 16 HX AI, Raider 16 HX AI A2XWHG / A2XWIG** (`15M3EMS1`, model database 20261201,
  [#334](../../issues/334), [#335](../../issues/335), [#336](../../issues/336), [#337](../../issues/337), thanks
  @raikohsan and @pumpkin-bot) - two more owners: two clean power tests, a capture matching the recipes in all four
  scenarios with the real Silent, and the test curve at the shipped addresses again; both join the model's credit.
- **GF65 Thin 10SD / 10SDR / 10SE on the backup WMI path** (`16W1EMS2`, model database 20261202, [#339](../../issues/339), thanks
  @thangktv2) - the owner's block report gave the layout. The board code `16W1` has two EC lines, so the app now tells them
  apart by the laptop's own model name as Windows reports it; profile switching unlocks after the path test, as on the
  other models of this generation.
- **Cyborg 15 C13WEO / C2WF: tested** (`15T1EMS1`, model database 20261203, [#340](../../issues/340), [#251](../../issues/251),
  thanks @SlikeynesIn480p and @Achillesfeel) - a second owner's capture matches the recipes and all three hardware checks
  are confirmed (58 tested). Both owners join the credit.
- **Crosshair A16 HX (D7W/D8W)** (`15PLIMS1`, model database 20261130, [#299](../../discussions/299), thanks
  @maestory) - a fan sweep showed the curve stopping at about 5000 rpm at 100 % (150 % adds nothing) while Fan Boost
  reaches about 7000 rpm; noted in the FAQ and added to the model's credit.

### Changed
- **Fan sweep findings** ([#299](../../discussions/299), thanks @maestory): "rising with every step" now appears only
  when every step really rose; a run with a flat step says the fan follows its command without that claim. A new line
  says when the top step adds nothing, for example "Fan 1 (CPU): no gain above 100 % (about 4960 rpm)", and the panel
  grows to fit all the lines instead of leaving the last ones out. All 15 languages. The small chart next to the
  findings now has its legend above the plot, so the lines no longer run through the labels at large display scales.
- **Two-table test on two-fan laptops** ([#310](../../issues/310), [#317](../../issues/317)): the test answers a
  question only single-fan laptops have, so on a model with two fans the start button opens a card first, saying the test
  will not give new values there, with Cancel and Run anyway. Report tab and Fan curve page alike.
- Settings → System, the tray icon's **left and middle button** lists show all their actions at once (eight rows hid the
  rest behind a scroll); the *Open:* entries follow the tab order, the Dashboard first. A long list still fits the screen:
  the rows are capped to the room below or above the field and the rest scrolls.

### Fixed
- **Two-table test verdict with a stopped fan** ([#310](../../issues/310), [#317](../../issues/317)): fans that switch
  off at 25 % read 0 rpm, and the verdict took that for a missing reading and said the readings "fit none of the simple
  rules". A stopped fan now counts as a low reading, so such a run reads "follows table 1 only" / "follows table 2 only".
- **Firmware number on older laptops** ([#339](../../issues/339)): on laptops without the MSI_ACPI interface reports and issue
  forms said the firmware was unknown. GhostDeck now reads the number from the MSI_Software data block, uses it to pick
  the right model when a board has two firmware lines, and fills it into reports and forms. Measured on a GS75 Stealth
  8SE; if a laptop's block holds no number, the BIOS version and the model name decide as before.
  On a laptop the app does not recognise, the issue forms now start with the model name Windows reports instead of an
  empty field.
- **Per-model extras on the backup WMI path** ([#230](../../issues/230), thanks @scorvus99): the firmware string there
  carries the BIOS version (`16W2EMS1 (BIOS E16W2IMS.105)`), and the dot inside it cut the model prefix short, so the
  keyboard-backlight, webcam and Fn/Win lookups never found the model. The prefix is now read correctly.
- **Fan speed on the Titan 18 HX Dragon Edition at low fan duty** (`1824EMS1`, model database 20261129,
  [#330](../../discussions/330), thanks @stream-posts-spec): this board reports fan speed in two bytes and the database
  read only one, so at a 25 % curve Status showed impossible values such as 7709 / 7966 rpm instead of about 1500. Fan
  speed is now read from both bytes (`0xC8:0xC9` / `0xCA:0xCB`).

## [1.43.0] - 2026-10-30
### Added
- **Frame pacing in the game-session report** (roadmap #6): under the frametime line the popup now shows the median
  frametime, the time 95 % of frames stayed under, the 0.1% low and a small histogram of where the frames sat (0 to 50+ ms,
  stutter-range bars in red). Status → Gaming shows the same numbers for a picked session, and the JSON/CSV export carries
  them with the histogram. Sessions saved before this simply show the popup as before.
- **FPS snapshot hotkey** (roadmap #35): a new action under Settings → Hotkeys (Ctrl+Shift+F12 by default). One press
  saves a small text file to the Desktop with the last 30 seconds of the game in front (FPS now, average, 1% low, median and
  95% frametime, stutters) plus CPU/GPU temperature, fans and the active profile, and an on-screen message names the file.
  If FPS was not being measured, the file still gets the hardware part and says how to turn FPS on.
- **Low-FPS alert** (roadmap #3): Settings → Gaming → Overlay, off by default, thresholds 30 / 45 / 60 / 90 / 120 FPS. When
  the game in front drops below it for 3 seconds after having run above it, a short on-screen message says e.g. "FPS dropped
  to 41 (your threshold 60) · CPU 97 °C". At most once a minute per game, works while FPS is measured, no extra hardware reads.
- **GE66 Raider 10SF** (`1541EMS1`, model database 20261118, [#303](../../issues/303), thanks @chopin312) - the backup WMI
  path layout is on record, so GhostDeck offers the path test on this laptop; the owner's Dragon Center capture matches the recipes.
- **Katana 15 HX B14WGK** (`1587EMS1`, [#304](../../issues/304), [#305](../../issues/305), thanks @suivan1 and @rudnet054) - the
  RTX 5070 variant joins the tested B14WEK / B14WFK entry. Credit also for @denizkat0 on the Vector 16 HX AI ([#306](../../issues/306)).
- **Two-table test** on the Fan curve page (In action → diagnostics), next to the fan sweep ([#224](../../issues/224),
  [#293](../../issues/293)). Every board keeps two fan-curve tables in its controller even with one fan in the chassis, and
  that fan listens to both: on a Cyborg 15 the factory values left in the second table kept the fan from dropping below about
  2700 rpm. The test writes six pairs of flat curves into both tables (25/25, 25/45, 45/25, 45/45, 0/45, 45/0 %, one table
  always keeping the fans turning), holds each pair for 20 s and says which table each fan follows and how the firmware combines
  the two. Mains only, refuses to start above 85 °C CPU / 75 °C GPU (a gaming laptop idles at 70-85 °C, so the gate sits above
  that and the run is kept short instead), stops itself at 92 °C, restores both tables and the fan mode; the run lands in the
  sweep's history marked 2×, with a report ready to paste.
- The diagnostics panel on the In action view remembers whether it was left open.
- **"Write to both fan tables"** - an experimental, opt-in switch on the Fan curve page for single-fan laptops
  ([#293](../../issues/293)). The owner's two-table test measured that the firmware follows the higher of its two
  fan-curve tables, and that MSI Center writes its one slider into table 1 only, leaving the factory table 2 to hold the
  fan up; with the switch on, GhostDeck writes the one curve into both tables, so the fan follows it alone and can slow
  below the factory minimum. Off by default, a consent card explains what changes before it goes on, and switching it
  off puts the saved table 2 back.
- **The two-table test has its own sub-tab on the Report page**, the fourth card on the start screen (with what it answers
  and what it is usually for), built like the power test's: the explanation, the six pairs with what each one separates,
  a consent box, Start / Cancel / Start over, the progress, then the outcome, the findings and the table of pairs. The
  report goes to the clipboard and to a file on the Desktop, and *Finish & open GitHub* opens the new **Two-table test
  result** issue form with the model, the firmware and the verdict filled in. The run restores both tables and the fan
  mode from the controller's own values on its worker, so closing the window cannot leave a flat curve behind; a finished
  run also shows up in the Fan curve page's history picker.
- **docs/TWO-FAN-TABLES.md** - the whole story in plain language with pictures: the two tables, the measurement, the test
  and the switch; a matching FAQ entry. The FAQ's "Is there any risk" entry and TECHNICAL §19 now say in so many words
  which writes go beyond what MSI's own software does (the test and the switch, both opt-in) and what they touch.
- **"Saved to: …" is a link** in all four Report wizards (profiles, fan curve, power test, two-table test): a click opens
  the report file in whatever Windows uses for .txt files.

- **Creator 16 AI Studio A1VHG** (`15F3EMS3`, model database 20261117, [#294](../../issues/294), thanks @bengervais) - tested: the
  power test read every profile back intact with 0 % drift, and the owner hears Silent clearly quieter than Balanced under a
  graphics load; Extreme matches Balanced under a combined load, as on several other boards.
- **Stealth 16 Studio A13VG** (`15F2EMS1`, model database 20261117, [#279](../../issues/279), thanks @XereJay) - fan curve
  verified on both fans.
- **Cyborg 15 A12VF / A13VF / A13VE** (`15K1IMS1`, model database 20261117, [#293](../../issues/293), thanks @DeimosCreator) -
  fan RPM read as a 16-bit pair, so a slow fan no longer shows an impossible number; the owner's two-table test measured
  that the firmware follows the higher of its two fan-curve tables, and his MSI Center capture that the vendor's single slider
  writes table 1 only and leaves table 2 at its factory values.
- **Modern 15 B11M** (`15H3IMS1`, model database 20261116, [#300](../../issues/300), [#301](../../issues/301),
  [#302](../../issues/302), thanks @rock3tup) - recognised as an experimental model; fan curve verified on both tables and the
  fan RPM readout on (16-bit pair).
- **Crosshair A16 HX (D7W/D8W)** (`15PLIMS1`, model database 20261115, [#297](../../issues/297), [#298](../../issues/298), thanks
  @maestory) - a second owner confirmed the fan curve on both fans and ran a clean power test; added to the model's credit.
- **Vector 17 HX A14V** (`17S2IMS2`, model database 20261114, [#296](../../issues/296), thanks @Sombrilla1994) - another
  owner's capture matches the recipes in Balanced, Extreme and Super Battery; added to the model's credit.
- **Prestige 16 AI Studio B1VGG** (`15A2EMS1`, model database 20261113, [#289](../../issues/289), thanks @u9328009) - the RTX 4070
  variant joins the tested B1VFG entry; the owner's capture matches the standard recipes in all four profiles.
- **Raider GE68HX 13V** (`15M2IMS1`, model database 20261112, [#286](../../issues/286), [#287](../../issues/287),
  [#288](../../issues/288), thanks @ctimmons25) - tested: the power test measured Silent, Balanced and Extreme on the hardware
  (Silent at 80 % of Balanced's work, every profile read back intact), fan RPM readout switched on (16-bit pairs) and the fan
  curve verified on both fans.
- **Creator 16 AI Studio A1VHG** (`15F3EMS3`, model database 20261108, [#284](../../issues/284), thanks @bengervais) - recognised as an
  experimental model; the owner's capture matches the standard recipes in all four profiles, with a real Silent state.
  Fan curve verified on both fans (database 20261109, [#285](../../issues/285)).

- **Cyborg 15 AI A1VFK / A1VEK** (`15K2EMS1`, model database 20261105, [#281](../../issues/281), [#282](../../issues/282),
  [#283](../../issues/283), thanks @Jur15) - tested: all four profiles confirmed on the hardware, fan RPM readout switched
  on (16-bit pair, CPU fan only) and the single fan curve verified. The A1VEK name joins the entry.

### Changed
- **Status → Gaming, saved games**: the picked game now shows its frametime line and how even its frames were over the whole
  game, above its numbers (games saved before this version show the line only). The live part at the top is unchanged.
  The frame chart counts frames on its vertical axis, gives every time in frames per second too (16 ms / 60 fps), keeps a
  bubble at the tallest bar and one with the number of stutters, shows a clicked bar's exact count until it is clicked
  again, and has a "?" card that explains it. A switch, **Real counts / All frames visible**, squeezes the height so the
  rare slow frames show; the bubbles keep the real numbers. The legend names the game's own stutter line (twice a typical
  frame, at least 25 ms).
- **Stutters are one number everywhere**: the game-session popup, the session table, the export and the frame chart now
  count the same frames (those in the red bars). The count kept during the game followed the last few seconds and could
  differ by a few frames.
- **Fan-curve report on a one-slider laptop** names the table the curve was found in ("one test curve in the Fan 1 / CPU table
  @ 0x72") instead of naming it after whichever test values were typed into the single slider, and counts that as a match with
  the shipped map ([#293](../../issues/293)).
- **Raider GE78HX 13V / Vector 17 HX A14V** (`17S1IMS1`, `17S2IMS2`, model database 20261119): fan RPM is read as
  16-bit pairs (`0xC8:0xC9` / `0xCA:0xCB`). Measured on the reference GE78HX with a flat 25 % curve: below ~1870 rpm the
  single-byte read showed 6207 or 7468 rpm where HWiNFO64 showed 1435 / 1493, and the pairs read 01:4D / 01:40 = exactly
  those figures. MSI Center's factory curves never took the fans that low, which is why the old read matched for a year.

- **Fan curve, "In action" view** ([#172](../../issues/172)) - readings whose value labels would overlap now form one group: a
  bigger ringed dot at the newest reading, one label with the fan, the temperature range, the duty and the count
  ("CPU 45-50°/0% (14)"), and the full list of readings in the info row under the chart while the group is hovered or pinned.
  A pile of idle readings in one spot or a row one degree apart along the curve used to paint their labels on top of each
  other. Labels say which fan they belong to and are 9 pt instead of 7.5.
- **Models tab, "Your laptop" card** ([#172](../../issues/172)) - when several retail models share the firmware, the variant this
  machine is (the model name Windows reports) is drawn in the accent colour inside the entry name. The name itself stays
  whole: one name per firmware, the same in the app and the docs.
- **Model database 20261107** - entry names: a slash separates variants of one model line (Raider A18 HX A9WIG / A9WJG),
  a comma separates different lines on the same board (Vector A18 HX A9WHG, Raider A18 HX A9WIG / A9WJG); 13 entries renamed.
- **Model database 20261104** - credits: @XereJay on the Stealth 16 Studio A13VG (`15F2EMS1`, [#279](../../issues/279), Super
  Battery state confirmed), @HardFlakeCZ on the Katana 15 HX B14WEK / B14WFK (`1587EMS1`, [#280](../../issues/280), curve confirmed again).
- **Cyborg 15 A12VF / A13VF / A13VE** (`15K1IMS1`, model database 20261103, [#224](../../issues/224)) - the chassis has one fan, so the
  curve editor shows a single curve and the second fan's RPM reading (always zero on this board) is gone.

### Fixed
- **Report page above 150 % display scale**: the step rows of the Profiles and Power test wizards kept a fixed height, so
  their second line was clipped and the rows overlapped at 200 %; the "Addresses the test may write" label sat on top of the
  address list; and the *Finish & open GitHub* button swallowed its ampersand. Rows and labels now take their height from
  the fonts ([#172](../../issues/172)).

- **Keyboard backlight tile off on the Bravo 15 C7V / Katana A15 AI B8VG** (`158NIMS1`, model database 20261114,
  [#276](../../issues/276)) - on the owner's Katana the tile's levels did not change the backlight; MSI Center and the
  Fn key keep controlling it.
- **Panic reset button kept its old caption after a language switch** ([#172](../../issues/172)) - the feature bricks on the
  Scenarios tab translate themselves on every paint, but the button inside one of them was captioned once at build time.
  The Scenarios tab now re-reads every such caption when the language changes.
- **Turkish: the Extreme tile said "maks"** ([#172](../../issues/172)) - now "en yüksek · gürültülü".

## [1.42.0] - 2026-10-24
### Added
- **Keyboard backlight on the Bravo 15 C7V / Katana A15 AI B8VG** (`158NIMS1`, model database 20261031,
  [#276](../../issues/276), thanks @PedroElBigo) - the backlight level (off / low / mid / high) now works on this board. Its
  4-zone RGB keyboard keeps the brightness in the same controller register as a single-colour one;
  GhostDeck sets only the brightness, never the colours.
- **Crosshair presets in the tray menu** - once you have saved a preset, the tray's *Crosshair*
  entry becomes a submenu like *Scenes*: the on/off switch on top, then one entry per preset
  with a dot on the active one; picking a preset loads it and shows the crosshair. Settings →
  System → *Tray menu* gets two more switches, for the gaming overlay entries and for the
  crosshair entry, next to the existing ones.
- **Copies of the settings in the app folder, with Restore and Delete** - GhostDeck keeps copies
  of `settings.json` in its own folder: one at start whenever a preference changed since the last
  copy, one before every import, one when you click *Save a copy now* (Settings → System →
  Backup), and one of a file it could not read. The Backup card lists them with the date and the
  reason; *Restore* puts the chosen copy back, checked like an import, with the current settings
  copied first; *Delete* removes one. You choose how many stay (50, 75, 100, 125 or 150); when
  there are more, the oldest are deleted and the new ones saved.
- **The complete change history, on Status** - every entry is written to `history-<year>.log` in
  the app folder, which the app never trims (the first start also writes the entries the app
  still remembers from before the file existed), and Status → Change log shows all of it: a range
  (today, 7 days, 30 days, all), the count and a search field that filters as you type above the
  table, a click on a column header to sort, rows in two tints that light up under the mouse, the
  time in full. The newest 200 rows draw first and the next 200 come in on their own as you
  scroll. *Copy shown* copies what is on screen, *Open history file* opens the year's file,
  *Clear the history* copies everything to the app's backups folder first and then empties the
  list and the files. The separate "Full log" window is gone; the tray's *Change log* entry
  opens this sub-tab.
### Security
- **The command-line channel has limits** - a program that connects to the running app's
  command pipe and then says nothing, never ends its line, floods it or stops reading the answer
  no longer holds the channel for every later command: the app reads with a deadline and a
  length cap and drops such a client. A command the app did not answer in time is reported as
  failed instead of being run a second time outside the app.
- **Release workflow actions pinned to commits** - every GitHub action in the build, release
  and sync workflows is referenced by its commit, not by a tag that could be re-pointed.
- **The unsigned model-database override stays in the program's folder** - the developer hook
  `MSIPS_MODELS_JSON` is taken only from the application's own folder in a release build (the
  folder itself, a plain file: no sub-folder, no link); a path anywhere else is ignored and logged.
- **The in-app updater verifies the downloaded release** - before anything is swapped, the
  downloaded file has to carry a valid Authenticode signature from the GhostDeck release identity
  (the signer's Trusted Signing certificate profile and publisher name, which survive the
  certificate's regular rotation), and the version written into that signed file has to be the
  one the release announced and newer than the running program, so a genuine older build cannot
  be served as an update. A file that fails is deleted and the Updates tab says so instead of
  installing it or sending you to download it again. The verified file stays locked for as long
  as the app runs.
- **The update script no longer lives in the shared temp folder** - it is written next to the
  program, where it has the same protection the program itself has, and its text contains no
  paths: they travel in the environment of the script's process. When it cannot be written
  there, the update is called off and the app keeps running.
### Fixed
- **Command line reports the real result** - `--profile`, `--cycle`, `--fanboost`, `--curve`,
  `--kbd`, `--webcam`, `--fnswap`, `--charge`, `--panic` and `--scene` answered "done" with exit
  code 0 even when the write had failed and the app had shown the error on screen. They now
  return exit code 1 with the reason. A scene, and the panic reset, run each of their steps on
  their own, apply what they can and report the steps that failed, on screen, in the change log
  and on the command line. Refusals that used to pass as success count as failures: Fan Boost on
  the backup WMI path, a charge limit saved but not written while automatic writes are paused, a
  turbo mode a scene could not set, a fan mode that could not be put back after Fan Boost.
  `--profile` accepts only the four profile names (a number such as 999 is refused up front).
  The same holds with no app running: `--fanboost off` whose fan mode could not be put back,
  `--profile` whose assigned fan curve could not be written and a `--panic` with a failed step
  say so and return exit code 1 instead of "done"; a travel mode caught up on the command line
  whose previous limit could not be written says so instead of staying silent.
  A command whose connection to the app broke before the answer is reported as uncertain, never
  run a second time outside the app.
- **Importing a settings backup is all or nothing** - a file that passed the first check but was
  missing a part (for example `"Hotkeys": null`) used to change the language and clear the
  shortcuts before it failed, and the next save kept that half-imported state. The file is now
  checked and rehearsed on a copy first; one that fails leaves every setting as it was. A picture
  carried by the backup is checked with the same limits as a picture chosen by hand, before
  anything changes; a backup with a bad picture is refused as a whole. After an import or a
  restore every page of the window is built again, so the imported scenes, presets and the rest
  show up at once instead of after a restart.
- **A settings file the app cannot read is kept, not replaced** - when `settings.json` could not
  be read, the app used to start with default settings without a word and the next save
  overwrote the file. It now keeps the unreadable file as a copy in the backups folder, writes
  the reason to `errors.log` and starts with defaults; the last good copy is one *Restore* away.
- **Settings that were never loaded are never saved** - a settings object that did not go
  through the app's own initialisation (one a tool or a test built a page on) is refused by the
  save, with a line in the error log, so it can never replace your file with defaults.
- **Settings are saved through a temporary file** - a crash or a full disk during a save can no
  longer leave a truncated `settings.json` that the next start would read as "no settings"; the
  previous file is kept as `settings.json.bak`.
- **Updates tab at very large scales** - the "Downloading… X%" label stays inside the page and
  "Last checked" moves under the progress bar; when the two buttons cannot share a row they sit
  one under the other. The label and the bar keep one place while the percentage counts up, the
  bar is repainted at most a dozen times a second, and the signature check that follows the
  download has its own line ("Checking the signature…") instead of a pause with no explanation.
- **Backup and diagnostics results as GhostDeck cards** - "settings imported", "not a valid
  settings file", "operation failed" and "saved to" on the Settings tab are GhostDeck cards now,
  like every other message of the app, instead of Windows message boxes.
- **In-app updates in folders with national letters** - the swap script was written as UTF-8 while
  the console reads it in the system's OEM code page, so a path such as `C:\Users\Łukasz\...` was
  invisible to it: the app closed with "Restarting", Windows reported that it could not find the
  file, and the installed version stayed as it was. Paths now reach the
  script through its environment, which also keeps a `%` or `!` in a folder name literal.
- **A failed swap puts the previous version back** - each step of the update script is checked;
  when the new program cannot be put in place or cannot be started, the old one is restored and
  started, and the Updates tab reports which step failed. When even that restore fails, the old
  program is left as `.bak`, nothing is started, and the tab says it had to be put back by hand.
  Before, a failed second step left no program under the original name (only the `.bak`).
- **Updates tab: a long status stays readable** - a refusal or a report about the previous update
  is a sentence; it now wraps beside the buttons, or under them on a narrow window or a large
  display scale, and the release history moves down to make room instead of covering it. The two
  buttons grow with the display scale and with their text, so "Check now" at 200 % is whole.
- **Power test: restore after a partly written profile** - a profile recipe is written byte by
  byte, and a write that failed on its second byte had already changed the first. The run now
  treats a started write as written, puts the starting profile back in that case too, and
  reports a failed restore in the report and on the page instead of hiding it.
- **Text cut off at high display scaling** ([#172](../../issues/172), thanks @UzaydaGezen) - at
  about 200 % the shortcut fields, the Fan curve buttons, mode label and chart axes, the RAM, VRAM
  and disk rows, the Gaming tiles and charts, the Fn left/right switch, the Settings tab strip and
  several drop-down lists were too small for their text. Boxes, rows and buttons now grow with the
  text, lists are as wide as their longest value, long labels wrap instead of ending in "...", and
  the change log sizes its columns to what they hold. The crosshair sliders show their whole value
  and form one column of equal tracks, with the "?" beside the "Size" label instead of in front of
  the slider. The boxes under the Status gauges grow with the display scale, so every box shows
  its text in the same size, and the gauges above them grow by half of the scale's growth; the
  history charts keep the value and time labels apart, fan curve point labels stay inside the
  chart, and the overlay settings fit every metric name. The
  "Show overlay" switch, the crosshair hotkey's "(disabled)", the switches on the Settings tiles and
  the travel mode "?" line up with what sits next to them, and help dots, colour swatches, slider
  handles and list arrows grow with the scale. The icon buttons in the window header (Models,
  updates, report, theme) and the scene cards' actions show whole icons; the scene actions sit on
  the name line and every card's settings start right under its name. The Deck view draws bigger
  dials with the scale labels below the centre, clear of the curve, and the live reading beside
  the dial. The "Report my model" wizard, the live EC view and the help bubbles scale with the
  display too.
- **Older laptops without an entry recognised in every scenario** ([#268](../../issues/268), [#257](../../issues/257)) - on
  laptops whose firmware does not answer MSI's usual interface, GhostDeck recognises a known layout
  of the data blocks by a few values. One of them follows the MSI Center scenario, so a laptop
  started in Balanced or Extreme showed temperatures only, without fan readings and without the
  offer to send a report. The check no longer uses that value.
- **On/off switches at high scaling** - the switches on Settings, Scenarios and the overlay
  settings grow by a quarter of the display scale's growth (57 x 31 px at 140 %, 65 x 35 px at
  200 %), so they no longer look tiny next to their labels; at 100 % they are unchanged.
- **Turkish card headings** ([#172](../../issues/172)) - headings written in capitals kept the
  dotless "ı" lower-case ("PİL SAĞLıĞı"); they now follow the rules of the selected language
  ("PİL SAĞLIĞI").
- **No long dashes in the interface** - every em dash in the app's texts, in all 15 languages,
  became a short dash or a comma.
- **On-screen notifications at 125-150 % display scaling** - a short title such as "SSD running
  hot" no longer breaks onto two lines, "75°C" is never split after the degree sign, and the title
  and the message start in the same column. The toast's margins and width now grow with the display
  scale like its text; long messages still wrap, at spaces only.

### Changed
- Model database 20261102: MSI Bravo 17 C7VE / D7VF / D7VFK (`17LNIMS1`) - fan curve confirmed a third time and fan RPM shown (16-bit readout) ([#278](../../issues/278), thanks @TheCzytacz).
- Model database 20261101: MSI Katana 17 B12VEK added to the B12UCXK / B12VGK entry (`17L5EMS2`, the same MS-17L5 board) ([#277](../../issues/277), thanks @bel5656).
- Model database 20261030: MSI Bravo 15 C7V / Katana A15 AI B8VG (`158NIMS1`) promoted to Tested - snapshot and fan curve confirmed again and a clean power test (Extreme +8 %; Silent keeps the speed on clearly slower fans, the same in an earlier owner's runs, recorded as a trait of the board) ([#274](../../issues/274), [#275](../../issues/275), [#276](../../issues/276), thanks @PedroElBigo; earlier reports by @dmas-dll and @Lofre). An eighth owner confirms the Vector 16 HX AI / Raider 16 HX AI ([#272](../../issues/272), thanks @nicosergia08-cyber) and a second owner the Vector A16 HX A8WIG fan curve ([#273](../../issues/273), thanks @harunomar54).
- Model database 20261029: MSI Katana 17 HX B14WFK added to the B14WGK entry (`17L7EMS1`, the same MS-17L7 board) ([#269](../../issues/269), thanks @brnxt0); MSI Thin 15 B12UCX / B12VE (`16R8IMS2`) - a third owner's clean power test confirms stable switching ([#271](../../issues/271), thanks @skinthread).
- Model database 20261028: MSI Katana 17 HX B14WGK (`17L7EMS1`) - fan curve verified ([#266](../../issues/266), thanks @kaszaslevi04).
- Model database 20261027: MSI Vector GP68 HX 13V (`15M1IMS1`) promoted to Tested - scenario capture 1:1 with a real Silent, the fan curve confirmed again and a clean power test (Silent 81 % of Balanced's work, Extreme +7 %) ([#262](../../issues/262), [#263](../../issues/263), [#264](../../issues/264), thanks @mara-zhu).

## [1.41.0] - 2026-10-20
### Added
- **Choose the exact CPU turbo mode** ([#117](../../issues/117) on the roadmap, asked in
  [#221](../../issues/221) and [discussion #141](../../discussions/141)) - the Windows power card
  has two lists with every turbo mode your Windows offers (Enabled, Aggressive, Efficient Enabled
  and the rest), plugged in and on battery separately, each with a plain description of what the
  mode does. The switch above them still turns turbo off and back on, also from a hotkey, a scene
  or `--turbo`. A new **By profile** table sets the turbo modes (and, as before, the power mode)
  per GhostDeck profile; "no change" is the default, so nothing changes until you set it.
  *Restore Windows settings* now puts back each plan's original modes. The **?** next to the
  switch opens a help card with every mode your Windows offers in a table (the number Windows stores it
  under, what it does), and says when Windows has autonomous mode on, where Microsoft gives most modes
  the same behaviour. Every mode carries an icon and colour for what it really does (less
  power, turbo, max turbo, asks for more), in the lists, the By profile table, the editor and the
  help card, which explains them in a legend. Long mode names wrap instead of being cut. Guide:
  [docs/WINDOWS-POWER.md](docs/WINDOWS-POWER.md).
- **Models tab in five sub-tabs** - **Start** (your laptop and what works on it, or a "not in the
  database yet" card with *Report my model*; the database in numbers; a growth chart of recognised
  and tested models; the experimental models closest to tested; the latest changes), **List** (the
  table with filter chips, a result count, a NEW badge for models added or promoted since your last
  visit, and a click on a row for its details: every prefix, the dates, the fourth mode, the
  backup path, the report link, every thanked person as a link, *Copy row*), **Features** (coverage
  and a dot matrix), **Series** (how much of each series owners have tested) and **Community**
  (everyone thanked and the full timeline). Everything is computed from the model database, so it
  follows every database update without a release. Every person thanked for a model is listed
  with **every one of their reports** (each number opens it), the growth chart shows the date and
  both counts under the mouse, every clickable tile, card, chip and link lights up under the
  mouse, the chart draws in and the numbers count up the first time Start opens (only when
  Windows animations are on), and the search box has a magnifier and room around the text.
- Model database 20261023: every model carries the day it was added and the day it became Tested,
  rebuilt from the project history, and every thanked person's report numbers (optional `added`,
  `tested` and `creditIssues` keys; older versions ignore them). Two thanked logins that pointed to
  no GitHub account are corrected (@itsHarshDabas for the Crosshair 16 HX AI D2XW, @arcfybr for
  the Thin 15 B12UCX / B12VE).

### Fixed
- **Show it there** (Windows power card) now really shows the turbo boost setting in the Windows
  power options on laptops with Modern Standby. It used to remove only the "hidden" mark, which is
  not enough on those laptops, and the card then offered *Hide it again* for a setting that was
  still not visible.
- Power test and backup path test reports state the Windows power plan, the CPU turbo boost mode on
  both power sources and the Windows power mode at the start of the run ([#236](../../issues/236),
  [#230](../../issues/230)).
- **Start with Windows works on battery** ([#172](../../issues/172), thanks @UzaydaGezen) - the startup task was created
  with Windows' default conditions: start only on mains power, stop when the laptop switches to battery,
  and stop after 72 hours. The task is now written with none of them, and a task made by an earlier
  version is corrected at the next start.
- **Fan Boost auto-off also covers Fan Boost turned on outside the app** ([#172](../../issues/172)) - with
  the laptop's own fan key, MSI's app, or already on when GhostDeck starts. Before, the countdown ran only
  when GhostDeck itself switched Fan Boost on.
- When Windows stops answering the hardware readings for more than 10 seconds (it can happen
  after sleep or when a Windows service restarts), the tray temperatures, the overlay and the
  Status rings show a dash instead of freezing on the last numbers, Status says why in one line,
  and History gets one entry when the readings go and one when they come back.
- The diagnostic scripts (`msi_ec_snapshot.ps1`, `msi_ec_fulldump.ps1`) say that MSI Center 2.0.49
  and newer have no Silent tile and that their "ECO-Silent" tile is Super Battery, and the Silent
  step can be skipped with `skip`, so a capture no longer records Super Battery twice by mistake.
- `--help` and docs/CLI.md said `--scene`, `--overlay`, `--crosshair`, `--winlock` and the Fan Boost
  auto-off "need the app running"; since 1.38 these commands start the app themselves when it is not.
- **MSI GF65 Thin 10UE (`16W2EMS1`) promoted to Tested** ([#230](../../issues/230), thanks
  @scorvus99) - the first laptop of the Dragon Center generation to get there, through the backup
  WMI path: two path-test runs with every profile read back as written and Super Battery at 52 %
  and 34 % of Extreme's work, the fan curve verified, and the owner's confirmation that Silent is
  audibly quieter than Balanced and switching stays stable over days.
- Models tab: long model names and thank-you lists wrap onto extra lines instead of ending in
  "...", "&" in a credit is shown instead of underlining the next letter, rows alternate in
  colour, and the Family, SB and Status columns are as wide as their headers need in every language.

### Changed
- Settings → System → Updates: the model database row reads like the Models tab header - its name,
  and under it the version with the number of models and tested ones - with *Check now* beside it,
  instead of a bare version number. The button shows the check and its result itself ("Checking...",
  "Already up to date", "Updated"), so the card no longer grows into the one below it.
- Model database 20261022: Vector 16 HX AI / Raider 16 HX AI (`15M3EMS1`) - seventh owner credit after a clean power test on 1.40.0 ([#254](../../issues/254), thanks @onrchnn).
- Model database 20261025: Bravo 17 (`17LNIMS1`) gains the D7VF name and a second owner credit after the fan curve was confirmed again on firmware .10E ([#256](../../issues/256), thanks @andreyminayevdev).
- Model database 20261026: Titan 18 HX A14V / Raider 18 HX A14V (`1822EMS1`) - fan curve verified ([#260](../../issues/260), thanks @se-240717038). GS66 Stealth (`16V1EMS1`) gets the backup-path block layout, so the path test is offered on these laptops ([#258](../../issues/258), thanks @SFIsaksen).

## [1.40.0] - 2026-10-18
### Added
- **Backup WMI path for laptops whose firmware refuses MSI's EC control interface**
  ([#48](../../issues/48), [#117](../../issues/117), [#230](../../issues/230), thanks
  @scorvus99 and @SavAlexander) - firmware of the Dragon Center generation (Delta 15, GF65
  Thin, GS75 and relatives) answers "not supported" to every call on the method interface, and
  such a laptop used to get temperatures only. GhostDeck now works through the device's WMI
  data blocks on a model whose block layout is on record: profiles, temperatures, fan duty and
  fan RPM, and on the GF65 Thin 10UE also the fan curve. Profile switching starts locked; a
  **path test** (offered at start, also in the tray menu) unlocks it on that machine: it reads
  the state, changes one setting and puts it back, applies the four profiles with short
  processor loads, optionally checks the fan curve, and restores everything, with a text report
  on the desktop. Passed on a GF65 Thin 10UE in two runs on 8 October 2026. Every write on this
  path goes through one gate (open during the test and after a pass) and an allow-list of slots
  and values; Fan Boost, the charge limit, the keyboard backlight and the webcam switch stay
  unavailable there. A laptop whose blocks answer in the known layout but whose model is not
  on record runs in *monitoring only* mode with fan speeds next to the temperatures, gets a card
  pointing to the Report tab, and "Report my model" captures the data blocks per scenario so
  the model can be added through the signed database. The layout travels in the model database
  (20261020) as an optional `blockPath` key; the diagnostic package lists the blocks in full.
- **MSI Prestige 16 AI Studio B1VFG (`15A2EMS1`): new model, Tested on arrival** ([#237](../../issues/237),
  thanks @halexys) - a 157th recognised board, absent from msi-ec, measured by its owner: Silent
  delivers 77 % of Balanced's work 11 C cooler, Extreme above Balanced, every byte read back as
  written. Fan RPM on; the EC webcam switch is marked unavailable on this board (it does not
  control the camera there).
- **Crosshair** (roadmap #118, [discussion #247](../../discussions/247), thanks @arcfybr) - a
  crosshair drawn at the centre of the screen over the game, as its own small window that never
  takes the focus and lets every click through; nothing is injected into the game. Eleven
  built-in shapes (cross, cross with gap, gap cross with dot, dot, circle, circle with dot, T, X,
  chevron, square with dot, reticle) or your own PNG / BMP / JPG (up to 512 × 512 px and 1 MB,
  copied into the settings folder), each with colour, size, line thickness, a dark rim, opacity,
  softness, rotation and an X / Y offset; the position can also follow the mouse pointer. Optional
  click effect on the left button (spread, pulse, flash) and hide-while-aiming on the right button
  (both off by default; they watch the mouse through a low-level hook like the Windows-key lock).
  Named presets without limit, a short share code (`GDX1.…`) with *Copy code* / *Paste code*,
  PNG and SVG export, and a live preview on a dark and a light background. Switch it with a
  hotkey (`Ctrl+Alt+F12`, shipped disabled), the tile on Scenarios, the tray menu, a tray-click
  action, the taskbar jump list, a scene field (off / on / on with a preset), `--crosshair
  on|off|preset|code` and `ghostdeck://crosshair/...`. Settings → Gaming now opens on a
  *Start* view with a tile per feature (its state and a quick switch, like the Settings Start
  page) and has the *Gaming overlay* and *Crosshair* views behind the same switch. A preset
  stays selected while you edit it, marked "(modified)", with *Save* writing the look back
  and *Save as...* adding or overwriting a preset. The settings backup carries the presets
  and the custom picture.
- **Sliders take the mouse wheel, the arrow keys and a double-click** - one step per wheel
  notch or arrow (ten with Ctrl), a double-click puts the slider back to its default, and a
  slider with a natural zero (the crosshair offsets and rotation) snaps to it when dragged
  close. The value column is as wide as the longest value, so "100%" is no longer clipped.
- **MSI True Color profiles, experimental** (roadmap #119, [discussion #150](../../discussions/150)
  and [#204](../../discussions/204)) - the display colour profile of MSI's True Color application
  (sRGB, Gamer, Movie, Anti-Blue, Office, AdobeRGB, Display P3) switched from GhostDeck: a card
  under Settings → System with seven tiles, a *True Color* submenu in the tray, a scene field
  (leave alone, or one of the seven), `--truecolor <profile|status>` and
  `ghostdeck://truecolor/<profile>`. GhostDeck asks the running True Color through the window
  message its own helper uses and reads the profile True Color records back; it writes nothing to
  True Color's files or settings and never calculates colours. Off by default, opt-in with a
  consent card; confirmed on True Color 5.1.24.0 (one GE78HX, 17 October 2026) and off on other
  versions until the owner runs the one-click test on their own machine. The card shows what True
  Color recorded and what GhostDeck last asked for, never a measured state. A scene with the field
  set runs it on a worker and never waits for it; a failure is a history line (and a card only
  for a manual action). `--truecolor status` works with the switch off; the diagnostic zip lists
  the installed version.

### Fixed
- **An older version no longer erases the settings of a newer one** - settings.json keeps every
  field this version does not know (top level, scenes, crosshair presets, hotkeys) and writes it
  back unchanged, so starting an older build after a newer one no longer drops the newer
  build's presets, scene fields and switches. Applies from this version on; 1.38.0 and older
  still rewrite the file with only the fields they know.
- **Settings cards laid out for the width before the scrollbar** - when a Settings view grew
  tall enough for a vertical scrollbar on entry, the two card columns kept the width they
  had without it until the next rebuild, which then shifted them by half the scrollbar.
  The layout pass now runs again at the settled width.
- **MSI Vector GP66 12UGS (`1544EMS1`): fan curve verified, fan RPM on** ([#249](../../issues/249),
  [#250](../../issues/250), thanks @TheOriginalBabu) - his test curve sits byte-for-byte at the
  shipped addresses on both fans, and both tachometers are live. Recipes confirmed in all four
  scenarios; the model stays experimental until a power test.
- **MSI Raider GE68 HX 14VGG (`15M2IMS2`) promoted to Tested** ([#244](../../issues/244),
  [#245](../../issues/245), thanks @Ghli) - a clean power test (1 % drift): Silent delivers 72 %
  of Balanced's work at 2.49 instead of 3.46 GHz and 9 C cooler; Extreme level with Balanced
  under the combined load. Fan RPM readout on, as on the sibling GE68 HX 14VIG.
- **MSI Titan 18 HX A14V / Raider 18 HX A14V (`1822EMS1`) promoted to Tested** ([#239](../../issues/239),
  thanks @se-240717038) - the owner's per-scenario capture matches the standard recipe set
  in all four scenarios with the real Silent tile, and all three hardware checks are confirmed.
  His machine is sold as the Raider 18 HX A14V on the Titan 18 HX A14V board, so the entry
  carries both names. Fan RPM reads as 16-bit tachometer pairs, proven on his idle capture.
- **The "Report my model" steps name the tile in the other MSI apps** ([#170](../../issues/170)) -
  each step shows the scenario as MSI Center 2.0.48 names it and, underneath, the name the owner
  may be looking at instead: "High Performance" in MSI Center Pro for Extreme, "ECO-Silent" in
  MSI Center 2.0.49 and newer for Super Battery, and a note that those newer versions have no
  Silent tile at all. The instruction line carries the short alternatives too, and the card at the
  left says that a business laptop with MSI Center Pro can use it as it is.
- **The power test report names a phase that did not run evenly** - a new "Inside the phases"
  section lists a phase whose processor clock stepped to a different level partway through, or
  spiked inside the measured window, with the second it happened and both levels. The baseline
  check then says that its drift figure measures that step, instead of describing a machine
  that heated up over the run.

### Changed
- The "Report my model" texts use plain hyphens instead of long dashes in all 15 languages.

### Fixed
- **Changing the language left the "Report my model" window half translated** - the three
  info cards, the "Start over" buttons and the consent line of the power test kept the old
  language until the app was restarted; they now follow the switch.

## [1.38.0] - 2026-10-07
### Added
- **Profiles and scenes from the taskbar** (roadmap #88) - a right-click on the GhostDeck
  taskbar button, or on the icon once GhostDeck is pinned, opens a jump list with the profiles
  in your order, every scene, Fan Boost on / off and the panic reset. A pinned GhostDeck now
  carries the icon style chosen in Settings instead of the plain exe icon (a pin made with an
  older version takes the new identity after the next sign-in; pinning again does it at once).
- **`ghostdeck://` links** (roadmap #89) - `ghostdeck://scene/Gaming`, `ghostdeck://profile/silent`,
  `ghostdeck://fanboost/on/300` and every other state-changing CLI command as a link, for a
  browser, the Run dialog, a Stream Deck "open" action, AutoHotkey or a plain shortcut; no
  plugin, no administrator prompt while the app runs. Registered for the current user when
  the app starts; Settings → System → "ghostdeck:// links" switches it off. `--status`,
  `--diag` and the maintainer commands are deliberately not reachable from a link.
- **The temperature and SSD alerts have two switchable channels** (Settings → Automation) - the
  on-screen message (OSD) and the GhostDeck card, each with its own switch, both on by default;
  the OSD alone is the choice for the game, the card alone for the desk.
- **A scene, the overlay or the Windows-key lock from the command line starts the app** when it
  is not running and hands the command over, instead of answering "needs the app running".
- **Integrated GPU on Status and in the overlay** ([discussion #101](../../discussions/101),
  thanks @M-Essa11) - on a laptop with two graphics cards, Status shows the integrated card's
  load and the system memory it uses ("iGPU: 7 % · 1.9 GB") next to the GPU load, and the
  gaming overlay can show "iGPU%" (off by default; offered only when the laptop has an
  integrated card). Which card is which comes from the driver's own report to Windows, not
  from memory sizes. Laptops with one card, or with the MUX switched to the discrete card,
  look exactly as before. No temperature or power draw for the integrated chip: it sits in the
  processor and shares its temperature.
- **CPU turbo boost and the microphone in scenes** - a scene can switch CPU turbo boost in the
  active Windows plan (both plugged in and on battery) and mute or unmute the microphone, so
  "Work = Silent + turbo off" is one click. Turbo goes through the same path as the Windows
  power card, so its saved values and "comes back: ..." keep working; a scene that turns turbo
  on leaves an already working mode alone.
- **SSD temperature in the tray** ([discussion #150](../../discussions/150), thanks
  @r7v9r4hmm8-png) - a third temperature icon for the hottest drive, next to the CPU and GPU
  ones, with the same warning / hot thresholds and colours (Settings → System → Temperature in
  the tray).
- **Tray temperature icons say what they measure** - each icon carries a small mark in a colour
  of its own, so the icons can be told apart without hovering over them. The mark is a bar under
  the digits by default; a dot, a corner or no mark can be picked instead, and the colours (by
  default the Silent, Extreme and Super Battery profile colours: blue for CPU, pink for GPU,
  green for SSD) are editable (Settings → System → Temperature in the tray).
- **CPU model in the overlay** ([discussion #150](../../discussions/150), thanks
  @r7v9r4hmm8-png) - a new overlay item shows the processor as people name it ("i9-13980HX",
  "Ultra 9 185H", "Ryzen AI 9 HX 370").
- **Katana 15 B13VGK - sixth retail line on the `1585EMS1` board**
  ([#235](../../issues/235), thanks @sefouhi3400-hash) - the Tested entry gains the name
  (i7-13620H + RTX 4070; retail listings carry the same board code). The owner's clean Power
  test (0 % drift) records Silent at 83 % of Balanced's work at 79 °C against 94 °C, and
  Extreme at 73 % under the combined CPU and graphics load. Second owner confirmation of the
  Raider GE68 HX 14VIG / Vector 16 HX A13V (`15M1IMS2`) ([#234](../../issues/234), thanks
  @alinayzIr): every recipe byte and the fan-curve tables match again. Signed model database
  `DataVersion 20261011`.

### Fixed
- **A CLI command no longer runs twice while the app is running** - the calling process closed
  its end of the pipe in the wrong order, took its own error for "nobody listening" and carried
  the command out a second time one-shot: two "CLI" entries per profile switch in the history,
  `--status` printed twice, `--scene` ending with "needs the app running" although the scene had
  been applied. Since the CLI's first version (1.21.0).
- **Card titles keep their "&"** - the heading of the Settings card "Startup & tray" lost the
  ampersand (the label read it as a keyboard-shortcut mark).
- **"GPU load" and "VRAM" describe the discrete card only** - the Windows counters behind them
  were added up across every graphics adapter, including the integrated chip and Windows'
  software renderer, so on a two-card laptop the integrated chip's load showed as "GPU load"
  while the discrete card slept. Status, the overlay and the power test now read the discrete
  card alone (the same card the GPU-clock tile names), and the VRAM total is that card's own.
- **Power test: the graphics load always runs on the discrete card** - the test picked the card
  with the most memory of its own, and an integrated chip can be given more of it than the
  discrete card has (AMD's Variable Graphics Memory reaches 8, 16 or 32 GB), so on such a laptop
  the load could land on the integrated chip. It now uses the same driver-reported choice as
  Status.
- **Changing the language no longer leaves the old Settings controls behind** - every
  rebuild of the Settings page (language change, settings import) kept the replaced cards
  alive in the background, about 23 window objects each time. They are now released.

### Changed
- **Messages from the tray are GhostDeck cards** - an available update, an announcement, the end
  of travel mode, a charge limit changed outside the app, the temperature and SSD alerts and the
  "Windows refused N shortcuts" notice used to be Windows notifications, which Focus Assist can
  silence. They are GhostDeck cards now, shown without taking the focus, so one that arrives
  during a game does not pull you out of it (the on-screen toast in a game is unchanged). The
  update card's "Install" opens the Updates tab with the download already running, progress
  bar and restart included.
- **Fewer administrator prompts** - the exe no longer demands administrator rights at launch;
  the app asks for them itself when it starts for real (one UAC prompt, as before; none from the
  Start-with-Windows task). A launch that only hands a command to the running app - the jump
  list, a link, a script, a double-click on the exe to bring the window up - runs without any
  prompt. The running app has exactly the rights it had.
- **Clearer overlay labels** ([discussion #150](../../discussions/150)) - the gaming overlay's
  labels say what they show: "CPU%" next to "GPU%" (was "Load"), "Frametime" (was "Frame"),
  "CPU clock" (was "CPU clk"), "Battery" (was "Bat"), "Time left" (was "Left") and "Charge
  limit" (was "Limit"). They stay in English in every language, as before.
- **The fan percentage is labelled "curve target"** - the two rings on Status ("CPU curve
  target", "GPU curve target", were "CPU fan" / "GPU fan"), the history chart ("Fan curve
  target (%)", was "Fans (duty %)"), the overlay item ("Curve target", was "Fans") and the EC
  view rows, in all 15 languages. The number is the fan curve's target for the current
  temperature, not the fan's speed: the chosen profile caps the real speed on top of it (on a
  GE76 the ring reads 85 % in every profile while the fan runs 2800 / 3580 / 5065 rpm in
  Silent / Balanced / Extreme). The measured speed is the rpm readout under the rings. The
  value itself is unchanged; a new FAQ entry explains the two numbers. Each ring has a help
  dot with the same explanation, the ring scale runs to 150 % (MSI's own fan scale) instead of
  filling up at 100 %, and a target of 0 reads "0 %" instead of a dash - the history chart
  uses the same 0-150 scale and plots 0 as a value.
- **Windows power card: "turbo is off, no saved values" is an amber note, not a red one** -
  the state is information (turbo is off in the active Windows plan and GhostDeck has nothing
  of its own to bring back), so it now uses the same amber strip with the "!" chip as the
  card's other notes. The text is unchanged.
- **Settings no longer rebuilds the whole page after a single change** - adding, editing,
  moving or removing a schedule rule, switching the charge limit to or from Custom, starting
  or stopping travel mode, entering a custom Fan Boost time and the two "Defaults" buttons
  (notifications, temperature icons) used to recreate every control of the Settings page,
  which froze the window for about 0.4 s on a busy desktop. Each of them now refreshes only
  its own card (about 0.05 s), and the page keeps its scroll position. The page is still
  rebuilt when the language changes or settings are imported.
- **Switching tabs is faster, and the Status and Fan curve tabs open without a pause** - the
  app asked Windows whether autostart is on by starting a system tool on every repaint of the
  tab strip (20-30 ms each time, four times when opening Fan curve), and the Status tab waited
  about 0.4 s for the disk list whenever it had not been opened for ten seconds. The autostart
  answer is now remembered, and the disk list and the Windows counters are read in the
  background. Opening Fan curve: about 145 -> 25 ms; Status: no more 0.4-0.9 s stalls.

## [1.37.0] - 2026-10-04
### Fixed
- **A wrapped toast no longer clips its last line at the bottom edge** - the toast measured
  the message's line count at a width 2 px wider than the width it was drawn at, so a
  message could wrap into one more line than the window had grown for, and that line sat
  cut off against the edge. Measured and drawn widths now match exactly. The temperature
  alert also keeps the duration and its unit together ("10 s" no longer splits across
  lines) in every language.
- **Long toast messages no longer stretch across the whole screen** - the on-screen toast
  (profile switches, the temperature alert, the "charge limit changed outside the app"
  notice and every other message) sized itself to fit the longest line in one line, so a
  full-sentence message in a wordier language spanned the display. The toast now caps its
  width and wraps the text into more lines instead, growing downwards; short messages look
  exactly as before.
- **Power test: the "machine was not idle" check now scales with the processor**
  ([#146](../../issues/146)) - the bar was a fixed 85 % share of the machine, which a clean
  run can only reach on CPUs with enough logical processors (the load deliberately leaves two
  of them free for the controller reads). On a 12-thread machine an idle run reads exactly
  83 % and could never pass, so every report was flagged busy. The bar now sits five points
  below the share a clean run gets on that processor, and the warning prints that expected
  share next to the measured ones.
- **Right-clicking a tray temperature icon no longer fails after the menu was rebuilt**
  ([#205](../../issues/205), thanks @AiM-lab-owl) - the app replaces its tray menu whenever
  the menu changes (a language change, a setting, a state change), and the temperature icons
  kept the menu they were created with. A right-click on one of them then reached a menu
  that no longer existed, and the app appeared to hang. Every tray icon now receives the
  new menu the moment it is built, and the old one is released only after that.

### Added
- **Profile order** ([discussion #101](../../discussions/101), thanks @M-Essa11) - the four
  profiles can be put in any order: a pencil above the profile tiles (and a row in
  Settings → General) opens a card with two presets - Standard, and By power from Super
  Battery up to Extreme - plus an up and a down arrow per profile. The same order is then
  used by the tiles, the tray menu, every profile list and "next profile" (the cycle hotkey,
  the mouse wheel over the tray icon, `--cycle`). Hotkeys per profile keep their keys. While
  an own order is in use, a note under the presets says so.
- **Microphone switch** ([discussion #231](../../discussions/231), thanks @arcfybrr) - mutes
  and unmutes the default Windows recording device for every application at once: a brick
  on Scenarios, a card in Settings → System, a hotkey shipped as `Ctrl+Alt+F11` (off by
  default, like the other device switches) and `--mic on|off`. It is the Windows mute flag
  itself, so the switch also shows a mute made elsewhere, and it works on any laptop - no
  EC involved. When calls use a different default device than ordinary apps, both are
  switched together.
- **Windows power card: a CPU turbo boost switch and the Windows power mode in Settings**
  ([discussion #141](../../discussions/141), thanks @scorvus99) - a new card in
  Settings → Power drives two documented user-mode Windows power APIs, no EC involved,
  so it works even on machines whose EC interface the app cannot reach. The **CPU turbo
  boost** toggle edits the (normally hidden) "Processor performance boost mode" setting
  of the active power plan; because a plan write is persistent, the previous plugged-in
  and battery values are saved per plan, shown in an open details table, and the card
  says exactly what turning it back on will write; the two power sources can also be
  switched separately ("quiet on battery, full power plugged in"). The **Windows power
  mode** row is a four-segment picker: the three modes of the Windows power slider set
  directly, plus "Auto: profile", which re-applies the mode on every profile change
  through a mapping you can edit (defaults: Silent and Super Battery choose best power
  efficiency, Balanced the balanced mode, Extreme best performance). "Restore Windows
  settings" exists only while the app actually holds something to restore and names each
  item - the turbo values per plan, the power mode it found, Auto - and a footer link can
  reveal the hidden setting in the Windows power options (and hide it again).
  CLI: `--turbo <on|off|status>`.
- **GF65 Thin 10UE: first live G1-generation capture confirms the entry**
  ([#230](../../issues/230), thanks @scorvus99) - the `16W2EMS1` entry gains its retail
  name and a hardware confirmation of the G1 recipe bytes (`0xF2`/`0xF4`, real Silent
  value included), captured on a Dragon-Center-era machine. The entry stays experimental:
  on the reporter's own unit the standard MSI interface refuses calls, so the capture
  came through an alternative read path he built - it validates the data, not the stock
  app's path. Signed model database `DataVersion 20261009`.
- **Fan curve verified on the MSI Pulse A16 AI+ C3HWFKG**
  ([#229](../../issues/229), thanks @Xakson) - the owner's test curve sits byte-for-byte
  at the shipped table addresses on both fans, so the curve editor for this model loses
  its "unverified" flag. Signed model database `DataVersion 20261008`.
- **MSI Pulse A16 AI+ C3HWFKG (`15PKIMS1`) promoted to Tested - the 48th**
  ([#228](../../issues/228), thanks @Xakson) - registration to promotion in a day, every
  piece of evidence from one owner's machine: a canonical per-scenario capture with the
  real Silent byte, and a clean Power test (1 % drift, readbacks intact) measuring a
  **real Silent cap (83 % of Balanced's work at 55 °C against 71 °C on slower fans)**
  and a real **Extreme jump of +23 %**. His first run sat pinned at ~2.6 GHz in every
  profile - a transient efficiency state documented in TECHNICAL §60.6; the rerun scored
  cleanly. Signed model database `DataVersion 20261007`.
- **New model: MSI Pulse A16 AI+ C3HWFKG (`15PKIMS1`), experimental**
  ([#228](../../issues/228), thanks @Xakson) - a brand-new firmware prefix, absent even
  from msi-ec, registered from an owner's read-only per-scenario capture taken on MSI
  Center 2.0.48, so the real Silent fan byte is first-hand. The AMD board writes its eco
  state without the battery-throttle register (like every AMD entry on file), the charge
  limit lives at the usual register, and the fan-curve tables hold the family-standard
  layout. Recognition grows to 156 firmware ids. Signed model database
  `DataVersion 20261006`.
- **Katana 15 B13VFK - fifth retail line on the `1585EMS1` board**
  ([#227](../../issues/227), thanks @houstonmcknight790-byte) - the Tested entry "Creator
  M16 B13VF / Pulse 15 B13VGK / Katana 15 B13UDXK / Crosshair 16 A13V" gains its fifth
  confirmed market name (i7-13620H + RTX 4060). The owner's canonical snapshot re-confirms
  every recipe byte, and his clean Power test (2 % drift) records a real Silent cap on his
  unit: 82 % of Balanced's work at 76 °C against 94 °C. Signed model database
  `DataVersion 20261005`.
- **MSI Raider 16 Max HX B2WJ (`2651EMS1`) promoted to Tested - the 47th**
  ([#226](../../issues/226), thanks @Giperzvuk) - two clean Power-test runs (0 % drift in
  both) confirm the profiles and record a board trait: **Silent lowers fan speed only, it
  does not cap power on this board** (102-114 % of Balanced's work in both runs, once from
  cold, once warm). The run readbacks also confirm the real Silent fan byte `0x1D`. Signed
  model database `DataVersion 20261004` - reaches every installation without a release.
- **Apex switch** ([#226](../../issues/226), thanks @Giperzvuk) - on boards whose model entry
  records a fourth performance value (the state some MSI Center versions bury as a switch
  inside their top scenario), the Extreme tile gains an APEX row with a toggle and a help
  bubble. While it is on, the Extreme profile writes the Apex value instead of the normal
  turbo one, the tile and the OSD carry an APEX badge, and the choice is remembered per
  model. The first enable shows a one-time consent card in the app's own card style: Apex
  is louder and hotter, and whether it buys real performance on a given board is answered
  by the Power test, which measures Apex as its own step - the first such measurement
  ([#226](../../issues/226), Raider 16 Max HX B2WJ) came back at **+34 % delivered work
  over Balanced**, against +16 % for plain Extreme. A panic reset always returns to plain
  Balanced.
- **New model: MSI Raider 16 Max HX B2WJ (`2651EMS1`), experimental, 16-bit tachometers**
  ([#221](../../issues/221), thanks @Giperzvuk) - a brand-new firmware prefix, absent even
  from msi-ec, registered from an owner's per-scenario capture: Balanced, Extreme and the
  eco state confirmed 1:1 with the family standard. His idle capture also proves the
  16-bit fan-tachometer pairs directly (non-zero high bytes at ~1530 rpm), so live RPM
  is on from this release (the 16-bit reader below). Recognition grows to 155 firmware ids.
- **The firmware guard now explains itself in a dialog** ([#212](../../issues/212), thanks
  @Acoustichayes) - when the EC firmware version changes (usually a BIOS update), the app
  pauses automatic writes until the owner confirms the machine still behaves. That state
  used to announce itself only through a 9-second tray balloon; whoever missed it had to
  re-enable the fan curve by hand after every boot without knowing why. Now a dialog opens
  at startup with the old and new version, a list of what is paused, and a "Restore
  automatic writes" button; "Later" keeps the existing tray-menu entry as the fallback
  path.
- **Startup profile** ([discussion #178](../../discussions/178)) - next to "Restore profile
  after wake / at startup" the Power settings gain a "Startup profile" picker: "Last used"
  (the previous behaviour) or one fixed profile that is applied at every app start, regardless
  of what ran last. Waking from sleep still restores the profile that was active before sleep,
  which is that path's whole point.
- **Tray temperature icons respond to the mouse like the main icon** - the CPU and GPU
  temperature icons now run the same configurable left/middle-click actions and the same
  scroll-wheel action as the main tray icon, and their right-click menu stays current after a
  language change. The "Temperature in the tray" settings card notes that the actions are
  picked in the Tray menu section.
- **Fan RPM on boards with 16-bit tachometers** ([#76](../../issues/76), [#90](../../issues/90),
  [#145](../../issues/145)) - Pulse/Katana 17 B13V/GK (`17L5EMS1`), Creator M16 / Pulse 15 /
  Katana 15 B13 (`1585EMS1`) and Cyborg 15 B13WFKG / B2RWFKG / B2RWEKG (`15Q3EMS1`) report fan
  speed as a two-byte divisor pair at `0xC8:0xC9` / `0xCA:0xCB`, a format the app could not
  read, so their RPM readout stayed off. The app now reads the pair and RPM turns on for all
  three (the Cyborg has the CPU pair only - it is a single-fan board). Older app versions keep
  showing no RPM on these boards rather than misreading half of the pair.

### Changed
- **Drop-down lists are drawn by GhostDeck itself.** Until now they were the system list
  control, which is slow to create on a desktop where other programs watch window events
  (window managers, launchers, accessibility tools): on such a machine building the Settings
  page took 2.8 s and the Fan curve page 1.6 - 1.9 s. With the app-drawn list the same pages
  build in 0.4 - 0.5 s and under 0.05 s. The lists look the same; in an open list the arrows
  now only move the highlight and Enter picks, so browsing the language list no longer switches
  the language on every key.
- **MSI Pulse A16 AI+ C3HWFKG (`15PKIMS1`): fan RPM enabled** ([#228](../../issues/228),
  thanks @Xakson) - both tachometers sit at the family-standard register pairs and are read
  as 16-bit values, the format that gives the right number at every fan speed. Signed
  model database `DataVersion 20261010`.
- **Settings: the Notifications tab is now "Automation" and holds the scene schedule** -
  Settings → Power was getting long, so the schedule card moved next to the alerts, and the
  tab was renamed for what it now collects: things the app does on its own (a scene at a
  given hour, an alert at a given temperature). Battery rules stay on the Power tab, and the
  Power card moved to the top of its right column.
- **The small editors are GhostDeck cards** - the scene editor, the schedule-rule editor,
  the profile-mapping editor and the name prompt (fan-curve presets, the custom Fan Boost
  time) use the same dark card as the app's messages instead of a titled dialog with
  drop-down lists. Every row of a scene keeps its "set this" switch; values with a few
  choices are picked from segments that are all visible at once (on / off, the charge limit,
  the refresh rate, the weekdays of a rule), longer lists (profile, fan curve, brightness,
  times) open in a list styled like the card. Touching a value of a row that is off switches
  the row on. A preset name that is already taken is answered under the field, and a rule
  without a day or a scene without a name keeps the card open with the missing part marked.
- **Settings Start page: the tiles follow what their tabs hold now** - the Power tile shows
  the Windows power mode and a switched-off turbo next to the charge limit, the Automation
  tile shows the number of active schedule rules and the SSD alert next to the temperature
  alert. The Automation tile no longer carries a quick switch: with a schedule and several
  alerts behind it, one switch did not say what it turned off.
- **MSI Raider 16 Max HX B2WJ (`2651EMS1`): fan curve verified, Apex recorded**
  ([#221](../../issues/221), [#225](../../issues/225), thanks @Giperzvuk) - his test curves
  sit byte-for-byte at the shipped table addresses on both main fans, and his capture of
  the "Extreme Performance + Apex Mode" tile shows it writes `C5`, now recorded as the
  entry's fourth mode so the power test measures it. The board runs three fans (Cooler
  Boost Trinity); a third tachometer pair was located and recorded - the readout carries
  the two main fans.
- **`15K1IMS1` gains a third retail name: Cyborg 15 A13VE** ([#224](../../issues/224),
  thanks @DeimosCreator) - the RTX 4050 sibling of the Cyborg 15 A13V family, listed
  beside the A13VF on msi.com's own spec page, same board.
- **MSI Modern 14 B11MOU (`14D3EMS1`): the Extreme recipe now writes the vendor's value**
  ([#170](../../issues/170), thanks @userman21-d) - two independent captures from the
  owner's machine show MSI Center Pro writing shift `0xD2 = C0` for its high-performance
  tile, not the family's `C4`, so the entry now writes and recognises `C0` as Extreme.
  The other profiles stay the family standard.
- **MSI GE76 Raider 11U / 11UH / GP76 Leopard 11UG (`17K3EMS1`): fan curve verified**
  ([#219](../../issues/219), thanks @ezn24) - his test curve sits byte-for-byte at the
  shipped table addresses on both fans, completing the entry after the #200 promotion.
- **`17L3EMS1` gains a second retail name: Katana GF76 12UE** ([#217](../../issues/217),
  thanks @knyaz-ostrov) - the Crosshair 17 B12 and the Katana GF76 12UE share the MS-17L3
  board; his capture also re-confirms every profile recipe 1:1, real Silent included.
- **MSI Vector 16 HX AI / Raider 16 HX AI: unit spread recorded** ([#215](../../issues/215),
  thanks @STRIEH) - the cleanest run this board has had (1% drift, an RTX 5080 unit) is the
  first where Silent measurably caps power (82% of Balanced's work on far slower fans);
  earlier units measured 97-99%, so the behaviour varies between units and configurations.
  Recipes unchanged; the C5 value was accepted and cleanly reverted once again.
- **MSI Stealth 16 Studio A13VG (`15F2EMS1`) promoted to tested** ([#206](../../issues/206),
  thanks @sevi-05) - his per-scenario capture matches the standard recipes 1:1 with a real
  Silent column, and he confirmed all three hardware checks (Silent quieter, Extreme ramps,
  switching stable). 46 models tested.
- **MSI Stealth GS66 12UE / 12UGS (`16V5EMS1`): fan curve verified** ([#209](../../issues/209),
  thanks @Themazin) - his test curve sits byte-for-byte at the shipped table addresses on
  both fans, so the curve editor loses its "unverified" warning on this model. His capture
  (#208) also re-confirms every profile recipe 1:1, eco included; the model itself stays
  experimental until a readable power test (#210).
- **MSI Stealth 16 AI+ B3WI / B3WH (`2631EMS1`): fan RPM switched to the 16-bit tachometer
  pairs** ([#205](../../issues/205), thanks @AiM-lab-owl) - the board reports fan speed as a
  two-byte divisor pair at `0xC8:0xC9` / `0xCA:0xCB`; every earlier capture sat above
  ~1870 rpm, where the two formats read identically, and an idle Status screenshot settled
  it (a "7353 rpm" reading at 20% fan duty is the pair's low byte alone - the real value is
  ~1489 rpm). The 16-bit reader in this release shows the real value; older app versions show
  no RPM on this model rather than misreading half of the pair.
- **MSI GE76 Raider 11U / 11UH / GP76 Leopard 11UG (`17K3EMS1`) promoted to tested**
  ([#200](../../issues/200), thanks @ezn24) - a clean power test: 1% drift, Silent at 91%
  of Balanced's work on far slower fans (~2800 rpm against 3571/3874), Extreme at +14%,
  stable switching with clean byte readbacks in all four phases. His per-profile HWiNFO64
  readings match the app's fan readout, so the RPM addresses are hardware-confirmed.
  45 models tested.
- **Toast titles now say "GhostDeck" instead of "MSI"** - every on-screen toast
  ("GhostDeck · SILENT", "GhostDeck · High temperature", ...) is branded as the app that
  actually shows it. "MSI" remains in the texts only where it describes the hardware.
- **MSI Stealth 18 HX AI A2XW (`1833EMS1`) promoted to tested** ([#180](../../issues/180),
  [#202](../../issues/202), thanks @funcompsition-hash and @SorgZZ) - the first owner built
  the entry (registration, verified curve, the 16-bit tachometer discovery) and the second
  delivered a clean power test four days later: 4% drift, Silent at 71% of Balanced's work
  on slower fans and 17 degrees cooler, Extreme at +5%, stable switching with clean
  readbacks throughout. 44 models tested.
- **MSI Stealth A16 AI+ A3XWHG (`15FLIMS1`) promoted to tested** ([#199](../../issues/199),
  thanks @Sagajaz) - promoted on the hardware checks: Silent noticeably quieter than
  Balanced under the same in-game load, Extreme ramping the fans clearly faster, and
  switching proven stable twice over with clean byte readbacks. The numeric power test is
  unreadable on this Strix Point platform - its power budget follows chassis temperature
  over minutes, slower than the test's phases - and the entry records that.
  43 models tested.
- **MSI Cyborg A15 AI B2HWGKG / B2HWEKG (`15QLIMS1`) promoted to tested** ([#198](../../issues/198),
  thanks @ondrapa150) - his power test ran with 0% drift and clean readbacks in every phase:
  CPU work and clocks identical across profiles under the combined CPU+GPU load, with Silent
  doing that same work measurably quieter (fan duty 58/88 vs 70/100) and 7 degrees cooler.
  The eco recipe also drops the battery-limiter write - the machine rests in eco with the
  limiter untouched, like the other AMD boards. 42 models tested.
- **GE76 Raider 11U / 11UH board (`17K3EMS1`) gains a third retail name: GP76 Leopard 11UG,
  and fan RPM readout** ([#200](../../issues/200)) - an owner's per-scenario dumps re-confirm
  the standard recipes with a real Silent column and show both tachometers as live
  single-byte divisors at the sibling GE76 12UE's addresses; his machine is a GP76 Leopard
  11UG on the same MS-17K3 board, so the entry carries that name too - the GE76/GP76 twin
  lines, like the GE66/GP66 before them.
- **Stealth A16 AI+ A3XWHG (`15FLIMS1`): the Super Battery recipe no longer writes the
  battery-limiter register** ([#199](../../issues/199)) - an owner's per-scenario dumps
  show the vendor leaves `0xEB` at zero in every scenario on this AMD board, so the eco
  recipe is the mode byte alone, matching the other AMD entries.
- **MSI Crosshair 18 HX AI A2XW (`1841EMS1`) promoted to tested** ([#183](../../issues/183),
  [#197](../../issues/197), thanks @sw1n3flu80085) - the owner's complete CPU-only power
  test shows Silent at 63% of Balanced's work and 8 degrees cooler, Extreme at +14%, and
  stable switching with clean readbacks in all four phases. The run's own drift check
  (9%) is noted with the numbers. 41 models tested.
- **New model: MSI Cyborg A15 AI B2HWGKG / B2HWEKG (`15QLIMS1`), experimental**
  ([#198](../../issues/198)) - a brand-new AMD board absent even from msi-ec, registered
  from an owner's report; the recipes ship as the family standard until his measurements
  settle them. 154 models recognised.
- **MSI Pulse 17 AI C1VGKG / C1VFKG (`17T3EMS1`) promoted to tested, curve verified, with
  16-bit fan RPM** ([#182](../../issues/182), [#195](../../issues/195),
  [#196](../../issues/196), thanks @SorgZZ) - added to the database one day, fully measured
  the next: the owner's power test shows Silent at 82% of Balanced's work on far quieter
  fans, stable switching with clean readbacks, and Extreme at +8% before the 99-degree
  safety fuse ended the run (a thermally tight chassis, noted in the entry - the protection
  worked as designed). His curve capture sits byte for byte at the shipped addresses on
  both fans, and it also pins the tachometer format: the board reports fan speed as
  two-byte pairs, so the RPM readout comes from the 16-bit reader this release
  ships. 40 models tested.
- **MSI Stealth 16 AI+ (`2631EMS1`) promoted to tested, and a second retail name: B3WH**
  ([#185](../../issues/185)-[#189](../../issues/189), thanks @AiM-lab-owl, who joins
  @SteppinStone on the entry's credit) - a second owner's clean power test (0% drift) shows
  Silent doing exactly Balanced's work on clearly slower fans, with stable switching across
  all five phases. The run is also the first measurement of this board's Apex (`C5`) fourth
  mode: accepted, correctly reverted, and performing like Extreme, so the app's Extreme
  recipe stays at the standard turbo value - the same verdict as on the Vector 16 HX AI.
  39 models tested.
- **Vector 16 HX AI / Raider 16 HX AI (`15M3EMS1`): @girfli joins the entry's credit**
  ([#207](../../issues/207)) - one more owner's report set for this board; the entry itself
  is unchanged.
- **Cyborg 15 (`15K1IMS1`): @qq588849 joins the entry's credit** ([#220](../../issues/220),
  [#223](../../issues/223)) - the standard recipes re-confirmed one to one on firmware .109,
  with two hardware checks.
- **Katana 15 HX (`1587EMS1`): @sensini82 joins the entry's credit** ([#192](../../issues/192),
  [#193](../../issues/193)) - a fourth report set for this board: recipes re-confirmed per
  scenario, and a power test with Extreme at +45% and a genuine Silent cap.
- **New model: MSI Stealth 18 HX AI A2XW (`1833EMS1`), experimental, curve verified, 16-bit
  fan RPM** ([#179](../../issues/179), [#180](../../issues/180)) - a brand-new board absent
  even from msi-ec, mapped from one owner's paired reports: standard recipes per scenario,
  the test curve byte for byte at the shipped addresses, and both tachometers as 16-bit
  pairs proven at idle. His MSI Center 2.0.73 writes the Super Battery set under its
  "Silent" tile, so the capture also documents that the tile lineup follows the machine,
  not the app version.
- **New model: MSI Crosshair 18 HX AI A2XW (`1841EMS1`), experimental, 16-bit fan RPM**
  ([#183](../../issues/183)) - another board absent from msi-ec, mapped from an owner's full
  per-scenario dumps with a real Silent column. The vendor never touches the battery
  limiter register on it, so neither does the app, and both tachometers are 16-bit pairs.
- **New model: MSI Pulse 17 AI C1VGKG / C1VFKG (`17T3EMS1`), experimental**
  ([#182](../../issues/182)) - the Pulse 16 AI's 17-inch sibling, absent from msi-ec, added
  from an owner's per-scenario snapshot with the standard recipes. 153 models recognised.
- **Katana 15 B12V board (`1585EMS2`): fan RPM enabled as 16-bit pairs, and a fourth retail
  name, B12UDXK** ([#184](../../issues/184)) - an owner's full dump set re-confirms the
  standard recipes with a real Silent column; the tachometers follow the sibling
  `1585EMS1`'s two-byte format, so the readout comes from the 16-bit reader this release
  ships. His machine is a Katana 15 B12UDXK on the same firmware, so the entry now
  carries that name too.
- **Creator M16 / Pulse 15 / Katana 15 B13 board (`1585EMS1`) gains a fourth retail name:
  Crosshair 16 A13V** ([#190](../../issues/190), thanks @GabrielGby, who joins the entry's
  credit) - his clean power test re-confirms the board: Silent does 92% of Balanced's work
  on far slower fans and 15 degrees cooler.
- **Katana 15 HX (`1587EMS1`) gains a second retail name: B14WFK** ([#191](../../issues/191),
  thanks @Osanosa, who joins the entry's credit) - the RTX 50 refresh of the line runs the
  same firmware, and his capture is the second independent byte-for-byte confirmation of
  the curve addresses.
- **MSI Summit E14 Flip Evo A12MT / Prestige 14 H B13U (`14F1EMS1`) promoted to tested, curve
  verified, single fan, CPU fan RPM** ([#160](../../issues/160), thanks @Acoustichayes) - the
  owner's clean power test (0% drift) shows Silent doing the same work as Balanced on slower,
  cooler fans, with Extreme measuring only +4% on this thin chassis (a board trait, recorded
  in the entry). His test curve sits byte for byte at the shipped CPU address; the GPU table
  stayed factory and the machine has no GPU fan, so the curve editor now shows Fan 1 only.
  38 models tested.
- **Raider GE67 HX 12U (`1545IMS1`) fan RPM switched to the 16-bit tachometer pair**
  ([#164](../../issues/164)) - an owner's idle side-by-side against HWiNFO64 and MSI Center
  shows the board reports RPM as the two-byte divisor pair at `0xC8:0xC9` / `0xCA:0xCB`.
  Above roughly 1870 rpm the raw value fits in one byte, so the earlier full-fan capture
  could not tell the two formats apart. Until the release that reads 16-bit pairs ships,
  the app shows no RPM on this board rather than a wrong number.
- **Katana 15 HX B14WEK (`1587EMS1`): @DRLOGIC01 joins the entry's credit**
  ([#176](../../issues/176), [#177](../../issues/177)) - a second owner independently
  re-confirmed the curve addresses and delivered a clean power test (0% drift, Extreme +63%).
- **New model: MSI Cyborg 15 C13WEO (`15T1EMS1`), experimental, curve verified, single fan**
  ([#173](../../issues/173), [#174](../../issues/174), [#175](../../issues/175), thanks
  @Achillesfeel) - a brand-new board absent even from msi-ec, mapped from one owner's
  exceptionally thorough report set: standard recipes confirmed per scenario (his own
  read-only captures, scenario changes verified), the `C5` Apex fourth mode recorded for the
  power test to probe, the test curve byte for byte at the shipped address, one physical fan,
  and a 16-bit tachometer pair, read from this release on. 150 models recognised.
- **MSI Vector 17 HX AI A2XWHG (`17S3EMS1`) promoted to tested** ([#171](../../issues/171),
  thanks @A7GoD) - the owner's snapshot matches the standard recipes byte for byte with a real
  Silent column, and all three hardware checks are confirmed. 37 models tested.
- **Vector A18 HX (`182LIMS1`) gains a third retail name: Raider A18 HX A9WJG**
  ([#172](../../issues/172), thanks @UzaydaGezen, who joins the entry's credit) - his capture
  is also the first on this board with a real Silent column (MSI Center 2.0.48), re-confirming
  every recipe byte and the unused battery limiter.
- **The Super Battery register (`0xEB`) is now written through its documented `0x0F` mask**
  ([#170](../../issues/170)) - the write changes only the low half of the byte and preserves
  the top bits, exactly as the Linux msi-ec driver does. On every board on record the top
  half reads zero, so nothing changes there; on boards like the Modern 14 B11MOU, whose
  firmware keeps an own flag in bit 7 of that register, the app no longer overwrites it.
- **Vector A18 HX A9WHG (`182LIMS1`) renamed "Vector A18 HX A9WHG / Raider A18 HX A9WIG",
  fan curve verified, fan RPM** ([#166](../../issues/166), [#167](../../issues/167),
  [#168](../../issues/168), thanks @bnjhdaskghsnlh, who joins the entry's credit) - a second
  owner's Raider A18 HX A9WIG runs the same board: his test curve sits byte for byte at the
  shipped addresses on both fans, both tachometers read live divisors at `0xC9`/`0xCB`, and
  his power test is the cleanest run on record for this board (1 % drift, Silent a hard cap
  at 25 % of Balanced's work, Extreme +30 %).
- **Raider GE67 HX 12U (`1545IMS1`): fan RPM enabled** ([#164](../../issues/164), thanks
  @Hobby-Schrauber-88, who joins the entry's credit) - his Fan Boost capture shows both
  tachometers as live single-byte divisors at `0xC9`/`0xCB` (~4900 rpm with boost on); at
  idle they sit below what the single-byte format can express, which is why earlier captures
  looked empty.
- **Katana GF76 11UC / 11UD (`17L2EMS1`): CPU fan RPM enabled** ([#165](../../issues/165)) -
  an owner's per-scenario dump matches the standard recipes byte for byte with a real Silent
  column, and the CPU tachometer reads a live divisor at `0xC9`; the GPU register stayed 00
  with the fan parked, so only the CPU address ships.
- **MSI Prestige 14 AI Studio C1UDXG (`14N2EMS1`) promoted to tested, curve verified, fan RPM**
  ([#156](../../issues/156), [#157](../../issues/157), [#158](../../issues/158), thanks
  @gkyrios) - his per-scenario capture matches the standard recipes byte for byte, his test
  curve sits at the shipped addresses on both fans, and his power test measures Extreme at
  +23 % while Silent does Balanced's work on much slower fans (46 vs 71 % duty, 3 C cooler) -
  the "quieter, not slower" trait, recorded in the entry. Tachometers live at `0xC9`/`0xCB`.
  36 models tested.
- **MSI Thin 15 B12UCX / B12VE (`16R8IMS2`) promoted to tested** ([#159](../../issues/159),
  [#162](../../issues/162), thanks @arcfybrr and @pushtamper-nice) - the owner's clean re-run
  measures a real Silent cap (87 % of Balanced's work at 78 vs 95 C on slower fans), and a
  second owner's capture re-confirms every recipe byte. Recorded as a board trait: Extreme
  runs slower than Balanced here, with the CPU pinned near 3.09 GHz at low temperatures - a
  clock cap under the turbo value, not thermals.
- **Alpha 17 C7VF / C7VG (`17KKIMS1`): Super Battery no longer writes the battery limiter**
  ([#151](../../issues/151)) - the owner's per-scenario capture shows `0xEB` untouched in
  every scenario including Super Battery, the same pattern as the other AMD boards, so the
  recipe drops that write.
- **Summit E14 Flip Evo A12MT (`14F1EMS1`) renamed "Summit E14 Flip Evo A12MT / Prestige 14 H
  B13U"** ([#160](../../issues/160)) - an owner's Prestige 14 H B13UCX runs the same EC
  firmware, and his capture matches the standard recipes byte for byte.
- **MSI Alpha 17 C7VF / C7VG (`17KKIMS1`) promoted to tested, curve verified, fan RPM**
  ([#152](../../issues/152), [#153](../../issues/153), thanks @Liuwins) - the first Alpha-line
  board confirmed on real hardware: his test curve sits byte for byte at the shipped addresses
  on both fans, and his power test measures a real Silent cap (89 % of Balanced's work at 76 vs
  85 C on slower fans) with Extreme at +16 % before the run tripped the 99 C safety cutoff on
  this thermally tight chassis. Tachometers live at `0xC9`/`0xCB`. 34 models tested.
- **Crosshair 15 B12UEZ / B12UGSZ (`1583EMS1`): Super Battery recipe vendor-confirmed**
  ([#154](../../issues/154), thanks @SvinoSuper, who joins the entry's credit) - a second
  owner's capture on firmware .111 matches every recipe byte with four distinct columns, and
  his Super Battery column shows the vendor writing the standard `C2`, settling the leftover
  `C4` observed in the first owner's capture as a one-off, not a board trait.
- **GF63 Thin 10U / 10SC (`16R5EMS1`) renamed "GF63 Thin 10U / 10SC / 10UC"**
  ([#86](../../issues/86)) - an owner's 10UC report runs on this firmware, with Silent audibly
  working and profile switching stable, which also makes it the first behavioural confirmation
  of the older G1 register generation. The entry stays experimental until his power test.
- **New model: MSI Crosshair 17 HX AI D2XW (`17T4EMS1`), tested, with fan RPM**
  ([#148](../../issues/148), thanks @SpeedPlayzz) - the owner's per-scenario capture from a
  machine the app did not yet recognise matches the standard recipes byte for byte with a real
  Silent column on MSI Center 2.0.48, all three hardware checks are confirmed, and his dumps
  carry live single-byte tachometer divisors at `0xC9`/`0xCB` (the Katana-family scheme, asked
  to cross-check against HWiNFO64). 149 models recognised, 33 tested.
- **Cyborg 15 B13WFKG / B2RWFKG / B2RWEKG (`15Q3EMS1`): fan curve verified, single fan**
  ([#145](../../issues/145), thanks @tenduo) - the owner's second capture sets all six sliders
  and the test curve sits byte for byte at the shipped address from the first slot, so the
  curve editor drops its unverified caution. The GPU table stayed factory through both passes,
  the owner confirms the machine has one fan and chassis teardowns agree, so the board is
  marked single-fan and the editor shows one curve.
- **MSI Cyborg 15 B13WFKG / B2RWFKG / B2RWEKG (`15Q3EMS1`) promoted to tested**
  ([#97](../../issues/97), [#140](../../issues/140), [#146](../../issues/146), thanks
  @parkisutama and @tenduo) - two owners' captures match the standard recipes byte for byte,
  and the second owner's clean power test measures the board's character: Extreme delivers
  +16 % work, while Silent keeps the fan ramp lower without capping CPU power (104 % of
  Balanced's work at near-identical temperatures) - recorded in the entry as a trait of this
  board, seen identically by both owners. 32 models tested.
- **MSI Crosshair 15 B12UEZ / B12UGSZ (`1583EMS1`) promoted to tested, with fan RPM**
  ([#142](../../issues/142), thanks @VamiCLAY) - the owner's per-scenario capture matches the
  standard recipes byte for byte with a real Silent on MSI Center 2.0.48, all three hardware
  checks are confirmed, and his dumps carry live single-byte tachometer divisors at
  `0xC9`/`0xCB` (the Katana-family scheme, asked to cross-check against HWiNFO64).
  31 models tested.
- **Vector 16 HX AI (`15M3EMS1`) renamed "Vector 16 HX AI / Raider 16 HX AI A2XWHG / A2XWIG"**
  ([#144](../../issues/144), following [#136](../../issues/136)) - the third owner's machine
  is a Raider 16 HX AI, a retail line matching his configuration exactly, on the same MS-15M3
  board. His zero-drift power test on firmware .304 also delivers the first measurement of the
  `C5` fourth mode on this board: the write is accepted and cleanly reverted, and it buys 2 %
  more work than `C4` at much higher fan speeds and 95 C - so the app's Extreme recipe stays
  on `C4`.
- **MSI Sword 17 HX B14VGKG (`17T2EMS1`) promoted to tested, fan curve verified**
  ([#139](../../issues/139), thanks @GalacticPasha) - his test curve sits byte for byte at the
  shipped addresses, and his power test shows a real Silent cap read against the run's own
  caveat: the machine is heat-limited (86 C ceiling, 17 % end-to-end drift), so Extreme and
  Balanced converge, but Silent ran first (when the machine was coolest and fastest) and still
  delivered 88 % of Balanced's work at 5 C lower CPU, with every phase reading its bytes back
  intact. 30 models tested.
- **Raider GE68 HX 14VIG / Vector 16 HX A13V (`15M1IMS2`): fan curve verified**
  ([#138](../../issues/138), thanks @dodi6161) - the owner's test curve sits byte for byte at
  the shipped addresses, so the curve editor drops its unverified caution on this board.
- **Katana GF66 11UE / 11UG (`1581EMS1`): fan RPM confirmed against HWiNFO64**
  ([#121](../../issues/121), thanks @vlf1e) - the owner's side-by-side screenshots match, so
  the tachometer addresses are owner-confirmed rather than inferred.
- **Vector 16 HX AI (`15M3EMS1`) re-confirmed on firmware .304** ([#136](../../issues/136),
  [#137](../../issues/137)) - a third owner's capture matches every recipe byte with a real
  Silent, the test curve landed at the verified addresses again, and both tachometers are
  alive; @H0tSTUff joins the entry's credit. His MSI Center's Extreme wrote `0xD2 = C4`
  rather than the `C5` recorded from the original owner's capture, so the fourth value stays
  as a detection aid that accepts both.
- **MSI Vector A16 HX A8WIG (`15MMIMS1`) promoted to tested** ([#133](../../issues/133),
  [#134](../../issues/134), [#135](../../issues/135), thanks @Matt99-sys) - the owner's clean
  power-test run shows a real Silent cap: 69 % of Balanced's work at 58 C vs 72 C on slower
  fans (3023 vs 3950 rpm), Extreme +8 % with the fans opened to ~6125 rpm, and every phase
  reading its bytes back intact at 4 % drift. The first two runs were disturbed mid-measurement
  (the repeat phase read back an eco shift) and were not scored. 29 models tested.

## [1.36.0] - 2026-08-24
### Added
- **Fan-curve speeds above 100 %** ([#115](../../issues/115), [#129](../../issues/129), also
  asked for in [#43](../../issues/43)) - the editor's speed scale now reaches **150 %**, the
  same top MSI Center's Advanced sliders and MControlCenter allow. All four views (chart,
  equalizer, deck, in action), the value table, presets and the fan sweep take the full range
  (the sweep gains a 150 % step on these boards), and the live duty readout is no longer capped
  at 100 %, so a boost reading like 120 % shows as itself. Built-in presets still never exceed
  100 % - the range above is reached only by deliberately dragging a slider there. The ceiling
  is per model in the signed database (150 % wherever a curve is supported), so a board can be
  lowered with a database update, no release needed, if one ever proves to misbehave.
  Byte-proven on the reference GE78HX: MSI Center's own Save stores 0x96 (150 %) in the curve
  table and the firmware audibly spins the fans past their 100 % level. With the cap lifted,
  the **fan-curve editor turns on for the Prestige 16 Studio / Summit E16 Flip (`1594EMS1`)**,
  whose stock top slider is a genuine 130 %.
### Changed
- **MSI Prestige 16 Studio A13VE / Summit E16 Flip A13VFT (`1594EMS1`) promoted to tested, with
  fan RPM** ([#127](../../issues/127), [#128](../../issues/128), thanks @Flo827) - one board,
  two retail names; the capture matches the standard recipes byte for byte and the power test is
  clean: Silent runs 7 C cooler on slower fans at 95 % of Balanced's work, Extreme unlocks
  +34 %. 28 models tested.
- **New model: MSI Vector A16 HX A8WIG (`15MMIMS1`)** ([#130](../../issues/130), thanks
  @Matt99-sys) - the first MS-15MM AMD board in the database, reported from a machine the app
  did not yet recognise: standard shift/fan recipes, Super Battery without a throttle register,
  the fan curve verified byte for byte at the shipped addresses, and fan RPM at `0xC9`/`0xCB`.
  148 models recognised.
- **Vector GP68 HX 13V (`15M1IMS1`): fan curve verified and fan RPM enabled**
  ([#131](../../issues/131), thanks @Fanilo-Nantenaina) - the owner's test curve sits byte for
  byte at the shipped addresses, and the tachometers use the divisor scheme its sister board
  confirmed against HWiNFO64.
- **GF63 Thin 11UC / 11SC (`16R6EMS1`): CPU fan RPM enabled** ([#118](../../issues/118),
  thanks @SrBeans) - a second owner's dumps show the CPU tachometer alive at `0xC9`; the GPU
  bytes stay empty in every capture, so only the CPU address ships. On the Raider GE68 HX /
  Vector 16 HX A13V the owner confirmed the RPM readout against HWiNFO64
  ([#104](../../issues/104)). Two new FAQ entries: the Smart App Control block on pinned
  taskbar shortcuts, and screenshots while an elevated window has focus.
- **The fan-curve comparison chips moved to their own row, with an on/off checkbox** - they
  shared the preset row, where narrow windows silently clipped them away; now they sit on a
  full-width row between the preset bar and the built-in curve tiles, every chip fits, and a
  Compare checkbox next to Zones/Tiles/Trail hides the row entirely when it is not needed.

### Fixed
- **The tray's Fan curve submenu now marks the active preset** ([#100](../../issues/100)) -
  a check lands on "Auto (stock)" or on the preset that is actually live in the EC. The fan
  byte read at the moment the submenu opens decides whether a custom curve is running at all,
  so the mark stays truthful after profile switches, and the preset is recognised by its
  points, so it is marked no matter whether it was applied from the tray or from the Fan curve
  tab; a hand-edited curve matches no preset and ticks nothing. The Fan curve tab also mirrors
  a preset applied from the tray - the picker and the chart follow, so both surfaces tell the
  same story.

### Changed
- **MSI Katana GF66 12U / Sword 15 A12UC (`1584EMS1`) promoted to tested, with a verified fan
  curve and fan RPM** ([#116](../../issues/116), [#119](../../issues/119),
  [#120](../../issues/120), thanks @messer2212 and @Error29112002) - one board behind two retail
  lines: the Katana 12UD owner's capture matches the standard recipes byte for byte and he
  confirmed all three hardware checks, while the Sword owner's dumps verify the curve addresses
  and show both fan tachometers alive at `0xC9`/`0xCB`. 27 models tested.
- **Katana GF66 11UE / 11UG (`1581EMS1`): fan curve verified and fan RPM enabled**
  ([#121](../../issues/121), [#122](../../issues/122)) - a second owner re-confirmed every
  recipe byte on firmware .107 and proved the curve addresses with a test curve; his dumps show
  both tachometers as single-byte divisors, so RPM readout is on. @vlf1e joins the entry's
  credit.
- **Katana 17 B12UCXK / B12VGK (`17L5EMS2`): fan curve verified, entry renamed**
  ([#125](../../issues/125), thanks @Dkrimz) - the B12VGK owner's test curve sits byte for byte
  at the shipped addresses. The model itself stays experimental until a clean scenario capture
  and power test.
- **MSI Raider GE78 HX 14VHG (`17S1IMS2`) promoted to tested** ([#102](../../issues/102),
  [#103](../../issues/103), thanks @OrbNRG) - the owner's capture matches the standard recipes
  byte for byte in all four scenarios, and his power test shows a working Silent well beyond the
  run's 6 % thermal drift: CPU 80 C vs 95 C, GPU 67 C vs 90 C, fans at 48 % duty vs 53-77 %, at
  92 % of Balanced's work. Fan RPM enabled at `0xC9`/`0xCB`. 26 models tested.
- **@megadude9704 joins the Raider GE78HX 13V / Vector 17 HX A14V credit** ([#115](../../issues/115)) -
  a 13VH owner re-confirmed the recipes and all three hardware checks on firmware .114. His
  request for fan-curve speeds above 100 % is recorded on the research list.
- **Experimental writes are now enabled per model, not globally.** The old switch unlocked
  every unverified machine in the database at once; the new one, shown only when the detected
  laptop is experimental, names its firmware prefix and unlocks writes for that machine alone.
  An existing consent migrates to the detected machine automatically, and a firmware change
  puts the machine back on read-only until it is consented to again.
### Added
- **Keyboard backlight and Fn/Windows swap on the Creator M14 A13VE** ([#91](../../issues/91)) -
  the owner confirmed both registers by changing them: `0xD3` steps 80-83 with the backlight
  level and `0xE8` reads 01/11 for the swap, so both maps now carry `14P1IWS1` even though
  msi-ec still lists only the sibling board.

### Changed
- **MSI Thin 15 B12UCX / B12VE (`16R8IMS2`): fan curve verified, single-fan layout, CPU fan RPM**
  ([#111](../../issues/111), thanks @arcfybrr) - the owner's test curve sits byte for byte at the
  shipped CPU address; the missing GPU half matches the single-fan Thin B12 chassis (the same
  signature as the sibling Thin GF63 12VE, and teardowns confirm one fan), and the CPU tachometer
  is live in his capture. The model itself stays experimental until a clean power test.
- **Vector 16 HX AI (`15M3EMS1`) re-confirmed on firmware .113** ([#113](../../issues/113),
  [#114](../../issues/114)) - a second owner's capture matches every recipe byte and finds the
  test curve at the verified addresses again; @mithril01 joins the entry's credit.
- **The `17S2IMS2` entry is named "MSI Raider GE78HX 13V / Vector 17 HX A14V"** - every report
  of that firmware on record comes from Vector 17 HX owners ([#32](../../issues/32)), so the
  entry now names the machines that supplied the evidence.
- **MSI Stealth 14 Studio A13VF (`14K1EMS1`) promoted to tested, fan curve verified** ([#107](../../issues/107),
  [#108](../../issues/108), [#109](../../issues/109), thanks @kltk) - the owner's capture matches the standard
  recipes byte for byte in all four scenarios, and his test curve was found byte for byte at the
  shipped curve addresses, so the curve editor is confirmed on this board. His power test shows the
  known thin-chassis pattern: under a full combined load Silent completes the same work as Balanced
  while running 4 C cooler at lower fan speed (the machine is heat-limited, so the profiles converge;
  Silent still applies the firmware's quiet-fan preset). Fan RPM enabled at `0xC9`/`0xCB`. 25 models
  tested.
- **MSI Raider GE68 HX 14VIG / Vector 16 HX A13V (`15M1IMS2`) promoted to tested** ([#104](../../issues/104),
  [#105](../../issues/105), thanks @dodi6161) - the owner's per-scenario capture matches the standard
  recipes on the three main profiles with a real Silent (`0xD4=0x1D`, MSI Center 2.0.48), and his
  power test shows the Silent cap outright: 73% of Balanced's work at 2474 vs 3364 MHz, Extreme 10%
  above Balanced, recipe bytes read back intact after every phase. On this board the vendor's Super
  Battery writes shift `0xC6` and never touches `0xEB`, so the entry carries those exact bytes
  instead of the family defaults. Fan RPM enabled at `0xC9`/`0xCB` (family scheme, owner asked to
  cross-check against HWiNFO). 24 models tested.
- **MSI Creator M14 A13VE (`14P1IWS1`) promoted to tested** ([#91](../../issues/91), thanks
  @otherpartsoftheworld-spec) - his power-test run measured Silent dropping the fan from 3571
  to 2964 rpm at unchanged throughput, with every phase reading its recipe back cleanly.
  Extreme measured equal to Balanced under the combined CPU+GPU load (clock pinned at
  ~2457 MHz), consistent with a shared package budget on this thin 14" chassis; the recipe is
  unchanged and the equality is recorded in the device table. 23 models tested.

## [1.35.0] - 2026-08-17
> **Upgrading from v1.34.0?** Install this one by hand. The release file is named
> `GhostDeck-win-x64.exe` now, so the updater in your copy cannot swap it for you: pressing
> Install reports a failed download and opens this page. That is expected, nothing is broken and
> your installed copy is left untouched. Download the file from here, and make sure the
> [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) is installed.
> Updates after this one work normally again.

### Changed
- **GhostDeck is now licensed under GPL-3.0-or-later.** Releases through v1.34.x were published under the MIT license for material the project had the right to license under those terms, and existing MIT grants to such material remain in effect; from this release the code is GPL. You may still use, study, modify and redistribute GhostDeck freely, but a modified version you distribute has to keep those freedoms and make its source available. The name and the project's visual assets are not covered by the code license, see `TRADEMARK.md` and `LICENSE-ASSETS.md`. A new `THIRD-PARTY-NOTICES.md` records where GhostDeck's hardware knowledge came from, naming the upstream files it was researched from and what was used from each; `licenses/` carries the licenses of the components bundled in the executable.
- **The download is now one small file instead of one large one.** GhostDeck used to ship with the whole .NET runtime packed inside the executable, which made it about 160 MB. It is now built framework-dependent, so the download is around 2.5 MB and updates are correspondingly quicker. In exchange the **.NET 8 Desktop Runtime has to be installed** - most machines already have it, and Windows offers the download if it is missing. The release asset is named `GhostDeck-win-x64.exe`.
- **Banners in the README are raster images now.** The generator used to convert every glyph to vector paths, which put outlines of Windows fonts in the repository; it draws text to a bitmap instead, at twice the previous resolution.

### Added
- **The battery charge limit can be any value from 20 to 100 %**, not just 60 / 80 / 100. The three presets stay one click away - they are what MSI Center offers and the only values verified on real hardware - and a fourth segment, **Custom**, opens a slider for anything in between; the custom value is remembered, so switching between a preset and your own number is one click. A line under the slider says plainly that other values are written through the same register but nobody has measured whether every firmware honours them exactly. Scenes and `--charge` accept the full range too, and a scene keeps a custom value instead of rounding it to a preset.
- **A charge limit changed outside GhostDeck is now noticed** instead of being silently wrong. Installing MSI Center resets the EC threshold to 100 %, so the battery charged to full while the app still showed the 80 % you had chosen. Every hardware sample already read that register - it was simply never compared. The app now adopts the new value, updates Status and the tray, writes it to the change log, and (opt-out, Settings → Notifications) shows an OSD toast plus a tray notification naming the old and the new limit. It deliberately does **not** write your value back: two applications fighting over one register is the kind of loop this app avoids.

### Fixed
- **Updates tab: older release entries now read at full width.** Release notes written with hard-wrapped lines rendered every wrapped line as its own paragraph, so a long entry came out as a stack of short ragged lines while an unwrapped one filled the card. An indented continuation line is now joined to the line above, the way Markdown treats a break inside a paragraph, so every past entry reads properly without editing anything already published.
- Settings → Hotkeys: the warning about shortcuts Windows refused is shown as a full-width amber note, like every other warning on a card.

## [1.34.0] - 2026-08-16
### Added
- **Fan curve page rebuilt around four views of one curve** (sub-tabs; the last one is remembered): **Chart** with a live operating point + optional trail (temperature mapped onto the node axis), audibility zones behind the plot, intent tiles (Quiet / Balanced / Cool / Max, shapes derived from the factory default), up to three comparison layers of saved presets, and a coupled points table under both charts (hover a row = halo on both nodes; click a % to type it); **Equalizer** with one fader per node and wheel nudging; **Deck** with rotary dials, live VU bars and a crossfader blending the whole curve between two shapes; **In action**, which never edits: your curve with the **last hour of real readings** drawn over it (hover a dot for its values, click to pin, or turn every label on), an airflow gauge driven by the current fan duty, and a collapsible diagnostics panel. One shared background reader (1.5 s) replaces the page's mode-only timer.
- **Fan sweep** (Fan curve → In action → diagnostics) - holds the fans at 30 / 45 / 60 / 80 / 100 % for 6 s each behind a consent dialog that names the exact addresses, records tachometers (or duty readback plus reaction time on boards without one), restores the previous curve, fan mode and profile on every exit path, and writes plain-language findings under the results. Every run is kept (the last 30) and can be re-opened and re-exported from the picker, with the firmware and app version it was actually run on. The copied report stays in English for pasting into issues; the findings are appended in your own language.
- **[docs/FAN-CURVE.md](docs/FAN-CURVE.md)** - full documentation of the Fan curve page: the curve arithmetic and why its interpolation is a model rather than a measurement, all four views, the sweep's safeguards, **how each finding is composed and where its thresholds come from**, and the page's DPI and scrolling rules.
- **Seven more UI languages** - 日本語 (Japanese), 한국어 (Korean), 中文（繁體） (Traditional Chinese, Taiwan usage), Türkçe, Tiếng Việt, Bahasa Indonesia and Italiano - 15 in total. Every one of the 612 UI strings is translated (no English fallbacks; the CI gate now checks all 15). Simplified Chinese is labelled 中文（简体） so the two Chinese entries are distinguishable. Native-speaker corrections are welcome as pull requests to `Core/Lang.cs`.
- Updates tab: each release entry gained a **Wiki** button next to Details, opening the illustrated "What's new" tour for that version on the project wiki.

### Fixed
- **Scrolling pages no longer come apart.** `TextRenderer`, which draws every label in the app, honours neither the scroll transform nor the paint clip, so on a scrolled page the cards, curves and dots moved while the captions stayed behind and content painted over the page header. The Report and Scenarios pages now draw their labels through a wrapper that carries the scroll offset, and the Fan curve page's In-action view scrolls by offsetting its own geometry, with its header painted last and off-screen controls hidden. Documented in `docs/RENDERING.md` §5.1 so the next scrolling page cannot inherit it.
- Fan curve, In action: the diagnostics panel no longer scheduled a repaint of itself on every frame (a help dot was hidden and re-shown inside the paint), the newest stored sweep is loaded when the page opens instead of showing an empty panel above its own date, a report re-exported from history carries the firmware and app version of that run rather than today's, and the results table measures its columns in pixels so translated headers stay over their numbers in every language.
- Fan curve: the second line of the page description is no longer cut in half by the sub-tab strip.
- **A keyboard shortcut Windows refuses no longer fails in silence** (#92). When another running app already owns a key combination, Windows rejects the registration - the shortcut then did nothing, with no way to tell it from a broken feature. Refused shortcuts now raise a notification once and are marked on their row in Settings → Hotkeys.
- **A fan slower than the tachometer register can express is no longer reported as ~9958 RPM** (#92). The register holds a divisor in a single byte, so the lowest speed it can state at all is 478000/255 = 1874 RPM; below that, whatever stays in it is not a reading. The plausibility ceiling is now 8000 RPM (the fastest fan ever logged on any model is 7206), so those readings show as "--" instead of an invented number.
- Fan sweep: declining the second dialog (the one naming the addresses) after accepting the first no longer leaves the machine in Balanced. Both questions are asked before anything is switched.
- Scenarios: the setting pills on a scene card get their height from the font instead of a fixed 20 px, so the text no longer sits against their edges (and no longer clips at higher display scaling).
- **A horizontal scrollbar no longer appears after clicking maximize and then restore** (Status, Scenarios, Settings, Report; reported with video in discussion #9). Nothing was actually too wide: resizing the content of a page does not make Windows Forms re-evaluate that page's scrollbars, so the extent worked out while the window was maximized survived the restore. It disappeared as soon as you switched tabs because that path forces a full layout; every page now forces one itself after it lays out.

### Changed
- New installs default to the **Ghost (light)** application icon (existing installs keep whatever icon they have chosen).
- **Model database: MSI GE66 Raider / GP66 Leopard (`1543EMS1`) now gets its Balanced profile right** (#52, thanks @krystian-pytlik). On this board our Balanced sat at a fixed 30 W power limit - the same as Silent - while MSI Center's Balanced held a moving 57-71 W, even though both write the same profile bytes. The owner's per-scenario dump had exactly one configuration byte differing between the vendor's Silent and Balanced, and a test build confirmed it by measurement: the limit became dynamic, settling at 55 W under load with ~58 W average package power. GhostDeck now writes that byte with the vendor's own values on this family. Ships through the signed model database.
- Model database: `1585EMS1` promoted to **Tested** and renamed to **MSI Creator M16 B13VF / Pulse 15 B13VGK / Katana 15 B13UDXK** - one board sold under three names, found via the report form's "Actual model" field. Byte-perfect per-scenario dumps from one owner plus all three hardware checks from another (#89, #90, thanks @Punssama and @Gangan-Lin). Fan RPM stays off for now: this board reports tachometers as 16-bit register pairs, a format the app will learn separately. Ships through the signed model database.
- Model database: MSI Pulse 16 AI C1VGKG/C1VFKG (`15P3EMS1`) promoted to **Tested**, with live fan RPM (`0xC9`/`0xCB`) and the fan curve verified on both fans - all three hardware checks plus a power test and a curve capture from the owner (#68, #84, #85, thanks @migecko). Ships through the signed model database, no app update needed.

## [1.33.0] - 2026-08-12
### Added
- **SSD temperature alert** *(opt-in, Settings → Notifications)* - an OSD toast + tray
  notification when the hottest drive stays above a chosen threshold (55-80 °C) for 30 s,
  with the same 5-minute cool-down as the CPU/GPU alert. Disk temperatures come from the
  Windows storage APIs, so the alert works on every machine, including unsupported firmware.
- **Charge-limit travel mode** (Settings → Power; CLI `--travel <days|off>`) - one click
  charges the battery to 100 % for a trip and the previous limit comes back on its own after
  the chosen number of days (3/7/14/30 in the UI, 1-90 via CLI). Any manual charge-limit
  change cancels the pending revert; ending the mode early restores the previous limit
  immediately.
- **`docs/SUPPORTED_MODELS.md` is now generated from the code.** The hidden CLI
  `--dump-supported-md` writes the whole page from the compiled model tables, and CI fails
  whenever the committed file - or the README model counters - drifts from the code, so a
  model promotion can no longer leave the docs stale.

### Changed
- **The charge limit is re-asserted a few seconds after resume** - hibernation can drop the
  EC's charge threshold on some boards; re-writing the same byte is harmless.
- **Tray temperature icons: a sleeping discrete GPU now shows `--`** instead of its icon
  vanishing - a disappearing icon read as a bug and made the neighbouring tray icons jump
  around. The dash uses a muted colour, so it is never mistaken for a good temperature.
- **Settings → Notifications: the alert groups are visually separated** and a "Restore
  defaults" button resets the whole card in one click; the travel-mode row gained an
  in-app help bubble explaining the automatic return of the previous limit.
- **Models tab: an owner-verified curve on a not-yet-tested model now reads "verified
  (opt-in)"** instead of plain "editable" - the same distinction the supported-models table
  makes, so the app and the docs tell one story.

### Fixed
- **Models tab: boards with a single fan tachometer no longer show a bogus `/0x00` GPU
  address** in the RPM column (e.g. Modern 14 C12M).

## [1.32.0] - 2026-08-11
### Changed
- **Model database:** the `158NIMS1` entry now names both machines MSI ships that board in -
  **Bravo 15 C7V and Katana A15 AI B8VG** - and gained live fan-RPM addresses (`0xC9`/`0xCB`)
  from the Katana owner's capture. Reaches existing installs through the signed model
  database, no update needed ([#80](https://github.com/wygodad/ghostdeck/issues/80)).

### Added
- **The startup EC probe says WHY there is no control instead of one generic "unsupported".**
  The app now distinguishes: the MSI WMI schema not being registered at all (fresh Windows
  installs - the message points to the one-time MSI Center installation, see
  [docs/MSI-WMI-SCHEMA.md](docs/MSI-WMI-SCHEMA.md)), a firmware that refuses the interface,
  denied access, an empty firmware answer, and a transient WMI failure - the last one is
  retried automatically for about half a minute, so one WMI hiccup at launch no longer leaves
  the app dead until a restart. Hard startup failures are recorded in errors.log, and the
  diagnostic package gained `wmi-interface.txt`: the probe verdict, schema registration and
  its source file (with signer), `MofImagePath` and the ACPI-WMI devices - the questions that
  used to take a round of scripts per report
  ([#56](https://github.com/wygodad/ghostdeck/discussions/56)).

### Fixed
- **Refresh-rate controls follow the laptop panel, not the primary display.** With an external
  monitor set as primary, the Power page listed and changed the monitor's rates instead of the
  panel's, and the same targeting fed scenes, the AC/battery auto-switch, `--refresh` and
  `--status`. All of them act on the built-in panel: among the active display paths the one whose
  connector is embedded (internal / eDP / LVDS) names the device, resolved fresh on every call so
  docking cannot stale it; with no active internal panel (lid closed, desktops) the primary
  display is used. The Power card gained a line naming the display being controlled, with the
  panel's EDID name when it reports one. The Power card and the Scenarios rate brick also follow
  display-mode switches live (dock/undock, "second screen only") instead of waiting for an app
  restart. Scenes remember WHICH physical display their rate was chosen for and skip it when
  that display is not the one being controlled - a scene saved against an external monitor
  never retunes the laptop panel after undocking
  ([#69](https://github.com/wygodad/ghostdeck/issues/69)).

## [1.31.0] - 2026-08-10
### Added
- **The power test loads the graphics chip as well as the processor.** A processor-only load answers
  only half the question: on a thin chassis it never reaches the ceiling the top profile already
  grants, so a mode above that one has nothing to show, and a budget the two chips share stays
  invisible. The discrete adapter is now loaded for the whole run, started before the first settle so
  temperatures stabilise with it going, and identical in every phase. The report header states which
  adapter it was, or that the run had the processor only, because the two cannot be compared with
  each other. Nothing is drawn and nothing is read back; if a device cannot be created the run
  continues on the processor alone. On the reference board the profiles grew *more* distinguishable:
  Extreme against Silent went from 1.82× to 1.98× once both chips were asking for power.
- **The power test measures its baseline twice.** BALANCED runs once at the start and once more at
  the end, with every other phase in between, and the repeat row is normalised to the first one - so
  its work column is the drift of the whole run. A machine that finished as fast as it started prints
  100 and the comparison stands; a run carried by heat soak or by the running order says so itself
  instead of pretending. The report gained a "Baseline check" section that spells the verdict out.
- **MSI Vector 16 HX AI A2XWHG / A2XWIG (`15M3EMS1`) is now tested**, the first model promoted on a
  measurement rather than on its owner's judgement. The power test answered all three hardware checks
  with numbers: Silent holds 84 % of Balanced's delivered work at 4728 MHz against 5432 and 56 °C
  against 69, so the Silent fan value caps power there and not just fan noise; Extreme reaches 111 %
  at 6306 MHz; and the dumps show the tachometers alive across four fan states, so real fan RPM is
  shown. Thanks to **@xulu19861102-hub** ([#74](https://github.com/wygodad/ghostdeck/issues/74)).
- **Report / verify opens on a start screen.** Three tiles say what each test answers, what it needs
  (the first two need MSI Center as an independent reference, the power test needs nothing) and
  whether it writes anything, so the choice explains itself before any wizard starts. The sub-tab
  strip gained icons and a Start segment that brings the overview back.
- **Status shows the graphics core clock next to its ceiling** ("GPU clock: 2280 MHz · 73 %"),
  read from Windows itself with no vendor software - the same interface Task Manager uses. The share
  of the ceiling is the point: a busy card sitting well under it is the firmware holding it there,
  which is exactly what a performance profile changes. A ? dot opens a bubble explaining the figure,
  and names the adapter.
- **Help bubbles you can actually read.** The circled ? next to a control now opens a themed bubble
  on click and it stays until you click again, replacing the system tooltip that styled itself and
  vanished mid-sentence. Same behaviour on Scenarios, Status and the Models table header.

### Fixed
- **Switching the UI language now updates every caption in place.** The main tab strip, the sub-tab
  bars on Status and Report and the export buttons kept the old language until a restart, because
  their captions are captured when the controls are built; a language change now rebuilds them.
- **The power test's work meter no longer drifts on its own.** The load kernel reseeds its arithmetic
  every block, so every block is identical work; before, the state carried across blocks and the
  throughput swung by up to half over a fixed cycle, which could move the work column by several
  points depending on where the steady window fell in the cycle.

### Changed
- **The thermal stop watches the graphics chip too**, now that the run deliberately heats it. A
  sensor that is not present reads zero and never trips it.
- **The consent card names both chips** and the run now takes about seven minutes (four measured
  phases plus the probe) instead of five.

## [1.30.3] - 2026-08-07
### Fixed
- **The steady window is carved out of time, not out of sample numbers.** A phase that manages
  twenty-two readings across its minute has a window of the last twenty-five seconds, roughly nine
  of them, and the ramp at the start of the phase stays out of it where it belongs.
- **A phase could run for eleven minutes instead of one.** The load loop counted samples rather than
  seconds, and each sample waits a second and then reads the controller. When a controller read
  took forty seconds the phase stretched with it, so a run that promises about five minutes took
  more than twenty while the report still claimed sixty seconds per profile. Phases are now bounded
  by the clock; a slow read costs samples, which the **n** column already reports, and nothing else.
- **The test was starving the service it reads through.** Every controller read goes via the WMI
  provider, which needs a processor to answer on, and the load was taking all of them: the phase
  that held 95 % of the machine waited up to forty-four seconds for one reading, while the phase
  that happened to hold only 89 % never waited at all. Two logical processors are now left out of
  the load. They cost the same in every phase, so the comparison is unchanged.
- **A slow controller reading was reported as "the machine was not idle".** It is the opposite:
  the test's own load causes it. It now has its own note saying so, instead of sending the reader
  hunting for other software.
- **"Copy all" on an empty change log wiped the clipboard.** The retrying copy added in 1.30.2
  accepts an empty string where the old call refused it, so an empty log replaced whatever the user
  had copied instead of doing nothing.
- **A failed clipboard copy could be drawn below the scrollable area of the page**, so the one
  person who needed to read that warning was the one who could not reach it. All three report
  wizards now reserve room for it, and it appears even when the file write failed as well.
- **Cancelling during the new idle check** ended the run by reporting a controller-read failure,
  blaming the MSI interface for something the user did on purpose.
- **A refused run still put the machine back**, writing the profile recipe, logging a change and
  flashing the overlay for a run that never touched the controller and said so.
- **A refusal verdict stayed on screen** and stacked with whatever the next attempt reported.
- **Fan RPM averages counted rejected readings as a stopped fan.** The plausibility gate added in
  1.30.1 returns 0, which already meant "stopped", so one rejected reading in a window pulled the
  printed figure down.
- **The steady window was 25 samples rather than 25 seconds**, so dropped controller reads widened
  it silently while the report still claimed a full window. The work and share figures are also
  weighted by the interval each was actually measured over, instead of counting a long starved
  second the same as a short clean one.
- **The idle check ignored the fourth-mode phase**, so contamination confined to that phase left the
  verdict green.

### Added
- **The power test checks the machine is idle before it writes anything.** Three seconds of
  measuring how busy the computer already is, and if more than 15 % of it is spoken for the run
  refuses and says by how much. Catching a busy machine up front costs three seconds; catching it
  afterwards costs five minutes of hot fans and a report that has to be thrown away. Three runs out
  of four during development were spoiled this way, one of them badly enough that Extreme appeared
  to deliver less work than Balanced.
- The warning card now says plainly to **leave the machine alone while the test runs**, which is the
  one instruction that decides whether the numbers mean anything and was missing.

## [1.30.2] - 2026-08-07
### Fixed
- **A report could silently fail to reach the clipboard.** Every report wizard copies its result and
  then tells you to paste it into a GitHub issue, but Windows refuses the clipboard outright
  whenever another program is holding it open, and that failure was swallowed. The file was still
  written correctly, the clipboard kept the **previous** report, and a paste sent the wrong run to
  an issue with nothing on screen saying so. This happened on a real report. The write now retries,
  and if it still cannot get there the page says so and points at the saved file instead of claiming
  a copy that did not happen. Applies to all three report wizards, the interim report dialog and the
  change-log window.

### Changed
- **The power test reports uneven CPU shares, not just low ones.** A shortfall shared equally by
  every phase cancels out of the ratio the table prints; an uneven one does not, and bends the
  comparison itself. A phase that got a different share of the machine than Balanced is now named
  along with how far, and which way, that pushes its work column. On the run that prompted this,
  Silent held 81 % against Balanced's 88 %, which accounts for its 65 where a clean run gives 69.
- The power-test report is written in **invariant English** throughout. On a machine with a comma
  decimal separator it was emitting "13,9 s" and "81,0 %" into an otherwise English file.

## [1.30.1] - 2026-08-07
### Fixed
- **Fan RPM could read as tens of thousands.** The tachometer register is a divisor, so catching it
  between updates (a raw value of 2) turned into 239,000 RPM in Status, in the gaming overlay and in
  a power-test report. Anything past what a laptop fan can physically do is now reported as no
  reading instead of as a number. Found by the first power-test run on real hardware ([#72](../../issues/72)).
- **The power test's GPU columns counted seconds when there was no GPU to read.** A discrete GPU
  powers down under a CPU-only load and the controller then reports its whole block as zeros;
  averaging those in produced a 34 °C graphics chip next to a 60 °C one. The GPU columns now count
  only the seconds it was awake, and a new **gpu** column says how many those were.
- **The power test assumed exactly one second between samples.** It waits a second and then reads
  the controller, so the gap is always a little more, and a slow read was reported as a burst of
  computation. Each sample now carries the measured gap and the work figure is divided by it.

### Added
- **The power test says so when the machine was not idle.** Its load threads run below normal
  priority, so anything else wanting the processor takes it first, and the comparison then describes
  that other work rather than the profiles. Every second now records how much of the machine the
  test actually had; a run that got too little, or whose sampling was held off, is called out on the
  results line and at the top of the report instead of handing over confident numbers about the
  wrong thing. A virus scanner working through a freshly downloaded file is the usual cause, and it
  cost a real run 60 % of the machine and stalled one sample for 53 seconds.
- The power-test table shows the **lowest and highest CPU clock** inside the steady window. A board
  cycling between two power states averages differently depending on where the window falls, and
  that is now visible instead of hidden ([#72](../../issues/72) shows 3400-4950 MHz in Balanced).
- The `power-test` label the report form asks for now exists, so those reports arrive labelled.

## [1.30.0] - 2026-08-07
### Added
- **Power test**, a third wizard under Report / verify (⚑), measures your profiles instead of
  asking you to judge them by ear. The same all-core load runs in Silent, Balanced and Extreme
  while temperatures, both fan duty values, both tachometers, the CPU clock and the work the
  processor actually completes are sampled every second; the last 25 seconds of each phase become
  one comparison table. Whether Silent really caps power stops being an impression and becomes a
  column. Unlike the other two wizards it needs **no MSI Center**. About five minutes, mains power
  and an explicit tick required, every address it may write listed before you start, and your
  profile restored at the end (also by Cancel).
- **Fourth performance mode, recorded and probed.** Some newer boards accept a fourth value in the
  shift register, which their MSI Center build shows as a switch inside the top scenario rather
  than as a scenario of its own. The signed model database can now carry that value per model, and
  the Power test probes it: it writes the value, reads the register back, compares two idle dumps
  taken beforehand so sensor drift can be subtracted from whatever moved with the write, runs the
  same load, then reverts and reads back again. Nothing writes it as a feature yet - this release
  gathers the evidence that would justify one.
- **MSI Stealth 16 AI+ B3WI** (`2631EMS1`) recognised, experimental
  ([#66](../../issues/66), [#67](../../issues/67), thanks @SteppinStone). The fan curve is
  hardware-verified at the shipped addresses, the fan tachometers are live so Status shows RPM, and
  its fourth shift value `0xC5` is the first one in the database. 146 models recognised.

### Fixed
- **A board's fourth shift value no longer reads as the wrong profile.** With the value recorded,
  the app reports it as Extreme, so the 3 s poll stops logging a profile change whenever the vendor
  software sets that mode.

## [1.29.0] - 2026-08-07
### Added
- **Model-database updates apply without restarting** and are checked far more often. The
  database is now fetched at every start, when you open the Models tab, and from a new
  **Check now** button in Settings → System → Updates, instead of once a day alongside the
  release check. A newer database goes live immediately: the Models tab, the tier gates, fan
  RPM and the fan-curve layout all follow without closing the app. The one exception is an open
  fan-curve editor with the switch on, where the update waits until you leave it rather than
  changing the register layout under an edit in progress.
- **Katana 15 HX B14WEK promoted to Tested** ([#63](../../issues/63), thanks
  @zajebistylukasz-beep) - the per-scenario capture matches the shipped recipe byte for byte and
  all three hardware checks are confirmed, so the model leaves the experimental opt-in. Its fan
  curve is hardware-verified on both fans ([#64](../../issues/64)) and the fan tachometers at
  `0xC9` / `0xCB` are live, so Status now shows RPM for it. 18 models tested.

### Changed
- **Tray temperature colours** now ship as brand cyan / amber / red instead of green / amber /
  red. The digits carry a dark outline, which lets the lighter, more saturated set stay readable
  on a light and a dark taskbar alike. Existing settings keep whatever colours they hold; the
  "Default colours" button applies the new set.

### Fixed
- **The unassigned-hotkey placeholder showed Polish text in every language.** Settings → Hotkeys
  now says "(none)" in the language you picked.
- **Scene cards** kept a fixed gap under the scene name instead of squeezing the chips against it
  once a card carried two rows of them.

## [1.28.0] - 2026-08-05
### Added
- **Temperature in the notification area** ([discussion #9](../../discussions/9), thanks
  @its475) - optional CPU and GPU readouts as their own tray icons, next to the profile
  ghost. Two separate icons because a tray icon is 16x16 px at 100 % scaling: room for two
  bold digits, not for two values. Both are off by default and each can be enabled on its
  own in Settings → System, card "Temperature in the tray", together with the warning/hot
  thresholds (default 70 °C / 85 °C) and the three colours. The card appears on recognised models
  and on any machine currently reporting a CPU temperature. Note: Windows puts new tray icons in
  the overflow area at first, so drag them onto the taskbar to keep them in sight.
- **Settings can always open on Start** - an option for people who prefer the dashboard as
  the entry point every time instead of returning to the sub-tab they left. Settings → General,
  card "Navigation"; off by default.
- **Clicking the tab you are already on resets the page** - Settings goes back to Start,
  Status back to its first sub-tab, so there is a one-click way home from anywhere.

### Fixed
- **Horizontal scrollbar in Settings on smaller screens**
  ([discussion #9](../../discussions/9)): switching to a sub-tab whose strip did not fit
  pushed a scrollbar onto the whole page. The strip now falls back to icons only when it cannot fit, keeping the label on the tab
  you are on and expanding the one under the cursor in place. At the minimum window size the
  full strip does not fit in 7 of the 8 languages (Chinese is the only one that does), so this
  affected everyone with a narrow window, not just one language.
- **Scenarios and Report drew in the wrong place after scrolling** - both pages positioned
  their content in client coordinates while the scroll offset had already been applied, so
  cards and buttons landed shifted (and could overlap) once the page was scrolled.
- Gaming overlay: the rounded border path was not released after painting.

### Changed
- **One WMI session instead of one per call** - every EC read/write used to open its own
  connection to the MSI WMI interface, several times per 3-second tick for the life of the
  process. The session is now created once and shared. Any failure drops it and retries on
  a fresh one, so a WMI provider restart or waking from sleep still recovers by itself.
- **Memory** - the Status page's offscreen buffer (~6 MB at 1600x980) is released when the
  page is hidden and re-rendered on demand, and the translation tables are built in chunks
  so the JIT no longer has to hold one enormous method.
- **Tray mouse-wheel actions are now opt-in on new installs** - the feature needs a
  system-wide mouse hook, so every mouse event in Windows passes through it. Existing
  settings are untouched; Settings → System → Tray menu turns it on.

## [1.27.0] - 2026-08-04
### Added
- **Modern 14 C12M promoted to Tested** ([#61](../../issues/61), thanks @ping-myildirim) -
  all three hardware checks confirmed on real hardware, and the fan curve is
  hardware-verified as a single-fan board ([#60](../../issues/60)): the test curve sits
  exactly at the shipped CPU table, the GPU table is a no-op, and the CPU fan RPM register
  is live. 17 models tested.
- **Model support without waiting for a release** - the app now checks (on the existing
  daily check, same opt-out) for a **digitally signed model database** published in the
  repo and uses it from the next start when it is newer than the built-in tables. A newly
  verified model or fan curve can reach every user the same day. Safety first: the file is
  signed with a key that exists only on the maintainer's machine (ECDSA P-256), the
  signature is re-checked on every load, an older file is never accepted (anti-rollback),
  and anything invalid silently falls back to the built-in tables - a bad download can
  never break the app. Settings → System → Updates shows the database version in effect.

## [1.26.0] - 2026-08-04
### Added
- **Cyborg 15 A13VF hardware-verified** ([#57](../../issues/57), thanks @M-Essa11) - the
  `15K1IMS1` entry now covers the A13VF explicitly: all hardware checks confirmed on real
  hardware (including the classic Silent cap that MSI Center 2.0.7x no longer offers) and
  live fan RPM. Note for reporters: MSI Center 2.0.72 on this model ships only 3 scenarios -
  its "Silent" is the super-battery state.
- **Fn / Windows key swap** - swap the two keys in hardware on boards where msi-ec documents
  the `fn_win_swap` register (162 firmware prefixes; bit 4 at `0xBF` or `0xE8` with a
  per-family direction flag). A "Keyboard layout" card in Settings → System (shown only on
  mapped boards) picks which side the Fn key sits on; the setting lives in the EC itself, so
  it survives reboots. CLI: `--fnswap left|right`.
- **Screen brightness in scenes** - a scene can now set the internal panel's brightness
  (5-100 %, plain Windows WMI, driver-free), so "Gaming" can mean 80 % and "Travel" 25 %.
  Also available as `--brightness <0-100>` in the CLI; both work on any laptop, supported
  or not (external monitors are out of scope).
- **Windows-key lock** - blocks both Windows keys so a game never loses focus to an
  accidental Start menu: a brick on the Scenarios tab, a scene field, a hotkey shipped as
  `Ctrl+Alt+F8` (disabled by default) and `--winlock on|off` in the CLI (needs the running
  app). A low-level keyboard hook, no EC involved, works on any laptop. Fine print: Win+L
  is blocked too while active, Ctrl+Alt+Del never is, and a **panic reset always lifts the
  lock**.
- **Scene schedule** - different settings for work hours, nights and weekends: rules
  (weekdays + a time window, overnight ranges allowed) apply a scene when the window starts.
  Edge-triggered by design - a manual change inside a window is respected; the active window
  also applies at startup and after waking across a boundary. First matching rule wins;
  managed in Settings → Power with a per-rule editor dialog.
- **Battery-level rules** - e.g. below 30 % switch to Super Battery, above 80 % back to
  Balanced. Two slots (below / above), each with a threshold and an action (any profile or
  scene). Direction-aware: the lower rule fires only while discharging, the upper one only
  while charging, once per crossing (re-armed 3 pp past the threshold) - so it never fights
  you or the AC/battery auto-switch.
- **HDR as a scene field** - a scene can switch HDR (advanced color) on or off, so "Gaming"
  or "Movies" turns it on and "Work" turns it off. Also `--hdr on|off` in the CLI. Windows
  DisplayConfig API - the row only shows on HDR-capable displays.
- **Touchpad switch** - enable/disable the precision touchpad from a scene, a Scenarios
  brick, a hotkey (`Ctrl+Alt+F9`, disabled by default) or `--touchpad on|off`. Device-level
  (the same thing Device Manager does), so it works on any laptop; the hotkey and a panic
  reset always re-enable it, and the hint says so.
- **10 new experimental models from the weekly msi-ec sync** ([#59](../../issues/59)):
  Venture 14 AI A2HMG, Prestige 14 Flip AI+ D3MTG, Stealth 15M B12UE, CreatorPro
  Z16HXStudio B13V, Modern 15 H B13M, Cyborg 15 B13WFKG/B2RW, Venture A15 AI, GV62 8RD,
  Creator 15 A11UE and GE76 Raider 10UG - recognition grows to ~145 firmware ids
  (129 experimental). Four G1-era prefixes without a documented Silent fan value stay out
  (our Silent/Balanced detection needs it).
- **Scene cards show their settings as chips** - every setting the scene touches is its own
  small pill (the profile pill highlighted), pills wrap to extra lines and all cards in the
  grid share the tallest card's height - the whole scene is visible at a glance instead of
  a truncated sentence.
- **Gear shortcut on the Scenarios tab** - a small gear between the profile tiles and the
  bricks jumps straight to Settings → General → "Scenarios tab" and highlights that card
  with a colored frame for a while, so the "what is visible here" switches are easy to find.
- **CLI catch-up** - the command line now covers everything the recent releases added:
  `--refresh <hz|max>` (panel refresh rate, any machine), `--charge <60|80|100|off>`
  (battery charge limit), `--fanboost on <seconds>` (a one-off auto-off timer, 10-7200 s,
  needs the running app), `--diag [path.zip]` (the one-zip diagnostic package, headless -
  works even when the UI won't start), and a much richer `--status` JSON: battery percent /
  charging / minutes left / wear, per-disk temperatures, charge limit, keyboard-backlight
  level, webcam state, Fn-key side, Windows-key lock, HDR, touchpad and a `telemetry` flag
  on monitoring-only boards (one-shot `--status` now reads the vendor WMI blocks there too).

### Fixed
- **Segmented buttons never squeeze their labels against the edges any more** - every
  segmented control now enforces a minimum width of its widest label plus breathing room
  (seen on "Fn on the left/right" and the Hz picker in Settings → Power → Display).
- **Scene editor window widened** (520 → 600 px) - long row labels no longer run into the
  value combos.

## [1.25.0] - 2026-08-01
### Added
- **Vector A18 HX A9WHG (`182LIMS1`) promoted to Tested** ([#54](../../issues/54), thanks
  @Skullkidsrevenge) - all three hardware checks confirmed on real hardware (Silent quieter,
  Extreme ramps up, switching stable in daily use).
- **Raider A18 HX A7VIG (`182KIMS1`) fan curve hardware-verified** ([#55](../../issues/55),
  thanks @afk789) - the owner's wizard capture shows the MSI Center test curve exactly at the
  shipped table addresses (CPU `0x72`, GPU `0x8A`), so the editor loses its "addresses
  unconfirmed" caveat on this board.
- **Scenes** (roadmap #21) - one-click macros over the existing controls. A scene can set any
  combination of: profile, fan-curve preset, display refresh rate, gaming overlay, charge
  limit, keyboard-backlight level, webcam and Fan Boost - each field is optional, so a scene
  only touches what you picked. Run a scene from the new Scenes section on the Scenarios tab,
  the tray menu, a per-scene global hotkey, the tray-icon scroll wheel, or the command line
  (`--scene "Name"`). Ships with a one-click "Add example scenes" starter set (Gaming / Work /
  Travel - plus a "Current setup" scene frozen from the machine's state at that moment, so
  one click brings everything back after trying the examples). Applied in a safe order
  (profile first, then the curve), logged as one change-log entry with a summary, one OSD
  toast.
- **Tray-icon mouse actions** (roadmap #23) - the tray icon now answers to more than a left
  click: **scroll wheel** switches profiles (or scenes, or keyboard-backlight level), **middle
  click** toggles Fan Boost by default, and all three - left, middle, wheel - are configurable
  in Settings → System → Tray menu (profiles, Fan Boost, overlay, panic reset, show state, or
  opening any tab). Fast wheel spins are coalesced: the target is previewed on the OSD and
  written once when the wheel rests.
- **Keyboard-backlight level** (roadmap #26) - off / low / mid / high on models where msi-ec
  documents the EC brightness register (82 firmware prefixes, mostly single-colour keyboards;
  per-key RGB boards are controlled by SteelSeries software instead and are not covered). A
  segmented brick on the Scenarios tab, a cycle hotkey (off → low → mid → high) shipped as
  `Ctrl+Alt+F6` but disabled by default, a scroll-wheel mode, `--kbd <off|low|mid|high>` in
  the CLI, and a scene field. The state follows the laptop's own Fn key.
- **Webcam switch** (roadmap #27) - the same EC-level switch the Fn camera key flips: off
  means the camera drops off the USB bus entirely, below Windows privacy settings. A toggle
  brick on the Scenarios tab, a hotkey shipped as `Ctrl+Alt+F7` (disabled by default),
  `--webcam on|off` in the CLI and a scene field. Plus an advanced **hard camera block**
  (Settings → System → Privacy) with an amber warning and an inline confirm step: while
  active, neither the Fn key nor the switch can re-enable the camera. A panic reset lifts
  the block and re-enables the camera, so there is always a one-key way back to stock.
- **Scenarios tab grows up** - a panel refresh-rate switch (pure Windows display API, works
  on any laptop) and a red **panic-reset button** join the quick-control bricks; the grid
  moves to three columns on wide windows; every element there - each brick and the whole
  Scenes section - can be hidden in Settings → General → "Scenarios tab"; and each scene
  card carries its own action buttons (run / move up / move down / edit / delete, with a
  click-again-to-confirm delete instead of a popup).
- Settings → Power → Display now shows the **current panel refresh rate** plus a manual
  "Change now" picker, and the Start dashboard's Power tile carries the live rate too.
- **EC live view** (default hotkey `Ctrl+Shift+E`, also a button in the hidden EC test
  dialog; rebindable or disable-able in Settings → Hotkeys) - a read-only window with the full 256-byte EC dump refreshed every 1.5 s: bytes
  that just changed glow amber and every change lands in a log as `0xF3: 80 → 82`. Built for
  model support - press an Fn key (backlight, camera, fans) and see immediately which EC
  register reacts, no diagnostic zips to compare by hand.

### Changed
- The Raider GE76 `17K4EMS1` entry is now named **"Raider GE76 12UE / 12UGS"** - the same
  MS-17K4 board ships under both names ([#47](../../issues/47), thanks @moragab1993).
- Documented why laptops with **per-key RGB keyboards** get no backlight control: their five
  brightness levels live inside the keyboard's own controller, invisible to the EC, to HID and
  even to SteelSeries' own software, which has no brightness control either. Measured on real
  hardware and written up in `docs/LIGHTING.md` together with the protocol that *is*
  confirmed on those keyboards, so the question does not have to be reopened.

## [1.24.1] - 2026-07-29
### Added
- **Fan Boost can switch itself off** ([#51](../../discussions/51), thanks @cesarcamps) -
  Settings → Power → "Turn Fan Boost off automatically after": 30 s, 1, 2, 3, 5, 10 or 15
  minutes, or any custom value up to two hours (off by default). The countdown starts whenever
  Fan Boost goes on - tray, hotkey, the Scenarios tile or the command line - and when it
  elapses the fans go straight back to whatever the active profile or curve was doing, with an
  on-screen note and a change-log entry. Turning Boost off by hand cancels the timer.
- **Temperature readings on laptops without MSI's EC interface** ([#48](../../issues/48),
  thanks @SavAlexander) - a few MSI models ship firmware that does not implement the EC
  control interface at all (proven on a Delta 15 A5EFK: the owner extracted the BIOS and the
  interface GUID is absent from the firmware tables). GhostDeck used to be completely dead on
  such machines. It now falls back to MSI's own WMI sensor blocks and shows **live CPU/GPU
  temperature** on the Status tab and in the overlay, with a plain explanation that profiles,
  fan curves and the charge limit are unavailable on that firmware. Read-only, no driver.
- **Custom fan curves survive a reboot** ([#49](../../discussions/49), thanks @inokra) - the
  EC resets to its factory fan mode on every cold boot, so a custom curve always needed
  re-enabling by hand. A new opt-in switch (Settings → Power → "Restore fan curve after wake /
  at startup") makes GhostDeck remember the curve that was active - a preset or a manual one
  from the editor - and re-apply it a few seconds after startup and resume, with a change-log
  entry each time. Profile restore also re-asserts its state now even when the EC happens to
  boot into the same profile.
- **Status sub-tabs got icons** - Charts / History / Gaming / EC bytes / Change log now carry
  the same icon style as the Settings sub-tabs.
- **One-click diagnostic package** (Settings → System → Diagnostics) - a single zip with a
  read-only EC dump (or the exact error it produced), settings, the change history and
  errors.log; everything a bug report keeps asking for, attached in one file. No personal data
  lives in any of these files.
- **Battery health panel** (Settings → Power) - design capacity vs full-charge capacity,
  wear % and charge cycles, read straight from Windows' battery WMI classes; the natural
  neighbour of the charge limit.
- **Estimated battery time** - while discharging, the tray tooltip shows Windows' own
  "~2 h 40 min left" estimate, a new box on Status → Charts shows it too, and a new optional
  overlay metric puts it in the HUD during gaming.
- **Storage panel with per-disk S.M.A.R.T. temperature** - Status → Charts lists every
  physical disk with its name, used/total space (with a usage bar) and live S.M.A.R.T. temperature (no kernel driver; the hottest
  disk also available as an optional overlay metric); NVMe drives can throttle during long
  sessions.
- **Every Settings card now has an icon** and the Backup card moved to the left column of
  System.
- **Raider A18 HX A7VIG (`182KIMS1`) promoted to Tested** ([#50](../../issues/50), thanks
  @afk789) - per-scenario capture matches the shipped map, all three hardware checks passed,
  and fan-RPM readout is enabled. That's **15 tested models**.
- **GP66 Leopard 11UG / GE66 Raider (`1543EMS1`): fan curve verified and RPM enabled**
  ([#52](../../issues/52), [#53](../../issues/53), thanks @krystian-pytlik) - the owner's test
  curve was found byte-for-byte at `0x72` / `0x8A`, so the editor's "unverified" tag is gone.
- **Raider GE76 12UE (`17K4EMS1`) promoted to Tested, fan curve verified**
  ([#45](../../issues/45), [#47](../../issues/47), thanks @moragab1993) - the per-scenario
  capture matches the shipped register map, the owner's test curve was found byte-for-byte at
  `0x72` / `0x8A`, and fan-RPM readout is enabled (`0xC9` / `0xCB`).

### Fixed
- **Super Battery on the A18 HX boards no longer writes a register MSI Center leaves alone**
  ([#50](../../issues/50), [#54](../../issues/54)) - two independent captures (Raider A18 HX
  A7VIG and Vector A18 HX A9WHG) show `0xEB` staying at 00 in Super Battery on those AMD
  boards, so GhostDeck now mirrors MSI Center exactly and skips that write.
- **Buttons react to the mouse again** - outline-style buttons (Details in the release list,
  Try again, backup buttons and others) had no visible hover state on the dark theme; they now
  highlight under the cursor.
- **A clearer message when the EC cannot be read** ([#48](../../issues/48)) - the capture
  wizard used to end with a bare "Details: Unsupported". It now says what actually happened
  (the firmware refused the request) and points to reporting the model, with separate wording
  for access-denied and for machines without MSI's WMI interface at all.

## [1.24.0] - 2026-07-28
### Added
- **Crosshair 16 HX AI D2XW (`15P4EMS1`) promoted to Tested, fan curve verified**
  ([#43](../../issues/43), [#44](../../issues/44), thanks @Harsh3456D) - a clean per-scenario
  EC capture confirmed the shipped register map (shift `0xD2` C2/C1/C4, super-battery `0xEB`),
  the wizard located the owner's test curve at exactly `0x72`/`0x8A`, and all three hardware
  checks passed.
- **Releases are digitally signed** - starting with this version, the `GhostDeck.exe`
  published on GitHub carries an Authenticode signature ("WYGODA DAWID FENIX INSPIRE", Azure
  Artifact Signing, RFC 3161 timestamp). Check it under file Properties → Digital Signatures;
  the release pipeline refuses to publish an unsigned or wrongly-signed file. This also means
  SmartScreen "unknown publisher" warnings will gradually disappear as reputation builds.
- **Settings reorganized into sub-tabs** - the one long two-column page is now split into six
  groups (General / Power / Notifications / Gaming / Hotkeys / System) behind an icon strip
  like the Status tab, plus a **Start page with a tile per group** for quick orientation.
  GhostDeck **remembers which sub-tab you were on** and reopens Settings right there, even
  after an app restart. Display settings (refresh-rate switching) got their own card next to
  Power.
- **The Settings Start page is a dashboard** - every tile carries a live third line with the
  group's current values (charge limit and refresh rates, alert threshold, overlay state and
  metric count, enabled hotkeys, autostart and update check) plus an on/off dot; the Gaming
  and Notifications tiles get a **quick master switch** right on the tile; a **status header**
  shows the laptop model, support tier, firmware and app version, and turns into a clickable
  **"new version available" chip** when the daily check finds a release; a **"What's new in
  vX"** link opens Updates with the current version's notes already expanded.
- **Release notes readable inside the app** - clicking a release in Updates → Release history
  expands its full formatted notes inline (section headers, bullets, bold; click again to
  collapse), the old "Details" link is now a proper button that opens the release on GitHub,
  each entry shows its **download count**, and the list covers the **last 20 releases**
  (was 5 with two-line previews only).

### Fixed
- **The top bar always shows where you are** - pages opened from icon-only buttons (Report,
  Updates, or any tab collapsed to an icon via Settings → Interface) left nothing highlighted
  in the strip; the active icon now gets an accent frame and accent glyph.
- **Updates tab recovers after connection loss** - a failed fetch used to show the error once
  and never load again, even after the internet came back. The tab now retries when you open
  it again, the error message has a "Try again" button, and a background re-check runs every
  30 s while the tab stays open.
- **Settings always show the current state** - switching the language from the tray menu or
  the theme from the header button left the Settings page showing the old values; the page now
  syncs itself whenever it is shown or the app state changes.
- **A failed hardware read no longer crashes the app** - the gaming overlay refreshed the EC
  every second with no error handling, so one refused WMI call (provider restart, sleep/resume,
  shutdown) was enough to raise a .NET "unhandled exception" box. The overlay now keeps the last
  reading and tries again on the next refresh, and a last-chance handler catches anything else
  and writes it to `%AppData%\GhostDeck\errors.log` instead of showing a dialog.
- **A switched-off overlay no longer reads the hardware** - turning the gaming overlay off only
  hides its window, and the 1 s sampling timer kept running with it, so the EC was polled every
  second for the rest of the session. The timer now follows the window's visibility.

## [1.23.1] - 2026-07-27
### Changed
- **Thin GF63 12VE: fan-curve addresses verified** ([#22](../../issues/22)) - the owner confirmed
  this is a single-curve board (MSI Center exposes one fan slider, the CPU fan) and the test
  curve was found at the shipped `0x72`, so the editor's "unverified" tag is gone.
- **Single-curve boards get a single-curve editor** - on models with one controllable fan curve
  (currently the Thin GF63 12VE) the Fan curve tab shows one full-width plot instead of a dead
  GPU graph, and the dead GPU tables are never written to the EC.
- **Fan-curve wizard reports each fan separately** - finding only the CPU test curve now says
  exactly that (with the located address) instead of a blanket "not located", so single-fan
  models verify cleanly ([#22](../../issues/22)).

## [1.23.0] - 2026-07-26
### Added
- **Seven more models verified on real hardware** - thank you, reporters! Thin GF63 12VE
  ([#21](../../issues/21), incl. fan-RPM readout), Titan 18 HX Dragon Edition
  ([#23](../../issues/23) / [#24](../../issues/24), incl. RPM and a verified fan curve),
  Bravo 15 B7ED ([#25](../../issues/25)), Bravo 17 C7VE/D7VFK ([#40](../../issues/40) /
  [#41](../../issues/41), verified fan curve), GF63 Thin 11UC/11SC ([#30](../../issues/30)),
  Katana GF66 11UE/11UG ([#34](../../issues/34)), Pulse/Katana 17 B13V/GK
  ([#38](../../issues/38) / [#39](../../issues/39), verified fan curve). Fan-curve addresses
  also verified on the Cyborg 15 A12VF ([#29](../../issues/29)) and the Bravo 15 C7V
  ([#27](../../issues/27)); the AMD Bravos drop the no-op super-battery write (no `0xEB`
  register on those boards, same as the Crosshair). That's **12 tested models** now.
- **FPS & frametime of any game, driver-free** - a private ETW session listens to Windows' own
  `Present` events (the same source Intel PresentMon uses): no DLL injection, nothing touches the
  game, anti-cheat-safe. New **FPS** and **Frametime** overlay metrics (FPS on by default), and
  the monitor runs only while the overlay or the new Gaming tab is open - zero idle cost.
- **Status → Gaming sub-tab** - live FPS / frametime / 1% low / stutter boxes, a 60 s frametime
  chart with stutter markers and a median line, plus a card with the last game session.
- **Game-session report** - when a game exits: a borderless summary popup (game, duration,
  avg FPS / 1% low / max temp / fan RPM, frametime sparkline with stutter dots) pairing the FPS
  stats with the EC data that only GhostDeck sees, plus a change-history entry. The popup can
  **save itself as a PNG**, **export the session data as JSON/CSV** or jump to Status → Gaming;
  it never steals focus, can be **dragged anywhere**, and hides after a configurable time
  (Settings → Notifications: 20-60 s or "until closed") - any interaction pins it until the ✕.
- **Saved game sessions** - the last 5-50 sessions (Settings → Notifications, default 10) are
  kept on disk; Status → Gaming gets a **session picker** (newest first) with per-session
  **JSON/CSV export**.
- **History niceties** - the FPS chart is now always present (with a hint explaining it fills
  while a game runs), and hovering any History chart shows a translucent **value bubble** at
  the cursor; the frametime chart on Gaming got a legend.
- **Restore profile after wake** *(opt-in, Settings → Power)* - some ECs wake from sleep or
  hibernation in Super Battery on their own; this option re-asserts the profile you chose a few
  seconds after resume and at app start (skipped while AC/battery auto-switch is on).
- **FPS in History** - a fourth chart on Status → History and an `fps` column in the CSV/JSON
  export (`-1` = no reading). `--status` (CLI) now also reports `fps`, `frameTimeMs` and `game`.
### Fixed
- **Export button on Status → History grew a few pixels on every chart refresh** (its measured
  size fed back into itself); it is now measured against the DPI-aware canvas, which also keeps
  the label intact at 125-150% display scale.

## [1.22.0] - 2026-07-15
### Added
- **Refresh-rate auto-switch** (Settings → Power, opt-in): pick a preferred display refresh
  rate for AC and for battery (only modes your panel reports are offered) and GhostDeck applies
  it on every plug/unplug, with an OSD toast and a change-history entry. Pure Windows display
  API - no EC involved - so it works on **every** model, including unrecognised firmware
  ([#18](../../discussions/18), thanks @alibi90). `--status` now also reports `refreshHz`.
### Fixed
- **History Export button clipped** at 125-140% display scale (sizing now uses the control's
  DPI-aware preferred size).
- **Models intro said "1 tested"** regardless of reality - the count now comes live from the
  model table; the whole Models tab is also translated into all 8 languages (it was EN/PL only).

## [1.21.0] - 2026-07-15
### Added
- **Fan-curve presets** (Fan curve tab): save the current curve under a name, switch between
  presets from the editor or straight from the tray menu, rename/delete, and **export/import**
  a preset as a JSON file. A **Share…** button opens a prefilled GitHub Discussion so you can
  post your curve for others with your model/firmware attached (nothing is sent automatically).
- **Per-profile fan curve**: assign a preset to Balanced / Extreme / Super Battery and it is
  applied automatically on every profile switch made through GhostDeck (hotkey, tray, panel,
  AC/battery auto-switch). Silent deliberately stays stock - its power cap lives in the same
  EC byte a curve needs. Panic reset and profile changes made by MSI software never apply presets.
- **History sub-tab on Status**: local charts of CPU/GPU temperature and fan duty over the last
  5-60 minutes, fed by a background sampler every 3 s. Memory-only by design: nothing is written
  to disk and nothing leaves the machine.
- **Command-line interface**: `GhostDeck.exe --profile Silent`, `--cycle`, `--fanboost on|off`,
  `--overlay on|off`, `--curve <preset|auto>`, `--panic`, `--status` (JSON). Commands go to the
  running app (same safety gates as the UI) or run one-shot against the EC when it isn't running.
  Made for Task Scheduler, Stream Deck and scripts; exit codes 0/1/2.
- **History crosshair**: a tracking line with per-series dots and a "selected · now" value
  readout on the history charts; the fan RPM chart keeps at least 500 RPM of headroom.
- **History export**: the visible history window (time, profile, temps, fan duty, RPM, CPU load)
  can be saved as **CSV or JSON** for external analysis - a plain local file, nothing leaves
  the machine.
- **CLI reference**: full command documentation with the `--status` JSON schema and automation
  recipes in [docs/CLI.md](docs/CLI.md).
- **MSI Cyborg 15 A12VF promoted to Tested** - owner-verified report with full per-scenario
  dumps, fan RPM enabled at `0xC9`/`0xCB` ([#19](../../issues/19), thanks @hengeleng10-tech).
- **"Thanks" column on the Models tab**: the GitHub user whose report/verification backs each
  tested model, linking to their issue.
### Fixed
- **Updates tab horizontal scrollbar** that could appear even though everything fit the window.

## [1.20.0] - 2026-07-14

## [1.20.0] - 2026-07-14
### Added
- **Settings export / import** (Settings → Backup): save all preferences (colours, hotkeys,
  rules, overlay, alerts) to a JSON file and restore them after a reinstall or on another
  machine. Machine-specific state (firmware guard, window position) is kept local.
- **Temperature alert** (Settings → Notifications, off by default): an OSD toast and a tray
  balloon when the CPU or GPU stays above a chosen threshold (80-100 °C) for a chosen time
  (5-60 s), with a 5-minute cool-down between alerts and an entry in the change history.
- **Panic reset hotkey** (default Ctrl+Alt+F10): one press returns the machine to a safe
  stock state - Fan Boost off, Balanced profile, fans back on the automatic curve.
- **Alert threshold test steps** 70/75 °C so the temperature alert can be tried out without
  heating the laptop up first.
- **Adjustable OSD display time** (Settings → Notifications, 1-15 s, default 3): how long the
  on-screen toasts stay visible; the temperature alert always stays up at least 5 s.
### Changed
- **Internal source reorganization**: files grouped into `Core/` (hardware + app logic),
  `UI/` (tabbed window, pages, shared controls) and `Forms/` (standalone windows); the
  116 kB `MainPages.cs` split into per-class files; the dead pre-tabs settings dialog
  removed. No functional changes.

## [1.19.0] - 2026-07-13
### Added
- **Fifth application-icon style**: the dark-style cyan ghost on the light tile
  (Settings → Application icon).
- **"Start over" buttons in both report wizards** - a capture run in the wrong MSI Center
  state can now be repeated without restarting the app ([#9](../../discussions/9)).
### Changed
- **Scenario tiles restyled** like the ghostdeck.dev cards: a soft inner glow on the active
  profile with an outlined ACTIVE chip, a subtle SELECT hint on the rest.
- **Uniform feature bricks.** Charge limit and AC/battery auto-switch moved into the same
  style of boxes as Fan Boost and Gaming overlay - one consistent block per feature.
- **Header layout**: the GhostDeck wordmark moved to the left of the tabs, and the
  tested/experimental badge now sits in the header next to the version (instead of on
  each page).
- **Subtle background grid** on every tab, matching the ghostdeck.dev page texture.
- **New "Interface" settings section**: the background grid can be turned off, and every main
  tab can individually be moved out of the tab row into an icon-only button on the right of
  the header (e.g. keep Models one click away without it occupying the tab row).
- **Status tables** now use the change-log colour language (muted labels, accent keys,
  per-fan colours in the live curve table), and the full-log window colours its source column.
- **Charts row justified**: the five gauges and the metric boxes under them spread across the
  full content width instead of hugging the left edge.
### Fixed
- **Tabs are clickable across their full height**, not only on the text/icon line.
- **First-show flashes and sluggish tabs eliminated at the source.** The one-time white flash
  per tab was the native handle-creation storm; the window is now pre-built hidden shortly
  after startup (all pages and their controls created off-screen), and closing the window
  hides it instead of destroying it - so reopening and every tab switch is instant.

## [1.18.1] - 2026-07-13
### Added
- **Application icon choice** (Settings → Appearance): GhostDeck logo, ghost on a dark rounded
  tile (new default - crisper in the taskbar and title bar, with rounded corners), ghost on a
  light tile, or the classic pre-1.18 gauge. The tray icon keeps following the active profile
  colour in every style ([#9](../../discussions/9)).
- **"Send feedback" can be hidden** from the tray menu (Settings → Tray menu)
  ([#9](../../discussions/9)).
### Fixed
- **Autostart survives moving the exe.** The scheduled task stores the exe path from the moment
  autostart was enabled, so moving `GhostDeck.exe` (e.g. into Program Files) silently broke
  autostart; the app now re-points the task at its current location on every start
  ([#9](../../discussions/9)).
- **Clicking overlay checkboxes no longer lights up the Position dropdown** - the combo showed a
  solid selection highlight when it merely received focus ([#9](../../discussions/9)).
- **Overlay "Limit" metric now shows OFF** when the battery-charge limit is not managed by the
  app, instead of keeping the last percentage ([#9](../../discussions/9)).
- **Shortcut capture boxes are theme-aware** - they had a glaring white system border in dark
  mode; now they use the theme border (accent when capturing) ([#9](../../discussions/9)).
### Changed
- **Status tables restyled.** The EC profile-byte matrix now uses a cleaner per-profile row wash
  with a coloured left edge (and a cyan edge on the active profile); the byte legend, live
  fan-curve table, change-log and the Charts detail card now use alternating row shading for
  easier reading.
- **Update download bar.** During an in-app update the progress now shows as a "Downloading… X%"
  label above a rounded progress bar (the Install/Check buttons hide while it runs).
- **Fan-curve charts** now draw a translucent gradient fill under the curve and a vertical
  guide line at every node, matching the ghostdeck.dev look.

## [1.18.0] - 2026-07-13
### Added
- **In-app updates.** The Updates tab can now download and install a new release directly: an
  *Install vX.Y.Z* button appears when a newer version is found, with a progress bar; the app
  restarts itself on the new version (the previous exe is kept as `.bak` and cleaned up on the
  next start). Falls back to opening the releases page if the download fails
  ([#9](../../discussions/9)).
- **"Restore default colors"** button under the profile colours in Settings.
- **Brand icon set.** New ghost logo everywhere: application/taskbar/window icon, tray icon
  (ghost on the profile-coloured tile), and a GhostDeck wordmark in the header. Icon vector
  sources live in `assets/icons/*.svg`.
### Changed
- **Full ghostdeck.dev visual refresh.** The dark theme now matches the website palette
  (near-black background, neon-cyan accents for indicators, blue fills for buttons/toggles/
  sliders so white text stays readable); the light theme accent moved from purple to blue.
  Dark mode is now the default for new installs.
- **New scenario icons** (feather / scales / bolt / battery) and new default profile colours
  (blue / amber / pink / green).
- **Status gauges** redrawn as segmented tick rings with a colour gradient; GPU rings use the
  violet data colour.
- **Verified/experimental/unsupported badges** restyled as outlined chips matching the site.
- **Change history window** restyled: themed alternating rows instead of the white-on-black
  grid, readable buttons.
### Fixed
- **Sluggish tab switching.** Status and Fan curve did dozens of synchronous EC/WMI reads on
  the UI thread when entering the tab (and periodically); reads now run in the background and
  the page paints instantly from the last snapshot.
- **Settings page delays.** The page is pre-built shortly after startup, and a language change
  repaints in one go instead of blanking for a second.
- **Scrolling Settings past a dropdown** no longer stops the page scroll or changes the value
  (hovering the language combo while scrolling used to switch languages)
  ([#9](../../discussions/9)).
- **Settings tab icon no longer clipped** at some DPI scales ([#9](../../discussions/9)).
- **Launching the exe while GhostDeck is already running** now brings up the main window of the
  running instance instead of doing nothing.

## [1.17.1] - 2026-07-12
### Fixed
- **Dark-theme dropdowns.** The Language, On AC / On battery and overlay-position selects kept a white
  field, drop button and list in dark mode (and flashed light on hover/click). They now use a fully
  theme-aware combo that owns its painting, so they match the theme with no flicker
  ([#9](../../discussions/9)).

## [1.17.0] - 2026-07-12
### Added
- **Gaming overlay: "Bold text" option** (Settings → Gaming overlay → Options, on by default). Renders the
  small metric labels bold and slightly larger so they stay readable when the overlay is scaled down. In
  the horizontal bar layout the bar height is unchanged whether the option is on or off
  ([#10](../../discussions/10)).
- **Keyboard shortcuts can be enabled/disabled** (Settings → Keyboard shortcuts): a toggle next to each
  shortcut plus a master "All shortcuts" switch, so accidental triggers can be turned off. Defaults on
  ([#9](../../discussions/9)).
- **Status: VRAM as a bar under RAM.** When the total dedicated VRAM is known, VRAM is shown as a progress
  bar beneath the RAM bar (instead of a used-MB tile) ([#9](../../discussions/9)).
- **Tray menu entries can be hidden** (Settings → Tray menu): toggles for *Status*, *Fan curve*, *Models*,
  *Report/verify* and *Change log*, so the context menu can be trimmed. Defaults on ([#9](../../discussions/9)).
### Changed
- **Settings layout tidied** ([#9](../../discussions/9)): the *Updates* card moved to the bottom of the
  left column so it lines up with *Power* and *Keyboard shortcuts*; profile colours now sit on a single row.
- **Tray menu order** now mirrors the main tabs — *Settings* comes right after *Fan curve*, and *Change log*
  moved below *Language*. The *Fan Boost*, *Gaming overlay* and *Lock overlay* items now show a dim marker
  when off (instead of nothing) so their state is always visible ([#9](../../discussions/9)).
### Fixed
- **Settings tab no longer leaves a large empty gap.** Scrolling down, resizing the window width, then
  scrolling back up used to open a big blank area, because the page positioned its cards at absolute
  coordinates inside a scrolled `AutoScroll` panel. Children are now placed relative to the scroll
  position ([#10](../../discussions/10)).

## [1.16.6] - 2026-07-12
### Fixed
- **Fan-curve wizard now explains *why* a capture found nothing.** If the test curve isn't in the EC, the
  app checks the live fan mode: when the laptop isn't in the Advanced-curve state (e.g. it's in Silent, so
  the EC still holds the default curve), it now says exactly that — "switch to Extreme, set the Advanced
  curve, Save, stay in Extreme, then capture again" — instead of the vague "couldn't locate the test curve".
- **"Capture & scan" no longer renders as "Capture _scan".** The literal `&` in the step text and button
  was being treated as a WinForms mnemonic; fixed with `NoPrefix` / `UseMnemonic = false`.

## [1.16.5] - 2026-07-12
### Fixed
- **Report wizards no longer pre-fill the "paste your dump here" field.** The app used to seed that field
  (via the GitHub form URL) with a "paste it here" placeholder; reopening or reloading the prefilled link
  restored the placeholder and wiped what the user had pasted, so dumps sometimes arrived empty
  ([#12](../../issues/12), [#16](../../issues/16)). The field is now left empty — the full report is on the
  clipboard and saved to a .txt — so Ctrl+V just works. All other fields stay prefilled. The curve wizard
  also now shows where the report was saved, and the model form's help text explains the paste step.

## [1.16.4] - 2026-07-12
### Changed
- **MSI Raider GE67 HX 12U: fan curve verified** ([issue #16](../../issues/16)). The owner ran the fan-curve
  wizard and it reported the test curve at the shipped `0x72` (CPU) / `0x8A` (GPU) addresses, so the curve
  is now marked editable/verified for this model.

## [1.16.3] - 2026-07-12
### Changed
- **MSI Crosshair A16 HX (D7W/D8W): fan curve verified** ([issue #11](../../issues/11)). The owner ran the
  fan-curve wizard and it found the test curve at exactly `0x72` (CPU) / `0x8A` (GPU) — the shipped
  addresses — so the curve is now marked editable/verified for this model.
- **MSI Raider GE67 HX 12U (`1545IMS1`) promoted from Experimental to Tested** ([issue #14](../../issues/14)).
  The owner's per-scenario snapshot matches the shipped recipe 1:1 and they hardware-confirmed all three
  checks (Silent lowers power/noise vs Balanced, Extreme unlocks, switching stable).

## [1.16.2] - 2026-07-05
### Changed
- **MSI Sword 16 HX B13V / B14V: fan curve verified** ([issue #8](../../issues/8)). Using the new
  fan-curve wizard, the owner set a known test curve in MSI Center and GhostDeck found those exact values
  at `0x72` (CPU) / `0x8A` (GPU) — the shipped `ModernCurve` addresses — so the curve is now marked
  editable/verified for this model instead of "unverified". First model verified end-to-end via the wizard.

## [1.16.1] - 2026-07-05
### Fixed
- **MSI Sword 16 HX B13V / B14V (`15P2EMS1`): CPU fan RPM now shows** instead of "—". The fan-tachometer
  registers were not mapped for this model; the owner's per-scenario dump ([issue #6](../../issues/6))
  shows plausible, load-varying values at `0xC9` (the same address the tested GE78HX G2 board uses), so
  RPM is now read from `0xC9`/`0xCB`. GPU RPM reads 0 when the dGPU fan is idle. Reported in
  [issue #7](../../issues/7); owner to confirm the value against HWiNFO.

## [1.16.0] - 2026-07-05
### Added
- **Sub-tabs** — a reusable segmented control (`SubTabs`) that splits a page into shorter sub-pages.
  - **Status** is now three sub-tabs: **Charts** (rings, RAM, metric boxes, details), **EC bytes**
    (profile-byte matrix + legend + live curve tables) and **Change log** — instead of one long scroll.
  - **Report** is two sub-tabs: **Profiles** and **Fan curve**.
- **Fan-curve verification wizard** (Report → Fan curve). Guides you through setting a distinctive test
  curve in MSI Center (Extreme → Advanced), reads the EC back (read-only), and **locates the curve
  tables by scanning the dump** for the test values — discovering the per-model addresses, not just
  confirming them. If they match the shipped map the model's curve can be marked verified; either way it
  opens a pre-filled GitHub report (new `curve-support.yml` template).
- **Report entry points** — "Verify my model" CTA on the Models tab and "Report fan curve" on the Fan
  curve tab (deep-link to the right Report sub-tab); the tray groups both under "Report / verify".
### Changed
- **Report and Updates moved out of the main tab strip** to icon buttons on the right (`⚑` report,
  `⟳` updates, next to the theme toggle), freeing room in the strip.
- **Status → Change log** now shows the last 20 entries (was 6).
- Sub-tab bar restyled: softer (less rounded) corners and more breathing room above/below.
- All new UI strings localized into all 8 languages.

## [1.15.3] - 2026-07-05
### Changed
- **MSI Sword 16 HX B13V / B14V (`15P2EMS1`) promoted from Experimental to Tested** — owner-confirmed in
  [issue #6](../../issues/6): under Cinebench 2026, HWiNFO64 shows each profile hitting its intended CPU
  package-power limit, and the fan curve behaves on par with MSI Center. Their per-scenario EC dump also
  matched the shipped recipe 1:1 (`0xD2` C1/C1/C4/C2, `0xD4` 1D/0D/0D/0D, super-batt `0xEB` only in Super
  Battery). The owner is switching over from MSI Center for profile control.
### Fixed
- CI workflow actions bumped to Node 24 releases (checkout v5, setup-dotnet v5, action-gh-release v3) to
  clear the GitHub-hosted-runner Node 20 deprecation warning.

## [1.15.2] - 2026-07-04
### Changed
- **MSI Crosshair A16 HX (D7W/D8W, `15PLIMS1`) promoted from Experimental to Tested** — owner-confirmed
  in [issue #5](../../issues/5): HWiNFO64 shows Silent measurably lowering CPU package power/clocks vs
  Balanced (~38 W avg / 54.5 W peak on Balanced vs a tight ~35.7-35.8 W band on Silent). Note: Silent and
  Super Battery read identically on this unit — unlike the Intel reference board, ECO shift (`0xC2`)
  doesn't cap further than Comfort + silent fan (`0xC1`/`0x1D`) here, so no super-battery register is used
  (`Recipes` passes `null` for it).
### Docs
- **Model-support request now has an (optional) hardware-verification section** — the submitter can attest,
  before sending, that they switched profiles in the app and confirmed Silent lowers power/fan vs Balanced,
  Extreme unlocks, and switching is stable. This is exactly what we need to promote a model from Experimental
  to Tested, so recognised-model owners can get verified in one round instead of a follow-up ask.

## [1.15.1] - 2026-07-04
### Changed
- **Repository renamed to `wygodad/ghostdeck`** (following the app rename). Updated the hard-coded
  URLs in-app so update checks, the announcements feed and "Send feedback" point at the new repo
  (`Updater`, `Notices`, feedback Discussion, Report links, `announcements.json`). GitHub redirects
  the old `msi-profile-switcher` URLs, so older releases keep working.
### Fixed
- **Settings tab scrolling** — the title is now a child label (was hand-painted with the scroll
  offset while the cards scrolled natively), so the page scrolls natively with no flicker or the
  phantom gap that opened above the first group.
- **Status tab scrolling** — rendered into a DPI-aware `BufferedGraphics` (allocated from the
  control's own `Graphics`) and blitted on scroll, so it's smooth **and** the text stays sharp at
  high DPI (150 % etc.) instead of the blurry/"doubled" text a plain 96-DPI bitmap produced.
### Docs
- New [docs/RENDERING.md](docs/RENDERING.md): how the Status tab and gaming overlay are rendered
  (DPI-aware buffered canvas vs. per-pixel layered window), a plain-language overview, how the other
  tabs draw, and do/don't rules. Linked from TECHNICAL.

## [1.15.0] - 2026-07-04
### Changed
- **Renamed the app to “GhostDeck”** (tagline: *for MSI laptops*) — to keep the project clearly
  independent of MSI and avoid using MSI trademarks in the product name. The download is now
  **`GhostDeck.exe`**, the window/tray/title say GhostDeck, and the settings folder moved to
  `%AppData%\GhostDeck`.
- **Automatic migration on first launch:** existing settings and change-log (`settings.json`,
  `changelog.json`) are copied from the old `%AppData%\MSIProfileSwitcher` folder (the old folder is
  left as a backup), and the autostart task is renamed from `MSIProfileSwitcher` to `GhostDeck`
  (pointing at the new exe). Nothing for the user to do; after updating you can delete the old
  `MSIProfileSwitcher.exe`.
- The `MSI` name now appears only descriptively (“for MSI laptops”), never as the product brand.

## [1.14.1] - 2026-07-04
### Fixed
- **Announcements no longer nag.** A notice is shown once: an in-window banner when the panel is open
  (which marks it read) or a tray balloon when it's closed — never both at once. The manual
  "Check now" button now also refreshes announcements but **respects the read state**, so an
  already-read notice doesn't pop up again.

## [1.14.0] - 2026-07-04
### Added
- **In-app announcements channel** — the app now fetches a static `announcements.json` from the repo
  (same daily cadence and opt-out as the update check, read-only, no identifiers sent) and shows unseen
  notices as a tray balloon **and** a dismissible banner at the top of the window. Seen notices are
  remembered (`SeenNoticeIds`). First use: a heads-up about the upcoming rename to **GhostDeck**.
- **"Send feedback…" tray entry** — opens a prefilled GitHub Discussion in the browser (model reports
  still go to Issues via the Report wizard). No data is collected by the app.

### Changed
- **Renamed the "Cooler Boost" feature to "Fan Boost"** in the UI (tray, Scenarios brick, OSD, overlay,
  hotkey label, all 8 languages) to avoid using MSI's *Cooler Boost* trademark as our own feature name.
  Behaviour and the EC bit (`0x98` bit 7) are unchanged; the README keeps one descriptive reference
  ("equivalent of MSI's Cooler Boost"). Tightened the trademark/affiliation disclaimer ("not affiliated,
  endorsed, sponsored or supported by MSI").

## [1.13.0] - 2026-07-03
### Added
- **Per-pixel overlay rendering** (`UpdateLayeredWindow`, 32-bpp premultiplied ARGB) replacing the old
  uniform window opacity + chroma-key. Enables **independent background vs content opacity** (two
  sliders, each with preset chips), **smooth anti-aliased** text/icons on any game background, a
  **readability drop-shadow**, perfect rounded corners and natural click-through. See TECHNICAL §20.4.
- **Background opacity** control (`0/40/70/100 %` chips + free-drag slider), independent of content.
- **Battery %, GPU load %, VRAM and approx. CPU clock** now shown in the **Status** tab as compact
  counters (CPU clock next to the fan-RPM counters; battery/GPU%/VRAM in a matching row below).
### Changed
- Overlay **drag handle**: while unlocked the panel now forces a visible, grabbable surface (even with
  the background off) plus a stronger accent frame and a 3×3 dot grip, so it's easy to find and move.
  Locking restores the configured background and click-through.
- Overlay frame is hidden when the background is off and the panel is locked (clean text-only HUD).
### Fixed
- **"Show overlay"** state is synced between the Scenarios brick and the Settings toggle.

## [1.12.0] - 2026-07-02
### Added
- **Gaming-overlay extra metrics** read driver-free (no kernel driver, anti-cheat-safe): **GPU load %** and **VRAM used** via Windows PDH GPU counters, an **approximate CPU clock** (`% Processor Performance` × base MHz), and **current battery %** — all via `PdhAddEnglishCounter` so they resolve on localized (Polish) Windows, showing `—` on failure. Also surfaced in the **Status** tab. See TECHNICAL §20 for the full options/pros-cons analysis (why not WinRing0/LibreHardwareMonitor, and the FPS/frametime routes).
- **Overlay settings redesign** (Settings → Gaming overlay): full-width DPI-aware card — metric checkbox grid, **preset chips *and* a free-drag slider** for opacity & size, **background on/off + colour picker**, corner position, **Restore defaults** button; options are toggle switches.
- **Icons** on the Settings section headers.
### Changed
- Overlay show/hide and lock default hotkeys are now **`Ctrl+Shift+O`** / **`Ctrl+Shift+L`** (auto-migrated from earlier dev defaults).
### Fixed
- **Lock / click-through now actually locks**: window opacity capped at 0.99 so `WS_EX_LAYERED` stays on (needed for `WS_EX_TRANSPARENT`) + a hard drag guard. Previously at 100 % opacity the panel still caught the mouse.
- **Settings no longer jump-scroll to the top** when toggling an option (`ScrollToControl` override).
- Overlay settings + the Cooler Boost brick are DPI-correct at 125 %/150 % (no clipped labels/overlap).

## [1.10.0] - 2026-07-02
### Added
- **Cooler Boost (max fans)** — force both fans to full speed independent of the profile, for a render
  or a long game. New checkable tray item, a global hotkey (default **Ctrl+Alt+F5**), an OSD toast and a
  compact toggle **"brick"** on the Scenarios tab (with a hover-tooltip help "?"). One EC bit (`0x98`
  bit 7, the msi-ec `cooler_boost` address, matching MSI Center); read-modify-write, fully reversible,
  kept in sync by the background poll. **Hardware-confirmed on `17S1IMS1`** (GE78HX 13V) against MSI's
  Fn+↑ toggle (`0x98`: `02`↔`82`); the CPU fan spins down gradually (~10–25 s) after off, as the tooltip
  notes. See TECHNICAL §17.7.
- **Change-history log** — a rolling record of the last profile / EC changes: time, **source** (hotkey,
  tray, panel, auto AC/battery, fan curve, external sync, charge limit, cooler boost, firmware), the
  **written bytes** and a **readback** of those addresses. Shown compactly on the **Status** tab with a
  **"Full log…"** button that opens a dedicated window (copy / clear, live refresh); also reachable from
  the tray ("Change log"). Persisted to `changelog.json` so it survives a restart and can be attached to
  a model-support report. The readback is informational only (bytes are dynamic — see TECHNICAL §19.4/§19.7).
- **Firmware-change guard** — the app remembers the last-seen EC firmware; if it differs on the next
  start it **pauses automatic writes** (charge-limit-on-start, AC/battery auto-switch) and shows
  *"EC firmware changed, verify model again"* with a red tray item to acknowledge. Manual switching stays
  enabled. See TECHNICAL §19.8.
### Docs
- README: new **Comparison with MSI software** table (vs MSI Center 2.0); Features updated with Cooler
  Boost, the change-history log and the firmware guard.
- TECHNICAL (EN/PL) §17.7: Cooler Boost marked hardware-confirmed with the diagnostic (Fn+↑ vs the
  `0x98`/bit 7 snapshot) and the gradual fan-down note; feature-brick UI documented.

## [1.9.1] - 2026-07-01
### Changed
- Hidden test tools now route every EC write through the central write gate, so `MSIPS_FORCE_FIRMWARE` (simulate mode) also blocks them (no writes reach the real EC while pretending to be another model).
- Legacy PowerShell scripts synced to the current recipe (`0x34 = 00` only in Extreme) and clearly marked GE78HX-only / not the backend.
### Docs
- New TECHNICAL section "Design decisions and rationale" (EN/PL) documenting the settled facts for future reviewers: `0x34` is dynamic and inferred, the fan curve is intentionally writable on unverified models, Silent/Balanced detection uses `0xD4` only, no write-readback by design, and `17S2IMS2` (GE78 HX 14V) is owner-confirmed Tested.
- Marked the historical `0x34` measurements as point-in-time snapshots; corrected the cheat sheet.

## [1.9.0] - 2026-07-01
### Added
- **New "Models" tab** (also in the tray menu): a live, **searchable** table of every recognised firmware ID (~135), rendered straight from `Devices.cs` so it never drifts from the code. Columns: model, EC firmware, family (G1/G2), status (tested/experimental), fan-curve mode, super-battery (with an info tooltip), and fan-RPM support. The machine's **detected model is highlighted** at the top; the search box filters by model name or firmware.
- **`docs/SUPPORTED_MODELS.md`** — full per-firmware list of all recognised models, linked from the README and from TECHNICAL (EN/PL).
### Changed
- Fan-curve column now labels the experimental state as **"unverified"** (editable after opting into Experimental, but the table addresses are unconfirmed on that exact model — compare with MSI Center first) instead of the misleading "preview"; the app in fact lets you write the curve once Experimental is enabled.
- Shortened the **"Report"** tab label to free up space in the header bar.

## [1.8.4] - 2026-06-30
### Added
- **MSI Crosshair A16 HX (D7W/D8W)** now reads fan RPM (`0xC9`/`0xCB`), confirmed by full per-scenario EC dumps (issues #3/#4) which also validated its profile bytes and fan-curve tables.
### Docs
- TECHNICAL (EN/PL): note that the purpose of `0x34` is empirically inferred ("Extreme power unlock"), not officially documented.

## [1.8.3] - 2026-06-30
### Added
- **MSI Raider GE78 HX 14V** (`17S2IMS2`) — same board and EC layout as the tested 13V (dump-confirmed: identical profile bytes, fan-curve tables and RPM registers), so it shares the verified profile.

## [1.8.2] - 2026-06-29
### Changed
- Fan curve enable is now a **toggle switch** (consistent with the rest of the app), with a separate label.
### Fixed
- Fan duty readings are clamped to 100% (the raw PWM byte could read slightly above 100, e.g. "103%").

## [1.8.1] - 2026-06-29
### Fixed
- **Profile detection** now relies solely on the fan byte `0xD4` (`1D` = Silent). Diffing full EC dumps of all four MSI Center 2.0.48 scenarios proved `0x34` is the **Extreme power-unlock** flag (`00` only in Extreme), not a Silent/Balanced marker — so it no longer affects detection.
- **`0x34` in the profile recipes** corrected to match MSI exactly (`00` in Extreme, `01` elsewhere; previously reversed), so Extreme actually unlocks full power.
### Changed
- **Fan curve** is repositioned as manual fan control. On Balanced / Extreme / Super Battery it only changes the fans (lossless). On Silent it must leave Silent — because Silent's power cap lives in the *same byte* (`0xD4`) as the curve — so the app warns and switches to Balanced.
- Status tab and TECHNICAL docs (PL/EN) updated to describe `0x34` correctly and the `0xD4` Silent-cap/curve overlap.

## [1.8.0] - 2026-06-29
### Added
- **Bulk model import** (~126 new MSI laptops, all **Experimental** / opt-in) generated from the
  [msi-ec](https://github.com/BeardOverflow/msi-ec) register maps and cross-checked against
  [MControlCenter](https://github.com/dmitry-s93/MControlCenter): the full **G2 family** (Raider /
  Vector / Titan / Stealth 16-18 / Sword / Pulse / Crosshair / Katana / Cyborg / Bravo / Modern /
  Prestige / Summit) on shift `0xD2` / fan `0xD4` / super-batt `0xEB`, and the **G1 family** (older
  GS / GF / GE / GP, Modern, Alpha, Bravo, Delta, Creator) on shift `0xF2` / fan `0xF4` / charge `0xEF`.
- **Read-only fan-curve preview on the whole G2 family**: the curve tables use the fixed modern layout
  (CPU `0x6A`/`0x72`, GPU `0x82`/`0x8A`) that MControlCenter reads/writes across this family, so the
  addresses are practice-confirmed rather than guessed. The preview stays unverified
  (`FanCurveSpec.Verified=false`) until the user compares it with MSI Center on their own model; G1
  models get profiles only (their EC layout differs and the curve addresses are not confirmed).
- Models whose msi-ec config documents **no Silent fan value** (some GF75 Thin, GP65/GL65 & GP75/GL75
  Leopard, GS75 Stealth, GE63, GT72) were intentionally left out — Silent is this app's core function
  and writing an unconfirmed value would be a guess.
### Fixed
- **GS66 Stealth (`16V1EMS1`)** was using G2 EC registers (`0xD2`/`0xD4`) on what is actually a G1
  board; corrected to `0xF2`/`0xF4` per the msi-ec `CONF_G1_3` map.

## [1.7.0] - 2026-06-29
### Added
- **Fan curve editor** (new tab + tray entry): drag CPU (Fan 1) and GPU (Fan 2) speed points; a single **Custom fan curve** checkbox writes the curve as an Advanced fan overlay on the *current* power mode (e.g. a custom curve in Silent, which MSI Center does not allow), with an **MSI default** preset and a live **fan-mode** indicator. Unchecking hands the fans back to the active profile.
- **Read-only fan-curve preview** for the modern experimental models (GE68HX 13V, GS66 Stealth, Katana GF66/GF76, GE66 Raider / GP66 Leopard, Crosshair A16 HX) — confirmed against community EC dumps; editing is gated by the Experimental opt-in.
- **Status** tab expanded: a live **profile-byte matrix** (`0xD2`/`0x34`/`0xEB`/`0xD4`) with the active profile highlighted in its colour and a **Now (live)** row, a **byte legend** with value descriptions, and **live fan-curve tables**. Fan counters now labelled **CPU:** / **GPU:** RPM.
### Fixed
- **Profile no longer flips to Balanced** when a custom fan curve is active: profile detection is decoupled from the fan byte (the poll keeps the chosen profile while the fan runs in Advanced mode). See `docs/TECHNICAL.md` §17.
- **Smooth scrolling** on the Status page — the content is now painted on an inner canvas that WinForms scrolls natively, removing the ghosting/smearing during scroll and resize.

## [1.5.1] - 2026-06-29
### Added
- **Fan RPM** in Status: real CPU/GPU fan speed shown as framed counters under the fan rings (verified on the Raider GE78HX 13V — `0xC9`/`0xCB`, `RPM = 478000 / raw`), alongside **CPU usage** (distinct colour) and a **RAM** usage bar with values.
- Hidden EC test / discovery tools (**Ctrl+Shift+T**) for bringing up new models: RPM finder, live RPM, read-only EC dump, and an Advanced-fan experiment. Documented in `docs/TECHNICAL.md` §16.

## [1.5.0] - 2026-06-28
### Added
- **New tabbed main window** styled after MSI Center: top tabs for **Scenarios**, **Status**, **Settings**, **Report model**, and **Updates** — opening Status or Report from the tray now shows that content inside the same window.
- **Scenarios** tab with large clickable profile tiles (icon + name + hint), plus inline **charge limit** and **AC/battery auto-switch** controls.
- **Status** tab with CPU/GPU temperature and CPU/GPU fan ring gauges plus a details table.
- **Settings** tab fully inline and grouped into cards (appearance, power, startup, updates, hotkeys) with a **restore default hotkeys** button — no more separate dialog.
- **Updates** tab: installed version, "check now" with last-checked time, and the last 5 releases with changelog highlights.
- **Light / dark theme** toggle (persisted), and the main window remembers its size and position.

## [1.4.1] - 2026-06-28
### Added
- Experimental support for **MSI Crosshair A16 HX (D7W/D8W)** (firmware `15PLIMS1`), added from a community EC snapshot ([#2](https://github.com/wygodad/ghostdeck/issues/2)). Shift/fan registers match the G2 recipe exactly; uses no super-battery register and leaves a secondary fan bit untouched pending hardware verification.

## [1.4.0] - 2026-06-27
### Added
- **Automatic update check**: once a day the app asks GitHub for the latest release and, if a newer version exists, shows a tray notification and a green **"⬇ Download new version"** menu item — one click opens the Releases page. Read-only, failures are silent, and it can be turned off in **Settings → Power → "Check for updates"** (on by default).

## [1.3.1] - 2026-06-27
### Fixed
- "Report my model" wizard: taller default window so the left column's **Firmware EC** row is fully visible (notably in the Polish UI, where the longer text pushed it off-screen). The window height also stays user-resizable.

## [1.3.0] - 2026-06-27
### Added
- **"Report my model…" wizard** (tray menu + button in the Status window): a modern, animated dialog that guides a read-only EC capture in each MSI Center scenario (live per-byte progress bar), builds the full report, copies it to the clipboard, saves it to a file, and opens a pre-filled GitHub "Model support request" — no PowerShell, no manual copy-paste. Includes guidance to use MSI Center 2.0.48 (last version with a working SILENT scenario), direct download links (Uptodown, with the version list as a fallback), and a link to MSI's official uninstaller. The `scripts/diagnostics/` flow remains as a fallback and for post-BIOS re-derivation.

## [1.2.3] - 2026-06-27
### Added
- Tray menu profile entries now show a coloured swatch matching each profile's colour (custom colours included); the active profile's swatch is highlighted.

## [1.2.2] - 2026-06-27
### Added
- Coloured tier badge in the Status window: green **TESTED**, amber **EXPERIMENTAL**, red **UNSUPPORTED**.
- `MSIPS_FORCE_FIRMWARE` developer switch to preview the experimental / unsupported UI — it simulates a firmware and performs **no EC writes**.
### Fixed
- Status "Model" row no longer overflows; the full model name is shown and the tier moved into the badge.

## [1.2.1] - 2026-06-26
### Added
- Tested / Experimental indicator in the Status window and tray menu.
### Changed
- Diagnostic scripts (`scripts/diagnostics/`) translated to English; clearer step-by-step model-support issue template.
### Fixed
- Status "Model" row overflow that overlapped the CPU temperature line (ellipsis + tooltip + wider window).

## [1.2.0] - 2026-06-26
### Added
- Experimental support for 7 MSI "Gaming Intel" models — GE68HX 13V, GS66 / GS65 Stealth, Katana GF66 / GF76, GE66 Raider / GP66 Leopard, GF65 Thin — built from the [msi-ec](https://github.com/BeardOverflow/msi-ec) register maps.
- Device **tier** system (Tested vs Experimental) and an **opt-in** toggle for experimental models (Settings → Power).

## [1.1.0] - 2026-06-26
### Added
- Multi-model device layer and a **firmware safety gate**: on an unrecognized EC firmware the app stays read-only (no writes).
- "Model support request" issue template for community contributions.

## [1.0.1] - 2026-06-26
### Added
- "Always on top" toggle for the Status window (persisted).
### Fixed
- Status window widened and header auto-sized so profile names are no longer cut off.

## [1.0.0] - 2026-06-26
### Added
- Initial release. Tray app to switch MSI power profiles (Silent / Balanced / Extreme / Super Battery) via the tray menu or global hotkeys, with an on-screen overlay.
- 8 UI languages, per-profile colours, Status / Diagnostics window (live CPU/GPU temperatures & fans via EC), autostart, AC/battery auto-switch, battery charge limit.
- EC control through MSI's official WMI interface (`root\wmi` → `MSI_ACPI`) — no kernel driver, no security changes.
