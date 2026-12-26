# Older MSI laptops: the backup WMI path

> *Unofficial project - not affiliated with or endorsed by MSI. "MSI", "MSI Center" and "Dragon Center" are trademarks of Micro-Star International, used here descriptively only.*

This page is for owners of MSI laptops from the **Dragon Center generation** (roughly 2018 to 2021: Delta 15, GF65 Thin, GF63 Thin, GS75, GE75, GP75, Alpha 15, Bravo 15 and their relatives). On many of them GhostDeck used to show temperatures and nothing else. Since the backup WMI path exists, a growing number of them get profiles too. The first part explains in plain words what is going on and what to do. The last part is for readers who want the technical detail.

---

## 1. What is going on

Every MSI laptop has a small controller chip that holds the power profile and the fan mode. GhostDeck normally talks to it through an **interface** that MSI's own software uses too: a list of commands the firmware offers to Windows ("read this register", "write this value there"). On newer laptops that interface exists and GhostDeck uses it for everything.

On the Dragon Center generation the firmware **does not offer that interface at all**. Every command is refused, on every machine of that generation, whatever MSI software is installed. This is not something a reinstall, a driver or a setting fixes: the firmware simply never had it. (A different case, a freshly installed Windows that has no description of the laptop's classes yet, is in [section 2d](#2d-a-freshly-installed-windows).)

The same firmware does offer something else: **data blocks**. Think of them as a set of numbered boxes that Windows can read, and some of which Windows can write. Temperatures, fan speeds, the power profile and the fan mode each sit in a box. GhostDeck can work through those boxes instead of the interface. That is the **backup WMI path**.

The catch: the firmware decides which box is which, and the numbering is **not** the same thing as the register addresses GhostDeck knows from newer machines. So GhostDeck only uses the boxes on a model where somebody has checked, box by box, where everything is. That record is kept per model in the signed model database, and the owner of each model adds it with a report from the app.

![Two ways to the same controller: the method interface and the data blocks](images/wmi_two_paths.svg)

## 2. What you will see

GhostDeck checks the interface once at start. When it is refused, one of three things happens, depending on whether your model's block layout is on record.

![What GhostDeck decides at start](images/backup_path_decision.svg)

### 2a. Your model is on record: the backup path

Today that is the **GF65 Thin 10UE** (a tested model since 18 October 2026, the first of this generation), the **Delta 15 A5EFK** (its path test passed on 31 October 2026) and the **GS66 Stealth** (board `16V1`, since 20 October 2026; its first path test passed on 27 October 2026, and it is a tested model since 23 November 2026) and the **GE66 Raider 10SF** (board `1541`, since 29 October 2026; its path test passed on 1 November 2026) and the **GF65 Thin 10SCSXR / 10SD / 10SDR / 10SE / 10SER** (board `16W1`, since 8 November 2026, recognised from the version after 1.43.0) and the **GF63 Thin 9SC** (board `16R3`, since 11 November 2026, with model database 20261206; its path test passed the same day, and it is a tested model since 12 November 2026) and the **GF63 Thin 10U / 10SC / 10UC** (board `16R5`, since 11 November 2026, with model database 20261207) and the **GS66 Stealth 10UE / 10UH** (board `16V3`, since 15 November 2026, with model database 20261214; its path test passed the same day) and the **GL65 / GP65 Leopard 10S, GL65 Leopard 9SD** (board `16U7`, since 21 November 2026, with model database 20261218) and the **GS65 Stealth Thin 8RE / 8RF** (board `16Q2`, from model database 20270104; its path test does not start while the fan slot reads `0x8C`) and the **Alpha 15 A3DDK** (board `16U6`, from model database 20270108) and the **Bravo 15 B5DD** (board `158K`, from model database 20270121; its path test passed on 23 December 2026 and the model is tested from model database 20270129) and the **GF65 Thin 9SE / 9SD** (board `16W1` as well, from model database 20270122) and the **GF63 Thin 9SCSR** (board `16R4`, from model database 20270131) and the **GE76 Raider 10UE / 10UG** (board `17K2`, from model database 20270202; fan speed in percent only, without rpm). Status names your model, shows the firmware as the EC line and the BIOS version it was read from (for example `16W2EMS1 (BIOS E16W2IMS.105)`), and carries a note that the laptop works over the backup path.

![Status on the backup path](images/backup_path_status.png)

Temperatures, fan duty and fan RPM work right away, and the vendor's software does not have to be running, or to have run since the last boot: the laptop is recognised from its BIOS version, its EC version and its model name, not from the values Dragon Center leaves in the controller (until 1.46.0 a cold boot without Dragon Center showed the laptop as unsupported, [#230](../../../issues/230), and until 1.47.0 the path test refused to start after such a boot, [#368](../../../issues/368)). **Profile switching starts locked.** It unlocks after the **path test** (next section) has passed on your machine. Until then the profile tiles, hotkeys and the tray menu are there but refuse to switch, and the status badge says so.

On this path a few things are not available, because they would need boxes nobody has mapped yet: **Fan Boost, the charge limit and the webcam switch**. The **keyboard backlight** works where the model's entry has its box on record, today the GF65 Thin 10UE (its owner found it, #230); like the profiles, it unlocks once the path test has passed. The fan-curve editor is available where the model's entry has a verified curve, today the GF65 Thin 10UE, the GE66 Raider 10SF, the Delta 15 A5EFK, the GS66 Stealth 10UE / 10UH, the GF63 Thin 9SC and, from model database 20270128, the Bravo 15 B5DD. On this path the curve is verified by the path test's *Also check the fan curve* step, not by *Report my model → Fan curve*: that report reads controller registers these laptops do not expose, so on them it opens a card pointing to the path test instead.

### 2b. Your model is not on record, but the blocks look familiar: monitoring only

Three boards of three generations (Delta 15, GF65 Thin 10UE, GS75 Stealth 8SE) turned out to have exactly the same block layout. When your laptop's blocks look the same, GhostDeck trusts them for **reading**: Status shows the temperatures, the fan duty and the fan RPM, and the badge says *monitoring only*. Nothing is written.

![Monitoring only: temperatures and fan speeds, nothing written](images/monitoring_only_status.png)

A card at start tells you what unlocks more: one report.

![The card at start on a monitoring-only laptop](images/blocks_hint_card.png)

### 2c. Neither: temperatures only

When the blocks do not look like the known layout, GhostDeck shows the CPU and GPU temperature from the two boxes it is sure about and nothing else. The diagnostic package (Settings → System → Diagnostics) lists every block in full, which is what a new layout is worked out from.

### 2d. A freshly installed Windows

Everything above assumes that Windows can see the boxes at all. Windows shows a laptop's WMI classes to programs only when it has a description of them, and MSI's description arrives with MSI's software (Dragon Center or MSI Center), not with Windows. On a Windows that never had that software GhostDeck sees neither the interface nor the boxes.

**What to do there: install the MSI software your laptop came with, once.** After that the backup path works as described above.

From 1.51 GhostDeck offers a description of its own on a Windows without MSI's (the card *Description of the laptop's commands*). It describes the newer interface only, the one this generation's firmware does not have, so it does not help here. The card can still come up, because GhostDeck cannot tell before a real read. After *Add* GhostDeck makes a real read through the new definitions; a laptop of this generation cannot answer it, so GhostDeck takes its two definitions out again, says so and does not ask a second time. Windows is left as it was. Background: the [FAQ](FAQ.md#ghostdeck-worked-before-but-after-a-clean-windows-install-it-says-unsupported-is-my-laptop-no-longer-supported) and [MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md).

