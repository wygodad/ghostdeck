# GhostDeck - FAQ

Common questions about what GhostDeck can and can't do, and how it behaves next to MSI Center.

> *Unofficial project - not affiliated with or endorsed by MSI. "MSI", "MSI Center" and "Cooler Boost" are trademarks of Micro-Star International, used here descriptively only.*

---

## Can I control the fans in profiles other than Extreme?

Yes. GhostDeck has a **Fan curve** tab that runs a custom CPU/GPU curve on **Balanced, Extreme and Super Battery** (MSI Center only lets you in Extreme), and it's fully reversible. There's also **Fan Boost** (both fans to max) that works in any profile, via a click, a tray entry or a hotkey.

The one exception is **Silent**: turning a curve on there leaves you in Balanced with your curve, and the app warns you first. [Why can't I use my own fan curve in Silent?](#why-cant-i-use-my-own-fan-curve-in-silent) shows what happens. If what you want is *quiet and low power*, that is exactly what Silent already gives you.

## Why can't I use my own fan curve in Silent?

Because Silent with your own curve is no longer Silent. It becomes Balanced with your curve:

![Silent and Balanced side by side: both use mode C1, only the fan value 1D makes the first one Silent. Your own curve puts 8D in the fan slot of both, 1D is gone, and the Silent card turns into a second Balanced card.](images/silent_own_curve.gif)

Each profile writes two values to the laptop's controller, one for the mode (`0xD2`) and one for the fans (`0xD4`):

| Profile | Mode | Fans | Fans with your own curve |
|---|---|---|---|
| Balanced | C1 | 0D (auto) | 8D |
| **Silent** | **C1** | **1D (quiet)** | **8D, now the same as Balanced** |
| Extreme | C4 | 0D (auto) | 8D |
| Super Battery | C2 | 0D (auto) | 8D |

You would expect to change only the fans and stay in Silent. That doesn't work, because Silent has no mode value of its own: it uses C1, the same as Balanced, and only the fan value 1D makes it Silent. On many laptops that value also lowers the power ([which ones](#does-silent-lower-power-on-every-laptop)). Your own curve replaces 1D with 8D, and what is left is Balanced with your curve. Extreme and Super Battery have their own mode value, so they keep it when you use a curve.

**To get a quieter, cooler Balanced with your own curve:** in *Settings → Power → **Windows power*** set the turbo mode of Balanced to **Disabled** in the **By profile** table. The processor then stays at its base clock: cooler, but slower at peak. Asked in [#437](https://github.com/wygodad/ghostdeck/discussions/437).

## Can I set an exact wattage (a power slider / PL1 / PL2)?

Not the way this app works - and that's actually the core reason it exists. The app doesn't set watts directly: it flips MSI's built-in EC power *modes* (the Silent / Balanced / Extreme presets), and the firmware decides the wattage for each mode. Setting an arbitrary PL1/PL2 number would mean writing Intel's power-limit registers - but on these MSI laptops those are **locked** (MSR is BIOS-locked, MMIO is overridden by Intel DTT). That's exactly why ThrottleStop and Intel XTU can't cap wattage on most of these machines either. MSI's EC doesn't expose a writable power-limit register, and the msi-ec maps don't show one for the boards I've checked - so from software, on a locked machine, a free slider isn't on the table. In practice, **"Silent" is the low-PL policy MSI removed** - on the boards where that cap is real it drops package power from ~100 W to ~30 W under load, verifiable in HWiNFO - so the profiles *are* your power control here. On some models Silent only slows the fans; see [Does Silent lower power on every laptop?](#does-silent-lower-power-on-every-laptop) for how to tell which one you have.

**There is one route to a real slider, though - outside this app.** If your model lets you disable **Overclocking Lock / CFG Lock** in the hidden Advanced BIOS, the MSR power-limit registers open up, and **ThrottleStop** (or Intel XTU) can then set PL1/PL2 directly - that's your actual watt slider. Caveats: (1) on many 13th-gen MSI these BIOS options are greyed out or locked by microcode, so it's not guaranteed; (2) it's a manual, at-your-own-risk change in an unofficial BIOS menu; (3) even after the MSR is unlocked, Intel DTT can still override the limit via MMIO.

## Why don't my changes show up in MSI Center? Can I run both?

You can run both. MSI Center caches its own UI state and doesn't live-read the EC, so it **won't reflect** changes made by anything else - but that's purely a display thing: the change still applies (GhostDeck writes the *exact same* EC bytes MSI Center writes; verify it in HWiNFO). Each app only touches the EC when you actually do something, so they don't fight over it. GhostDeck also **reads live state**, so if you switch a profile in MSI Center, GhostDeck syncs on its own. The only niche caveat: if you enable automatic AC/battery profile switching in **both** apps at once, their automations could ping-pong - but that's off by default here.

## Does GhostDeck work on business laptops with MSI Center Pro?

Yes, the same way as on gaming laptops. Some business laptops (Modern, Prestige, Summit, Creator) come with a separate MSI app, **MSI Center Pro**, which does not install on gaming laptops; others, and all gaming laptops, use **MSI Center**. GhostDeck uses neither of them: it talks to the laptop's embedded controller through MSI's interface in the firmware, and that works the same on both lines. The MSI app only serves as the reference for which values each profile writes on your model.

Business laptops are in the [model list](SUPPORTED_MODELS.md) like any other; as of 7 October 2026, five of them were confirmed on hardware by their owners, and GhostDeck has run on MSI Center Pro machines with profiles switching normally ([#77](../../../issues/77), [#170](../../../issues/170)). Where a board's MSI app writes a different value than the usual set, the model's entry writes that value too: on the Modern 14 B11MOU and the Creator Z17 A12UGST, MSI Center Pro's top scenario uses a different performance value, and GhostDeck uses the same one.

## My MSI app names the scenarios differently. Which one is which?

The names depend on the app, its version and sometimes the model. This is how they match GhostDeck's profiles:

| GhostDeck | MSI Center up to 2.0.48 | MSI Center 2.0.49 and newer | MSI Center Pro |
|---|---|---|---|
| **Silent** | Silent | missing on most models | Silent |
| **Balanced** | Balanced | Balanced | Balanced |
| **Extreme** | Extreme Performance | Extreme Performance | High Performance |
| **Super Battery** | Super Battery | ECO-Silent | Super Battery |

- **ECO-Silent is the old Super Battery**, the lowest-power mode, despite "Silent" in its name. It is not the classic Silent that GhostDeck brings back.
- **Newer MSI Center versions still have Silent on some laptops.** In the reports, laptops with an Intel processor up to the 11th generation show the classic Silent also in MSI Center 2.0.61-2.0.76. Nearly all newer Intel and AMD laptops show ECO-Silent instead.
- **MSI AI Engine** is not one of the four, so do not use it for a capture.
- Some models show an **Apex** switch inside the top scenario - see [What is the APEX switch](#what-is-the-apex-switch-on-my-extreme-tile-why-dont-i-see-it).
- If your app has only three of the four, capture the ones it has and say in your report which one is missing.

## GhostDeck worked before, but after a clean Windows install it says "unsupported". Is my laptop no longer supported?

Your laptop is fine - a freshly installed Windows is just missing one piece. Windows needs a description of MSI's hardware interface (a set of WMI class definitions) before it shows that interface to programs, and MSI ships its description (the **MSI WMI schema**, `msiapcfg.dll`) **only with its own software** - it is not in the firmware and there is no standalone download.

**Since 1.51 GhostDeck can fill the gap itself.** On such a Windows it shows a card at start, *Description of the laptop's commands*. Press **Add** and GhostDeck adds its own description of the same interface: two WMI class definitions, written from public documentation. It then makes a real read through them. If the laptop answers, GhostDeck works from that moment, with no restart; if it does not, the definitions are taken out again and the card says so. Nothing of MSI's is installed, copied or changed, and you can remove GhostDeck's description at any time under **Settings → System**. If you pressed *Later*, the card comes back at the next start, and the same question is behind the **Add** button of the card under Settings → System.

**One group is not covered: older laptops on the backup WMI path** (the Dragon Center generation, see [BACKUP-PATH.md](BACKUP-PATH.md)). GhostDeck reaches them through other classes of MSI's description, which its own does not contain. The card can come up there too; such a laptop cannot answer the read that follows *Add*, so the two definitions are taken out again and the card is not shown a second time. What works there is the way described next, with the MSI software the laptop came with (Dragon Center on that generation, or MSI Center).

**The other way still works: install MSI Center once.** The schema is deployed during installation and the interface appears; after that you can keep MSI Center or uninstall it - measurements show the schema stays behind (it even survives MSI's own cleanup tool), and GhostDeck never needs MSI Center running. Where MSI's schema is present GhostDeck uses it and adds nothing of its own. GhostDeck does not deploy MSI's file itself: it is an MSI-signed system component, and redistributing it is not the project's call to make. Full write-up with sources and measurements: [MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md); the original report: [discussion #56](../../../discussions/56).

## My laptop is not in the list, or Status says "Unsupported model". What do I do?

GhostDeck recognises a laptop by the EC firmware string, not by the name on the lid, so first check the Status tab: the *EC firmware* line (for example `17S1IMS1.11A`) and the *Model* line. Then pick the case that matches.

**The model is recognised but marked experimental.** It works already: the entry comes from the [msi-ec](https://github.com/BeardOverflow/msi-ec) register maps and writes only the documented profile registers. Switch on *Settings → System → Startup & tray → Enable writes for this model* and use it. What promotes it to *tested* is one of two things from your machine: the **Report my model** wizard (tray menu, or the button on Status), which captures the controller in each scenario of your MSI app and opens a pre-filled issue, or the **Power test** on the Report tab, which needs no MSI software at all and measures in numbers whether Silent really lowers power and what Extreme buys.

**The firmware is not recognised at all.** The app runs read-only on purpose, so it never writes registers on a machine nobody has looked at. Run **Report my model** anyway: the report shows the firmware string and the bytes per scenario, and that is enough to add an entry. No MSI app on the machine? Open a [Model support request](../../../issues/new?template=model-support.yml) with the diagnostic package (Settings → System → Diagnostics).

**The badge says "monitoring only" or the note says MSI's EC control interface is not available.** That is the older generation described in the next question and, in plain language with pictures, on its own page: [Older MSI laptops: the backup WMI path](BACKUP-PATH.md). The short version: the app can still work through the device's data blocks, and one report from your machine is what adds your model.

## Status says "monitoring only", or that MSI's EC control interface is not available. Can GhostDeck still switch profiles?

On some older MSI laptops - the Dragon Center generation, roughly 2018-2021: Delta 15, GF65 Thin, GS75 and their relatives - the firmware does not implement the interface GhostDeck normally uses for profiles. Every call is refused, whatever MSI software is installed, so the clean-install fix above does not apply. The same firmware still serves MSI's **data blocks**, and GhostDeck can work through them: the **backup WMI path**. What you see depends on whether your model's block layout is on record.

**Model on record** (today the GF65 Thin 10UE, the Delta 15 A5EFK, the GS66 Stealth and the GE66 Raider 10SF, from the version after 1.43.0 the GF65 Thin 10SCSXR / 10SD / 10SDR / 10SE / 10SER, from model database 20261206 the GF63 Thin 9SC, from model database 20261207 the GF63 Thin 10U / 10SC / 10UC, from model database 20261214 the GS66 Stealth 10UE / 10UH, from model database 20261218 the GL65 / GP65 Leopard 10S and GL65 Leopard 9SD, from model database 20270104 the GS65 Stealth Thin 8RE / 8RF, from model database 20270108 the Alpha 15 A3DDK, from model database 20270121 the Bravo 15 B5DD, from model database 20270122 the GF65 Thin 9SE / 9SD, from model database 20270131 the GF63 Thin 9SCSR, and from model database 20270202 the GE76 Raider 10UE / 10UG): Status names the model and says the laptop works over the backup path. Profile switching starts locked. A **path test**, offered at start and in the tray menu, checks in about a minute and a half that switching works on your machine: it reads the current state, changes one setting and puts it back, goes through the four profiles with short processor loads, and restores what it found. An optional step checks the fan curve. When the test passes, switching is unlocked on that machine; the result is a text file on the desktop, and attaching it to your issue helps the next owner of the same model. Fan Boost, the charge limit and the webcam switch are not available on this path; the keyboard backlight works where the model's entry records it (today the GF65 Thin 10UE). Passed so far on a GF65 Thin 10UE ([issue #230](../../../issues/230)), which is a tested model since 18 October 2026, on a GS66 Stealth ([issue #291](../../../issues/291), 27 October 2026; a tested model since 23 November 2026), on a Delta 15 A5EFK ([issue #48](../../../issues/48), 31 October 2026) and on a GE66 Raider 10SF ([issue #303](../../../issues/303), 1 November 2026), both with the fan-curve step passed too, on a GF63 Thin 9SC ([issue #344](../../../issues/344), 11 November 2026; a tested model since 12 November 2026), and on a GS66 Stealth 10UH ([issue #354](../../../issues/354), 15 November 2026, with the fan-curve step passed too; a tested model since 10 December 2026), and on a Bravo 15 B5DD ([issue #453](../../../issues/453), 23 December 2026, with the fan-curve step passed too; a tested model since 24 December 2026), and on a GE76 Raider 10UE ([issue #471](../../../issues/471), 27 December 2026). The fan-curve editor is on where the curve step passed: the GF65 Thin 10UE, the GE66 Raider 10SF, the Delta 15 A5EFK, the GS66 Stealth 10UE / 10UH and, from model database 20270106, the GF63 Thin 9SC ([issue #368](../../../issues/368)) and, from model database 20270128, the Bravo 15 B5DD.

**Model not on record**, but the blocks answer in the layout GhostDeck knows: the badge says *monitoring only*, Status shows temperatures and fan speeds, and a card at start points to the Report tab. *Report my model* captures the blocks in each scenario of your MSI app, and the model can then be added through the signed model database without waiting for a release.

![Status on the backup path](images/backup_path_status.png)

![The path test: intro, running, result](images/path_test_running.png)

Step by step with pictures, and the technical detail with diagrams of both paths: [Older MSI laptops: the backup WMI path](BACKUP-PATH.md). The full write-up with the measurements: [TECHNICAL.md §81](TECHNICAL.md#81-the-backup-wmi-path-data-blocks-when-the-method-interface-is-refused-issues-48-117-230).

## Can GhostDeck control my keyboard backlight? Why not on my laptop?

It depends on which of the two backlight designs your machine has, and the difference is in the hardware, not in the app.

**Single-colour or zone backlight.** Brightness is one register in the Embedded Controller, exactly like a power profile, and msi-ec documents it per model. GhostDeck sets only the brightness, never the colours. GhostDeck ships that control: off / low / mid / high as a tile on the Scenarios tab, an assignable hotkey (`Ctrl+Alt+F6`, disabled by default), `--kbd` on the command line and a field in scenes. It follows your Fn key, so both stay in sync. Around 83 firmware families are covered; if yours is one of them, the tile simply appears.

**Per-key RGB backlight** (SteelSeries, e.g. Raider GE78HX). The tile does not appear, and that is deliberate. On these machines the keyboard is a **separate device with its own processor**: the Fn brightness key is handled inside that firmware and never tells Windows anything. This was measured, not assumed - the key changes no EC byte, sends no report on any interface with SteelSeries GG both running and closed, and reading the controller's state returns nothing. Tellingly, **SteelSeries' own software has no brightness control either**, and no tool in the world implements one. The only way to try would be to send undocumented commands to the keyboard, and there is a documented case of exactly that permanently killing a laptop's backlight, which reflashing the BIOS did not repair. We are not willing to risk your keyboard for a feature your Fn key already performs perfectly. The full evidence is in [LIGHTING.md](LIGHTING.md).

## What about colours, effects or RGB in general?

Not supported, and it is a stated non-goal of the project. GhostDeck is a power, thermal and fan tool; RGB is a large, per-model, per-keyboard-generation problem with excellent dedicated software already available (SteelSeries GG or MSI Center on Windows, OpenRGB cross-platform). Setting colours on per-key keyboards *is* technically within reach - the protocol is confirmed on real hardware - so ideas like "keyboard colour follows the active profile" sit on the roadmap as a possible future extra. But it would always be opt-in, because writing colours replaces whatever effect your lighting software is running until you re-apply it.

## Can GhostDeck switch the MUX - discrete-GPU direct mode ("独显直连")?

Yes, from 1.51, as an experimental feature that is off by default. The mechanism deserves a real explanation, because the question keeps coming back (first asked in [#70](../../../issues/70), again in [discussion #88](../../../discussions/88)).

**What the switch actually is.** Discrete / Hybrid on MSI machines is a hardware **MUX** (multiplexer): it physically routes the laptop panel's signal path either through the integrated GPU (hybrid) or straight to the discrete one. MSI documents mode changes as reboot-to-apply ([MSI FAQ](https://us.msi.com/faq/8805), [MSI's MUX explainer](https://uk.msi.com/blog/what-is-mux-switch-what-It-can-do-for-you)), and the reboot is inherent, not laziness: which GPU owns the panel is negotiated between the firmware and the graphics drivers during platform init, so re-routing the panel needs one - on every brand's manual MUX.

**"But ASUS switches without a reboot"** - that is a different mechanism, not a faster MUX. G-Helper's instant Eco/Standard toggle powers the discrete GPU off and on while **staying** in hybrid routing, so no display re-routing happens; its "Ultimate" mode - the actual ASUS MUX - requires a reboot exactly like MSI's ([G-Helper docs](https://deepwiki.com/seerge/g-helper/3.2-gpu-mode-management), [Linux asus-wmi patch](https://lkml.rescloud.iu.edu/2208.1/05680.html)). The only true no-reboot display switching is NVIDIA **Advanced Optimus** - a driver-plus-panel feature on specifically wired laptops, not something a third-party app can trigger.

**Where GhostDeck stands.** The switch is not one of the controller's profile bytes. The laptop keeps the mode in a firmware setting, takes a request for a new one through its controller, and applies it while it starts. From 1.51 GhostDeck can make that request: Settings → *Experimental* → *Graphics mode (MUX)*. It is **off by default**. Turning it on means reading a safety guide, saving a recovery bundle (a copy of the firmware setting) and typing a phrase; every switch asks once more, and then Windows shuts down, the laptop switches on by itself, starts twice and comes up in the new mode. GhostDeck asks the laptop which switch it has: the three-mode switch of newer models can be used, the older two-mode switch is shown and not changed. It was developed on a Raider GE78 HX 13V; on any model that reports the same switch it works the same way, and until a model is confirmed the consent says that nobody has confirmed it there yet. Go through every direction between the modes (the card shows the progress as a bar) and a bar on the Scenarios tab and a Dashboard widget unlock on your laptop; your report, once checked, then puts the model on the list for everyone. Nothing in GhostDeck changes the mode by itself, and MSI Center keeps working next to it: both make the same request. Everything, address by address: [GPU-SWITCH.md](GPU-SWITCH.md).

![Settings → Experimental → Graphics mode with switching turned on](images/gpu_switch_settings.png)

## Can it auto-clear RAM when I launch a game?

No, and it's not planned. "Freeing" RAM (trimming working sets or the standby list) doesn't really help modern games: Windows already evicts cached pages on demand, and dumping the standby list can actually *cause* stutter as that data gets re-read. It's also outside what GhostDeck is - an EC power/fan controller, not a system/RAM tweaker.

## I turned on the temperature icons in the tray and nothing appeared

They are there, Windows just hid them. Windows 11 puts every newly registered notification icon into the hidden overflow area (the `^` arrow next to the clock) until you say otherwise. Click the arrow, then drag the temperature icons down onto the taskbar and they stay there. The same happens to the GhostDeck ghost icon on a fresh install. If the overflow area has no temperature icons at all, check Settings -> System, card "Temperature in the tray": the card is hidden entirely on machines whose temperatures the app cannot read.

To tell the icons apart without hovering over them, each one carries a small mark in its own colour - by default a bar under the digits, blue for CPU, pink for GPU and green for SSD (the SSD icon shows the hottest drive). The same card lets you pick a dot, a corner or no mark instead, and change the colours.

![Tray icon marker styles](images/tray_marker_styles.png)

## Does Silent lower power on every laptop?

No, and it is worth knowing which kind of machine you have.

Silent writes one byte (`0xD4 = 0x1D`). What the firmware does with it differs by board. On a Raider
GE78HX the profile is a real power policy: package power drops from ~100 W to ~30 W under load and the
machine is measurably slower. On an MSI Sword 16 HX B13V, an owner's power test measured the CPU doing
**the same work in Silent as in Balanced** at the same clocks - the two differed by 0.04 %, against a
second-to-second variation of about 2 % inside each phase - while only the fans came down (3053 vs
3665 rpm) and the CPU ran 3 °C cooler. Same byte, same app, different firmware behaviour.

Neither is a fault, and nothing is being written differently. It matters because it tells you what to
expect: on a "power" board Silent buys quiet by giving up speed, on a "fan-only" board it buys quiet
for free.

One limit of the method is worth stating: each profile is held for 60 s and the last 25 s are averaged,
so a cap that only tightened after several minutes would not show up. What the test does prove on the
spot is that it *can* see a difference - in that same run Extreme came out 12 % ahead, far outside the
noise.

**How to tell, in about five minutes:** tray menu → **Report / verify** → **Power test**. It runs the
same all-core load in Silent, Balanced and Extreme and prints the work each profile completed. If the
Silent row does the same work as Balanced, your board is the fan-only kind. The report says so in as
many words, and it measures Balanced twice so you can see whether the machine simply got hot during
the run.

**If the report says the run drifted** (the two Balanced phases came out 5 % or more apart), the
numbers between the profiles are not safe to read, and running the same test again rarely helps:
some laptops heat up or change state during any five-minute run. For those there is the **extended
run** (*Run length* on the same sub-tab, about twelve minutes): it warms the machine up for two
minutes first and measures Balanced before *and* after every profile, so each profile is compared
with its own two neighbours and a machine that slows down over the run cancels out. The report then
says per profile whether its figure is readable. The same sub-tab has a **processor only** box,
which leaves the graphics chip idle: useful when you want to know whether a limit you saw comes
with the graphics load or is there regardless.

## What is the APEX switch on my Extreme tile? Why don't I see it?

Some newer boards have one more power state **above** Extreme's normal turbo - the one some MSI Center
versions present as an "Apex" switch inside their top scenario. It is a fifth value of the same EC
register the profiles already use, so GhostDeck treats it the same way: on boards whose database entry
records that value, the Extreme tile grows an **APEX row with a toggle**. While it is on, the Extreme
profile writes the Apex value instead of the normal turbo one, the tile and the on-screen display carry
an APEX badge, and the choice is remembered for that machine. A panic reset always returns to plain
Balanced, Apex or not.

![The APEX row on the Extreme tile](images/apex_scenario.png)

The first time the switch is turned on, one card says what it writes and asks before anything changes:

![Apex, first enable](images/apex_modal.png)

Whether Apex buys real performance differs by board, and the app measures rather than promises: the
Power test runs Apex as its own step. On the first boards measured it only spun the fans faster
(the Stealth 16 AI+ and Vector 16 HX AI did exactly Extreme's work), but on a Raider 16 Max HX an
owner's clean run measured **+34 % more completed work than Balanced** with Apex, against +16 % for
plain Extreme ([#226](https://github.com/wygodad/ghostdeck/issues/226)) - so on some boards it is the
only way to reach the machine's top state. Expect it to be noticeably louder and hotter either way;
the first enable shows a short explainer card.

If you don't see the row: your board's entry has no recorded fourth value yet. It arrives like every
other model-database update - from an owner's capture, without waiting for a release. If your MSI
Center shows an Apex switch and GhostDeck doesn't, open a model report and we will register it.

## Can GhostDeck turn CPU turbo boost off? What is the Windows power card?

Settings → Power → **Windows power** holds two controls that have nothing to do with the EC. Both are
ordinary Windows power settings, driven through documented Windows APIs, so they work on **any** laptop -
including the ones where GhostDeck cannot reach the EC at all.

**CPU turbo boost.** The switch edits *Processor performance boost mode*, a setting of the active Windows
power plan that Windows ships hidden from its own power options. With it off the processor stays at its
base clock: noticeably cooler and quieter under load, slower at peak. Two things to know:

- **The change lives in the Windows power plan, not in GhostDeck.** Unlike the profiles (which the EC
  forgets on a cold boot), it survives a reboot and stays in effect when the app is closed.
- **Nothing is lost.** Before writing "off" the app saves the plan's previous plugged-in and battery
  values, shows them in the card under *Saved*, and turning the switch back on writes exactly those
  values. *Restore Windows settings* (it appears only while the app holds something to restore) puts
  back every plan's original values and the power mode at once, and lists what comes back before it does.

**Choosing the turbo mode.** Two lists pick the exact mode Windows uses, plugged in and on battery
separately (for example Efficient Enabled on battery, Aggressive plugged in), each with a plain
description of what the mode does. *Disabled* in one list turns turbo off for that source only. The
**By profile** table can set these modes per GhostDeck profile; "no change" is the default. The full
guide, with every mode explained: [WINDOWS-POWER.md](WINDOWS-POWER.md).

**Windows power mode.** The same choice as Windows 11's *Settings → System → Power → Power mode*: best
power efficiency, balanced, best performance. Pick one directly, or pick **Auto: profile** and the mode
follows the GhostDeck profile (Silent and Super Battery → efficiency, Balanced → balanced, Extreme →
performance; the pencil next to *By profile* changes that). Windows may override the mode for a
while on its own (battery saver, for instance) - the card then says which mode Windows is applying.

**I removed GhostDeck while turbo was off.** The setting stays off, because it belongs to the Windows
plan. Either start GhostDeck once more and use *Restore Windows settings* (or `GhostDeck.exe --turbo on`),
or put it back from an administrator terminal - `2` is "Aggressive", the usual Windows default:

```
powercfg -setacvalueindex scheme_current sub_processor perfboostmode 2
powercfg -setdcvalueindex scheme_current sub_processor perfboostmode 2
powercfg -setactive scheme_current
```

The footer link *Show it there* makes the hidden setting visible in the Windows power options as well
(Control Panel → Power Options → Change advanced power settings → Processor power management). That is
a permanent change to Windows itself, optional, and GhostDeck does not need it to work. On laptops
with Modern Standby (most recent ones) Windows lists the setting only when it is marked to show on
such machines; GhostDeck sets that mark too, which is why `powercfg -attributes ... -ATTRIB_HIDE`
alone does not make it appear there.

## The fan speed shows "--" instead of a percentage or RPM. Is it broken?

Usually not, and MSI Center does the same thing on the same machine. Two separate causes:

**The fan is not spinning.** On a cool laptop the firmware stops a fan completely - most often the GPU fan on battery or at idle. A stopped fan has no speed to report: the controller returns nothing, so the app shows "--" rather than inventing a zero. Load the machine for a minute and both numbers come back. A discrete GPU that has powered down also reports no temperature, which is why its whole row can read "--" at once.

**The fan is spinning slower than a single byte can express** (GhostDeck up to 1.45.0 on most models). The tachometer register does not hold RPM, it holds a divisor: RPM = 480000 / value, stored in two bytes. Up to 1.45.0 GhostDeck read only the low byte on most models, and one byte cannot express anything below about **1880 RPM** - below that, what the low byte holds is not a reading. GhostDeck used to divide it anyway and reported speeds around 9958 RPM (issue #92); since v1.34.0 anything above 8000 RPM - well past the fastest fan ever logged on any model, 7206 - is treated as no reading and shown as "--", and since 1.46.0 every model is read as the two-byte value, so a slow fan shows its real speed instead.

If a fan is audibly roaring and still shows "--", that is worth reporting: open an issue with your model, firmware and what MSI Center or HWiNFO64 shows at that moment.

## GhostDeck shows a slightly different fan speed than HWiNFO64. Which one is right?

Both read the same register, and neither measures the fan with an instrument of its own. The register holds the time between two pulses of the fan's sensor, and a program turns it into RPM by dividing a constant by that value. GhostDeck uses MSI Center's own constant, 480000 - its formula is 60000000 / (value x 2 x 62.5): the controller counts 62.5 µs ticks, and the fan gives two pulses per revolution - which is also what the Linux kernel's [msi-wmi-platform documentation](https://docs.kernel.org/wmi/devices/msi-wmi-platform.html) gives. On the GE78HX, HWiNFO64's figures match a constant of 478000 to the rpm, so it shows about 0.4 % less: 3366 against GhostDeck's 3380 at the same register value. GhostDeck used 478000 itself up to 1.45.0; the change came with [#347](https://github.com/wygodad/ghostdeck/issues/347) ([TECHNICAL.md §16](TECHNICAL.md)).

## Where does the "CPU power" figure in watts come from, and why does my laptop not show it?

From the processor itself. Intel and AMD processors keep an energy counter for the whole chip (the "package": cores, cache, memory controller and the integrated graphics), and Windows publishes it as the **Energy Meter** performance counters. GhostDeck reads that counter the way it reads the CPU clock, with no driver, and shows the package power on Status (the box under the battery time, with a ? bubble), in the overlay and Dashboard if you add it, in `--status` as `cpuWatts`, and as the **CPU W** column of the power test. It is the same source monitoring tools call "CPU Package Power", so the figures should agree within a watt or two; GhostDeck reads once a second and rounds to whole watts on screen.

The box, the widget and the overlay row only appear when the processor exposes the counter. Some processors and some firmware do not, and then there is nothing to show; it is not a GhostDeck setting. The figure is what the processor reports about itself, not a measurement at the wall: the discrete graphics card, the screen and the rest of the laptop are not in it ([TECHNICAL.md §89](TECHNICAL.md)).

## The "curve target" ring says 85 %, but the fan speed changes with the profile. Which one is right?

Both are right - they answer different questions. The rpm number under the rings ("CPU: 3581 RPM") is the **measured** fan speed, read from the fan's tachometer; it matches HWiNFO64. The ring ("CPU curve target", "GPU curve target") is the **target from the fan curve**: the curve is a small table "at this temperature, run the fan at this percentage", and the controller shows which entry of that table it picked for the current temperature.

The profile you choose (Silent, Balanced, Extreme) then limits how fast the fan may actually go. Example from a GE76 Raider under the same heavy load: the ring stays at 85 % in all three profiles, while the fan runs at about 2800 rpm in Silent, 3580 rpm in Balanced and 5065 rpm in Extreme. On many boards Balanced stops the CPU fan at about 3560 rpm whatever the curve asks for; on a Vector GP76HX 12UHS it is about 4000 rpm, against 5100 rpm in Extreme. When the curve asks for less than that limit, the fan follows the ring.

The ring's scale goes up to 150 %, the same scale MSI's own fan settings use, and the "?" next to each ring repeats this explanation.

So: for "how fast is my fan spinning", read the rpm. For "how hard does the curve want it to spin at this temperature", read the ring. Up to v1.37 the rings were labelled "CPU fan" / "GPU fan", which suggested a speed; the value itself has not changed. Details and the data behind this: [TECHNICAL.md §76](TECHNICAL.md#76-the-fan-rings-show-the-curve-target-not-the-fan-speed-v138).

## Is Fan Boost faster than a curve at 100 % or 150 %?

It can be, and on some laptops by a lot. The fan curve and Fan Boost are two different things. The curve is a table the controller follows ("at this temperature, this percentage"); the editor goes up to 150 %, the same scale MSI's own fan settings use. Fan Boost is a separate switch that runs the fans at the controller's own maximum and ignores the curve while it is on.

How far the curve's top reaches depends on the board. On the GE78HX the fans do spin faster past 100 %. On the Crosshair A16 HX an owner's measurement ([discussion #299](https://github.com/wygodad/ghostdeck/discussions/299)) showed the curve stopping at about 5000 rpm at 100 %, with 150 % adding nothing, while Fan Boost took the same fans to about 7000 rpm. So for full speed, use Fan Boost on the Scenarios tab.

To see where your own laptop stops: Fan curve tab → **In action** → **Curve in action - fan sweep** → **Show diagnostics** → **Run the sweep**. It holds the fans at 30, 45, 60, 80, 100 and 150 % for a few seconds each, records the real rpm and puts your curve back afterwards. If the top step adds nothing, the result says so in one line, for example "Fan 1 (CPU): no gain above 100 % (about 4960 rpm)". Details: [TECHNICAL.md §17.3](TECHNICAL.md#173-the-fan-curve-tables).

## Why does my laptop boot with a different profile than the one I picked? Do settings survive a reboot?

They are not supposed to survive, and that is by design, not a fault. Profiles, fan curves and Fan Boost live in the Embedded Controller's working memory, which is **volatile**: every shutdown or reboot clears it, and the firmware starts the machine with its own defaults, exactly as if no tool had ever run. GhostDeck deliberately flashes nothing permanent - that is what keeps every change fully reversible.

To get your chosen profile back automatically, turn on **Settings → Power → "Restore profile after wake / at startup"** (there is a twin toggle for the fan curve). With it on, the app re-applies the last profile you picked every time it starts and after the machine wakes from sleep; combined with **Start with Windows**, the laptop lands on your profile at every boot. The **"Startup profile"** picker next to the toggle can also pin one fixed profile that wins at every app start, regardless of what ran last (waking from sleep still restores what was active before sleep). One exception: when the AC/battery auto-switch is enabled it takes precedence, since it already decides the profile for each power source.

## Is there any risk of damaging my laptop?

Very low. The app uses MSI's **official WMI interface** (the same channel MSI Center uses), writes only the exact register values MSI's own profiles use, and nothing is flashed: the profiles and fan curves are gone after a reboot, which brings the firmware's own values back. The Fn/Windows key swap is the exception: the laptop keeps it until you swap the keys back. On an **unrecognized firmware it stays read-only** and writes nothing. The CPU also keeps its own hardware thermal protection that no EC write can disable. Experimental models are opt-in and write only documented mode registers.

Two things go beyond what MSI's own software writes on your laptop, and both are opt-in. The **two-table test** (Report my model → Two-table test) writes flat fan curves into *both* fan-curve tables for about two and a half minutes and puts both back exactly as they were. If the laptop refuses a write while they go back, the app tries again, and tells you when it could not be done. The **"Write to both fan tables"** switch on the Fan curve page (single-fan laptops only) writes your curve into the second table as well, which MSI Center never touches; it saves that table when it goes on and restores it when it goes off. Each one lists every address it writes and asks for your consent before the first write. The whole story: [docs/TWO-FAN-TABLES.md](TWO-FAN-TABLES.md).

The **graphics mode switch** (Settings → *Experimental*, off by default) reaches further than the profiles. It changes one firmware setting of the laptop, two bits of it, and sends a request to the controller, the way MSI's own software does for the same switch, and then shuts the laptop down. Unlike a profile it does not go away with a restart: the laptop stays in the mode you picked until you switch again, and once the request has been sent it cannot be taken back, only switched again. That is why it sits behind a consent with a safety guide and a recovery bundle. What is written, address by address, and what to do when something does not go as expected: [GPU-SWITCH.md](GPU-SWITCH.md).

One more thing GhostDeck can add is not a write to the laptop at all, but to Windows: on a Windows without MSI's description of the hardware interface it adds its own, with your consent ([what that is](#ghostdeck-worked-before-but-after-a-clean-windows-install-it-says-unsupported-is-my-laptop-no-longer-supported)). The commands that then reach the controller are the same ones, through the same Windows driver, as with MSI's description.

## My antivirus / VirusTotal flags GhostDeck.exe - is it malware?

No - but the flag is understandable, and here is how to verify it yourself. GhostDeck ticks several boxes that antivirus heuristics dislike: it is a single-file exe that asks for administrator rights, talks to the Embedded Controller, registers global hotkeys and can update itself. Now and then an antivirus flags a release by mistake. In December 2026 one user's Microsoft Defender quarantined 1.51.0 as `Trojan:Script/Wacatac.B!ml` ([#485](https://github.com/wygodad/ghostdeck/issues/485)), and the file was submitted to Microsoft for review.

**If your antivirus removed GhostDeck:** first check the signature and the SHA-256 as described below. If both match, download the previous version from the [Releases](../../../releases) page, start it, and turn on Settings > General > Startup & tray > "Start with Windows" again, because the antivirus may have removed the startup task too. Then open an issue with the detection name and the version of your antivirus definitions.

One thing GhostDeck **never** does: it does not install or load any kernel driver of its own, and it does not bundle third-party low-level drivers of the WinRing0 class (a known-vulnerable driver family that Microsoft's own security tooling flags on sight in other hardware utilities). The only hardware path is MSI's own signed ACPI/WMI interface, carried by Windows' built-in `wmiacpi.sys` - deployed once by MSI's software, as described in the clean-install question above. If your antivirus ever reports a *driver* alongside GhostDeck, it did not come from us.

Since **v1.24.0 every release is digitally signed**: right-click the exe → Properties → **Digital Signatures** should show **"WYGODA DAWID FENIX INSPIRE"** (the developer's registered business) with a valid timestamp. A correct signature proves the file is an untampered official build; signing also gradually builds SmartScreen reputation, so "unknown publisher" warnings fade over time. Releases before 1.24.0 were unsigned.

Additional checks: compare the SHA-256 with the asset on the [Releases](../../../releases) page (`certutil -hashfile GhostDeck.exe SHA256` in a terminal) - every release is built from the public source by GitHub Actions, so the code that produced the exe is fully auditable, and you can always build it yourself (see the README). If a file claiming to be GhostDeck has no signature (v1.24.0+) or a *majority* of engines flag it, don't run it and tell us - that would not be our build.

## I pinned GhostDeck to the taskbar and Windows blocks it ("An App Control policy has blocked this file")

Nothing is broken - you have run into **Smart App Control**, a Windows 11 security feature that ships enabled on fresh installations. One of the things it blocks is **shortcut files (.lnk) that carry the "downloaded from the internet" marker**, and pinning an app creates exactly such a shortcut behind the taskbar button when the exe still carries that marker. That is why the app starts fine directly while the pinned button fails ([Microsoft's description](https://support.microsoft.com/en-us/windows/security/threat-malware-protection/smart-app-control-has-blocked-an-app-with-a-dangerous-file-extension)).

The fix: unpin the app, right-click the GhostDeck exe → **Properties** → tick **Unblock** at the bottom of the General tab → OK, then pin it again. If the button still fails, also delete the leftover shortcut: Win+R → `%AppData%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar` → delete `GhostDeck.lnk` → pin again. (First reported in discussion #106.)

## I pinned GhostDeck to the taskbar. Where is the jump list, and why does the pin show a plain icon?

Right-click the GhostDeck taskbar button (or the pinned icon) and the jump list is there: the profiles in your order, every scene, Fan Boost on / off and the panic reset. The button exists while the main window is open; the pinned icon works at any time, also through Win+Alt+<its position on the taskbar>. The tray icon has no jump list - Windows offers that only on the taskbar.

![The jump list on the pinned GhostDeck icon](images/jumplist.png)

Since 1.38 a pinned GhostDeck shows the icon style you chose in Settings (*Application icon*). A pin made with an older version keeps the plain exe icon and may show up next to the running window as a second button until the next sign-in - GhostDeck brings such a pin under its new identity when it starts, and Windows reads pins again when you sign in. Unpinning and pinning again does it at once.

## Can a Stream Deck, AutoHotkey or a browser bookmark switch my profile?

Yes - as a link: `ghostdeck://profile/silent`, `ghostdeck://scene/Gaming` (spaces as `%20`), `ghostdeck://fanboost/on/300`, `ghostdeck://refresh/max`, `ghostdeck://panic` and every other state-changing command of the [CLI](CLI.md). A Stream Deck *Open* or *Website* action, AutoHotkey's `Run`, the Run dialog (Win+R) or a shortcut launch it directly; a browser asks once whether to open GhostDeck, as it does for any such link. With the app running there is no administrator prompt. The registration lives in your own user profile (Settings → System → *ghostdeck:// links* removes it); `--status`, `--diag` and the maintainer commands are deliberately not reachable from a link, so a web page can never make GhostDeck write a file.

## Can GhostDeck give me the Fn+↓ crosshair from MSI Center?

Not that key, but yes to a crosshair. The `Fn+↓` combination is handled by MSI's own software: the Fn key goes from the laptop's controller to MSI's service, which draws the crosshair, so no other program can take that combination over. GhostDeck draws **its own crosshair** instead (Settings → Gaming → *Crosshair*): eleven shapes or your own PNG, with colour, size, line thickness, a dark rim, opacity, softness, rotation and an X/Y offset for games that aim a little below the centre. Switch it with a hotkey (`Ctrl+Alt+F12`, off until you enable it under Shortcuts), the tile on Scenarios, the tray menu, a scene, `--crosshair on` or `ghostdeck://crosshair/on`. Presets, a share code and PNG/SVG export are there too.

## The crosshair does not show in my game. Is it safe in online games?

GhostDeck draws the crosshair as a small window **over the screen**; it does not touch the game at all (no injection, no hooks into the game's process). That is also its one limit: a game running in **exclusive full-screen** mode owns the screen, and a window over it may stay invisible. Switch the game to *windowed* or *borderless windowed* mode and the crosshair appears; most modern games lose nothing in borderless mode.

On anti-cheat: plain windows over the screen (Discord, Steam, OBS and this one) are not what anti-cheat systems look for, and we found no documented ban for one. Two cautions remain, and the Settings card repeats them: some anti-cheat clients (FACEIT, for example) **block programs they do not recognise** from running next to the game, and a game's rules can be broader than the technology. In ranked online games, prefer the crosshair built into the game. The two options that watch the mouse buttons (the click effect and hide-while-aiming) use a low-level hook like the Windows-key lock; both are off by default.

## How do I keep several crosshairs, share one, or switch it automatically?

Settings → Gaming → *Crosshair* (the Gaming group opens on a Start view with a tile per feature). **Presets:** *Save as...* keeps the current look under a name, without limit; a preset stays selected while you edit it, marked *(modified)*, and *Save* writes the changes back. **Sharing:** *Copy code* puts a short share code (`GDX1.…`) on the clipboard, *Paste code* applies one from a friend; the code carries the settings, not a picture, so a custom image travels as an exported PNG. *Export* writes the crosshair as PNG, or as SVG for the built-in shapes. The settings backup (Settings → System) carries the presets and the custom picture. **Switching:** a hotkey (`Ctrl+Alt+F12`, enable it under Shortcuts), the tile on Scenarios, the tray menu, a tray-click action, the taskbar jump list, a scene field (off / on / on with a preset, so a gaming scene can bring its own crosshair), a game (see the next question), `GhostDeck.exe --crosshair on|off|preset "Name"|code GDX1.…` or `ghostdeck://crosshair/on`.

## How do I give a game its own crosshair, or a scene?

Two ways:

1. **Settings → Gaming → Games → *Add a game*.** Pick the game from *Played recently*, *Installed*, *Running now*, or
   use *Point to a file* and choose its .exe. Then pick a **crosshair** or a **scene** and press *Save*.
2. **In the report that appears after a game.** Click the button with the crosshair and pick one. The button is amber
   while the game has no crosshair. After the click the report no longer closes by itself; close it with the X.

From then on it comes on by itself when you start the game. A game has a crosshair *or* a scene, one of the two. A
scene can bring a crosshair of its own; when the one you picked does not say which, GhostDeck tells you and *Edit
scene* takes you to the place where you set it. A crosshair picked in the report after a game takes the place of a
scene, if the game had one.

![No crosshair yet, the list to pick from, and the crosshair set](images/games-after-game-crosshair.png)

**What happens after the game?** The crosshair you had before is back (or off, if it was off). With a scene, every
setting the scene changed goes back to what it was, and only those: a microphone that was on already when the scene
asked for it is not touched, so if you mute it during the game, it stays muted. If you want the scene to stay, switch
off *After the game, go back to what was on before* for that game. If you plugged the charger in or out during the game
and you use the AC / battery switch, the profile of the new power source is used instead; a battery rule or a schedule
that acted during the game comes into force again after it, except a battery rule you have changed since. Points you
moved on the *Fan curve* page during the game stay there, saved or not. A setting GhostDeck could not read before the game is left
alone, because it could not be put back; the change history names it, and also anything that did not go back. When you
close GhostDeck during a game, the settings go back at that moment. When you shut Windows down or restart it during a
game, they do not: the scene's settings stay, as after a scene you switched on by hand.

**When does a game count as started?** When it is in front, within about two seconds. Switching to the desktop does
not end it; closing the game does. Closing another program of the same game, for example a mod manager from its
folder, does not end it either, and one that you leave open does not start the scene again. When you switch to another
game from the list, that one takes over. A program that was in front for less than half a minute can have been only the
starter of the game, so after it closes GhostDeck waits up to 20 seconds for the game itself before it goes back.

**It does not come on.** Check the program name under the game on the list: some games start through a small launcher
and the game itself is another program. Start the game, switch to GhostDeck and add it from *Running now*. The same
helps when two games on the list have a program of the same name (*game.exe*) and one of them was moved or is on a
disk that is not connected: GhostDeck switches nothing on when it cannot tell which one is running. The crosshair needs windowed or borderless mode, see the question above.

## Does GhostDeck look through my disks to find games?

Not without your consent, and never through whole disks. *Played recently* is the list GhostDeck keeps anyway (Status
→ Gaming), and *Running now* shows the programs that have a window open. The *Installed* tab first shows a card with
the stores (Steam, GOG, Epic, Ubisoft, EA, Battle.net) and your own folders; you choose which ones, and nothing is
read until you press *I agree, find my games*. Then GhostDeck reads the stores' own lists of installed games, the
names and sizes of the .exe files inside those games' folders (to know which one is the game) and their icons.
A whole disk (`D:\`, or one that Windows shows as a folder) cannot be added: pick the folder on it where your games
are. Links inside that
folder that lead somewhere else are not followed.

![Where to look, the games of all stores in one list, and the search](images/games-find-installed.png)

The search field does not care about capital letters, accents or dots: *stalker* finds *S.T.A.L.K.E.R. 2*.
You can pick a game from the keyboard: the up and down arrows walk the list, Enter picks the marked game, and
Ctrl+Tab goes to the next of the four places. The store buttons above the list, *Search again* and *Change where to
look* are for the mouse.

The list stays on your computer, in `settings.json`. It is not in the weekly statistics, and the diagnostic package
leaves it out, together with the lines about games in the change history, the game's name in the file name of an FPS
snapshot and every file path in the error log. The names you give your scenes and presets do go into the package, so do
not name a scene after a game you want to keep to yourself. A settings file you export yourself does contain the list.

## What does the OverDrive switch do? Why don't I see it?

It makes the pixels of the laptop's built-in screen change colour faster, so moving things leave less of a blurry trail. On some screens fast movement then gets a thin bright or dark edge; if that bothers you, turn it off. It does not change the refresh rate or the FPS, and it does nothing on an external monitor. The switch is under Settings → Power → *Display* (from version 1.51).

It is shown only when the laptop reports the function **and** its screen is one MSI's own software offers OverDrive for. The same model is sold with different screens, so one laptop can have the switch and another of the same name not. With the lid closed or the built-in screen switched off, the switch is not shown either. When it is shown greyed out, the laptop is not answering at that moment.

![The OverDrive switch on the Display card and its explanation](images/settings_overdrive.png)

GhostDeck leaves OverDrive alone until you move the switch. After that it remembers your choice and sets it again when it starts and after sleep; if the built-in screen is off then, as soon as it comes on. MSI Center has its own switch and applies its own choice when it starts, so if you use both, set the same thing in both. Details: [TECHNICAL.md §94](TECHNICAL.md).

## Does GhostDeck switch MSI True Color profiles? (sRGB, Gamer, Movie, Anti-Blue, Office, AdobeRGB, Display P3)

Yes, as an **experimental, opt-in** feature since 1.39 (Settings → System → *MSI True Color*). MSI Center used to switch the True Color profile together with its scenario; GhostDeck can do the same with a **scene field** (*MSI True Color: leave alone / sRGB / Gamer / Movie / Anti-Blue / Office / AdobeRGB / Display P3*), by hand on the Settings card, from the tray menu, with `GhostDeck.exe --truecolor movie` or `ghostdeck://truecolor/movie`.

How it works, honestly: GhostDeck does **not** calculate colours and does not touch True Color's files, calibration or settings. It asks the **running True Color application** to switch, through the same undocumented window message True Color's own helper uses, and then reads back the profile True Color recorded in its registry. That record is what the card shows as *Recorded in True Color* (it follows Fn+A and True Color's own window too); *Last set by GhostDeck* is GhostDeck's own memory. Neither is a measurement of what the panel shows.

The limits, as of 17 October 2026: the mechanism is **confirmed on one laptop** (MSI Raider GE78HX 13VH, built-in display, True Color 5.1.24.0, Windows 11 Home 26H2 build 26300.9711), with all seven profiles switching and no True Color window appearing. On any **other True Color version** the switch stays off; the card offers a one-click test instead (it switches to another profile for five seconds and back, you say whether the colours changed, and a *yes* unlocks the switch on that machine). True Color must be **installed and running** (it normally starts with Windows; if you closed it, start it from the Start menu, GhostDeck never starts it for you). **External monitors and HDR** were not tested: the message carries no monitor parameter, so expect it to act on whatever True Color itself acts on. True Color's own automatic switching (AppSync) is left alone; GhostDeck sends one request per action and never re-asserts a profile in the background. No guarantee that it works, use at your own risk; the author is not responsible for the effects of using an undocumented MSI interface.

## My True Color is not version 5.1.24.0, or the card says it is not running. What now?

**Another version.** The card then says *installed, but this version has not been confirmed* and keeps the switch off, because the message GhostDeck sends is undocumented and was checked on 5.1.24.0 only. Press **Test on my version**: after a consent card GhostDeck asks True Color for another profile (Anti-Blue, or Movie when Anti-Blue is the recorded one), waits five seconds, asks for the previous profile again and then asks *you* whether the screen colours visibly changed and came back. Answer **yes only if you saw it** - the switch then turns on for that version on that computer (the answer is not exported with the settings, another laptop has another True Color). Answer no and nothing is recorded. If it worked for you, say so in a GitHub discussion with the True Color version and your laptop: one line in the project's confirmed-version list unlocks it for everyone with that version, without a test.

**Not running.** True Color normally starts with Windows and sits in the tray. If the card says it is not running (or a scene's history line says the True Color step was skipped), start it from the Start menu; GhostDeck never starts it for you, because starting it shows its window. **The switch is off.** Enable it on the card; with the switch off a scene skips its True Color field with a history line, and `--truecolor <profile>` or a link answers with a refusal (`--truecolor status` works always).

**What the card shows.** *Recorded in True Color* is what True Color itself last recorded, so it follows Fn+A and True Color's own window too, within a moment; *Last set by GhostDeck* is only GhostDeck's memory. Neither is a measurement of the panel. Switching to the profile that is already recorded sends nothing (*already recorded* in the history). Not tested, so not promised: external monitors, HDR, other laptops.

## My laptop has one fan and it never slows below ~2700 rpm, whatever curve I set. Why?

Because the controller keeps **two** fan-curve tables even on a single-fan laptop - one driven by the CPU temperature, one by the GPU temperature. On the two boards where this was measured with the app's two-table test, both Cyborg 15 ([#293](../../../issues/293), [#388](../../../issues/388)), the fan follows the **higher** of the two; other single-fan models have not been measured yet. MSI Center shows one slider and writes it into the first table only; the second keeps its factory curve, whose lowest step is about 38 %. GhostDeck does the same by default, so your curve can only ever lower the first table, and on a board that works this way the second one holds the fan up.

Two things help. Run the **two-table test** (Report my model → Two-table test, the fourth card on the start screen; about two and a half minutes) to see what your own board does. Then, if you want the fan to follow your curve alone, the Fan curve page has a **"Write to both fan tables"** switch on single-fan models: it is experimental, off by default, explains itself before it goes on, and switching it off puts the original second table back. With it on, the fan can slow below the factory minimum or stop at low temperatures; MSI's documentation says the firmware restarts the fan above a safe temperature, but the threshold is not published. Everything in one place: [docs/TWO-FAN-TABLES.md](TWO-FAN-TABLES.md).

**It used to go lower and now it does not.** Your model may have been marked as single-fan by a model-database update, which the app downloads on its own. Until then GhostDeck showed two graphs for it and wrote both tables; now it shows one graph and writes the first table only, as MSI Center does. The second table stays as it was, so the fan can be louder than your curve shows. If it is, run the two-table test, and when it says the fan follows both tables, turn on **"Write to both fan tables"** on the Fan curve page: your one curve then goes into both. It does not bring back a separate curve you had drawn for the second graph; that one stays in your preset and is not used. The update 20270201 did this for 17 models:

- **Cyborg:** Cyborg 14 A13VF, Cyborg A15 AI B2HWGKG / B2HWEKG
- **Thin:** GF63 Thin 11UC / 11SC, Thin GF63 12HW, Thin A15 B7VF (two firmware versions)
- **Modern:** Modern 14 B11M, Modern 14 B11MOU, Modern 15 B11M, Modern 15 B13M
- **Prestige:** Prestige 13 AI Evo A1MG, Prestige 13 AI+ Evo A2VMG, Prestige 14 A11SCX, Prestige 14 Evo A12M, Prestige 16 AI Evo B1MG, Prestige 16 AI+ Evo B2VMG
- **Creator:** Creator M14 A13VE

## Why does it ask for administrator (UAC)?

EC access via WMI requires elevation. Launching the app manually shows one UAC prompt; the *Start with Windows* option uses an elevated scheduled task so there's **no UAC nag at every logon**. Since 1.38 the exe no longer demands administrator rights by itself: the app asks for them when it starts for real, and a launch that only hands a command to the already running app (a jump-list entry, a `ghostdeck://` link, `GhostDeck.exe --profile Silent` from a script, a second double-click on the exe) runs without any prompt. A command run with no app running still prompts once, because it has to talk to the EC itself.

## Will there be a Linux version?

No, and not for lack of interest. GhostDeck is Windows through and through: the interface, the gaming overlay, the Windows power plans, the scheduled task that starts it, the hotkeys, and above all the road to the Embedded Controller, which on Windows is MSI's own WMI bridge. On Linux that road does not exist, so a Linux GhostDeck would be a second application written from scratch, not a port.

It would also duplicate two excellent projects that GhostDeck itself builds on and gladly recommends:

- **[msi-ec](https://github.com/BeardOverflow/msi-ec)** - the Linux kernel driver for MSI laptops: profiles (shift modes), fan modes, Cooler Boost, battery charge limit, keyboard backlight, webcam, Fn/Win swap. GhostDeck's model database is built on its register maps.
- **[MControlCenter](https://github.com/dmitry-s93/MControlCenter)** - the graphical app on top of msi-ec: profile switching, automatic switching on charger, battery limit, fan curve, temperature and fan readouts.

Check msi-ec's [list of supported devices](https://github.com/BeardOverflow/msi-ec/discussions/277) first; if your laptop is missing there, the msi-ec project is the place to report it.

---

## Is the in-app update safe? What does it check?

Yes, and since v1.42.0 it checks more than it used to. The Updates tab downloads the release file
from GitHub, then refuses to install it unless two things hold: the file carries a valid
Authenticode signature from the GhostDeck release identity (the same publisher you see under
Properties → Digital Signatures), and the version written into that signed file is the one the
release announced and newer than the version you run. A file that fails is deleted and the tab
tells you why; it is never started. The replacement itself is done step by step, and if a step fails the app tries to put the
previous program back and the tab reports it on the next start; if even that fails, the previous
program is left as `.bak` and the tab asks you to put it back by hand. A new program that starts and
dies at once is not detected. If you still run
a version older than v1.42.0, install this one by hand from the releases page: the updater in older
versions does not verify what it downloads.

## Why does GhostDeck 1.50 need .NET 10?

GhostDeck runs on Microsoft's .NET Desktop Runtime. Versions 1.35 to 1.48 ran on .NET 8, which Microsoft stopped supporting on 10 November 2026: it keeps working, but gets no more security fixes. From 1.50, GhostDeck runs on .NET 10, Microsoft's long-term support release, which gets fixes until November 2028.

What this means for you depends on the version you have:

1. **1.47 or 1.48:** update from the Updates tab as usual. If the app finds the .NET 10 Desktop Runtime on your computer, nothing else happens. If not, a card offers to install it together with the update, to open Microsoft's download page, or to cancel; see the next question.
2. **1.46 or earlier:** the updater in these versions does not know the new file name, so it opens the release page instead. Download `GhostDeck-win-x64-net10.exe` there. If Windows then says .NET needs to be installed, install the **.NET 10 Desktop Runtime (x64)** from [Microsoft's download page](https://dotnet.microsoft.com/download/dotnet/10.0) and start GhostDeck again.

Your settings, scenes and Dashboard stay as they are: they live in your profile folder, not in the program file.

## After updating, a Microsoft window asks me to install .NET instead of starting GhostDeck

That window comes from Microsoft's .NET, not from GhostDeck. It means that GhostDeck 1.50 or newer was started and .NET found no **.NET 10 Desktop Runtime (x64)** it can use, for example after downloading the file by hand. Nothing is broken:

1. Click **Yes** in the window. It opens Microsoft's download page.
2. Download and install the **.NET Desktop Runtime 10** for **Windows x64**.
3. Start GhostDeck again.

Your settings stay as they are. If GhostDeck updated itself and the new version has not started yet, the previous version is still next to it as `GhostDeck.exe.bak` (with the name of your file instead of `GhostDeck.exe`, if you renamed it): to go back, delete the new file and remove `.bak` from the old one.

## Does GhostDeck install anything on my computer?

No. GhostDeck is a single file. It does not install drivers, services or other programs, and it never asks you to. Two things reach beyond that single file, and each of them only happens when you press a button.

**The first is .NET at update time.** GhostDeck runs on Microsoft's .NET Desktop Runtime, which most computers already have because other programs installed it. When a GhostDeck update needs a newer .NET version than the one on your computer, the update does not go ahead on its own. GhostDeck shows a card with three choices:

- **Install with .NET** downloads Microsoft's own installer, checks that it is signed by Microsoft, installs .NET and then updates GhostDeck.
- **Download .NET myself** opens Microsoft's download page. After you install it, press Install again and the update goes through.
- **Cancel** keeps your current version exactly as it is.

![The card an update shows when it needs a newer .NET, and the card shown if installing .NET did not succeed](images/net_update_cards_sheet.png)

GhostDeck never installs .NET without that click, and never installs anything other than .NET. The details of what is checked before the installer runs are in [TECHNICAL.md §19.10](TECHNICAL.md#1910-ghostdeck-installs-nothing-with-one-exception-a-newer-net-runtime-at-update-time).

**The second is for a Windows that has no description of the laptop's control interface** (a fresh install that never had MSI Center). There GhostDeck offers to add its own: **two WMI class definitions** in Windows' WMI repository. That is all of it. No file is copied, no registry value is written, no driver or service is involved, and nothing of MSI's is touched. Where MSI's description is present, GhostDeck never adds them.

![The card that asks before GhostDeck adds its own description of the laptop's commands](images/own_wmi_ask.png)

Because the two definitions stay in Windows when GhostDeck's file is deleted, there is a way back: the card *Description of the laptop's commands* under **Settings → System** has a **Remove** button, and `GhostDeck.exe --wmi-description remove` does the same from a command line.

![The card Description of the laptop's commands under Settings → System in its four states: not added, added and in use, in Windows but not in use, incomplete or out of date](images/own_wmi_settings_card.png)

What exactly is added and how it was measured: [MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md). The exact text of the two definitions, with the public sources it was written from: [OWN-WMI-DESCRIPTION.md](OWN-WMI-DESCRIPTION.md).

## Print Screen / screenshot tools do nothing while the GhostDeck window is focused

A side effect of running with administrator rights (see the UAC question above). GhostDeck runs elevated, and Windows isolates elevated windows from normal-privilege programs: keys you press while an elevated window has focus are invisible to the helpers that make screenshots happen (the Print Screen → Snipping Tool trigger, clipboard managers, capture hotkeys of other tools). Click the desktop, the taskbar or any other window first and the same key works again - or run your screenshot tool as administrator. The window itself is perfectly capturable; only the key press is being isolated.

## Can I change how a Dashboard widget looks, or put the same widget there twice?

Yes to both, since 1.45. Hover a tile, click the ⋯ in its corner and pick *Settings…*: a card
shows the widget and follows every change before you save. What you can set depends on the
widget: colours from a palette of twelve, your own label, a segmented or a continuous dial, the
scale and the warning thresholds of a ring, which lines a chart draws, which profiles, switches,
scenes or disks a widget shows, and a choice of looks for Scenes and for the Charge limit.
*Defaults* puts the widget back as it comes.

The same ⋯ menu has *Duplicate*, and the catalogue adds another one of a widget that is already
there. Every copy has its own settings and size, so one widget can be a tile with only Silent in
it and another a tile with only Balanced. A Dashboard holds up to 200 widgets in all, copies
included. The Community tile is the one widget with nothing to set.

![Widget settings](images/dashboard_widget_settings.png)

## Can I save my Dashboard layout, or share it? Is a layout file safe to open?

*Edit layout* → *Layouts…* keeps the Dashboard of the moment under a name, loads one back, and
writes a layout to a `.json` file or reads one. A widget's settings card does the same for the
style of that one widget. After a load, *Undo the load* brings back the layout you had.

A file holds data only: widget types, sizes and settings, your own labels among them. There is
no code in it, no path and nothing about your computer. GhostDeck reads a file whole before it
changes anything, and a file that fails any check (too large, a value of the wrong kind, a text
with hidden characters, more widgets than a Dashboard holds) changes nothing at all. A pick of
scenes made on another computer names scenes of that computer: when none of them is on yours the
widget shows all your scenes, and when some are it shows those. The format is
described in [DASHBOARD-FILES.md](DASHBOARD-FILES.md).

## What are the history widgets? Do they make GhostDeck read the hardware more often?

*Temperature history*, *Fan target history* and *Fan speed history* are the charts of Status →
History as Dashboard widgets: the last 5, 15, 30 or 60 minutes, a line for the CPU and one for
the GPU. Move the cursor over a chart for the moment and the values.

They add no read. GhostDeck already keeps the last sixty minutes of these readings in memory
while it runs (one sample every three seconds, for the History view), and the widgets draw from
that. The history is never written to disk and starts empty at every launch, so a chart fills
up as time passes. A gap in a line is a reading that was not there: a graphics card that slept, or
the laptop itself.

![History widgets](images/dashboard_history.png)

## What does Status → Disks show? Does watching the writes wear the SSD itself?

Two things. **How much** is written to each physical drive: the rate now, the last hour, today,
seven days as bars (the arrows move them back a week at a time), the total since the drive was
new, the drive's own wear figure and what is left of its rated endurance. This part is always on:
every three seconds GhostDeck reads the counter Windows keeps for the drive, and once an hour the
drive's health page. And **what** the bytes go to, once you turn on *Track files and programs*:
the ten programs that wrote most and, drive by drive, the folders and files, for the last hour,
today, 7 days, 30 days, a year or all time.

Some questions the view answers at a glance:

- **Is it more than last week?** The percentage under a drive's bars. Next to it: the day the
  drive was written to most.
- **When does it happen?** The card *At what hour the most is written*, an average day of the last
  seven, and under it *The last seven days hour by hour*: one square per hour, brighter where more
  was written. Point at a square to read its day, hour and amount. A grey square means that nothing
  was written in that hour, or that GhostDeck was not running.
- **Does the drive get warm while it is written to?** Its temperature stands beside the rate, and
  turns amber from 70 °C. A drive that does not report its temperature has none there.
- **Is it my programs or Windows?** The card *Who writes to disk C*. "Program not identified" are
  files too small or too rare to look up, and what no file accounts for.
- **What is new today?** The mark "new" beside a program that was not among yesterday's ten, although
  it has written enough to be.
- **Which single file is it?** The card *Single files written to most*, with the program and the
  folder of each.

The last three need *Track files and programs*.

**To show it to somebody**, use *Save or copy this view* under the drives' cards: a picture (PNG) of
the drives, their days and hours and the programs, or the main figures as text for the clipboard.
For one drive only, press the camera in the corner of its card; it has the same two choices.
Your Windows user name is replaced by "…" in the folder paths. The names of other folders and of
programs stay as they are, so look at the picture before you post it.

The switch is off by default because it starts a listening session on Windows' own events about
disk writes (ETW, the mechanism the FPS counter uses for frames). Nothing is injected into any
program, and the names stay on your computer: the history file is not in the weekly statistics,
not in the model report and not in the diagnostic package, which also leaves out the alert's
entries and the list of exceptions.

The colours of a day's figure (up to 30 GB, 30 to 100 GB, above) say how much that is, not how
healthy the drive is. For the drive's health, read its wear figure: the sentence under it says
how many terabytes are left until that figure reaches 100 %, the maker's rated endurance, which
is not the day the drive stops.

What it costs: the history is one file of a few hundred kilobytes, written every ten minutes and
when the app closes; on the author's laptop with tracking on that is about 45 MB a day. Thirty
days are kept in detail, older days move to a small file per month with folders only. The card
*Stored data* at the bottom of the view shows what the history takes, deletes it month by month
and exports a range as CSV.

![Status → Disks](images/disks_view.png)

## Why do the numbers differ from Task Manager?

Task Manager's "I/O write bytes" column counts everything a program sends out, not only what goes to the disk: data passed between programs (pipes, IPC) and network traffic are in it too. A program can show gigabytes there and write almost nothing to the SSD. GhostDeck counts only what reached the disk: the totals come from the drive's own counter, and the list of files and programs comes from Windows' own events about disk writes. If you want to check the totals with a Windows tool, use Performance Monitor's counter "PhysicalDisk > Disk Write Bytes/sec": GhostDeck's totals are that same figure.

## How does the disk write alert work?

It is off until you turn it on in Settings → Automation. It watches two different things.

**One program.** Once a minute GhostDeck adds up what every program wrote to each disk in the last
hour and since midnight and compares it with two limits (5 GB an hour and 20 GB a day unless you
change them; 0 turns a limit off). The program furthest above its limit is reported once, and not
again the same day. When the program behind a file is not known, the folder is named instead. This
part needs *Track files and programs*, because without tracking no program is known.

**A whole disk.** *Daily limit, whole disk* is for everything written to one disk since midnight, by
all programs together. It catches a day on which ten programs each wrote a little. It is off until
you pick an amount, works without file tracking, and reports each disk once a day. With tracking on,
the card also names the three programs that wrote most.

The message about a program says who wrote how much to which disk and names the file written to
most. It comes
as the on-screen message, as a card and as a line in the change history. The card has *Show
details* (opens Status → Disks) and *Don't alert for this program*; the same exception can be
made from the ⋯ menu of a row on Status → Disks, or in the settings, where *+ Add* offers the
programs seen writing in the last thirty days. The card about a whole disk has *Alert settings* in
that place, since there is no program to leave out. The alert stops nothing and sends nothing.

![The alert's card](images/disks_alert_card.png)

![The card for a whole disk](images/disks_alert_disk_card.png)

## Can GhostDeck sum up the week's disk writes for me?

Yes, if you turn it on: Settings → Automation → *Weekly disk summary* → *Show the card every week*.
After a calendar week ends (Monday to Sunday) one card shows how much was written to each disk, how
that compares with the week before, the seven days as bars and the three programs that wrote most.
It takes no focus, waits while a game or another program fills the whole screen, and comes once for a
week. The first card is about the week in which you turned it on. The card's second button turns it
off for good.

You do not have to wait for it: *Last week's summary* in Status → Disks (and *Show last week now*
under the switch in Settings) opens it at any time, also with the switch off. The camera at the top
of the card saves it as a picture (PNG).

Two things to know when reading it. The figures cover the time GhostDeck was running. And programs
are named only while *Track files and programs* is on (Status → Disks); without it the card has the
disks and their days.

![The weekly card](images/disks_week_card.png)

## What does the frametime chart in the overlay show?

How long each of the game's frames took, over the last ten seconds. Turn it on under Settings → Gaming
with *Frametime chart (10 s)*; it is off by default.

- **A low, level line**: the game is smooth.
- **A spike with a red dot**: a stutter. Two that come right after each other, within a twelfth of a second,
  share one dot. The FPS number is an average over three seconds, so it hardly
  moves when a single frame hangs, although you feel it.
- **A line that moved up and stayed there**: the game got slower, for example in a heavier scene.

**What it cannot do, and what you can do about it:**

- **It is one to two seconds late and moves once a second.** Windows hands the frame times over with a
  short delay, and the overlay refreshes once a second. Overlays built into the game's own picture can be
  faster, but they do it by loading their code into the game; GhostDeck does not touch the game.
- **A game in exclusive full-screen mode may hide it**, like any window over the screen. Switch the game to
  *windowed* or *borderless* mode. If the game only offers full-screen, look at the Properties of its
  `.exe` file → Compatibility and leave *Disable fullscreen optimizations* unticked. According to
  [Microsoft](https://devblogs.microsoft.com/directx/demystifying-full-screen-optimizations/), Windows then
  runs many full-screen games as a borderless window, and overlays stay visible.

![A smooth game, one stutter, a game that slowed down, and the chart in the bar](images/overlay_frametime_chart.png)

## How do I keep the overlay on my second monitor, and the crosshair over the game?

Drag it there, or pick the monitor in Settings → Gaming → *Gaming overlay* → **Monitor**. Both do the same, and
GhostDeck remembers the monitor itself, not only a point on the desktop, so it also finds it after you rearrange the
screens in Windows. To drag the overlay, *Lock position* has to be off (`Ctrl+Shift+L`).

While that monitor is not connected, the overlay shows on the main one. The list then says *(not connected)*, and the
overlay goes back by itself when you connect the monitor again. If you drag it somewhere else in the meantime, the
new place is the one that is remembered.

The crosshair has its own **Monitor** list in Settings → Gaming → *Crosshair*, so it can stay over the game while the
overlay is on another monitor. It starts on the main monitor, and an unplugged monitor works the same way.

![The Monitor lists of the overlay and of the crosshair, and a list whose monitor is unplugged](images/overlay_monitor.png)

## What does "disk written" mean in the overlay and in the report after a game?

The overlay's *Disk write* row (Settings → Gaming, off by default) is what is being written to all
drives together right now, in MB/s, averaged over three seconds. The report after a game has the
amount written from the game's start to its last frame, and the average per second. Both come from
the drives' own counters, so they include everything that ran in that time: the game, its shader
cache, a recording, a download in the background and Windows itself. To see which program it was,
open Status → Disks with *Track files and programs* on.

![The report after a game with what was written to the disks](images/gaming_session_popup_disk.png)

## What does GhostDeck send, and why? (anonymous statistics)

Nothing, unless you turn it on. Since 1.44.0 the app can send **one small anonymous report a
week**, and in return it shows what other people use: which widgets are popular and how they are
rated (in the Dashboard's catalogue), a Statistics view with a world map of where GhostDeck runs,
and a Community tile. A card asks once, about half a minute after a start; closing it is a "no"
and it never comes back. If the report later starts carrying something the card did not name (as
in 1.46.0, the colour and dial style of your widgets), the card comes back once more and says what
changed, with *Keep sharing* and *Stop sharing*; until you answer, nothing is sent and the
community numbers wait with it. The switch is in **Settings → System**, next to two buttons: *What we
collect* (the same card again) and *Show what will be sent* (the report exactly as it would go
out now, also as the raw JSON).

The report holds the app version, the language, the board family, the Windows version, the
screen scale, which features you use, which widgets are on your Dashboard (since 1.46 with the
colour and the dial style picked for each, as one of the palette's names, nothing else of a
widget's settings) and how you rate them,
how often you switch profiles and the share of time in each, and your CPU and GPU model. It
holds **no identifier, no address, no names, no file or game names**, and no location finer
than the country, which the server reads from the connection at the moment of sending without
keeping the address. There is nothing in the report to tell two laptops of the same model apart,
and nothing to tie two weeks of the same laptop together.

The results come back as a signed file; the app checks the signature before it shows anything,
so nobody can feed it made-up numbers. Countries with only a few installs are left out of the
map on purpose. The whole mechanism, field by field: [TECHNICAL.md §87](TECHNICAL.md#87-anonymous-weekly-statistics-v144).

## How do I rate a widget, and does rating need the statistics?

On the Dashboard, hover a tile and click the ⋯ in its corner, then *Details and rating*: a card
shows the widget, its description, five stars for your rating and how others rate it. The same
card opens from a card in the Catalogue view or from a row of the panel in edit mode. Ratings
travel with the weekly report, so with the statistics off a star opens a card that offers to turn
them on first. Clicking the same star again clears your rating.