## 3. What to do

### If your model is on record: run the path test

The test proves, on your machine, that switching profiles through the blocks really works, and then unlocks it. It is offered as a card at start and sits in the tray menu as **Backup path test…**.

![The intro card of the path test](images/path_test_intro.png)

1. Plug in the charger and close games or heavy programs.
2. Press **Run the test**. Leave the switch *Also check the fan curve* on if you can spare a minute and a half more and do not mind the fan getting loud for a moment.
3. Do not switch profiles while it runs. The card shows the stage it is at; **Cancel** puts the original state back.

![The path test running](images/path_test_running.png)

4. Read the result. **Passed** means switching is unlocked on this machine from now on. **No reaction** means the bytes went in but the processor did not slow down in Super Battery; switching stays locked and the report has the raw numbers.

![The result card after a pass](images/path_test_result_gf65.png)

5. The report is a text file on your desktop, `ghostdeck-path-test-<firmware>-<date>.txt`. Please attach it to the issue for your model (for the GF65 Thin 10UE that is [#230](../../../issues/230), for the Delta 15 [#48](../../../issues/48), for the GS66 Stealth [#258](../../../issues/258)) or open a new one. One report per model is what tells us whether the layout holds on more than one machine.

The whole run takes about a minute and a half, about three minutes with the fan-curve check. Every value the test changes is put back at the end; if the run is interrupted, GhostDeck puts the values back at its next start.

### If the badge says monitoring only: send one report

1. Open the **Report** tab (the card at start takes you there, or tray menu → *Report my model…*).
2. Follow the steps: switch your MSI app (Dragon Center or MSI Center) to each scenario it offers and press **Capture** after each one. On this kind of laptop the capture reads the data blocks instead of the controller's memory. If your app has only three of the four scenarios, capture the three and say which one is missing.
3. Let the wizard open the pre-filled GitHub issue and submit it.

The report shows which boxes change between scenarios. From that, the model's entry (which box is the profile, which the fan mode, which values each scenario uses) is written and shipped through the signed model database, so your laptop starts working with the next database update, without a new release.

### If Status shows temperatures only

Open an issue with the diagnostic package (Settings → System → Diagnostics → *Create package*). The file `msi-wmi-blocks.txt` inside lists every block the firmware serves; that is the starting point for a new layout.

## 4. Safety

- GhostDeck never loads a driver and never touches the controller directly; both paths go through Windows's own ACPI-WMI mapper.
- On the backup path there is exactly one function that writes, and it checks three things every time: the test is running or has passed on this machine, the box is on the allow-list of the model's entry, and the value is one the model's own profiles use. Anything else is refused.
- The path test writes only the fan mode, the shift mode and, in the optional curve check, the speed values of one fan's table, raised to a value the table already contains. Temperature thresholds are never written.
- The original values are saved to a file before the first write and restored at the end, or at the next start if the run was interrupted.
- A pass is remembered for the firmware it was earned on. A settings file imported from another machine does not bring a pass with it.

---

## 5. Technical section

Readers who want the full write-up with the measurements will find it in [TECHNICAL.md §81](TECHNICAL.md#81-the-backup-wmi-path-data-blocks-when-the-method-interface-is-refused-issues-48-117-230); §39 covers the monitoring-only mode it grew from. This section is the condensed version with diagrams.

### 5.1 Two WMI surfaces, one controller

MSI exposes its embedded controller to Windows through ACPI-WMI, the mechanism where the firmware publishes a `_WDG` table of GUIDs and Windows's `wmiacpi.sys` turns each GUID into a WMI class in `root\wmi`. There are two kinds of entry in that table, and the two laptop generations ship different ones:

| | Method interface (the normal path) | Data blocks (the backup path) |
|---|---|---|
| WMI class | `MSI_ACPI`, methods `Get_Data` / `Set_Data` | `MSI_System`, `MSI_CPU`, `MSI_VGA`, `MSI_AP` (and more) |
| What a call carries | a 32-byte buffer: byte 0 = EC register address, byte 1 = value | one instance per index: `ACPI\PNP0C14\0_N`, value in a property named after the class |
| Firmware side | one ACPI method that reads or writes a register by address | one read routine (`WQxx`) and one write routine (`WSxx`) per block, with the firmware's own table from index to register |
| How GhostDeck names a register | by address: `0xD4` | by block and index: `MSI_System[9]` |
| Dragon Center generation | absent from `_WDG`; every call answers `0x8004100C` | served |
| Newer generations (e.g. GE78HX) | served | `MSI_CPU` and friends answer `0x8004100C` |

The second and third rows are the reason for the hard rule of this path: **a slot is addressed as block[index], recorded per model, and never derived from an EC address.** On the Delta 15, whose firmware table the owner decoded, `MSI_CPU[3]` is register `0x70` while `MSI_CPU[5..10]` are `0x6A..0x6F` and `MSI_AP[2]` is `0xCD`; the order of indices has nothing to do with the order of addresses.

### 5.2 The block layout on record

Three machines of three generations returned the same instance counts and the same slots (GhostDeck's own diagnostic packages, attached to #48, #117 and the GS75 survey):

| Slot | Meaning |
|---|---|
| `MSI_System[7]` | shift mode (`0xC1` comfort, `0xC4` turbo, `0xC2` eco - the same values as on the method interface) |
| `MSI_System[9]` | fan mode (`0x0D` auto, `0x1D` silent preset, `0x8D` advanced) |
| `MSI_CPU[1]`, `MSI_VGA[1]` | temperature, °C |
| `MSI_CPU[2]`, `MSI_VGA[2]` | fan duty, % |
| `MSI_CPU[4]`, `[5..10]`, `[11..17]` | fan-curve table: a 0-degree anchor, six thresholds, seven speeds (`MSI_VGA` the same for the GPU fan) |
| `MSI_AP[3]:[2]`, `MSI_AP[5]:[4]` | CPU / GPU tachometer: a byte pair, the high byte in the higher instance; RPM = 480000 / pair, 0 = stopped |

The layout fingerprint GhostDeck uses to recognise this layout on a machine without an entry: 19 instances in `MSI_CPU`, 18 in `MSI_VGA`, 21 in `MSI_System`, 8 in `MSI_AP`, and four constant markers (`MSI_CPU[0]` = 13, `MSI_System[1]` = 2, `MSI_System[19]` = 226, `MSI_AP[1]` = 20). `MSI_System[11]` is not one of them: on the GS66 Stealth of #268 it follows the scenario (Silent 5, Balanced 3, Extreme 2, Super Battery 5). On the GE76 Raider 10UE of #471 `MSI_CPU[0]` reads 5 instead of 13 while the slots in the table above, apart from the tachometers, hold what they hold elsewhere; that laptop is recognised through its entry, which does not depend on the fingerprint. The fingerprint only ever enables reading.

### 5.3 Naming the model

The EC version string is read from the `MSI_Software` block: one character per slot, in the layout newer boards keep at EC `0xA0` (on a GS75 Stealth 8SE, slots 6-33 hold `17G1EMS1.102`, `01252019`, `09:14:25`). When the block gives a version, it settles which EC line the laptop is. Measured on that one machine so far, so everything below stays as the fallback. Without a version, the model is named from the SMBIOS BIOS version. MSI BIOS versions read `E` + a four-character board code + three letters, usually a platform letter + `MS` (`E16W2IMS.105`) and on some units another pair (`E16V3INV.102`, recognised from the version after 1.48.0, [#415](../../../issues/415)), and the EC line of the same board starts with the same four characters (`16W2EMS1`). GhostDeck takes the backup path only when the board code maps to **exactly one** EC line in the database, that entry has a block layout, and the live values fit the layout (shift byte in the `0xC0` range, fan-mode byte ending in `D`, a plausible CPU temperature). When a board has two EC lines in the database, such as `16W1` (`16W1EMS1` / `16W1EMS2`), the laptop's own model name as Windows reports it (SMBIOS) says which one it is: the entry must list that exact variant, for example `GF65 Thin 10SDR`. If the name matches neither, the laptop stays unidentified and lands in monitoring only.

### 5.4 Writes and the gate

One function writes on this path, and it refuses anything that fails one of three checks: the gate is open, the slot is on the allow-list, the value is on that slot's list. The gate opens for the duration of the path test and stays open on a machine where the test has passed (stored per firmware label, not imported with settings). The allow-list is built from the model's entry: the shift-mode and fan-mode slots with the values its four profiles use; the curve slots and the advanced fan-mode value where the entry has a curve; and, during the test, the original values it has to put back. The transport is a WMI `Put()` on the instance found by index, which makes Windows call the block's write routine with the index and the value.

### 5.5 The path test

![The path test, stage by stage](images/path_test_flow.svg)

Before its first write the test reads the shift slot and the fan slot and starts only from a state it knows: a shift value of a Dragon Center or MSI Center scenario (`0xC?`), or `0x80`, the value the firmware holds after a cold boot when no MSI software has run since (accepted from 1.48.0; until then the test refused to start on it, [#368](../../../issues/368)), and a fan value ending in `D`. Whatever it finds there is what it writes back at the end.

The pass criterion compares work done, not bytes stored: the same synthetic all-core load the power test uses runs for 20 s in Extreme, Super Battery and Extreme again, the first 5 s of each are not counted (a processor may exceed its sustained limit for the first seconds in any mode), and the run passes when Super Battery delivers at most 90 % of the slower Extreme run. The line sits between the noise of two runs of the same mode (a few percent, up to 5 % seen on a busy machine) and the cost a power-saving mode is expected to have (tens of percent). Running Extreme on both sides of Super Battery keeps a machine that merely warmed up or cooled down from looking like a reaction. The known risk is on boards whose power limits take hold slowly: the test can report no reaction where switching works. That outcome locks the feature and leaves the raw shares in the report, from which the verdict can be judged and the criterion adjusted; the opposite error, unlocking a machine that does not react, is far less likely.

The optional fan-curve check raises every speed slot of the CPU fan's table to the highest value the table already holds, sets the fan mode to advanced, and watches the tachometer for 40 s in the comfort shift mode and 40 s in the turbo one. A rise of 500 RPM over the baseline counts as the fan following the table. Its verdict never changes the verdict of the test; it decides whether the curve editor is offered on that model.

### 5.6 Results so far

| Machine | Firmware | Result |
|---|---|---|
| GF65 Thin 10UE (owner, #230) | `16W2EMS1`, BIOS `E16W2IMS.105` | two runs on 8 October 2026, with and without Windows turbo boost: **passed** (Super Battery at 52 % and 34 % of Extreme), restore confirmed, the fan followed the raised table in both phases. Curve editor enabled for the model. On 18 October the owner confirmed that Silent is audibly quieter than Balanced and that switching stayed stable over days, and the entry was promoted to **tested**. A second owner (#331, BIOS version not given) sent a Dragon Center capture on 7 November 2026: the shift slot moved `C1`/`C1`/`C4`/`C2` as in the recipes, but the fan slot read `1C`/`0C`/`0C`/`0C` where the first owner's read `1D`/`0D`/`0D`/`0D`. The recipes stay as tested; his path test will show how they behave on his machine. |
| Delta 15 A5EFK (#48, discussion #241) | `15CKEMS1`, BIOS `E15CKAMS.110` | layout on record from the first owner's diagnostic package; his own measurement says the firmware follows the curve table only outside the two power-saving shift modes. A second owner's path test on 31 October 2026 (app 1.43.0, MSI Center services running) **passed**: every profile read back as written, the original state restored, Super Battery 75 % of Extreme's work (3147 vs 4140 MHz). The curve step agreed with the first owner: with the table raised, the controller's own duty readback said 80 % at 61 °C in the comfort shift mode, where its table asks for 60 %, and the fan rose to 4192 and 4748 rpm. Curve editor enabled for the model (DataVersion 20261123). Two MSI Center captures from the same laptop (#314 and #353, sent from a second account, MSI Center 2.0.75) showed the same state in all four columns, so those two show nothing about the scenarios; the recipes came from msi-ec. MSI Center captures with the scenarios switched followed: #367 (2.0.75, no real Silent) confirms Balanced, Extreme and Super Battery, and #441 (2.0.48, the real Silent) confirms all four. The two-table test and the fan sweep (#352, app 1.46.0, the first on this generation with two fans): fan 1 follows table 1 alone (25/25 and 25/45 → 2287 rpm, 45/25 and 45/45 → 2711), fan 2 follows table 2 (25/25 → 2171, 25/45 → 2705) with table 1 adding to it at 45/45 (3162); a table 2 of all zeros sent fan 2 to full speed (3834 rpm), a table 1 of all zeros stopped fan 1. Sweep: 30 to 100 % = 2628 to 3934 rpm (CPU) and 2408 to 3769 (GPU), nothing above 100 %, both fans answer within 1-2 s. A capture from another owner (#433, MSI Center 2.0.77, EC `15CKEMS1.108`) held the same state in all four columns. Tested once the owner confirms the two checks the test cannot make. |
| GS66 Stealth 10SF (#258), GS66 Stealth (#268) | `16V1EMS1`, BIOS `E16V1IMS.112` | layout on record since 20 October 2026, from the first owner's block report (every fingerprint marker). Recipes from msi-ec; switching Dragon Center scenarios moved neither the shift nor the fan slot in his capture. The same owner's second capture (#268, Dragon Center 2.0.149) moved both slots exactly to the entry's values: shift `C1`/`C1`/`C4`/`C2` and fan `1D`/`0D`/`0D`/`0D` for Silent, Balanced, Extreme and Super Battery. A second owner (#291, #292, Dragon Center 2.0.155) confirmed the same values in his capture and passed the path test on 27 October 2026: every profile read back as written, the original state restored, Super Battery 27 % of Extreme's work. The curve step was inconclusive (the fan already at full duty at 95 °C before the table was raised), so the curve stays off. On 23 November 2026 the second owner confirmed Silent quieter than Balanced under a light load and switching stable over days, so the model is **tested** (model database 20261221). |
| GS66 Stealth 10UH (#354) | `16V3EMS1.105`, BIOS `E16V3IMS.111` | layout on record since 15 November 2026 (DataVersion 20261214), from the owner's block report on Dragon Center 2.0.157 (every fingerprint marker). The scenarios moved the shift and fan slots to the entry's values for Silent (`C1`/`1D`), Balanced (`C1`/`0D`) and Extreme (`C4`/`0D`); the Super Battery column repeated Silent's values, so Super Battery (`C2`/`0D`, msi-ec) was unconfirmed by it. The owner's path test the same day (app 1.46.0) **passed**: every profile read back as written, Super Battery's `C2`/`0D` included, the original state restored, Super Battery 64 % of Extreme's work (1709 vs 2208 MHz), and the fan followed the raised table already in the comfort shift mode (2840 -> 4736 rpm, 6516 in turbo). Curve editor enabled for the model (DataVersion 20261215). Fan Boost was checked and is not possible on this board: in two diagnostic packages with Cooler Boost off and on, the only block value that changed apart from the tachometers was `MSI_System[14]` (143 and 73), but a test build that wrote 73 there for 30 seconds (16 November 2026) found it moving by itself between 183 and 190 before, during and after the write, the controller replaced the 73 at once, and the fans stayed at about 2740 rpm - a live reading, not the Cooler Boost switch. The owner later switched Cooler Boost outside GhostDeck by writing the controller directly through a kernel driver (PawnIO): register `0x98`, `0x02` off and `0x82` on (bit 7); GhostDeck loads no driver and the data blocks do not expose that register. On 9 December 2026 the owner confirmed Silent noticeably quieter than Balanced under a light load and switching stable, so the model is **tested** (model database 20270112). A second owner (#415, BIOS `E16V3INV.102`, EC `16V3ENV1.100` as the owner gave it, Dragon Center 2.0.158) sent a block report on 6 December 2026 with all four scenarios switched: the recipes 1:1, Super Battery's `C2`/`0D` included, so Super Battery is now confirmed by a capture too. That unit showed as unsupported until the BIOS shape `INV` was recognised (the version after 1.48.0). That owner's path test on 24 December 2026 (app 1.50.0, MSI's services running) **passed**: every profile read back as written, the original state restored, Super Battery 40 % of Extreme's work (1859 vs 4115 MHz). The curve check counted only the turbo phase: an external cooling table was running and the fan was already at 4615 rpm before the table was raised, so the comfort phase rose only to 4784 rpm, under the 500 rpm the check asks for (6000 in turbo). With the cooling table off the owner repeated it in Balanced: from about 2700-2900 to 4800 rpm, in line with the first owner's 2840 -> 4736. |
| GL65 Leopard 10SFK (#362) | `16U7EMS1.106` | layout on record since 21 November 2026 (DataVersion 20261218), from the owner's block report on Dragon Center 2.0.126 (same instance counts as the GS66). The scenarios moved the shift slot `C1`/`C1`/`C4`/`C2` and the fan slot `1D`/`0D`/`0D`/`0D` - the standard recipes, with a real Silent value, although msi-ec lists no Silent fan mode for this board. Waiting for the path test. |
| GE66 Raider 10SF (#303) | `1541EMS1`, BIOS `E1541IMS.10A` | layout on record since 29 October 2026, from the owner's block report (Dragon Center 2.0.158, same instance counts as the GS66). Switching Dragon Center scenarios moved the shift slot `C1`/`C1`/`C4`/`C2` and the fan slot `1D`/`0D`/`0D`/`0D` - the entry's recipes exactly. The owner's path test on 1 November 2026 (app 1.42.0, Dragon Center services running) **passed**: every profile read back as written, the original state restored, Super Battery 41 % of Extreme's work (926 vs 2188 MHz), and the fan followed the raised table already in the comfort shift mode (2394 -> 4192 rpm while the CPU cooled, 4748 in turbo). Curve editor enabled for the model (DataVersion 20261122). Tested once the owner confirms the two checks the test cannot make. |
| GF65 Thin 10SDR (#339) | `16W1EMS2` as the owner gave it, BIOS `E16W1IMS.50C` | layout on record since 8 November 2026, from the owner's block report: switching scenarios moved the shift slot `C1`/`C1`/`C4`/`C2` and the fan slot `1D`/`0D`/`0D`/`0D`, the recipes in the usual slots. A second owner's report (#436, a GF65 Thin 10SER, EC `16W1EMS2.103`, Dragon Center 2.0.157) shows the same values in all four scenarios. No path test yet. |
| GF63 Thin 9SC (#344) | `16R3EMS1.104`, MSI Center 2.0.49 | layout on record since 11 November 2026, from the owner's block report: switching MSI Center scenarios moved the fan slot `1D`/`0D`/`0D`/`0D` as in the recipes, while the shift slot stayed `C4` in all four columns, so the capture does not confirm the shift recipe. One fan (the second tachometer slot read 0). The owner's path test on 11 November 2026 (app 1.44.0, BIOS `E16R3IMS.108`) **passed**: every profile read back as written, the shift slot included (`C1`/`C1`/`C4`/`C2`), the original state restored, Super Battery 42 % of Extreme's work (1196 vs 2901 MHz). The curve step was inconclusive (the fan already at 85 %, the table's top value, at 95 °C before the table was raised), so the curve stayed off then. On 12 November 2026 the owner confirmed Silent audibly quiet and switching stable, so the model is **tested** (model database 20261211). A second owner (#368, the same EC version and BIOS, Dragon Center will not install) is recognised from 1.47.0; on 25 November 2026 that owner's path test refused to start, because after a cold boot with no MSI software the shift slot held the boot value `0x80` (fan `0x0D`). Nothing was written; the test accepts that value from 1.48.0. On 6 December 2026 that owner's path test on 1.48.0 **passed** after a cold boot with no MSI software (Super Battery 29 % of Extreme's work, the start value `0x80` put back), and its curve step was clear: with the table raised the fan went 3106 -> 3701 RPM while the CPU cooled 8 °C, so the curve is on for this model from model database 20270106. From model database 20270126 the entry is marked single-fan: the curve editor shows one curve and writes the first fan table, and the owner can turn on *Write to both fan tables (experimental)* under it. |
| GF63 Thin 10SC (#345) | `16R5EMS1.102`, BIOS `E16R5IMS.104`, Dragon Center 2 | layout on record since 11 November 2026, from the owner's block report (the same instance counts as the other boards of this generation). All four columns were identical (shift `C4`, fan `0D`), so the capture confirms no recipe; the recipes are msi-ec's. No path test yet. |
| Alpha 15 A3DDK (#403) | `16U6EMS1.102`, BIOS `E16U6AMS.10C`, MSI Center 2.0.48 | layout on record since 10 December 2026 (model database 20270108), from the owner's block report (the same instance counts as the other boards of this generation). No block slot moved with the MSI Center scenarios, although the owner reports the fans reacting to them, and Dragon Center no longer installs there, so no recipe is confirmed; the recipes are this generation's standard ones (the board is not in msi-ec). No path test yet. |
| Bravo 15 B5DD (#453) | `158KEMS1.111`, BIOS `E158KAMS.118`, MSI Center 2.0.48 | layout on record since 22 December 2026 (model database 20270121), from the owner's block report (the same instance counts and constant markers). The shift slot read `C1`/`C1`/`C1`/`C4` and the fan slot `0D`/`1D`/`0D`/`0D`: the recipes of Silent, Balanced and Extreme, one column late, so Super Battery was not on record from it. The owner's path test on 23 December 2026 (app 1.50.0, no MSI software running) **passed**: every profile read back as written, Super Battery's `C2`/`0D` included, the original state restored, Super Battery 61 % of Extreme's work (1989 vs 3244 MHz), and the fan followed the raised table already in the comfort shift mode (2303 -> 5106 rpm while the CPU cooled, 5088 in turbo). Curve editor enabled for the model (model database 20270128). The same day the owner confirmed Silent clearly quieter than Balanced under a light load and switching stable, so the model is **tested** (model database 20270129). |
| GF65 Thin 9SD (#458) | `16W1EMS1.102`, BIOS `E16W1IMS.10C`, Dragon Center 2.0 | layout on record since 22 December 2026 (model database 20270122), from the owner's block report (the same instance counts and constant markers). The shift slot read `C2`/`C0`/`C4`/`C4` and the fan slot `4D`/`8D`/`8D`/`8D`: eco and turbo match the recipes, the comfort mode and the Silent fan value are not on record. No path test yet. |
| GF63 Thin 9SCSR (#469) | `16R4EMS2.102`, BIOS `E16R4IMS.505`, Dragon Center 2.0.158 | layout on record since 26 December 2026 (model database 20270131), from the owner's block report (the same instance counts and all four markers). It is one idle reading with Dragon Center's services paused (shift `0x80`, fan `0D`), so it confirms no recipe; the recipes are msi-ec's. The second tachometer slot read 0, as on the single-fan GF63 Thin 9SC. No path test yet. |
| GE76 Raider 10UE (#471) | `17K2EMS1.103`, BIOS `E17K2IMS.10E`, Dragon Center 2.0.148 | layout on record since 26 December 2026 (model database 20270202), from the owner's block report (the same instance counts; three of the four markers, `MSI_CPU[0]` reads 5). Switching Dragon Center scenarios moved the shift slot `C1`/`C1`/`C4`/`C2` and the fan slot `1D`/`0D`/`0D`/`0D`: the recipes exactly, Super Battery included. The tachometer slots read 0 in all four captures with the fan duty at 58-67 % (CPU) and 48 % (GPU), so the entry has no tachometer: Status shows the duty without rpm, and the path test skips its fan-curve step. No path test yet. |
| GS65 Stealth Thin 8RF (#408) | `16Q2EMS1.T40`, BIOS `E16Q2IMS.112`, MSI Center 2.0.48 | layout on record since 5 December 2026 (DataVersion 20270104), from the owner's block report (the same instance counts and all four markers). All four columns were identical (shift `0x80`, fan `0x8C`, both outside the recipe set), so the capture confirms no recipe; the recipes are msi-ec's (CONF_G1_3 lists this firmware). Two fans. The path test does not start while the fan slot reads `0x8C`; asked for a report with Dragon Center switching the modes. |
| GS75 Stealth 8SE | `17G1EMS1.102` (read from `MSI_Software`), BIOS `E17G1IMS.111` | blocks served in the same layout, firmware without `MSI_ACPI`; no entry in the database yet, so it stays in monitoring only. |
| GS63VR 7RG Stealth Pro (#257) | board `16K3`, BIOS `E16K3IMS.116` | blocks served with the same instance counts and the four markers; `MSI_System[11]` read 3, which kept the laptop in temperatures only while that slot was part of the fingerprint. Without it the laptop is recognised for reading (monitoring only). In the owner's report the shift slot (`MSI_System[7]` = `0xC3`) and the fan slot (`MSI_System[9]` = `0x0C`) kept the same value in all four scenarios, so no recipe can be read from it. Asked whether switching scenarios changes anything audible and for the diagnostic package. |
| GS63VR Stealth Pro (#290) | firmware string not read on this path | second owner of the model; same layout, `MSI_System[7]` = `0x80` and `MSI_System[9]` = `0x0C` in all four captures. MSI Center does not open on this machine (laptops of this age shipped with Dragon Center), so nothing switched the mode between the captures. Fan value `0x0C` as on the GS75 and the GE63 Raider 8RF, the boards without a Silent fan value. Asked for a report with Dragon Center switching the modes. |

### 5.7 For developers

- The layout travels in the model database as an optional `blockPath` object per model (slots as `"MSI_System[7]"`, curve tables as class / tempFirst / speedFirst / count, and an optional `kbdBacklight` slot); older clients ignore the key.
- `msi-wmi-blocks.txt` in the diagnostic package lists eight blocks in full, then `MSI_Software` with the EC version found in it, with timings, the value property's type and `write` qualifier, and the block routine names found in the firmware table.
- `MSIPS_BLOCKS_FILE=<msi-wmi-blocks.txt>` with `MSIPS_BLOCKS_BIOS=<version>` replays a saved dump instead of querying WMI; writes land in the in-memory copy, `MSIPS_BLOCKS_STUCK=1` makes the copy ignore them. Every stage of the test, including a firmware that ignores writes, has been run this way against the dumps of all three machines.
- Source: `Core/EcBlocks.cs` (transport, fingerprint, dump), `Core/Ec.cs` (path detection, the gate), `Core/BackupPathTest.cs` (the test), `Forms/BackupTestForm.cs` (the cards), `UI/ReportPage.cs` (block capture in the report wizard).
