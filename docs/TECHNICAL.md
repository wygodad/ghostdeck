# MSI GE78HX — Restoring the "Silent" profile via the WMI EC interface

> Full per-firmware list of every recognised model: [SUPPORTED_MODELS.md](SUPPORTED_MODELS.md).
>
> *Unofficial project - not affiliated with or endorsed by MSI. "MSI", "MSI Center" and "Cooler Boost" are trademarks of Micro-Star International, used here descriptively only.*

Full documentation of the problem, the diagnostics, and the solution.
Work date: **2026-06-25**.

---

## 0. TL;DR

- **The problem:** MSI Center 2.0 (a regression from ~February 2025) removed the **Silent** profile. Only these were left: Super Battery (~15 W, too slow), Balanced (~62–75 W, fans scream), Extreme (loud). A quiet-but-usable ~38 W profile was missing.
- **Why ThrottleStop didn't help:** on this laptop the firmware holds a hard lock — the MSR power-limit register is locked by the BIOS, and MMIO is overwritten by Intel DTT. From Windows you cannot cap power with the classic tools.
- **Interim fix:** downgrade to **MSI Center 2.0.48** (still has Silent) + a durable block on auto-update.
- **Final solution (this repo):** set Silent **directly through MSI's official WMI interface** (`root\wmi` → `MSI_ACPI` → `Set_Data`), writing to the EC exactly the bytes MSI Center writes for Silent. Works on **any MSI Center version**, **without a driver**, **without RW-Everything**, **without disabling any security**.
- **Confirmed result:** under load PKG Power drops from **104 W → ~30 W**, fully reversible.

---

## 1. Hardware and system

| | |
|---|---|
| Model | **MSI Raider GE78HX 13VH** |
| Board | MS-17S1 |
| CPU | Intel Core **i9-13950HX** |
| BIOS | **E17S1IMS.114** (2025-10-16) |
| EC firmware | **17S1IMS1.114** |
| OS | Windows 11 Home 26200 |
| Environment | Docker Desktop + WSL2 active (→ hypervisor/VBS on) |

---

## 2. The problem

In **MSI Center 2.0**, MSI changed "User Scenario" and **cut the Silent profile**, replacing the lot with the "MSI AI Engine" etc. On the GE78HX, three extremes remained — all useless for quiet office/dev work:

| MSI profile | Real CPU draw | Problem |
|---|---|---|
| ECO-Silent / **Super Battery** | ~15 W | too slow, unusable for work |
| **Balanced** | ~62–75 W | fans scream |
| **Extreme Performance** | max | very loud; a manual fan curve doesn't help (CPU hits ~95 °C) |

Goal: get back **Silent** ≈ PL ~40 W, quiet, without daily BIOS fiddling.

This is a **known MSI regression** (confirmed on the MSI forum and in reviews), not a defect of this unit.

---

## 3. What we tried and why it did NOT work (firmware diagnostics)

Everything below was confirmed by measurement on the machine:

### 3.1 ThrottleStop — no real control
From `ThrottleStop.ini` and the TPL window:
- `NoSetPL=0xF` — TS had **power-limit setting disabled** (read-only).
- `MSRLock=0x1` — the **MSR power-limit register is BIOS-locked** (MSR PL1/PL2 stuck at 220 W).
- `SpeedShift=0` — EPP control in TS disabled (hence EPP attempts had no effect).
- Even after enabling TPL and writing via MMIO: **MMIO PL1 reverted to ~113–122 W**, because **Intel DTT overwrites it**. The entered 35/45 W was ignored.

**Conclusion:** MSR locked + MMIO owned by DTT → TS physically cannot cap power.

### 3.2 Stopping Intel DTT services — no effect
`ipfsvc` (Intel Innovation Platform Framework) and `dptftcs` stopped (`Stop-Service`) — **power still overwritten**. The policy is enforced in the kernel/EC, not in the user-mode service.

### 3.3 powercfg — frequency ceiling ignored
The "Maximum processor frequency" (PROCFREQMAX) setting **does not work under Intel Speed Shift / HWP** — the CPU manages its own p-states and ignores the OS limit.

### 3.4 EPP via powercfg — no audible effect
Setting EPP (PERFEPP) to ~75 didn't noticeably change behavior (DTT rules anyway).

### 3.5 RW-Everything — blocked by Windows
Trying the EC tool `RW-Everything` failed with "Driver cannot be loaded".
- Cause: `VulnerableDriverBlocklistEnable = 1` (Microsoft Vulnerable Driver Blocklist).
- Log: CodeIntegrity **Event 3077** — `RwDrv.sys ... did not meet ... code integrity policy`.
- `RwDrv.sys` and old `WinRing0` are on the vulnerable-driver list (abused by ransomware, incl. Akira 2025). They **cannot be loaded** without disabling the protection — which we deliberately avoided.

### 3.6 VBS/Hyper-V context (checked, NOT the cause)
`VirtualizationBasedSecurityStatus=2` (on), `HyperVisorPresent=True` — but because of **Docker Desktop + WSL2**, not Memory Integrity (HVCI off). VBS may affect undervolting (FIVR), **not** power limits. We didn't touch virtualization (the dev environment must keep working).

**Stage conclusion:** without unlocking the OC-lock in the hidden BIOS, you cannot cap power "by force" from Windows. So we took the path of the **legitimate MSI interface**.

---

## 4. Interim solution — downgrade to MSI Center 2.0.48

The Silent profile is not BIOS magic — it's **a ready-made policy that older MSI Center exposed as a button**.

1. Uninstall MSI Center 2.0.70.
2. Install **MSI Center 2.0.48.0** (has Silent → ~38 W, 66–74 °C, quiet).
3. Block auto-update (3 layers):
   - **Durable Store policy:** `HKLM\SOFTWARE\Policies\Microsoft\WindowsStore` → `AutoDownload` (DWORD) = `2`.
     (The in-app Store toggle is non-durable — Windows re-enables it. That was the source of "it updates itself".)
   - In MSI Center: uncheck Auto update for "MSI Center Update (SDK)" and "Features"; "Always update" off.
   - Firewall block on MSI servers.
   - Revert auto-update: `AutoDownload = 4`.

> MSI Center is a **Microsoft Store** app (`9426MICRO-STARINTERNATION.MSICenter`) — that's why blocking MSI's servers didn't stop updates. The UAC prompt at MSI Center launch (publisher Micro-Star, local `MSI Center.exe`) is normal elevation, not an update.

**Backup:** keep the 2.0.48 installer = a "restore button" in a minute.

---

## 5. The breakthrough — MSI's official WMI interface to the EC

Instead of fighting drivers, we checked **how MSI Center talks to the firmware**. It turned out to be **WMI** — no third-party driver at all.

### 5.1 Discovering the classes
In `root\wmi` there is a family of **`MSI_*`** classes: `MSI_ACPI`, `MSI_AP`, `MSI_CPU`, `MSI_Power`, `MSI_System`, `MSI_Device`, `MSI_Software`.

> Where these class definitions come from - a signed MSI resource DLL deployed with MSI
> Center, which is why a fresh Windows install lacks them - is covered in §62 and
> [MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md). On such a Windows the app can add its own
> description of the method interface (two classes under its own names, §93 and
> [OWN-WMI-DESCRIPTION.md](OWN-WMI-DESCRIPTION.md)).

### 5.2 MSI_ACPI methods
Instance: `ACPI\PNP0C14\0_0`. Methods include:
```
Get_EC, Set_EC, Get_Data, Set_Data, Get_Range, Set_Range,
Get_Fan, Set_Fan, Get_Power, Set_Power, Get_Thermal, Set_Thermal, ...
```
- **`Get_Data`** (in/out) = **read** an addressed EC byte.
- **`Set_Data`** (in/out) = **write** an addressed EC byte.
- `Get_EC` (out-only) = returns the **EC firmware version string** (e.g. `17S1IMS1.114` + date/time), not registers.

### 5.3 The buffer format — `Package_32`
The `Data` parameter is the embedded class **`Package_32`** = a single property **`Bytes` : UInt8[32]** (a 32-byte buffer).

**Decoded format:**
- **Read (`Get_Data`):** input `Bytes[0] = address`. Output `Bytes[0] = 01` (OK flag), **`Bytes[1] = value`**.
- **Write (`Set_Data`):** `Bytes[0] = address`, `Bytes[1] = value`.
- Requires administrator privileges.

### 5.4 EC register map (source: the msi-ec project, block `CONF_G2_10`, firmware 17S1IMS1.114)
| Function | Address | Values |
|---|---|---|
| **Shift Mode** | `0xD2` | Eco `0xC2`, Comfort `0xC1`, Turbo `0xC4` |
| **Fan Mode** | `0xD4` | Auto `0x0D`, **Silent `0x1D`**, Advanced `0x8D` |
| **Super Battery** | `0xEB` | mask `0x0F` |
| **Cooler Boost** | `0x98` | bit 7 |

> msi-ec is a Linux kernel driver — we use it **only as hardware documentation** (the EC address map is a property of the chip, not the OS). Nothing from Linux is run.

---

## 6. Measurements — what each scenario actually sets

### 6.1 Snapshot of 4 key addresses (after switching in MSI Center)
| Scenario | 0xD2 | 0xD4 | 0xEB | 0x98 |
|---|---|---|---|---|
| **Silent** | C1 | **1D** | 00 | 02 |
| Balanced | C1 | 0D | 00 | 02 |
| Extreme | C4 | 0D | 00 | 02 |
| Super Battery | C2 | 0D | 0F | 02 |

### 6.2 Full 256-byte EC diff (Silent vs the rest, sensor noise filtered out)
Stable (non-sensor) differences **Silent vs Balanced**:
| Address | Silent | Balanced | role |
|---|---|---|---|
| `0x34` | **00** | 01 | co-flag (see note) |
| `0x89` | **30** | 3C | (later: fan-speed sensor — see §8) |
| `0x91` | **50** | 5F | (later: fan-speed sensor — see §8) |
| `0xD4` | **1D** | 0D | fan mode = Silent |

> **Historical snapshot.** This is the original 2.0.x measurement (Silent `0x34=00`). Later work found `0x34` **floats dynamically** (`00`/`01` in the same profile) and is not what caps Silent — `0xD4=0x1D` is. The current canonical recipe is `0x34=00` **only in Extreme**, `0x01` elsewhere. See §17 and the reviewer notes in §19; do not treat this §6 value as authoritative.

> Purely sensor bytes (change on their own): e.g. `0x46/0x48/0x4A` (voltages/counters), `0x68`, `0x80` (temp), `0xC9/0xCB` (RPM), `0xF4` (temp). Ignored.

### 6.3 Complete scenario "recipes" (corrected — see §8; `0x34` canonicalised per §19)
| Scenario | 0xD2 | 0x34 | 0xEB | 0xD4 |
|---|---|---|---|---|
| **SILENT** | C1 | 01 | 00 | **1D** |
| **BALANCED** | C1 | 01 | 00 | 0D |
| **EXTREME** | C4 | 00 | 00 | 0D |
| **SUPER BATTERY** | C2 | 01 | 0F | 0D |

> `0x34` is dynamic and not what caps Silent (`0xD4=0x1D` is). Values shown are the canonical recipe (`00` only in Extreme); the original 2.0.x measurement caught Silent at `00`. See §19.1.

---

## 7. Write test — proof the power cap lives in the EC

A reversible test script (auto-revert) wrote the Silent recipe in phases while physically on **Balanced**, under **TS Bench** load, watching PKG Power in ThrottleStop:

| Phase | Written | PKG Power | Clock | Temp | Noise |
|---|---|---|---|---|---|
| 1 | `0xD4=1D` | **32 W** | 2.1 GHz | 65 °C | quiet |
| 2 | +`0x34=00` | 28 W | 2.0 GHz | 65 °C | quiet |
| 3 | +`0x89=30,0x91=50` | 27 W | 2.1 GHz | 65 °C | quiet |
| revert | Balanced values | **104 W** | 3.76 GHz | **95 °C** | loud |

**Conclusions:**
- The power cap is **in the EC** and we control it fully via WMI: 104 W → ~30 W under identical load.
- **The key lever is `0xD4=0x1D`** (fan mode = Silent) — the EC firmware ties it to the power cap. Phase 1 alone did it; the rest only fine-tunes.
- Fully **reversible**; during the test MSI Center **did not overwrite** the writes (it doesn't poll the EC in a loop, only on events).

---

## 8. Correction — `0x89`/`0x91` are sensors, not settings

Analysis of msi-ec (CONF_G2_10) showed that `0x89` and `0x91` are **fan-speed read registers** (CPU fan `0x71`, GPU fan `0x89`), **not** settings. In the dumps they differed only because the fans were spinning differently in each scenario. **They were removed from the recipes.** The power cap comes from `0xD4=1D` (+ `0x34`), so Silent works identically and the write is clean (no more false "not accepted").

Extra EC addresses (for the app's Status window): CPU temp `0x68`, GPU temp `0x80`, CPU fan `0x71` (%), GPU fan `0x89` (%), **charge limit `0xD7` = `0x80 | percent`** (10–100).

---

## 9. Final solution — files and usage

Standalone scripts (in the repo: `scripts/`):

| File | Role |
|---|---|
| `Silent.cmd` | double-click → UAC → sets **Silent** |
| `Balanced.cmd` | double-click → UAC → sets **Balanced** |
| `Silent.ps1` / `Balanced.ps1` | logic (EC write via MSI WMI, self-elevation, readback) |
| `Set-MsiProfile.ps1` | `-Mode Silent\|Balanced\|Extreme\|SuperBattery` (set profile from the command line) |
| `diagnostics/msi_ec_snapshot.ps1` | read 4 addresses in each mode (for re-verification) |
| `diagnostics/msi_ec_fulldump.ps1` | full 256-byte EC dump in each mode (for diffing) |
| `diagnostics/msi_silent_TEST.ps1` | phased test with auto-revert (for re-validation) |

**Usage:** double-click `Silent.cmd` → "Yes" at UAC → a window flashes, shows the written bytes, and closes. Profile set, **independent of the MSI Center version**.

### Technical core (to reproduce manually)
```powershell
$inst = Get-CimInstance -Namespace root\wmi -ClassName MSI_ACPI
function WriteEC([byte]$a,[byte]$v){
  $b = New-Object byte[] 32; $b[0]=$a; $b[1]=$v
  $pkg = New-CimInstance -Namespace root\wmi -ClassName Package_32 -ClientOnly -Property @{Bytes=$b}
  [void](Invoke-CimMethod -InputObject $inst -MethodName Set_Data -Arguments @{Data=$pkg})
}
# SILENT:  (0x34 is dynamic; canonical is 0x01 here, 0x00 only in Extreme — see §19.1. 0xD4=1D is what caps power)
WriteEC 0xD2 0xC1; WriteEC 0x34 0x01; WriteEC 0xEB 0x00; WriteEC 0xD4 0x1D
```

---

## 10. Limitations and notes

- **The profile may revert** after clicking a scenario in MSI Center or after sleep/resume. Fix: run Silent again (or use the app, which re-syncs).
- **After a BIOS/EC firmware update** the addresses may change — you must **re-derive the recipe** (procedure below). So: don't update the BIOS without need.
- Requires administrator privileges (hence UAC).
- This is the EC, not flashing — a bad write clears on reboot; the CPU has an independent thermal guard (PROCHOT 95 °C).

---

## 11. Re-derivation procedure after a BIOS update

> **Shortcut:** for adding a *new model* (not re-deriving after a BIOS update), the app's tray
> menu → **Report my model…** automates steps 2–3 below: it captures a full read-only EC dump in
> each MSI Center scenario, diffs them, and opens a pre-filled GitHub issue. The manual flow below
> stays the reference for analysis and for re-derivation after a firmware change.

1. Install MSI Center with a working Silent (or use 2.0.48) — you need a live reference.
2. `pwsh -ExecutionPolicy Bypass -File scripts/diagnostics/msi_ec_fulldump.ps1` → switch scenarios (Silent/Balanced/Extreme/Super Battery).
3. Compare `[SILENT]` vs `[BALANCED]`, filter out sensor noise → new values for `0x34/0xD4` (and possibly new addresses from the current msi-ec).
4. Put the new values into the recipes (`Profiles.cs` in the app, or `Silent.ps1`/`Balanced.ps1`).

---

## 12. Why this solution is safe

- It writes **only the values MSI Center itself sets** for a given scenario — like clicking the button, but over the same channel.
- It uses the **official MSI WMI interface** (ACPI/firmware), not a suspicious driver.
- It **does not disable** the Vulnerable Driver Blocklist or any other security.
- It **does not touch** the BIOS, VBS, Hyper-V, or the Docker/WSL2 environment.
- After each write it **reads back** for verification; it is fully reversible.

---

## 13. Sources

- BeardOverflow/msi-ec — driver and EC register maps: https://github.com/BeardOverflow/msi-ec
- msi-ec.c (config for 17S1IMS1.114, block CONF_G2_10): https://github.com/BeardOverflow/msi-ec/blob/main/msi-ec.c
- Issue #542 — Raider GE78 HX 13V, EC 17S1IMS1.114: https://github.com/BeardOverflow/msi-ec/issues/542
- MSI forum — "MSI Center update has removed silent mode": https://forum-en.msi.com/index.php?threads/msi-center-update-has-removed-silent-mode.409919/
- Microsoft Vulnerable Driver Blocklist: https://learn.microsoft.com/en-us/windows/security/application-security/application-control/app-control-for-business/design/microsoft-recommended-driver-block-rules
- Akira ransomware abuses rwdrv.sys (GuidePoint): https://www.guidepointsecurity.com/newsroom/akira-ransomware-abuses-cpu-tuning-tool-to-disable-microsoft-defender/
- PawnIO (clean alternative ring0 driver, if ever needed): https://poorlydocumented.com/2025/09/replacing-winring0-in-fan-control-with-pawnio/

---

## 14. EC value cheat sheet

```
Addr   Silent  Balanced  Extreme  SuperBattery   Meaning
0xD2    C1       C1        C4        C2            shift mode (Comfort/Turbo/Eco)
0x34    01       01        00        01            dynamic, inferred "Extreme unlock" (00 only in Extreme) — see §19
0xD4    1D       0D        0D        0D            fan mode (Silent/Auto)  <-- KEY (this is what caps Silent)
0x89    —        —         —         —             SENSOR: GPU fan speed (%) - NOT a setting
0x91    —        —         —         —             SENSOR (dynamic) - ignore
0xEB    00       00        00        0F            super battery (mask 0x0F)
0x98    02       02        02        02            (cooler boost bit7 — constant)
```

**Other bytes seen in captures** (GhostDeck writes none of the ones marked *not used*; the addresses
are the modern layout's):

| Byte | Meaning | In GhostDeck |
|---|---|---|
| `0x2E` bit 1 | camera switch | written by the webcam switch |
| `0x2E` bit 4, bit 5 | display OverDrive on / off, and which of two strengths the panel takes (§94) | written by the OverDrive switch |
| `0x2F` bit 1 | MSI Center reads it as "this board has a camera switch"; GhostDeck reads 0 as "camera blocked". 0 in every capture from `15M1IMS2`, `15M2IMS2`, `17S1IMS2`, `17S2IMS2` and `1594EMS1`; it also differs between firmware versions of one board (`1841EMS1`) | read and written by the camera block |
| `0x2F` bit 4 | the laptop supports OverDrive (§94) | read |
| `0x50`, `0x51` | Manual mode (`0xD2 = C6`): CPU limits PL1 and PL2 in watts | not used |
| `0x60`, `0x61` | Manual mode on `1824EMS1` / `15M3EMS1`: GPU Dynamic Boost (bit 7 + watts, `99` = 25 W) and GPU temperature target (`57` = 87 C) | not used |
| `0xD9` bit 3 | the board offers Manual limits: set on `15M1IMS2`, `15M2IMS2`, `15M3EMS1`, `17S1IMS2`, `17S2IMS2`, `1824EMS1`, `2651EMS1`, `2653EMS1`; clear on `15M1IMS1`, `15M2IMS1`, `17S1IMS1`, `17S2IMS1` | not used |
| `0xD9` bit 4 | goes on together with Apex (`0xD2 = C5`); clear with Apex on in a Raider A16 HX B8WH dump (`265KIMS1`, #360) | not used |
| `0xDB` | USB logo light on a few older models | not used |
| `0xE8` / `0xBF` bit 4 | Fn / Windows key swap (§47) | written by the key swap |
| `0xF8:F9`, `0xD8:D9` | tachometer pairs of the third and fourth fan, 480000 / value like the first two. Third: `16V2EMS1`-`16V5EMS1`, `16Q3EMS1`, `17M1EMS1`, `17M1EMS2`, `2651EMS1`; four fans: `17Q1IMS1`, `17Q2IMS1` | not used |
| `0x34`, `0xD6`, `0xEB` | move together with the mode when MSI Center switches it; what the firmware does with them is not known in full (`0xD6`: §67) | written by the recipes that carry them |

`0xEB` stays `00` in Super Battery on nearly every AMD board (exception: `159KIMS1`), so a missing `0F`
there is not a capture error.

Boards whose entry records a **fourth shift value** (usually `0xC5`, named "Apex" after the
vendor tile) have a fifth `0xD2` state above turbo; it is per-model data, never a constant.
Detection maps it to Extreme, the power test measures it as its own step, and with the Apex
switch enabled the Extreme profile writes it instead of `0xC4` — see §60.2 and §70.

---

## 15. The native app - `GhostDeck.exe` (C# .NET 10)

A full-featured program that supersedes the PS scripts (kept as a backend/reference).

> **UI rendering internals** (how the Status tab and gaming overlay stay sharp + smooth at any DPI,
> and how the other tabs are drawn) are documented separately in [RENDERING.md](RENDERING.md).

**Download:** the latest `GhostDeck-win-x64-net10.exe` from the repo's **Releases**. Single-file, framework-dependent (~2.5 MB), no install; requires the .NET 10 Desktop Runtime (1.35.0 to 1.48.x: .NET 8, asset `GhostDeck-win-x64.exe`). Build: `dotnet publish -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true`.

**.NET 10 (1.50.0).** .NET 8 left Microsoft's support on 10 November 2026; .NET 10 is the long-term support release (support until November 2028). The move came in two releases: 1.47.0 taught the updater to read the .NET a release needs from the asset name and to ask before installing it (§19.10), 1.50.0 is the first build on .NET 10, published as `GhostDeck-win-x64-net10.exe`. What changed in the code: the target framework and `System.Management` 10.0.x; the WinForms designer analyzer WFO1000 (an error by default from .NET 9) is switched off in `.editorconfig`, because GhostDeck has no designer files, and `tools/designer-guard.py` fails CI the moment a `*.Designer.cs` or `*.resx` file appears; the Authenticode signer is read from `WinVerifyTrust`'s own state instead of `X509Certificate.CreateFromSignedFile`, which is obsolete from .NET 9 (SYSLIB0057). The preview tool rendered 129 screens from a .NET 8 and a .NET 10 build of the same code: every difference came from live readings, none from the runtime.

**Features:**
- Tray icon (color = active profile), menu with 4 profiles, left-click = cycle.
- **15 languages** (EN/PL/DE/FR/ES/中文简体/PT-BR/RU + since v1.34 日本語/한국어/中文繁體/TR/VI/ID/IT) — "Language" menu + dropdown in Settings.
- **Per-profile color** — 12 swatches (Settings → Colors); affects the OSD and the icon.
- **Global hotkeys**, rebindable (default Ctrl+Alt+F1–F4 + Ctrl+Alt+P).
- **OSD** "MSI · PROFILE" (profile color, no focus stealing, fade-out).
- **Status window** — live: CPU/GPU temp (`0x68`/`0x80`), fan % (`0x71`/`0x89`), charge limit (`0xD7`), EC firmware, switch count, time in profile, autostart, version.
- **Autostart** = scheduled task (ONLOGON, RL HIGHEST) created/removed from Settings.
- **AC/battery auto-switch** — OFF by default (so it won't collide with MSI), with a profile choice for AC and battery.
- **External sync** — polls the EC every 3 s; if MSI Center/anything changes the profile, the tray/OSD/menu re-sync automatically.
- **Battery charge limit** — Don't change / 100% / 80% / 60% (`0xD7 = 0x80 | %`).
- `requireAdministrator` manifest (EC write); settings in `%AppData%\GhostDeck\settings.json`.

**EC in C#:** `System.Management` → `ManagementClass("root\\wmi","Package_32")` + `MSI_ACPI.Get_Data/Set_Data` (the same channel as the scripts).

**Screenshots:**

| Tray menu | Scenarios |
|:---:|:---:|
| ![Tray menu](images/tray-menu.png) | ![Scenarios](images/scenarios.png) |
| Status | Settings |
| ![Status](images/status.png) | ![Settings](images/settings.png) |
| Report my model | Updates |
| ![Report my model](images/report_my_model.png) | ![Updates](images/updates.png) |
| Fan curve | Change log |
| ![Fan curve](images/fan_curve.png) | ![Change log](images/change_log.png) |

## 16. Hidden test / discovery tools (Ctrl+Shift+T)

The main window has a hidden developer dialog for probing the EC on new hardware. It is intentionally not shown in the UI; open it with **Ctrl+Shift+T** while the main window is focused (`TestDialog.cs`, wired in `MainForm`).

It provides, all gated on the normal write-safety rules (Tested / opted-in Experimental):

- **RPM finder** — two read-only EC scans at different fan speeds. The fan tachometer is the byte pair whose value changes between scans; `RPM = 480000 / value` (the vendor's formula, below; 478000 up to 1.45.0). First found on the Raider GE78HX 13V (`17S1IMS1`) as **`0xC9` = CPU fan (Fan 1)**, **`0xCB` = GPU fan (Fan 2)**, within ~1% of MSI Center; since 1.46.0 the finder and the live readout work on the pairs `0xC8:0xC9` / `0xCA:0xCB`.

  **Plausibility ceiling (v1.34.0, issue #92).** Read as a single byte, as every tachometer was
  read then, the register cannot express anything below `478000/255` = **1874 RPM**: once a fan
  slowed past that, the value left in the low byte was not a reading, and dividing it anyway
  produced ~9958 RPM in Status and in reports. Readings above **8000 RPM** are therefore dropped
  (shown as "--"); the fastest fan ever logged on any model is 7206 RPM, on a GE66 under load
  with Fan Boost. With the pairs the floor is gone; the ceiling still catches a value torn
  between EC updates.

  **Wide (16-bit) tachometers.** The EC holds the divisor as a big-endian byte pair -
  `0xC8:0xC9` (CPU) / `0xCA:0xCB` (GPU) on every carrier so far, with
  `RPM = 480000 / value`. A single-byte read of such a pair is exactly what produced the
  ~10000-RPM garbage that kept RPM disabled on these boards. Carriers: `17L5EMS1` (found in
  issue #76; the 1.37.0 readout matches HWiNFO64 to the rpm on both fans under load,
  5901 / 5690 RPM), `1585EMS1` (#90), `15Q3EMS1` (CPU pair only - single fan, #145; confirmed against HWiNFO64 on 1.37.0), `15T1EMS1`
  (CPU pair only - single fan, #174), `1545IMS1` (#164), `1833EMS1` (#180), `1841EMS1`
  (#183), `1585EMS2` (#184, on the sibling 1585EMS1's evidence), `17T3EMS1` (#196 - the
  power-test dumps all sat in the coinciding zone; the curve capture caught the GPU fan at
  ~1757 rpm with a non-zero high byte), `2631EMS1` (#205 - every capture sat in the coinciding
  zone; an idle Status screenshot settled it, showing "7353 rpm" at 20% fan duty, i.e. the low
  byte `0x41` of the pair `01:41` = 321 = ~1489 rpm), `15PKIMS1` (#228 - every capture so far
  sits in the coinciding zone at ~1904 rpm or reads 00 with the fans stopped; enabled as
  pairs because the 16-bit read equals the single-byte read while the high byte is `00` and
  is the right one once it is not; confirmed by the owner's HWiNFO64 side-by-side, where
  716 / 728 rpm - below the coinciding zone - read identically in both programs), `1822EMS1`
  (#239 - the idle capture read the CPU pair as `01:1C` / `01:1B` in every column, a high byte a
  single-byte scheme never sets; the GPU pair read `00:00` with that fan stopped), `17LNIMS1`
  (#278 - the curve capture caught both fans slow under the test curve, `01:0A` / `01:28` =
  ~1797 / ~1615 rpm), `15K2EMS1` (CPU pair only - single fan, #283 - the power test's pre-run
  idle dump read `01:1D` = ~1680 rpm; the GPU pair read `00:00` in every dump, graphics load
  included), `15M2IMS1` (#288 - the power test's pre-run idle dump read the GPU pair as
  `01:0A` = ~1797 rpm; every loaded dump sat in the coinciding zone), `1824EMS1` (discussion
  #330 - at a flat 25 % curve the single-byte read showed 7709 / 7966 rpm, the low bytes
  `0x3E` / `0x3C` of the pairs `01:3E` / `01:3C` = ~1503 / ~1513 rpm, in line with HWiNFO64;
  the issue #23 capture had sat in the coinciding zone at ~1900-1970 rpm), `17S1IMS1` / `17S2IMS2` (the
  reference GE78HX itself, 2026-10-29 - a flat 25 % curve took both fans below the zone for the
  first time: `0xCA:0xCB` = `01:4D` / `01:40` = 1435 / 1493 rpm, HWiNFO64's exact figures, while
  the single-byte read showed "6207" and "7468"; the CPU fan at 1435 rpm read `0x4D` in `0xC9`,
  which only `0x014D` explains. The single-byte scheme had matched MSI Center for a year because
  the factory curves never let these fans drop that low), `15F3EMS3` (#347 - the owner's DSDT
  excerpt: the firmware's `Get_Fan` method reads `0xC8`/`0xC9` and `0xCA`/`0xCB` as the two fans,
  and his load test tracks both, 2743 -> 4364 rpm). Detection caveat: above ~1870 RPM the
  raw divisor fits in one byte and the high byte reads `00`, so a capture taken under load or
  with Fan Boost cannot tell the two formats apart; the carriers above were classified from idle
  readings (raw > 255), where the pair and the single byte diverge, until the vendor's own code
  settled the question for every board (next paragraph). In the signed
  database the pair ships as `cpuRpmAddr16` / `gpuRpmAddr16` (the high-byte address; the low byte
  sits at address+1). Since database 20261209 every model with an RPM readout carries the pair:
  the models that had shipped with `cpuRpmAddr` / `gpuRpmAddr` keep those beside it, so an app
  older than 1.37.0, which knows only the single-byte fields, reads what it read before, while a
  current app prefers the pair; models enabled since then carry the pair alone, so such an older
  app shows no RPM there instead of misreading one byte of the pair. The two reads are not atomic;
  a value torn between EC updates lands outside the plausibility window above and is dropped.

  **The vendor's formula (issue #347, 2026-11-12).** MSI Center's own fan routine (2.0.75)
  computes the speed as `60000000 / ((hi << 8 | lo) * 2 * 62.5)`: the controller counts the time
  between two tacho pulses in 62.5 µs ticks, two pulses per revolution, so **RPM = 480000 / pair**,
  the reading the kernel's `msi-wmi-platform` documentation also gives (up to four big-endian
  16-bit values, 480000 / value). The routine reads a pair on both vendor interfaces: on the
  method interface the `Get_Fan` reply, after its status byte, carries the CPU pair in bytes 0-1
  and the GPU pair in bytes 2-3 (the Creator 16's DSDT maps them to `0xC8`..`0xCB`); on the
  legacy `MSI_AP` class of the backup path the CPU pair is instance 3 (high) with instance 2
  (low) and the GPU pair instance 5 with instance 4 - the high byte sits in the higher instance,
  the reverse of the EC order. So every board reports pairs; the single-byte scheme only ever worked
  because the factory curves keep the fans above ~1880 RPM, where the high byte is `00`.
  Consequences: a new model gets the pair fields without waiting for an idle reading; the 33
  entries that had been read as a single byte moved to pairs in database 20261209 after a check
  of their owners' captures (a few hundred full dumps from 130 issues: eleven of the boards had
  already shown a high byte of `01` at low speed, for example `01:40` = 1500 rpm on a Modern 14
  C12M in #60 and `03:ED` = ~480 rpm on a Thin 15 B12 at 0 % duty in #162, the other 22 always
  `00` next to a live low byte, and none held anything else in `0xC8`), keeping the single-byte
  field so that an app older than 1.37.0 reads what it read before; the Katana GF76 11UC / 11UD
  gained its GPU pair from the second owner's live `0xCB` (#325); GhostDeck's divisor was 478000
  up to 1.45.0 (HWiNFO64's figure to the rpm on the GE78HX, 0.4 % below MSI Center's) and the
  backup path read the single `MSI_AP` instance - since 1.46.0 the divisor is 480000 on every
  path (`DeviceProfile.DefaultRpmConst`), so a readout is about 0.4 % higher than before and than
  HWiNFO64's, and the backup path reads the `MSI_AP` pair (`EcBlocks.ReadPair`; replayed against
  the Delta 15 dump, `AP[3]:[2]` = `0:132` gives 3636 rpm, a synthetic `1:64` gives 1500).
- **Live RPM** — continuous read of the pairs `0xC8:0xC9` / `0xCA:0xCB` for comparing against MSI Center.
- **Save EC dump to file** — read-only 256-byte dump, used to locate fan-curve table addresses.
- **Silent + Advanced experiment** — writes `0xD4=0x8D` on top of the Silent recipe to check whether the EC honours Advanced fan control outside Extreme (it does on the GE78HX), plus a one-click revert.

Fan-curve tables discovered on `17S1IMS1` (6 points each): CPU temps `0x6A–0x6F`, CPU speeds `0x73–0x78`; GPU temps `0x82–0x87`, GPU speeds `0x8B–0x90`. Advanced fan mode = `0xD4=0x8D`.

## 17. Profile bytes, fan modes, and the fan-curve overlay

This section documents exactly which EC bytes define a profile, how the fan bytes relate to them, and the design problem we hit when adding a custom fan curve (with the fix).

The app surfaces all of this live: the Status tab shows the profile-byte matrix, a legend and the live fan-curve tables, and the Fan curve tab lets you edit the curve.

| | |
|:---:|:---:|
| ![Status EC bytes](images/status_ec.png) | ![Fan curve](images/fan_curve.png) |
| Status — live profile-byte matrix, legend and fan-curve tables | Fan curve — editable CPU/GPU curve applied on the current profile |

### 17.1 The bytes that make a profile (tested, `17S1IMS1` / GE78HX 13V)

| Byte | Name | What it does |
|------|------|--------------|
| `0xD2` | **Shift mode** (performance level) | The main power/performance state. `0xC1` = comfort, `0xC4` = turbo (max), `0xC2` = eco. |
| `0x34` | **Extreme power unlock** | Written `0x00` in Extreme (lets turbo draw full power) and `0x01` elsewhere — but it reads **dynamically** and can momentarily show `00`/`01` in any comfort profile (e.g. Silent has been observed as both). It is NOT a Silent/Balanced marker and the app never uses it for detection. **Caveat:** the exact firmware purpose of `0x34` is *not officially documented* — "Extreme power unlock" is our empirical label from the observed values (`00` only in Extreme); no msi-ec / MControlCenter source names this byte, so treat the meaning as inferred, not confirmed. |
| `0xEB` | **Super-battery flag** | `0x0F` = deepest battery throttle (lowest performance, longest runtime); `0x00` = off. Not about lighting — it is a performance/power throttle. **Written through the `0x0F` mask** (read-modify-write of the low nibble in `Ec.Apply`), exactly as the msi-ec driver does: the Modern 14 B11MOU (#170) keeps an own flag in bit 7 of this register, and a full-byte write would clear it. On boards whose high nibble reads 0 the written byte is unchanged. |
| `0xD4` | **Fan mode / scenario** | Which fan behaviour the firmware runs (see 17.2). On this firmware it also carries the **Silent power policy** — see 17.4. |

Each profile is just a specific combination (verified by diffing full EC dumps of all four MSI Center 2.0.48 scenarios):

| Profile | `0xD2` shift | `0x34` Extreme-unlock | `0xEB` super-batt | `0xD4` fan |
|---------|-------------|------------------|-------------------|------------|
| **Silent** | `0xC1` comfort | `0x01` | `0x00` | `0x1D` silent |
| **Balanced** | `0xC1` comfort | `0x01` | `0x00` | `0x0D` auto |
| **Extreme** | `0xC4` turbo | `0x00` | `0x00` | `0x0D` auto |
| **Super Battery** | `0xC2` eco | `0x01` | `0x0F` on | `0x0D` auto |

The key fact: **Silent and Balanced differ in `0x34`? No — they differ ONLY in `0xD4`** (`1D` vs `0D`). Every other byte, `0x34` included, is identical between them. This is central to the fan-curve story below.

**The fifth shift value on fourth-mode boards.** Some newer boards carry one more `0xD2`
state above turbo — usually `0xC5`, presented by the vendor software as an "Apex" switch
inside its top scenario rather than as a fifth tile. It is per-model data (`FourthMode` in
the signed database, §60.2), the recipes above are unchanged by it, and the only thing that
ever writes it is the Extreme profile **with the Apex switch turned on** (§70) — the shift
byte is substituted at apply time, every other recipe byte stays as listed.

**Boards that never write `0xEB` (the no-limiter pattern — predominantly AMD).** On a growing
set of boards, owner per-scenario dumps show `0xEB` at `0x00` in *every* scenario, Super Battery
included: the vendor software runs eco as the mode byte (`0xD2=C2`) alone and never touches the
battery-limiter register. On those boards the app's eco recipe is also the mode byte alone
(`StdRecipes(0xD2, 0xD4, null)`) — we copy what the vendor writes, nothing more. Note that msi-ec
usually still maps `0xEB` for these confs (the Linux driver exposes it as a control), so the
register may well *work*; the point is that the machine has never seen the vendor set it, and the
app does not introduce values a board has not seen. The pattern is nearly universal on AMD boards
and has one Intel member so far:

- AMD: `17KKIMS1` Alpha 17 (#151 — the case that established the correction: the entry briefly
  shipped with `0xEB` and a per-scenario dump removed it the next day), `158PIMS1` Bravo 15 B7ED,
  `17LNIMS1` Bravo 17, `158NIMS1` Bravo 15 C7V / Katana A15 AI, `15PLIMS1` Crosshair A16 HX,
  `15MMIMS1` Vector A16 HX (#130), `182KIMS1` Raider A18 HX (#50), `182LIMS1` Vector/Raider A18 HX
  (#54), `15FLIMS1` Stealth A16 AI+ (#199), `15QLIMS1` Cyborg A15 AI (#198 — the resting state
  itself is eco `C2` with `0xEB=00`).
- Intel: `1841EMS1` Crosshair 18 HX AI (#183).

**`0xD2 = 0xC6` is not eco.** It is MSI Center's Manual mode, in which the user sets the two CPU
power limits; they sit in `0x50` and `0x51` in watts, and the mode's defaults are 75 / 75
(`4B`/`4B`). MSI Center offers it only on some boards. A capture whose Super Battery column reads
`C6` with `4B`/`4B` shows that mode (`15M1IMS2`, #104; `17S1IMS2`, #470) and says nothing about eco,
which stays `0xC2`.

GhostDeck does not offer the mode. Measured on 2026-12-26 on `17S1IMS1.114` (Raider GE78HX 13V, a
board whose `0xD9` bit 3 is clear) with all CPU threads loaded: the controller stores `C6` and both
limits and keeps them, but the CPU does not follow them.

| State | `0xD2` | `0x50` / `0x51` | Average CPU package power |
|---|---|---|---|
| Balanced, before | `C1` | - | 117.6 W |
| Manual, 55 / 55 W | `C6` | `37` / `37` | 107.2 W |
| Manual, 75 / 75 W | `C6` | `4B` / `4B` | 105.0 W |
| Balanced, after | `C1` | - | 104.1 W |

MSI Center was running during the test; the mode and the limits were still in place at the end of
each step. Whether the limits act on a board with bit 3 set has not been measured.

Practical rule when a new per-scenario dump arrives: if the Super Battery column shows
`0xEB=00`, the entry's eco recipe drops the limiter write; a single per-scenario dump is
sufficient evidence for this *removal* (it makes the recipe write less, never more — the
conservative direction), unlike adding a write to a new register, which needs stronger proof.

Three shift values cover the four profiles, and on most boards that is the whole set. Some newer
boards accept a **fourth** value in the same register, which their MSI Center build presents as a
switch inside the top scenario rather than as a scenario of its own; see §60.

### 17.2 Fan mode values (`0xD4`)

| Value | Meaning |
|-------|---------|
| `0x1D` | **Silent fan** — firmware's built-in quiet fan preset. |
| `0x0D` | **Auto fan** — firmware's normal automatic fan logic. |
| `0x8D` | **Advanced** — firmware reads the editable **curve tables** instead of its built-in logic. |

The fan byte is independent of the profile: you can pair any profile's power bytes with any fan value. For example, Balanced power (`0xC1` + `0x34=0x01`) with the quiet fan preset (`0x1D`) gives "more power, quiet fans" — a mix MSI Center does not offer.

### 17.3 The fan-curve tables

Advanced mode (`0xD4=0x8D`) makes the firmware follow a **single shared curve** stored in EC (NOT per-profile). Two fans, 6 points each, first point is `0°C→0%`:

| Fan | Temp table | Speed table |
|-----|-----------|-------------|
| CPU (Fan 1) | `0x69–0x6E` | `0x72–0x77` |
| GPU (Fan 2) | `0x81–0x86` | `0x8A–0x8F` |

MSI factory default curve (what we measured): CPU `0→0, 50→40, 57→48, 64→60, 70→75, 76→89`; GPU `0→0, 50→48, 55→60, 60→70, 65→82, 70→93`.

There are **no per-profile curve values** — the four profiles use the built-in fan logic via `0x1D`/`0x0D`, not the tables.

**Speed range.** The speed bytes are a percentage whose working scale tops out at **150 (`0x96`)**, not 100. Evidence: MSI Center's Advanced sliders go to 150 % on this family and Save stores the byte as-is (measured on `17S1IMS1`: last slider to 150 % → `0x77`/`0x8F` = `0x96`; Default → back to stock `0x59`/`0x5D`); MControlCenter hard-codes `maximum=150` for every model it supports (`src/mainwindow.ui`); and the firmware honours the range — the fans audibly spin past their 100 % level. Some boards even ship stock values above 100: one extra byte sits past each speed table (`0x78`/`0x90`; 103 % on GE78 boards, 130 % on `1594EMS1`, 103 / 112 % on `15MMIMS1`) that neither MSI Center's UI nor GhostDeck ever writes. On `15MMIMS1` the duty readback (`0x71`/`0x89`) sits at exactly those two values under heavy load in Balanced and Extreme (power test #342), while the tachometers show Extreme spinning the fans faster at the same readback; on that board the rpm is the readout to trust. The editor's ceiling is per model (`FanCurveSpec.MaxFanPct`, 150 wherever a curve ships; a board can be lowered through the signed database if it ever proves to misbehave). Built-in presets stay ≤ 100 % — the range above is reached only by a deliberate manual drag. Same capture, one more observation: MSI Center engages the curve by setting **bit 7 on the current `0xD4` value** (Silent `0x1D` → `0x9D`) where GhostDeck writes the constant `0x8D` — both work.

Not every board turns the range above 100 into speed. On the Crosshair A16 HX (`15PLIMS1`, discussion #299) the fan sweep held the fans at 30/45/60/80/100/150 % and read 2786/2700/3408/4320/4979/4944 rpm (CPU) and 2826/2721/3658/4830/4962/4979 rpm (GPU): the curve stops rising at 100 %, while Fan Boost (§17.7) took the same fans to about 7000 rpm. Fan Boost does not go through the curve at all; with it on, the readings no longer follow the curve. The editor's ceiling stays at 150 there, since the extra range does no harm, it just adds nothing. The fan sweep (§65, [FAN-CURVE.md §7](FAN-CURVE.md#7-the-fan-sweep)) is the way to measure where a given board stops.

### 17.4 What the EC dumps revealed (technical)

We captured full 256-byte EC dumps in all four MSI Center 2.0.48 scenarios and diffed them, ignoring sensor bytes (temps `0x68`/`0x80`, fan duty `0x71`/`0x89`/`0xF4`, tach RPM `0xC9`/`0xCB`, etc.). Two findings settled the design:

1. **`0x34` is the Extreme-unlock flag, not a Silent cap.** It reads `0x00` only in Extreme and `0x01` in Silent, Balanced and Super Battery. An earlier attempt to tell Silent from Balanced by `0x34` was therefore wrong, and our recipes had it backwards (Silent `0x00`, Extreme `0x01`) — now corrected to match (Silent `0x01`, Extreme `0x00`).

2. **Silent's power cap lives in `0xD4` itself.** Silent and Balanced differ in exactly one stable byte — `0xD4` (`1D` vs `0D`). Since Silent measurably caps CPU package power (~100 W → ~30 W) and the only thing that changes is `0xD4`, the cap is bundled into `0xD4=1D`. That byte is not merely "quiet fans" — it is the firmware's Silent *scenario*, power policy included.

The consequence for a custom curve is unavoidable: the curve needs `0xD4=0x8D`, but Silent's power cap *is* `0xD4=0x1D`. **One byte cannot be both.** Applying a curve in Silent necessarily overwrites `1D`, dropping the Silent power policy — the machine genuinely becomes Balanced power with your fan curve. So "a quiet custom curve that still keeps Silent's power cap" is physically impossible on this EC.

### 17.5 The resulting design

- **Profile detection uses `0xD4` only**: `0x1D` = Silent, anything else (`0x0D` auto or `0x8D` curve) = Balanced (with `0xD2` still selecting Extreme `0xC4` / Super Battery `0xC2`). No `0x34` heuristic. When a curve runs, the app correctly shows Balanced — because that is the truth.
- **Recipes match MSI 2.0.48** (`0x34` = `0x00` in Extreme, `0x01` elsewhere) so Extreme actually unlocks full power.
- **The fan curve is positioned as manual fan control that replaces the firmware fan scenario**, not as an add-on to a profile:
  - On **Balanced / Extreme / Super Battery** applying a curve only changes the fans; their power policy (shift / super-battery) is untouched, so it is lossless.
  - On **Silent** applying a curve unavoidably leaves Silent. The app warns the user and switches the profile to Balanced explicitly, so the state stays honest.

### 17.6 In plain language

A profile is two dials: a **power dial** (how much performance and heat the laptop allows) and a **fan dial** (how hard the fans blow). The catch on this laptop is that **"Silent" stores its power dial inside the fan dial** — the same single byte. There is no separate Silent power switch.

A custom fan curve has to take over that same byte. So the moment you set your own curve, the "Silent" setting is gone — the laptop runs at Balanced power with your fans. That is not a bug, it is how the chip is wired; one byte can't hold both "Silent power" and "your curve" at once.

So the app is honest about it: on Balanced, Extreme or Super Battery a curve just changes the fans and nothing is lost; on Silent it warns you that turning on a curve will leave Silent and move you to Balanced. If what you want is quiet *and* low power, that is exactly Silent already, and a curve can't beat it without giving up the cap.

---

### 17.7 Fan Boost / max fans (MSI "Cooler Boost")

> **Naming:** the UI label is **"Fan Boost"** (generic), to avoid using MSI's *Cooler Boost* trademark
> as our own feature name. The register/behaviour below is the same; internal identifiers
> (`DeviceProfile.CoolerBoost`, `cooler_boost` keys) keep the technical name.

Independent of the profile, MSI's **Cooler Boost** forces both fans to full speed for a burst of
cooling (render, a long game). It is a single EC bit: **`0x98`, bit 7 (mask `0x80`)** — the address
msi-ec documents (`cooler_boost`) across the whole G1/G2 range, matching MSI Center's Cooler Boost
button. The app toggles it with a read-modify-write of that one bit (`DeviceProfile.CoolerBoost` /
`CoolerBoostMask`), so no other byte is touched. It is fully reversible (toggle off, or a reboot
resets the EC) and orthogonal to the power/fan profile bytes, so it layers on top of any profile.

Exposed as a checkable tray item, a hotkey (`Cooler Boost`, default `Ctrl+Alt+F5`), an OSD toast and
a small **feature "brick"** on the Scenarios tab (a compact toggle card, extensible for future
per-function toggles). The background poll re-reads `0x98` so the tray checkmark stays in sync if the
firmware or another tool clears it.

**Hardware-confirmed on `17S1IMS1` (GE78HX 13V).** Diagnosed with the hidden test tool (Ctrl+Shift+T
→ "Cooler Boost: snapshot A / compare B") against MSI's own hardware toggle **Fn+↑**: `0x98` reads
`02` normally and `82` with Cooler Boost on (bit 7 set), returning to `02` when off — exactly the
`0x80` mask the code uses. Note the CPU fan **spins down gradually** after switching off (≈10–25 s on
this EC); the disable is immediate at the register, the mechanical wind-down is not. The app's
tooltip warns about this.

### 17.8 The tray Fan curve submenu marks the active preset (1.36)

Issue #100: the submenu listed presets but never showed which one was live. Three decisions make the mark truthful:

- **The live fan byte decides whether a custom curve is engaged at all.** `0xD4` is read at the moment the submenu opens (not taken from cached state), so the mark survives profile switches, scenes and external writes; a non-curve value ticks "Auto (stock)".
- **The active preset is recognised by its POINTS** (`SequenceEqual` on all four tables against the recorded active curve), not by name - the Fan curve tab records applied curves without a name, so a name match alone would never tick anything applied from the tab. A hand-edited curve matches no preset and ticks nothing, which is correct.
- **Applying a preset from the tray mirrors into the Fan curve tab** (`MainForm.SyncFanCurvePreset` -> `FanCurvePage.SyncExternalPreset`): the picker and the chart follow without re-applying to the EC, so both surfaces tell the same story.

### 17.9 MSI Center Pro, the vendor app of the business line

MSI ships two different vendor apps. Gaming laptops get **MSI Center** (versions `2.0.x`). Part of
the business and productivity line gets **MSI Center Pro**, a separate application with its own `2.1.x`
numbering. Its user guide describes it as the app created only for the Summit, Prestige and Modern
series with 11th-gen Intel Core or 4th-gen Ryzen processors, and it does not install on gaming
machines. Reports from five laptops have come from it so far, all version `2.1.42`: two Creator Z17
A12UGST (#77, and #456 with #461), a Modern 14 B11MOU (#170), a Modern 15 B11M (#300-#302) and a
Creator 17 B11UE (#346). The other business-line owners who reported (Modern 14 C12M, Prestige 14 AI
Studio, Prestige 16 Studio, Summit E14 Flip / Prestige 14 H, Creator M14) ran regular MSI Center
`2.0.x`.

What it changes for GhostDeck:

- **Nothing in the transport.** GhostDeck calls neither app: it writes the EC through `MSI_ACPI`,
  and the vendor app matters only as the source of the WMI schema ([MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md))
  and as the reference for what a board's profiles write. The laptops from #77 and #170 ran GhostDeck: the Z17
  ran a power test and its fan-curve tables were verified against Pro's own curve editor, and the
  B11MOU switched profiles with a clean readback through two power tests.
- **The reference values can differ from the gaming standard, and Pro is where that happened.** On
  the Modern 14 B11MOU, Pro's top tile writes shift `0xD2 = C0` instead of `C4`, and the board keeps
  a vendor flag in bit 7 of `0xEB` (preserved by the masked write, see the `0xEB` row in §17.1). Both
  were taken from two agreeing captures, the same rule as every other exception in §17.1. The Creator
  Z17 A12UGST writes `C0` there too: one owner's two reports (#456, #461), and a second owner's machine
  held the same value (#77).
- **The tiles have different names.** Pro's four user scenarios are **High Performance**, Balanced,
  Silent and Super Battery. High Performance is the counterpart of "Extreme Performance", and Pro
  offers its fan speed choice (Auto / Advanced / Cooler Boost) only under it. A capture from Pro is
  read by those names; the version field (`2.1.x`) is what identifies the app. The "Report my
  model" steps (`ReportPage.Steps`) carry the alternative name of each tile as a second line and a
  tooltip, and the instruction line repeats the short ones ("EXTREME PERFORMANCE (High Performance
  in MSI Center Pro)"), so an owner with a different app in front of him is not left guessing;
  the same applies to "ECO-Silent", the renamed Super Battery of MSI Center 2.0.49+.
- **Business-line entries stay Experimental until an owner's measurement promotes them**, so a write
  on them needs the owner's per-model consent (`ExperimentalWriteFw`), the same as on any other
  unconfirmed board.

Source: MSI Center Pro user guide (MSI, 2021),
`download-2.msi.com/archive/mnu_exe/nb/Notebook_MSI_Center_Pro_eng.pdf`, sections "Introduction"
and "How to Use User Scenario".

## 18. Supported model families (bulk import)

Beyond the tested GE78HX, the app recognises **145 MSI models**, seeded in bulk from the [msi-ec](https://github.com/BeardOverflow/msi-ec) EC register maps (`msi-ec.c`, the `CONF_*` config blocks) and cross-checked against [MControlCenter](https://github.com/dmitry-s93/MControlCenter), a working Linux app that drives the same EC interface. They fall into two EC families:

| | **G2 family** (110) | **G1 family** (35) |
|---|---|---|
| Shift mode | `0xD2` | `0xF2` |
| Fan mode | `0xD4` | `0xF4` |
| Charge limit | `0xD7` | `0xEF` |
| Super-battery | `0xEB` (mask `0x0F`) | usually none (address unknown) |
| Examples | Raider/Vector/Titan HX (13V–14V), Stealth 16-18, Sword/Pulse/Crosshair 16, Katana, Cyborg, Bravo, Modern/Prestige/Summit | older GS/GF/GE/GP, Modern, Alpha, Bravo, Delta, Creator |

The per-profile recipes are the documented MSI shift + fan values (`comfort 0xC1 / turbo 0xC4 / eco 0xC2`, fan `silent 0x1D / auto 0x0D`), identical in shape to §17.1. Every imported model is **`Tier.Experimental`** — opt-in, firmware-gated, never written on an unrecognised firmware.

### 18.1 Fan curve

The G2 family shares one fixed curve-table layout, the same addresses MControlCenter reads/writes for all its models (`src/operate.cpp`): **CPU temp `0x6A` / speed `0x72`, GPU temp `0x82` / speed `0x8A`** (matching the `0x69`/`0x72` + `0x81`/`0x8A` tables measured on `17S1IMS1` in §17.3, the one-byte offset being the `0°C→0%` point). Every G2 model gets the curve tab; `FanCurveSpec.Verified = false` means the **addresses are not yet eyeballed on that exact model**, so the tab shows a caution and marks it unverified. It does **not** block writing (see §19.2 for the rationale): editing is allowed once the Experimental flag is on, exactly like profile switching, and the live preview is the sanity check. The G1 family has a different EC layout and no confirmed curve addresses, so those models are **profiles-only** (no curve tab).

### 18.2 What was deliberately left out

Some msi-ec configs (e.g. several GF75 Thin, GP65/GL65 & GP75/GL75 Leopard, GS75 Stealth, GE63, GT72) document **no Silent fan value** — only auto/basic/advanced. Since restoring Silent is this project's entire reason to exist, those were **not** imported rather than guessing a Silent value (rule: never write an unconfirmed register).

> **Note on `16V1EMS1` (GS66 Stealth):** an earlier import had it as a G2 device (`0xD2`/`0xD4`); msi-ec's `CONF_G1_3` shows it is a **G1** board, so it was corrected to `0xF2`/`0xF4`. A reminder that picking the wrong family writes to the wrong EC registers — hence the conservative, source-driven import.

The full per-firmware list (friendly name → firmware prefix → registers → curve) is the single source of truth in [`Devices.cs`](../Core/Devices.cs).

## 19. Design decisions and rationale (read this before reviewing)

Several things in this codebase look like bugs but are deliberate, decided with the maintainer after hardware testing. A reviewer without this context has already filed findings that were based on wrong assumptions. Read this section first.

### 19.1 `0x34` is dynamic and its purpose is inferred

`0x34` **floats on its own** — the same profile has been read as both `00` and `01` seconds apart. It is **never** used to detect the profile. Its meaning is not documented anywhere (msi-ec / MControlCenter do not name it); "Extreme power unlock" is our empirical label because it reads `00` only in Extreme. The **canonical recipe is `0x34=00` in Extreme, `0x01` in the other three profiles** (matches MSI Center 2.0.48). Older sections (§6/§7/§14 history) recorded Silent `0x34=00`; that was a point-in-time snapshot, not authoritative. Crucially, **`0x34` does not cap Silent — `0xD4=0x1D` does** (§7). So its exact value is functionally irrelevant; we keep it consistent only for tidiness. Do not "fix" it again.

### 19.2 The fan curve is writable on unverified models, by design

`FanCurveSpec.Verified` is **a UI confidence marker, not a write gate.** When `false`, the curve tab shows a caution ("addresses not verified on this model, compare with MSI Center, reversible") and the Models tab shows "unverified", but editing/writing is still allowed once the user enables **Experimental** in Settings, identical to how profile switching is gated. This was a deliberate loosening (earlier the block was hard). Rationale: (1) opt-in Experimental already means the user accepts unverified writes; (2) the fan curve is **fully reversible** — toggle it off and fans return to the profile's automatic control, and a reboot resets the EC; (3) the **live preview is the verification** — if the curve addresses were wrong for a model, the previewed table would be nonsense (non-monotonic, values > 100), and if right it matches MSI Center. The only real risk is 24 bytes landing on wrong EC addresses on a model whose curve layout differs from G2, which the preview surfaces before any write. Do not re-add a hard `Verified` write block.

### 19.3 Silent vs Balanced, and why enabling a curve shows "Balanced"

On this hardware Silent and Balanced differ in **only one byte, `0xD4`** (`1D` vs `0D`); every other byte, `0x34` included, is identical. So the app detects Silent purely by `0xD4=0x1D`. A custom curve sets `0xD4=0x8D`, which erases that single marker, so the profile can no longer be read as Silent. This is a **hardware limit, not a bug**: the fan byte holds either "Silent preset" or "curve", never both. Therefore enabling a curve **intentionally switches the profile to Balanced** (the UI warns first). While a curve runs, the background poll deliberately does not re-guess Silent/Balanced from the EC (it would wrongly flip to Balanced anyway). A known, low-priority gap: external switches to Extreme/Super Battery during an active curve are not synced (they are unambiguous by `0xD2` and could be, if wanted).

### 19.4 No write readback, on purpose

`Ec.Apply` does not read back and verify each byte. This was tried and removed: several target/adjacent bytes are dynamic (`0x34` floats, sensor and RPM registers change on their own), so a readback+compare produced **false "write not accepted" errors**. Do not add blanket readback verification.

### 19.5 `17S2IMS2` shares the Tested `17S1IMS1` entry

`17S2IMS2` (GE78 HX 14V) is grouped with the tested 13V as `Tier.Tested`. It is the **same board** with an identical EC layout (per-scenario dumps confirmed 1:1) and a **14V owner confirmed profile switching works on real hardware** (GitHub issues #3/#4 are the Crosshair A16; the 14V confirmation came via the model thread). It is intentionally not gated behind Experimental. If a future dump shows a divergence, split it into its own entry.

### 19.6 Legacy PowerShell scripts

`scripts/*.ps1` are historical / GE78HX-only diagnostics, kept for reference. They are **not** the backend — the C# app is. They have no firmware gate, so they must not be promoted for general use. Their recipes are kept in sync with `Devices.cs` for consistency only.

### 19.7 The change-history log records a readback, but it is informational

The history log (`ChangeLog`, surfaced in the Status tab and a full-log window) records, per change:
time, source (hotkey / tray / panel / auto AC / fan curve / external sync / charge / cooler boost /
firmware), the **written bytes**, and a **readback** of those same addresses. This readback does
**not** contradict §19.4: it is displayed for diagnostics only and a mismatch is never treated as an
error or retried. Several bytes are dynamic (`0x34` floats, the fan byte can already have moved), so
the readback column is expected to differ sometimes; it exists to help triage model-support reports,
not to verify the write. Do not turn it into a write-verification gate. The log is a bounded ring
buffer persisted to `changelog.json` so it survives a restart and can be attached to a report;
since 1.42 every entry also goes to a `history-<year>.log` file that is never trimmed, and Status →
Change log shows the whole of it with search, range and sort (§24).

### 19.8 Firmware-change guard blocks only automatic writes

The app stores the last-seen EC firmware (`AppSettings.LastFirmware`). If, on the next start, the EC
firmware string differs, it sets a "firmware changed" state that **pauses automatic writes**
(charge-limit-on-start and AC/battery auto-switch — everything gated by `AutoWritable`) and shows an
"EC firmware changed, verify model again" warning plus a red tray item to acknowledge. Rationale: a
BIOS/EC update can move registers, so silently re-applying auto policies to possibly-shifted
addresses is the risk we avoid. **Manual** profile switches stay enabled — they are an explicit user
action, and the whole point is to let the user re-verify against MSI Center. Acknowledging (or a
first run with no stored firmware) records the current firmware and re-enables auto-writes. This is
deliberately a *soft* guard (auto only), not a full lockout; do not widen it to block manual
switching without discussing the trade-off.

### 19.9 Writes that go beyond what the vendor's software writes

The rule everywhere else in this document is "we write what MSI's own software writes, nothing
more". Two features, both from 2026-10 and both opt-in, deliberately step outside it, and the
user-facing documents (FAQ "Is there any risk", TWO-FAN-TABLES.md §5) name them so nobody has to
read the code to know:

- **The two-table test** (§85) writes flat curves into **both** fan-curve tables, the temperature
  tables with the board's own values, and the fan-mode byte, six times, then writes everything
  back as read before the run. On a single-fan entry the second table is one the vendor's
  one-slider software never writes. The run lists every address first and needs the user's
  consent (a card on the Fan curve page, a box on the Report sub-tab).
- **The "write to both fan tables" switch** (§85) adds the Fan 2 tables to every normal curve
  write while it is on, saves the Fan 2 tables the moment it goes on and writes them back when it
  goes off. Experimental, off by default, consent card with the before/after/impact/responsibility
  parts.

Any further feature that writes something the vendor does not must be added to this list and to
the two user-facing places above in the same change.

Not a write to the controller, and named here for the same reason: on a Windows that has no
description of the method interface the app can add its own class definitions to the WMI
repository, with the user's consent (§19.11, §93). The calls that then reach the controller are
the same ones, through the same Windows driver.

The graphics mode switch (§95, v1.51) is named here for a different reason. It writes what the
vendor's software writes for the same switch, so it stays inside the rule, but it reaches
further than anything else in the app: one firmware setting (a UEFI variable, two bits of it)
and two controller registers, followed by a shutdown. Unlike a profile, the result does not go
away with a restart, and once the signal has been sent a change cannot be taken back, only
switched again. It is experimental, off by default and behind a consent with a recovery bundle;
every address is listed in [GPU-SWITCH.md](GPU-SWITCH.md) §6 and named in the FAQ.

### 19.10 GhostDeck installs nothing, with one exception: a newer .NET runtime at update time

GhostDeck is a single executable. It installs no drivers, services, scheduled helpers or third-party software, and it does not ask the user to install anything. Since v1.35.0 it is built framework-dependent (about 2.5 MB instead of about 160 MB with the runtime inside), so it relies on the Microsoft .NET Desktop Runtime that is usually already present because other programs brought it.

The one exception is a release that targets a newer .NET major version than the one installed. The updater then does not download and swap the executable. It shows a GhostDeck card with three choices: install the runtime together with the update, open Microsoft's download page, or cancel. "Install with .NET" downloads Microsoft's official Desktop Runtime installer, verifies its Authenticode signature (Microsoft Corporation), runs it, and only then continues with the normal signed self-update. Nothing happens without that click, nothing other than the .NET Desktop Runtime is ever installed, and the running version stays untouched on cancel or on any failure.

Why: most users never installed .NET themselves, so a bare "install this first" prompt loses them, while shipping the runtime inside every update would make each download about 60 times larger.

| The .NET card | When installing .NET did not succeed | When the installer asks for a restart (1.50.0) |
|---|---|---|
| ![The .NET card: Download .NET myself, Install with .NET, Cancel](images/net_update_card.png) | ![.NET was not installed: Download .NET myself, Close](images/net_update_failed_card.png) | ![.NET 10 is installed: restart Windows to finish, then Check now and Install](images/net_update_restart_card.png) |

The card is as wide as its three buttons need in the current language (`NetRuntimeCard.WidthFor`), never narrower than a plain message card, so no label wraps or is cut; checked in all 15 languages at 100-240 % in the preview tool.

How it works (v1.47.0, `Core/Updater.cs`, `Core/DotNetRuntime.cs`, `Forms/NetRuntimeCard.cs`):

- **How a release says which .NET it needs.** The asset name. `GhostDeck-win-x64.exe` runs on the .NET this build runs on; `GhostDeck-win-x64-net{N}.exe` needs the .NET {N} Desktop Runtime. When a release carries both, the plain one wins. Versions up to 1.46 know only the plain name: for a release without it they find no asset, replace nothing and open the release page, as at the 1.35 migration.
- **Whether the computer has it.** The answer the .NET host in the new exe would give at launch (from 1.50.0, `DotNetRuntime.HasDesktop`). The host uses one install location, chosen in its own order: the `DOTNET_ROOT_X64` or `DOTNET_ROOT` environment variable, when its folder exists (the host passes over one whose folder is missing); else `InstallLocation` under `HKLM\SOFTWARE\dotnet\Setup\InstalledVersions\x64`, read from the 32-bit registry view, where the installers write it, and taken as it is even when that folder is gone; else `Program Files\dotnet` (`Program Files\dotnet\x64` for an x64 app on ARM64). In that one place `shared\Microsoft.WindowsDesktop.App` must hold a released `{N}.x.y`; of several the host takes the lowest minor version with its highest patch and starts no older one instead, so only that one is judged. `shared\Microsoft.NETCore.App` must hold the version that desktop runtime asks for in its own `Microsoft.WindowsDesktop.App.runtimeconfig.json` (the same major.minor, that patch or a later one). A preview or release candidate such as `10.0.0-rc.1` does not count (the host does not take it for a release), and only folders that contain the framework's `.deps.json` count, so a folder left half-written by a failed install does not either. 1.47 and 1.48 checked the `Microsoft.WindowsDesktop.App` folder only, in the registry location or Program Files.
- **Which installer.** Microsoft's release metadata of the channel, `https://builds.dotnet.microsoft.com/dotnet/release-metadata/{N}.0/releases.json`: the newest release's `windowsdesktop` file `windowsdesktop-runtime-win-x64.exe` (rid `win-x64`), with its URL and SHA-512. The channel in the file must be `{N}.0`, the URL must be https on a `microsoft.com` host. No version or address is compiled in, so a later patch is picked up as Microsoft publishes it.
- **A download that stops.** Both downloads, the update and the .NET installer, read the body in parts with a 60-second limit per read (from 1.50.0, `Updater.ReadOrStall`): a connection that sends nothing for a minute without closing ends the download with an error, and the page says so, instead of staying at the same percent for good. The client's overall timeout covers only the time until the headers arrive.
- **What is checked before it runs.** The file is downloaded next to the GhostDeck exe and held open for reading (writers locked out) from the check until the installer has finished, as the update file is. It runs only when its SHA-512 equals the metadata's and its Authenticode signature verifies (WinVerifyTrust, as for the update itself, §23) with `Microsoft Corporation` as the organization (`O=`) of both the signer certificate and its issuer. Not the signer's common name: the .NET installers are signed as `CN=.NET, O=Microsoft Corporation` by `Microsoft Code Signing PCA 2011` / `2024` (checked on the 6.0, 8.0, 9.0 and 10.0 desktop runtime installers); only old ones, such as 3.1, carried `CN=Microsoft Corporation`.
- **How it runs.** `/install /quiet /norestart`, the installer's documented switches. GhostDeck runs elevated, so no second prompt appears. Exit code 0 counts as done; then the runtime must be found as above, or the step fails. 3010 (done, restart required) and 1641 (done, the installer started the restart) stop the update before the exe is swapped (from 1.50.0; 1.47 and 1.48 went on with the swap): until Windows restarts the new runtime may not be usable, and a new GhostDeck put in place then could fail to start. A card says .NET is installed and asks for a restart; the running version stays. The request is kept in the settings (`NetRestartPending`: the .NET major and the start time of the running Windows), so until Windows has restarted, *Install* shows the same card again, even after GhostDeck itself was closed and opened, and even when the new runtime's folders are already on disk. After the restart, *Check now* and *Install* on the Updates page go straight through, because .NET is then there. The installer file is deleted afterwards, and a leftover from an install cut short is removed at the next start.
- **When something fails.** The page returns to "update available", and a card says .NET was not installed, the running version is unchanged, and offers Microsoft's page. The log names the step and the reason.
- **Testing without a release.** A test build (version x.y.90 and up) reads the release from the file named in `GHOSTDECK_UPDATE_FEED` instead of GitHub, and with `GHOSTDECK_NET_MISSING={N}` treats .NET {N} as missing for the first question only (the check after the install is the real one). Release builds ignore both.

---

### 19.11 The second thing GhostDeck adds, with consent: its own description of the method interface

On a Windows that has no description of the laptop's method interface (a fresh install that never had MSI Center) the app cannot reach the controller at all, and "install MSI Center once" was the only way out (§62). Since 1.51 the app offers to add its own description: two class definitions in the WMI repository, under its own names (§93, [OWN-WMI-DESCRIPTION.md](OWN-WMI-DESCRIPTION.md)). The rules are the ones of §19.10, for the same reasons:

- never without a click: a card at start asks (*Add* / *Later*), and the *Add* button of the card under Settings → System asks the same question again;
- only on a laptop whose firmware names Micro-Star as the maker, and only where Windows has no such class at all. Where the vendor's description is present, nothing is added;
- only kept when it works: after adding, the app makes a real `Get_EC` call through the new classes, and takes them out again when the laptop does not answer;
- nothing else: no file, no registry value, no driver, no service, nothing of the vendor's read, copied or changed;
- a way back: *Remove* on the same Settings card, and `--wmi-description remove` from a command line (the definitions stay in Windows when the executable is deleted, so the way back must not depend on one copy of it).

Once the owner has agreed on a machine, classes that Windows later loses (a repaired WMI repository, a reset) are put back at the next start without a second card; the change history says so. *Remove* withdraws that consent.

## 20. Gaming overlay and extra hardware metrics

### 20.1 The overlay

A detachable, always-on-top HUD (Scenarios tab tile / hotkey `Ctrl+Shift+O`) for use while gaming: a
compact **card** or horizontal **bar** showing live temps, fan RPM, fan %, active profile, Cooler
Boost, CPU/GPU load, RAM/VRAM, battery, CPU clock and the charge limit. Fully configurable in
Settings → **Gaming overlay**: which metrics to show, opacity and size (quick preset chips **and** a
free-drag slider), layout (card/bar), corner position or free drag, background on/off + colour, and
options (always-on-top, lock/click-through, accent = profile colour). All layout is DPI-aware
(scaled by `DeviceDpi`) so it stays correct at 125 % / 150 % etc.

- **Lock / click-through** (`Ctrl+Shift+L`): sets `WS_EX_TRANSPARENT` so the mouse passes to the game
  and the panel can't be dragged. Note the window opacity is capped at `0.99` so WinForms keeps
  `WS_EX_LAYERED` — without it, at 100 % opacity click-through is silently ignored.
- **Background off** uses the form `TransparencyKey` (colour-key the fill) so only text/icons show.
- **Position is remembered**, together with the monitor (§20.7); drag, snap to a corner or pick the monitor.
  A click that moves the mouse by less than Windows' own drag distance is not a drag and saves nothing.

### 20.2 Where each metric comes from (and the "no kernel driver" rule)

This project's promise is **no kernel driver, no lowering of Windows security**. That constrains how
we read extra metrics, and it matters doubly for a *gaming* overlay (anti-cheat).

| Metric | Source | Notes |
|--------|--------|-------|
| CPU/GPU temp, fan RPM, fan % | MSI EC via WMI | already the app's core |
| CPU load | `GetSystemTimes` | driver-free |
| RAM used | `GlobalMemoryStatusEx` | driver-free |
| Battery % / charging | `SystemInformation.PowerStatus` | driver-free |
| **GPU load %** | PDH counter `\GPU Engine(*engtype_3D)\Utilization Percentage`, the main card only (§73) | same source as Task Manager; driver-free |
| **VRAM used** | PDH counter `\GPU Adapter Memory(*)\Dedicated Usage`, the main card only (§73) | driver-free |
| **iGPU load % / shared memory** | the same two counters plus `\GPU Adapter Memory(*)\Shared Usage`, the integrated card (§73) | two-card laptops only; driver-free |
| **CPU model** | registry `ProcessorNameString`, shortened (`SysInfo.CpuShortName`) | read once |
| **CPU clock (approx.)** | PDH `\Processor Information(_Total)\% Processor Performance` × base MHz (registry `~MHz`) | estimate, not an MSR read; driver-free |

All PDH counters are added via **`PdhAddEnglishCounter`** (see `Perf.cs`), so the paths resolve on a
Polish (or any localized) Windows — the English counter names are locale-independent. Everything is
guarded: on any failure the getter returns `-1` and the UI shows `—`. Values are throttled to ~700 ms.

### 20.3 What we did NOT use, and why

Options considered for the "full" set (GPU core clock, exact CPU per-core clock, FPS, frametime):

- **Vendor SDKs (NVAPI / AMD ADLX)** — user-mode, no kernel driver; would give exact GPU core clock,
  VRAM and load. **Deferred**, not rejected: two per-vendor native code paths for a marginal gain
  over the PDH values we already show. Revisit if exact GPU clock is wanted.
- **CPU per-core exact clock (MSR)** — requires a kernel driver (WinRing0). **Rejected**: violates
  the no-driver rule and WinRing0 is flagged by some anti-cheat (Vanguard/EAC) → ban risk in games.
  The PDH `% Processor Performance` estimate covers "is the CPU boosting / throttling?" without it.
- **LibreHardwareMonitor** — one library with rich sensors, but it **loads the WinRing0 kernel
  driver** for CPU/board sensors (same anti-cheat/no-driver conflict), is MPL-2.0 (file-level
  copyleft), heavier, and **provides no FPS/frametime**. **Rejected** as the default path; PDH covers
  GPU load/VRAM driver-free, and NVAPI/ADLX would be the cleaner route for clocks if needed.
- **FPS / frametime** — there is no simple API for another process's FPS. Realistic routes: read
  **RTSS shared memory** (needs the user to run RivaTuner/Afterburner) or **PresentMon/ETW**
  (system-wide Present capture, admin only, no injection). The second one is **implemented since v1.23**
  (§29); RTSS is not used. Own Present-hooking is rejected (fragile, anti-cheat risk).

**Implemented now:** GPU load %, VRAM used, CPU clock (approx.), battery — all driver-free (PDH +
Windows APIs). FPS and frametime followed in v1.23 (§29), the graphics card's clock on Status in v1.31 (§61).

### 20.4 Per-pixel layered rendering (independent background vs content alpha)

The overlay renders **per-pixel** via `UpdateLayeredWindow` onto a 32-bpp premultiplied-ARGB bitmap
(`OverlayForm.RenderLayered`), not through the normal `OnPaint`. `WS_EX_LAYERED` is permanent (set in
`CreateParams`); `Form.Opacity`/`TransparencyKey` are **not** used. This gives, in one design:

- **Independent alpha for background vs content** — two separate sliders (`OverlayOpacity` = content,
  `OverlayBgOpacity` = background), each with quick preset chips. The content is drawn opaque onto its
  own layer, then composited at `contentAlpha`; the rounded background is filled at `bgAlpha`. So you
  can have a barely-there background with fully readable text.
- **Smooth anti-aliased edges** on any game background (grayscale AA on the content layer produces
  correct per-pixel alpha — no chroma-key fringing).
- **A soft drop-shadow** behind the content (the content layer re-drawn as a black silhouette at ~½
  alpha, offset by ~1 px) so text stays legible even with the background off, on light or dark scenes.
- **Perfect rounded corners** from the alpha shape (no `Region` clipping).
- **Natural click-through** — fully transparent pixels pass the mouse to the game by themselves; the
  lock (`WS_EX_TRANSPARENT`) additionally makes the whole window transparent to the mouse.

Compositing order per frame: background (rounded, `bgAlpha`) → shadow → content (`contentAlpha`) →
frame + drag grip. Layout is measured on a 1x1 bitmap at the window's DPI and the content/final bitmaps get
`SetResolution(dpi, dpi)`, so point-size fonts render identically to the measured size at any scaling.

**Move vs display mode:** while unlocked (draggable) the panel forces a visible, grabbable surface
(minimum ~43 % fill regardless of the background setting) plus a stronger accent frame and a 3×3 dot
grip, so it can be found and dragged even with the background off; locking restores the configured
background and enables click-through.

### 20.5 Bold-text option for the metric labels

Metric **values** are already `FontStyle.Bold`, but the small **labels** (`CPU`, `GPU`, `CPU%`, `RAM`
…) render in a muted grey at 9 pt, which becomes hard to read once the overlay is scaled down — users
compared it unfavourably with NVIDIA's HUD. `OverlayBoldText` (settings toggle **Bold text**, default
**on**) switches only the label font family from `Segoe UI` to **`Segoe UI Semibold`**. Semibold is a
distinct installed family, so this is a genuine weight step *lighter* than `FontStyle.Bold` — enough to
lift legibility without making the labels shout over the values. Values/header stay `Bold` either way.
The toggle lives in the overlay **Options** group and is reset by "Restore defaults".

### 20.6 What the labels say

The labels stay English in every UI language - short, and the convention of gaming overlays - but
each one says what it shows (changed after discussion #150, where a user asked for clearer
labels): `CPU%` next to `GPU%` and `iGPU%` (was `Load`), `Frametime` (was `Frame`), `CPU clock`
(was `CPU clk`), `Battery` (was `Bat`), `Time left` (was `Left`), `Charge limit` (was `Limit`), and
the processor model as `CPU model`, so it is not a second `CPU` row next to the temperature.
User-defined labels were considered and not built (roadmap #115): an editor with a field per
metric, a length limit, more translated texts, screenshots in reports that no longer match what
support expects, and settings an older version would drop, for a cosmetic gain.

### 20.7 The monitor of the overlay and of the crosshair (roadmap #20 and #120, v1.51)

`Core/MonitorPlacement.cs` decides which monitor the overlay is on and where, and which one the crosshair is on. It has no window of its own
and takes the list of monitors as an argument, so every case below is checked without plugging anything in.

**What was wrong before.** `OverlayX/Y` were saved correctly after a drag, but `OverlayForm.RestorePosition`
clamped them into `Screen.PrimaryScreen`, and `ApplySettings` runs on every show and every changed option. A
negative coordinate (a monitor to the left of or above the main one) counted as "never moved".

**What is saved.** `OverlayMonitor` is the monitor's `monitorDevicePath` from DisplayConfig, the identity the
scene guard for refresh rates already uses (§28); `OverlayMonX/Y` is the place on that monitor. The GDI name
`\\.\DISPLAY2` is not used: Windows hands those numbers out again when monitors change. `OverlayMonitorName`
is only for the list while the monitor is away. `OverlayX/Y` are still written, for versions before 1.51.

| Situation | Where the overlay goes |
|---|---|
| The remembered monitor is connected | Exactly where it was left, over the taskbar too |
| The same model on another socket (the path contains the port) | There, when exactly one monitor of that model is connected |
| It is not connected | The main monitor, the same offset, kept inside the working area. **Nothing is saved** |
| It is connected again | Back to its place |
| Dragged, snapped to a corner or picked in the list meanwhile | That is the new remembered place |
| Settings from before 1.51 | The monitor that contains the saved point, else the main one |

**The crosshair chooses separately.** `CrosshairMonitor` is a setting of its own, "" = the main monitor. Until 1.50 the
crosshair took the monitor that contained the overlay's saved point. Now that the overlay really stays on a second
monitor, that would pull the crosshair off the game. The monitor is not part of `CrosshairStyle`: presets, share
codes and *Restore defaults* describe the look and leave it alone. In the follow-the-pointer mode it is not used.

**Monitors coming and going.** `TrayContext.OnMonitorsChanged` listens to `SystemEvents.DisplaySettingsChanged`.
It drops the cached identities at once and places the overlay and the crosshair 700 ms after the last event,
because Windows reports one cable as several changes and moves windows around in between. The cache matters
for the crosshair, which asks for its monitor on every frame of the click effect: 0.001 ms with the
identities kept (measured on the owner's laptop with two monitors).

**Different scaling.** The panel used to be measured on `CreateGraphics()`, which reports the main monitor's
DPI even for a window on another one, and drawn at the window's DPI. Both now use `RenderDpi`. The size
Windows suggests in `WM_DPICHANGED` is declined, because the panel is measured from its own text. During a
drag the panel keeps the scale it started with and changes only on the drop: a panel that shrank under the
pointer could tip back over the edge between two monitors, grow, tip again, and never settle.

**The lists in Settings** (`UI/Controls/MonitorPicker.cs`, one per window) are refreshed by the page's live refresh, but the
field is touched only when the monitors or the choice changed. Two monitors with the same name are numbered
left to right.

![The Monitor lists of the overlay and of the crosshair, and a list whose monitor is unplugged](images/overlay_monitor.png)

## 21. Sub-tabs and the report/verify flows

**Sub-tabs (`SubTabs.cs`).** A reusable themed segmented control that splits a page into a few
sub-pages without adding top-level tabs. It's a child control that raises `Changed(int)`; the host
re-lays-out and shows only the active sub-page. Used in two places:

- **Status** — the heavy hand-painted canvas (§4 in RENDERING.md) is split into three sub-pages:
  `Charts` (rings, RAM, metric boxes, details card), `EC bytes` (profile-byte matrix + legend + live
  curve tables) and `Change log`. `SectionHeight(width, sub)` sizes the canvas to the active section
  only, and `Render` branches to `RenderBytes` / `RenderLog` (charts is the default). Content starts at
  a fixed `SecTop` below the title + sub-tab bar; the "Full log…" button is only shown on the log sub-page.
- **Report** — split into `Profiles` (the existing 4-scenario capture), `Fan curve` (below) and
  `Power test` (§60, the only one of the three that writes, and the only one that does not need
  MSI Center). Since v1.31 the strip carries glyphs and a fourth, leading `Start` segment: the page
  opens on a start screen of three tiles saying what each test answers, what it needs and whether it
  writes, because the difference (two are comparisons against MSI Center, one is a measurement that
  needs nothing) kept having to be explained in issues. Picking a tile activates the matching
  segment; the strip's `SetLabels` swaps captions in place on a language change (§21a).

**Language changes at runtime (§21a).** Text painted through `Lang.T` follows the language on the
next paint by itself; text *captured* into controls at construction (tab captions, sub-tab labels,
button text) does not. `MainForm.SyncStrip` therefore tracks the language it built the strip with
and, on drift, rebuilds the tab buttons and broadcasts `ThemedPage.OnLanguageChanged()` to every
page; Status and Report re-label their `SubTabs` (`SetLabels`) and re-derive captured captions
there. Pages created after the switch are simply built in the new language.

**Report is an icon, not a tab.** To free space in the main strip, Report was moved out of the tab row
to a `⚑` glyph button on the right (next to the theme toggle). `MainForm.ShowReport(sub)` deep-links a
sub-tab; the Models page ("Verify my model" CTA) opens sub 0, the Fan-curve page ("Report fan curve")
opens sub 1, and the tray groups all three under a "Report / verify" submenu.

**Fan-curve verification by tracer (`ReportPage`, `curve-support.yml`).** MSI Center only exposes the
curve editor in **Extreme Performance**, so the wizard guides the user there, then asks them to set a
**distinctive, non-default** curve: Fan 1 = `25 35 45 55 65 75`, Fan 2 = `20 30 40 50 60 70`. Because
MSI Center writes the curve into the same EC bytes we read, a single read-only 256-byte dump then
contains those sequences. `FindTracer` scans the whole dump for each run (exact 6-value, else the first
5) and returns the address — this **discovers** the per-model speed-table base, not just confirms a
guess. If the found addresses equal the shipped `FanCurveSpec` (`CpuSpeedBase` / `GpuSpeedBase`) the
model's curve can be marked verified; otherwise the real addresses are reported for review. Using
distinct sequences per fan is what lets us tell the CPU table from the GPU table and rules out a
coincidental match against the (static) default curve.

## 22. Design tokens & brand palette (v1.18)

The UI follows the ghostdeck.dev site palette. Dark mode: bg `#05070B`, surface `#0A0D14`,
card `#111622`, text `#F3F7FF`, muted `#A4ADBD`, border `#232C40`, green `#61E7A4`,
amber `#FFC15D`, danger/pink `#FF2F7D`, violet `#8D63FF`. Light mode keeps the neutral
greys with a blue accent.

Two accent tokens in `Theme.cs` — do not merge them:

- **`Theme.Accent`** — indicator colour (neon cyan `#3DE3FF` dark / blue `#3C7DFF` light).
  For things drawn ON a surface: icons, tab underline, ring gauges, links, badges, wordmark.
- **`Theme.AccentFill`** — fill colour (blue `#3C7DFF`, both modes) for interactive controls
  that carry white text or a white knob: primary buttons, checkboxes, toggles, slider fill,
  segmented controls, drop-down selection. White on cyan fails contrast, hence the split.

`Theme.Violet` (`#8D63FF`) is the secondary data colour (GPU-side gauges). Status badges
(`Ui.Pill`) are outlined chips (1px border + ~10% tint), matching the site's table chips:
tested/positive = Accent, experimental/limited = Amber, unsupported/negative = Red.

Profile colour defaults (Profiles.cs): Silent `#3C7DFF` (blue), Balanced `#FFC15D` (amber),
Extreme `#FF2F7D` (pink), Super Battery `#61E7A4` (green). The swatch palette must
contain every default (the selected-marker compares live `ColorFor`, so "Restore default
colors" in Settings moves the markers without a rebuild). Icon vector sources live in
`assets/icons/*.svg` (32-unit grid) and MUST be kept in sync with `IconPainter.cs` /
`TrayIconFactory.cs` when an icon changes.

**Tables.** `Theme.RowAlt` is a one-step-off-`Card` wash for zebra striping. The shared
table drawer `DrawGrid` stripes odd rows by default (`zebra`), and takes `rowTint` (explicit
per-row fill, wins over zebra) and `rowBar` (per-row left accent bar). The EC-bytes matrix
uses `rowTint` for a gentle per-profile wash (stronger on the active row) + `rowBar` for a
solid profile-colour edge; the active row's bar switches to `Theme.Accent`. The Charts detail
card stripes odd rows the same way (no more divider lines).

## 23. In-app updates (`Updater.cs`, Updates tab)

The daily background check (`Updater.CheckAsync`) compares the GitHub `releases/latest` tag to
the running assembly version. As of v1.18 it also reads the `GhostDeck.exe` **asset** URL + size
so the app can install the update itself instead of only opening the download page.

**Install flow (Updates tab):** *Install vX.Y.Z* → `DownloadAsync` streams the asset next to the
running exe as `GhostDeck.update.exe` (progress bar; size is checked against the release asset
size) → the file's **Authenticode signature** is verified (below) → `StartSelfUpdate` →
`Application.Exit()`.

**A release that needs a newer .NET (v1.47.0).** An asset named `GhostDeck-win-x64-net{N}.exe`
needs the .NET {N} Desktop Runtime. When the computer does not have it, *Install* first shows the
.NET card (install .NET with the update, download it yourself, cancel) and goes on only after
.NET is in place. The asset naming, the installer checks and the test switches are in §19.10.

**The downloaded file must be signed by the release identity (`Core/Authenticode.cs`).** A release
asset is just a file attached to a GitHub release: anyone with write access to the repository can
replace it after the fact, without going through the signing step in `release.yml`, and the in-app
path shows neither the UAC publisher prompt nor SmartScreen (the restart inherits the elevated
token; `HttpClient` downloads carry no mark of the web). So the app does that check itself:
`WinVerifyTrust` (chain to a trusted root, timestamp honoured, no revocation fetch so an offline
machine can still judge a file whose chain is complete in the signature), then the signer
certificate has to carry the project's **Trusted Signing durable identity EKU**
(`1.3.6.1.4.1.311.97.227492317.585399833.189491622.408323361`) and the publisher name
`FENIX INSPIRE` in its subject - the same string `release.yml` gates on. Trusted Signing rotates
the certificate every few days, so a thumbprint pin would stop matching within a week; the EKU
and the subject are what stays. The EKU belongs to the **certificate profile** (`ghostdeck-public`
in the signing account): every certificate issued from that profile carries it, and a profile
deleted and created again gets a new one, so the constant in `Authenticode.cs` has to follow such
a change. No revocation check is a deliberate choice: a revoked three-day certificate would still
validate through its timestamp, and the trade is accepted for an update check that must work
offline. A file that fails is deleted, logged (`errors.log`, `[note]`) and reported on the page as
"could not be confirmed as the GhostDeck publisher's" **without** opening the releases page, which
would hand the user the same file.

**The signed file must also be the version the release announced.** A signature says who built
the file, not that it is the newest one: with the release data under someone else's control, a
genuine OLDER build (one without this check) would otherwise pass as "v9.9.9". So the version
block of the signed image (`FileVersionInfo`, set by `dotnet publish -p:Version`) is read after
the signature check and has to match the announced version on major.minor.build and be newer
than the running exe's own file version (`Updater.VersionAcceptable`). A mismatch is refused the
same way as a bad signature, with the two versions in the message.

From the moment the file is checked it is held open (read, share-read) for as long as the
process runs, so while the app is up nothing can write to it or rename it. The handle goes with
the process and the script moves the file only after that, so between the exit and the move
there is a gap of up to about a second in which the folder's own permissions are the only
protection: the elevated token under Program Files, and in a folder the user can write to the
same exposure the exe itself has there. Debug builds only: `GHOSTDECK_UPDATE_UNSIGNED=1` skips
the signature check for an unsigned local build; Release builds have no such switch.

**The swap is version-independent — this is the key design point.** A running exe can't overwrite
itself, and the *downloaded* exe can't do the swap either (it might be any version, including one
that predates this feature — an early attempt to run the swap inside the downloaded exe via a
`--finish-update` arg failed exactly because the older downloaded build didn't know that arg and
was killed by the single-instance mutex). So `StartSelfUpdate` writes a tiny **cmd script** and
launches it hidden (`cmd.exe /d /V:OFF /c`, `CreateNoWindow`). The script waits for our PID to
exit (`tasklist /fi "PID eq <pid>" /fo csv | find`), `move`s the old exe to `<target>.bak`,
`move`s the downloaded exe onto `<target>`, `start`s it, and deletes itself.
`Program.CleanupAfterUpdate` (delayed 5 s on the next normal start) removes the leftover `.bak` /
`.update.exe`. Three rules keep that script honest (`Updater.ScriptText`, `Updater.WriteScript`):

- **No path in the script's text.** `cmd.exe` reads a batch file in the console's OEM code page
  (852 on a Polish system), not UTF-8, so a path with a national letter written into the script
  does not exist as far as the script is concerned, and `%NAME%` is expanded even inside quotes.
  Every path travels in the environment of the `cmd.exe` process (`GD_SCRIPT`, `GD_PID`,
  `GD_TARGET`, `GD_UPDATE`, `GD_RESULT`) and the script is pure ASCII: the environment block is
  Unicode and an expanded value is not expanded again. The script's own path is handed over the
  same way (`cmd /c "%GD_SCRIPT%"`), because cmd expands `%NAME%` on its command line too.
  `/V:OFF` keeps `!` literal whatever the user's registry says, the system tools are called by
  full path (`%SystemRoot%\System32\...`) so a `find` earlier in `PATH` (Git ships one) cannot end
  the wait loop early, and the one-second pause in the wait loop is a `ping` to loopback rather
  than `timeout`, which refuses to run without a console for its input.
- **Every step is checked, the restore included.** `move` of the old exe fails → it is
  untouched, start it again (result 11). `move` of the new exe fails (deleted, quarantined, locked)
  → the `.bak` goes back, start it (12). `start` of the new exe fails → the `.bak` goes back and
  is started (13). When the `.bak` cannot be moved back either, it is left where it is, nothing is
  started (there is nothing under the exe's name) and the result is 22 or 23 instead of 12 or 13.
  Each failure writes its code into `<target>.update-result`; `CleanupAfterUpdate` reads and
  removes that file on the next start (only the five codes above count), and the Updates tab
  says "the last update stopped at step N; this version was kept", or for 22 / 23 that the
  previous program had to be put back by hand. Limits: 13 covers a `start` that could not create
  a process; a new exe that starts and then dies is not detected (no health check, and `.bak` is
  removed 5 s into the next start). A failure before the script starts (no asset, download, script
  write, launch) still falls back to opening the releases page, with the app still running.
- **The script lives next to the exe, not in `%TEMP%`.** `cmd.exe` reads a batch file
  incrementally and `goto` re-scans it, so the script can be rewritten while it sits in its wait
  loop and the rewritten tail runs - with the elevated token the script inherited. `%TEMP%` is
  writable by every process of the user, elevated or not; the exe's own folder has whatever
  protection the exe has (under Program Files, only an elevated process can write there), which is
  the right bar: a process that can write next to the exe can replace the exe. There is no
  fallback location: when the script cannot be written next to the exe, `StartSelfUpdate` returns
  false and the update is called off.

**Single instance UX.** Launching the exe while GhostDeck is already running can't start a second
process (named mutex `GhostDeck_SingleInstance`); the second launch instead `Set`s the named event
`GhostDeck_ShowMainWindow`, and a background thread in `TrayContext` brings up the main window — so
double-clicking the exe (or the freshly-swapped one) always shows something.

**Release history (v1.24).** `Updater.RecentAsync(20)` lists the last 20 published releases;
`ReleaseInfo.Downloads` = the sum of the release assets' `download_count` (in practice the one
`GhostDeck.exe` asset). Each `ReleaseRow` shows tag + date + download count + a real ghost-styled
"Details ↗" button (opens the release on GitHub); clicking anywhere else on the row toggles the
FULL release notes inline. The notes are rendered by a markdown-lite pass (`ParseNotes`):
`#`-headers and bare `Added`/`Fixed`/`Changed`… section words become accent-colored headers,
`-`/`*` lines become bullets, `**bold**` runs switch font, `[text](url)` collapses to its text,
"Full Changelog" lines are dropped. The expanded height is measured with the same word-wrap
routine that draws (`DrawWrapped` with `draw:false`), so it is DPI-exact; collapsing restores the
fixed two-line preview height. Rows re-read their button label in `Restyle()` so a language
switch reaches them without a rebuild.

**Fetch failure is not terminal (v1.24).** A failed `RecentAsync` used to latch: `_loaded` was
set before the fetch, so the empty "couldn't reach GitHub" state survived until app restart.
Now `_loaded` is only set on success; on failure the tab shows the error + a "Try again" button
(`upd_retry`), retries automatically every 30 s while the tab is visible (WinForms timer), and
retries on every tab entry. A `_loading` flag keeps the manual button, the timer and OnEnter
from overlapping.

## 24. Settings backup, thermal alert, panic reset (v1.20)

**Settings export / import (Settings → Backup).** Export serialises the live `AppSettings` to a
user-chosen JSON file (same shape as `settings.json`). Import validates the file first (root must
be a JSON object with a `Language` property — an arbitrary JSON object would otherwise deserialise
into a defaults instance and silently wipe the user's settings), then calls
`AppSettings.TryImportFrom`, which is **all or nothing**: `Validate` first refuses a file whose
collections are missing or carry null entries (a file with `"Hotkeys": null` passed the shape check
and used to throw half-way through the import, after the language and the hotkeys were already
changed on the live object), then the import is rehearsed on a serialised copy of the live
settings, and only an import that went through on the copy is run on the live instance (the tray
context and all pages hold references to it, so it is mutated in place). A refused file leaves
every live setting as it was, is noted in `errors.log`, and nothing is saved. The picture a backup
may carry (`CrosshairImageBase64`) is not written by the import itself: the page stores it
afterwards through `CrosshairPainter.ImportImageBytes`, with the same 1 MiB / 512 px limits and
the same decode-and-resave as a normal picture import. Machine-local state is deliberately **not**
imported: `LastFirmware` (the firmware-change guard must keep judging against this machine), the
update-check timestamp, seen notice ids, and the window geometry. After a successful import the
page applies language, theme, autostart, hotkeys/tray menu (`SettingsChanged`), charge limit, and
overlay settings, then asks the window to build **every page again** (`MainForm.ReloadPages`,
deferred with `BeginInvoke` because the caller sits on the page being disposed). Pages build
their content once (the Scenarios page its scene cards, the fan curve page its preset list), so
without that the imported scenes and presets showed up only after a restart (24.10.2026).

**Copies in the app folder (`SettingsBackups`, `%AppData%\GhostDeck\backups`).** A copy of
`settings.json` is taken at start when the preferences in it differ from the newest copy, before
every import or restore, by hand from the Backup card ("Save a copy now"), and of a file `Load`
could not read. "Differ" means the two files parsed as JSON and compared key by key without the
fields that change on their own between starts (`LastUpdateCheckUtc`, `LastProfile`,
`LastFirmware`, `ModelsSeen`, the window geometry and the remembered sub-tabs), so a hundred
starts with the same preferences leave one copy, while a changed hotkey or scene leaves a new one.
Names carry the moment and the reason (`settings-20261024-011718-import.json`); the newest
`BackupKeep` stay (50 by default; the card offers 50, 75, 100, 125 and 150), older ones are
deleted when a new copy comes (10-20 KB each, so even 150 stay under 3 MB). The Backup card
lists them newest first with the reason; *Restore* puts one back through the same checked,
all-or-nothing path as an import (the current file is copied first, so a restore of the wrong copy
is one more restore away); *Delete* removes the chosen copy after a card asks.

![Settings → System → Backup: the copies kept by the app](images/settings-backup-copies.png)

![The question before a restore](images/settings-backup-restore-card.png) `Load` no longer swallows
a file it cannot read: the bytes are kept as a `-unreadable` copy and the reason goes to
`errors.log` ("settings.json could not be read (...)"); before, the app started with defaults
without a word and the next save overwrote the file, which is how an owner lost every setting on
24.10.2026 with nothing left to look at.

**The complete change history (`history-<year>.log`).** The in-app change log keeps the last
300 entries (`changelog.json`), which a day of testing fills; every entry is also appended to a
tab-separated text file per year next to it (time, source, detail, readback) that the app never
trims. **Status → Change log shows all of it** (`HistoryView`, 1.42; the separate full-log window
is gone): `ChangeLog.Everything` merges the files of every year with the in-app list (duplicates
dropped by time **to the second** + source + detail, because the list keeps milliseconds and the
file seconds; newest first). The detail and the readback are made one line of text when the
entry is made (`ChangeLog.Plain`: tabs and line breaks become spaces), so the list, the file and
the key see the same text; before, an entry with a tab counted twice and was written again at
every start. The view reads the files once per show; on every change while on screen, and on
every return to the screen, it merges **the whole in-app list** (not its last few entries, so a
burst of a dozen entries and a long absence lose nothing), and reads the files again when even
the oldest entry of a full list is new to it, since more may have rolled off into the file. At start `ChangeLog.BackfillHistory` writes every entry the list holds and the files
lack (the entries from before the file existed, up to 300) to the file of its year, oldest first,
so the file is complete from the first start of a build that keeps one. The view is a table the app draws itself. Everything you act on
sits above it: the range (today / 7 days / 30 days / all), the count ("200 of 1532 entries", so
it is plain that more is to come) and the search field that filters as you type over all four
columns on the first row; *Copy shown*, *Open history file* and *Clear the history* on the second.
A click on a column header sorts (time newest first by default, text columns A to Z); rows
alternate two tints and light up under the mouse with the accent bar of the Models tab; columns
are sized to their longest shown cell (the time in full, the detail column takes the rest, the
readback at most 40 %), and a detail or a readback longer than its column **wraps**, the row
growing to what the text needs (a scene's readback is a line per setting), never an ellipsis.
Every text is measured for real (`TextRenderer.MeasureText` with `WordBreak`, the same font,
width and flags the cell is drawn with) and the height is remembered per text, width and font;
a shortcut from an average Latin character width was tried and dropped, because CJK text, where
every glyph is about two Latin widths, came out a line short and was cut off. The newest 200 rows draw first, and when the page is scrolled to the last
row (the paint of that row is the signal) the next 200 come in on their own, after the paint, so
a history of thousands never draws at once and there are no pages to turn. *Clear the history*
asks first, then `ChangeLog.ClearWithArchive` copies the history files of every year and the
in-app list to `backups\history-<moment>\` in the app folder (a folder of its own every time,
suffixed when two clears fall in one second; a copy never overwrites an existing file), and only
after every copy deletes the files and empties the list; a copy that fails clears nothing. On this sub-tab the Status canvas buffers only its title
band (168 px), not a surface as tall as the history. Measured in the preview tool with 420
entries at 100 %: switching the sub-tab away and back 14-18 ms (median of 16 passes), a filter
keystroke 25 ms, the next 200 rows 32 ms, reading the files 0.6 ms.

User guide: [docs/CHANGE-HISTORY.md](CHANGE-HISTORY.md). How an entry flows, and what the sub-tab shows:

```mermaid
flowchart LR
    subgraph E["An event"]
        E1[Panel, tray, hotkey]
        E2[Scene, schedule, battery rule]
        E3[CLI: in the app or one-shot]
        E4[External change, alert, firmware]
    end
    E1 & E2 & E3 & E4 --> ADD[ChangeLog.Add]
    ADD --> MEM[(In-app list: the last 300)]
    MEM --> CJ[(changelog.json<br/>the whole list, rewritten)]
    ADD --> HL[(history-year.log<br/>one line appended, never trimmed)]
    MEM --> TRAY[Tray menu, diagnostics package]
    MEM --> MERGE{{ChangeLog.Everything<br/>one entry per time-to-the-second + source + detail}}
    HL --> MERGE
    MERGE --> VIEW[Status → Change log<br/>range, search, sort, 200 rows + more on scroll]
    HL --> OPEN[Open history file]
    START[Start] -.BackfillHistory: entries the files lack.-> HL
    CLR[Clear the history] -.copy to backups/history-moment/ first.-> HL
```

![Status → Change log](images/status-change-log.png)

**Saving.** `AppSettings.Save` writes `settings.json.tmp` and swaps it over the previous file
(`File.Replace`, which keeps the previous one as `settings.json.bak`), so a crash, a full disk or
a reboot in the middle of a write leaves either the old file or the new one, never a truncated
one that `Load` would read as "no settings". A save that fails is noted in `errors.log` once per
run; the app keeps running on what it has in memory. **An instance that never passed
`EnsureDefaults` is not saved at all** (a note in the log instead): a bare `new AppSettings()`
that a tool or a test builds a page on, and that the page's code then saves, would otherwise
land in the owner's file as defaults, which is exactly what the preview tool did twice on
24.10.2026. Tools and tests also point `AppSettings.DirOverride` at a folder of their own, so
every settings, history and backup file they produce stays out of the owner's profile.

**Thermal alert (Settings → Automation; off by default).** Runs on the existing 3 s tray poll,
*before* the `Writable` gate, so it also works on known-but-locked (Experimental) models; it is a
pure EC read. The read runs off the UI thread (`Task.Run` + `SynchronizationContext.Post`, guarded
by an `Interlocked` busy flag — same reasoning as the Status page's `RefreshAsync`). Trigger:
`max(CpuTemp, GpuTemp)` must stay at/above `TempAlertDegrees` (default 90 °C; UI offers
70–100 °C — the 70/75 steps exist mainly so the alert can be tried without heating the laptop
up first) continuously for
`TempAlertSeconds` (default 10 s); then an OSD toast + a GhostDeck card (§78; a tray balloon before 1.38) fire and a `Thermal` entry is
logged. A fixed 5-minute cool-down between alerts keeps a hot gaming session from spamming.
`EnsureDefaults` clamps hand-edited values (60–105 °C, 3–120 s).

**OSD display time.** `OsdSeconds` (Settings → Automation, 1–15 s, default 3) controls how long
every OSD toast stays fully visible (`OsdForm.HoldSeconds`; the fade in/out is unchanged). The
temperature alert passes `minSeconds: 5` to `ShowProfile`, so it stays up at least 5 s even when
the user prefers short OSDs for profile switches.

**OSD sizing.** The toast fits its width to the longer of the two text lines, capped at 960 px at
100 % scaling and at 60 % of the working area. Every pixel value (margins, the cap, the minimum
440x104, the accent bar, the dot, the corner radius) is multiplied by the monitor's scale, because
the fonts are in points and grow with it: with fixed pixels a 125-150 % screen broke even a short
title such as "GhostDeck · SSD running hot" onto two lines. Longer titles and messages wrap inside
that width and the toast grows downwards. The form breaks the lines itself, at spaces only, and
draws them one by one, so the measured height is the drawn height and a value with its unit stays
together; GDI+'s own wrapping split "75°C)" after the degree sign, and putting U+2060 (word joiner)
between "°" and "C" does not change where it breaks (measured on Windows 11, 2026-10-22). A single
word wider than the line (a long drive name) is the only thing split by characters. Title and
message start in the same column; the dot sits on the middle of the first title line.

![Wrapped OSD toast](images/osd_wrapped_toast.png)

**Panic reset hotkey (default Ctrl+Alt+F10).** Every step runs on its own (Windows key lock,
touchpad, Fan Boost, the Balanced recipe, the camera), a step that fails is recorded by name and
the rest still run; the OSD, the log and the CLI (`--panic`) then say which steps failed instead of
"done". One press back to a safe stock state: clears the
Fan Boost bit, then applies the **Balanced** recipe. No separate fan write is needed — the recipe
rewrites the fan-mode byte to auto (`0x0D`), which by design also releases a custom fan curve
(`0x8D`) and the Silent cap (`0x1D`). User-initiated, so it works even while the firmware-change
guard is blocking automatic writes. Shows an OSD confirmation and logs under the Hotkey source.

## 25. Fan-curve presets and per-profile curves (v1.21)

**Storage.** `FanCurvePreset` (name + the four point tables, same shape as the EC tables) lives in
`settings.json` (`CurvePresets`), so the settings backup from §24 carries presets automatically.
`ProfileCurves` maps a profile key to a preset name. `EnsureDefaults` sanitises both (no nameless
or duplicate presets, no dangling assignments) and `FanCurvePreset.IsValid(points)` is checked
before **every** EC write - an imported file can never push out-of-range bytes.

**Per-profile auto-apply.** `TrayContext.SetProfile` applies the assigned preset right after the
profile recipe (write tables → set fan mode `0x8D`). Three deliberate exceptions:
- **Silent is never assignable** - its power cap is the same EC byte (`0xD4`) the curve mode uses
  (§17/§19), so Silent always keeps stock fans; the UI shows the three other profiles only.
- **Panic reset** passes `applyCurve:false` - panic means stock behaviour, not "your preset".
- **ExternalSync never applies presets** - a profile set by MSI software is not ours to re-style;
  the preset returns on the next switch made through GhostDeck.

**Quick switch.** The tray "Fan curve" entry becomes a submenu once presets exist (editor +
"Auto (stock)" + one item per preset); with none it stays the plain open-the-editor click.
Applying a preset while in Silent switches to Balanced first (same warning logic as the editor).

**Sharing.** *Share…* opens the browser on a prefilled GitHub Discussion (category `fan-curves`)
containing the preset JSON plus model/firmware/app version. Nothing is posted automatically -
the user reviews and submits. Import de-duplicates names by appending " (2)".
Note for maintainers: the `Fan curves` category must exist (otherwise GitHub falls back to the
category chooser) and must NOT have a `.github/DISCUSSION_TEMPLATE/fan-curves.yml` form - the
structured forms ignore the `body` query parameter, which would drop the prefilled JSON.

## 26. Local hardware history (Status → History)

`TrayContext.SampleHw` (the 3 s poll, before the `Writable` gate) reads one `HwSnapshot` on a
worker thread and feeds two consumers from the same read: the thermal alert (§24) and the
`HwHistory` ring buffer (1200 samples ≈ 60 min). The buffer is **memory-only by design** - no
file, no network, starts empty each launch - so the feature adds zero privacy surface.
The Status "History" sub-tab draws fixed-scale (0-100) line charts - CPU/GPU temperature and
CPU/GPU fan duty, plus fan RPM on models that report a tach (dynamic ceiling with ≥500 RPM of
headroom) - over a 5/15/30/60-minute window (SegControl on the canvas, like the log button).
Unknown reads (≤ 0) are skipped rather than plotted as zero. Each sample also records the active
profile, and the visible window can be **exported to CSV or JSON** (Export… button) for external
analysis - a plain local file write. The crosshair overlay pattern is described in
RENDERING.md §9.

## 27. Command-line interface (v1.21)

`Program.Main(args)`: any argument routes to `Cli.Run` before the single-instance mutex is taken.
Commands: `--profile <id>`, `--cycle`, `--fanboost on|off`, `--overlay on|off`,
`--curve <preset|auto>`, `--panic`, `--status`, `--help`. Output is deliberately English-only
(machine-readable). Exit codes: 0 OK, 1 failed, 2 bad usage. `AttachConsole(-1)` makes the WinExe
print into the parent terminal.

**Two execution paths:**
- **App running** → the args are sent over named pipe `GhostDeck_Cli` (tab-joined line); a
  background server thread in `TrayContext` posts the command to the UI thread and executes it
  through the same code paths as the UI (`SetProfile`, `SetCoolerBoostState`,
  `ApplyPresetFromTray`, `PanicReset`) - so every gate (tier, experimental opt-in) and every OSD /
  ChangeLog side effect behaves identically. Response format `<exitcode>|<message>`.
  **The exit code is the operation's real result.** The setters are `void` and show a failure on
  the OSD; each records it in `TrayContext._opError` as well, `ExecuteCliCore` clears that before
  a call and answers `1|<message>` when it is set afterwards (`CliDone`). A scene runs every step
  on its own, collects the steps that failed by name and answers `1|scene applied partly, failed:
  ...` (§44). Before, `--profile` answered `0|profile set` even when the write had thrown.
  **The pipe has limits** (`Cli.MaxLineChars` 4096, `ServerReadMs` / `ServerWriteMs` 3 s,
  `ClientReadMs` 15 s). One server instance serves clients one after another, so a client that
  connected and said nothing, never ended its line, sent more than the cap or stopped reading the
  answer used to hold the pipe for everyone; now the server reads with a deadline and a cap
  (`Cli.ReadLineLimited`, on a pipe opened with `PipeOptions.Asynchronous` so the deadline can
  interrupt the read) and writes with a deadline, and drops such a client. On the client side a
  busy instance (the pipe exists, the connect timed out), one that does not answer in time, or a
  connection that breaks after the command was sent (a write that fails, a half answer, the
  streams throwing on cleanup over a broken pipe) is reported as failed with exit code 1 and is
  **not** treated as "nobody listening": the command may have been carried out, so it must not run
  a second time through the one-shot path (and its UAC prompt). "Nobody listening" is only a
  connection that was never made. The refusals that used to be silent count as failures too: Fan
  Boost on the backup WMI path, a charge limit saved but not written (automatic writes paused by
  the firmware guard, or no register on the backup path), a turbo mode a scene could not set, a
  fan mode that could not be put back after Fan Boost, and a fan-curve preset after a Silent to
  Balanced switch that failed (the curve is then not written at all). `--profile` takes only the four named profiles: `Enum.TryParse` alone accepted any
  number, and `--profile 999` reached the dictionary lookup before it was refused.
- **App not running** → one-shot mode: load settings, detect the device, same gates
  (`Tier.Tested` or per-model consent, below), apply directly via `Ec.*`, log to the shared
  ChangeLog file, exit. Commands that live in the running app (`--overlay`, `--crosshair`,
  `--scene`, `--winlock`, the `--fanboost` timer) start it and hand the command over (1.38, §77.4).
  **The same exit-code rule holds here.** A write that throws ends in exit code 1 with the
  message (the outer catch). The partial cases are said so too, instead of being swallowed:
  `--fanboost off` whose fan-mode restore failed answers "fan boost: off, but the fan mode could
  not be put back (...)" with exit code 1 (the bit is cleared, the fans may stay at max);
  `--profile` / `--cycle` whose assigned fan-curve preset could not be written answers "profile
  set: X, but the assigned fan curve was not applied (...)" with exit code 1 (the profile is set);
  `--panic` runs every step (Fan Boost off, camera back, Balanced) and answers "panic reset done
  partly, failed: ..." with exit code 1 when any of them threw. A caught-up travel expiry whose
  previous limit could not be written prints one line about it and logs it, and the command the
  user asked for still runs on its own result; the preference is saved either way. No-ops stay
  exit code 0: no assigned preset, a model without a curve, Silent (never gets a curve).

**Per-model experimental consent (1.36).** The old global `ExperimentalEnabled` switch is
replaced by `ExperimentalWriteFw`, a list of firmware prefixes the owner explicitly allowed
writes for. The gate compares against `DeviceProfile.MatchedPrefix(firmware)`, so consent is
tied to the exact prefix that matched: a BIOS update that changes the prefix drops the machine
back to read-only until the owner consents again. The Settings row only appears when the
detected machine is experimental, and it names the prefix it would unlock. Migration happens
once at startup: a legacy `true` narrows to the currently detected prefix (when that machine is
experimental) and the flag is cleared; the CLI still honours a not-yet-migrated legacy flag
read-only, so a one-shot call cannot disagree with a settings file the tray has not touched yet.

CLI profile changes count as user-initiated (the user ran the command), mirroring hotkeys; log
entries use the `Cli` source. Administrator rights: §77.1 - since 1.38 the exe itself does not
demand them at launch; only the one-shot path, which touches the EC, asks for them.

## 28. Display refresh-rate auto-switch (v1.22, discussion #18)

Requested by @alibi90: high refresh on AC, 60 Hz on battery, remembered per power source
(Armoury Crate has it; MSI Center doesn't). Implementation is **pure Windows display API** -
`EnumDisplaySettings` / `ChangeDisplaySettingsEx` from user32 (`Core/Display.cs`) - with **no EC
involvement**, so unlike everything else in the app it runs OUTSIDE the `Writable` gates and
works on every machine, including unrecognised firmware.

Safety rails: only the **frequency** is changed (resolution and colour depth are copied from the
current mode); only modes the panel **actually reports** at the current resolution are ever
requested (`SupportedRates()` filters `EnumDisplaySettings` by the current width/height/bpp);
`CDS_UPDATEREGISTRY` persists the choice like the Windows Settings page would.

**Targeting (#69).** All three entry points (`Current` / `SupportedRates` / `SetRefresh`) act on
the laptop's **built-in panel**, not on "the primary display". `QueryDisplayConfig` (active paths
only) is scanned for a target whose `outputTechnology` is embedded - `INTERNAL` (0x80000000),
`DISPLAYPORT_EMBEDDED` (11), `UDI_EMBEDDED` (13) or `LVDS` (6) - and that path's source is
translated to its GDI device name (`DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME` →
`viewGdiDeviceName`, e.g. `\\.\DISPLAY1`), which user32 accepts as the `deviceName` argument.
The connector type is the reliable "is this the laptop screen" signal: GDI device numbering and
the primary flag both move around with docking, the output technology never does. Resolution
happens fresh on every call (dock/undock remaps devices; calls are user-driven or ride the
AC/battery transition, so there is nothing worth caching). With no active internal path (lid
closed in clamshell mode, desktops) the device name stays `null`, which user32 treats as the
primary display. The Settings → Power card names the display being controlled
(`Display.Target()`); `DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME` supplies the panel's EDID
name when the panel reports one - many laptop panels do not, so the label falls back to a
localized "built-in panel" line. Scenes, the CLI and `--status` share the same choke point, so
a scene edited while docked stores the panel's rates, not the external monitor's.

The built UI follows topology changes live: MainForm listens to
`SystemEvents.DisplaySettingsChanged` (debounced 600 ms - the event also fires for the app's
own `SetRefresh`) and broadcasts `ThemedPage.OnDisplayChanged`. The Settings Display card
rebuilds only when the mode list or the resolved target actually changed (its snapshot is
`_dispRates`/`_dispTarget`), so a plain rate switch never yanks the scroll position; the
Scenarios rate brick lives in readonly fields, so when `RefreshTopologyChanged()` reports a
mismatch MainForm recreates the whole page (hidden recreations get `ForceHandles`, keeping the
next visit flash-free).

Scene rates carry a display identity: the editor stores `SceneDef.RefreshTarget` =
`monitorDevicePath` (from `DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME`) of the display whose
rate list it offered, and `SetRefresh(hz, expectedPath)` refuses the change when the resolved
target is a different physical display - a scene saved against an external monitor never
retunes the panel after undocking, and a panel scene never retunes an external in
second-screen-only mode. In the primary-display fallback the identity is read off the primary
path, recognised by its (0,0) desktop origin (trusted only when the driver set `DM_POSITION`).
The guard is best effort: a null identity on either side (older scenes, a display that reports
no path) leaves it open, and a rate the current target does not report is still refused softly
while the rest of the scene continues.

What the identifier is: `monitorDevicePath` is the monitor's device-interface path, e.g.
`\\?\DISPLAY#AUO18B8#5&2f...#{e6f07b5f-...}` - it encodes the EDID manufacturer/product id
plus the connector instance, so it stays stable for the same monitor on the same port across
reboots and re-plugs, and changes when the monitor moves to a different port (the scene then
skips its rate; re-saving the scene re-binds it). Lifecycle of the field
(`SceneDef.RefreshTarget`, JSON-persisted, null on scenes saved by older versions): the scene
editor stamps it in the same callback that sets `RefreshHz` (`Display.TargetPath()`), the
example scenes stamp it at creation, and the settings sanity pass clears it whenever
`RefreshHz` ends up null, so the identity always travels with the rate. In clone/duplicate
mode both paths share one GDI source, so the identity is whichever target enumerates first -
worst case the scene's rate is skipped, never applied to the wrong screen.

Wiring: `AppSettings.RefreshSwitchEnabled` (opt-in) + `RefreshOnAC` / `RefreshOnBattery`
(Hz, 0 = don't change; pickers in Settings → Power). `TrayContext.ApplyRefreshForPower` runs on
every AC/battery transition (in `Poll`, deliberately **before** the `Writable` early-return),
once at startup, and after a settings edit (`SettingsChanged`). Each switch shows an OSD toast
("240 Hz → 60 Hz") and logs a `Display`-source entry. `--status` (CLI) reports `refreshHz`.

## 29. FPS / frametime monitor and game-session reports (v1.23)

**Goal:** FPS and frametime of any game with zero footprint inside the game. **How:** a private
real-time **ETW session** (`Core/FpsMonitor.cs`, session name `GhostDeck-Present`) enabling two
user-mode providers - `Microsoft-Windows-DXGI` `{CA11C036-0102-4A2D-A6AD-F03CFED5D3C9}` (event 42
= `IDXGISwapChain::Present` start) and `Microsoft-Windows-D3D9` `{783ACA0A-790E-4D7F-8451-AA850511C6B9}`
(event 1) - and counting Present-start events per PID. This is the same source Intel PresentMon
uses. Raw P/Invoke to `advapi32` (`StartTraceW` / `EnableTraceEx2` / `OpenTraceW` / `ProcessTrace`),
**no NuGet dependency** (TraceEvent was rejected: a large package with native sub-dependencies
that would complicate the single-file publish), the same hand-rolled philosophy as `Perf.cs`.

**Design decisions:**
- **User-mode only, no injection.** ETW is a passive, official OS mechanism (PresentMon, CapFrameX
  and the Xbox Game Bar do the same), so it is anti-cheat-safe by construction - consistent with
  §21's "no kernel driver" rule. Hooking `Present` RTSS-style was rejected outright.
- **Runs only while watched.** `TrayContext.UpdateFpsActive()` starts the session when the overlay
  is visible with an FPS/frametime metric enabled, or when Status → Gaming is open
  (`MainDeps.SetFpsViewer`); it stops otherwise. Idle cost of the feature: zero.
- **Session hygiene.** ETW sessions outlive their process. `FpsMonitor.StopOrphan()` issues
  `ControlTrace(STOP)` by name at app start, and `StartSession` stops/retries on
  `ERROR_ALREADY_EXISTS` - a crashed instance can never wedge the feature.
- **QPC timestamps** (`Wnode.ClientContext = 1`) so frame deltas use `Stopwatch.Frequency`.
  `FlushTimer = 1` keeps real-time delivery within ~1 s.
- **Overlay follows the foreground PID** (`GetForegroundWindow` each 1 s tick); alt-tab shows "--"
  honestly. **Sessions are keyed by PID** and keep counting in the background, so alt-tabbing
  never splits a game session.
- **Session = sustained presenting.** A foreground PID that presents ≥ 5 FPS for 10 consecutive
  seconds is promoted; browsers / explorer / dwm / GhostDeck itself are excluded by process name
  (a YouTube tab presents 60 fps for hours and would otherwise "end a game session" on close).
  Reports require ≥ 45 s and ≥ 500 frames.
- **Metrics:** FPS = presents in the last second; frametime = average delta over that second;
  1% low = 1000 / p99 frametime over a rolling 30 s window (session-wide from a 0.25 ms-bucket
  histogram, so long sessions stay O(1) memory); stutter = frame > max(25 ms, 2× median).
  Present-start counting measures the *presented* rate (PresentMon's displayed-vs-dropped state
  machine is deliberately out of scope - irrelevant at overlay granularity).

**Surfaces:** overlay metrics `OverlayMetric.Fps` / `FrameTime` (FPS on by default for new
installs); Status → Gaming sub-tab (live boxes: FPS / frametime / 1% low / stutters; 60 s
frametime chart - per-2-px buckets, average line + red dots where the bucket max crosses the
stutter threshold, dashed median; last-session card); `HwSample.Fps` (-1 = no reading) feeding a
fourth History chart + CSV/JSON export column; CLI `--status` fields `fps` / `frameTimeMs` /
`game` (null when the monitor is off); ChangeLog source `Game` (enum **appended at the end** -
the JSON log stores ints).

**Game-session report:** `FpsMonitor` raises `SessionEnded` (worker thread) when a tracked
process exits; `TrayContext.OnGameSession` enriches the FPS summary with the EC side from the
`HwHistory` ring over the session's timespan (max CPU/GPU temp, average fan RPM, dominant
profile) - the FPS+EC pairing no plain FPS overlay can produce - then (on the UI thread) shows
the report popup, logs a `Game` entry and stores `FpsMonitor.LastSession` for the Gaming card.
The ring holds 60 min, so longer sessions summarise the last hour of EC data.

**Report popup (`Forms/SessionReportForm.cs`):** replaced the tray balloon (user request). A
borderless, per-pixel layered window (same UpdateLayeredWindow technique as the overlay), design
mixed from the mockup set: flat left edge with a cyan-to-violet gradient rail, square left /
rounded right corners, thin border on the other three sides, W4 speech-bubble tail aiming at the
tray, GhostDeck wordmark ("Deck" in accent cyan) and a "//SESSION-END" tag (deliberately
untranslated, like CLI output). Content: game + duration, four stat tiles (avg FPS / 1% low /
CPU max / fan RPM), a frametime sparkline with stutter dots (GameSession.Spark/SparkPeak - 120
averaged/peak buckets of the session's closing 30 s window, built in FinalizeDeadLocked), and
three actions: save the card as PNG (screenshot mode re-renders the same bitmap without buttons
/ tail / countdown), export the session as JSON (includes the spark series) or CSV, close.
Clicking the body deep-links to Status -> Gaming (MainForm.ShowStatusGaming -> SubTabs.SetActive).
Auto-hides after 60 s (countdown bar along the bottom edge, paused while hovered or while a save
dialog is open) and can be grabbed and dragged anywhere (a real move suppresses the body-click
action). WS_EX_NOACTIVATE - never steals focus from a game. Any deliberate interaction
(drag, PNG, export, the Gaming deep-link button) PINS the popup - the countdown (top edge, so
it never crosses the tail) stops and only the close button dismisses it. Visibility time and
an on/off switch live in Settings -> Notifications (20-60 s or 0 = until closed).

**Session store (`Core/GameSessions.cs`):** finished sessions persist to `sessions.json`
(newest first, trimmed to Settings -> Notifications "remembered sessions", 5-50, default 10).
Status -> Gaming shows a picker + per-session JSON/CSV export; the JSON/CSV serialisation is
shared with the popup (`GameSessions.ToJson/ToCsv/ExportWithDialog`).

### 29.1 Frame pacing in the session report (roadmap #6)

Average FPS and 1% low say little about how even the frames were. At session end
`FinalizeDeadLocked` now reads four more values out of the same session-wide 0.25 ms histogram
(512 buckets, last bucket = 127.75 ms and slower), so they cover the whole session at no extra
memory:

| Field (`GameSession`) | Meaning | Rule |
|---|---|---|
| `MedianMs` | median frametime | 50th percentile, interpolated inside its 0.25 ms bucket (a locked 60 FPS reads about 16.6, not the bucket edge) |
| `P95Ms` | 95 % of frames were this fast or faster | 95th percentile, interpolated the same way |
| `P01LowFps` | "0.1% low" | 1000 / 99.9th-percentile frametime, bucket upper edge (same style as the 1% low); 0 under 1000 frames, where that percentile is one or two frames |
| `FrameHist` | compact histogram | 51 ints: frames per 1 ms bin 0..49 ms, the last bin = 50 ms and slower |

All four are optional trailing record parameters with "none" defaults, so a `sessions.json`
written before them still deserialises; `GameSession.HasPacing` (not serialised) tells the UI
whether they are there.

- **Popup:** under the sparkline, one line `MEDIAN x.x ms · 95% ≤ x.x ms · 0.1% LOW n` (fixed
  English like the stat tiles) and a histogram strip with a `0 / 25 / 50+ ms` axis. Bar height is
  logarithmic in the count, so a few dozen long frames stay visible beside the bars around the
  median; bins at or past the stutter threshold max(25 ms, 2x median) are red, the rest cyan. The
  popup keeps its width and only grows in height; for a session without the data the block takes
  no room.
- **Status → Gaming** session card: two more rows, "0.1% low" and "Frametime"
  (`median x.x ms · 95% ≤ x.x ms`, `gm_pacing_row`), "-" for older sessions.
- **Status → Gaming, saved game**: under the live boxes and the live 60 s chart (unchanged), the picked saved game now shows two charts above its numbers: its frametime line (the closing stretch kept in `Spark`, stutter dots from `SparkPeak`) and its whole-game frame spread, "How even the frames were (whole game)" (`DrawSavedSpread`). Games saved before this version show the line and a note instead of the spread.

  The spread chart in Status is built to be read without the popup's context:
  - **Two views**, a switch in the header ("Real counts" / "All frames visible"), remembered in
    `AppSettings.SpreadLogView` (default: real counts). Real counts: a bar's height is its frame
    count on a linear axis labelled "Number of frames" with rounded gridline values. All frames
    visible: height = log10(1 + count), gridlines at 0 / 10 / 100 / 1 000 ..., and an amber
    note under the title that the height is squeezed and the bubbles keep the real numbers (in
    a real game one or two bars hold almost every frame, so on the linear axis the slow frames
    are a 2 px line). The note's room is kept in both views, so switching only repaints.
  - **Horizontal axis** in ms with the matching frame rate under it: `0 ms`, `16 ms / 60 fps`,
    `25 ms / 40 fps`, `50+ ms / 20 fps`, plus the caption "how long one frame took (and how many
    frames per second that is)". Axis and bubbles share one conversion (`FpsAtMs`: 1000 / ms at
    the bin's middle, from 30 fps up rounded to the nearest 5), so the 16 ms bar says 60 in both.
  - **Stutter rule, one for everything**: `GameSession.StutterFromMs` = twice the whole game's
    median, at least 25 ms, rounded up to a whole 1 ms bin; the last bin (50 ms and slower)
    always counts. Bars from that bin on are red here and in the popup strip, and
    `GameSession.StutterCount` adds them up. `FinalizeDeadLocked` stores that sum as `Stutters`,
    so the popup, the session table, the JSON/CSV export and the chart give one number; the
    live per-tick count (moving median of the last seconds) is only used while the game runs.
    Games saved before the histogram keep their stored count. The legend names the game's own
    line, "stutter (slower than 30 fps in this game)".
  - **Stutter bubble** (red edge) at the tallest red bar: "Stutters: 30 frames / slower than 30
    fps". It gives way to the peak bubble and to a clicked bubble it would overlap.
  - **Peak bubble**, always shown: an arrow to the tallest bar, "Most frames: 7 ms / 7 ms = 133
    fps, smooth" (or "stutter" when the peak itself is past the threshold).
  - **Click a bar** to select it: the bar is highlighted and a bubble shows "Selected bar: 9 ms /
    40 000 frames · about 105 fps". The selection stays until the same bar is clicked again (or
    another bar is clicked); it is per saved game and cleared when another game is picked. The
    hit zones are the bar columns of the drawn chart, so the selection follows scrolling and DPI.
  - **Bubble placement**: inside the plot and right of the count labels, so no bubble covers
    an axis value.
  - **"?" help**: the round button and the "help" link next to the title open a GhostDeck card
    (`GhostCardForm`, §11 of RENDERING.md) "How to read this chart": one bar = frames that took
    the same time, height = how many, further left = faster (16 ms = 60 fps, 33 ms = 30 fps),
    blue = smooth, red = visible stutter, and what a good game looks like (one tall blue hill,
    almost no red). One button, "Got it".
  - Height comes from `SpreadChartH` (font height + DPI), used both for drawing and in
    `SectionHeight`, so the bubbles and the two-line axis labels never clip at 100-200 %.
  All texts are `Lang.T` keys (`gm_sh_*`) in the 15 languages.

![The game-session popup with the frame-pacing line and strip](images/gaming_session_popup_pacing.png)

![Status → Gaming, a saved game's frame spread in the Real counts view: peak bubble, a clicked bar, the stutter bubble](images/gaming_frame_spread.png)

![The same game in the All frames visible view, with the note under the title](images/gaming_frame_spread_all.png)

![The help card behind the "?"](images/gaming_frame_spread_help.png)
- **Export:** JSON `medianFrametimeMs`, `p95FrametimeMs`, `p01LowFps` (null for older sessions)
  and `frametimeHistogram1ms`; CSV columns `median_frametime_ms`, `p95_frametime_ms`,
  `p01_low_fps`, `frametime_hist_1ms` (the 51 bins in one cell, separated by `;`). Decimals use a
  dot regardless of the Windows language.
- **Disk writes** during the game are a line of their own under the histogram (§91.10).
- **The last line** of the popup (profile, stutters, frames) ends before the four buttons: it is
  measured, takes smaller letters when it is too long, and goes without the count of frames when
  that is not enough either.

### 29.2 FPS snapshot shortcut (roadmap #35)

Shortcut action `FpsSnapshot` ("FPS snapshot", Settings → Hotkeys). It ships with **Ctrl+Shift+F12**, on:
every Ctrl+Alt+F-key already belongs to another action, Ctrl+Alt+letter is an AltGr letter on
many keyboard layouts (Polish ś, ą, ...), and the gaming shortcuts already sit on Ctrl+Shift
(overlay O / L). Read-only, registered
also on models where EC writes are off.

One press (`TrayContext.SaveFpsSnapshot`, `Core/FpsSnapshotReport.cs`): the FPS part is copied
on the UI thread (`FpsMonitor.Current`, `FpsMonitor.RecentFrames(30)`), the hardware part is the
overlay's read (`ReadHwOrTelemetry`: EC, or the WMI sensor blocks on telemetry-only machines) and
runs on a worker. The file goes where the report wizards save theirs: the Desktop, or Documents
when there is none, named `ghostdeck-fps-snapshot-<game>-<yyyyMMdd-HHmmss>.txt` (`no-game` when
nothing was measured). Format, UTF-8, labels in fixed English so files from any language read
the same:

```
GhostDeck FPS snapshot
Time:               2026-10-30 21:14:05
Laptop:             MSI Raider GE78HX 13V (17S1IMS1.114)
GhostDeck:          1.43.0

Game:               Cyberpunk2077 (PID 1234)
Window:             last 30 s, 1800 frames
FPS now:            60
FPS average:        60
1% low:             60 FPS
Median frametime:   16.6 ms
95% of frames:      <= 16.6 ms
Stutters:           6 (frames over 33.2 ms)

CPU:                87 °C, 4300 RPM, 62 % fan
GPU:                74 °C, 4100 RPM, 58 % fan
Profile:            Extreme
```

FPS average = 1000 / mean frametime of the window; 1% low = 99th percentile (left out under 100
frames); stutters use the usual max(25 ms, 2x median). The FPS monitor runs only while the
overlay shows an FPS metric or Status → Gaming is open (§29). When it is off, the file keeps the
hardware part and says `FPS: not measured` plus a translated note (`fps_snap_off`) on how to
turn it on; with the monitor on but no game presenting, `fps_snap_nogame`. An OSD toast names
the file (amber with the note when there was no FPS), and the History gets one `Hotkey` line
with the file name only (no user folder).

### 29.3 Low-FPS alert (roadmap #3)

Setting `LowFpsAlert` (FPS threshold, 0 = off, default off), picked under Settings → Gaming →
Overlay: Off / 30 / 45 / 60 / 90 / 120 FPS. `FpsMonitor` raises `Ticked` (worker thread) after
each 1 s tick with an `FpsTick` for its target: PID, name, FPS (the same 3 s event-time rate as
the overlay), whether it is the foreground window and whether it is a promoted game session.
`Core/LowFpsAlert.cs` holds the rules, `TrayContext.OnFpsTick` shows the toast:

- only while the FPS monitor runs (no extra ETW session is started for the alert);
- only a promoted game session in the foreground (no browsers, no shell, not while alt-tabbed);
- the game must have reached the threshold at least once in that session (per PID), so loading
  screens and 30 FPS menus right after the start stay quiet; a changed threshold applies at once;
- then three consecutive ticks below the threshold (a gap in the ticks starts the count over);
- at most one toast per game per 60 s.

The toast reads e.g. `FPS dropped to 41 (your threshold 60) · CPU 97 °C · GPU 81 °C`; the
temperatures are the newest sample of the 3 s hardware poll (`HwHistory`, not older than 10 s),
so the alert costs no EC read and writes nothing. It is also logged as a `Game` entry.

### 29.4 The frametime chart in the gaming overlay (roadmap #8)

`OverlayMetric.FrameChart` (bit 22, "Frametime chart (10 s)" in Settings → Gaming, off by default). The
FPS and Frametime numbers are averages over three seconds, so one 60 ms frame at 120 FPS moves them by
two or three; the chart shows it as a spike.

![A smooth game, one stutter, a game that slowed down, and the chart in the bar](images/overlay_frametime_chart.png)

**The data.** `FpsMonitor.Trace()` cuts the last ten seconds of the frame list the monitor keeps anyway
into 120 slices and returns the longest frame of each. Peaks, not averages: a slow frame between ten fast
ones would disappear in an average. A slice in which no frame ended is `NaN` (a game under 12 FPS, or the
seconds before the game started) and is skipped by the line. The window ends at the newest frame, not at
the clock, because the real-time ETW session hands events over up to about a second late and the right
edge would otherwise always be empty. The method takes 0.05-0.1 ms at 300 FPS, once a second, and only
while the item is on; the item also counts as an FPS item for starting the ETW session
(`UpdateFpsActive`).

**The scale.** The full height is `max(33.3 ms, 2 x median, 1.15 x longest frame)`, capped at
`max(100 ms, 4 x median)` (`OverlayForm.TraceCeiling`). The lower bound keeps a smooth game a low, level
line instead of blowing up differences of a tenth of a millisecond; the cap keeps one loading pause from
flattening everything else, and a longer frame then ends at the top edge. A red dot marks a slice of the
chart (about 83 ms) with at least one frame over `max(25 ms, 2 x median)`, the rule of the stutter counter and
with the same 30 s median: two stutters inside one slice share a dot, so the dots are not a count.

![A loading pause, a steady 30 FPS, a game that has just started, and no game](images/overlay_frametime_cases.png)

**The layout.** In the card the chart is a band of the card's full width under the FPS and Frametime
numbers (at the top when neither is on), at least nine label heights wide; in the bar it is a chip after
them. Next to the Frametime number it has no caption; without that number it carries the label
"Frametime" itself. The panel keeps its size and shows "--" without a game, so the overlay does not jump
when a game starts. It has its own half-transparent dark ground, so the line stays readable with the
overlay's background switched off.

![The chart alone, with FPS, without the overlay's background, and alone in the bar](images/overlay_frametime_layouts.png)

**What a refresh costs.** Measuring, drawing, composing and handing the whole overlay to Windows takes a
median of 12 ms at 100 % display scaling and 23 ms at 140 % with eight items and the chart (10 and 17 ms
without it), on the window thread of the reference GE78HX. At one refresh a second that is one to two
percent of one core.

#### LIMITS of the overlay's charts: what could lift them, and what not to do

> [!IMPORTANT]
> Read this before adding a chart to the overlay or making this one move faster. "Not tried" means exactly
> that: the way exists in the Windows documentation, nobody has measured it in GhostDeck yet.

| Limit | What the player sees | What could lift it | Do NOT |
|---|---|---|---|
| **A window of our own.** Nothing is injected into the game (§29), so the chart is drawn over the game, not inside its frame as RivaTuner, Steam and MangoHud do. | The chart cannot move with every frame. A game in exclusive full-screen may hide it. | Nothing, by design. Play in windowed or borderless mode, and leave Windows' full-screen optimizations on for the game (see below). | Hook the game's rendering, load a library into its process, or require another overlay to be installed. |
| **Frame times arrive once a second.** Windows hands over a real-time ETW buffer when it is full or when `FlushTimer` expires, and [one second is its minimum](https://learn.microsoft.com/en-us/windows/win32/api/evntrace/ns-evntrace-event_trace_properties). Every frame carries its exact time, so the chart is late, not inexact. | A stutter shows one to two seconds after it happened. | Not tried: slide the chart smoothly about 1.5 s behind the clock, when the data is already there. Not tried: an explicit [`EVENT_TRACE_CONTROL_FLUSH`](https://learn.microsoft.com/en-us/windows/win32/api/evntrace/nf-evntrace-controltracew), with its cost measured at 300 FPS. | Extrapolate frames that have not arrived. Build on `EVENT_TRACE_USE_MS_FLUSH_TIMER`, which is missing from Microsoft's [list of logging modes](https://learn.microsoft.com/en-us/windows/win32/etw/logging-mode-constants). |
| **A refresh redraws the whole overlay**, on the window thread: 12 ms at 100 % and 23 ms at 140 % (measured above). Ten a second would be 12 to 23 % of one core (calculated). | The chart moves in one-second steps. | Not tried: redraw only the chart and pass its rectangle as [`prcDirty`](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-updatelayeredwindowinfo) to `UpdateLayeredWindowIndirect`. Not tried: a small window for the chart alone, as the crosshair has (§79). | Shorten the overlay's 1 s timer. Move the same drawing to another thread and call it solved: the processor does the same work. |
| **Temperatures and fan speeds are not read more often.** On Windows 11 every read of the controller through WMI also makes Windows change a value in the registry. | A temperature chart would have a point every three seconds. | Use the samples `HwHistory` keeps anyway (one hour) and a window of 5 to 10 minutes. | Add a sensor read for a chart. |
| **Space.** A bigger overlay covers more of the game. | | Two or three charts at most, new ones off by default. | Draw a chart of every number. |

**Full-screen optimizations.** With them on, Windows runs many games that ask for exclusive full-screen as
an optimized borderless window, and overlays stay visible; Microsoft describes this, and why intercepting
a game's rendering can cost performance, stability and trouble with anti-cheat, in
[Demystifying Fullscreen Optimizations](https://devblogs.microsoft.com/directx/demystifying-full-screen-optimizations/).
The switch is per game: Properties of the game's `.exe` → Compatibility → *Disable fullscreen
optimizations*, which has to be unticked. This is Microsoft's description; it has not been tested with
GhostDeck's overlay.

## 30. Profile restore around sleep / startup (v1.23, opt-in)

Observed on the GE78HX: the EC sometimes comes back from S3/hibernation - and occasionally from
a cold boot - in **Super Battery** on its own, with no MSI software running. The poll's external
sync then faithfully ADOPTS that state (by design: don't fight external changes), which looks
like "the app switched by itself". Fix: `AppSettings.RestoreProfileOnResume` (Settings -> Power,
default OFF). The tray remembers the profile at `PowerModes.Suspend`, and 6 s after `Resume`
(EC needs a moment) re-asserts it via the normal `SetProfile` path (`ChangeSource.Restore`).
The last deliberate profile also persists (`AppSettings.LastProfile`, written on every
`SetProfile` - external syncs never land there) and is re-applied once at startup. Both paths
are skipped when the AC/battery auto-switch is enabled (it owns the choice) and both respect
`AutoWritable` (firmware guard).

**Startup profile pin (discussion #178).** `AppSettings.StartupProfile` ("" by default) lets
the startup half of the restore apply a FIXED profile instead of the last-used one: the
Settings -> Power picker "Startup profile" offers "Last used" plus the four profiles, and at
app start an explicit pick wins (`TryParse` on "" falls through to `LastProfile`). The
after-wake path deliberately ignores the pin - waking should bring back whatever was active
before sleep, which is that path's whole point. Same gates as above (restore toggle on,
auto-switch off, `AutoWritable`).

**Fan-curve restore (v1.24.x, discussion #49).** The EC cold-boots into its factory fan mode,
so a custom curve never survives a restart; the per-profile preset only came back if something
called `SetProfile` at startup (auto-switch on, or profile restore with a *different* boot
profile). Now the app remembers the curve that is LIVE in the EC - `AppSettings.CurveActive` +
the four point arrays + the preset name for the log ("" = a manual curve from the editor) -
recorded by every apply path (`ApplyAssignedCurve`, tray preset quick-switch, editor
enable/re-apply) and cleared by every "back to profile fans" path (tray "Fan: profile", editor
revert, panic reset). `AppSettings.RestoreCurveOnResume` (Settings → Power, default OFF) makes
`TrayContext.TryRestoreCurve` re-write those tables + `SetFanMode(advanced)` at startup and
6 s after resume, always AFTER the profile logic (so a recipe cannot overwrite the fan byte),
gated by `AutoWritable`, skipped in Silent (shared `0xD4` byte) and validated against
`FanCurveSpec.Points`/`SingleFan`. The profile restore itself also lost its
"already on that profile" short-circuit: a cold boot loses fan state even when the EC wakes in
the same profile, so restore now always re-asserts the full recipe (identical bytes are
harmless).

## 31. Single-curve boards (v1.23.1, issue #22)

Some budget boards expose only ONE controllable fan curve: MSI Center shows a single slider
(the CPU fan) and the GPU-side tables in the EC are a dead field the firmware never reads. The
first confirmed case is the Thin GF63 12VE (`16R8IMS1`) - the owner's wizard dump had the CPU
test curve at the shipped `0x72` while MSI Center offered no Fan 2 to set, and the owner
confirmed the single slider (cross-checked with YAMDCC).

Implementation:
- `FanCurveSpec.SingleFan` (new flag; set per model, e.g. `ModernCurveVerified with
  { SingleFan = true }`). It is orthogonal to `Verified`.
- **Editor** (`FanCurvePage`): with `SingleFan` the CPU plot takes the full width (`GraphRect`
  returns one rectangle), the GPU plot is not drawn nor hit-tested, the hint line is prefixed
  with `fc_single_note`, and the low-peak warning checks the CPU curve only. Presets still
  carry both point sets - the GPU half is inert ballast on such boards, which keeps the preset
  JSON format unchanged.
- **EC writes** (`Ec.WriteFanCurve`): the GPU temp/speed tables are NOT written at all when
  `SingleFan` - no more touching a dead field. This covers every caller (editor, per-profile
  presets, tray quick-switch, CLI) in one place.
- **Fan-curve wizard** (`ReportPage`): the two tracers are now located INDEPENDENTLY
  (`_curveCpuAt` / `_curveGpuAt`, -1 = not found) instead of the old all-or-nothing pair. A
  partial find reports the located half with its address (`rep_curve_cpuonly` /
  `rep_curve_gpuonly`) and checks the match against the corresponding side of the shipped map,
  so single-fan boards verify cleanly instead of producing a misleading "not located". The
  generated text report and the prefilled issue URL carry the per-fan detail
  ("GPU test curve not found (single-fan model or Fan 2 not set)").

## 32. Surviving WMI read failures (`AppLifecycle.cs`, v1.23.2)

Every EC read is a WMI `Get_Data` call, and such a call can fail for reasons that have nothing
to do with the EC: the MSI ACPI provider host is being recycled, `Winmgmt` restarts, the machine
goes to sleep or resumes, the app itself is being torn down, or Windows is shutting down (WMI
stops serving before our process is killed). Typical results are `ManagementException`
(`ShuttingDown`, `CallCanceled`, `ServerTooBusy`, `Timedout`) and the RPC-unavailable
`COMException` HRESULTs.

**A transient WMI failure is a missing sample, not an error to report.** It must never reach the
message loop, and it must never be retried in a tight loop against a provider that is already
struggling: drop that reading, keep the last good one, try again on the next normal tick.

Reported on v1.23.1: the gaming overlay refreshed once a second straight on the UI thread with
no guard (`OverlayForm` tick -> `TrayContext.BuildOverlaySample` -> `Ec.ReadHw`), so the first
refused read escaped into the message loop and WinForms put up its `ThreadExceptionDialog`
("unhandled exception ... Continue / Quit") mid-session. Every other periodic reader (Status
`RefreshAsync`, `TrayContext.Poll`, `SampleHw`, Fan curve `RefreshMode`) already had a
`try/catch`, which is why only the overlay ever showed it.

The overlay did not even have to be switched on: `SetOverlay(false)` only calls `Hide()` (the
form is kept so position and layout survive a toggle), but the 1 s timer was tied to the form's
lifetime (`OnLoad` / `OnFormClosed`) instead of its visibility, so a hidden overlay went on
reading the EC every second until exit. `OnVisibleChanged` now starts and stops the timer.

Rules in force:

1. **The guard lives in the EC layer, not in the callers.** `Ec.TryReadHw(dev, out hw)` is the
   only public entry point for hardware sampling (`ReadHw` is private behind it); it absorbs
   `ManagementException` / `COMException` / `ObjectDisposedException` / `InvalidOperationException`
   and returns false. Callers keep their last good data and try again on their own next tick -
   the next call reconnects on its own, since every EC call opens its own WMI connection
   (`Ec.GetInstance`). The overlay sampler (`BuildOverlaySample`) returns null on a refused read
   and `OverlayForm.Sample` keeps the previous `OverlaySample`. New code cannot reintroduce the
   crash, because the throwing variant is not reachable from outside `Ec`.
2. **Last line of defense, not a substitute for local handling.**
   `Application.SetUnhandledExceptionMode(CatchException)` plus handlers on
   `Application.ThreadException` and `AppDomain.UnhandledException`. `AppLifecycle.IsTransient`
   drops the WMI noise listed above; anything else is appended to
   `%AppData%\GhostDeck\errors.log` (capped at 128 KB) and the app keeps running. A release build
   must never show the stock .NET exception dialog.
3. **Stop polling when the session really ends.** `AppLifecycle.ShuttingDown` is set by
   `SystemEvents.SessionEnding` / `SessionEnded` only, never by an exception (a WMI error code is
   not evidence about the machine's state, and latching on one would freeze every EC read for the
   rest of the session). `TrayContext.Poll` and the overlay timer stop on that flag.

`errors.log` is the file to ask for in a bug report; it is written only for real, unexpected
failures, so an empty or missing file is the normal state.

## 33. Settings shows live state (v1.24)

Settings controls are built once with build-time values, but two of those values can change
elsewhere while the page exists: the language (tray menu -> `TrayContext.ChangeLanguage`) and
the theme (header moon button -> `Theme.Toggle`). The page used to keep showing the stale
selection in both cases.

`SettingsPage.SyncExternal()` runs from `OnEnter` and `LiveRefresh` (the tray path calls
`UpdateUi` -> `MainForm.RefreshActive` -> `LiveRefresh` of the visible page, so a change made
while Settings is on screen lands immediately):

- **language drift** (`_uiLang != Lang.CurrentCode`): full `BuildForm()+Layout2()` inside
  `Ui.BatchRedraw` - every label changes anyway, and the rebuild re-reads all current values;
  `BuildForm` records the language it was built with.
- **theme drift**: `_themeSeg.Selected = Theme.Dark ? 1 : 0` - `SegControl.Selected` does NOT
  raise `SelectedChanged`, so re-pointing it cannot loop back into `Theme.Set`. Also done in
  `ApplyTheme`, which the header button triggers on every page via `Theme.Changed`.

`UpdatesPage` gets the same treatment for its build-time texts: `ApplyThemeText()` (re)sets the
button labels and per-row "Details" captions and is called from `OnEnter`, `ApplyTheme` and a
new `LiveRefresh` override.

## 34. Settings sub-tabs (v1.24)

Settings outgrew its two-column card dump (raised in discussion #9; layout chosen by the owner
from ten mockups - sub-tabs like the Status page, with icons and a tile start page).

- `SettingsPage` keeps per-group card lists (`_gLeft[]` / `_gRight[]`); groups: 0 = Start,
  then General, Power, Notifications, Gaming, Hotkeys, System. Only the active group's cards
  are visible and laid out; hidden groups' controls stay built, so the language-change rebuild
  path and all handlers are unchanged.
- `SubTabs` (same control the Status/Report pages use) gained optional per-segment glyphs
  drawn with Segoe MDL2 Assets, matching the main tab strip's icon language. Glyphs: Start
  E80F (Home), General E790 (Color), Power E945 (LightningBolt), Notifications E7BA (Warning),
  Gaming E7FC (Game), Hotkeys E765 (KeyboardClassic), System E90F (Repair).
- The Start page is a grid of `GroupTile`s (glyph + group name + one-line description; 3 per
  row, 2 on narrow windows). Clicking a tile equals clicking its strip segment.
- The active sub-tab persists in `AppSettings.SettingsSubTab` (0 = Start, the first-run
  default). `SelectSub` saves it, resets the scroll position and relayouts. So Settings
  reopens exactly where the user left off, across app restarts too.
- The full-width overlay panel IS the Gaming sub-page. The old Power card was split: battery
  side (charge limit, AC/battery profiles, restore-on-resume) stays `set_grp_power`; the
  refresh-rate rows moved to a new Display card (`set_grp_display`).
- Group assignment: General = Appearance, Interface, Application icon; Power = Power + Display;
  Notifications = alerts/OSD; Hotkeys = shortcuts; System = Startup & tray, Updates, Tray
  menu, Backup.
- (1.50) Automation has two columns of about the same height: the alerts and the automation pause on
  the left, the scene schedule, the disk write alert (§91.5) and the weekly disk summary (§91.9) on
  the right.
- (v1.37) The Notifications group is now **Automation** (title key `set_sub_auto`, glyph E9F5
  Processing; the constant is still `SubNotif`): it holds the alerts card and the scene
  schedule, which moved here from Power. Power = Windows power alone in the left column (it
  is as tall as the rest together); Power, Display, Battery health and Battery rules in the
  right one. Battery rules stay on Power on purpose - they are about the power source.

### 34.1 Start page dashboard + strip active state (v1.24)

The Start page is a dashboard, not just navigation:

- **Live tile state.** `SettingsPage.RefreshTiles()` (called from `OnEnter`, `LiveRefresh`,
  after builds and after tile toggles) writes each tile's third line from the CURRENT
  settings: General = theme + language; Power = charge limit (+ "AC x Hz / bat. y Hz" when the
  refresh switch is fully configured); Notifications = threshold/time or Off; Gaming =
  overlay on/off + enabled-metric count; Hotkeys = enabled count or Off; System = autostart +
  update-check state. A small dot (Theme.Green / Theme.Faint) encodes the group's main on/off;
  General has none.
- **(v1.37) What the tiles say now.** Power adds the Windows power state, read live through
  `PowerPlan`: "Windows: Balanced" (the mode the card shows lit, or "Windows: Auto" while the
  profile sync is on) and "Turbo off" only when turbo IS off - with the source in brackets
  when just one of the two is off. Automation lists what runs on its own: "Schedule rules: N"
  (enabled rules, only while the schedule is active), the temperature alert, the SSD alert,
  then the OSD time; a part that is off is left out, and "Off" appears only when none is on.
- **Quick switches.** `GroupTile.AttachToggle(get, set)` embeds a ToggleSwitch top-right;
  used on Gaming only (overlay via `D.SetOverlay`). The Notifications tile carried one for
  the temperature alert until v1.37; as Automation it has a schedule and several alerts
  behind it, so one switch would not say what it turns off. The toggle is a
  child control, so clicking it never triggers the tile's navigate click; `SyncToggle` uses
  the silent `Checked` setter, so re-syncing cannot loop into the action.
- **Status header.** `HomeHeader` draws model + tier pill (`Ui.Pill`) + firmware + version
  from `D.Status()` / `D.Firmware` / `D.AppVersion`. When `D.UpdateAvail()` (new MainDeps
  member; `TrayContext._updateAvail` is set by the daily check) returns a release, a filled
  accent chip appears; clicking it calls `D.OpenUpdates(tag)`.
- **What's new.** A link under the tiles calls `D.OpenUpdates("v" + AppVersion)`;
  `MainForm.ShowUpdates(tag)` -> `UpdatesPage.FocusRelease(tag)` expands (and scrolls to) the
  matching `ReleaseRow` once the release list is loaded - the deep link survives the list
  loading later (`_focusTag` is consumed in `TryFocusRelease` after a successful fetch).
- **Strip active state (user report).** Opening a page from an icon-only button (Report,
  Updates, or a tab collapsed to an icon) left NOTHING highlighted in the strip - TabButtons
  had an Active state but GlyphButtons did not. `GlyphButton.Active` now paints an AccentSoft
  fill + accent border + accent glyph, and `MainForm.ShowTab` updates `_tabIcons`,
  `_reportBtn` and `_updatesBtn` alongside the tab row.

## 35. Release code signing (v1.24)

Release binaries are Authenticode-signed in CI with **Azure Artifact Signing** (managed
short-lived certificates in a Microsoft HSM; publisher subject
`CN=WYGODA DAWID FENIX INSPIRE`). Nothing is signed locally - only the release workflow.

- `release.yml` runs in the GitHub environment `release` with `id-token: write`.
  `azure/login@v3` authenticates via an **OIDC federated credential** on the Entra app
  `ghostdeck-ci`, so the repo stores no passwords or secrets - only three non-secret Actions
  variables (`AZURE_TENANT_ID`, `AZURE_CLIENT_ID`, `AZURE_SUBSCRIPTION_ID`).
- The repo is opted in to GitHub's **immutable OIDC subject** format
  (`use_immutable_subject=true` via the REST API), so the credential matches on stable
  numeric IDs (`repo:wygodad@697658/ghostdeck@1281617924:environment:release`) instead of
  renameable account/repo names.
- `azure/artifact-signing-action@v2` signs `publish/GhostDeck.exe`: endpoint
  `https://eus.codesigning.azure.net/` (must match the signing account's region), account
  `ghostdeck-signing`, certificate profile `ghostdeck-public`, SHA-256 digest, RFC 3161
  timestamp from `timestamp.acs.microsoft.com`. The certificates are short-lived by design;
  the timestamp is what keeps signatures on old releases valid after the cert expires.
- A **hard gate** follows the signing step: `Get-AuthenticodeSignature` must report `Valid`
  and the signer subject must contain `FENIX INSPIRE`, otherwise the job fails before the
  release step - an unsigned or wrongly-signed exe can never be published.
- `workflow_dispatch` has a **dry-run** input: build + sign + upload the exe as a workflow
  artifact, with no release created. Used to validate the pipeline end to end.
- Every action in the three workflows is pinned to a **commit SHA** (`uses: owner/action@<sha>
  # vN`), not a moving tag: a tag can be re-pointed by whoever controls the action's repository,
  and in the release workflow that would be code running with the signing credential. Updating an
  action means looking up the new tag's commit and changing the SHA on purpose.

## 36. msi-ec sync pipeline, stage 1 (2026-07-28)

`Core/Devices.cs` was seeded from [msi-ec](https://github.com/BeardOverflow/msi-ec), the
community-maintained Linux kernel driver whose per-model EC maps keep evolving. Stage 1 of
the sync pipeline is a **report-only watchdog**: `tools/msiec-sync.py` fetches upstream
`msi-ec.c`, parses every `CONF_*` block (shift/fan/charge/super-battery addresses, mode
values, firmware lists with their model-name comments) plus our `Devices.cs`, and diffs them.
`.github/workflows/msiec-sync.yml` runs it every Monday 06:00 UTC (plus manual dispatch,
`permissions: contents read / issues write` only) and opens or comments a "msi-ec sync
report" issue when anything changed. **It never edits code** - imports go through a normal
reviewed commit and reach users only with a release, always as `Tier.Experimental`. A parse
failure (upstream layout change) files a "parser needs an update" issue instead of guessing;
exit codes: 0 none / 10 diff / 2 parse failure.

Report sections: (a) new prefixes whose conf has a Silent fan value, with ready-to-paste C#
lines; (b) new prefixes WITHOUT a Silent fan value - human design decision, never blind
import (our Silent/Balanced detection keys off the Silent fan byte, see §17/§19); (c) address
mismatches for prefixes we already ship - the early-warning channel for upstream corrections
(this is how the 15P4EMS1 confirmation would have surfaced automatically); (d) firmware
version strings missing from `tools/msiec-fw-baseline.txt` (informational; refresh with
`--update-baseline` after handling a report).

Known equivalences and acks encoded in the script:
- `CHARGE_EQUIV {(0xD7, 0xEF)}` - msi-ec standardises charge control on `0xEF` everywhere,
  while the G2 family also accepts `0xD7 = 0x80|percent`, which is what we ship and have
  verified on real hardware (§7). Not a divergence worth chasing weekly.
- `NOSILENT_ACK` - the 14 prefixes found in the 2026-07-28 review (CONF_G1_1: 16U7/17E7/
  17E8/17F2-17F6 = GP65/GL65/GP75/GL75/GF75 Thin; CONF_G1_9: 17G1EMS1/2, 17G3EMS1 = GS75
  Stealth / P75 Creator; CONF_G1_10: 16P5, 1782 = GE63 Raider 8RE / GT72, old gen with fan
  values 0x0C/4C/8C). All three confs lack `FM_SILENT` and G1_1/G1_9 carry an extra Sport
  shift value (0xC0) we do not model - which is exactly why the original import skipped
  them. They are parked in a tracking issue until a no-Silent handling design lands (the
  owner's own GS75 is the planned hardware pilot); remove a prefix from the ack set when it
  gets imported. `--include-acked` prints them again.

Stage 2 (not built): generating a ready PR instead of an issue - deliberately deferred until
the report has earned trust, since these maps drive EC writes.

First live report handled (#59, 2026-08-04): the 10 section-(a) prefixes were imported as
Experimental (recognition 145 models, 128 experimental), the four new no-Silent G1
prefixes (1799/17E9/17F4/17H1EMS1 - same CONF_G1_1/9/10 families) joined `NOSILENT_ACK`,
and the baseline was refreshed to 372 ids. The report format worked as designed.

**Upstream shortened its firmware lists (#359, 2026-11-16).** msi-ec's PR #773 ("Drop minor
version", merged on 9 November 2026) replaced every full firmware id in the `ALLOWED_FW_*`
lists with a shortened one, the 8-character prefix plus the first character of the version
(`15M3EMS1.113` -> `15M3EMS1.1`), and the driver now cuts the last two characters off the id it
reads before matching (`ver_truncated` in `load_configuration`). The reason given in the PR:
the last two digits are the update number, so one entry covers every update of a firmware
line and the lists shrink. The first weekly report after the merge listed all 178 upstream ids
in section (d) as new, although no prefix was new. Since then the script compares section (d)
by `fw_key()` (prefix, dot, first version character), so the full and the shortened spelling
are one entry in either direction, and a later return to full ids stays quiet as well; the
baseline holds the shortened form (182 ids on 2026-11-21). Only the script shortens: Devices.cs,
the signed model database and the app keep full firmware ids and 8-character prefixes.
From the same report: `15A3EBA1` (Prestige 16 AI+ MercedesAMG B2VMG, CONF_G2_3, the Evo's board)
was imported as Experimental with the Evo's recipes and family maps (DataVersion 20261217), and
`17G3EWS1` (WS75 10TK, CONF_G1_9, no Silent fan value) joined `NOSILENT_ACK`.

## 37. One-click diagnostic package (v1.24.x, roadmap #30)

Settings → System → Diagnostics → "Save diagnostic package…" builds one zip
(`SettingsPage.SaveDiagnostics`, `System.IO.Compression`):

- `report.txt` - app version, EC firmware, detected model + tier, Windows version;
- `ec-dump.txt` - a fresh read-only `Ec.DumpAll()` in the wizard's hex format, or - when the
  read fails - the `AppLifecycle.DescribeEcFailure` text plus the raw exception message (that
  failure text is itself the diagnostic, see issue #48);
- copies of `settings.json`, `changelog.json` and `errors.log` (only when present) from
  `%AppData%\GhostDeck`.

All three go in as cleaned copies: `settings.json` and `changelog.json` without the programs, games, folders
and file paths they can hold (§91, §92.7), `errors.log` with every file and folder path replaced by `(path)`
(`AppLifecycle.WithoutPaths`; the line numbers of the program's own code stay). Half of issue triage used to be requesting exactly these pieces one by one.

## 38. Battery health, battery-time estimate, SSD temperature (v1.24.x, roadmap #14/#15/#17)

All three stay inside the project's "no kernel driver" rule - plain WMI, admin only:

- **Battery health** (`Core/BatteryHealth.cs`, card in Settings → Power): `root\wmi`
  `BatteryStaticData.DesignedCapacity`, `BatteryFullChargedCapacity.FullChargedCapacity`,
  `BatteryCycleCount.CycleCount` (all mWh / count; 0 = firmware does not report it - common
  for CycleCount). Wear % = 100 - full*100/design, clamped. Read once at card build; the
  values change too slowly to poll.
- **Estimated battery time** (`Perf.BatteryMinutesLeft`): `Win32_Battery.EstimatedRunTime`
  (minutes), only queried while discharging; sentinel/garbage values (charging returns huge
  numbers) are filtered by a 0 < m < 6000 window; cached 15 s. On the charger both forms answer -1 at
  once and drop the cached estimate. Shown in the tray tooltip
  (`TrayContext.UpdateTrayText`, refreshed by the 3 s poll, defensively capped at the 127-char
  NotifyIcon limit), on Status → Charts row 3, and as the `BatteryTime` overlay metric.
- **Storage panel** (`Perf.Disks`, cached 5 s): one entry per physical disk, ordered by the
  Windows disk number. Names and sizes come from `MSFT_PhysicalDisk`
  (`root\microsoft\windows\storage`); used/total volume space is summed per disk via the
  `Win32_DiskPartition` → `Win32_LogicalDiskToPartition` association in `root\cimv2` (keyed by
  `DiskIndex`, which equals `MSFT_PhysicalDisk.DeviceId`). Status → Charts row 3 shows each
  disk with a usage bar (amber ≥90 %) and its temperature (amber ≥70 °C); the overlay's
  `SsdTemp` metric shows both disks ("37/50°", like the Fans metric) via `Perf.DiskTemps2()`.

  **The temperature ladder.** No single Windows API covers every drive/driver combination, so
  each disk's temperature is resolved by trying four sources in order and stopping at the
  first that answers (a value outside 1-119 °C counts as "no answer" and shows as "—"):

  1. **Bulk WMI**: one `SELECT DeviceId, Temperature FROM MSFT_StorageReliabilityCounter` for
     all disks at once - the cheapest path, but the class often cannot be enumerated directly
     and returns nothing (PowerShell's `Get-StorageReliabilityCounter` has the same
     limitation: it requires piping a disk in).
  2. **WMI association**: `ASSOCIATORS OF {MSFT_PhysicalDisk.ObjectId="…"} WHERE ResultClass =
     MSFT_StorageReliabilityCounter`, per disk (the ObjectId's backslashes and quotes must be
     escaped in the object path).
  3. **Storage temperature property**: `DeviceIoControl(IOCTL_STORAGE_QUERY_PROPERTY)` on
     `\.\PhysicalDriveN` with `StorageDeviceTemperatureProperty` (= 52). The response is a
     `STORAGE_TEMPERATURE_DATA_DESCRIPTOR`: 24-byte header (`InfoCount` at offset 12), then
     16-byte `STORAGE_TEMPERATURE_INFO` entries with the signed Celsius temperature at entry
     offset 2; the hottest sensor wins. `desiredAccess = 0` suffices for property queries;
     elevation (which the app always has) is required. Some drivers do not implement this
     property at all - e.g. the Kingston SKC3000 answers nothing here while step 4 works.
  4. **NVMe SMART/health log** - the route CrystalDiskInfo takes, supported by practically
     every NVMe drive: the same IOCTL with a protocol-specific query
     (`StorageAdapterProtocolSpecificProperty` = 49, then the device variant 50;
     `STORAGE_PROTOCOL_SPECIFIC_DATA` = ten DWORDs starting at the query's
     `AdditionalParameters`, offset 8: `ProtocolType = 3` Nvme, `DataType = 2` LogPage,
     `ProtocolDataRequestValue = 0x02` health-info log, `ProtocolDataOffset = 40`,
     `ProtocolDataLength = 512`). The payload starts at 8 + the returned `ProtocolDataOffset`;
     **Composite Temperature is bytes 1-2, little-endian, in Kelvin** - converted as
     `°C = K - 273`.

  All constants and struct layouts above were verified against the Windows SDK headers
  (winioctl.h / nvme.h 10.0.19041), and steps 3-4 are plain user-mode `DeviceIoControl` - the
  "no kernel driver" rule holds. Real-world coverage of the ladder on a dual-SSD machine:
  a Samsung MZVL2 answers at step 3, a Kingston SKC3000 only at step 4.

`OverlayMetric` gained `SsdTemp = 65536` and `BatteryTime = 131072`; `OverlaySample` carries
both values from `BuildOverlaySample` so a refused EC read still leaves OS-side metrics intact.
(`OverlayMetric.DiskWrite`, bit 21, "Disk write" in MB/s, is described in §91.10; `FrameChart`, bit 22, the
frametime chart, in §29.4.)

## 39. Telemetry-only mode: MSI WMI sensor blocks (v1.24.x, issue #48)

Some MSI firmware does not implement the EC method interface at all. Proven on a Delta 15
A5EFK (`15CKEMS1.108`): the owner extracted the 16 MB BIOS, decompressed every volume and
decoded the firmware `_WDG`, and the `MSI_ACPI` GUID `ABBC0F6E-8EA1-11D1-00A0-C90629100000`
is **absent** - from the image and from the live DSDT. The class visible in Windows comes
from a MOF installed by MSI's software with no firmware backing, which is why every method
call (including a correctly formed `Get_Data` with a full 32-byte `Package_32`, elevated,
on both mapper instances) returns `NotSupported`. That is a firmware fact, not a bug we can
fix: no register map, buffer shape, instance or privilege level can create an interface the
firmware does not have.

What that firmware DOES back are vendor DATA blocks: `MSI_CPU`, `MSI_VGA`,
`MSI_Master_Battery`, `MSI_Power`, `MSI_System`, `MSI_AP`. Each is exposed as instances
`ACPI\PNP0C14\0_N` where N is the byte index inside the block, and the value sits in a
property named after the class. **Byte index 1 is the live temperature in °C** - established
by CPU-load correlation on that machine (56 → 90 °C under load, GPU steady 52-54 °C) and
cross-checked here: the class GUIDs on the tested GE78HX match the reporter's `_WDG` decode
exactly (`MSI_CPU` BD2A216F, `MSI_VGA` 1EC3EC7A, `MSI_AP` A1753D7C), so the blocks are a
platform-wide MSI feature rather than one board's quirk.

`Core/MsiTelemetry.cs` reads those two blocks (cached 2 s, same 1-119 °C sanity window as the
EC path, elevation required - the blocks deny non-admin callers). `TrayContext` probes it
once at startup when no device profile matched (`_telemetryOnly`), and `ReadHwOrTelemetry`
supplies temperatures wherever the EC would: Status rings, overlay metrics, tray. Everything
else stays zero, the tier badge reads `tier_telemetry`, and Status prints `telemetry_note`
stating plainly that profiles / fan curves / charge limit are unavailable on this firmware.
`MSIPS_FORCE_FIRMWARE=telemetry` simulates the state on a normal machine for UI work.

**The two surfaces are mutually exclusive in practice.** Tested on the GE78HX (`17S1IMS1`,
where the EC interface works perfectly): `Get-CimInstance root\wmi MSI_CPU` fails with the very
same `NotSupported` / `0x8004100C` that the Delta 15 returns for `MSI_ACPI`, elevated. So MSI
gives different platform generations different WMI surfaces - one board serves the EC method
interface, another serves the sensor data blocks - and neither machine can verify the other's
path. That is why the diagnostic package (§37) also carries `msi-wmi-blocks.txt`
(`EcBlocks.Dump()`): every vendor block with its instances and values, or the exact error
returned. When telemetry mode does not light up on a machine that should have it, that file
separates "the blocks are silent here" from "we are reading them wrong" in one step.

**Deliberately NOT done:** driving `MsIo64.sys` (MSI's port-I/O driver, present on those
machines) or any WinRing0-class driver to reach the EC directly. Those sit on the known
vulnerable-driver lists; "GhostDeck never loads a kernel driver" is the project's core safety
property (§12) and is worth more than the feature.

**How MSI's own software controls such a board.** The reporter installed an older MSI Center
(2.0.62, SDK `3.2025.1107.01`, NBFoundation service `2.0.2511.0402`) on the same Delta 15, where
fan control works, and had its files analysed. Established by that: the older build controls the
hardware through its own service over the named pipe `\\.\pipe\MSI_SERVICE_2`
(`NamedPipeClientLib.dll`, commands `Set_Fan`, `WMI2:GEC_REQ`/`GEC_RST`), and the machine has
two ring-0 direct-access drivers loaded (`KernCoreLib64.sys` as service WINIO, `MsIo64.sys`),
with WinRing0 port/MSR interfaces present inside `Sendevsvc.exe`. The reporter's conclusion, that
the boost bit is written straight to EC ports `0x62`/`0x66` past WMI, rests on strings inside
those binaries plus the driver list rather than on a live call trace, so treat the exact route as
a strong inference; MSI ships the same drivers for firmware flashing and Live Update. It holds
for an independent reason regardless: with no method interface in the firmware, every remaining
route to the EC runs through ring-0. The boost register itself matches upstream msi-ec for this
board (`CONF_G1_2`, `cooler_boost` address `0x98` bit 7), which is also GhostDeck's own value.

Two routes for GhostDeck follow from that stack, both rejected:

- *Speak MSI's named pipe.* Technically driver-free on our side, but it needs MSI Center
  installed and running - which contradicts the project's central promise of working with any
  MSI Center version, including none - and it is an undocumented, version-bound protocol.
  It would also be a fig leaf: a ring-0 driver would still perform the EC write on GhostDeck's
  behalf, so the safety property users actually care about would be gone while the wording
  survived.
- *Load or reuse a direct-I/O driver.* Rejected above.

The route GhostDeck takes on such firmware is neither of these: the data blocks themselves
accept writes, and on a model whose block layout is on record the app reads and switches
profiles through them - see §81. A model without a layout on record stays in the
telemetry-only mode described above.

Since the backup path exists (§81), this mode has grown: on a machine whose blocks show the known layout fingerprint it also reads fan duty and both tachometers, and the report wizard captures the blocks per scenario so the model can be added without a run on that machine. On a model with a layout on record the app leaves this mode altogether and works over the backup path.

## 40. Fan Boost auto-off timer (v1.24.x, discussion #51)

Fan Boost is the control users forget to switch back, so it can now hand itself over to the
profile after a while. `AppSettings.FanBoostSeconds` (0 = never, the default) is set in
Settings → Power from presets 30 s / 1 / 2 / 3 / 5 / 10 / 15 min plus a "Custom…" entry that
asks for any value up to 120 minutes; a custom value keeps its own label in the list so the
current setting is always visible.

`TrayContext.ArmBoostTimer` runs a single WinForms timer that is (re)armed on every ON and
disposed on every OFF, so all entry points are covered by construction: tray menu, hotkey,
Scenarios tile, CLI, and the panic reset. When it elapses it calls
`SetCoolerBoostState(false, auto: true)` - the normal OFF path, which also re-asserts the fan
byte that was active before the boost (see §17.7), so the fans return to the profile or the
running curve rather than to plain auto. `auto` only changes the wording: the OSD and the
change-log entry say the timer elapsed instead of a plain "off".

## 41. Tray-icon mouse actions and the wheel hook (v1.25, roadmap #23)

`NotifyIcon` reports left/middle/right clicks, but Windows never routes `WM_MOUSEWHEEL` to
notification icons, so wheel support needs a low-level mouse hook. `Core/TrayWheel.cs`
installs `WH_MOUSE_LL` **on a dedicated message-loop thread** (never the UI thread: a busy UI
would delay every mouse event in the system, and Windows silently drops hooks that exceed the
low-level-hook timeout). The callback only looks at `WM_MOUSEWHEEL`, matches the cursor
against the icon's screen rectangle and posts the delta to the UI thread; everything else
falls straight through to `CallNextHookEx`.

The icon rectangle comes from `Shell_NotifyIconGetRect`, which needs the icon's message-window
handle + id. WinForms keeps both private, so they are read via reflection (`_id`/`_window` on
.NET Core, `id`/`window` on Framework; note the id field is **uint** on .NET 8 and int on
Framework - the value is converted, not pattern-matched, precisely because a type mismatch
here fails silently); if either the reflection or the hook fails, the wheel feature silently
disables itself and clicks are unaffected. The rect is cached for 1.5 s so a
wheel spin does one shell query, not one per notch. Both the hook coordinates and the shell
rect are physical pixels under PerMonitorV2, so no DPI conversion is involved. The hook only
exists while a wheel mode is selected; "None" removes it entirely.

Left and middle click dispatch through `TrayContext.RunTrayAction` (profiles / Fan Boost /
overlay / show state / panic / open any tab), configured in Settings → System → Tray menu
(`AppSettings.TrayClickLeft/TrayClickMiddle/TrayWheelMode`). Wheel actions with real cost
(profile switch, scene apply) are **coalesced**: each notch moves a previewed target shown on
the OSD, and a 350 ms timer commits it once the wheel rests - a 4-notch spin is one EC write.
The keyboard-backlight wheel mode writes per notch (a single cheap byte).

## 42. Keyboard-backlight level (v1.25, roadmap #26)

msi-ec's per-conf `kbd_bl` blocks document a single-byte brightness register: write
`0x80 | level` (level 0-3 = off/low/mid/high), read the low 2 bits. The address is per family
- `0xF3` on some confs, `0xD3` on others, absent on the rest - so
`Devices.KbdBacklightMap` carries a firmware-prefix → address map generated from msi-ec's
raw source (82 prefixes) plus hardware-verified additions. Boards absent from the map get no
UI at all: that includes the per-key RGB models (SteelSeries-controlled, msi-ec marks their
register unsupported - the GE78HX among them). `158NIMS1` (Bravo 15 C7V, Katana A15 AI B8VG),
which msi-ec lists under two confs with contradicting kbd_bl data (`0xD3` for the Bravo
firmwares, unsupported for the Katana ones), is not in the map: on a `.507` Katana with a
4-zone RGB keyboard, MSI Center's Eco-Silent switches the backlight off and `0xD3` goes
`83` -> `80`, but writing `0x80 | level` to `0xD3` left the backlight unchanged, while MSI
Center and the Fn key still set it (#274, #276). GhostDeck writes only the level, never colours.

Surfaces: a segmented brick on Scenarios (`SegControl`, off/low/mid/high), a `KbdLight`
hotkey that cycles like the Fn key, a `TrayWheelMode.KbdLight` wheel mode, `--kbd` in the
CLI, and a scene field. The level is read back on demand (`Ec.GetKbdBacklight`), so changes
made with the laptop's own Fn key stay in sync with what the app shows.

## 43. Webcam switch and hard block (v1.25, roadmap #27)

msi-ec documents the webcam registers identically on **every** conf: `0x2E` bit 1 is the
switch the Fn camera key flips (bit set = camera present on the USB bus), `0x2F` bit 1 is a
lock above that switch with **inverted** semantics (bit set = switching allowed, bit clear =
camera stays off and both the Fn key and the soft switch are inert). Three boards are
annotated there as lacking the control (`159KIMS1`, `15H5EMS1`, `13P5EMS1`), and on three more their
owners found that the registers do not reach the camera: `15A2EMS1` (#237), `15M1IMS2` (#104) and
`17S1IMS2` (#470); on the last two `0x2F` reads as a block that is on while the camera works. These six are
`Devices.NoWebcamCtrl`, and the app shows neither the switch nor the block on them; everything
else, including boards outside msi-ec, is assumed to have the control.

The soft switch is a Scenarios brick, a hotkey, `--webcam` and a scene field; `Poll` re-reads
the bit every 3 s so Fn-key changes show up. The hard block is deliberately Settings-only
(System → Privacy) with a plain description - it is the "nobody re-enables my camera behind
my back" option. Turning the block on also clears the switch; turning the soft switch ON
while blocked shows a warning toast instead of writing a bit that would do nothing. A panic
reset (hotkey and CLI) lifts the block and re-enables the camera, so one key always returns
the machine to stock - and a full EC reset does the same at the hardware level.

## 44. Scenes (v1.25, roadmap #21)

A scene (`Core/Scene.cs`, `AppSettings.Scenes`) is a named macro over existing controls:
profile, fan-curve preset, refresh rate, overlay, charge limit, keyboard backlight, webcam,
Fan Boost, and since the release after 1.37 CPU turbo boost and the microphone. Every field is nullable - null means "leave as is" - so the editor
(`Forms/SceneEditForm`, a GhostDeck card since v1.37 - RENDERING.md §11) pairs each row with
an on/off switch and only enabled rows are stored.

`TrayContext.ApplyScene` runs the fields in a deliberate order: **profile first** (its recipe
rewrites the fan byte), then the curve (via the same `ApplyPresetFromTray` path the tray
uses, including the leave-Silent-first rule), then Fan Boost, CPU turbo boost, charge limit,
refresh rate, overlay, backlight, webcam, microphone. Sub-steps run with `osd: false` and write their usual per-feature
change-log entries; the scene adds one `ChangeSource.Scene` summary entry and shows a single
OSD toast. Because the profile and curve go through the normal paths, `LastProfile` and the
active-curve snapshot (#49) stay correct for the startup/resume restore for free.
**Every step runs on its own** (`Step` in `ApplyScene`): a step that fails, by throwing or by
leaving `_opError` set (a refused write, a display that will not switch), is recorded by name and
the remaining steps still run, so the scene applies what it can. With failures the toast says
"applied partly, N step(s) failed" in amber, the summary entry lists the failed steps, and the CLI
answers `1|scene applied partly, failed: <step>: <why>; ...` instead of `0|scene applied`. Before,
one throwing step ended the scene and the CLI still reported success.

Entry points: scene cards on the Scenarios tab (click = run, pencil = edit, right-click =
run/edit/reorder/delete), a tray submenu, per-scene global hotkeys stored as
`Hotkeys["Scene:<id>"]` (the id survives renames, so a binding follows its scene; orphaned
entries are pruned in `EnsureDefaults`), a `TrayWheelMode.Scenes` wheel mode, and
`--scene "Name"` over the CLI pipe (scenes orchestrate UI state, so the one-shot mode
declines like `--overlay` does). "Add example scenes" seeds a localized Gaming / Work /
Travel trio plus a "Current setup" scene frozen from the live machine state (profile,
overlay, rate, charge limit, backlight, webcam, active curve preset), including only what
the machine actually supports (rates, backlight).

Scenarios-tab layout: the quick-control bricks are keyed (`fanboost`/`overlay`/`charge`/
`autoswitch`/`refresh`/`kbd`/`webcam`/`panic`), and `AppSettings.ScenHidden` hides any of
them - or the whole Scenes section (`scenes`) - via Settings → General → "Scenarios tab".
The grid switches to three columns when the available width fits three 280 px segments.
The hard camera block confirms inline (an amber warning label + a confirm button that
appears when the toggle is armed) instead of a popup.

**Turbo and microphone fields.** `SceneDef.Turbo` switches CPU turbo boost on both sources of
the active Windows plan through the same calls as the Windows power card and `--turbo`
(`PowerPlan.TurboOn/TurboOff`, §71), so the snapshot of the previous modes is kept and "comes
back: ..." stays truthful. `SetTurboFromScene` skips "on" when both sources already boost:
`TurboOn` would otherwise overwrite a working non-default mode with the snapshot or GhostDeck's
fallback. The editor row appears whenever the plan's boost setting can be read and starts on
"Off", because switching turbo off is the usual reason to put it in a scene ("Work = Silent +
turbo off"). `SceneDef.Mic` sets the default recording device's mute flag through
`SetMicState` (§72); its row appears when Windows has a recording device. Both labels reuse
existing keys (`pw_turbo_label`, `mic_title`). Like every other field they run only on a
machine where scenes run at all (`ApplyScene` declines when the EC is not writable).

## 45. EC live view (v1.25)

`Forms/EcViewForm` (default hotkey Ctrl+Shift+E, key `EcView`; also a button in the Ctrl+Shift+T test dialog): a singleton read-only window
with the full 256-byte EC dump on a 1.5 s timer. Each refresh runs `Ec.DumpAll()` on a worker
task (a dump is 256 WMI reads - never on the UI thread) with a reentrancy latch; the UI diff
against the previous sample highlights changed bytes (amber, fading over three ticks) and
appends `0x<addr>: <old> → <new>` lines to a bounded log. Purpose: an owner can press an Fn
key and read off which register reacted - this is how keyboard-backlight / webcam support on
boards outside msi-ec gets verified without diffing diagnostic zips. Sensor-driven bytes
(temperatures, fan speeds, counters) naturally flicker; the hint text says so.

The hotkey is registered outside the Writable gate (read-only tool) and the viewer opens on
any machine with a readable EC. The hotkey deliberately avoids Ctrl+Shift+T: that combination is the in-window shortcut
for the EC test dialog (§12), and as a global hotkey it would also shadow the browser's
"reopen closed tab". Like every shortcut, it can be rebound or disabled in Settings.

## 46. Keyboard lighting on per-key RGB machines

Moved to its own document: **[`docs/LIGHTING.md`](LIGHTING.md)**. It covers the SteelSeries
lighting controllers found on per-key RGB laptops, the protocol that is confirmed on real
hardware, the measurements proving that the Fn brightness levels are not reachable from the
host, the documented hardware failure that makes blind opcode probing unacceptable, and what
would be safe to build later. The EC-based backlight control that GhostDeck does ship stays
in §42 above.

## 47. Fn / Windows key swap (v1.26)

msi-ec documents a `fn_win_swap` block in 21 confs: one bit that decides which physical
position - Fn or the left Windows key - maps to which. The bit is **4 in every conf**; the
address is `0xBF` (older G1-era families) or `0xE8` (G2), and some families **invert** the
direction. `Devices.FnWinSwapMap` was generated from the msi-ec source the same way as the
keyboard-backlight map (§42): per-conf `ALLOWED_FW` prefixes joined with the conf's
`(address, invert)` pair - 165 prefixes, no cross-conf contradictions. 148 of them are among the
170 prefixes of the model database (20270201); the rest are boards GhostDeck does not list.

Semantics follow msi-ec's `fn_key` sysfs attribute: **fn-left = !(raw bit ^ invert)**.
The UI (Settings → System → Keyboard layout, shown only on mapped boards) is therefore a
two-way position picker ("Fn on the left / right"), not a bare "swap" toggle - a toggle
would need a per-model notion of "default", which the register does not express. Writes are
a read-modify-write of bit 4 (`Ec.SetFnLeft`); the EC persists the setting itself across
reboots, so the app never re-asserts it. The bit is read back after every write, and a controller
that did not take it is reported (`Ec.SetFnLeft` returns false, the CLI ends with code 1).
CLI: `--fnswap left|right`. Only on the method interface: the backup path of §81 has no slot for
these bytes, so the card is not there.

**Boards outside the map** (22 of the 170 prefixes, for example `17S2IMS2`, `1841EMS1` and `2651EMS1`)
have the bit where the rest of their layout has it: `0xE8` with `0xD2` as the mode register, `0xBF` with
`0xF2`. That address is inferred from the layout. On two of the boards captures from different
reports differ in the bit: `17T4EMS1` has `0xE8` = `10` in #148 and `00` in #356, `1833EMS1` has `10`
in #203 and `00` in #180. No owner has tried the swap on any of the 22 yet. What is not on record is which value means "Fn on the left". There the card is one button, *Swap Fn and Windows*, and
names no side (`Devices.FnWinSwapAddrOnly`, `Ec.SwapFnWin`): the bit is flipped, read back, and a
register that did not take it is reported as such. CLI: `--fnswap toggle`, which on a mapped board
picks the other side; `left` / `right` are refused where the sides are unknown. An owner who says
which key is on the left after a swap gives the board its place in the map.

![The two forms of the Keyboard layout card: two sides where they are on record, one swap button elsewhere](images/settings_fn_swap.png)

## 48. Windows-key lock (v1.26)

A software feature, deliberately not EC: no MSI register disables the Windows keys, and the
per-key-RGB keyboard controller is off limits (§46 / LIGHTING.md). Instead
`Core/WinKeyLock.cs` installs a **WH_KEYBOARD_LL** hook that swallows `VK_LWIN`/`VK_RWIN`
(key-down and key-up) while the lock is on.

Rules carried over from the TrayWheel hook (§41): the hook lives on its **own message-loop
thread** (a slow or UI-bound callback gets the hook silently dropped by Windows), and the
hook is only installed while the feature is active. Install/uninstall happen **on the hook
thread** (posted as `WM_APP` thread messages after a `PeekMessage` forces the queue into
existence), so the hook handle is never touched cross-thread. Blocking is total by design -
tracking "bare Win press" vs combos would leak Start-menu opens on release - which means
**Win+L is blocked too** while active; Ctrl+Alt+Del is a Secure Attention Sequence and no
hook can touch it. The description strings say exactly that.

Because it is pure software, the feature ignores the Writable gate everywhere: the hotkey
(`Ctrl+Alt+F8`, shipped disabled), the Scenarios brick, the scene field and `--winlock`
(pipe only - a one-shot process would exit and unhook). **A panic reset always releases the
lock**, before the EC gate, so it works even on unsupported hardware.

## 49. Scene brightness + the v1.26 CLI catch-up

**Brightness**: `Core/Brightness.cs` wraps `root\wmi` `WmiMonitorBrightness` (read) /
`WmiMonitorBrightnessMethods.WmiSetBrightness` (write) - the internal panel only, no DDC/CI
for external monitors. Support is probed once (the classes simply do not exist on desktops /
external-only setups) and gates the scene-editor row. As a scene field it runs after the
refresh-rate step (§44's ordering note: EC steps first, display steps after); as
`--brightness` it works one-shot and on unsupported hardware, because nothing EC is
involved.

**CLI additions** (§27 stays the architecture reference): `--refresh <hz|max>` and
`--brightness` sit before the writable gate on both paths (Windows-level); `--charge`
mirrors the Settings action (persist + `TryApplyChargeLimit`; `off` stops managing without
an EC write, matching the UI semantics); `--fanboost on <seconds>` re-arms the #51 timer
with a per-call value (pipe only - one-shot has no process to fire it); `--diag` never goes
over the pipe - it runs in the calling process so the zip lands in the caller's directory
and works when the app cannot start (`Core/Diagnostics.cs` is the shared collector behind
the Settings button and the CLI). `--status` gained battery / disks / charge-limit /
kbd / webcam / fn-side / win-lock fields and a `telemetry` flag; the one-shot variant now
falls back to the vendor WMI blocks (§39) on monitoring-only boards, matching what the
running instance already reported.

## 50. Scene schedule and battery-level rules (v1.26)

Two automation engines, both deliberately **edge-triggered**: they act on transitions only
(a time window begins, a battery threshold is crossed), never re-assert state continuously -
so a manual change in between is always respected, and none of the three automations
(AC/battery auto-switch, schedule, battery rules) can enter a fight: each fires on its own
event and the last event wins. Both run inside the existing 3-second Poll and both gate
their writes on AutoWritable (the firmware guard blocks automatic writes, §14).

**Schedule** (`Core/Schedule.cs`, `AppSettings.Schedules` + `ScheduleEnabled`): a rule =
weekday mask (bit 0 = Monday), `Start`/`End` "HH:mm" and a scene id. Overnight windows are
legal (`Start > End`); the day is matched against the window's START day, so "Fri
22:00-07:00" is Friday night into Saturday. On overlap the first matching rule in list
order wins. The engine keeps the id of the rule that was active at the last check; when the
active id CHANGES to a non-empty one, that rule's scene is applied (`ChangeSource.Schedule`,
one log line with the window). Startup applies the currently active window (after the
restore logic, which it deliberately outranks); resume waits for the same 6-second
EC-settle timer as the profile/curve restore and runs after them, with Poll's schedule
check suppressed for 8 s so the ordering cannot invert. Rules whose scene was deleted are
pruned in EnsureDefaults, like orphaned scene hotkeys. UI: Settings → Power, rows with an
enable toggle + a summary, edited in `Forms/ScheduleRuleForm` (scene combo, weekday chips,
30-minute time grid); the page rebuilds after a change (the settings-import pattern).

**Battery rules** (`AppSettings.BattLow*/BattHigh*`): two slots - below X % and above Y % -
each with a threshold (5-95, step 5) and an action string, `P:<ProfileId>` or
`S:<sceneId>`. Direction-aware: the low rule fires only on a downward crossing while
discharging, the high rule only on an upward crossing while on AC, each once per crossing;
re-armed when the level moves 3 pp past the threshold again. The first Poll sample is a
baseline only, so a boot at 20 % does not instantly fire the low rule (no crossing was
observed). A broken or orphaned action string falls back to its default profile in
EnsureDefaults.

## 51. HDR as a scene field (v1.26)

`Core/Hdr.cs` wraps the DisplayConfig API: QueryDisplayConfig over the active paths, then
`DISPLAYCONFIG_DEVICE_INFO_GET_ADVANCED_COLOR_INFO` (9) per target for
supported/enabled bits and `..._SET_ADVANCED_COLOR_STATE` (10) to flip - the same switch as
Windows Settings → Display → HDR. Scene semantics are "one machine state": Set flips every
capable path rather than picking monitors. The scene-editor row (label literally "HDR", not
translated - a proper noun like "Hz") only shows when a capable path exists; ApplyScene
changes it after the brightness step and only when the state differs. CLI `--hdr on|off`
works one-shot and on unsupported models (no EC involved). The struct sizes are the
documented 72-byte PATH_INFO / 64-byte MODE_INFO; both buffers are opaque beyond the
target ids we read.

## 52. Touchpad switch (v1.26)

No MSI EC register exists for the touchpad, so this is the Device Manager operation done
programmatically (`Core/Touchpad.cs`): enumerate HID interfaces (SetupDi*), open each with
access 0 and read its top-level collection caps (HidP_GetCaps); the collection with usage
page 0x0D, usage 0x05 IS the "HID-compliant touch pad" node; CM_Disable_DevNode /
CM_Enable_DevNode flip it. Needs admin, which the app always has. The devnode id is
resolved once and cached; a failed status read (driver reinstall) re-resolves. State() maps
DN_STARTED → on and CM_PROB_DISABLED → off.

Safety story (the hint text says all of it): the hotkey (`Ctrl+Alt+F9`, shipped disabled)
works from the keyboard, and a **panic reset re-enables the touchpad** - both before any EC
gate, so the escape hatches exist even on unsupported hardware. The device state persists
across reboots (like Device Manager), which is why panic includes it. Brick, scene field,
hotkey and `--touchpad on|off` (one-shot capable) all funnel through the same setter.

## 53. Segmented-control minimum width and scene-card marquee (v1.26)

Two UI rules from live feedback. (1) **Labels never touch a segment's edges**: SegControl
measures its widest label in the constructor and enforces `MinimumSize = (widest + 16 px) *
segments`. MinimumSize corrects any Size assigned later, and every host (FeatureBrick,
CardSection rows, forms) positions by the real Width, so a grown control stays
right-aligned. The same margin applies to any future pill/segment control. (2) **Scene
cards marquee their summary**: a card only fits one line, so while hovered an overflowing
summary slides through the clip (1.5 px / 30 ms, dwell at both ends, reset on leave); the
armed-delete hint never scrolls. Non-hovered cards keep the ellipsis.

## 54. Signed model database (separately updatable, v1.27)

New models, tier promotions and verified curves used to wait for the next exe. Now they ship
as data: the app fetches a **signed** `data/models.json` from the repo on the daily check
and, when it is valid and NEWER than its compiled tables, uses it from the next start.
A verified report like #57 can reach every user the same day, without a release.

**The source of truth stays `Devices.cs`.** The JSON is a generated wire format, never
hand-edited, so nothing about the existing flow changes (the per-model comment history,
the msi-ec sync tool parsing the C#, the verified-report workflow). `ModelDb.Dump()`
serialises the compiled tables canonically (hidden CLI `--dump-models`); CI regenerates the
dump, byte-compares it against the committed file AND round-trips it through the parser
(`--verify-models`: parse → re-dump → must be byte-identical). Drift between code and file
is therefore impossible to merge.

**Trust chain.** The file is signed ECDSA P-256 / SHA-256 (detached
`data/models.json.sig`, DER, base64). The app embeds only the PUBLIC key
(`ModelDb.PublicKeySpki`, also committed as `tools/model-signing.pub` for the CI check).
The PRIVATE key is generated by `tools/gen-model-key.ps1` OUTSIDE the repo
(`%USERPROFILE%\.ghostdeck\model-signing.key`) and never leaves the maintainer's machine -
GitHub Actions cannot sign, a repo compromise cannot produce an acceptable file. The
signature covers the EXACT file bytes; `data/models.json*` is marked `-text` in
`.gitattributes` because raw.githubusercontent serves the git blob, and any end-of-line
normalisation would break verification for every user.

**Load rules** (`ModelDb.LoadOverride`, applied once at startup by `Program`, before both
the tray app and the CLI): the cached `%AppData%\GhostDeck\models.json` is verified on
EVERY load - not just at download time, because the file sits on disk for months and
anything may touch it. Then `dataVersion` must be strictly greater than
`Devices.DataVersion` (anti-rollback: an attacker replaying an old signed file gains
nothing, and a fresh exe always outranks a stale cache), then the sanity validation runs
(names, prefix shape and uniqueness, all four recipes present, curve-point bounds) - this
data drives EC writes, so "signed but nonsensical" is rejected like a bad signature. Any
failure = silent fallback to the compiled tables plus an errors.log line; a bad download
can never break the app. Every map lookup (`Devices.All`, kbd backlight, webcam,
fn/win swap) transparently prefers the override.

The list of boards with a confirmed graphics mode switch (`maps.gpuSwitch`, §95) travels the
same way, with one difference. A database published before the list existed has no such map,
and the list compiled into the app then stays in force. The parser keeps "no map" apart from
"an empty map", so such a file still round-trips byte for byte, and an empty map is the way to
take every board off the list without a release. Versions from before 1.51 skip the map.

**Updates run on their own cadence** (§59), separate from the release check, and a valid
newer database is applied **while the app runs**. The Settings → System → Updates card shows
the effective dataVersion, whether an override is active, a version waiting for the gate,
and a **Check now** button; the change log gets one line when a database goes live.
`MSIPS_MODELS_JSON=<path>` loads an unsigned local file (explicit testing hook, like
MSIPS_FORCE_FIRMWARE). In a Release build the file has to sit in the application's own folder
(`ModelDb.OverridePathAllowed`): the hook skips the signature and an environment variable is set
per user, so any process of the user could point it at a file of EC recipes that the elevated
relaunch would then load; a file next to the exe has the exe's protection (under Program Files,
only an elevated process can write there). "Next to the exe" is taken literally: the file's
folder has to be the exe's folder itself, not a sub-folder (which may carry looser permissions),
and the file has to be a plain file, not a link or junction (which would carry the folder's name
while its bytes come from elsewhere). The check assumes what the folder's permissions are, it
does not verify them: a program in a user-writable folder is no better protected than the file.
A path elsewhere, a sub-folder or a link is ignored with a line in the log. Debug builds take
any path.

**Release flow for a model change:** edit `Devices.cs`, bump `Devices.DataVersion`
(date-serial), `python tools/model-history.py` (stamps the dates of new prefixes and
promotions, §82), build, `GhostDeck.exe --dump-models data/models.json`,
`pwsh tools/sign-models.ps1`, then `GhostDeck.exe --dump-supported-md
docs/SUPPORTED_MODELS.md`, commit all three files (plus the `.sig`), push - users have it
within a day. The next exe release compiles the same tables in, so the override retires
automatically (equal versions = compiled wins).

**The human-readable mirror is generated by the same executable.** The hidden CLI
`--dump-supported-md <file>` writes the whole of `docs/SUPPORTED_MODELS.md` (intro
counters, tested list, column legend, table) from the compiled tables, using the Models
tab's ordering: tested first, then experimental G2, then G1, alphabetical within each
group. Output is byte-exact (UTF-8 without BOM, LF). CI regenerates the page and fails on
any difference (line endings normalised before the compare), and additionally cross-checks
the README model counters against the generated header - a model promotion can no longer
leave the table or the counters stale, which is exactly how the page used to drift when it
was maintained by hand. `--dump-models` and this page are the only artefacts generated
from the compiled tables; both follow the same rule: never edit by hand.

---

## 55. One shared WMI session (v1.28)

Every EC call opened its own session: a WQL query for `MSI_ACPI` plus a fresh `Package_32`
`ManagementClass`, both thrown away when the call returned. The 3-second poll did that several
times per tick for the life of the process, and so did every scene, hotkey and CLI action.

`Ec` now keeps ONE `(ManagementObject inst, ManagementClass pkg)` pair, built on first use.

The reason it was per-call in the first place is real and had to be preserved: a cached COM
object goes stale whenever WMI recycles its provider host (§32 - that happens during normal
work, not just at shutdown) or the machine resumes from sleep, and a permanently stale session
would silently stop all EC access for the rest of the session. That is why the session is
wrapped rather than merely cached:

```csharp
private static T WithSession<T>(Func<ManagementObject, ManagementClass, T> body)
{
    lock (_wmiLock)
        for (int attempt = 0; ; attempt++)
            try { var (inst, pkg) = SessionLocked(); return body(inst, pkg); }
            catch { DropLocked(); if (attempt >= 1) throw; }
}
```

Three properties follow, and all three are load-bearing:

1. **Any** failure drops the session - there is no error path that can leave a dead session
   cached, so no caller has to remember to call a reset.
2. One rebuild + retry means a provider-host recycle is invisible to the caller: the first
   attempt fails on the stale handle, the second runs on a fresh one. Without it, every
   recycle would cost a lost sample where the old code lost nothing.
3. A second consecutive failure is a real failure and propagates unchanged, so `TryReadHw`,
   `GetCurrent` and `AppLifecycle.Report` behave exactly as before.

`Ec.DropSession()` is public for the one case the wrapper cannot see coming: `PowerModes.Resume`
drops it up front instead of spending the first post-wake read discovering the session died.

**Locking.** `_wmiLock` is a plain `Monitor`, so it is re-entrant. The per-byte primitives take
it, and multi-byte operations take it around the whole sequence: `Apply` (a profile recipe),
`WriteFanCurve`, the read-modify-write pairs (`SetCoolerBoost`, `SetMaskedBit` - Fan Boost,
webcam, fn/win swap) and `ReadHw` (one tick's sample). The long read loops - `DumpAll` (256
bytes), `ReadMany`, `ReadFanCurve` - deliberately do NOT hold it for the whole run: they take it
per byte, so a background dump can never block a UI-thread read for a second or more. Reads do
not change EC state, so interleaving them costs nothing.

A lock is required, not optional: `SampleHw` runs on a thread-pool thread while `Poll` reads on
the UI thread, and a single `ManagementObject` cannot serve both at once.

**`_firmwareCache`** caches whatever a completed `Get_EC` returned, empty string included - that
is a real answer for a board that reports nothing. A call that threw no longer writes the cache,
so a transient failure cannot pin the firmware string to empty for the rest of the session.

---

## 56. Sub-tab strip that shrinks instead of scrolling (v1.28, discussion #9)

Reported: on a smaller screen, moving from Settings → Start to another sub-tab put a horizontal
scrollbar under the whole page.

The strip does not fit at the minimum window size in 7 of the 8 languages. What it is measured
against is `ClientSize.Width - Pad * 2` with `Pad = 28`, so at the 900x620 minimum window
(client 867 after the frame and the vertical scrollbar) the budget is **811 px**, not 867.
`SubTabs.MeasureFull()` for the Settings strip, same fonts and constants, at 96 DPI:

| | en | pl | de | fr | es | zh | pt | ru |
|---|---|---|---|---|---|---|---|---|
| full strip (px) | 842 | 863 | 899 | 925 | 854 | 715 | 834 | 895 |
| over budget | +31 | +52 | +88 | +114 | +43 | fits | +23 | +84 |

Chinese is the only one that fits, its labels being the shortest by a wide margin. English
overflows by the least, 31 px, which is why the report read as language-specific; it is not.

`SubTabs.FitTo(available)` is called with the width the page can give. If `MeasureFull()`
exceeds it, the strip switches to icons only, with two exceptions that keep it usable: the
ACTIVE segment always keeps its label (you can always see where you are), and the segment under
the cursor expands to icon + label in place, collapsing again on leave. Hovering therefore
changes the strip's own width, so `SyncWidth()` re-clamps it to `_avail` - expanding can never
push the scrollbar back.

Tooltips were tried first and rejected: a tooltip is a separate window that appears after a
delay and covers the content, whereas an inline label answers the same question immediately.

## 57. Tray temperature icons (v1.28, discussion #9)

CPU and GPU temperature can be shown in the notification area as two additional `NotifyIcon`s
beside the profile ghost. Two icons, not one, because at 100 % scaling a tray icon is 16x16 px:
that is room for two bold digits, not for two values with labels. Values at 100 °C and above
render as `99+`.

`TrayIconFactory.TextIcon` has 16 px to work with, so all of it has to reach the digits. Three
things decide how large they end up, and the naive version loses on all three:

- **Bitmap size.** Building at 32 px and letting the shell resample down blurs the result. The
  bitmap is created at `GetSystemMetrics(SM_CXSMICON)` instead, which is the size the shell
  actually asks for and follows the DPI (16 px at 100 %, 24 px at 150 %).
- **Text vs glyph outlines.** `DrawString` places the text inside the font's line box, which
  reserves space for ascenders, descenders and leading that digits never occupy, and
  `MeasureString` reports that padded box. Centring on it wastes roughly a third of the height.
  The digits are added to a `GraphicsPath` (`AddString` with `GenericTypographic`) and
  `GetBounds()` returns the ink itself, which can then be fitted to the icon.
- **The dark edge.** The icon has no background of its own and the taskbar is light in one theme
  and dark in the other, so the digits need a dark edge. A halo drawn as 8 offset copies of the
  text costs a full pixel ring at this size; a single `DrawPath` with a `pen` of `S/12` and
  `LineJoin.Round` gives the same legibility and only half of the stroke falls outside the glyph,
  so the fitted box is `S - pen`, not `S - 2*pen`.

Measured ink height of "71": 10 px → 13 px at a 16 px icon, 14 px → 19 px at 24 px.

A third icon, **SSD temperature** (`TempTraySsd`, discussion #150), shows the hottest disk -
the same reading the SSD alert watches (§63) - with the same thresholds and colours: the
70 / 85 °C defaults sit where NVMe drives report their own warning and critical temperatures.
The disk read happens in the background sampler next to the EC read (`Perf.Disks()` caches for
10 s), never on the UI thread. The card says in amber (`temptray_ssd_note`) that this icon is the
hottest drive, which matters on two-drive laptops.

**Source mark.** Three icons with bare digits look alike, so each one carries a mark in its
source's own colour. The style is a choice in the same card (`TempTrayMarkStyle` = `TrayMarker`):
a **bar under the digits** (default), a **dot** in the top-right corner, a **corner** triangle in
the top-left, or **none**. The colours (`TempTrayMarkCpu/Gpu/Ssd`) default to the profile colours
of Silent (blue), Extreme (pink) and Super Battery (green) - none of them a threshold colour - and
are editable as a colour row; "reset" restores style and colours with the rest of the card. The
bar is the default because it costs the digits nothing: two digits are wider than tall, so they
are fitted by width and leave a band above and below; the bar (`max(2, S/7)` px with a 1 px gap)
sits in the lower band and the digits move up into the upper one (`TrayIconFactory.TextBitmap`).
The dot and the corner cover a sliver of a digit at 16 px (render harness `trayvariants`), which
is why they are offered, not chosen.

![The four marker styles, magnified and at real size, on a dark and a light taskbar](images/tray_marker_styles.png)

![Settings → System → Temperature in the tray](images/temperature_tray_settings.png)
 The icon is rebuilt when the text, the digit colour, the mark
colour or the style changes - the cache key carries all four, so a change in Settings shows on the
next update.

All three icons are off by default. Thresholds (default 70 / 85 °C) and the three colours are configurable
in Settings → System, card "Temperature in the tray" (`temptray_grp`), which is a different card
from "Tray menu" (`set_grp_tray`, the mouse actions).

The temperature icons mirror the main icon's mouse behaviour, and the card says so
(`temptray_mirror`): the same shared right-click menu (the strip reference is re-assigned on
every update because `BuildMenu` replaces the strip object on language or menu changes), the
same configurable left/middle-click actions (the icons attach the main `TrayClick` handler),
and the same wheel action - `TrayWheel` watches a set of icons (`SetIcons`), still through ONE
low-level hook whose callback now checks up to three cached icon rectangles instead of one.
The set is refreshed from `UpdateTempTrays`/`SyncTempTrays`; `SetIcons` is a no-op while the
set is unchanged, and entries that stay keep their resolved shell identity and cached rect.
Cost of the mirroring is negligible by construction: clicks and the menu are plain
shell-delivered events, and the hook exists only while a wheel mode is selected - exactly as
before.

`ApplyTempTray` gates on the rendered TEXT, not the raw
temperature, so an unchanged reading does not rebuild the icon; the previous `Icon` is disposed
only AFTER the new one is assigned, because disposing it while the shell still references it
flashes a blank icon.

The card is built behind `D.Status().Known || D.Hw().CpuTemp > 0`, i.e. it shows on any recognised
model and on an unrecognised one that is currently reporting a CPU temperature. The test runs when
the Settings page is built, so on an unrecognised board the sampling has to be live before Settings
is opened for the first time.

Worth repeating wherever this feature is described: Windows files every newly registered
notification icon into the hidden overflow area, so the first thing a user sees after switching it
on is nothing at all until they drag the icons onto the taskbar.

---

## 58. Translation gate in CI (v1.28)

The project rule is that every `Lang.T` key ships in ALL supported languages - 8 at the time
(en/pl/de/fr/es/zh/pt/ru), 15 since v1.34 (plus ja/ko/zh-TW/tr/vi/id/it, see §64) - never an
English-only fallback. That rule used to depend on whoever edited `Core/Lang.cs`
remembering it. `tools/lang-check.py` checks it mechanically and `.github/workflows/ci.yml` runs
it on every push, so a missing translation fails the build instead of shipping.

It enforces two things:

- **One non-empty entry per key per language** (the count is the `LANGS` constant in the script,
  bumped together with `Lang.Codes`). A short array is a missing language, and the app would
  fall back to English for that string.
- **No duplicate keys.** The collection-initializer syntax accepts a repeated key silently: the
  later entry wins and the earlier translations become dead code. That is how `set_check_updates`
  ended up defined twice, which this check found and which the same change removed.

State at the time: 537 keys x 8 languages; v1.34: 612 keys x 15.

`Core/Lang.cs` itself was split in the same change. One initializer holding every entry made a
single enormous method that the JIT had to compile in one piece on first use; the map is now
built by twelve `L00..L11` methods called from `Build()`. Same data, same order, same keys - the
split was verified by dumping the key/value set before and after and comparing.

---

## 59. Model database applied without a restart (v1.29)

### 59.1 Its own cadence

The model database used to ride the 24-hour release check. It no longer does, and the reason is
the endpoint, not the feature: the release check goes to `api.github.com`, which allows
**60 unauthenticated requests per hour per IP address**, while the database is a static file on
`raw.githubusercontent.com`, which carries no rate-limit headers at all and serves 5 KB gzipped
instead of 133 KB. Measured, not assumed.

A conditional request does not change that arithmetic on the API side: a `304 Not Modified`
still increments `X-RateLimit-Used` for unauthenticated callers. That behaviour is
authenticated-only, and the app deliberately ships no token.

So the two are split. `LastUpdateCheckUtc` keeps gating the release check and announcements, and
the database gets `LastModelDbCheckUtc` with a 15-minute debounce. It is fetched:

- at every start,
- when the Models tab is opened (debounced),
- from the **Check now** button in Settings → System → Updates (skips the debounce, and reports
  the outcome in the row: applied / already current / failed / deferred).

Sharing one timestamp had a side effect worth recording: a manual release check wrote
`LastUpdateCheckUtc` and thereby cancelled the next start's database fetch.

Test builds skip the daily release check and the announcements altogether
(`TrayContext.IsTestBuild`: the third version component is 90 or more, the numbering used for
the signed dry-run builds made for one reporter, such as 1.46.97). Without it the test build saw
the current release as newer and offered it, and a reporter who accepted would have replaced the
test with the release in the middle of the test (#48). The signed model database is still
fetched, since it is a separate check and changes no code.

### 59.2 Why a live swap needs a gate at all

Nothing in this app owns "an EC transaction". A profile switch is five or more independent `Ec.*`
calls, a scene a dozen, and each of them re-reads the device profile. Exchanging the tables
between two of those calls writes registers from one generation of the database with values from
another.

The exposure is narrower than it sounds. Across the 145 shipped models, the only fields that ever
differ from the class defaults are `shiftMode` / `fanMode` / `chargeCtrl` (the 35 G1-family
boards), the RPM addresses, tier, credit, the recipes and the fan-curve block, and all 110 curve
specs are byte-identical apart from the single-fan flag. The realistic wrong-write is therefore
one specific correction: moving a firmware prefix between the G1 and G2 register families. That
is rare, and it is exactly the correction a user wants applied promptly rather than next release.

### 59.3 The gate

`TrayContext._ecBusy` counts composed EC operations. `EcScope` (a `using` guard) increments it
around `SetProfile`, `ApplyPresetFromTray`, `ApplyScene`, `SetCoolerBoostState`, `TryRestoreCurve`
and `TryApplyChargeLimit`. All of them run on the UI thread, so the counter needs no interlocking.

`Ec._wmiLock` is deliberately NOT used for this. It is the wrong altitude: `SetProfile` alone
enters and leaves it five times, and it is private to `Ec`.

`TryApplyModelDb` runs on the UI thread and refuses when `_ecBusy > 0` or the fan-curve editor is
hot, parking the database in `_pendingDb`. `DrainPendingDb` retries when the last scope closes and
on every 3-second poll, so a deferral always resolves without user action.

When the swap does happen it re-derives EVERYTHING captured from the tables, not just the profile:
`_device`, `_kbdAddr`, `_webcamSupported`, `_fnSwap`, `_telemetryOnly`, and it clears
`_fanBeforeBoost`, which is a byte sampled from the old fan-mode register and would otherwise be
restored into a possibly different one.

### 59.4 The one case that always defers

**The fan-curve editor with its switch on.** That is not an in-flight operation but a persistent
condition: the page holds its own `FanCurveSpec`, its own four point arrays read from the old
addresses, and a handler that writes on every mouse-up. There is no instant during such a session
at which a swap is coherent, and re-reading under the user's fingers would discard unsaved
dragging. `MainForm.CurveEditorHot` reports it; the swap waits, silently, and lands when the
switch goes off or the page is left.

With the switch off the page is refreshed like any other.

### 59.5 Making it visible

`ThemedPage.OnDeviceDbChanged()` is fanned out by `MainForm` to every page. Without it the feature
would be invisible: `ModelsPage` builds its catalogue in the constructor and is pre-warmed shortly
after launch, so its list predates any download. It rebuilds and re-runs the search filter;
`FanCurvePage` re-points its spec and forces a re-read; `StatusPage` drops the byte matrix and
curve tables; `SettingsPage` rebuilds so the database row and the tier gates follow.

### 59.6 Anti-rollback

`Devices.ApplyOverride` now refuses anything not strictly newer than `EffectiveDataVersion` and
returns a bool. The guard moved there because the database is applied from four places instead of
one, and two of them racing must never walk the tables backwards. `ModelDb.LoadOverride` compares
against `EffectiveDataVersion` too, so repeated calls during one run do not re-offer what is
already live.


---

## 60. Power test and the fourth shift mode (v1.30)

### 60.1 Why a third report wizard

The two existing wizards read. `Report / verify → Profiles` captures the EC once per MSI Center
scenario, `→ Fan curve` locates the curve tables with a tracer curve. Both need MSI Center
installed as the reference, and neither can answer the question the model-support form actually
turns on: **does Silent do anything on this board?** The form asks the owner to judge it, and the
options it offers are "seen in HWiNFO64, or clearly quieter by ear". That is an impression, and
impressions are what several reports have come back with.

On recent machines it is worse than an impression, it is unobtainable. On laptops with a 12th-generation
or newer Intel processor, or an AMD one, MSI Center 2.0.7x shows no Silent scenario in nearly every
report (§11 of the model-report notes; captures with a real Silent there: #82, #171, #343). A reporter
with such a laptop on that version usually cannot produce a capture of the state our Silent recipe
writes, and neither can we ask them to. `2631EMS1` is the
first entry added under exactly those conditions: five dumps, `0xD4` never once reading the Silent
fan value, and no msi-ec entry to fall back on.

`Report / verify → Power test` measures instead. It applies the Silent, Balanced and Extreme
recipes in turn, lets each settle, then runs the same synthetic all-core load for a minute while
sampling once a second: CPU and GPU temperature, both fan duty values, both tachometers, the PDH
clock estimate, GPU load, and the number of load iterations completed in that second. The last 25
samples of each phase are averaged into one comparison table. It needs no MSI Center.

The iteration count is the one figure that is not a sensor. Its absolute value means nothing; the
**ratio between phases** is a direct measure of delivered compute, normalised in the report to
Balanced = 100. A board whose Silent column shows the same clock and the same work as Balanced has
a Silent fan value that does not cap power, whatever the fan noise does, and that is exactly the
tier-promotion question stated as a number.

Package power would be the cleanest signal and is deliberately still absent: reading it needs MSR
access, which means a kernel driver, which is the line this project does not cross (§21). The
clock estimate and the work ratio are the driver-free stand-ins.

### 60.2 The fourth shift value

`0xD2` takes three values across the four profiles (§17.1). Captures from newer boards show a
fourth: `2631EMS1` (Stealth 16 AI+ B3WI) reports `0xC5` where the other three are `0xC1` / `0xC4` /
`0xC2`, and the vendor software presents it as a switch inside its top scenario rather than as a
fifth scenario. The value is not the same everywhere, so it is per-model data, not a constant:

```csharp
public sealed record FourthModeSpec(string Name, byte ShiftValue);
public FourthModeSpec? FourthMode { get; init; }   // on DeviceProfile, null = none known
```

It rides the signed model database like everything else (§59), as an optional `fourthMode` object:

```json
"fourthMode": { "name": "Apex", "shiftValue": "0xC5" }
```

Optional in both directions: a database written before the key existed simply omits it, and a
client that predates it never reads it. `ModelDb.Validate` rejects a fourth value that collides
with any of the three the profiles already write, because that would make `Ec.GetCurrent` report
the wrong profile and let the probe below "test" an ordinary mode.

`Ec.GetCurrent` maps the fourth value to `Extreme`. The value sits on top of the turbo state rather
than beside it, so reporting it as a variant of Extreme is the honest answer, and without the
mapping the comfort branch would claim it and the 3 s poll would log a profile change every time
the vendor software set that mode.

For a long time nothing wrote the fourth value as a feature - it was data plus a probe, waiting for
the probe to answer the questions below. The first board where the answer was a measured performance
gain (#226) turned it into one: the Apex switch, §70.

### 60.3 The probe, and its control pair

Whether a captured value can be **set from outside** the vendor software is not something a capture
can show. Four questions need a sequence, not a photograph: does the register accept the write, does
anything else move with it, does it clear on the way back, and does it change anything measurable.

The run answers them in order. In Extreme, after settling: dump, wait 3 s, dump again. Those two
idle dumps are a **control pair**, and every address that differs between them is drifting on its
own (sensors, tachometers, timers). Only then is the shift register written, and after another 3 s
a third dump is taken. The addresses that differ between the second and third dump, **minus the
drift set**, are what the write actually moved. Without the control pair that list is a dozen
sensor readings and the answer is buried.

The register is read back after the write (accepted or refused) and again after the revert (cleared
or still set). A refused value skips the loaded run: the answer is already in, and a minute of load
would add nothing.

### 60.4 The safety envelope

This is the only place in the app that writes an EC value which is not part of a profile recipe, so
the envelope is stated in the code and on screen rather than assumed:

- **Only the model's own addresses.** The three profile recipes plus the model's shift register, and
  the curve tables, because the restore goes through the normal profile path and that re-applies an
  assigned fan curve. All of them are listed on the page, computed from the model, before consent.
- **Only the database's value.** The fourth value comes from `FourthMode`, never from a constant or
  a scan. A board without one runs the three profiles and stops.
- **Consent is explicit**, an unticked box blocks the start, and the reason for any other refusal
  (no model, experimental writes off, on battery, preview mode) is shown instead of a dead button.
- **Mains only, and it keeps checking.** On battery the firmware caps power by itself and every
  measurement would be meaningless, so `PowerTest.Blocked` refuses before the run, and the sampler
  re-reads the power source every second and stops the run if the charger comes out mid-way. A
  report that says AC means AC for its whole length.
- **Restored three ways.** `PowerTest` re-applies the starting profile's recipe in its own `finally`
  (plus the raw shift byte, when the machine was already sitting in its fourth mode, which is not any
  of the four profiles). The page then calls the normal `SetProfile` path, and finally
  `MainDeps.RestoreActiveCurve`, because a curve applied straight from the editor has no preset name
  and the per-profile preset cannot bring it back. Cancel takes the same path. EC writes are volatile
  in any case, so a restart returns firmware defaults.
- **The write and its revert are one unit.** Cancel is honoured everywhere except between writing the
  fourth value and reverting it: those waits are deliberately not cancellable, so no cancel can leave
  the register holding a value the user did not ask for, and the readbacks either side are not lost.
- **A thermal stop.** Five consecutive samples at 99 °C or above end the run and mark the report
  incomplete, rather than holding the ceiling for another minute.
- **The tray stops writing.** `Poll` returns early while `_ecBusy > 0` (and the Fan Boost auto-off
  timer re-arms instead of firing), so the AC/battery switch, the battery rules and the scene
  schedule cannot land a profile change in the middle of a phase. Without that, the run's own writes
  also came back as `log_external` entries, once per phase.
- **The model database is pinned for the run.** The page holds the same `_ecBusy` gate (§59) through
  `MainDeps.EcSession`, so a newer database cannot swap the register map between the write and the
  restore. It applies as soon as the run ends.
- **Closing the window stops the run**, and app exit stops it and waits up to six seconds for the
  restore, because that restore runs on a background thread the process would otherwise kill.

### 60.6 What the first run on real hardware changed

The reference board (`17S1IMS1`, GE78HX 13V) answered the question the whole feature exists for:
Silent holds **2764 MHz and 69 % of Balanced's delivered work**, against 4145 MHz and 100 %.
`0xD4 = 0x1D` really does cap power there, by about a third. The PDH clock estimate and the work
counter are independent of each other and landed within three points (66.7 % against 69 %), which
is the closest thing to a self-check this measurement has.

That run also exposed three defects the design had not anticipated, all fixed in 1.30.1:

- **The tachometer is a divisor**, so catching the register between updates (raw `2`) yields 239,000
  RPM. This was never specific to the test: `Ec.RpmFrom` feeds Status and the overlay too. Values
  past a physically possible fan speed are now reported as no reading.
- **A discrete GPU powers down under a CPU-only load**, and the controller then reports its whole
  block as zeros. Averaging those in produced a 34 °C GPU. The GPU columns count only the seconds
  it was awake, and the report says how many those were.
- **The sample interval is not a second.** The loop waits a second and *then* reads the controller,
  so a slow read inflated that second's work figure. Each sample now carries its measured gap and
  the work figure is a rate, not a raw delta.

A fourth observation needed no fix, only exposure: this board **cycles between two power states**
under sustained load (about 4950 MHz for twenty seconds, then about 3400 for twenty). A tail window
can land on either side of that, so the table now prints the lowest and highest clock in the window
next to the average.

### 60.7 The measurement has to know when it was cheated

The second run on the same machine, minutes after the first, put Silent at **37** instead of 69
while its clock barely moved. Two measures that had agreed to within three points now disagreed by
half, and the new `ms` column said why: the sampler was held off for up to **53 seconds** at a
stretch, and the first seventeen "seconds" of the Silent phase covered 323 seconds of wall clock.
Something outside the app owned the processor. A virus scanner working through a freshly downloaded
163 MB executable is the obvious candidate, and it keeps working long after the download finishes.

This is the failure mode the whole feature exists to prevent, arriving through the back door: not a
missing number, but a **confident wrong one**. The load threads run at `BelowNormal` precisely so
the window keeps repainting, which means anything at normal priority wins, the work column collapses
and the clock does not, because the clock reports what the processor is doing for *somebody*.

So every sample now records this process's share of the machine, from `TotalProcessorTime` against
elapsed time times the thread count. A steady window averaging below **85 %**, or containing a
sample more than **3 s** from its second, marks the run: `PowerTest.WasBusy` puts it on the page's
results line in amber, and `BuildReport` prints a block above the table telling the reader to
re-run rather than trust it. Near 100 % is what a clean run looks like.

Detection was not enough. Across the first four runs on the reference board, **three were spoiled**,
and the worst of them put Extreme below Balanced, which cannot happen. Detecting that afterwards
still costs the owner five minutes of hot fans and a report they have to throw away. So the run now
**refuses to start on a busy machine**: `GetSystemTimes` sampled over three seconds before a single
byte is written, and above **15 %** already in use the run returns with `PreBusyPct` set, having
written nothing. Three seconds against five minutes. The page treats such a result as "not a
report": no file, no clipboard, no issue button, because nothing was measured.

The warning card also says, in all eight languages, to leave the machine alone while the test runs.
That was the single instruction deciding whether the numbers mean anything, and it was missing.

### 60.8 The test was starving the service it reads through

One run showed sampling gaps of up to **44 seconds** while `own` sat at **95 %**. Those two facts
cannot both mean "something else took the processor", and the correlation across the three phases
settled it: the phase holding 95 % waited 44 s per reading and ran for eleven minutes, the one
holding 93 % waited 34 s, and the one that happened to hold only **89 % never waited at all**. More
of the machine meant longer waits.

Every EC read is a WMI call, and the provider service needs a processor to answer on. Saturating
all of them leaves it nothing, whatever thread priorities say, because the caller is blocked on a
service that cannot be scheduled. Two logical processors are now left out of the load
(`LoadThreadHeadroom`). They cost the same in every phase, so the ratio is untouched, and the
longest wait on the reference board fell from 44 s to under 5 s.

Two consequences followed. The loop counted **samples**, not seconds, so a slow reading stretched
the phase with it: sixty samples at forty seconds each is not a minute. Phases are bounded by the
clock now, and a slow controller costs samples rather than time. And because a phase can therefore
hold anywhere from 13 to 60 samples, `Sample.Sec` carries **elapsed seconds** rather than a sample
number, or the steady window would be cut from the wrong quantity and swallow the ramp.

A slow reading is also no longer reported as "the machine was not idle". It is this test's own
doing, it costs samples and not accuracy, and pointing the reader at imaginary other software was
the opposite of useful.

A shortfall shared equally by every phase cancels out of the ratio the table prints, so the third
condition is the one that actually matters: an **uneven** share bends the comparison itself. Each
phase's share is compared against Balanced's, and past **4 %** of difference the block names the
phase, the two shares and which way that pushes its work column. The run that prompted this held
Silent at 81 % against Balanced's 88 %, which is 8 % low, and its work column read 65 where the
clean run gave 69. The report states the bias rather than correcting for it: a corrected figure
would be one nobody downstream could check.

Two things are recorded rather than refused, because they change what the numbers mean without
making them invalid: **Fan Boost** being on at the start (it flattens every fan and temperature
column) and a **short steady window**. The report prints the Fan Boost state in its header and an
`n` column with the number of seconds actually averaged, so a phase cut short by a cancel, an unplug,
the thermal stop or a refused controller read cannot be read as a steady state. A refused read is
dropped rather than recorded: `Ec.TryReadHw` returns a zeroed snapshot on failure, and averaging that
in would drag every column down and, worse, silently rearm the thermal counter.

`Ec.Apply` is used directly rather than `SetProfile`, deliberately: `SetProfile` also applies the
profile's assigned fan-curve preset, which would overwrite the fan byte and destroy the Silent
comparison the test exists to make.

### 60.9 Loading the graphics chip as well

A processor-only load answers only half the question. On the Stealth 16 AI+ (`2631EMS1`) a clean run
returned Silent 120, Balanced 100, Extreme 120 and the fourth mode 120: the top mode and the mode
above it delivered the same processor work. On a thin chassis a processor-only load never reaches the
ceiling Extreme already grants, so a mode that raises that ceiling further has nothing to show. If the
raised budget is one the two chips share, the only way to see it is to be asking both for work.

So the run loads the discrete graphics chip for its whole duration, started before the first settle so
temperatures stabilise with it already going, and identical in every phase - it has to be, or the
comparison between phases measures the load rather than the profile. `Core/GpuLoad.cs` creates a
Direct3D 11 device on the main card of §73 (the discrete one on a two-card laptop, chosen from the
driver's own integrated / discrete report; most dedicated memory only when that report is
unavailable, because an integrated chip can be given more of it), compiles a small arithmetic compute
shader, and dispatches it into a buffer nothing ever reads. No window, no swap chain, nothing drawn.
Every call goes through raw vtable pointers, so the app takes no dependency on a graphics package for
one file. Failure anywhere leaves `Active` false and the run continues on the processor alone; the
report header states which of the two it had, because a report without that line cannot be compared
with one from a machine where the graphics load never started.

Two properties of this are worth recording, because both are easy to get wrong in a way that still
appears to work.

**The vtable indices include inherited methods.** `ID3D11Device` derives straight from `IUnknown`, so
its own methods start at slot 3. `ID3D11DeviceContext` derives from `ID3D11DeviceChild`, which adds
four methods of its own, so its methods sit four slots further along: `Dispatch` is 41, not 37. An
index that is wrong by a constant offset calls a real function with the wrong arguments, which is an
access violation inside an elevated process, not a returned error code. `tools/` has no generator for
these; they are counted off the published interface definitions.

**Dispatch size is calibrated, and the calibration needs two points.** Submitting work is not free, so
many small dispatches burn a processor core feeding the driver - on the reference board a naive loop
cost **1.7 cores**, which is precisely the kind of self-inflicted competition §60.8 exists to prevent.
Large dispatches cost almost nothing to submit but must still finish well inside the display driver's
watchdog, which resets a device whose work takes seconds. The target is 30 ms, roughly sixty times the
margin that watchdog needs, and the size is calibrated at startup so the same target holds on a weak
integrated chip and a fast discrete one alike. Timing a single small dispatch would not give that:
most of a small dispatch is the fixed cost of submitting it and of noticing the marker come back, and
scaling that fixed cost picks a size several times too small. Two sizes give a slope, and the slope is
the part that depends on how much work was asked for. Three event queries are kept in flight so the
chip never idles while the thread sleeps waiting for the oldest one, since a sleep can overshoot by
more than a whole dispatch. On the reference board this holds the adapter at **100 %** and about
**100 W** while the feeding thread costs **0.02 of one core**.

The thermal ceiling now watches both chips, since the run deliberately heats the graphics side too. A
sensor that is not present reads zero and so never trips it.

### 60.10 The baseline is measured twice, and the load is the same work every second (v1.31)

Two changes with the same purpose: a comparison is only as good as its reference.

**The kernel reseeds every block.** The load is floating-point arithmetic in 50 000-iteration
blocks, and the two accumulators now start every block from the same seeds, so every block is
identical work. When the state carried across blocks instead, the accumulators drifted through a
long fixed cycle (about 9.2 billion iterations per thread between wrap-arounds) and the per-second
throughput swung by up to half of its mean over it. All threads start together, so the swings added
up rather than averaging out, and where the 25-second steady window fell inside that cycle could
move a phase's work figure by several points - a faster phase walks the cycle faster, so the
windows never sampled the same stretch. Measured on an idle machine, the same kernel read up to
9.3 % apart from itself between two window placements before, 4.7 % after.

**BALANCED runs twice, opening and closing the run.** The repeat is a real, fully loaded phase with
every other phase between it and the first, and its work column is normalised to the *first*
Balanced rather than shown raw - so the row prints the drift of the whole run, and the report's
"Baseline check" section says it in words: 100 means the machine finished as fast as it started;
a big gap means heat soak or the running order carried the table, and the run says so itself. The
case that motivated it: a Creator Z17 run (#77) sat at 94-95 °C in all three phases and read
Silent *above* Balanced - order, not profiles. Cost: one more settle + load, about 75 s.

### 60.11 A phase that was not one steady state

The drift figure of §60.10 compares two 25-second windows, and it assumes each window describes a
steady machine. Two runs on a Modern 14 B11MOU (#170, nine days apart) broke that assumption the
same way: about 35 s into the first Balanced phase the processor clock fell from 2.49 to about
2.05 GHz and stayed there, with the CPU temperature falling alongside (70 → 62 °C), so the window
measured the slow stretch; the repeat Balanced at the end ran at full speed throughout, and the
second run added a five-second burst to 4.2 GHz inside its window. The report read 20 % and then
31 % "faster than it started" and pointed the reader at heat soak, which the samples rule out.

The report now looks at the clock across each phase's whole minute (`Shape`): the average of the
seconds between the ramp and the window against the window's own average, and the window's
extremes against its median. A gap of 12 % or more between the two averages is a **step**, and
the second the clock first left the early average's band is reported with it; a second 25 % or
more away from the window's median is a **burst**. Phases with either go into a new "Inside the
phases" section with the two levels (the window level is its median, since the average is what the
burst already moved), and when either Balanced phase is among them the baseline check says that
the drift figure measures that, not the whole run. The report states no cause: a step with the
temperature falling is not throttling, and the test cannot see what else moved. Both #170
reports, replayed through `BuildReport` from their own samples, print the step at second 35 and
the burst at second 41.

### 60.12 The extended run: a Balanced phase on each side of every profile (1.46)

The standard run has a shape some machines cannot be measured with, and a repeat does not help
them: a GS66 Stealth 12UGS (#210) came back unreadable twice, 19 % and then 17 % drift, with the
same picture both times. Four things in the design are what such a machine trips over. Silent runs
first, on a cold heatsink, and every later phase inherits the heat of the ones before it. Balanced
is repeated once, at the end, so the drift figure says that *something* moved but not when: a
slow trend and one jump between two phases print the same number. Sixty seconds is shorter than
some firmware's power windows, so a phase can change state inside its own steady window (the
#210 run stepped from 2990 to 2350 MHz in the 48th second of Balanced, and the window averaged
half of each). And the graphics load is a second variable the test does not control.

The **extended run** (Report tab → Power test → *Run length*) keeps the measurement and changes
the plan around it:

- a **warm-up** first: 120 s of load on Balanced that the report shows but never scores, so the
  first scored phase starts on a machine that is already at its working temperature;
- **Balanced before and after every profile**: Warm-up, Balanced (1), Silent, Balanced (2),
  Extreme, Balanced (3), and on a board with a fourth mode the probe and Balanced (4);
- **90 s per phase** instead of 60 (the steady window stays the last 25 s);
- an optional **processor-only** run (`Options.CpuOnly`): `GpuLoad` is not started, and the report
  header says the graphics chip was left idle by choice rather than because the load failed. It is
  the one way to tell a cap that comes with the graphics load from one that does not.

The scoring follows the plan. In the extended report a profile's `work` column is relative to the
**average of the two Balanced phases around it** (`Reference` in `BuildReportCore`), so a machine
that slowed down smoothly over the run cancels out of the figure; the Balanced phases and the
warm-up are relative to Balanced (1), which shows that trend itself. The "Baseline check" section
lists the Balanced phases (100, 96, 93, ...) and then, for every profile, how far its two
neighbours differ: under 5 % is "readable to within that", 5 % or more is "the machine changed
state while it ran", per profile rather than for the whole run. That is the property the standard
run lacks: a state change between Balanced (2) and (3) spoils the Extreme figure and nothing else.

In code the plan is data: `PowerTest.Plan(dev, options)` returns the `Step[]` (kind, invariant
name, profile) that `Run` executes and the page lists one row per step, including the Balanced
repeats and the restore, so the progress callback's step index is a row index. `Result` carries
the `Options` and the `Steps`, and the report walks them to find a profile's neighbours
(`Neighbours`). A standard run whose drift reaches the 5 % bar gets one more sentence in its
verdict (`pt_res_drift`) and in the Baseline check pointing at the extended run, and the page
pre-selects *Extended* for *Start over*. The run length and the processor-only switch are not
persisted; they are a choice for one run. The preview tool renders the sub-tab with `PTLEN=1` /
`PTCPU=1` and prints synthetic standard, extended and processor-only reports through the real
builder in its `powerreport` mode, which is how the wording above was checked.

![The power test sub-tab with the extended run selected](images/power_test_extended.png)

### 60.13 A report longer than GitHub's form (1.48, #376)

GitHub refuses an issue whose text is longer than 65,536 characters, and the limit covers the
whole issue: the report field and every other field of the form together. The power-test report
grows with the number of phases, and most of it is the per-second samples (one line per second of
every phase, about 7,000 characters for a 90-second phase). Measured on real reports: a standard run
is about 28,000 characters, an extended run about 55,000 to 57,000 (#381, #395), and an extended run
on a board with a fourth mode about 75,000 (#376), because the fourth mode adds its own phase, one
more Balanced phase and four EC dumps. That last report could not be pasted; the owner attached the
saved file instead. Only the boards whose entry records a fourth mode cross the limit, and only in
the extended run: five today (`15M3EMS1`, `15T1EMS1`, `2631EMS1`, `2651EMS1`, `265KIMS1`).

The saved file and the clipboard copy are now two texts. `ReportPage.PreparePowerReport` writes the
full report (`PowerTest.BuildReport`) to the file first, then copies
`PowerTest.BuildFormReport(result, device, full, fileName)`:

- a report of up to `PowerTest.FormBudget` = 60,000 characters is copied unchanged, so the standard
  run and the extended run without a fourth mode are exactly as before; the remaining 5,536
  characters are left to the other fields of the form;
- a longer report leaves out the per-second samples of the warm-up and of every Balanced phase after
  the first. Their figures stay in the steady-state table and the baseline check, the samples of
  Balanced (1), Silent, Extreme and the fourth mode stay, and so do the tables, the probe and the EC
  dumps, character for character. The #376 report shrinks from about 75,000 to about 45,000;
- if that is still too long (no such run exists today), all per-second samples are left out.

A shortened copy says so where the samples begin: which phases are missing and the name of the saved
file that holds them (or that the file could not be written). Each omitted block keeps its
`[phase]` header with `(left out of this copy, see above)` under it, so a reader sees the structure
of the run. The file never carries these lines. On the page a muted note under the saved-file link
(`pt_form_short`) tells the user the copy is shortened and that the file can be attached to the
issue, and the report field of `power-test.yml` says the same. The rule lives in one place, so a
future run with more phases falls under it without another change.

Checked without hardware by `DOC/tools/report-limit-probe` (25 checks on synthetic runs: an
extended run with Apex sized like #376 is shortened to under 60,000 with the head and the dumps
unchanged; the extended run without a fourth mode and the standard run with one are copied byte for
byte; an oversized run drops every block; a Polish culture on the thread changes nothing). The
preview tool shows the finished sub-tab with `PTDONE=1`, and with the note with `PTDONE=2`
(on a fourth-mode board: `HARNESS_FW=2631EMS1.110`).

![A finished extended run whose copy for the form was shortened](images/power_test_shortened_copy.png)

### 60.5 Where it lives

`Core/PowerTest.cs` holds the measurement, the processor load and the report builder, with no UI
references at all; `Core/GpuLoad.cs` holds the graphics load and is the only file in the app that
touches a graphics API; `UI/ReportPage.cs` adds the third sub-tab and the progress rendering. The report
is written in **invariant English** even when the app is localised, because it is read on GitHub
and not by its author. It is copied to the clipboard, saved next to the other two reports, and
opens `power-test.yml` prefilled.

The load threads run at `BelowNormal` priority so the window keeps repainting. That costs the same
in every phase and therefore cancels out of the comparison, which is the only property the ratio
needs.

### 60.6 Platforms the test cannot score: chassis-temperature power management (STAPM)

Two runs on a Stealth A16 AI+ A3XWHG (`15FLIMS1`, Ryzen AI 9 HX 370 "Strix Point", issue #199)
showed the same signature: the run ends much faster than it starts (38%, then 15% on a quiet
machine), the phase measured in the *faster* stretch can still score below an earlier one
(Extreme 19% under Balanced), and the CPU clock swings inside a single phase (3.0-3.5 GHz in
one Balanced minute). The byte writes and readbacks were clean both times - the profiles switch
fine; it is the *comparison* that cannot settle.

The mechanism fits AMD's STAPM (Skin Temperature Aware Power Management): since 2014 the APU's
power budget follows the **chassis** temperature, not just the die, and the OEM can move the
limit across a wide band (28-54 W on this part). Chassis temperature - and the EC's fan ramp
that chases it - changes over *minutes*, slower than the test's one-minute phases, so every
phase inherits the thermal state of the previous one and the budget keeps being re-dealt
mid-run; in the #199 runs the fans only reached full stride (72% duty) in the final phase.
Classified as a working hypothesis for that specific machine, but the mechanism itself is
documented: [AMD's HX 370 page](https://www.amd.com/en/products/processors/laptop/ryzen/ai-300-series/amd-ryzen-ai-9-hx-370.html)
(configurable 28-54 W), [TechPowerUp on STAPM](https://www.techpowerup.com/318566/amd-to-fix-ryzen-8000g-desktop-apu-stapm-feature-via-motherboard-bios-updates),
[RyzenAdj issue #309](https://github.com/FlyGoat/RyzenAdj/issues/309) (these controls on the
HX 365/370). Note the graphics load is not optional (§60.5's `GpuLoad` is always attempted;
"Graphics load: OFF" in a report means it failed to come up), so a CPU-only variant is not
something a reporter can select.

**A second Ryzen AI signature: the clock pinned flat - and transient (issue #228).** A Pulse
A16 AI+ C3HWFKG (`15PKIMS1`, Ryzen AI 7 350) produced the opposite picture: a run that is
internally perfect - 0% drift, clean readbacks in all four phases - and perfectly useless,
because the CPU sat at ~2605 MHz (spread 2604-2607) in *every* phase, at 51 °C with the fans on
the curve's floor, and all four profiles scored an identical 100, while the same machine
boosted past 4 GHz **outside** the test (owner-confirmed). The limiter correlates with the
test's own load, which deliberately runs at below-normal priority (§60.8); the working
hypothesis is Windows parking below-normal background work on the compact Zen 5c cores at
their fixed all-core clock, so no limit a profile raises or lowers is ever reached. A related
machine, the Cyborg A15 AI (`15QLIMS1`, #198), showed the same flat-clock pattern (~2470 MHz in
all phases) but got hot enough for Silent to show on the fan columns, which carried its
promotion.

The decisive difference from STAPM: **the pinned-clock state is transient.** The same owner's
next run, a day later, scored cleanly and fully differentiated - Silent a real cap at 83% of
Balanced's work (55 vs 71 °C, duty 38 vs 54), Extreme a real +23% at 85 °C, 1% drift - and
promoted the model on the numbers alone. What ends the state is not established (the owner had
set Windows to Best performance in between; the first run may also have simply caught the
machine in an efficiency episode).

Operational consequence, refined: a flat run on a Ryzen AI machine (identical work, pinned
clock, cold) is not a verdict on the platform. First have the owner confirm the clock boosts
outside the test, then ask for **one** rerun; only when the flat signature repeats - or the
STAPM drift signature above appears - fall back to the hardware-checks path.

## 61. GPU telemetry without vendor software (v1.31)

Status shows the discrete card's core clock next to that clock's ceiling ("GPU clock:
2280 MHz · 73 %"). The share is the point, not the absolute number: under load, a card sitting
well below its own ceiling is being held there by firmware, and that hold is exactly what a
performance profile moves. It is the same story a wattage would tell, from a source that does not
need anything installed.

`Core/GpuTelemetry.cs` is the only place that reads it, over `D3DKMTQueryAdapterInfo` from
gdi32.dll - the interface Task Manager itself uses. The adapter is the main card of §73, the same
one the GPU load and VRAM readings describe, then two query
codes from the Windows SDK's `d3dkmthk.h` supply the data: `KMTQAITYPE_NODEPERFDATA` (61) for the
engine's clock and ceiling, `KMTQAITYPE_ADAPTERPERFDATA` (62) for temperature. Engine ordinals are
the driver's own numbering, so the node that carries the core clock is found (first one reporting a
ceiling), not assumed.

Three deliberate choices:

- **No watts.** The power field this interface exposes is tenths of a percent of the adapter's own
  limit, not a wattage, and the driver it was measured against returns zero for it. PL1/PL2 are
  worse: they live in an MSR, and `RDMSR` is kernel-mode only - every tool that shows them ships a
  signed kernel driver, which this app deliberately does not.
- **An idle card keeps its tile.** A discrete GPU powers itself down when nothing uses it and stops
  answering; the tile then shows a dash rather than disappearing, because a tile that comes and
  goes reads as the app breaking. The adapter handle is only reopened after ~20 consecutive empty
  samples (a driver restart), and the ceiling is remembered - it is a property of the card.
- **Explained in place.** The ? dot on the tile opens the app's help bubble (RENDERING.md §5) with
  the adapter's name and what the share means; a second text covers the powered-down case.

Readings are cached ~700 ms behind one lock, so the 1 s Status tick and the overlay share one
query. Everything degrades to "tile absent" - no adapter, no gdi32 answer, no clock - and nothing
throws past `Read()`.

---

## 62. The MSI WMI schema layer (discussion #56)

The `MSI_*` classes of §5 do not exist on a generic clean Windows install. Windows publishes
an ACPI-WMI interface as a WMI class only when it has the class **schema** (a compiled MOF),
and on MSI laptops that schema is not carried by the firmware - it is deployed by MSI's own
software. The user-facing summary with sources lives in
[MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md); this section records the engineering facts.

**Mechanism (verified on the GE78HX, 2026-08-11).** `root\wmi:WDMClassesOfDriver` maps
`MSI_ACPI` (and 16 sibling classes, including `Package_32`) to
`C:\WINDOWS\sysWOW64\msiapcfg.dll[MofResource]`, and
`HKLM\SYSTEM\CurrentControlSet\Services\WmiAcpi\MofImagePath` points at the same DLL. That is
Microsoft's documented resource-DLL mechanism for `wmiacpi.sys` ("Publishing a WMI Schema" /
"Setting the MofImagePath Registry Value"; the WMI ACPI WDK sample does exactly this). The
DLL is a 16 kB resource-only file, Authenticode-signed by Micro-Star International. It is
deployed at runtime by the "MSI Foundation Service" (package: MSI NBFoundation Service,
installed together with MSI Center); the service binaries carry verify-and-redeploy logic
(`CheckMSIAPCFG`, `MofImagePath` strings), and no installer database tracks the SysWOW64
copy - neither Windows Installer components nor the package's own Inno uninstall log.

**Firmware does not carry the BMOF.** The DSDT declares the `_WDG` interface (GUID
`ABBC0F6E-8EA1-11D1-00A0-C90629100000`) and implements the AML methods, but the compiled MOF
describing the classes ships only with MSI software (confirmed by the msi-ec project,
discussion #98, and consistent with the Linux `msi-wmi-platform` docs, which had to decode
the schema from the Windows DLL). A byte-scan of the DSDT does find a BMOF signature, but it
belongs to other vendor blocks (DSarDev/TestDev), not `MSI_ACPI` - do not repeat that false
trail.

**Measured boundaries (all on the GE78HX, snapshots archived privately):**

- All three MSI services stopped (`MSI_Center_Service`, `MSI Foundation Service`,
  `Sendevsvc`): `Get_EC` and the full app keep working. The transport is `wmiacpi.sys`, not
  MSI's services.
- MSI Center (Store app), MSI Center SDK and MSI NBFoundation Service fully uninstalled
  (the SDK uninstaller cascades and removes NBFoundation too; zero MSI software left,
  services deregistered): the DLL, the registry value and the registered classes survive,
  and the app works across reboots.
- MSI's own "MSI Center Cleaner Master" (their FAQ-4147 cleanup tool): before/after
  snapshots identical - the schema deployment is untouched.
- Reinstalling MSI Center from the Store restores the packages and services; the newer
  NBFoundation accepted the already-deployed DLL unchanged (same SHA-256).

Conclusion for support and docs: running MSI Center is not a requirement; a description of
the interface in Windows is. A one-time MSI Center installation supplies the vendor's, and on
a Windows that never had it the app can supply its own (§93). Residual risk of the vendor's
schema: with everything MSI uninstalled no guardian service remains, so a future Windows
upgrade or WMI-repository rebuild could orphan it; the same two ways put a description back.

**The mirror case.** #48 (Delta 15 A5EFK) is the opposite failure: the schema is present
(the DLL describes the whole platform on every machine with MSI software), but the firmware
`_WDG` lacks the `MSI_ACPI` GUID, so every call returns `NotSupported`. Schema and firmware
implementation must both be present; either can be missing independently.

**What GhostDeck does not do.** It does not bundle `msiapcfg.dll` and does not write
`MofImagePath`. HandheldCompanion demonstrates that this deploy path works (it ships the DLL
for the MSI Claw), but redistributing an MSI-signed system component has unresolved
licensing, and that registry value belongs to whoever set it (an older vendor package may
have pointed it at a schema of its own). What the app does since 1.51 is describe the
interface itself, under its own class names and with the user's consent: §93.

## 63. SSD temperature alert and charge-limit travel mode

**SSD alert** (Settings → Automation; off by default). The 3-second tray poll asks
`Perf.Disks()` for the hottest drive (the same 10-second-cached path Status and the overlay
already use: `MSFT_StorageReliabilityCounter`, then the temperature IOCTL, then the NVMe
SMART log) and raises the same OSD + card (§78) + change-history alert the CPU/GPU alert uses.
Differences from the CPU/GPU alert, and why:

- **Fixed 30 s dwell instead of a second setting.** Disk heat moves slowly - a single hot
  reading is a burst write, not a condition. The threshold (55-80 °C, default 70) is the
  only knob.
- **Runs outside every EC gate.** The data comes from Windows storage APIs, so the alert
  works on locked Experimental models, telemetry-only boards and unrecognised firmware.
  Same 5-minute cool-down constant as the thermal alert.
- Drives that report no sensor land at `TempC = -1` in `Perf.Disks()` and are skipped.
- **A gap in samples restarts the dwell.** The dwell start is wall-clock, so sleep, the
  toggle going off and on, or drives briefly not reporting would leave a stale timestamp
  and let a single hot blip alert instantly; a >60 s pause between processed samples
  clears it.

**Travel mode** (Settings → Power; `--travel <days|off>`). One-shot override of the charge
limit: `TravelPrevLimit` remembers the current limit, the limit becomes 100 %, and
`TravelUntil` (`MinValue` = off) says when the previous limit returns. The stamp is
`Now + N` full days, not calendar midnights - "1 day" picked at 23:50 must not end ten
minutes later. Design decisions:

- **The revert fires on an edge, it is not a standing rule.** `CheckTravelMode()` in the
  poll acts once when the date passes - and once at startup, before the regular
  charge-limit apply, so a trip that ended while the app was off reverts cleanly - then
  re-applies the previous limit through the same `TryApplyChargeLimit()` gate as every
  other automatic write. The startup revert's message is a GhostDeck card since 1.38 (§78),
  shown with the rest of the start-up state.
- **A one-shot CLI invocation catches the expiry up too**: without the tray app running
  there is no poll, so `RunOneShot` checks `TravelUntil` before executing any command
  (except `--diag`, which keeps its read-only promise). A scheduled-task user who only
  ever runs one-shot commands still gets the revert.
- **Any explicit limit change cancels the pending revert** - the Settings segment, the
  Scenarios brick, a scene RUN BY HAND that carries a charge limit, the CLI. The user took
  over; a revert days later would undo a choice they made deliberately. The cancel is
  logged. Scenes applied AUTOMATICALLY (schedule, battery rules) are the opposite case:
  while travel mode is active they skip their charge-limit field entirely, so a weekday
  schedule cannot silently kill a trip's 100 % on Monday morning.
- **Re-picking a length while active keeps the original `TravelPrevLimit`** - extending a
  trip must not turn "the limit from before the trip" into "100 %".
- **A trip that began during a game** (§92.4) finds the limit of the game's scene. When the game
  ends, `TravelPrevLimit` gets the user's own limit instead. Where GhostDeck did not manage the
  limit, there is no such number, only the threshold the laptop held before the game: it goes to
  `TravelPrevOnLaptop` and is written once when the trip ends (`AppSettings.ChargeOwed`), by the
  app or by a one-shot command. A write that fails is reported and tried again at the next start;
  a limit set in the meantime makes it out of date.
- **A limit the app could only save answers with exit code 1.** `--travel` through the running
  app answers `1|travel mode: 100 % until <date>, but not applied: <reason>` (or `1|travel mode:
  off, but not applied: <reason>`) when `TryApplyChargeLimit` refused the write (backup WMI path,
  automatic writes paused by the firmware guard): the schedule and the preference are saved and
  apply once the gate opens, and the exit code says the limit is not on the hardware yet.
  "Travel mode is not active" and a previous limit of 0 (nothing to write) stay `0|`. In the
  one-shot catch-up a previous limit that could not be written is printed and logged, and the
  command the user asked for still runs (§27).
- **Settings import cancels travel mode.** The imported file's charge limit takes effect,
  and a revert stamped on another machine or battery has no meaning here.
- The UI is a picker + button, not a stateful combo: the state is a date, so a duration
  dropdown cannot represent "active" once a day has passed. While active the row shows an
  end-now button and a note with the return date. The row is a build-time snapshot, so
  `SyncTravelRow()` (OnEnter + LiveRefresh) rebuilds the page when the travel state or the
  limit changed outside it (CLI, scene, the expiry itself).

**Charge limit after resume.** The resume timer (the same 6-second shot that restores the
profile and curve) now re-asserts the charge limit when one is set - hibernation can drop
the EC threshold on some boards, and re-writing the same byte is harmless (§19.7 reasoning).
Ordered before the schedule check, so a scene window entered during sleep still outranks it.

## 64. Seven more languages: ja / ko / zh-TW / tr / vi / id / it (v1.34)

The UI ships in 15 languages from v1.34: the original eight (en/pl/de/fr/es/zh/pt/ru) plus
Japanese, Korean, Traditional Chinese (Taiwan usage), Turkish, Vietnamese, Indonesian and
Italian. Why these seven: East Asia (Japan, Korea, Taiwan - MSI's home market) is where the
brand sells most outside China and had zero coverage; Turkey and Vietnam are large, young MSI
markets that already show up in issue reports; Indonesia is the biggest South-East-Asian market;
Italian rounds out Western Europe. Simplified Chinese was relabelled 中文（简体） so the two
Chinese entries are distinguishable in the picker.

**Mechanics.** `Lang.Codes` / `Lang.Names` gained seven entries at the END - every translation
array is positional, so existing indices 0-7 are load-bearing and never move. `zh-TW` is used
as the code because it is a real .NET culture name: `CultureInfo.GetCultureInfo(Lang.CurrentCode)`
(weekday abbreviations in the schedule editor) works unchanged. `tools/lang-check.py` guards
`LANGS = 15`. Nothing else in the code assumes a language count (`Lang.Codes.Length` everywhere).

**How the strings were produced.** All 612 keys were exported to JSON, translated by language
models in 7 chunks per language with a fixed brief (protected proper names - GhostDeck, MSI Center,
Fan Boost, the four profile names, HWiNFO etc. - stay untranslated; placeholders `{0}`-`{3}`
and `\n` verbatim; target length ≤ ~1.3x English because the UI has fixed-width controls;
one term per concept), then each language went through a separate native-quality review pass
that edited the files in place (40-67 fixes per language: terminology unification, register,
Taiwan vocabulary for zh-TW, `%{0}` ordering for Turkish, over-length labels). The merged
strings were then appended to `Core/Lang.cs` by script (`lang_merge.py`, kept outside the
repo), so formatting and comments of the file survived. Native-speaker corrections are welcome
as pull requests - the strings are plain arrays in `Core/Lang.cs`, position = language index.

**Layout check.** The sub-tab strip (§56) shrinks to icons when captions do not fit, so the
longer languages (tr, vi, id, it) degrade the same way de/fr already do; CJK captions are
shorter than English. Tray tooltips stay under the 127-character NotifyIcon limit in all 15.

## 65. Fan curve page: four views of one curve (v1.34)

The Fan curve tab is four sub-tabs over ONE curve state - the same six temperature nodes and six
speed nodes per fan, the same preset bar, per-profile assignment row and on/off switch. **Chart**
drags the nodes (plus live operating point, audibility zones, intent tiles, comparison layers and a
coupled points table), **Equalizer** gives one fader per node, **Deck** gives rotary dials and a
crossfader between two shapes, and **In action** never edits: it shows the last hour of real
readings over the curve and runs the fan sweep, a real measurement of how the fans answer commands.

The page is documented in full in **[FAN-CURVE.md](FAN-CURVE.md)**: the curve arithmetic and why its
interpolation is a model rather than a measurement, every view, the sweep's safeguards and restore
paths, **how the findings are composed and where their thresholds come from**, the report's
language split, the live feed, and the page's DPI and scrolling rules.

The three points that belong in this document rather than that one:

- **Silent and a curve cannot coexist** - the Silent power cap and the fan mode share `0xD4`
  (§17.5), so applying a curve switches the profile to Balanced explicitly. The sweep does the same
  for the duration of the test and switches back afterwards.
- **The sweep is the only measuring write.** The EC has no "set duty" register, so each step writes
  a FLAT curve into the editor's own tables with Advanced fan mode engaged, holds it 6 s and
  averages the last 3 s. It runs inside `D.EcSession()` and restores the previous tables and mode in
  a `finally` on every exit path. This is the data the fan calibration and wear diagnostics
  (roadmap #97/#98) will build on.
- **Model DB implication: none.** No new per-model fields; the sweep uses the existing curve spec
  and tachometer addresses.

**Findings wording, 2026-11 (discussion #299).** "Rising with every step" now needs every step to
read more than 2 % above the one before; a run with a flat step gets the same "follows its command"
line without that claim. A new neutral line, "no gain above N % (about X rpm)", appears when the top
step adds nothing over the one before it - on the Crosshair A16 HX the curve stops at 100 % (§17.3),
which the sweep now states in so many words. The findings column grows the panel by its measured
height instead of dropping its last lines. Rules and thresholds: FAN-CURVE.md §8.

**A held fan (2026-11, issue #329).** The findings compared the steps with each other only, so a
fan whose controller ignored the command entirely was reported as following it ("rising with every
step", "nothing out of the ordinary") whenever its speed wobbled upwards: a Stealth 18 HX AI A2XW
held 38 % at every step from 30 to 150 % at 62-63 °C. `FanSweep.Findings` now checks each fan first
for a duty readback that stayed within 2 points while the command moved by 30 or more, with the
speed within 5 % over the run; that gives the amber `fc_find_ignored` line instead of the
comparison lines, and the run is no longer called clean. `Result.SingleFan` (stored in
`fan-sweeps.json` as the entry's `SingleFan`) keeps Fan 2 of a single-fan entry out of the check,
since the sweep writes Fan 1's tables only there.

## 66. Text on a scrolling page (v1.34)

`TextRenderer.DrawText` draws every label in this app, and by default it honours **neither**
`Graphics.TranslateTransform` **nor** `Graphics.Clip` - it hands the string to GDI through a raw
HDC. `ThemedPage.ApplyScroll` is a `TranslateTransform`, so on a page that scrolls that way the
cards, curves and dots move while every caption stays where it was, and no clip can stop scrolled
content from painting over the page header.

Two supported ways out, both in use:

- draw labels through **`Ui.DrawText`**, which adds
  `PreserveGraphicsTranslateTransform | PreserveGraphicsClipping` (`Ui.Scrolled`) - required on
  every page that calls `ApplyScroll` (`ReportPage`, `ScenariosPage`);
- or **offset the geometry** instead of the `Graphics`, so painting, child controls and hit tests
  share one coordinate space (`FanCurvePage`'s In-action view).

Pages built entirely from child controls (`SettingsPage`, the inner scroll host of `ModelsPage`)
avoid the question: WinForms moves children itself.

The measurements behind this, the child-coordinate rule that goes with it, and the related trap of
toggling a child's `Visible` from inside `OnPaint` (which schedules the next paint and loops) are in
[RENDERING.md](RENDERING.md) §5.1.

## 67. A board that needed one more byte: `0xD6` on the GE66/GP66 (v1.34.0, issue #52)

Until now every supported board took the same three-register recipe: shift mode, fan mode and the
super-battery flag. The GE66 Raider, GP66 Leopard (`1543EMS1`) is the first exception, and it is
worth writing down because the same shape will repeat on other families.

**The symptom.** The owner's HWiNFO logs showed our Balanced pinned at a **fixed PL1 of 30 W - the
same as Silent** - while MSI Center's Balanced held a **moving 57-71 W**. Both applications write
identical `0xD2` and `0xD4` values, so the profile bytes could not be the difference.

**Finding the candidate.** The owner's per-scenario dump (taken on MSI Center 2.0.48, which still
has Silent) has exactly one configuration byte whose value differs between the vendor's Silent and
its Balanced: `0xD6` = **05 / 03 / 05 / 05** across Silent / Balanced / Extreme / Super Battery.
Everything else that differs is a sensor.

**Confirming it by measurement.** A one-off build writing those values was run by the owner with
Cinebench and HWiNFO logging. The limit stopped being static: PL1 read 90 W at idle and settled at
**55 W** under load (165 of 171 samples), with package power peaking at 85 W and averaging 58 W.
That is the vendor's behaviour, not the Silent-level cap.

**What ships.** `Devices.StdRecipesPlus` adds one extra register to the standard recipe, and the
model entry writes the vendor's own values - **Silent included**. Writing `05` in Silent is what
MSI Center does, so the Silent power cap it produces there is preserved; the app is not inventing a
value, it is replaying one. No schema change was needed: a recipe is already a list of
(address, value) pairs, so the signed model database carried it as data.

**What was deliberately NOT used as evidence.** The owner also ran the built-in Power test on that
build, and its numbers are internally inconsistent - Balanced scored 100 and the Balanced repeat 137
(2863 vs 3858 MHz). The repeat column exists to expose exactly that drift, and it did, so that run
says nothing about which profile is faster. The Cinebench + HWiNFO run is the measurement this
change rests on.

## 68. External changes to the charge limit (v1.35.0)

The poll has adopted externally changed **profiles** since early on (`ChangeSource.ExternalSync`):
if something else moves the shift byte, the app follows rather than fighting. The **charge limit**
never got that treatment, and it showed: installing MSI Center resets the threshold to 100 %, the
battery charges to full, and Status keeps showing the 80 % the user chose, because that tile reads
`AppSettings.ChargeLimit` - our stored value - and `TryApplyChargeLimit()` runs only at start, after
wake, and on an explicit change.

The fix costs one comparison. `Ec.TryReadHw` already reads `ChargeCtrl & 0x7F` in every sample, so
`OnChargeSample` compares it with our setting and, when they differ, **adopts** the EC value: writes
it to settings, refreshes the tray and Status, logs it as an external change, and - unless switched
off in Settings → Automation - shows an OSD toast and a GhostDeck card (§78) naming both limits.

Deliberate choices:

- **Adopt, never re-assert.** Writing our value back would put two applications in a loop over one
  register. The profile sync adopts for the same reason (§ invariants: no automatic write loops).
- **One notice per change**, not per poll: `_chargeReported` remembers the value already announced
  and resets when the EC agrees with us again.
- **Silent while travel mode is active** - that mode owns the limit and has its own revert logic;
  adopting an external value mid-trip would corrupt what it has to restore.
- **Only when we manage the limit at all** (60/80/100). With the limit set to "don't change", the
  register is not ours to comment on.

## 69. Charge limit: any value, not three (v1.35.0)

`Ec.SetChargeLimit` has always written `0x80 | percent` and accepted 10-100 - the restriction to
60 / 80 / 100 was **ours**, copied from the three buttons MSI Center shows, and it was enforced in
eight places: `AppSettings` (validation on load plus the scene field and `TravelPrevLimit`),
`Cli.cs`, three checks in `TrayContext`, `ScenariosPage` and `SettingsPage`.

All of them now go through two helpers on `AppSettings`:

- `ChargeManaged(v)` - `v` is between **20** and 100, i.e. we are managing the threshold at all;
- `ChargeVerified(v)` - `v` is 60, 80 or 100, i.e. a value confirmed on real hardware.

**Why the floor is 20 and not the register's 10.** A limit below 20 % is not battery care, it is a
laptop that barely charges: unplug it and it dies almost immediately. The register would take it;
the UI will not offer it.

**Why the presets stay.** They are one click, they cover almost every use, and they are the only
values anyone has measured. The fourth segment, *Custom*, reveals a slider (20-100, step 5) and
remembers its value in `AppSettings.ChargeCustom`, so moving between 80 % and a custom 73 % is a
click rather than another aim with the mouse. A warning line under the slider states, in the user's
own language, that other values go to the same register in the same way but that nobody has
measured whether every firmware honours them exactly - the honest position, not a scare.

**Scenes.** The scene editor lists the three presets plus, when one is in play, the custom
threshold (from the scene being edited or from the current setting). Without that, saving a scene
would silently round a custom limit down to a preset.

## 70. The Apex switch: the fourth mode becomes a feature (v1.37, issue #226)

Section 60.2 introduced the fourth shift value as data plus a probe, and §60.3's probe existed to
answer whether writing it from outside the vendor software changes anything measurable. On the
first boards it reached, the answer was "only the fans". Issue #226 (Raider 16 Max HX B2WJ,
`2651EMS1`, RTX 5090) delivered the first other answer: with the fourth value written, delivered
work came in at **+34 % over Balanced at the same 98 °C ceiling**, against +16 % for plain
Extreme, with a 0 % baseline drift - the fourth value outruns the turbo one on that board. That
measurement is what unblocks writing it as a feature.

### 70.1 Shape: a modifier on Extreme, not a fifth profile

`Ec.GetCurrent` already maps the fourth value to `Extreme` (§60.2), the vendor software presents
it as a switch inside its top scenario, and the value sits on top of the turbo state rather than
beside it. The feature keeps that shape: a **toggle row on the Extreme tile** (Scenarios), not a
fifth tile. While the toggle is on, the Extreme recipe is rewritten at apply time -
`TrayContext.EffectiveRecipe` substitutes the model's `FourthMode.ShiftValue` for the shift-mode
byte, and only that byte; every other recipe byte and every other profile is untouched. The OSD
and the tile carry an "APEX" badge while it is on, so the state is never silent.

This buys three things a fifth profile would lose: the hotkeys, scenes, CLI, auto-switch rules and
battery rules all keep working unchanged (they say "Extreme" and get Extreme-with-Apex when the
switch is on); the 3 s poll needs no new state (the fourth value already reads back as Extreme);
and a **panic reset needs no new path** - it applies plain Balanced, which never carries the
substitution.

### 70.2 Consent and persistence

The switch is per model, `AppSettings.ApexFw`, a list of firmware prefixes mirroring the
`ExperimentalWriteFw` pattern - a settings file moved to another machine does not silently arm
Apex there. The very first enable anywhere shows a one-time explainer card (`ApexConfirmed`) in
the app's own card style (RENDERING.md §11, scan tag `//APEX`): louder and hotter for certain,
faster only where measured, the Power test measures it as its own step, and the switch stays
until turned off. Enabling or disabling writes a change-history entry, and when Extreme is the
active profile the rewrite is applied immediately rather than on the next switch.

The tile row also carries a help dot whose bubble gives the same explanation outside the consent
moment, because the one-time card is by definition gone when the question comes back a month
later.

### 70.3 Availability

The row appears on every board whose model entry carries a `fourthMode` (six at the time of
writing, via the signed model database - no release needed to add one). It is deliberately **not**
gated on a per-board measured verdict: the write is the same register the vendor software itself
uses for its top scenario, the probe showed refusal is answered by a readback rather than by
harm, and the Power test exists precisely so an owner can measure their own board instead of
trusting a table.

## 71. The Windows power card: turbo boost and the Windows power mode (v1.37, discussion #141)

Two controls that touch no EC register at all: both drive documented user-mode Windows power
APIs (`powrprof.dll`, `Core/PowerPlan.cs`), so the card works even on firmware the EC side does
not support - which is exactly where it was requested (a GF65 whose `MSI_ACPI` interface is
unavailable).

**CPU turbo boost.** The toggle edits the `PERFBOOSTMODE` setting
(`be337238-0d82-4146-a960-4f3749d470c7`, processor subgroup) of the ACTIVE power plan via
`PowerRead/WriteACValueIndex` + `PowerRead/WriteDCValueIndex`, followed by `PowerSetActiveScheme`
(the documented apply step) - only when the written plan is the active one, never to switch
plans. A power-plan write is persistent, unlike the app's volatile EC writes, which drives four
rules: (1) before writing 0/0 the previous AC/DC pair is snapshotted PER PLAN GUID
(`AppSettings.TurboSnapshots`) - restoring plan A's values into plan B would be wrong; (2) a
snapshot is taken only on a non-zero -> 0 transition, so an original can never be overwritten
with zeros; (3) when no snapshot exists (turbo was disabled outside the app), re-enabling uses
the app's own fallback - Aggressive if this Windows enumerates it, else Enabled, else the first
non-zero mode, else nothing is written - and the status line says so in plain words ("comes
back" appears only when a snapshot really exists); (4) AC and DC can genuinely differ, and that
MIXED state is named in the status line rather than shown as a plain ON. Boost mode values and
names are enumerated live (`PowerReadPossibleValue` / `PowerReadPossibleFriendlyName`) - no
hardcoded 0..6, and the names arrive already localized by Windows itself.

**Turbo mode per source and per profile (#117, issue #221, discussion #141).** Two
`ThemedComboBox` lists under the switch hold `PowerPlan.BoostModes()` (the live enumeration) and
write one source each through `PowerPlan.TurboSetModes(settings, ac, dc)` (a negative value =
leave that source). Under each list `PowerPlan.BoostDescription` gives a plain description of the
selected value: 0-4 follow Microsoft's PERFBOOSTMODE table (on ACPI P-state and autonomous CPPC,
Aggressive behaves as Enabled; the Efficient variants as their plain counterparts), and the texts
take the Windows names of modes 1 and 2 as arguments so they match the user's Windows language;
5 and 6 follow Microsoft's ProcessorPerformanceBoostMode reference (5: Windows calculates the extra
performance needed above the guaranteed level and requests that level; 6: Windows always requests the
highest level above guaranteed); the Efficient Enabled text says that the PERFBOOSTMODE table makes it
the same as Enabled, since the name alone suggests otherwise; any other value is "unknown". The main switch
keeps its meaning and its callers (scenes, hotkey, CLI, `ghostdeck://turbo`): off = 0/0 with the
snapshot, on = the snapshot back. The snapshot now follows the lists: while one exists, a pick on a
source updates that side, and `TurboOff` keeps a side that is already 0 from the earlier snapshot,
so "on" returns to what was chosen last. Because a list can replace one non-zero mode with
another, which no snapshot records, a second memory exists: `AppSettings.TurboOriginals`, the pair
a plan had before GhostDeck's FIRST boost write of any kind; it is dropped as soon as the plan is
back to exactly that pair with no snapshot held, and *Restore Windows settings* writes it
(falling back to the snapshot for plans changed only by an older version;
`PowerPlan.RestoreTargets` feeds the restore list). The per-source switches ("Control
separately") are gone: *Disabled* in one list does the same. `AppSettings.TurboMap` holds, per
profile key, `[plugged in, battery]` with -1 = "no change"; only profiles that set something are
stored, so the default is an empty map and nothing happens. `PowerPlan.ApplyProfileTurbo` runs in
`TrayContext.ApplyPowerModeSync` on every profile switch (independent of Auto, which governs the
power mode only), skips a value this Windows does not list (a settings file from another machine)
and writes nothing when the plan already matches; like the mode, it is never enforced in the
background. Imported settings carry `TurboMap` but not `TurboOriginals` (machine state).

**The help card and autonomous mode (#117, second round).** The "?" next to CPU turbo boost
opens `WinPowerHelpForm` (a GhostCardForm with a painted content block, RENDERING.md §11) instead
of a bubble (`HelpDot.OpenCard`): pages behind tabs (switch and lists with the "sure ways to
less power" callout; a table of `BoostModes()` with value, Windows name, `BoostDescription` and
"lowers power?" - 0 yes, 1-6 no, anything else unknown; power mode, Auto and By profile; Restore
and the reveal link with the Microsoft sources named), sized to its tallest page so switching
pages never moves the buttons, and an aux button opening docs/WINDOWS-POWER.md on GitHub.
`PowerPlan.TryReadAutonomous` reads PERFAUTONOMOUS (`8baa4a8a-14c6-4451-8e8b-14bdbd197537`,
processor subgroup) of the active plan, read only, with the same AC/DC value-index calls; when both
sources are 1 the modes page adds the sentence that Windows has autonomous mode on and that
Microsoft then gives modes 1-4 the behaviour of Enabled. Microsoft notes the platform may ignore
the setting, so the text says what Windows has switched on, never what the processor does.
`ReportLine()` adds `autonomous mode AC n, battery n` to both test reports. The details table
shows each value as the Windows name with its number ("Aggressive (2)") in *Now* and *Saved*.

**What a mode really does: groups, icons, short lines (#117, third round).**
`PowerPlan.GroupOf(value, autonomous)` sorts the boost values by Microsoft's tables: 0 = less
power; 1 and 3 = turbo; 2 and 4 = turbo while autonomous mode is on for both sources, otherwise
their own group "max turbo" (Aggressive is described apart only on non-autonomous CPPC); 5 and
6 = asks for more (above the guaranteed level); anything else unknown. `GroupColor` takes theme
tokens (Green, Accent, Amber, Violet, Muted), `GroupLabel` the short name, and
`IconPainter.BoostGroup` draws the icon: a rounded tile in the group colour at low alpha with a
drawn leaf (Segoe MDL2 has none) or an MDL2 glyph (LightningBolt E945, the flame ECAD, Up E74A,
a circled question mark E9CE); on a highlighted list row the symbol is white. The icon appears
in the lists (`ThemedComboBox.ItemIcon`, a new optional delegate for the field and every row,
plus `ItemNote` for the grey group name at the right of an open row; lists that set neither
draw as before, `combotest` 30/30), in the By profile table, on the editor chips and in the help
card's table, whose "lowers power?" column and note gave way to a three-column legend (with
the autonomous sentence under it, or the generic "1-4 are one group" note when it is off).
Under the lists `PowerPlan.ShortDescription` gives one short line per source, one line across
both columns when the two sources hold the same mode. The full `pw_bm_*` descriptions stay in
the help card and the editor. The help card moved its intro into the first page and is 960
logical px wide, so its tallest page fits a 1080p screen at 125 %. The render harness can draw
the "autonomous mode off" look on a machine that has it on (`AUTONOMOUS=0`, through a private
preview field read by `AutonomousOn`, which the app never sets).
Measured against main in the harness (2026-10-20, 134 % DPI): the Power sub-tab builds in the same
time with the same 529 system windows; a card Sync costs about 1 ms on both once the layout pass
remembers its text heights (without that it was 3 ms); a click in the By profile editor repaints once
in about 15 ms against 9 ms on main, because the card is taller and carries more chips.

**No text cut (#117, fourth and fifth rounds, owner test on 1.40.99).** Nothing in
this feature ends in "..." any more. `WinPowerBody` lost its one-line ellipsis format: every label,
table header, details cell and By profile cell wraps through one `Cell` helper and its row grows
(header rows measure their longest caption, `ThH`). `ThemedComboBox` has a new opt-in
`WrapSelected` (off by default, every other list unchanged, `combotest` 30/30): the selected value
wraps and the field grows (`FieldHeightFor(width)`, remembered per text, width and font); the
card's turbo lists use it, and the open list stays one line per row because `DropDownWidth` is
measured to the longest label. `PowerMapForm` wraps its labels, its profile tabs and any chip
wider than the card (a full-width chip that grows), and `WinPowerHelpForm` wraps its tabs.
The UI shows a mode by its Windows name alone (`BoostName`): the card, the lists, By profile, the editor, the restore card and the
change log (`TurboLabels`, "Aggressive / Efficient Enabled"). The number Windows stores appears
only in the *Value* column of the help card's table, with one sentence under it saying what it
is; the CLI and the test reports keep "2 (Aggressive)". Its text is now a step above the Settings cards (14.5 px body, 14 px table, 16.5 px
headings, 14.5 px tabs and buttons through the new `GhostCardForm.ButtonFontPx`), and the icon
legend moved to a page of its own, so the tallest page (the table) still fits a 1080p screen at
125 % (about 890 px). The harness stress set `BOOSTNAMES=long` (very long names, `FAKEMODES` for
modes 6 and 5 as live and saved values) was drawn at 134 % and at 100 % (`DPIUNAWARE=1`) with no cut
and no "...".

**The Windows power mode row.** A FOUR-segment control: the three modes of the Windows power
slider, set directly for both power sources through the official Windows 11 API
(`PowerSetUserConfiguredAC/DCPowerMode`, resolved dynamically; the long-lived but
undocumented `PowerSetActiveOverlayScheme` stays as a fallback for builds without the
export), plus **"Auto: profile"** as the fourth segment, so exactly one segment is ever lit.
Auto fires only inside `SetProfile`, never enforced in the background. The profile → mode
mapping is editable (`PowerMapForm`, a GhostDeck card opened from the pencil hotspot on the
BY PROFILE caption - since #117 a profile picker on top and, for the picked profile, painted chip
rows for the power mode and the turbo mode of each source, "no change" first; the chips wrap
instead of cutting long Windows names; see RENDERING.md §11; the second hotspot restores the
defaults of both maps behind a confirmation card):
`AppSettings.PowerModeMap` stores only the rows that differ from the defaults (Silent and
Super Battery → best power efficiency, Balanced → balanced, Extreme → best performance), and
`PowerPlan.ModeForProfile(settings, id)` is the single resolver for the card and the tray.
Picking one of the three modes by hand switches Auto OFF (the manual choice wins), and a
hand-moved Windows slider stands until the next profile switch. The mode is a request Windows
may temporarily override; the effective state comes from the documented
`PowerRegisterForEffectivePowerModeNotifications` callback and lives in a DIFFERENT value
space (battery saver, better battery, balanced, high/maximum performance, game mode, mixed
reality) - so the card compares coarse GROUPS (efficiency/balanced/performance), never names,
and only a real cross-group mismatch shows the amber "Windows is temporarily applying X" note.

**Restore and the reveal footer.** "Restore Windows settings" EXISTS only while the app
actually holds something to restore, and lists each item as a plain sentence: the turbo
values per plan (the snapshots), the power mode the app found before its FIRST mode write
(`AppSettings.PowerModePrev`, captured by `PowerPlan.RememberModeIfFirst` ahead of both the
Auto and the manual path - without it, Auto left best-efficiency behind after a restore),
and Auto itself. It writes every snapshot back into the plan it came from (without
activating any plan; one `PowerSetActiveScheme` at the end for the plan that was already
active), skips and discards snapshots of deleted plans, keeps the snapshot of any failed
write for a retry, and reports the counts; the confirmation and any attention-worthy result
are GhostCardForm cards, never MessageBox. The reveal action is a footer link, not a button:
it clears the HIDE bit (1) of the setting attributes after storing the full original DWORD
(`PowerRead/WriteSettingAttributes`), and the re-hide writes that exact DWORD back. On a Modern
Standby machine (`GetPwrCapabilities`, `AoAc`) Power Options lists a processor setting only when
it also carries SHOW_AOAC (2): with HIDE cleared and nothing else the value is 0 and the setting
stays invisible, which is also all that `powercfg -attributes ... -ATTRIB_HIDE` does. The reveal
therefore sets SHOW_AOAC there, and the card counts the setting as hidden when HIDE is set or,
on Modern Standby, when SHOW_AOAC is missing (measured on the owner's GE78HX, 2026-10-20:
original 1, after the old reveal 0 and still hidden, 2 shown).

**Card layout (owner-approved 2026-10-04, turbo lists and BY PROFILE added 2026-10-20 for
#117).** A flat card, nothing collapsible, three groups set apart by extra space, each under a
caption with a coloured marker. Group one, CPU TURBO BOOST: the main switch with its help dot;
one status sentence (plain when on, an amber strip when it is off, with or without a snapshot,
or when the two sources differ); a faint sentence on what the switch does; TURBO MODE - the two
lists under a plugged-in / battery header with the description of each pick below it; an open
table "Technical details" - a header row naming the active plan and the two sources, then
*Now* and *Saved* as "name (number)" (Saved amber when a snapshot exists, "none" otherwise). Group two, WINDOWS POWER MODE: the four-segment control; under it the Auto sentence
and, only on a real override, the amber note. Group three, BY PROFILE (violet marker): the
caption with two glyph hotspots on the right (edit, restore defaults), a table of profile
(scenario icon in the profile colour + name), power mode, turbo plugged in and turbo on battery
("no change" faint; long Windows names wrap to a second line, the row grows), and a faint note
on when each column applies. Below
both groups: the restore block (only while something is held) and the footer sentence with
its *Show it there* / *Hide it again* link. Every decision the card asks for is a GhostDeck
card (RENDERING.md §11): restore, reveal, hide, the default mapping, and the mapping editor.

**Outside the card.** The Start tile of the Power group shows the lit mode and a
switched-off turbo (§34.1). `--turbo on|off|status` goes through the same `PowerPlan`
functions, so a CLI change and the card can never disagree (docs/CLI.md). The scene field
*Turbo* (on / off) calls the same `TurboOn` / `TurboOff`. User guide: docs/WINDOWS-POWER.md.

**Rendering: one owner-drawn control.** The card body is `UI/Controls/WinPowerBody.cs`, a
single double-buffered control. Its first builds were composed from ~35 nested AutoSize
containers (FlowLayoutPanel / TableLayoutPanel); each layout pass made them re-measure one
another and repaint one by one, and the Power tab visibly drew itself element by element for
about a second (the powrprof reads were measured at ~5 ms per enumeration and are not the
cause; the boost-mode list is cached anyway). In `WinPowerBody` one `Flow` routine owns the
geometry - it measures when called without a Graphics (and positions the few real children:
the ToggleSwitch, the two turbo-mode lists, the SegControl, the HelpDot) and paints when called with one, so
layout and paint cannot drift apart. Hotspots (mapping edit/reset, restore, the reveal link)
are painted and hit-tested. The host card gives the control its width and reads the height
back (`CardSection.Relayout`, the "wp-wide" rule); a height change caused by STATE (not by
width) raises `ContentHeightChanged`, which runs one page layout.

CLI: `--turbo <on|off|status>`, forwarded to the running instance or executed one-shot; output
stays English like the rest of the CLI.

## 72. Profile order and the microphone switch (v1.37, discussions #101 and #231)

**Profile order.** `Profiles.Order` stays what it always was: the fixed, canonical sequence
(Silent, Balanced, Extreme, Super Battery) used by the model database, the per-profile hotkey
defaults and the tests. What the user sees and cycles through is `Profiles.Shown`, set from
`AppSettings.ProfileOrder` (profile keys; an empty list = the canonical order) by
`Profiles.SetShown` when settings load, on import, and when the editor saves. Anything that
is not all four profiles exactly once falls back to the canonical order, so a hand-edited or
old settings file cannot produce a missing tile. Readers of `Shown`: the Scenarios tiles, the
tray menu, the cycle hotkey, the tray wheel, `--cycle`, the profile lists in Settings (AC /
battery, startup profile, battery rules, colour rows), the scene editor and the EC byte
matrix on Status. The power-mode mapping table keeps its own by-power order - it is a table
of power levels, not a picker.

`Shown` is replaced by a NEW array on every change and never edited in place, so a reader can
tell a change by comparing references. `SettingsPage` notices the replaced reference on its
next sync and runs `SyncProfileOrder`: the four colour rows of the Look card swap places
(`CardSection.OrderRows`) and the profile lists (on AC, on battery, startup profile, battery
rule actions) are re-filled with their selection kept, the array their handlers index being
swapped in the same step (`_orderSync`, handlers muted by `_orderSyncing`). The page is not
rebuilt - a rebuild recreates all of its ~390 windows (RENDERING.md §8.1). The Scenarios page
re-sorts its tiles (`SyncOrder`).

The editor is `ProfileOrderForm`, a GhostDeck editor card (RENDERING.md §11): two presets in
one frame - Standard, and By power (Super Battery up to Extreme) - and one row per profile
with an up and a down arrow. While the rows match neither preset, an amber note under the
presets says that an own order is in use. It opens from the pencil above the tiles and from
the "Profile order" row of the Scenarios card in Settings → General.

**Microphone switch.** `Core/Microphone.cs` drives the mute flag of the default Windows
recording device through the documented Core Audio API (`MMDeviceEnumerator` →
`IAudioEndpointVolume.SetMute` / `GetMute`). No EC and no driver, so it works on any machine;
it is the same flag as the mute box in the Windows sound settings, so every application loses
the microphone at once and the switch shows a mute made anywhere else. Windows keeps two
default recording roles (ordinary apps and calls) that can be different devices; both are
switched, and the state shown is the ordinary one. Surfaces, mirroring the touchpad switch:
a brick on Scenarios (hideable, key `mic`), a card in Settings → System, the hotkey `Mic`
(`Ctrl+Alt+F11`, shipped disabled), `--mic on|off`, the `mic` field of `--status`, an OSD
toast and a change-log line. A panic reset deliberately leaves the microphone alone: turning
a muted microphone back on is not a "safe state". A scene can set the microphone too (§44).

## 73. Per-card GPU readings and the integrated GPU (roadmap #114, discussions #101 and #150)

Windows reports GPU load and memory per adapter: every instance of `\GPU Engine(*)` and
`\GPU Adapter Memory(*)` carries the adapter in its name as `luid_0x<high>_0x<low>`, the same
identifier DXGI returns (checked on a GE78HX against `GetDesc1`). Until this change `Perf.cs`
added all instances up, so "GPU load" and "VRAM" were the sum of every adapter: the integrated
chip, the discrete card and Windows' software renderer (the Basic Render Driver, which also
shows up in the counters, with hundreds of per-process instances). On a two-card laptop whose
discrete card sleeps, the integrated chip's load appeared as "GPU" - measured on the GE78HX:
Intel UHD 7.9 %, RTX 4080 0 %, Status showed about 8 %.

**Which card is which** (`GpuTelemetry.GetRoles`, cached, re-read when a counter instance names
an adapter that was not listed - a driver update or a disabled and re-enabled card changes the
identifiers). Every adapter from DXGI `EnumAdapters1` is kept as "known"; software adapters
(`DXGI_ADAPTER_FLAG_SOFTWARE`, or `SoftwareDevice` in the kernel adapter type) are dropped. A
hardware adapter is integrated when the driver says so through either source:

- DXCore `IsIntegrated` (property 12, Windows 10 2004+), read with `GetAdapterByLuid`. `false`
  is an answer - "not integrated" - not a missing one;
- `D3DKMT_ADAPTERTYPE.HybridIntegrated` (`KMTQAITYPE_ADAPTERTYPE` = 15), which drivers set on
  two-card laptops (its sibling `HybridDiscrete` marks the other card).

On the GE78HX both sources agree: Intel UHD integrated, RTX 4080 discrete, Basic Render Driver
software. The **main card** (what the app calls "GPU": load, VRAM, the clock tile of §61, the
VRAM total) is the first non-integrated hardware adapter ordered by `HybridDiscrete`, then
Windows' own high-performance order (`IDXGIFactory6::EnumAdapterByGpuPreference`, documented as
external, then discrete, then integrated), then dedicated memory. Memory comes last on purpose:
AMD's Variable Graphics Memory presents the integrated chip's carve-out as dedicated memory, and
public `dxdiag` reports show a Radeon 890M with 8, 16 and 32 GB of it - more than the RTX next to
it. On an integrated-only laptop the one card is the main card. The **integrated card** is the
first integrated adapter that is not the main one; with no integrated adapter (one card, a MUX
switched to the discrete card, or a driver that reports neither) nothing new appears.

**Counting load** follows Task Manager: per adapter, the processes on one engine add up, and the
adapter shows its busiest engine (instance key = adapter + `phys_N_eng_M`). Summing every engine
would count a card with two 3D engines twice. A sleeping card has no instances and reads 0 %.
When the roles are unknown, the readings fall back to adding every adapter up, as before, so
nothing regresses where the classification fails.

![Status on a GE78HX: "GPU load" is the sleeping RTX, the iGPU box sits under the CPU-usage ring](images/status_igpu.png)

**What is shown.** Status: an `iGPU: N % · X.X GB` box in the free slot under the CPU-usage ring,
beside "GPU load" (one row down beside the graphics clock when the VRAM total is unknown and VRAM
takes that slot as a box). The shared memory (`Shared Usage`: the integrated chip has no memory
of its own) is shown only when the whole text fits at 10 pt in the box; "iGPU" stays
untranslated like the "CPU:" / "GPU:" boxes. Overlay: `OverlayMetric.IgpuUsage` ("iGPU%",
default off; the check box appears only when an integrated card exists) and
`OverlayMetric.CpuName` (discussion #150: the processor model, e.g. "i9-13980HX", from the
registry `ProcessorNameString` with vendor marks, generation prefixes and the integrated
graphics cut away; "Core" is removed only before i3/i5/i7/i9 and Ultra, because in "Core 7 240H"
it is part of the model).

Not offered: a temperature for the integrated chip (it sits in the processor and shares its
temperature) and its power draw.

## 74. Settings: one card is rebuilt, not the page (v1.38)

`SettingsPage.BuildForm()` recreates every control of the page. It used to run after many
single changes; measured on the owner's machine it blocks the window for 0.33 - 0.42 s
(RENDERING.md §8.1). It now runs only when everything on the page changes: a language change
(from the list on the page or from the tray menu), a settings import, and a model-database
update that changes what the detected machine can do.

Everything else updates what it touches:

| Change | What happens now |
|---|---|
| schedule rule added, edited, removed, moved | the schedule card is rebuilt |
| charge limit enters or leaves Custom; travel mode started or stopped, on the page or from outside (CLI, scene, expiry) | the battery card is rebuilt |
| display-mode switch (dock, second screen) | the display card is rebuilt; the Scenarios-visibility card too when its refresh-rate row has to appear or go |
| temperature-icon defaults | the temperature-icons card is rebuilt |
| custom Fan Boost time | the list is re-filled in place (`Refill`) |
| notification defaults | the three switches and four lists of the card are set in place, their handlers muted by a flag |
| model-database update, same machine capabilities | the version row is re-read (`_syncDbVersion`) |

`RebuildCard(old, build)` is the one mechanism: the builders are local functions of
`BuildForm` (so a card is built by the same code in both cases), the fresh card takes the old
one's slot in its column list, its position in `Controls` and its `TabIndex`, and the old card
is disposed through `BeginInvoke` - the rebuild usually runs inside a click handler of a
control that sits on the old card. Entries of `_orderSync` (§72) carry the card they belong
to and leave with it. `DeviceSig()` lists what `BuildForm` asks the detected device before it
adds a card or a row; `OnDeviceDbChanged` rebuilds the page only when that changed.

A full rebuild releases the cards it replaces (`Dispose` through `BeginInvoke`, for the same
reason as above). Taking them off the page alone left their windows alive: eight rebuilds
added about 185 window objects to the process, measured; now the count stays level.

## 75. Nothing that waits on Windows runs on the window thread (v1.38)

Three waits sat on the window thread, found with step timers in `MainForm.ShowTab`,
`StatusPage` and `FanCurvePage` on the live app:

- **`MainDeps.Status()` started `schtasks.exe`.** The snapshot carries the autostart flag, and
  `Autostart.IsEnabled()` asks the Task Scheduler by running `schtasks /Query` and waiting:
  22-32 ms per call. The tab strip builds a snapshot on every repaint (tier badge), the
  Settings Start header too, and the Fan curve page four times per entry. `Autostart.Known`
  now returns the remembered answer; `IsEnabled()` (at startup) and `Set()` refresh it. A task
  created or deleted outside the app while it runs is seen at the next start.
- **`Perf.Disks()` queried WMI** (`MSFT_PhysicalDisk`, reliability counters): 350-400 ms, cached
  for 10 s, so entering Status after a pause waited for it. The window thread reads
  `Perf.DisksCached()` - the last known list at once, a stale one refreshed on a worker - and
  `BatteryMinutesLeftCached()` likewise. `StatusPage.RefreshAsync` calls `Perf.Warm()` on its
  worker and re-lays the Charts view out when the number of disks changed.
- **The first `Perf.Tick()` opened the PDH query** (215-264 ms) inside the first paint of
  Status. `TrayContext` runs `Perf.Warm()` on a worker at startup.

`Perf.Disks()` and `BatteryMinutesLeft()` keep their blocking form for the callers that are
already off the window thread (the SSD sampler, `--status`).

Measured on the live app, medians of three runs, the switch itself without the repaint:
entering Fan curve 144 -> 26 ms, entering Status 62 -> 23 ms (first entry 273 -> 43 ms),
entering Settings 19 -> 8 ms, Scenarios 22 -> 11 ms.

**The overlay and the tray tooltip (v1.51).** Two readers had kept the blocking form on the
window thread: the overlay's sample, built once a second by a `System.Windows.Forms.Timer`
(`TrayContext.BuildOverlaySample`), read the drive temperatures through `Perf.DiskTemps2()`
(= `Disks()`) and the battery estimate through `BatteryMinutesLeft()`; the tray tooltip
(`UpdateTrayText`, every poll) read the battery estimate the same way. Whenever the disk cache
was older than its 10 s (20 s with nothing on screen) and no worker had refreshed it in the
meantime - the SSD alert and the SSD tray icon do, when they are on - the overlay's tick waited
for the storage query. Measured in the preview tool with an empty cache: `DiskTemps2()` 460-550 ms
before, 2-3 ms after; the background refresh it starts has the list ready about a second later.
`DiskTemps2()` now reads `DisksCached()`, and both callers use `BatteryMinutesLeftCached()`. The
cached readers start their own refresh when stale, so the overlay keeps its values fresh without
depending on the other two features; what it shows is at most one cache period old, as before.

## 76. The fan rings show the curve target, not the fan speed (v1.38)

The two percentage rings on Status (and the history chart "Fan curve target (%)", the overlay item
of the same name and the EC view rows) show the raw EC bytes `0x71` (CPU) and `0x89` (GPU) - the
same bytes msi-ec exposes as `realtime_fan_speed`. Until v1.38 they were labelled "CPU fan" /
"GPU fan", which reads as a speed. They are not one:

- **The byte is a value from the fan-curve speed table.** Across about 400 EC dumps from 70
  power-test reports on 37 boards, `0x71` equals one of the speeds at `0x72`-`0x78` of the same
  dump and `0x89` one of `0x8A`-`0x90` (a single exception, one `1833EMS1` dump).
- **The chosen value follows the current temperature.** Counting the temperature thresholds the
  current reading has passed (`0x68` against `0x6A`-`0x6F`, `0x80` against `0x82`-`0x87`) picks
  the same table slot in 304 of 360 GPU dumps (44 more one slot away) and in 179 of 386 CPU
  dumps (119 more one slot away).
- **The profile caps the real speed on top of it.** In Balanced (`0xD2=C1`, `0xD4=0D`) the CPU
  fan settles at 3553-3581 rpm on nine different boards while the curve target there ranges from
  45 to 85; on the GE76 / GP76 (`17K3EMS1`, #200) the target sits at 84-85 in every profile while
  the fan runs 2802 (Silent), 3581 (Balanced) and 5065 rpm (Extreme). When the target is below
  the cap the fan follows it (`15M1IMS2`: target 48 -> 2840 rpm, target 60 -> 3567 rpm). The caps
  differ between boards (Balanced reaches 4361-4482 rpm on `15M3EMS1`).

YAMDCC's EC research describes `0x71` the same way ("realtime CPU fan speed target") and `0xC1`
as capping the fans at about 3500 rpm; MControlCenter does not show these bytes at all and
reports only the tachometers. The measured speed is the rpm readout under the rings, which
matches HWiNFO64 on every board checked. The rings were therefore relabelled "CPU curve target" /
"GPU curve target", each with a help dot whose bubble says what the number is (with "EC fan
target" as the alternative name) and that the profile can cap the real speed below it. The ring
scale is now MSI's own 0-150 (a full arc at 150, not at 100), a target of 0 - the first curve
point on boards whose table starts at 0 - reads "0 %" instead of a dash, and only values above
150 are treated as a misread. The history chart of the same value follows the same rules: a
0-150 axis with grid lines at 0 / 50 / 100 / 150, 0 plotted as a value, values above 150
dropped. The fan-curve page and the value itself are unchanged.
Two readings outside the table are still unexplained (40 / 126 on a `17L5EMS1` under FurMark,
#76; 1 on a `15PKIMS1`, #228) - they appeared on screenshots, never in a report.

## 77. Taskbar jump list, ghostdeck:// links and the elevation model (v1.38, roadmap #88 and #89)

Two new doors to the CLI of §27, and the change in how the exe gets its administrator rights
that both of them needed.

### 77.1 Why the manifest changed

Up to 1.37 `app.manifest` said `requireAdministrator`. Windows honours that before any code
runs, so every launch of `GhostDeck.exe` went through a UAC prompt - including the short-lived
launch that only hands `--profile Silent` to the running instance over the pipe. A jump-list
entry is launched by Explorer and a `ghostdeck://` link by a browser, both unelevated, so each
click would have meant a prompt. The manifest now says `asInvoker` and `Core/Elevation.cs`
decides per launch:

| Launch | Running instance | What happens |
|---|---|---|
| no arguments (icon, pinned button, double-click) | yes | the show-window event is set and the process ends; no prompt (1.37 prompted here too) |
| no arguments | no | unelevated: the exe relaunches itself with the `runas` verb (one prompt, as before) and ends; elevated (the autostart task, `RL HIGHEST`; the restart after an update, which inherits the token): the tray starts |
| arguments (CLI, jump list, link) | yes | the command goes over the pipe, unelevated; no prompt |
| arguments, a one-shot against the EC | no | unelevated: the same command line is relaunched elevated and waited for, its exit code relayed (the child attaches to the caller's console, as the manifest-elevated process did); elevated: runs straight |
| `--help`, `--dump-models`, `--verify-models`, `--dump-supported-md` | - | never elevate (no EC involved); CI is unchanged |

The running app has exactly the rights it had: nothing about the EC path changed. What changed
is who asks.

Two kernel objects had to open up for this. An object created by an elevated process gets the
elevated token's default permissions, which let the same user's *unelevated* processes read it
but not write to it (the filtered token carries the Administrators group as deny-only). The
pipe `GhostDeck_Cli` is therefore created through `NamedPipeServerStreamAcl` with full control
for the user's own SID, and the event `GhostDeck_ShowMainWindow` through `EventWaitHandleAcl`
the same way; the launcher opens the event with `EventWaitHandleAcl.TryOpenExisting(Modify)`.
Objects created by a process above Medium integrity get no explicit integrity label by default,
so the mandatory-integrity check should not stand in the way; the live test on the owner's
machine is what confirms the whole chain. Consequence worth stating: any program running as the
user, elevated or not, can now hand the pipe a command. The commands are the ones in the tray
menu, none writes a file, and the same user could already run the exe elevated - the pipe adds
no capability, it removes a prompt.

An older build that is still running (the update step) owns an event without that permission:
`TryOpenExisting` then throws `UnauthorizedAccessException`, which the launcher treats as
"running, nothing more to do". The updater restarts the app elevated anyway, so this is a corner.

### 77.2 The jump list

`UI/Taskbar.cs` holds the shell interop (`ICustomDestinationList`, `IObjectCollection`,
`IShellLinkW`, `IPropertyStore`; no library). The list is written for an explicit Application
User Model ID, `Wygodad.GhostDeck`, set on the process (`SetCurrentProcessExplicitAppUserModelID`
before the first window) and on the main window's property store. Three groups: a category with
the profiles in `Profiles.Shown` order (only when writes are allowed), a category with the
scenes, and the task group with Fan Boost on, Fan Boost off and the panic reset. Every entry is a
shell link to this exe with the CLI command line as its arguments and `PKEY_Title` as its label,
so clicking one is `GhostDeck.exe --scene "Gaming"` - which, with the app running, is the
unelevated pipe launch above. The list is rebuilt at the end of `BuildMenu`, so it follows every
menu rebuild (startup, language, scenes, profile order, settings import), and after an icon
rewrite. All groups empty (unsupported hardware, no scenes) deletes the list.

The shell refuses `AppendCategory` for an item the user removed from the list earlier
("Remove from this list"); `Rebuild` then calls `DeleteList` once and writes again, because our
entries are commands, not documents, and have to stay. Everything is best-effort inside `try`:
a shell that refuses leaves the app as it was.

**The pinned icon.** Windows takes a pin's icon from the exe unless the window names another
through `System.AppUserModel.RelaunchIconResource` - and honours that property only on a window
with an explicit ID, which is the second reason for the ID. `Taskbar.WriteIcons` renders the
chosen style (`TrayIconFactory.AppIconBytes`, seven sizes 16-256, PNG entries) to
`%APPDATA%\GhostDeck\taskbar.ico` and one profile-coloured icon per profile
(`taskbar-<profile>.ico`) for the list entries; the window points `RelaunchIconResource` at the
first, with `RelaunchCommand` = the exe and `RelaunchDisplayNameResource` = GhostDeck. The files
are rewritten only when the style or a colour changed (a signature of both), with
`SHChangeNotify(SHCNE_UPDATEITEM)` on each so the shell drops its cached image.

**Pins from before 1.38.** A pin made from the 1.37 window has no ID, so next to a 1.38 window
with an explicit ID it would be a second button. `Taskbar.HealPins` walks
`%APPDATA%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar\*.lnk`, and every
shortcut whose target is this exe and whose ID is not ours gets the ID and the icon file. The
taskbar reads pins at its own start, so the change shows after the next sign-in; a pin made
after the update is right at once.

### 77.3 ghostdeck:// links

`Core/Protocol.cs`. Grammar: `ghostdeck://<command>/<argument>[/<second>]`, mapped onto the CLI
one to one (`ghostdeck://fanboost/on/300` = `--fanboost on 300`); `ghostdeck:` without the
slashes, a trailing slash and a query or fragment are tolerated, parts are URL-decoded, and a
part that is empty, longer than 100 characters or holds a control character refuses the link
(the pipe carries the arguments tab-separated). The allow-list is the state-changing commands;
`--status`, `--help`, `--diag` and the model dumps are not reachable, so a web page cannot make
the exe write a file. `Cli.Parse` recognises a link as the first argument and swaps in the
parsed command line, so both the pipe and the one-shot path see an ordinary command - the
server only looks at the raw line again to turn a refusal (non-zero code) into a GhostDeck
card (`GhostCardForm`, acknowledge-only, the #212 convention - not a Windows notification,
which Focus Assist can swallow), since a link has no console to answer into.

Registration is per user: `HKCU\Software\Classes\ghostdeck` with `URL Protocol`, `DefaultIcon`
and `shell\open\command` = `"<exe>" "%1"`, written at startup when `AppSettings.ProtocolLinks`
holds (default on) and re-pointed when the exe moved (compare-then-write, like
`Autostart.Heal`). The Settings → System toggle removes the key when switched off.

### 77.4 Commands that live in the app, with no app running

Before 1.38 `--scene`, `--overlay`, `--winlock` and the `--fanboost` timer answered "needs the
GhostDeck app running" from the one-shot. A jump list on a pinned icon exists while the app is
not running, so those entries would have been dead there. The one-shot now starts the tray
(`Elevation.StartTray`, elevated already at that point) and polls the pipe for up to 15 s, then
hands the command over; the app stays. The answer is prefixed "GhostDeck started; ".

### 77.5 The pipe client closed its pipe in the wrong order

`Cli.TrySendToRunning` declared the `StreamWriter` before the `StreamReader`, so at scope exit
the reader (disposed first) closed the pipe and the writer's final flush threw inside the
`try`; the catch answered "nobody listening" and the caller fell through to the one-shot. With
the app running, every CLI command was therefore carried out twice - by the app over the pipe
and then by the calling process against the EC (two "CLI" history entries per profile switch,
`--status` printed twice, `--scene` ending in exit code 1 and "needs the app running" although
the scene had been applied). Present since the CLI's first version (1.21). The reader is now
declared first and disposed last. Verified with the render harness (`taskbar` mode), which
drives the private method against an in-process server: `returned False` before the fix,
`returned True` after.

### 77.6 Verification

The harness mode `taskbar` (no administrator): the link grammar on eleven inputs, the five icon
files (7 images each, loadable), one fresh `*.customDestinations-ms` in the shell's folder after
`Rebuild`, the ACL'd event and pipe round trip. The harness mode `jumplist-shot` takes the
documentation picture of the list itself: a window of the harness process under the app's ID,
the list written for it, the taskbar button found through UI Automation, a right-click sent
to it and the screen above it captured. What only a live test shows: the UAC prompt
count per launch kind, the pinned icon's style and the jump list on the pinned button, a
pre-1.38 pin after a sign-in, a link from a browser and from Win+R, the autostart task after a
sign-in, and the one-shot from an unelevated terminal with its output relayed.

## 78. Messages from the tray are GhostDeck cards (v1.38)

Eight messages left the tray as Windows notifications (`NotifyIcon.ShowBalloonTip`): an
available update, an announcement from the repo, the end of travel mode (at start-up and from
the poll), a charge limit changed outside the app, the temperature alert, the SSD alert, Windows
refusing a hotkey and, new in 1.38, a refused ghostdeck:// link. A Windows notification can be
silenced by Focus Assist and looks like someone else's; the #212 convention (RENDERING.md §11)
says user-facing messages are GhostDeck cards. `TrayContext.ShowCard` now shows each as a
`GhostCardForm`: acknowledge-only ("OK") unless the message has somewhere to go, then "Open" /
"Later" - the update card opens the Updates tab with the one-click install (what the tray entry
does; its text no longer says "click to download"), a notice opens its link. These cards are
shown with `Quiet` set, which overrides `ShowWithoutActivation`, so a card that arrives on its
own does not pull the focus out of a game; the OSD toast remains the in-game channel of the
alerts, unchanged. The two messages that answer a user action - a refused link, refused hotkeys
after a settings save - are shown active. `BalloonTipClicked` and the URL it opened went with
the balloons. The harness mode `cards` renders every card with sample texts.

![The eight cards](images/cards.png)

Two refinements from the owner's review. The temperature and the SSD alert each have two
channels with their own switches (`TempAlertOsd` / `TempAlertCard`, `SsdAlertOsd` / `SsdAlertCard`,
all true by default; Settings → Automation, under each alert's threshold): the OSD alone is the
in-game choice, the card alone the desk one. And the update card's accent button is not "Open"
but "Install vX": `MainForm.InstallUpdate` shows the Updates tab and `UpdatesPage.InstallRelease`
takes the tray's find as the page's own and starts the same download the page's Install button
does, progress bar and restart included - one click from the card to the end.

## 79. The crosshair (v1.39, roadmap #118, discussion #247)

A user asked for MSI Center's `Fn+↓` crosshair in GhostDeck. The key combination itself is
out of reach: the Fn key goes from the laptop's controller to MSI's service, which draws the
crosshair, so no third program can take it over (roadmap #106 keeps that question open).
What GhostDeck can do is draw its own crosshair with its own hotkey, the way the gaming
overlay works. This chapter is the record of how.

### 79.1 Shape: a second layered window, not part of the overlay

`Forms/CrosshairForm.cs` is a small per-pixel layered window (`WS_EX_LAYERED` +
`UpdateLayeredWindow`, premultiplied ARGB; RENDERING.md §3) with `WS_EX_NOACTIVATE`,
`WS_EX_TOOLWINDOW`, `WS_EX_TOPMOST` and, permanently, `WS_EX_TRANSPARENT`: it never takes
the focus and every click passes to the game. It is its own window, not a part of the gaming
overlay, because it has to work with the overlay off. It sits at the centre of the full
bounds (not the working area: a borderless game covers the taskbar) of the monitor chosen
for it (§20.7) - shifted by the
style's X / Y offset in logical pixels times the window's DPI scale. In the follow-the-pointer
mode a 16 ms timer reads the cursor and moves the window (an accessibility-style use, like
PowerToys' mouse crosshair). A 2 s timer re-asserts the topmost order quietly, because a game
that comes up after the crosshair can land above it.

![Settings → Gaming → Crosshair: the shape tiles, the preview on a dark and a light half, and the look card](images/settings_crosshair.png)

Nothing is drawn inside the game. There are no DirectX hooks, no injection, no reading of
the game process; in exclusive full-screen mode a window over the screen may stay invisible,
which the Settings card and the FAQ say plainly. Anti-cheat: no documented ban for a plain
window over the screen was found (October 2026); FACEIT's client blocks programs it does not
recognise rather than banning, EA Javelin had false-positive bans around overlay suites in
2026, and game rules can be broader than the technology. The card carries an amber note.

### 79.2 The style and the painter

`Core/Crosshair.cs` holds `CrosshairStyle` - the look as data (kind, colour, size, thickness,
rim, opacity, offset, rotation, softness, click effect, aim-hide, follow) with `Normalize`
clamping every field, `Clone`, `CopyFrom` and `LooksLike` - and `CrosshairPainter`, the one
routine that turns a style into a bitmap:

1. `Geometry` builds the shape as primitives (lines, rings, boxes, filled dots) in logical
   units around the origin, for the eleven built-in kinds. The click effect's progress
   (0..1) feeds in here: *spread* pushes the arms outwards along a sine wave, *pulse* grows
   everything by up to 25 %, *flash* changes nothing in the geometry (it brightens the colour).
2. `Render` draws the primitives twice into a `Format32bppPArgb` bitmap - first a wider pass
   in dark (alpha 220) for the rim, then the colour at the line thickness - rotated about the
   centre with `RotateTransform`. The custom picture is drawn into the size box with its
   proportions kept; a missing file falls back to a plain cross, so the window is never blank.
3. `PostProcess` runs three box-blur passes (radius softness / 1.7, which approximates a
   Gaussian of the softness radius) on the premultiplied pixels - blurring all four channels
   alike is correct in that format - and multiplies every channel by the opacity.

The screen window, the Settings preview, the shape tiles and the PNG export all call
`Render`, so what the preview shows is what the game gets. Sizes are logical pixels scaled by
the window's DPI; the bitmap's extent is odd, so the shape has a true centre pixel.

![The eleven shapes at 140 % on a dark and a light strip](images/crosshair_shapes.png)

![Three looks: the default, a bold rim, a soft rotated cyan one](images/crosshair_looks.png)

![The three click effects, frame by frame](images/crosshair_effects.png)

### 79.3 Mouse hook, only when asked for

The click effect and the aim-hide option need the mouse buttons system-wide. `Core/MouseWatch.cs`
is a low-level mouse hook (`WH_MOUSE_LL`) on its own message-loop thread, the same pattern as
`WinKeyLock` (keyboard) and `TrayWheel` (wheel): the callback only posts the button to the UI
thread and passes every event on untouched. The hook is installed only while the crosshair is
shown *and* one of the two options is on (`CrosshairStyle.NeedsMouseHook`); both options ship
off, and the Settings card says what they do. Aim-hide pushes a fully transparent frame instead
of hiding the window, which is cheaper and safer than Hide / Show churn while the right button
is held.

### 79.4 Presets, share code, export, backup

Presets are `CrosshairStyle` copies with a `Name` in `AppSettings.CrosshairPresets`, with no
limit; `EnsureDefaults` drops nameless or duplicate ones and clamps their fields, and a scene
whose preset was deleted falls back to "on with the current look". The preset the live look
came from is remembered by name (`CrosshairActivePreset`), so an edit does not detach it: the
list keeps its name with a "(modified)" mark, *Save* writes the look back into it, *Save as...*
adds a preset or overwrites the one whose name is typed (the prompt says so), and *Delete* is
two-step (the first click arms the button for three seconds). Loading a preset from the CLI or
a scene sets the active name; a pasted share code clears it. The share code is
`"GDX1." + base64url` of 20 bytes: kind, RGB, size (2), thickness, rim, opacity, offset X and
Y (2 each, biased by 32768), rotation (2), softness, click effect, aim-hide, flags, and a
checksum byte - 32 characters, pasteable in a chat; a later layout gets a new prefix and this
decoder keeps reading the old one. The code carries the look, never the picture; the card says
so when the picture kind is selected. Export: PNG at 100 % scale with everything applied, SVG
for the built-in kinds only (lines, circles and rectangles; the rim as a wider dark stroke
underneath, the softness as `feGaussianBlur`, the rotation as a transform). SVG import is not
offered: .NET has no SVG renderer and GhostDeck stays one exe without libraries.

The custom picture is one file, `%AppData%\GhostDeck\crosshair\custom.png`; an import checks
the limits (512 × 512 px, 1 MB) and re-encodes BMP / JPG as PNG, the next import replaces it.
The settings export carries it as base64 in `CrosshairImageBase64`, a property written only
when not null, so `settings.json` never holds the picture; the import writes it back.

*Tray menu.* With no preset the tray carries one *Crosshair* entry (on/off, a dot for the
state). Once presets exist it becomes a submenu like *Scenes*: the switch on top, a separator,
then one entry per preset with the dot on `CrosshairActivePreset`; a click runs
`LoadCrosshairPreset` and `SetCrosshair(true)`, the same path as `--crosshair preset`. Saving
or deleting a preset in Settings calls `SettingsChanged`, so the menu is rebuilt at once, and
`UpdateCrosshairMenu` moves the dots when the active preset changes elsewhere. Two switches in
Settings → System → *Tray menu* hide the overlay pair and the crosshair entry
(`TrayShowOverlay`, `TrayShowCrosshair`), like the switches for Status or the change log.

![Settings → System → Tray menu with the two new switches](images/tray_menu_settings.png)

### 79.5 Three fixes the owner's test turned up

*Card widths after the scrollbar.* On entering a Settings view tall enough for a vertical
scrollbar, the two card columns were laid out for the client width without the scrollbar and
stayed so until the next card rebuild, which then moved them by half the scrollbar's width.
`ThemedPage.LayoutAndSyncScroll` drops the re-entrant Resize its own pass raises (the v1.34
rule), and that Resize was the one reporting the new client width; the helper now compares
the client width before and after the pass and runs the pass once more when it changed.

*Spread on shapes without arms.* The click effect's spread moved arms apart, so a dot, a
circle, a square or the picture did nothing on a click; those now grow their ring, box or
picture by up to 30 % and come back, with a centre dot staying put.

*Exact slider values.* The offset sliders put a thousand values on about 190 pixels of
track, five units a pixel, so zero could not be hit by dragging. `Slider` takes the mouse
wheel (one step, ten with Ctrl; the event is marked handled so the page does not scroll
underneath), the arrow, Page and Home / End keys after a click, a double-click back to a
`DefaultValue`, and an optional `SnapTo` value reached when the drag lands within half a
percent of the range; the help dot by the first slider says so.

### 79.6 Where it lives

| Piece | Place |
|---|---|
| Style, painter, codec, SVG, picture import | `Core/Crosshair.cs` |
| Mouse hook | `Core/MouseWatch.cs` |
| Window | `Forms/CrosshairForm.cs` |
| Settings → Gaming: the Start view (a tile per feature), the overlay / crosshair switch, the three crosshair cards (crosshair, look, sharing), tiles, preview | `UI/SettingsCrosshair.cs` (partial `SettingsPage`), the switch and the Gaming layout in `SettingsPage` |
| Tray: menu entry, hotkey `Crosshair` (`Ctrl+Alt+F12`, shipped disabled), tray-click action, jump list, scene field, `--crosshair`, status JSON | `TrayContext.cs`, `Core/TrayWheel.cs`, `Core/Cli.cs`, `Core/Protocol.cs` |
| Scenarios tile (`crosshair`, hideable), scene editor row (on / off / on with a preset) | `UI/ScenariosPage.cs`, `Forms/SceneEditForm.cs` |
| Harness: `crosshair` mode (shape sheets at 100 % and 140 %, effect frames, picture, code and SVG round trip, glyph sheet), `GAMINGSUB=1` and `CROSSHAIR=<code>` for the page mode | private render harness |

## 80. MSI True Color profiles (v1.39, roadmap #119, discussions #150 and #204)

### 80.1 What it is and what it is not

MSI True Color is MSI's own display-colour application (made by Portrait Displays): seven
profiles (sRGB, Gamer, Movie, Anti-Blue, Office, AdobeRGB, Display P3) that MSI Center used
to switch together with its scenario. GhostDeck now switches them too: by hand (a card under
Settings → System), from the tray, as a scene field, from `--truecolor` and from
`ghostdeck://truecolor/...`. It does so by **asking the running True Color application**; it
never calculates colours, never writes True Color's files, ICC profiles, calibration data or
registry, and never starts True Color. Discussion #204 (an own calibration / own colour
profiles) remains declined; this is the opposite thing: one message to the vendor's app.

Everything lives in `Core/TrueColor.cs`; every entry goes through `TrueColor.Set`.

![Settings → System → MSI True Color: the confirmed version, the switch with its standing disclaimer, the seven tiles, the recorded profile and GhostDeck's own last request](images/settings_truecolor.png)

### 80.2 The protocol

True Color keeps a resident hidden window (class `MSITrueColorClass`, title `MSI True Color`)
for its whole lifetime, with or without the main window open. Its helper talks to it with
registered window messages. The one that applies a profile:

```text
hwnd = FindWindowW("MSITrueColorClass", "MSI True Color")
msg  = RegisterWindowMessageW("SetChromaTuneColorSpace")      // a per-session id, never a constant
SendMessageTimeout(hwnd, msg, wParam = profile id, lParam = 0,
                   SMTO_BLOCK | SMTO_ABORTIFHUNG, 1500 ms)
```

True Color applies the profile (the screen changes) and records it as two `REG_DWORD`
values under `HKCU\Software\Portrait Displays\MSI True Color`: `CurrentColorSpace` and
`UserMode`. GhostDeck polls those two for up to 3 s (every 50 ms) and counts the request as
done when both equal the requested id; measured on the test machine they do so after about
60 ms. The message's return value is 0 on success as well, so it carries no information.

The profile ids True Color records: `0` sRGB, `2` Gamer, `3` Movie, `4` Anti-Blue,
`5` Office, `6` AdobeRGB, `9` Display P3. Ids 1, 7 and 8 exist in True Color's pages
(Customize, Power Savings, DCI-P3) but were not mapped as switchable profiles and are not
accepted. The names are True Color's own and stay untranslated in every UI language.

The matching `GetChromaTuneColorSpace` message answers 0 whatever the profile, so there is
no native readback. The registry record is the only one, and it is **what True Color
recorded**, not what the panel shows: it follows a switch made in True Color's window and
Fn+A too, and it can be stale when True Color is not running. The UI says so: *Recorded in
True Color: Office* and, separately, *Last set by GhostDeck: Movie, 17.10.2026 19:59*
(`AppSettings.TrueColorLast`, GhostDeck's own memory). The word "current" is not used.

Writing the two registry values directly changes the numbers and nothing on the screen;
True Color's HTML pages reach the same function through `window.external.jsSetColorSpace`,
which needs a page to exist (the main window or the three-second Fn+A panel), and starting
`MsiTrueColor.exe` shows its window for at least a frame. Those are the reasons the
message, and only the message, is used.

### 80.3 Detection and the version gate

`TrueColor.Detect` (cheap: the install lookup is cached for ten seconds, the window and the
registry are read live):

1. the install folder from the Uninstall hive (`DisplayName` containing "True Color",
   `InstallLocation`), else `Program Files\Portrait Displays\MSI True Color`; `MsiTrueColor.exe`
   must exist there, its `FileVersion` is the version;
2. the resident window, accepted only when its owning process runs from that exe
   (`GetWindowThreadProcessId` + `QueryFullProcessImageName`; the limited query right works
   from GhostDeck's elevated process to True Color's user-level one). A window of that class
   from any other process is "not running";
3. the recorded profile (null when the two values disagree or the key is missing).

The protocol is undocumented and confirmed on one machine (MSI Raider GE78HX 13VH, built-in
display, True Color 5.1.24.0, Windows 11 Home 26H2 build 26300.9711, 17 October 2026: all
seven profiles, confirmation within 60 ms each, no window appeared, back to the start
profile). Switching is therefore allowed only when the installed version is in
`TrueColor.ConfirmedVersions` (one line per version) **or** equals
`AppSettings.TrueColorUserVerified`, a version the owner confirmed with the card's own test
on that machine: one request for another profile, five seconds, one request back, and a card
asking whether the colours visibly changed and came back. A *yes* stores the version; the
value is not exported with the settings (another laptop has another True Color). Detection,
the status and `--truecolor status` work on any version; nothing is ever sent to an
unconfirmed one outside that test. The exe's SHA-256 goes into the diagnostic zip for triage
and gates nothing.

![An unconfirmed version: the status line in amber, the switch off, the tiles greyed and the test button](images/settings_truecolor_unconfirmed.png)

![The question after the test; "Yes" records the version as verified on this machine](images/truecolor_verify.png)

### 80.4 Threads, gates and reporting

`TrueColor.Set` is synchronous and may wait up to 4.5 s, so it never runs on the window
thread: the Settings card, the tray and a scene hand it to a worker
(`TrayContext.ApplyTrueColor`), the in-app CLI runs it on the pipe thread
(`StartCliServer` takes `--truecolor` before the UI post), the one-shot CLI runs it in the
calling process without elevation (a window message needs no administrator and no EC). One
request at a time (a monitor with a five-second wait, then `Busy`). A scene with the field
set fires the request after its other steps and does not wait; the result arrives in the
change history on its own (`True Color: Movie`, `(already recorded)`, `failed` with the
reason, `skipped` when the switch is off). A card appears only for a manual action; an
automatic scene never shows one. Errors land in `errors.log` through `AppLifecycle.Report`.
The one-time consent card (`TrueColorConfirmed`) follows the Apex pattern; the switch
(`TrueColorEnabled`) is off by default and the tray submenu exists only while it is on and
the version is confirmed.

A profile True Color records on its own (its window, Fn+A, AppSync) reaches the card and the
tray dots at once: a background thread sleeps on `RegNotifyChangeKeyValue` for True Color's
key (`TrueColor.StartWatch`, event-driven, nothing polled) and raises `TrueColor.Changed` on
the window thread after each change. The thread exists only when True Color is installed.

### 80.5 Known limits

- One machine, one version. Other True Color versions: the owner's test (80.3) or a
  confirmed report; a new confirmed version is one line in `ConfirmedVersions`.
- The message carries no monitor parameter. External monitors and HDR were not tested;
  the request goes to True Color and acts on whatever True Color itself acts on.
- True Color's own automatic profile switching (AppSync per application) is left alone:
  one request per action, no background re-assertion, no tug of war.
- True Color must be running. GhostDeck does not start it (its window would show); the
  card says so and a scene skips the field with a history line.
- The same profile again: when the record already shows the requested id nothing is sent
  (`already recorded`).

### 80.6 Where it lives

| Piece | Place |
|---|---|
| Profiles, detection, version gate, the message, the registry readback, the diagnostic line | `Core/TrueColor.cs` |
| Settings → System card (status, switch + consent, disclaimer, tiles, state lines, the owner's test) | `UI/SettingsTrueColor.cs` (partial `SettingsPage`) |
| Worker, history, cards, tray submenu, scene step, in-app CLI | `TrayContext.cs` |
| Scene field (`SceneDef.TrueColor`), editor row, chip | `Core/Scene.cs`, `Forms/SceneEditForm.cs` |
| `--truecolor`, status JSON field `trueColor`, the one-shot path, link allow-list | `Core/Cli.cs`, `Core/Protocol.cs` |
| Settings (`TrueColorEnabled`, `TrueColorConfirmed`, `TrueColorUserVerified`, `TrueColorLast`) | `Core/AppSettings.cs` |
| Harness: `TRUECOLOR=<none|old|notrunning|ready|verified>` for the page mode, `tccards` | private render harness |

## 81. The backup WMI path: data blocks when the method interface is refused (issues #48, #117, #230)

A plain-language guide for owners, with the same material condensed and three diagrams (both WMI paths, the decision at start, the path test), is [BACKUP-PATH.md](BACKUP-PATH.md).

**When it applies.** Some MSI firmware answers `0x8004100C` ("not supported") to every call on the `MSI_ACPI` method interface (§39). The same firmware still serves MSI's data blocks, and on a model whose block layout is on record GhostDeck works through them instead: it reads the active profile, temperatures, fan duty and fan speed, and - once the path test below has passed on that machine - switches profiles. Nothing else changes for the user: tiles, hotkeys, tray, scenes and the CLI drive the same recipes. Two machines carry a layout today, both from the Dragon Center era: the Delta 15 A5EFK (`15CKEMS1`) and the GF65 Thin 10UE (`16W2EMS1`). The path uses the Windows ACPI-WMI mapper only; no driver is involved (§12).

**The blocks.** Each block is a class in `root\wmi` served as instances `ACPI\PNP0C14\0_N`; the value sits in a property named after the class. The layout below comes from GhostDeck's own diagnostic packages of both machines (attached to #48 and #117) and is identical on the two: the same instance count in every block (`MSI_CPU` 19, `MSI_VGA` 18, `MSI_System` 21, `MSI_AP` 8) and the same slots.

| Slot | Meaning | Delta 15 | GF65 |
|---|---|---|---|
| `MSI_System[7]` | shift mode | `0xC4` | `0xC4` |
| `MSI_System[9]` | fan mode | `0x8D` | `0x0D` |
| `MSI_CPU[1]`, `MSI_VGA[1]` | temperature, °C | 58, 53 | 49, 0 (GPU asleep) |
| `MSI_CPU[2]`, `MSI_VGA[2]` | fan duty | 60, 0 | 43, 0 |
| `MSI_CPU[3]` | critical-temperature limit, never written | 120 | 100 |
| `MSI_CPU[4]`, `[5..10]` | curve: 0-degree anchor, six thresholds | 0, 55 60 70 78 85 90 | 0, 55 64 73 76 82 88 |
| `MSI_CPU[11..17]` | curve: seven speeds | 0 45 60 81 96 113 80 | 38 43 48 54 60 70 85 |
| `MSI_AP[3]:[2]`, `MSI_AP[5]:[4]` | CPU / GPU tachometer: a byte pair with the high byte in the higher instance, the vendor's own read (§16); RPM = 480000 / pair, 0 = stopped | 0:132, 0:0 | 0:207, 0:0 |

The curve table has the shape of the §17.3 tables: an anchor, six thresholds and seven speeds. `MSI_VGA` holds the GPU fan's table at the same indices.

**Addressing.** A slot is addressed as class[index], per model (`DeviceProfile.BlockPath`, `BlockPathSpec`). That index is what the firmware's own read and write routines take, and it does not follow EC addresses in order: on the Delta 15, whose firmware table the owner decoded, `MSI_CPU[3]` is EC `0x70` while `MSI_CPU[5..10]` are `0x6A..0x6F`, and `MSI_AP[2]` is `0xCD`. EC addresses therefore play no part on this path. The rest of the app keeps naming "this model's shift register" by the address in its entry; `Ec` turns exactly those named registers (shift mode, fan mode, temperatures, duty) into slots, and any other address is refused with `EcPathException`. That is why the charge limit, Fan Boost, keyboard backlight, the webcam switch, the Fn/Win swap, the full EC dump of the report wizard and the power test are unavailable here.

**Identification.** The EC version comes from the `MSI_Software` block (`EcBlocks.ReadEcVersion`): 34 slots, one character each, slots 6-33 in the layout newer boards keep at EC `0xA0` (`17G1EMS1.102` `01252019` `09:14:25` on a GS75 Stealth 8SE, the one machine measured so far; 55 ms). The firmware flags the block "expensive", so Windows calls its enable routine before the read; the other blocks on that machine carry the same flag. A version is used only when it starts with the board code from the BIOS, and it picks the EC line when exactly one line on record matches; otherwise the rules below decide, so a machine already on this path keeps its model. It is kept in `Ec.BackupEcVersion` for reports and issue forms and does NOT enter the firmware string: that string is the key of the passed path test and of the firmware guard. Without a version the model is named from the SMBIOS BIOS version. MSI BIOS versions read `E` + four-character board code + three letters, usually a platform letter + `MS` (`E16W2IMS.105`, `E15CKAMS.10C`), on some units another pair (`E16V3INV.102` on a GS66 Stealth 10UH with EC `16V3ENV1`, #415; accepted from the version after 1.48.0, before that such a unit showed as unsupported); the EC line of the same board starts with the same four characters (`16W2EMS1`, `15CKEMS1`). `Ec.TryBackupPath` requires three things: the board code maps to exactly one EC prefix in the database (a board with two EC lines, such as `16W1EMS1` / `16W1EMS2`, is told apart by the SMBIOS model name through `Devices.PickByProductName`: the entry must list that exact variant and every other word of the name, otherwise the board stays unidentified; issue #339), that model has a layout on record, and the blocks answer with a plausible CPU temperature (1-119). The shift and fan-mode slots are read for the report but no longer judged (1.46.0, #230): after a cold boot with no vendor software started they hold whatever the firmware boots with, not the `C?`/`?D` pair Dragon Center leaves behind, and judging them made such a laptop "unsupported" until Dragon Center had run once. The model is already settled by the three identifiers above, nothing is written at start, and the path test puts back whatever values it found. The firmware string becomes the EC prefix with the BIOS version it came from, e.g. `16W2EMS1 (BIOS E16W2IMS.105)`.

**The curve is read back after it is applied (1.46.x, #48, #352).** A Delta 15's diagnostic package caught the controller holding its factory tables (CPU `0 45 60 70 75 80`, GPU `0 55 65 80 100 120`) with the fan mode at `0x8D`, seconds after the change history had logged the owner's curve as applied; the path test and the two-table test, which write the tables many seconds after the mode, saw their tables kept. So on this path the normal apply routes (a profile with an assigned curve, a tray preset, the curve switch, the editor's re-apply, the restore at start or resume) call `Ec.VerifyBackupCurveLater` after the tables and the curve mode: on a worker, at 2, 2 and 4 s (`CurveCheckDelaysMs`), it reads both tables fresh and writes them again when they differ, at most twice. A generation counter, bumped by every curve write, fan-mode write and recipe, ends the check as soon as anything else is written, and so does a fan mode that is no longer the curve mode, so a later profile or curve is never overwritten. The tests (fan sweep, two-table test, path test) do not call it. A curve that needed a second write is logged as "written again (Nx), now kept", one the controller would not keep as "did not keep the table" with the speed slots it holds, so the next diagnostic package says which of the two it is. Why the controller replaces the table is not known; the replay tests (`backupcurve` mode of the preview tool) cover the three outcomes, not the firmware.

**The fan-curve report on this path (#354).** *Report my model → Fan curve* captures the EC by address (`Ec.DumpAll`), which this path cannot serve, so it used to end in the generic read error. On the backup path `ReportPage.OnCurveCapture` now opens a card instead (`rep_curve_backup_*`): the curve is verified here by the path test's *Also check the fan curve* step, and the card's button opens that test (`MainDeps.ShowBackupPathTest` → `TrayContext.ShowBackupTest`). The preview tool renders the card in its `curvebackup` mode.

**Writes.** One function writes on this path, `Ec.BackupWrite`, and it checks three things: the gate is open, the slot is on the allow-list, and the value is on that slot's list. The gate opens for the duration of the path test and stays open on a machine where the test has passed. The allow-list holds the shift-mode and fan-mode slots with the values the model's own profile recipes carry; the path test adds the original values it has to put back and, for its curve check, the speed slots of one fan with one value the table already contains. `EcBlocks.Write` is the transport behind it: the instance is found by index, its value property is set and the instance is put back, which makes Windows call the firmware's write routine for that block.

**The path test** (`Core/BackupPathTest.cs`, cards in `Forms/BackupTestForm.cs`) establishes on the owner's machine that profile switching works, and unlocks it there. It is offered at start while it has not passed, and from the tray menu. The order is fixed and each stage must succeed before the next one writes:

1. *Read.* Block survey, current shift and fan mode, layout check. The shift slot must hold a `0xC?` value (a scenario Dragon Center or MSI Center set since boot) or `0x80`, the firmware's boot value when no vendor software has run since boot (accepted from 1.48.0, #368; seen also in #290, #316, #366); the fan slot a `0x?D` value. A mismatch ends the run with nothing written. Whatever this stage finds is what stage 5 writes back.
2. *One byte.* The fan-mode slot is set to the other stock value (auto / silent), read back, and put back. A value that does not stick ends the run.
3. *Profiles.* Silent and Balanced are applied, read back, held for 6 s and read again. Extreme, Super Battery and Extreme again each run a 20 s all-core load.
4. *Fan curve (optional, off unless the owner turns it on).* See below.
5. *Restore.* The values found in stage 1 are written back and confirmed by read-back.

The original values go to `backup-path-restore.json` before the first write, so a run that never reaches stage 5 is undone at the next start. The result is one text report on the desktop (also carried by the diagnostic package). A pass is stored per firmware label in `AppSettings.BackupPathPassed` and is not imported with a settings file from another machine; a later run that fails removes it. The whole run takes about a minute and a half, about three minutes with the curve check.

**The pass criterion.** Stored bytes are not enough: the test passes when Super Battery delivers at most **90 %** of the work of the slower of the two Extreme runs (work = completed iterations per second of the same synthetic load the power test uses, §60). The line sits between two things. Two runs of the same mode differ by a few percent - up to 5 % was seen on a busy machine - so chance alone does not produce a pass, and running Extreme both before and after Super Battery keeps a machine that merely warmed up or cooled down from looking like a reaction. A power-saving shift mode, on the other hand, is expected to cost tens of percent; that expectation is an estimate, because no power measurement exists for this generation yet. Each load lasts 20 s and its first 5 s are not counted: a processor may run above its sustained limit for the first seconds of a load in every mode, and counting that stretch would blur the difference being looked for. One risk remains, mostly on AMD boards where power limits take hold slowly: the test can report no reaction on a machine where switching works. The outcome is then a locked feature and a report with the raw shares, from which the verdict can be judged by eye and the criterion adjusted. The opposite error, unlocking a machine that does not react, is far less likely.

**The fan-curve check** raises every speed slot of the CPU fan's table to the highest value the table already holds, sets the fan mode to Advanced (`0x8D`), and watches the tachometer for 40 s in the comfort shift mode and 40 s in the turbo one; temperature slots are never written. A rise of 500 RPM or more over the baseline counts as the fan following the table. The two phases exist because of what the Delta 15 owner measured (#48): there the firmware follows the table only with the fan mode at Advanced and a shift mode other than the two power-saving ones. The verdict of this check never changes the verdict of the test; it is data for the decision whether to offer the curve editor on this path.

**The fan curve on this path.** The curve editor works through the same slots. `Ec.ReadFanCurve` and `Ec.WriteFanCurve` take the entry's `BlockCurveSpec` (block class, first temperature index, first speed index, count) and go through `Ec.BackupWrite`, so a curve write passes the same three checks as a profile write and is refused while the gate is closed; the slots of both fans' tables and the Advanced fan-mode value (`0x8D`) are on the allow-list, temperatures are accepted in 0..110 and speeds in 0..the model's maximum. Since DataVersion 20261020 the GF65 Thin 10UE entry carries its `FanCurve` as verified: in the owner's two path tests of 8 October 2026 (#230) the fan followed the raised table in both phases (2261 to 4733 RPM), so the editor is offered there once the path test has passed, with the same opt-in as on other models. Since DataVersion 20261122 the GE66 Raider 10SF entry does the same, after its owner's path test of 1 November 2026 (#303: 2394 to 4192 RPM in the comfort shift mode while the CPU cooled). Since DataVersion 20261123 the Delta 15 A5EFK entry has it too: the first owner's measurement (#48) says the firmware there follows the table only outside the two power-saving shift modes, and a second owner's path test of 31 October 2026 (#48 / discussion #241) agrees - with the table raised, the controller's duty readback said 80 % at 61 °C in the comfort shift mode where its own table asks for 60 %, and 80 % at 56-60 °C in turbo where it asks for 45 %. On that board the rpm alone would not settle it (the temperature rose during the comfort phase), the duty readback does.

**Machines without an entry: the layout fingerprint.** Three boards of three generations - the Delta 15 A5EFK (`15CK`), the GF65 Thin 10UE (`16W2`) and the GS75 Stealth 8SE (`17G1`) - answered with the same instance count in every block and the same constant markers: `MSI_CPU[0]` = 13, `MSI_System[1]` = 2, `MSI_System[19]` = 226, `MSI_AP[1]` = 20. `EcBlocks.LayoutKnown()` checks exactly that (19 / 18 / 21 / 8 instances plus the four markers). `MSI_System[11]` read 5 on all three machines but is not a marker: on a GS66 Stealth (`16V1EMS1`, #268) it follows the scenario - Silent 5, Balanced 3, Extreme 2, Super Battery 5 - so a check on it put a machine started in Balanced or Extreme into temperatures only (reproduced by replaying that owner's four snapshots through `MSIPS_BLOCKS_FILE`). On a GE76 Raider 10UE (`17K2EMS1`, #471) `MSI_CPU[0]` reads 5 and the tachometer slots `MSI_AP[2..5]` read 0 with the fans at 48-67 % duty, while the mode, temperature, duty and curve slots match the layout; its entry carries the layout without tachometers (`DragonEraBlocks with { CpuRpm = null, GpuRpm = null }`), so the path test skips the fan-curve step there. Its owner has fitted custom fans and gives that as the reason for the missing rpm; the path test there passed on 27 December 2026 (app 1.51.0, every profile read back as written, the restore confirmed, Super Battery 21 % of Extreme's work, 986 vs 4173 MHz). A machine that shows the fingerprint but has no entry runs in the monitoring-only mode of §39 with fan duty and both tachometers next to the temperatures, the Status note carries one more sentence, and a card at start (`blocks_report_hint`) points to the Report tab. The report wizard then captures the data blocks instead of an EC image: one `EcBlocks.Snapshot` per scenario (every slot of the surveyed blocks, read fresh), and the report lists the slots that differ between scenarios followed by the full snapshots, so an entry can be written from the report alone and shipped through the signed database (§54). The fingerprint never unlocks a write: it says where the registers are, a recipe says what may go into them. A fourth, older board, the GS63VR 7RG Stealth Pro (board `16K3`, #257), serves the same instance counts and the four markers; its `MSI_System[11]` read 3, which kept it in temperatures only while that slot was checked. Its report wizard capture kept `MSI_System[7]` = `0xC3` and `MSI_System[9]` = `0x0C` in all four scenarios - values outside the recipe set above and unchanged by the scenarios - so nothing can be written from it. A second GS63VR Stealth Pro (#290) served the same layout with `MSI_System[7]` = `0x80` and `MSI_System[9]` = `0x0C` in all four captures; MSI Center does not open on that machine, so nothing switched the mode between them. The fan value `0x0C` on both GS63VRs is the one the GS75 (`17G1`) and the GE63 Raider 8RF (`16P5`, #259) show, boards with no Silent fan value (tracker #46). msi-ec has no `16K` board, so recipe values for this model can only come from a capture with Dragon Center switching the modes; the owner was asked for one.

**Trigger.** The backup path is tried when the probe ends `NotSupported`, `ClassMissing` or `InstanceMissing`. The GS75 firmware has no `MSI_ACPI` in its `_WDG` at all, so on a machine without MSI's schema file the probe ends `ClassMissing` rather than `NotSupported`; the Status note tells the two apart (`telemetry_note` against `telemetry_note_schema`). The GS75 also shows the limit of the BIOS-string identification: board code `17G1` maps to two EC lines (`17G1EMS1` / `17G1EMS2`); the `MSI_Software` block names its line (`17G1EMS1.102`).

![Status on the backup path: the model, the firmware label from the BIOS string, the note](images/backup_path_status.png)

![Monitoring-only mode on a machine with the known block layout: temperatures, fan duty and RPM, the hint about the report](images/monitoring_only_status.png)

![The card at start on such a machine](images/blocks_hint_card.png)

**Model database.** The layout travels as an optional `blockPath` object per model (slots written as `"MSI_System[7]"`, curve tables as class / tempFirst / speedFirst / count). Older clients ignore the key; a database without it falls back to the compiled entry with the same prefix (`Devices.BlockPathOf`). A slot may only name one of the known block classes, and a curve table may not start below index 4.

**Keyboard backlight on this path (#230, 2026-11).** `BlockPathSpec.KbdBacklight` names the slot of the backlight register, per model and only from that model's own evidence: the GF65 Thin 10UE owner logged `MSI_System[8]` stepping `0x83` -> `0x82` -> `0x81` -> `0x80` and back with the Fn backlight key (200 ms polling), so its entry carries `DragonEraBlocks with { KbdBacklight = MSI_System[8] }` (`"kbdBacklight"` in the database) while the other Dragon Center-era entries keep the shared layout. `Ec.BuildBackup` maps the slot only when the model's keyboard-backlight register (`Devices.KbdBacklightFor`, `0xF3` here) is the EC address the slot stands for (`MSI_System[n]` = `0xEB + n`), and puts exactly `0x80`-`0x83` on its allow-list; the write gate is the same as for the profiles, so the backlight unlocks with the path test. `TrayContext.ResolveExtras` keeps the backlight on the backup path when `Ec.BackupHasRegister` says the register has a slot; the webcam switch and the Fn/Win swap stay off there. The same report found that `Devices.FwPrefix` cut the backup-path firmware string `16W2EMS1 (BIOS E16W2IMS.105)` at the dot inside the BIOS version, so every per-prefix map (backlight, webcam, Fn/Win) missed on this path; the prefix is now taken from the part before the first space. A cold start without Dragon Center, where the mode slots hold startup values the recognition does not accept yet, is the open part of #230.

**Diagnostics and testing.** `msi-wmi-blocks.txt` in the diagnostic package lists eight blocks in full, then `MSI_Software` with the EC version found in it, with the time each query took, the type and `write` qualifier of the value property, whether a single instance can be fetched by path, and the block routine names found in the firmware table (`WQxx` read, `WSxx` write). `MSI_Software` is not read: the firmware flags it as an expensive collection. `wmi-interface.txt` carries the verdict of the backup-path check and its readings. `MSIPS_BLOCKS_FILE=<msi-wmi-blocks.txt>` with `MSIPS_BLOCKS_BIOS=<version>` replays a saved dump instead of querying WMI (writes land in the in-memory copy; `MSIPS_BLOCKS_STUCK=1` makes the copy ignore them).

**What is confirmed so far.** The read path: by the diagnostic packages of all three machines. The write path and the test on hardware: two path tests by the GF65 Thin 10UE owner on 8 October 2026 (#230), one with Windows turbo boost and one without, both passed - Super Battery delivered 52 % and 34 % of the slower Extreme run's work, every profile read back as written, the restore was confirmed by read-back, and the fan followed the raised table in both phases of the curve check. MSI's services were running during both runs and did not interfere. Against replayed dumps: the full run on all three machines, including a firmware that ignores a write. On 18 October 2026 the owner added the two checks the test cannot make - Silent audibly quieter than Balanced under light load, switching stable over days - and the GF65 Thin 10UE entry became the first tested model of this generation (DataVersion 20261024). A second GF65 Thin 10UE owner's Dragon Center capture (#331, 7 November 2026, BIOS version not given) moved `MSI_System[7]` `C1`/`C1`/`C4`/`C2` like the recipes, but `MSI_System[9]` read `1C`/`0C`/`0C`/`0C` where the first owner's read `1D`/`0D`/`0D`/`0D` (bit 0 clear); the recipes keep the path-tested values until his own path test reports. The Delta 15 A5EFK: a second owner's path test on 31 October 2026 (FabioBros28, #48 / discussion #241, app 1.43.0, BIOS `E15CKAMS.110`) passed - every profile read back as written, the restore confirmed, Super Battery 75 % of Extreme's work (3147 vs 4140 MHz) - and its curve step was conclusive by the duty readback; the entry got the verified curve (DataVersion 20261123) and stays Experimental until the two checks. Its recipes are msi-ec's: an MSI Center capture from the same laptop (#314, sent from a second account) held C4 / 8D in all four columns. The GS66 Stealth (`16V1EMS1`, #258) joined on 20 October 2026 from its owner's block report, which shows every fingerprint marker; its recipes are msi-ec's, and switching Dragon Center scenarios moved neither the shift nor the fan slot in that capture. The same owner's second capture (#268, 23 October 2026) moved both slots exactly to the entry's values in all four scenarios (shift `C1`/`C1`/`C4`/`C2`, fan `1D`/`0D`/`0D`/`0D`); a second owner (#291, #292, Dragon Center 2.0.155, 27 October 2026) confirmed the same values and passed the path test: every profile read back as written, the restore confirmed, Super Battery 27 % of Extreme's work (1053 vs 3567 MHz). Its curve step was inconclusive - the fan already sat at duty 100 at 95 °C before the table was raised, and only the turbo phase rose (4748 -> 6078 rpm) - so the curve stays off on this board. On 23 November 2026 the owner confirmed Silent quieter than Balanced under a light load and switching stable over days, and the entry became tested (DataVersion 20261221). The GE66 Raider 10SF (`1541EMS1`, #303, BIOS `E1541IMS.10A`, Dragon Center 2.0.158) joined on 29 October 2026: its entry already carried msi-ec's G1 recipes, and its owner's block report - the same instance counts as the GS66 - moved the shift slot `C1`/`C1`/`C4`/`C2` and the fan slot `1D`/`0D`/`0D`/`0D` with the scenarios, so the Dragon Center layout was added. Its owner's path test on 1 November 2026 (app 1.42.0, Dragon Center services running) passed: every profile read back as written right after the write and after the hold, the restore confirmed, Super Battery 41 % of Extreme's work (926 vs 2188 MHz). Its curve step was conclusive, as on the GF65: with every speed slot of `MSI_CPU` raised to 80 and the fan mode at 0x8D, the fan went 2394 -> 4192 rpm in the comfort shift mode while the CPU cooled, and 4748 in turbo; the entry got the verified curve (DataVersion 20261122) and stays Experimental until the owner confirms the two checks. The GF63 Thin 9SC (`16R3EMS1.104`, #344, MSI Center 2.0.49) joined on 11 November 2026 (DataVersion 20261206): in its owner's block report the fan slot moved `1D`/`0D`/`0D`/`0D` with the scenarios, the entry's recipe, while the shift slot read `C4` in all four columns, so the capture confirms the fan recipe only; the layout was added so the path test can check the shift slot on that board. One fan: `MSI_AP[4]` read 0 throughout. Its owner's path test the same day (app 1.44.0, BIOS `E16R3IMS.108`) passed: every profile read back as written, the shift slot `C1`/`C1`/`C4`/`C2` included, the restore confirmed, Super Battery 42 % of Extreme's work (1196 vs 2901 MHz). The curve step was inconclusive - the duty already sat at 85, the table's top value, at 95 °C before the table was raised - so the curve stayed off then. On 12 November 2026 the owner confirmed Silent audibly quiet and switching stable, and the entry became tested (DataVersion 20261211). A second owner's path test (#368, the same EC version and BIOS, no MSI software at all, app 1.48.0 after a cold boot with the start value `0x80`) passed on 6 December 2026 with Super Battery at 29 % of Extreme's work, and its curve step was clear: with every speed slot raised to 62 the fan went 3106 -> 3701 RPM in the comfort shift mode while the CPU cooled 8 °C, so the curve is on for this board from DataVersion 20270106. The GF63 Thin 10U / 10SC / 10UC (`16R5EMS1.102`, #345, BIOS `E16R5IMS.104`, Dragon Center 2) joined the same day (DataVersion 20261207): its owner's block report showed the same instance counts, but all four columns were identical (shift `C4`, fan `0D`), so no recipe is confirmed by it; the layout was added so the path test can run. On the Delta 15 A5EFK the two-table test and the fan sweep ran on this path for the first time (#352, app 1.46.0, 14 November 2026, two fans, tachometers from the `MSI_AP` pairs): fan 1 follows table 1 alone, fan 2 follows table 2 with table 1 adding to it at 45/45 (3162 rpm against 2705), a table 2 of all zeros sends fan 2 to full speed (3834 rpm) while a table 1 of all zeros stops fan 1; the sweep tops out at about 3930 / 3800 rpm at 100 % with nothing above it. Two more MSI Center 2.0.75 captures from that laptop (#314, #353) showed identical columns, so the vendor's tiles do not reach the controller there. The GS66 Stealth 10UE / 10UH (`16V3EMS1`, #354, BIOS `E16V3IMS.111`, Dragon Center 2.0.157) joined on 15 November 2026 (DataVersion 20261214): its owner's block report carried every fingerprint marker and moved the shift and fan slots to the recipes for Silent, Balanced and Extreme; the Super Battery column repeated Silent, so that recipe is msi-ec's and was unconfirmed by the capture. Its owner's path test the same day (app 1.46.0) passed: every profile read back as written, Super Battery's `C2`/`0D` included, the restore confirmed, Super Battery 64 % of Extreme's work (1709 vs 2208 MHz). Its curve step was conclusive: with every speed slot of `MSI_CPU` raised to 130 and the fan mode at 0x8D, the fan went 2840 -> 4736 rpm in the comfort shift mode and 6516 in turbo; the entry got the verified curve (DataVersion 20261215). On 9 December 2026 the owner confirmed Silent noticeably quieter than Balanced under a light load and switching stable with all four profiles, and the entry became tested (DataVersion 20270112). Its Fan Boost was looked for and is not reachable: between the owner's diagnostic packages with Cooler Boost off and on, only `MSI_System[14]` changed apart from the tachometers (`0x8F` -> `0x49`); a one-off test build (1.46.97, 16 November 2026) wrote `0x49` for 30 s with the original value saved for restore, and the slot kept moving by itself between 183 and 190 every second before, during and after the write, the controller replaced the written value at once, and neither fan moved from about 2740 rpm. The slot is a live reading, not a switch, so Fan Boost stays unavailable on `16V3EMS1`. The same owner later reached Cooler Boost outside GhostDeck, by writing the EC directly through a kernel driver (PawnIO, 9 December 2026, #354): register `0x98`, `0x02` off and `0x82` on, bit 7 being the switch, the msi-ec G1 Cooler Boost bit. GhostDeck loads no driver (§20.2) and none of the data blocks exposes that register, so this does not change what GhostDeck can do there. The GL65 Leopard 10SFK (`16U7EMS1.106`, #362, Dragon Center 2.0.126) joined on 21 November 2026 (DataVersion 20261218): its owner's block report showed the same instance counts and moved the shift slot `C1`/`C1`/`C4`/`C2` and the fan slot `1D`/`0D`/`0D`/`0D` with the scenarios, the standard recipes with a real Silent value; msi-ec files the prefix under CONF_G1_1, which has no Silent fan mode, so the weekly sync had parked it in `NOSILENT_ACK` until this capture. The GS65 Stealth Thin 8RF (`16Q2EMS1.T40`, #408, BIOS `E16Q2IMS.112`, MSI Center 2.0.48) joined on 5 December 2026 (DataVersion 20270104): its owner's block report showed the same instance counts and all four markers, but all four columns were identical (shift `0x80`, fan `0x8C`, both outside the recipe set), so no recipe is confirmed by it; the recipes are msi-ec's (CONF_G1_3, which lists `16Q2EMS1.T` firmware). The layout was added from the report; switching stays locked, and the path test refuses to start while the fan slot reads `0x8C` (it starts only from a `?D` fan value), so the owner was asked for a report with Dragon Center switching the modes. Two fans: `MSI_AP[2]` and `MSI_AP[4]` both live. The Alpha 15 A3DDK (`16U6EMS1.102`, #403, BIOS `E16U6AMS.10C`, AMD, MSI Center 2.0.48) joined on 10 December 2026 (DataVersion 20270108), a board in neither the database nor msi-ec until then: its owner's block report showed the same instance counts, but no block slot moved with the MSI Center scenarios although the owner reports the fans reacting to them, and Dragon Center no longer installs there. The recipes are this generation's standard ones, confirmed by no capture; the layout was added so the path test can run. A second GS66 Stealth 10UH (#415, BIOS `E16V3INV.102`, EC `16V3ENV1.100` as the owner gave it, Dragon Center 2.0.158) sent a block report with all four scenarios switched, the recipes 1:1 with Super Battery's `C2`/`0D` included; that unit showed as unsupported until the BIOS shape `INV` was accepted (the version after 1.48.0). The Bravo 15 B5DD (`158KEMS1.111`, #453, BIOS `E158KAMS.118`, AMD, MSI Center 2.0.48) joined on 22 December 2026 (DataVersion 20270121): the same instance counts and markers, with the slots of Silent, Balanced and Extreme matching the recipes one column late. Its owner's path test on 23 December 2026 (app 1.50.0, no MSI software running) passed: every profile read back as written right after the write and after the hold, Super Battery's `C2`/`0D` included, the restore confirmed, Super Battery 61 % of Extreme's work (1989 vs 3244 MHz). Its curve step was conclusive: with every speed slot of `MSI_CPU` raised to 85 and the fan mode at 0x8D, the fan went 2303 -> 5106 rpm in the comfort shift mode while the CPU cooled, and 5088 in turbo; the entry got the verified curve (DataVersion 20270128). The same day the owner confirmed the two checks the test cannot make (Silent clearly quieter than Balanced under a light load, switching stable), and the entry is Tested from DataVersion 20270129. The GF65 Thin 9SD (`16W1EMS1.102`, #458, BIOS `E16W1IMS.10C`, Dragon Center 2.0) joined the same day (DataVersion 20270122) with the same counts and markers: the shift slot read `C2`/`C0`/`C4`/`C4`, the fan slot `4D`/`8D`, so eco and turbo match the recipes and the rest is not on record.

## 82. The Models tab: five sub-tabs and the model history dates (2026-10)

**Layout.** The tab has the Settings-style sub-tab strip (`SubTabs`): **Start** (your laptop
with what works on it, or a "not in the database yet" card with *Report my model* and a link
to the backup-path guide; the database in numbers as clickable tiles; a growth chart of
recognised and tested models; *closest to tested* = experimental models with a confirmed
curve, a backup-path layout, a partial credit or a known fourth mode; the five latest
changes), **List** (the table: filter chips, a result count, rows that grow instead of
ending in "...", zebra rows, a NEW badge, a click opens the row's details with every prefix,
the dates, the fourth mode, the backup path, the report link, each thanked login as its own
link and *Copy row*; under the table a *Report my model* box), **Features** (coverage tiles
and a dot matrix: filled = works, ring = curve addresses from the maps, not yet confirmed),
**Series** (tested share per series = first word of the name; a click opens the List
filtered) and **Community** (every thanked login, sorted by the number of models, and the
full timeline). The search box stays in the header; typing on Start, Series or Community
switches to the List. The tab opens on Start; clicking the Models tab again returns there.

**Everything is computed from the database in effect** (`Devices.All`) in `ModelsStats.Build`,
rebuilt on every database change (`OnDeviceDbChanged`), so a new model, a promotion, a curve,
an RPM address or a credit updates every number, the chart, the timeline, the series and the
thanks with no hand edits. Each sub-tab is ONE drawn surface (`ModelsView` in
`UI/ModelsViews.cs` and `UI/ModelsListView.cs`, measure and paint share one `Render` pass,
click zones registered while painting), hosted in the page's scrolling panel, so the tab adds
no window per row. Text measuring is cached per text and font (`UI/ModelsText.cs`; the font
is keyed by reference, because `Font.GetHashCode` reads the family name through GDI+ on every
call), wrapped cells count lines from cached word widths instead of a GDI measure per cell,
and the List draws only the rows inside the repaint area. Pitfall found on the way:
`TextRenderer.MeasureText` with `WordBreak` and an empty size wraps at every space and
returns the widest word, not the line. `&` in a credit is drawn with `NoPrefix`.

**History dates.** `data/model-history.json` (embedded in the exe as
`GhostDeck.model-history.json`, read by `Core/ModelHistory.cs`) holds, per firmware PREFIX,
the day it was first recognised (`added`) and the day its model was first seen as Tested
(`tested`); a model's dates are the earliest over its prefixes, so renaming or merging an
entry keeps its history. `tools/model-history.py` writes the file: `--backfill` rebuilt it
from the git history of `Devices.cs` (first model 2026-06-26, the msi-ec import on
2026-06-29), a plain run adds today's date for every new prefix and every new promotion, and
`--check` (CI step "Model history dates") fails while `Devices.cs` has a prefix or a Tested
model without a date. The dates travel in the signed database as optional `added` /
`tested` keys per model (first carried by dataVersion 20261023); older clients ignore them,
and a downloaded database without them gets the compiled dates by prefix
(`ModelHistory.Apply(onlyMissing: true)` in `Devices.ApplyOverride`).

**Reports per person.** `DeviceProfile.CreditIssues` (`Issues("login:42,43; other:7")` in
`Devices.cs`, `creditIssues` in the database) lists every report of every thanked login, in the
order of `Credit`; the details of a List row and the Start card show each login (profile link)
followed by its report numbers (each a link). `tools/model-history.py --check` also fails when a
login in `Credit` has no entry here, so a new credit cannot go out without its reports. The
first fill (2026-10-18) came from the GitHub API: the author and commenters of each model's main
report, plus every report a person opened that names one of the model's prefixes; it also found
two credited logins that do not exist on GitHub, now corrected.

**Hover, chart cursor, entry animation.** Every click zone carries a hover kind (card, row,
chip, button, link) and the view draws the highlight over the zone under the mouse; moving
between zones invalidates only the two rectangles. A paint pass skips everything outside its
clip (text, cards, chips) but still collects the click zones of the whole view, so a hover
repaint costs ~0.2-20 ms instead of a full repaint (~50-250 ms per view, measured at 140 % in
the render harness, `RESIZEBENCH=1`). The growth chart follows the mouse like Status > History:
a dashed line at the last change before the cursor, a dot on each series and a card with the
date and both counts. The first time Start shows in a run, the chart draws in from the left and
the tiles count up over 450 ms (repainting only those two areas), skipped when Windows UI
effects are off. The page computes its statistics in a message of their own after the window
handle exists, so the background pre-build never blocks the UI thread for long.

Screenshots: `docs/images/models_start.png`, `models_list.png`, `models_features.png`,
`models_series.png`, `models_community.png`, `models_start_light.png` (render harness,
`MODELSTAB`, `MODELSOPEN`, `MODELSEARCH`, `MODELSMOUSE`).

**NEW badge.** `AppSettings.ModelsSeen` keeps first prefix + tier (`17S1IMS1|T`) of every
model at the previous visit. The list as it was when the app started is the reference for
the whole run, so a model added or promoted since then carries the badge (List, header line,
"New" chip) until the next start. The very first run marks nothing.

### 82.4 The owner's own variant inside a shared entry name (1.43)

Several retail models share one EC firmware and therefore one entry: `MSI Vector A18 HX A9WHG, Raider A18 HX A9WIG / A9WJG`. The entry name stays whole on purpose (one name per firmware, the same in the app, the signed database and the docs), but the **Your laptop** card on the Start sub-tab marks the variant this machine is: the word is drawn in the accent colour inside the name ([#172](https://github.com/wygodad/ghostdeck/issues/172)).

The machine's own name comes from the SMBIOS system product name (`Core/Smbios.cs`), read once from the registry copy Windows keeps under `HKLM\HARDWARE\DESCRIPTION\System\BIOS\SystemProductName` - no WMI, no elevation. Its last word is the variant code (`A9WJG`). `ModelsViews.OwnVariantWord` splits the entry name into model lines at the comma, picks the line that mentions that code and shares the most words with the product name (`Titan 18 HX A14V, Raider 18 HX A14V` both end in `A14V`), and returns the index of that word; `NameWithOwnVariant` then lays the name out word by word, wrapping like a paragraph, with that one word in `Theme.Accent`. An entry with a single name, a machine whose product name matches nothing, or an empty product name (virtual machines) falls back to the plain paragraph. The preview tool renders any machine with `GHOSTDECK_PRODUCT=<name>` next to `HARNESS_FW=<prefix>`.

**Entry naming rule (database 20261107).** A slash separates variants of one model line (`Raider A18 HX A9WIG / A9WJG`); a comma separates different lines that share the board (`Vector A18 HX A9WHG, Raider A18 HX A9WIG / A9WJG`). Thirteen entries were renamed to follow it; the rule is what makes the variant lookup above unambiguous.

## 83. Hardware readings unavailable (2026-10)

Every hardware sample goes through `Ec.TryReadHw`, which swallows a refused read (WMI or COM
error) and returns false. A single refusal is normal (resume from sleep, the WMI provider host
recycling) and the callers simply skip that tick. Before this change a long run of refusals
left the numbers on screen frozen: the tray temperature icons and the overlay kept their last
values, and Status showed temperature dashes but fan targets of 0.

**The rule.** `Ec` remembers when the current run of refused reads began (`_failSince`, UTC
ticks, 0 after any successful read). `Ec.ReadsLost` is true once that run is longer than
`ReadsLostAfter` (10 s, a little over three ticks of the 3-second sampler). Only then:

- **Tray** (`TrayContext.SampleHw`): the temperature icons are redrawn from a zero snapshot, so
  they read "--" (the SSD icon keeps its own reading, it does not come from the EC). History
  gets one `ChangeSource.Firmware` line (`log_hw_lost`) when the readings go and one
  (`log_hw_back`) on the first successful read after that; `_readsLost` makes each line appear
  once per outage.
- **Overlay** (`BuildOverlaySample`): instead of `null` (= keep the previous sample) it sends a
  zero snapshot with `OverlaySample.HwLost`, so temperatures and RPM show "--" and the fan
  target shows "--" instead of "0/0%".
- **Status**: the fan target rings show a dash instead of 0 (0 is a real curve target, so a lost
  reading must not look like one), and an amber note (`hw_lost_note`) above the info card says
  that Windows is not answering and that the values come back on their own.

Nothing else changes: no write is retried or blocked by this, and profile switching keeps its
own error handling. Machines without the EC interface (telemetry-only, #48) never reach
`TryReadHw` for their temperatures and are unaffected. The render harness draws the Status
state with `HWLOST=1`.

## 84. Display scaling at 200 % (issue #172, 2026-10)

At about 200 % scaling fixed pixel sizes cut text across the app (hotkey fields, Fan curve buttons
and axis labels, the RAM / VRAM / disk rows, the Gaming tiles, lists ending in "...", the change
log). The fix has three parts, described in `docs/RENDERING.md` §12:

- `UI/Dpi.cs` is the only reader of the display scale (`Dpi.Of`) and the only font factory
  (`Dpi.Font`). The preview tool overrides it (`FAKEDPI`) to draw any page at 150-250 % on a
  140 % machine; the app itself always uses the real values.
- Text boxes take the larger of their old fixed size and what the text needs; the old sizes fit
  up to about 150 %, so the look there is unchanged. Text that still does not fit wraps. Geometry
  that other boxes are cut from scales with the display instead: the Status gauge grid (the metric
  boxes under it share one font, the largest at which every text fits), help dots, colour swatches,
  slider handles and list arrows. Sliders stacked in a settings card share one value column, so
  their tracks line up.
- `tools/dpi-check.py` in CI keeps the DPI and font rules, rejects fixed-height text rectangles,
  text-painting controls that give themselves a fixed height, fixed pixel control sizes, and
  unexplained ellipses, and rejects long dashes in interface text.
- Icon boxes scale with the display: the main window's header (strip height `max(78, S(58))`,
  icon buttons `S(40) x S(38)`), the scene cards' action hotspots (at least the armed glyph's
  font height), the Scenarios gear and pencil. The Deck view's dial radius comes from the card:
  the live reading goes beside the dial when that leaves the larger dial (a wide, low card),
  under it otherwise, and the 25-150 % scale labels run down from the centre, the side the
  curve's nodes (200° to 40°) never reach, thinned out when the rings are closer than a label.

Interface text no longer uses the em dash: between words it became " - ", in Chinese a
full-width comma, and as a "no value" marker a plain "-". The en dash stays only in number ranges.

## 85. Two fan-curve tables on a single-fan board, and the two-table test (issues #224, #293, 2026-10)

Every board on record carries two fan-curve tables in its controller - temperatures and speeds
for Fan 1 (CPU, `0x6A`-`0x70` / `0x72`-`0x78` on the modern layout) and for Fan 2 (GPU,
`0x82`-`0x88` / `0x8A`-`0x90`) - whether or not the chassis has two fans. The Cyborg 15 family
(`15K1IMS1`, `15K2EMS1`, `15Q3EMS1`, `15T1EMS1`) has one fan; so do the Thin GF63 12VE, Thin 15
B12, Modern 14 C12M and Summit E14 Flip entries, and from model database 20270201 seventeen more
that MSI Center lists with one fan (named in the CHANGELOG; on the five whose captures show a turning
fan, `14D3EMS1`, `14P1IWS1`, `15A1EMS1`, `15H3IMS1` and `16R6EMS1`, only one tachometer reads). Those entries carry `SingleFan = true`: the
editor shows one curve and the normal writes (Apply, the sweep) go to the Fan 1 tables only,
which is what MSI Center's single slider does on the same boards (#293: on 2.0.74 the slider's
values land at `0x72`, the Fan 2 table stays at its factory `38 40 45 54 60 68 78`; #282 and
#145 show the same on 2.0.48). An older MSI Center wrote both tables on the same board (#29,
July 2026: two different test curves at `0x72` and `0x8A`).

The one fan reads both tables: on `15K1IMS1` the owner of #224 could bring his fan to ~1900 rpm
and to a stop while the app still wrote both tables, and once the entry became `SingleFan` the
fan would not drop below ~2700 rpm with his curve at 0 % - the factory Fan 2 table's 45 % step
at his idle GPU temperature, at the board's ~60 rpm per percent (msi-ec #848).

**Measured on 2026-10-29 (#293, the same owner, the two-table test below)**, and later on
`15T1EMS1` (#388), not on the other single-fan entries: the firmware follows
the **higher** of the two tables. With both tables flat, 25/45, 45/25 and 45/45 all held ~2676
rpm, 0/45 and 45/0 held ~2664, and 25/25 ~1494 (read as the 16-bit pair `0xC8:C9`; the single
byte `0xC9` alone gave an impossible 7468 rpm, which is how the entry's tachometer format was
corrected to the pair). A read-only capture of MSI Center 2.0.74 at its lowest setting showed
table 1 at `00 00 00 00 00 00` and table 2 untouched at `26 28 2D 36 3C 44 4E`: MSI Center lets
the user take table 1 to 0 % and never writes table 2, so the floor is the untouched second table,
not a limit in the vendor's interface. Whether the vendor leaves it alone on purpose is still not
known. One observation without a conclusion: under that all-zero curve `0xD4` read `9D`, `8D`
otherwise. The app keeps the vendor's behaviour - table 1 only - as the default.

**The two-table test** (`Core/TwoTableTest.cs`; Report → Two-table test sub-tab, and Fan curve →
In action → diagnostics next to the sweep) is that measurement, on any board with a curve. It
writes six pairs of flat curves into **both** tables through `Ec.WriteFanCurve(..., bothTables: true)`
- 25/25, 25/45, 45/25, 45/45, 0/45, 45/0 %, one table always keeping the fans turning - holds each
for 20 s and records each table's duty readback, the tachometers, the temperatures and the mode
byte. The verdict per fan (the higher of the two / table 1 only / table 2 only / flat / undecided)
and the composition of the findings are in FAN-CURVE.md §7a. Mains only; refuses to start above
85 °C CPU or 75 °C GPU and stops itself at 92 °C: a hot machine holds its fans up on its own and
the pairs then read alike, while a gaming laptop idles at 70-85 °C with nothing running, so the gate
sits above that and the run is kept short (about 2.5 min) instead of asking for a temperature such
a laptop never reaches. No reading means no start: a failed read is not taken for a cold machine. On
the Fan curve page the restore puts both tables back as the controller held them just before the run;
only while the fan-curve switch is on does table 1 come from the page, which is what that curve is.
Runs share the sweep's history file and picker (`Kind` = 1, marked 2×).

**Giving the fans back** (`Core/FanRestore.cs`; both pages' two-table test and the fan sweep). The
tables and the fan-mode byte are two steps, each tried up to three times, half a second apart; what
has gone through is not written again. The firmware reads the tables only in Advanced fan mode, so
once the byte is back the fan is out of the test even while a table is not. When the mode found
before the run was Advanced itself, the byte waits for the tables, and if they never go through it is
set to the automatic mode (`0x0D`): the test's flat curves are not left in force. The three tries fit
into the six seconds the closing app waits for a run. When not all of it went back, the page
re-applies the curve the settings record as live (`RestoreActiveCurve`), shows a card
(`tt_restore_fail`: switch to another profile and back, or restart the laptop) and the change history
says so. From Silent both tests switch to Balanced first and start only when that went through
(`tt_start_fail`).

**The Report sub-tab** (`UI/ReportPage.cs`, `_sub` = 3, `MainForm.ShowReport(3)`) wraps the same
`TwoTableTest.Run` the way the power test is wrapped: intro, warning card, the six pairs as step
rows with what each one separates, a consent box, Start / Cancel / Start over, a bar that follows
the clock between the per-pair callbacks, then the outcome line, the findings, the table of pairs
and where the report went. The run restores on its worker: both tables and the mode byte are read
before the first write - when that fails, the run does not start - and written back in the worker's
`finally` through `FanRestore` (above), so closing the window does not end the run's cleanup, and the
app waits for it through `StopPowerTest`. Silent is switched to Balanced for the run and returned
afterwards.
The result goes to `fan-sweeps.json` through `FanSweepHistory.AddTwoTable` (the Fan curve picker
re-reads it, `ReloadSweepHistory`), the report to the clipboard and to
`ghostdeck-two-table-test-<fw>-<stamp>.txt` on the Desktop, and *Finish & open GitHub* opens
`two-table-test.yml` (label `two-table-test`) with model, firmware and the verdict line prefilled;
the paste field is left empty on purpose, like the other three forms.

**Two-fan boards and stopped fans** (issues #310, #317, 2026-11). The question the test answers
exists only where one fan meets two tables; on an entry without `SingleFan` each fan follows its
own table and the entry already encodes that. `TwoTableTest.AddsNothing(dev)` marks those entries:
both start buttons (Report sub-tab and Fan curve diagnostics) look and work as on any other
model, and a click opens a `GhostCardForm` (`tt_twofan`) with **Run anyway** / **Cancel** before
the usual consent. On the
Report tab a "Run anyway" holds while the window is open, so ticking the consent box afterwards
does not ask again. In the verdict a reading of 0 rpm is a stopped fan, not a missing reading:
on 15M1IMS2 both fans switch off at 25 % (25/25 → 0 / 0 rpm), and treating that as "no reading"
turned a clean "each fan follows its own table" into "fits none of the simple rules". A pair now
counts as low when it reads like 25/25 or below it (a fan still spinning down when the 25/25
window closed reads above the stopped value of a later low pair, #317: 2070 then 0); only a
missing pair or a fan that does not turn at 45/45 leaves the fan undecided.

![The two-fan card before the two-table test](images/two_table_twofan_card.png)

The fan-curve report (Report → Fan curve) names the **table** a single found curve sits in - "one
test curve (the Fan 2 values) in the Fan 1 / CPU table @ 0x72", a match with the shipped map -
rather than naming it after the test values typed into the one slider, which on a single-fan
board had produced "GPU @ 0x72, differs from shipped map" (#293).

**The "write to both fan tables" switch** (experimental, opt-in, `UI/FanCurvePage.cs`) is the
owner's answer to the measurement. It shows next to the curve switch on single-fan entries only.
Switching it on opens a consent card with four parts (how the writes were done until now, what
changes, what it means, own responsibility); on Yes the Fan 2 tables are saved as the controller
holds them (`AppSettings.Fan2TableBackup`, per firmware prefix) and the prefix joins
`AppSettings.BothTablesFw`. Both go into the settings file before the second table is written over
(`AppSettings.EnableBothTables`): when the file cannot be written, both are taken out again, a card
says so and the switch stays off, since a copy that is only in memory is gone when the app closes.
From then on `Ec.WriteFanCurve` copies the Fan 1 temperatures and
speeds into the Fan 2 tables on every normal write (Apply, assigned presets, the CLI, the sweep;
the hook is `Ec.MirrorToFan2`, set by the tray context and the one-shot CLI). Switching it off
removes the prefix and writes the saved Fan 2 tables back, so the board is as it was before the
opt-in. The chart's note line says which state the page is in. It is a settings matter, not a
model-database one: `SingleFan` keeps its meaning (one fan, one slider), and the rule "the fan
follows the higher table" has been measured on two single-fan boards so far (`15K1IMS1`, #293;
`15T1EMS1`, #388) - the switch's help and the consent card say to run the two-table test first on
any other single-fan model.

The two-table test is also the fourth card on the Report start screen (`UI/ReportPage.cs`,
`LandN` = 4, four in a row on a wide window, two by two below that); the card jumps to the Fan
curve page's In action view with the diagnostics open (`MainForm.ShowFanCurveDiagnostics`,
`FanCurvePage.ShowDiagnostics`). The user-facing write-up with pictures is
`docs/TWO-FAN-TABLES.md`.

## 86. The Dashboard: one drawn surface, widgets and the layout file (v1.44; 1.45 adds §88)

The Dashboard tab is the user's own screen: a grid of widgets (profiles, temperature and fan rings,
CPU usage and clock, the fan curve, scenes, quick toggles, memory and disks, the charge limit, three
history charts since 1.45, and the Community tile) that the user places, resizes and reorders. It follows the rule from §73 and
§74: the whole tab is **one control** (`UI/Dash/DashCanvas.cs`), everything on it is painted, and
clicks are resolved against a list of zones. There are no child controls, so a layout of twelve
widgets costs one window, not a few hundred.

**The widget contract** is `IDashWidget` (`UI/Dash/IDashWidget.cs`): a stable `TypeId`
(`core.cpuTemp`, stored in settings.json and sent in the statistics report, so it never changes
once shipped), a name key, the allowed sizes in grid cells (the first is the default), two paint
methods and a click. `PaintStatic` draws what does not change between ticks (the card, a dial's
track, titles, the curve); `PaintLive` draws what does (the lit ticks, a number, the operating
point). `LiveChanged` lets a widget say whether its live part moved since the last paint, so a tick
repaints only the widgets that need it. The built-in types are listed in `DashRegistry`; a type the
running version does not know (a newer version's widget, an add-on without its licence) paints as a
grey card with its id and stays in the layout, so an update never loses a user's arrangement. A
type can also hide itself from the catalogue (`Listed`): the Community tile is listed only while the
statistics are on.

**The layout file** is the `Dashboard` list in settings.json, one entry per widget: `Type`, `W`
and `H` in cells (and since 1.45 the widget's own settings, `Opt`, §88), in display order, plus `DashboardVersion` (0 means a file from before the tab;
the default layout is written in its place). Positions are never stored: `DashLayout.Place` lays
the items out first-fit, row by row, for the column count of the moment, so the same file reads
correctly on a narrow window and a wide one. The column count comes from the width (cells of at
least 150 px, two to six columns) unless a density is set in edit mode: `DashColumns` 4,
5, 6 or 8 applies while a cell keeps 110 px, and a narrower window still gives fewer columns (a
new installation of 1.45 starts at 8, an existing one keeps its choice, §88). With
the catalogue panel open the grid gives up the panel's width.

**Edit mode** (the header button) frames every widget: drag by the card to reorder (the list is
reordered in place and saved on drop), the size pill cycles through the type's sizes, the cross
removes, the panel on the right adds, *Restore default* asks first, and the *Columns* row picks
the density (1.45 adds *Layouts…* and the refresh interval, §88). Outside edit mode a tile shows a
⋯ while the cursor is on it, with a small menu: details and rating, the next size, remove, edit
the layout, and since 1.45 the widget's settings and a duplicate. The header also switches between
three views: **Dashboard**, **Catalogue** (every widget as a card with its picture, description,
stars and an Add button; sorted Popular or A-Z when a summary is in) and **Statistics** (§87).

**The widget card** (`Forms/WidgetInfoCard.cs`) is what the ⋯, the Catalogue and the panel open:
the widget itself painted by the same code as on the Dashboard with the current sample, the
description, five stars for the user's own rating and three small tiles from the weekly summary
(average with the votes, the share of dashboards). Ratings live in `WidgetRatings` in
settings.json, one to five per type; they go out with the next report (§87), and the same star
again clears a rating. With the statistics off a star opens a card that explains where the rating
goes and offers to turn them on.

**The tick** belongs to the page (`UI/DashboardPage.cs`): one shared sample every 1.5 s (the
Status interval; 3 or 5 s can be chosen since 1.45; one EC read per tick, the two pages are never
visible at once), read on a worker
and completed on the window thread; no tick while the page is hidden, and the static buffer is
freed then. How the two layers are painted and measured is in RENDERING.md §13. The Dashboard is the
first tab and the **start tab**; Settings → General makes Scenarios the start tab as before.

The preview tool draws the tab without hardware (`DOC/tools/render-harness`, modes `page
Dashboard`, `-14` for the edit bench, `-15` to `-17` since 1.45, `DASHLAYOUT=`, `DASHOPT<n>=`,
`DASHDEMO=1`, `STATS=1`), and `tools/dpi-check.py` holds it to the scaling rules of §84.

## 87. Anonymous weekly statistics (v1.44)

The app can send **one small anonymous report a week** and in return shows what the community
uses: popular widgets and their ratings in the catalogue, a Statistics view with a world map, and
the Community tile. Everything here is **off until the user turns it on**, and the whole report is
visible before the decision.

**Consent.** A card comes up once, about 25 seconds after a start, with what is sent, what is
never sent, what comes back, and two equal buttons; a third opens the report exactly as it would go
out. Closing the card counts as an answer, it is never shown again. The switch and two buttons
(*What we collect*, *Show what will be sent*) are in Settings → System; the Statistics view offers
the same switch when it is off. No name, e-mail address or anything a fork would want to copy is
in the consent text.

**Asked again when the report changes (1.46).** A consent is to a text, and the text names what is
sent, so a report that starts carrying something new is not covered by an old yes. The settings
keep `StatsConsentVersion`, the version of the text the user agreed to (`Stats.ConsentVersion`:
1 = 1.44, 2 = 1.46 with a widget's colour and dial style); every path that turns the statistics
on (the card, the switch in Settings, the rating card, the Statistics view) goes through
`Stats.Consent`, which records the current version. Someone who agreed before the field existed
has 0 there: `Stats.NeedsReconsent` is then true, the weekly report is held back (the signed
summary is still fetched, it is read-only), and about 25 s after the next start the card comes up
again with a lead that says what is new and the buttons *Keep sharing* / *Stop sharing*. Keep
records the new version and lets the week's report go; Stop turns the statistics off and records
the version too, so the question is not repeated; the ✕ decides nothing, and the card returns at
the next start. While the answer is pending the community numbers are withheld as well
(`Stats.Active`: the Statistics view shows the off card with the re-consent words and a *Keep
sharing* button, the catalogue has no Popular sort or badges, the Community tile is unlisted,
rating a widget offers the consent first): the numbers come with the report, not without it.
Raising the constant is the whole procedure for the next change of the report.

![The consent card asked again: what the report gained, Keep sharing / Stop sharing](images/stats_reconsent_card.png)

**What the report holds** (`Core/Stats.cs`, `BuildReport`): the app version (three numbers), the
language, the board family (the first four characters of the firmware id, the same key the model
database uses), the Windows version and build, the screen scale, whether the app runs on the EC
interface or the backup WMI path, the start tab, which features are on (a fixed list of flags:
overlay, crosshair, hotkeys, automation, charge limit, custom curve, temperature alerts, refresh
switch, power-mode sync, True Color, session popup, restore on resume, tray wheel, protocol links,
scenes, Fan Boost used, Apex used), how many scenes, the widgets on the Dashboard with their sizes
(a widget type once, however many copies of it stand there since 1.45: the first copy, its size
and, since 1.46, its colour and dial as described below; the server leaves a repeated type out as
a second guard, so a widget's share never passes 100 % of dashboards),
the widget ratings, error counters by kind, the BIOS version string, the screen resolution and
count, how many profile switches and the share of time per profile this week, autostart, the GPU
and CPU model names, and a random `salt`. **What it never holds:** any identifier or address,
names, logins, file, program or game names, or a location finer than the country. The country is
read by the server from the connection at the moment of sending and the address is not kept.

**A widget's look in the report (1.46).** Where a widget has such a setting, its entry carries
two more fields about the first copy: `c`, the id of its main colour (one of the twelve palette
colours, or `auto` for the colour the widget paints by itself; for the fan curve and the history
charts it is the colour of the CPU line), and `d`, the id of a ring's dial (`seg` or `arc`).
Which setting is the main colour and whether there is a dial is declared per type
(`DashWidgetDef.StyleColorKey`, `StyleDial`); Profiles, Scenes and the Community tile have
neither (the *Show what will be sent* card below lists them beside each widget's size). Both values are read through `DashOptions.Choice` against the app's own lists, so a
value that is not one of those ids goes out as the default, and the server accepts a widget entry
with the fields `t`, `s`, `c`, `d` only, each of a fixed shape. Nothing else of a widget's
settings is sent: no label, scale, threshold, unit, range, second colour, and no picked profile,
switch, scene or disk. The sums answer which colours and which dial people choose, per widget;
they are kept on the server and are not part of the published summary.

![What will be sent: each widget type with its size, colour and dial](images/stats_report_styles.png)

**When.** Once per ISO week, at the first start of a new week (`StatsLastWeek`), on a worker.
A 204 means counted (or a repeat of the same body, which the server drops); a 400 means the server
refused the shape of the report, which is a bug here: it is noted in the change log and not
retried that week. An unreachable server is retried at the next start. The weekly counters are
cleared after a sent or refused report.

**Transport and cost.** `POST https://stats.ghostdeck.dev/report.php`, JSON up to 4 KB, and the
header `X-GhostDeck-Pow` with a nonce such that `SHA-256(body + "\n" + nonce)` starts with at
least `powBits` zero bits (20 today, about half a second on a laptop, done once a week; checking
it costs the server one hash). The difficulty is announced in the signed summary, so it can be
raised without a release. There is no secret in the app: the proof of work, the duplicate check
and a server-side guard against sudden floods are the protection, and a report that lies about
its content is simply one more report in the counts.

**When it runs.** The tray checks at start, at consent, when the Statistics view opens and once an
hour whether this week's report is still due and whether the summary is older than six hours (ten
minutes from the view, the time the file may sit in the edge cache; the view's **Refresh** button
asks at once, at most every 20 seconds, and shows when the copy at hand was generated and when it
was last asked for). A failed fetch does not move the clock, so while the server has no file yet
(the days after a release) every check retries. The hourly check is what keeps a laptop that sleeps
instead of restarting reporting every week; a week GhostDeck was never running in is simply missing.

**The summary.** The app fetches `stats.signed.json`: `{v, alg, payload, sig}` where
the payload is the summary as base64 JSON and the signature is ECDSA P-256 over the payload bytes,
DER encoded, verified with the statistics public key compiled into the app
(`docs/stats-public-key.pem`, a different key from the model database's). A file that does not
verify never replaces the last good one, which lives as `stats.signed.json` in the settings
folder; the file is verified again on every load. The payload carries, for the latest published
week: active installs this week and the week before, the typical number of widgets, per widget
its share of dashboards, the change against the previous week, the average rating with the number
of votes (only from three votes) and the share per size, the ten most placed, the fastest rising,
26 weeks of active installs, and counts per country, language and board family (only values with
at least three installs, so a country with one user never points at that user).

**Where it shows.** The catalogue panel and the Catalogue view: the sort pills, a POPULAR badge on
the three most placed, the stars with the average and the votes, "in X % of dashboards". The
widget card: three tiles. The Statistics view: four headline tiles, the 26-week bars, the dot map
of the world (§86's canvas, `Core/WorldMap.cs`; the map data is a 2 degree grid of land cells
derived once from Natural Earth 1:110m, public domain, embedded as `data/worldmap.txt`), the
countries, languages and laptop models (the board family named through the model database). The
Community tile: the four headline numbers, and on 4x2 the bars. All of it only while the switch is
on; with it off the catalogue looks as before and the stars still offer to turn the statistics on.
`GhostDeck.exe --stats-demo` shows these views on a built-in sample summary, also in a running
instance, for a look before the server has a week worth showing.

**The country spotlight (Statistics view).** One country at a time is drawn white on the map and
lit in the countries list, with a label "name · count". The pointer chooses it: a row of the list
(the label then stands above the country, at the topmost dot over the dot nearest the middle of
the country's dots, `WorldMap.Anchor`), or the map itself (the label follows the pointer, as
before, and the row lights). With the pointer on neither, the spotlight walks the rows the list
shows, largest first and round again, a step every seven seconds (`SpotMs`), starting when the
entrance has finished. It is live-layer work only: a step invalidates the map and the countries
list and nothing else (about 1.3 ms at 100 %, 4.8 ms at 250 %, measured in the preview tool), the
timer stops when the canvas is not visible or another view is open, and a minimised window skips
the step.

The server (a small PHP service and the owner's panel) lives in two private repositories; its
public contract is this section: the report fields, the proof of work, and the signed summary.

## 88. The Dashboard in 1.45: widget settings, copies, layouts and files, history widgets

1.45 builds on §86 without changing its rules: one control, everything painted, a widget reads
no hardware of its own in a tick (the fan curve still asks for the model's curve tables once per
page, on a worker, as in 1.44) and writes only through the actions of `MainDeps`. What is new stands on one
change: **a widget's settings belong to its place in the layout, not to its type.**

**Settings in the layout.** A layout item (`Core/DashItem.cs`) has an optional map `Opt` next to
`Type`, `W` and `H`: a key and a short text, a whole number, yes/no or a list of short texts. An
item without the map has the defaults of the running version (the look of 1.44, but for the CPU
usage ring, which turns red from 90 % since 1.45), and a value equal to its default is not stored.
`Core/DashOptions.cs` is the only reader and it never trusts a value: a value of the wrong kind
reads as the default, a number is clamped to its range, a text goes through one rule
(`DashOptions.Clean`: no control characters, no halves of surrogate pairs, no characters that
change the direction of text or carry no text at all, composed to NFC, cut at 64 UTF-16 units).
The same rule runs where a text is typed, stored, written to a file and read back, so what is
stored can always be written and read the same. A key this version does not know is carried
along untouched. One widget keeps at most 24 settings and 2048 characters, a list at most 64
entries; settings read from `settings.json` are cleaned value by value (`DashOptions.Sanitized`:
what cannot be read or does not fit goes, the rest stays). Version 1.44 does not know `Opt` and
carries it in the item's extension data, so going back to the older exe keeps the settings.

**The settings card.** A widget declares what can be set on it as a list of `DashOptionDef`
(`UI/Dash/DashOptionDef.cs`): a colour (the default or one of a palette of twelve, stored by name,
so it follows the light and the dark theme), one of a few, a text, a number with a range, a
switch, a list to tick, and a colour that belongs to another field (a label's colour, a
threshold's colour) as a small button with the same palette in a drop-down. `Forms/WidgetSettingsCard.cs`
draws the card from that list, so a widget type needs no card of its own. The picture on the card
is the widget itself, painted by the same code as on the Dashboard with the settings being
edited; the Dashboard gets them on Save, in one repaint (a widget instance keeps its settings
for life, so changed settings are a new instance). *Defaults* removes the card's settings. An
empty text or number field means the default, shown in grey. The card never stores something
other than it shows: a pick of a list that does not fit what one widget keeps (by the number of
entries or by the room of its settings) stays in the card, which says so and neither saves nor
exports until it fits (`Storable`, `SettleOver`). A list with more lines than the screen has
room for goes on pages; a card still taller than the working area is drawn smaller
(`GhostCardForm`, down to 0.55 of its scale) and is kept inside the screen when its size changes.

| Widget | Settings (keys in `Opt`) | Sizes |
|---|---|---|
| CPU / GPU temperature | `color`, `dial` (`seg`, `arc`), `label`, `labelc`, two thresholds `warn1` / `warn2` with `warn1c` / `warn2c` (70 °C amber, 85 °C red unless set), `nowarn`, the scale `min` / `max` | 1x1, 2x2 |
| CPU / GPU fan | `color`, `dial`, `label`, `labelc`, the RPM line `rpm` and `rpmc` | 1x1, 2x2 |
| CPU usage | `color`, `dial`, `label`, `labelc`, one threshold `warn1` / `warn1c` (90 % red unless set), `nowarn` | 1x1, 2x2 |
| CPU clock | `unit` (`mhz`, `ghz`), `color`, `label`, `labelc` | 1x1, 2x1 |
| Profiles | `show` (which profiles) | one profile 1x1, 2x1; two 2x1, 2x2; more 4x1, 2x2 |
| Quick toggles | `show`, `color` | 2x1, 4x1; one switch 1x1, 2x1 |
| Scenes | `show` (scene ids), `view` (`list`, `tiles`, `buttons`), `label`, `labelc` | 2x1, 2x2, 1x1; tiles and buttons also 4x1 |
| Memory and disks | `show`, `color` | 2x1, 2x2; one row 1x1, 2x1 |
| Fan curve | `cpu`, `gpu`, `cpuc`, `gpuc`, `trail`, `trailc`, `label`, `labelc` | 2x2, 4x2 |
| Charge limit | `view` (`seg`, `bat`, `small`), `color`, `barc`, `limc`, `label`, `labelc` | 2x1; `small` 1x1 |
| Temperature / fan target / fan speed history | `range` (`5`, `15`, `30`, `60` minutes), `cpu`, `gpu`, `cpuc`, `gpuc`, `label`, `labelc` | 4x2, 2x2 |
| Community | none | 4x1, 4x2 |

**Sizes follow settings.** The sizes a widget allows can depend on its settings (Profiles with
one profile fits a cell, with four it needs four). When settings change so that the current size
is no longer allowed, the widget takes the nearest allowed one (`DashItem.Fit`), also when a
layout is read.

**Copies.** A type may stand any number of times within the bounds below. The canvas makes one instance per layout item,
so copies share no state; the tile menu has *Duplicate* (the same settings and size, right after
the original) and the catalogue adds one more of a type that is already there. The fan curve's
tables are read once per page for all its copies. The weekly report names a type once (§87).

**Bounds.** They guard against a damaged or hostile file, they are not limits a user meets: at
most 200 widgets, and at most 480 grid cells covered by all widgets together, counted on the
sizes the widgets really take (`DashRegistry.FittedCells`). A layout from a file over either
bound is refused; a hand-edited `settings.json` is trimmed from the end; adding, duplicating,
enlarging and a change of settings that needs a larger size are refused on a full Dashboard.

**Layouts and files.** *Layouts…* in edit mode (`Forms/DashLayoutsCard.cs`) keeps the layout of
the moment under a name (`DashboardSaved` in settings.json, up to twelve), loads one, deletes
one, writes the layout to a file and reads one; the layout a load replaced stays for one *Undo*.
A widget's settings card writes that widget's style to a file and loads one into the card, for a
widget of the same type. Both use one format (`Core/DashFile.cs`), described for users and for
anyone who writes such files in [DASHBOARD-FILES.md](DASHBOARD-FILES.md): data only, read whole
or not at all, every item rebuilt from checked values, nothing in it a path, a command or code.
A file is written through a temporary file next to the target and a swap. Export names are the
same in every language (`ghostdeck-dashboard_2026-11-11_14-05-09.json`,
`ghostdeck-widget-cpu-temp_...json`).

**History widgets.** `UI/Dash/Widgets/HistoryWidget.cs` is one class in three kinds
(`core.histTemps`, `core.histFans`, `core.histRpm`): the charts of Status → History as widgets.
They draw from `HwHistory`, the in-memory ring the tray poll fills every three seconds for as
long as the app runs (sixty minutes, never on disk), so a widget reads no hardware and adds no
read to any tick. `HwHistory.Version` goes up under the buffer's lock together with the sample,
and a widget takes the samples and their version from one look (`Window(span, out version)`),
so it repaints exactly when there is a sample it has not drawn. A reading that is missing (a
sleeping graphics card), a pause in the samples and time running back are gaps in the line; a
sample later than now is left out. With the cursor over the plot the widget shows the nearest
sample: a dashed line, a dot on each line and a bubble with the time and the values. That is a
part of the widget contract new in 1.45: `IDashWidget.FollowsPointer` and `PaintPointer`; the
canvas repaints such a widget as the cursor moves in it and calls `PaintPointer` after the live
layer, never in edit mode.

**The catalogue's two groups.** The side panel and the Catalogue view list the types that are not
on the Dashboard first, under a caption with their number, then the ones already there (a badge
with a tick and the number of copies, an outlined Add button). The groups are settled when the
catalogue opens, when the sort changes, when a whole layout is replaced and when the last copy of
a type is removed, and they do not change on Add: a row that jumped to the other group would put
another type under the cursor. What the catalogue lists can change under it (the statistics are
turned on from a rating and the Community tile joins, a summary arrives with the sort pills, the
language changes), so the canvas measures the height it needs on every rebuild and tells the page
when that differs from the height it has (`DashCanvas.TellHeight`); no caller has to remember to.

**Memory and painting.** In 1.44 the static layer was a picture of the whole canvas, and the
canvas is as tall as its content. Since 1.45 the canvas keeps pictures sized by the window, not
by the layout: the static layer for a band around the visible part, and one frame it composes
every paint in (RENDERING.md §13). A mouse message carries 16 bits of position, so on a canvas
taller than 32 767 px the position is restored from the message and the place of the visible part
(`DashCanvas.Unwrap`).

**Refresh and columns.** `DashRefreshMs` is 1500, 3000 or 5000 (edit mode), the interval of the
page's tick. `DashColumns` is 8 on a new installation; a settings file that states the field
keeps what it says (0 = automatic), and a full copy of the settings that does not state it (from
before 1.44) leaves the choice alone when imported (`DashColumnsStated`).

**A settings file that cannot be written.** `AppSettings.Save` raises `SaveFailed` with the
system's reason once per run of failures, counted from the moment a listener heard it: the app
saves while it starts, before it can show a card, and such a failure is kept and announced when
the tray asks (`TellPendingSaveFailure`). The tray shows a card; an announcement that arrives
after a save worked is dropped (`SaveFailing`), and nothing is shown once the app is closing.

**How it is tested.** Outside the app: `DOC/tools/dashfile-test` (the file reader and the
settings against hostile and broken input, 592 checks and 300 000 randomly damaged files, none of
which may throw or break a limit). On the real canvas, in the preview tool: `-15` (every settings
card), `-16` (layouts, files, bounds, cards on low screens, the history widgets, the catalogue),
`-17` (the band, the frame and the mouse on a tall canvas); the default layout is compared pixel
for pixel with 1.44.

## 89. Processor package power from the Energy Meter counters (1.46, roadmap #116)

**Source.** Modern processors account for their own energy (Intel RAPL, AMD's equivalent) and
Windows publishes that accounting as the **Energy Meter** performance counter set: one instance
per domain, with `Power`, `Energy` and `Time` counters. `Perf` adds `\Energy Meter(*)\Power`
through the English-name PDH API like its other counters (§21: PDH is Task Manager's source, no
kernel driver, nothing an anti-cheat objects to) and reads it in the same throttled `Tick`.
The instance names come from the firmware: on the GE78HX (i9-13950HX) `RAPL_Package0_PKG`,
`RAPL_Package0_PP0` (the cores), `RAPL_Package0_PP1` (the integrated graphics) and
`RAPL_Package0_DRAM`. The `Power` counter is in **milliwatts**: the package instance read
22 842 at a light load on 12 November 2026 (22.8 W), PP0 18 806, PP1 7, DRAM 0. On a Polish
Windows the set is listed as "Miernik energii", which is why the English-name API matters.

**What is shown.** `Perf.CpuWatts()` is the sum of the package domains (`PKG` / `Package` in the
instance name, so a two-socket machine adds up), in watts to one decimal, and -1 when the
counter set is absent or holds no package instance. The core, graphics and memory domains are
parts of the package and are left out, so nothing counts twice; `_Total` and `PSYS` (the
platform domain, where a firmware exposes it) are skipped too. A value outside 0.5-1000 W is not
a processor and is dropped. The package is the whole chip and is exactly what a power profile
caps, which makes the figure the direct reading the power test lacked: its steady-state table
has a **CPU W** column (and the per-second samples a last column) since 1.46, "--" on a
processor without the counters.

**Where.** Status: a third wide box under the graphics clock and the battery time, with a help
dot (`st_cpu_power_tip`); the box exists only while the reading does, so Status never shows
"CPU power: -", and the right column's height follows the number of boxes. The overlay: the
*CPU power* row (`OverlayMetric.CpuWatts`, bit 20), listed in Settings → Gaming only on
processors with the counters and off by default. The Dashboard: the `core.cpuPower` widget
(1x1 and 2x1, the CPU clock widget's layout with "W" as the unit), available on the same
condition; the panel's `WIDGET_NAMES` carries the key. `--status` and the running app's status
JSON: `cpuWatts` (number, one decimal) or `null`.

**Not done, deliberately.** No history widget or Status chart yet (a column in `HwHistory`
would be the step). No graphics-card power: NVIDIA's `nvml.dll` offers it on their cards and is
present on the GE78HX, but it is vendor-specific and needs its own entry point handling; it is
the natural follow-up once owners report the processor figure as sound. The reading has not yet
been compared with a monitoring tool on the same machine at the same moment; the FAQ says the
figures should agree within a watt or two, which is what the shared source implies, not what
was measured. What was checked on the GE78HX: 21-23 W at a light load and 249 W while a build
ran every core, which is where this processor's limits lie.

**The widget's three looks.** `core.cpuPower` has a *Look* setting (`look`): **Number** (the CPU
clock widget's layout, the value large with "W" under it), **Dial** (the Status ring, segmented or
continuous by the `dial` setting, lit to the value's share of a scale, the value and "W" inside)
and **Trail**, the history widgets' chart (§88) for the watts: the title with the value of now
beside it, a scale in watts on the left with grid lines (4, 5, 3 or 2 steps, whichever divides the
scale into whole watts), the time under the plot, the trail as a filled line, and **the reading at
the cursor** - a dashed line at the point nearest to the cursor's moment, a dot, and a bubble with
the time and the watts (`FollowsPointer` / `PaintPointer`, as the history widgets). A *Range*
setting (`range`) picks **2, 5, 15 or 30 minutes** in view. In a 1x1 cell the trail is compact:
the value and the line alone, no scale. The dial and the trail share a *Scale* setting (`scale`):
45 / 65 / 100 / 150 / 200 / 250 W, or **Auto**, the highest value in the window in view (two
minutes for the dial) rounded up to the next 25 W, so an idle laptop is not a sliver on a 250 W
dial and a load does not run off the top. The trail is `Perf.CpuWattsTrail()`: `Tick` keeps every
reading of the last half hour in a list behind the counter lock (one point per tick that had a
value, up to ~2500 points, in memory only), the widget takes the window it shows, scales it into
its chart and repaints when a point was added. `Tick` only runs when Perf is read, and the Status
page, the overlay and the Dashboard read it only while they are on screen, so the tray's 3-second
hardware poll (`TrayContext.SampleHw`, the loop that feeds `HwHistory`) ticks Perf once per poll as
well: the trail then fills for as long as the app runs, like the history widgets' data, and opening
the Dashboard after half an hour shows the half hour rather than a line that starts at that moment. The dial style rides in the weekly statistics like
the rings' (`StyleDial`), the colour as `color`. Sizes 1x1, 2x1 and 2x2; the preview tool renders
the looks with `DASHLAYOUT="core.cpuPower{look=trail;scale=100;range=5}:2x1,..."` and
`WATTSTRAIL=<minutes>` for a made-up trail.

| | |
|:---:|:---:|
| ![The CPU power widget in its three looks](images/cpu_power_widgets.png) | ![The CPU power box on Status](images/status_cpu_power.png) |
| The widget: number, dial and trail in 1x1, then the arc dial at 150 W in 2x2, the trail at 100 W and the number in 2x1 (the trail is the preview tool's made-up two minutes) | Status: the box under the battery time, with the help dot |

## 90. Fan Boost until cooled, actions on the temperature card, automation pause, scenes as a file, History as a picture (1.47)

Five small features that share one property: none adds a hardware read or a new kind of write.
Each uses a reading the app already takes or a write it already made.

### 90.1 Fan Boost off once the laptop has cooled (roadmap #37)

`AppSettings.FanBoostUntilTemp` (°C, 0 = off; Settings → Power, 55 to 80 °C). While Fan Boost is
on, every hardware sample of the 3 s poll (`SampleHw`, the same sample the History and the
temperature alert use) goes to `TrayContext.OnBoostCoolSample`:

- the value judged is the hotter of CPU and GPU; a sample without a reading is skipped;
- at or above the target the count starts again;
- Fan Boost has to have run for 30 s (`BoostCoolMinMs`), so a boost switched on while the laptop
  is already cool is not ended at once;
- three samples in a row below the target (about 10 s) end it: `SetCoolerBoostState(false, auto: true)`,
  the same call the timer makes, with its own line for the toast and the change history
  ("Cooled to N °C - back to the profile's fans").

The auto-off timer (`FanBoostSeconds`) runs beside it unchanged and is the upper limit when both
are set; with the timer on *Never*, Fan Boost runs for as long as the laptop stays above the
target, which is the intended use while a game is running. Nothing is checked during a composed
EC operation (`_ecBusy`), like the timer. No Fan Boost register exists on the backup WMI path,
so the rule has nothing to act on there.

**Switching off and the fan mode.** `Ec.SetCoolerBoost` says whether it changed the bit. Clearing
the bit does not always bring the fans down: the firmware keeps them at full speed until the fan
mode is written again, so a switch-off that did clear the bit writes the fan mode back (the app:
the mode it read before the boost, unless a profile or a curve was set while the boost ran, then that
one: `_fanBoostMark` holds the register's write count at the start of the boost, and when
`Ec.WritesTo` has moved since, `Ec.LastWriteTo` is the mode that counts; the one-shot command line, which has no such memory: the mode
the controller holds at that moment, so a custom curve stays a custom curve). A switch-off that
finds Fan Boost off already writes nothing. When the mode could not be written, it stays owed
(`_fanRestoreDue`) and is tried again by the timer and by the samples above, up to six times,
then given up with a line in the change history. A fan mode set on purpose in between (a profile,
a curve switched on in the editor, the stock fans) settles the debt: the owed mode is out of date
and is dropped. This is decided in one place for every path: `Ec.WritesTo(register)` counts the
writes to a register that went through in this run (the write and its count are one step under
the lock every write takes), the count is noted before the attempt that fails (`_fanRestoreMark`),
and an owed mode whose register has been written since is not written (`DropStaleFanRestore`).
The retry itself looks at the count and writes in one step (`Ec.SetFanModeIfUnchanged`), so a
setting made from another thread cannot land between the look and the write. A profile whose
recipe failed half way through after it had set the fan mode is covered the same way. What the
count cannot know: a write the controller took although the call reported a failure. The command line's answer says what happened: "fan boost: on",
"already on", or the reason it failed; "on" only when this call changed the bit (`Ec.SetCoolerBoost`
reads and writes in one step and says so), not when something else brought it to the asked state
a moment before; "(auto-off in N s)" only when a timer was set for it. The paths after a failed
write and the one-shot switch-off were read from the code and not tried on a laptop; whether the
controller keeps the fan mode it had before the boost while the boost runs was not measured.
A profile that another program sets during the boost is noticed by the poll (`SyncProfileFromEc`), and the fan mode it
wrote is then the one to go back to. A fan mode changed from outside without a profile change is not noticed while the
boost runs. A game's scene switches the boost on only when the mode it takes the place of could be read (`needMode`,
§92.4).

The row's label carries a help dot (`CardSection.AddRow(label, control, help)`, the "?" right
after the label, so the list keeps its column). Its bubble says what "cooled" means: both the
processor and the graphics card are watched, the 30 s minimum, and the timer as the upper limit.

![Settings, Power: the timer and the rule under it](images/fan_boost_cooled.png)

### 90.2 The temperature card's buttons (roadmap #50)

The alert card (`ShowThermalCard`) is the plain `GhostCardForm` with its two buttons given a
job. *Turn on Fan Boost* is offered when the model is writable, not on the backup path and Fan
Boost is off; *Switch to Silent* when the model is writable and Silent is not the active
profile. With both, the accent button is Fan Boost and the second button Silent; with one, the
second button is *Later*; with neither, the card is the acknowledge-only message it was. The
second button's action is `GhostCardForm.LaterAction`, a plain property, so a message card needs
no subclass for it. Both actions run the same calls as a click in the tray menu
(`SetCoolerBoostState(true)`, `SetProfile(Silent)`), are logged as such, and check the state
again when clicked, since a card can stay on screen for a while. The card is shown without
taking the focus, as before.

![The temperature card with its two buttons](images/thermal_card_actions.png)

### 90.3 Automation pause (roadmap #75)

`AppSettings.AutomationPausedUntil` (`DateTime`, `MinValue` = not paused). While it lies in the
future, `Poll` skips `CheckBatteryRules` and `CheckSchedule`, and the two other callers of
`CheckSchedule` (startup, after wake) skip it too. Everything else keeps running: the AC /
battery profile switch, the alerts, travel mode, Fan Boost's rules.

When the time has passed (`CheckAutomationPause`, every poll, so also right after a start or a
wake) or the user presses *Resume now*, `EndAutomationPause`:

1. clears the date and saves;
2. resets the battery rules' baseline (`_lastBattPct = -1`), so a threshold crossed during the
   pause does not fire late; the rules are edge-triggered and act on the next crossing;
3. calls `CheckSchedule(applyNow: true)`: the window that is running now is applied, exactly as
   at startup;
4. writes one line to the change history, and shows a card when the pause ended on its own.

The pause is machine state, like travel mode: a settings import does not carry it over. The
card (Settings → Automation, `BuildPause`) offers 2 hours, until tomorrow 8:00, 3 / 7 / 14 / 30
days and a number of days of the user's own (1 to 365); while a pause runs it shows the end
time and *Resume now*. `MainDeps.PauseAutomation` is the page's one call into the tray context.

The card opens with an amber note, *What the pause does*, in three lines: what is paused, what
keeps working (temperature alerts, the profile switch on AC / battery, travel mode, Fan Boost)
and what happens when it ends. The note is `UI/Controls/NoteBox.cs`: one drawn control with the
look of the *Restore Windows settings* block of the Windows power card (amber rail, tinted
surface, title in the text colour, lines in amber), which takes the card's width and sets its own
height from the wrapped text. Any card that has to say what its action does can use it.

| Before | While a pause runs |
|---|---|
| ![The automation pause card: a length and the Pause button](images/automation_pause.png) | ![The card while a pause runs: the end time and Resume now](images/automation_paused.png) |

### 90.4 Scenes as a file (roadmap #48)

`SceneFile` (`Core/Scene.cs`). The file is JSON with an envelope, `{ "app": "GhostDeck",
"kind": "scenes", "version": 1, "scenes": [ ... ] }`; unset scene fields are left out. A text
without `kind: scenes` is not a scenes file and is refused, a settings export included.

Import never replaces anything; it returns scenes to add. On the way in every scene:

- gets a new id, so it cannot collide with a scene here and no hotkey follows it (hotkeys are
  stored by scene id on the computer they were bound on);
- gets a free name ("Gaming (2)"), trimmed and at most 60 characters; a nameless scene is dropped;
- is held to the ranges `AppSettings` keeps for its own scenes (backlight 0-3, a managed charge
  limit, refresh rate, brightness, a real profile name, a True Color profile id);
- loses what belongs to the computer it came from: `RefreshTarget` (the display the rate was
  picked for; without it the rate applies as on older scenes), a fan-curve preset or a crosshair
  preset whose name does not exist here.

A file holds at most 50 scenes and 512 KB. The Scenarios tab has *Import…* and *Export…* (all
scenes); a scene card's right-click menu exports that one scene. A file that holds no scenes is
answered with a GhostDeck card.

![The scene cards with Add scene, Import and Export under them](images/scenes_import_export.png)

### 90.5 The History charts as a PNG (roadmap #46)

`StatusPage.ComposeHistoryPng` draws the chart cards with the very method the page uses
(`DrawHistoryCharts`, shared with `RenderHistory`) onto a bitmap as wide as the page, in the
current theme and time range, under one caption line: app version, model, firmware, date and
time, range. The caption wraps on a narrow window. The bitmap is 24-bit: the charts' text is
drawn through GDI (`TextRenderer`), which leaves the alpha channel of a 32-bit bitmap at zero,
and the saved picture would have holes where the text is. The page's hit-test list for the
cursor readout (`_histPlots`) is put back after the drawing, because the drawing adds to it.

| The button | The saved picture |
|---|---|
| ![Status, History: PNG next to Export](images/history_png_button.png) | ![A saved History picture](images/history_png_export.png) |

All six changes of this release on one sheet:

![The six small things of 1.47 on one sheet](images/v147_six_things_sheet.png)

**Checking.** Preview tool, mode `novbatch`: both forms of the temperature card, the History
picture in both themes from synthetic samples, and a console run of the scenes file (round trip,
what import drops, three texts that must be refused).

---

## 91. Disk writes: how much is written to each drive, and by what (Status → Disks, 1.48)

The sixth view of the Status page answers two questions: how much is being written to each
physical drive, and which folders, files and programs the bytes go to. The first is always on and
costs next to nothing. The second is a switch on the page, off by default, because it runs a
kernel trace session.

### 91.1 Two sources

**The drive's own counter (always).** Every 3 s (`SampleMs`) the worker thread asks each
`\\.\PhysicalDriveN` for `IOCTL_DISK_PERFORMANCE` and takes the growth of `BytesWritten`. The first
reading after a start counts as zero. The growth goes into three stores per drive: a ring of 60
minutes (the line on the card, "Last hour"), hours for seven days, and days for thirty days. The
rate shown is the growth over the time that really passed between two readings that worked. Once
an hour, and when a drive appears, the NVMe health page is read
(`IOCTL_STORAGE_QUERY_PROPERTY`, protocol-specific, log page 2): data units written since new and
the drive's "percentage used". Every offset a driver reports is checked against the number of
bytes it returned before anything is read from there.

**The kernel session (with the switch on).** A real-time ETW session named `GhostDeck-DiskIo`, in
system-logger mode with an identifier of its own, so it does not take the single "NT Kernel
Logger". It has two modes:

- *light*: `DISK_IO | DISK_FILE_IO`. Every disk write arrives with the disk number, the size and a
  file key.
- *full*: light plus `FILE_IO_INIT` (which process asks to write to a file) and `REGISTRY`. A full
  window lasts 30 s and opens at most every five minutes, only while a file that wrote at least
  16 MB in the last hour has no program yet, or (at most every 15 minutes) while a registry hive's
  log keeps growing.

Windows names a file only when it is opened, deleted, or listed. Files that were open before the
session started are listed once: when the session stops. So the session is stopped and started
again ("restart") to learn names: 15 s after the first start, then when 64 MB wait for a name (a
minute apart at most), when 8 MB wait (five minutes apart), or every ten minutes. Bytes whose file
is not named yet wait under their file key, kept apart by the day and the five-minute cell they
were written in, and are booked there when the name arrives: a key written before and after
midnight is split by day, and a part that has left the last hour by then counts for its day only.
What still has no name when the session stops is booked as "written under no name"; a write with
no file behind it goes there at once, on its own disk.

Only the event layouts that were read from real events (Windows 11, build 26300) are decoded:
8-byte pointers in the data, `DiskIo` and `FileIo` in versions 2 and 3, the registry in version 2.
Any other record of these providers is counted and left alone. The callback never lets an
exception out. Every session has a number, checked again inside every lock that changes the
books and moved on under that lock: a callback that was waiting for the lock cannot write after
its session was declared over.

The session is stopped by its own handle. By name, only a session that answers a query with
GhostDeck's identifier is stopped: one an earlier run left behind, or the session of this run
after a stop by handle was refused. Closing the app gives the consumer 2 s; the window waits for
the worker 8 s at most.

### 91.2 The books

Every byte of a disk write is credited to one record:

| Record | What it is |
| --- | --- |
| a file, by its disk and its path | a file known by name, with the program seen writing to it |
| `folder\*` | a folder's files that are no longer kept one by one |
| `?` per disk | the file system's own small files that left the list, and writes under no name |
| `*` per disk | folder sums that left the list |

The list holds 4000 records in memory (`MaxFiles`). When it is full, the smallest files move into
their folder's sum, so a folder's total holds. Every record carries its disk in its key, so the
same path on a drive that took over a number (and a letter) is that drive's own record. A disk's
rows therefore add up to that disk's own counter; what the counter has beyond them is shown as
"Not assigned to any file", and files counted above the counter are shown as such.

**The folder of a file** (`DiskWrites.GroupOf`) is three folders below the drive as a rule
(`C:\ProgramData\NVIDIA Corporation\nvtopps`). A user's `AppData` goes down to the program's own
folder (`...\AppData\Roaming\Opera Software`), a Store app to its package, a Steam library to the
folder under `steamapps` and, for installed games, to the game. The file system's own files
(`$LogFile`, `$Mft`, `System Volume Information`, the page file) are one group, the registry's
hive files another.

**Programs.** A program is attached to a file in a full window, from the process that asked to
write to it; process 4 (Windows flushing someone else's data) names a file only when nobody else
does. A folder's programs are shares of all the folder's bytes, shown with the share no program
is known for, so a program seen on a small part of the bytes does not read as the folder's author.

**The registry.** A hive's log file is written by Windows for whoever changes the registry, so
the file events never name the cause. In a full window the registry's own events do: set value,
delete value and delete key are counted per hive and program, with the key written to most. A
change that Windows refused is not counted. The shares are from those short samples, not a full
measurement, and the card says so.

**Which drive.** Windows numbers drives anew at every start, and a USB drive's number goes to the
next one plugged in. A drive is therefore known by its identity (model, serial number, size), and
the history follows the drive: `Reconcile` runs at the start and once a minute, moves a known
drive's history, its files, the files still open and the bytes still waiting for a name to its
new number, and gives a drive that is not connected a number of GhostDeck's own (1000 and up).
Such a drive has no card and keeps its history until it comes back or its thirty days are over.
History goes to another number only when a serial number is part of the identity; a model and a
size alone do not tell two drives apart.

### 91.3 Time: ranges, the current file, the archive

| Range | Read from |
| --- | --- |
| Hour | rings: 60 one-minute cells per drive, 12 five-minute cells per file |
| Today, 7 days, 30 days | day buckets in the current file (and the archive, in the one case a range this short reaches back to the archive's marker: after the clock was set back) |
| Year, All time | the days up to the archive's marker from the archive, the days after it from the current file |

"Seven days" is today and the six days before it, for the drives' totals and the files' alike;
"thirty days" is today and the 29 before it.

**The current file**, `%AppData%\GhostDeck\disk-writes.json`, is written whole every ten minutes
and when the app closes. That is why it holds thirty days and no more: its size, times six, is
what the feature itself writes per hour. It keeps, per drive, the hours of seven days, the days of
thirty, the minutes of the last hour and the drive's identity; the 600 largest files one by one
with their program, their days and their last-hour cells; up to 300 folder sums; the per-disk
sums; and up to 200 pairs of hive and program with three keys each.

**The archive**, `%AppData%\GhostDeck\disk-writes-archive\YYYY-MM.json`, has no time limit. It
holds, per day, each drive's total with the drive's identity, and per drive its 60 largest folders
with up to three programs each; the rest of the day is one sum. No single files.

**A day is in one place.** The current file has every day after a marker (`ArchThrough`, the last
day the archive speaks for), the archive every day up to it. A day moves when it leaves the
thirty kept in detail (`ArchiveOldDays`, on the worker: at the start, when the day changes, and
with every save): it is written into its month's file, and only when that worked does the marker
pass it and the list let it go, in one step under the lock a "Delete" needs. Every reader (the
view, the totals, the programs, the bars moved back by weeks, the first day, the CSV) takes what
the list has of its range and adds the archive's days up to the marker (`Through`) whenever the
range starts on or before it (`Deep`): always for Year and All time, and for a shorter range only
after the clock was set back, when the first of its days is in the archive alone. `Through` is
the marker as it stands, whatever today's date is, so a day that has moved stays the archive's
and stays in every range that covers it. The two never hold the same figures: the list lets a
moved day go in the step that moves the marker, and a file that is read drops such days at once
(`Fill` ends with `Prune`). What the list can still hold of a day the archive has is only what
was written on it afterwards, under a clock set back, and that is added, not a copy.
The list lets a day go only when the marker has passed it and it is not one of the thirty days by
today's clock (`Moved`): what is written under a clock set far back is kept, and so is the record
of a drive that is not connected while it has such a day. The current file says
how its marker is meant (`ArchV` 2); a file without it is of a test build that copied a day to
the archive the morning after: when it is read, its marker steps back to the last day before the
thirty, and before the first day that build still owed the archive (`ArchDirty`).

**The order of a pass.** All of it is one step under `_archIoLock`, the lock a "Delete" needs:
1. the list is saved as it is, and the picture of the days to move is taken in the same look at
   the list (`SaveNow` with `Picture`); the spare copy is made anew from that file. A list that
   cannot be saved moves nothing;
2. the months' files are written from the picture;
3. the marker passes the days and the list lets them go;
4. the list is saved again, now without those days (`_passSaved` tells the worker not to save it
   once more).

Because of step 1 the list's file never says less of a day than the month's file written from
that picture. An app that ends between steps 2 and 4 starts from a list that still has the days
and the old marker, does the pass again and writes the same day, never an older one over a newer
one. Steps 2 to 4 are in one lock, so no "Delete" runs between the writing of a month and the
save that says the list has let its days go. If the save of step 4 fails, the list's file is
behind the marker (`_savedMarker`): the next save puts it right, and "Delete" of a month saves
the list first (below).

A day moves only as the picture of it was. Before the marker moves the pass looks at the list
again (`DayMarks`: one number per day made of each drive's figure and identity and each file's
bytes, path and program): a day that was booked on meanwhile, or whose file got its program
meanwhile, does not move; the marker stops before it and the next pass writes that day again as
it is then.

What this rules out by construction: there are no two copies of a day to keep alike. A name that
arrives after midnight (§91.2) finds its day still in the list, for thirty days. While a month is
being written, readers go on taking its days from the list; from the moment the marker moves they
take them from the archive, never from both and never from neither. A month's file may hold a day
after the marker (the app ended between the write and the save of the list, or the file is of a
test build that copied a day the next morning): the list speaks for that day, and the next pass
writes the same day over itself, drive by drive (`KeepOthers`): what the picture has of a drive
takes the place of what stood there, a drive the picture has nothing of keeps what was stored,
and when its number is another drive's in the picture it keeps it under a number of its own. "The
same drive" is one that says the same of itself under the same number, or a stored entry that
says nothing (a day written before identities were kept). A stored drive that named itself is not
replaced by one that says nothing, with one exception: when that one holds the very same figures
(the drive's total and every folder, to the byte), it is the same day of the same drive written
once more by a drive that did not describe itself this time, and the entry keeps the name it had.

**A month that cannot be read is never replaced.** `ReadArchive` tells three cases apart: the
file is not there (a new one may be started), it was read, or it is there and cannot be read (in
use, damaged, written by a newer version). In the last case the file is left as it is and the
pass ends there: its days and the days after them stay in the list, are counted from the list,
and are tried again with every save. After sixty days (`ArchiveOwedDays`) such a day is given up,
so the list does not grow without end; the test log says so. A sum made while a month could not
be read is given but not kept, so the next question reads again.

**Deleting.** A pass of the archiver and a "Delete" share one lock (`_archIoLock`), each from its
first step to its last; the order of the locks is `_archIoLock`, then `_saveLock`, then the
engine's lock.
- A month: what its file held is gone for good, because nothing in the list can write it again.
  For that the list goes first. The days of that month the list still has from before the last
  thirty (days the archive could not take yet) are part of the month and go with it; and when the
  list was changed by that, or its file on the disk is behind the marker, the list is saved
  before the month's file is deleted. If that save fails, the month is not deleted and `Clear`
  says so. A month is its file and what an interrupted write left beside it (`.json.tmp`), also
  when only that is there: `Stored` lists it and "Delete" removes it. Days of that month that are
  still inside the last thirty were never in the file: they are part of "current" and move to
  the month's file when their time comes.
- "Current": the list is emptied and its file written in one step, then the spare copy, a damaged
  file set aside (below) and what an interrupted write left beside them (`.tmp`) are deleted. A
  hold on the history (below) ends only when that write worked; a write that failed leaves the
  file held as it was. A "Delete" that runs while the file is still being read at the start wins:
  the reading counts the deletions (`_clears`) before it opens the file and again before the
  file's content goes into the list, and does not use what it read when one ran in between.

**The spare copy.** The current file is the only place the last thirty days are in, so:
- every file is written beside its place, flushed to the disk and moved into it (`WriteWhole`):
  a file is not changed in place, so it is the old one or the new one. This is one file at a time;
  the month's file, the current file and the copy are not one transaction;
- after a save the file is read back from the disk and, when it reads as a history file, copied to
  `disk-writes.backup.json` (`SpareCopy`): when the copy is not of today, and whenever its marker
  is not the current one. A copy from before days moved to the archive still has those days in its
  list, and reading it back would write them into the archive once more, over what is there or
  over a month deleted since; so the copy is made anew before days are written to the archive
  and right after every move (both saves are part of the pass), and a copy that is behind and
  cannot be made anew is deleted: none is better than one that would undo the archive. When the
  file just written does not read back, the copy of before is left alone, whatever its marker:
  it may be the only history that reads.

**Reading the file at the start** (`Load`, `LoadFrom`, `Parse`). What counts as a history file is
checked, not assumed: an object with `V` and the list of disks; an empty object is not an empty
history. "Not there" is what the opening of the file itself says (the same for a month's file,
`ReadArchive`): a check beforehand answers "no" also for a file that could not be looked at.
- Not a history file (cut off, empty): moved to `disk-writes.damaged.json` (one is kept) and the
  spare copy is read in its place; so is the spare copy when the file is not there.
- In use by another program: asked for again for up to thirty seconds (this is the worker's first
  step; an app that is being closed, by Windows or by "Exit", stops asking at its next try and
  goes straight to its way out). Still in use then, or written by another version (`V` other than 1): it is a good file
  this run cannot read. Nothing is read in its place and **nothing is written to the history in
  this run** (`DiskWrites.HistoryHold`, "busy" or "version"): no save, no spare copy, no move to
  the archive. The counting goes on in memory, and the view says in an amber line why it will not
  be kept (`dw_hold_busy`, `dw_hold_version`). The same holds for a file that is not a history
  file and cannot be moved aside, and for a spare copy that is in use or of another version when
  it is the one to read. Deleting the current history in the view ends the hold, once the file
  was replaced: that is a wish to replace the file.

![The view when the history file could not be read at the start: an amber line says nothing is saved in this run](images/disks_history_hold.png)

A history file that is cut off or gone therefore costs what was written since the last copy: a
day at most while the copy can be made. The engine takes no backup of the archive's months: they
are written when a day moves and read only after that. What is not covered: the copy that is
behind could neither be made anew nor deleted, and the history file is damaged before the next
save; a month deleted in that state can come back.

**Every drive of a day carries its identity** in the archive, also when the drive's own counter
showed nothing that day and only file bytes were counted. A number of an archived day goes to one
drive at most (`NumberOn`, `Claims`). A drive with a serial number is found by its identity, under
whatever number it had, and never takes a day's figures on its number alone. A drive without a
serial number says only "this model, this size", and two such drives say the same: it is found
under its own number, when the day does not name another drive there, and is not looked for under
another number. Two drives of one model without serial numbers are therefore two drives in the
archive as well; one of them under a new number shows its earlier days as "(not connected)".

**Drives that are gone.** A drive that is not connected keeps its record, without a card, until
the archive has every one of its days (thirty days on): until then the list is the only place
they are in. What the archive holds of a drive the engine does not know now still counts in the
programs of Year and All time and has its rows in the CSV, named by its model and "(not
connected)" (`ArchiveSums`). The per-drive list shows connected drives only.

### 91.4 The view

One card per drive: the rate now and the drive's temperature, the last hour as a line with its caption and its highest
minute, the last hour / today / since new, seven days as bars, the drive's wear, and a sentence on
the endurance left. Under the cards a line says what the three colours of a day's figure mean:
up to 30 GB, 30 to 100 GB, above (`DayTypicalBytes`, `DayHighBytes`). These are levels of "how
much", not a verdict on the drive.

![Status → Disks: a card per drive, the legend of the levels, the average day, the last seven days hour by hour](images/disks_view.png)

![The same view in the light theme](images/disks_view_light.png)

After 1.48 six parts were added, numbered in this picture: the week against the one before (1),
the record day (2), the average day (3), who writes to each drive (4), the "new" mark in the list
of programs (5) and the single files written to most (6). They are read from the history that was
there already; nothing more is counted or stored for them.

![The six parts added after 1.48, each with a number and a frame](images/disks_new_parts.png)

1.50 added to the view the temperature, the week map and the button that makes a picture or a text of
it, all three below; to the alert the limit for a whole disk (§91.5); and outside the view the weekly
card (§91.9) and the writes in the gaming overlay and in the report after a game (§91.10).

The main parts of the view and its three Dashboard widgets (§91.6) on one sheet:

![Eight pictures on one sheet: the drives, the week map, the average day, the widgets, the programs, who writes, the single files, one week back](images/disks_overview.png)

**The temperature** (`DrawDiskTemp`) stands at the card's right edge on the line of "writing now": a
drive warms up when it is written to, so the two are read together. It is the reading the Status
rings use (`Perf.DiskTemp`, by the number Windows gives the drive), taken from what is already in
memory, so the view waits for no drive. Amber from 70 °C, as for the drives in the other views. A
drive that reports none has nothing there. Where the word "temperature" would run into the rate (a
narrow card, a long language), the figure stands alone.

**The bars** show seven days, the newest last. Two arrows in their caption move the window by
seven days at a time; the caption then names the days ("16.11 - 22.11", with the year when it is not
this one: "23.12 - 29.12.2026"), and "Today" brings the window back in one click. Where the buttons
leave too little room for the words, the days stand there alone. The last thirty days come from the
current file, older days from the archive (`DiskWrites.Daily` with `back`); the left arrow stops at the
first day ever counted (`FirstDay`).

The arrows, "Today" and the camera in the card's corner (below) are painted buttons
(`UI/StatusDisksButtons.cs`): a rounded frame with an open arrow with round ends in it. They are part
of the card's drawing, so a refresh leaves them where the card is. An arrow with no week behind it
keeps its place, faint and without a fill. The one under the pointer is painted once more, in the
accent colour, over the canvas buffer: moving the pointer repaints that one small rectangle, not the
page.

![A drive's card with the pointer on the left arrow, the camera in the corner, and the row of buttons under the cards](images/disks_card_buttons.png)

![The bars one week back: the caption names the days, "Today" brings the window back](images/disks_week_back.png)

With more than one drive, a switch under the cards says whose week an arrow moves
(`AppSettings.DiskWeeksTogether`, on by default): every drive's, so the same week is compared, or
only the drive whose arrow was clicked. Together, the drives share one position
(`_diskWeekShared`), so a drive plugged in later shows the same week at once, and the left arrow
stops at the first day any drive has. Apart, each drive has its own (`_diskWeekBack`, drive number
→ weeks back) and its own first day (`DiskWrites.FirstDay(disk)`); a position belongs to a drive,
so another drive that takes the number starts on the current week. Flipping the switch keeps the
picture: together starts from the week the first drive shows, apart from the week they shared.

A change of week slides (`MoveDiskWeek`, 280 ms, ease-out): the bars of the week left behind move
out and the new ones move in, towards the right when going back in time. The page's buffer is
rendered with the new week at once; while the slide runs, the canvas paints the moving bars over
the buffer (`DrawDiskAnim`, called from the canvas' `OnPaint` like the History cursor), and a
15 ms timer invalidates only the bars' rectangles. A frame is therefore one small rectangle, not
a render of the page. The scale goes from the one week's to the other's during the slide, so the
two dashed marks glide. The moving figures and dates are drawn with
`TextFormatFlags.PreserveGraphicsClipping` inside a clip of the bars' area (RENDERING §5.1). No
slide when Windows has its interface animations off (`SystemInformation.UIEffectsEnabled`).

![A frame in the middle of the slide between two weeks](images/disks_week_slide.png)

**Under the bars** stand two figures (`DrawDiskFacts`).

- *The week against the one before* (`DiskWeekChange`): the seven days on the bars against the
  seven before them, in percent. Whole days only: on the current week today is not over, so the
  seven days up to yesterday are compared with the seven before those. A week further back is
  compared as it stands. Less is green, more is amber; the colour says which way it went, not
  whether it is a lot. Nothing is shown when the drive's history does not reach back over both
  weeks, or when nothing was written in the earlier one. Above ten times as much the figure stops
  at "> +999 %".
- *The record* (`DiskWrites.BiggestDay`): the day the drive was written to most since GhostDeck has
  counted, the archive included. Of two equal days the earlier one stands. Today counts, so a
  record can be of today and still grow. When a month of the archive cannot be read at that
  moment (its file busy), no record is shown rather than a lower day; the next refresh tries again.

They share a line, or take two where the widest texts do not fit beside each other. That is
measured for every drive at once and for any week, so the cards are of one height and an arrow
does not move them.

![Under a drive's bars: 34 % less than the week before, and the record day](images/disks_week_record.png)

**The average day** (`DiskWrites.HourOfDay`, the card "At what hour the most is written"): a column
per clock hour, how much is written in it on an average day of the last seven, the connected
drives together. An hour in which nothing was written counts as zero, also when the computer was
off; the hour that is running is left out, since it is not over. A history younger than seven days
(no day before this week holds anything on the connected drives) is divided by the days it has. The highest hour is bright and carries its figure. The card appears
from the second day on: one day is no average. It works with file tracking off, the hours come
from the drive's counter.

**The week map** (`DiskWrites.WeekHours`, the card "The last seven days hour by hour"), a card per
connected drive: seven days down, twenty-four hours across, one square per hour. It shows what the
average day cannot: whether the busy hour is every day's or one evening's.

- *The steps* are fixed amounts (`DiskMapFrom`: up to 100 MB, 1, 5, 20 GB and above) and not parts of
  the drive's own highest hour, so one colour means one amount on every drive, in every week and in a
  picture somebody else sends. One hue from pale to full, mixed from the accent and the card's colour,
  so both themes keep the order.
- *A grey square* means nothing was counted: nothing was written, or GhostDeck was not running. The
  history does not tell the two apart, and the line under the heading says so. The hours of today that
  have not begun have no square.
- *The line above the squares* names the highest hour of the seven days. With the pointer on a square
  it names that square instead, in the accent colour, and the square gets a frame (`DiskMapMouse`,
  `DrawDiskMapCursor`): painted over the page's buffer, with only that map's part of the canvas
  repainted.
- *The days* stand in two columns, name and date, each as wide as its widest text, so the dates are
  under each other in every language.
- The figures come from the drive's counter, so the map works with file tracking off. A drive with
  nothing counted in the seven days has no map. Clock hours are kept for seven days (§91.2), so the
  map does not follow the arrows of the bars into earlier weeks.

![The last seven days hour by hour on two drives, one square pointed at](images/disks_week_map.png)

**Who writes to a drive** (`DiskWrites.Who`), a card per drive with file tracking on: a bar of
three parts of what the drive's own counter says for the last seven days.

- *Programs*: files whose program is known.
- *Windows itself*: the file system's own files with the background copies, the registry's files,
  and files written by the system process.
- *Program not identified*: the rest, that is files whose program is not known and what no file
  accounts for.

The three add up to the counter's total. When the files run a little ahead of the counter, their
sum is the total, files without a known program included. A drive with less than 100 MB in the seven days has no card. The third part can
be the largest one, as in the list below: a program is known only for a file that has written
enough to be looked at in a full window (§91.1).

![The average day with its highest hour, the week map, and a card per drive with who writes to it](images/disks_hours_who.png)

**Endurance left** (`DiskLifeText`) comes from the drive's own figures: it has used *w* percent
after *T* written, so the rest is *T* × (100 − *w*) / *w*. It is shown from 3 percent of wear up.
The rate is the drive's own too: what its "written since new" grew by since GhostDeck first read
it, over the days between. The drive counts every write, also while GhostDeck is not running, so
the rate does not depend on how much of a day GhostDeck saw. From three days on, the sentence adds
the year in which the wear figure reaches 100 % at that rate. It speaks of the figure, not of the
drive lasting until a date: 100 percent is the maker's rated endurance, not the day the drive
stops.

**The list** has two parts for the range picked in its header.

*Programs, all disks together* (`DiskWrites.Programs`): the ten programs that wrote most, each
with the two folders it wrote to most, then one row for what was written to files whose program
is not known. A program's bar is its share of everything the drives' own counters say was written
in the range, and stops at full (file events can run a little ahead of the counter). The file
system's own files are in neither figure: they are what every write drags along, whoever writes.
A program is known only for a file that has written enough to be looked at in a full window
(§91.1), and a file counts wholly for the first program seen writing to it; the line under the
heading says so (`dw_progs_note`). The "not identified" row can be the largest one, and it stands
alone when no program is known yet: it is shown so the ten figures are not read as the whole. For
Year and All time the closed days come from the archive, which keeps the three largest programs
of a folder, and drives that are gone count too (§91.3).

For the last hour and for today, a program that was not among yesterday's ten carries the mark
"new" beside its name (`DiskWrites.YesterdayTop`), and a line under the heading says what the mark
means. A program that has written less than yesterday's tenth is not marked: it would not have
been on yesterday's list with that figure either. No mark is shown when yesterday has no programs
to compare with (the computer was off, or tracking was).

![The programs that wrote most today, with where each writes; one of them is new](images/disks_programs.png)

*Folders, disk by disk*: the drive's total, its eight largest folders (a click opens a folder's
eight largest files), the other folders as one row that opens, the small files without names, and
what no file accounts for. The "Share" bar is a row's part of the drive's total. For Year and All
time the folders come from the archive and the files under them from the last thirty days.

![The folders of one drive, one of them open with its files](images/disks_folders.png)

The menu behind "···" on a program's row and on a folder's row has a part about the alert, under
the caption "Disk write alert": "Leave this program out" or "Leave this folder out" (once it is
on the list of exceptions: "Watch it again"), and the way to the alert's settings, which says so
when the alert is off (`AddDiskAlertLines`; §91.5). "Watch it again" takes off the row's own
entry. A folder covered by an entry for a folder above it gets another line, "Watch again: remove
the exception for <that folder>": that entry covers other folders too, so the line names what is
removed. The alert is one switch for all programs; a row's menu only makes an exception. The
menus open through `ThemedMenu.ShowNear`, so they stay on the screen the click was on
(RENDERING §14).

**Single files** (`DiskWrites.TopFiles`), a card under the list with file tracking on: the eight
files written to most in the last seven days, all connected drives together, each with its program
and folder. It answers what the list shows only after a folder is opened: which one file it is.
The file system's own files are left out (every write drags them along), and so are the sums of
small files whose names are not kept. The menu behind "···" is the one of a file's row in the list.

![Eight files, each with the program that writes it, its folder and its seven days](images/disks_single_files.png)

**Save or copy this view** (`UI/StatusDisksShare.cs`), a button in the row under the drives' cards with a
menu of two lines:

- *Save as a picture (PNG)*: the drives' cards, the average day, the week map, who writes, and the
  programs of the range picked above the list (with "not identified" as the only row when no program is
  known yet, as on the page). It is drawn by the page's own `LayoutDisks`, told to
  start lower and to leave out what can be clicked (`_diskShotTop`), so the picture cannot drift from
  the page. The theme and the width are the page's. The drawing goes to a memory surface of the
  screen's kind and is copied from there: text drawn straight on a bitmap has its edges mixed with
  black, which shows in the light theme.
- *Copy as text*: the main figures as lines beginning with "- ", a list on GitHub and readable
  anywhere else: each drive's totals, days, record and wear, and the programs. The average day, the
  week map and who writes are in the picture only.

Both begin with a line that lets them stand on their own: GhostDeck's version, the laptop, the
firmware, the date and time. In folder paths the folder under `Users` becomes "…", and so does the
account's name wherever else it stands as a word, as in "OneDrive - Name" (`HideUser`). The short form
Windows makes of a long name is hidden too ("DAWIDW~1"), and a name of one letter as a whole folder
name or at the end of one ("OneDrive - A"), so a drive's letter is not taken for it. Other folder
names, the names of programs and the drives' models are left as they are, and the card shown afterwards
says so. The list of folders, the single files and the card "Stored data" are in neither. Nothing is
sent: the picture is a file where the user puts it, the text is in the clipboard.

![The picture the button saves](images/disks_saved_picture.png)

**One drive alone.** The camera in the corner of a drive's card opens the same two lines under the
drive's name. The picture is the first line about version and laptop, that card as wide as it is on the
page, and the line about the colours (`_diskShotOnly`); the text is that drive's lines without the
programs. Both show the week the card stands on.

![What the cameras save: one drive's card, and the weekly card (§91.9)](images/disks_card_pictures.png)

**The figures of whole days** (under the bars, the average day, the week map, who writes, the single files,
yesterday's ten) change slowly, so the view asks the engine for them at most every ten seconds
(`DiskSlowNow`), and both passes of a refresh, the height and the drawing, use the same answer.
"Delete" empties them at once.

**Stored data** is the card under the list: what the current file and each month of the archive
take on the disk, with Delete on each behind a question card, and a button that writes the picked
range as CSV (`period`, `day`, `disk`, `folder`, `file`, `program`, `bytes`; the system's list
separator; a `(disk total)` row per day and drive). `DiskWrites.Clear` returns what it could not
delete (a file open in another program), and the view shows a card naming it instead of a
deletion that did not happen. In the CSV the list gives what it has of the range's days, with
their files, and the days up to the archive's marker come from the archive (folders only): the
same days the view and the programs count; a drive that is not connected has its rows under its
model and "(not connected)". "Current" is the current file with its spare copy (§91.3).

### 91.5 The alert

Off by default (`AppSettings.DiskAlertEnabled`), set in Settings → Automation. Its two limits for one
program work only while files are tracked: without tracking no program is known. The card there says so
in an amber line when tracking is off. The limit for a whole disk, at the end of this section, needs no
tracking.

**What is compared.** Once a minute the worker adds up, for every program and every disk, what
the program wrote to that disk in the last hour and today (`CheckAlert`). A file whose program is
not known counts for its folder (`GroupOf`), so a folder is the subject when the program is not.
The file system's own files and the small files kept under no folder are left out. Each sum is
compared with two limits, one for the last hour and one for today (`DiskAlertHourGb` 5,
`DiskAlertDayGb` 20; 0 turns a limit off). A limit is about one program on one disk, like the
levels of the view, so the report can name a disk and every figure in it is of that disk and of
one window. "Today" is the calendar day, the same day the list shows, not the last 24 hours; the
settings are labelled "Limit for one hour, one program" and "Daily limit, one program (from
midnight)". The settings reach the engine as one object
swapped whole (`AlertConfig`), so a check never sees a new limit with the old list, and a check
that finds the alert switched off reports and remembers nothing. A program's name is one program
however it is spelled: the sums, the memory of reports and the exceptions all compare it without
regard to case.

**What is reported.** The subject furthest above its limit, once; the next one follows a minute
later. A subject is not reported again the same day, on any disk. A report is remembered with
its minute (`_alerted`, in the history file as `AlertedAt`) and written to the file at once, not
with the next ten-minute save, so an app that ends badly does not report the same thing again.
(The other side of that choice: the report is on record a moment before the card is shown, so an
app that ends in that moment does not show that card after the restart; the line in the change
history and the on-screen message are made in the same step as the card. A card still waiting in
the queue when the app closes is not kept either.) It
also counts for sixty minutes whatever the day: the last hour runs across midnight, and what was
reported at 23:50 is still in it at 00:10; only the new day's own figure can be news in that hour.
A file that was reported with its folder, before its program was known, remembers that report
(`FileRec.ToldMin`, `ToldDay`, `ToldAt`, `ToldBytes`, `ToldHour`, kept in the history file): what
the file had written that day by then; how much of it the report was about, which is all of it
when the report was of the day and only the last hour's part when it was of the last hour; and
how much of the last hour the report was about, which is the whole hour when the report was of
the last hour and only today's part of it when the report was of the day. Once its program is
known, the file's figure for today loses what was reported, and its last hour loses the part
that was reported, never counting less than what was written after the report. The same bytes
are not news twice; what was written earlier today and was not in an hour's report, what was
written before midnight and was not in a day's report made just after it, and what a program
writes to that folder later, still is.
When both limits are passed, the report speaks of the last hour.
`DiskWrites.Alert` is raised on the worker thread; `TrayContext.OnWriteAlert` posts it to the
window thread and turns it into what the user chose: the on-screen message, the card, and always
a line in the change history (`ChangeSource.Disk`). Nothing is stopped and nothing is sent.

**A whole disk** (`AppSettings.DiskAlertDiskGb`, "Daily limit, whole disk (from midnight)": 30, 50, 100,
200, 500 or 1000 GB; 0 = off, the default). The limits above are about one program, so a day on which
ten programs each write a little passes them unseen. This one compares what the drive's own counter
says was written to it since midnight, by everything together (`CheckDiskLimit`, in the same minute's
pass). It therefore works with file tracking off and knows no exceptions. A disk is reported once a
day, remembered by its identity and not by its number (`"D|…"` in `_alerted`, kept in the history file
like the other reports), so neither a restart nor a drive that comes back under another number repeats
it; at midnight it is forgotten. What was written after the day's last look, in the minute before
midnight, is looked at once more when the date changes (`DayChanged`): the report then carries the date
and time it is about (`WriteAlert.At`), and the new day still has a report of its own. An identity without a serial number fits every drive of the same model
and size, so there the number is remembered with it: two equal USB sticks are reported one each. The report (`WriteAlert.DiskLimit` above 0) names the disk, the amount
and the limit, and with tracking on the three programs that wrote most to that disk today
(`WriteAlert.Top`). It takes the same three ways: the on-screen message, the card, the line in the
change history. The card's second button is "Alert settings", since there is no program to leave out.

![The card for a whole disk: the amount, the limit, the three programs that wrote most](images/disks_alert_disk_card.png)

**What stays on the computer and what a report takes.** The alert's line in the change history
holds the program's name and the file's path, and the list of exceptions holds folder paths; both
can carry the Windows account's name. They are in `changelog.json`, the yearly history file and
`settings.json`, and so in the settings' backups and in a settings file the user exports. The
diagnostic package (Settings → Diagnostics, `--diag`), which is made to be attached to a report,
takes cleaned copies instead of the two files (`Diagnostics.CleanSettings`, `CleanChangeLog`):
the list of exceptions, and since 1.51 the games list and the folders with games (§92.7), is replaced by its count (or by a note, when a file edited by hand holds
something other than a list there), an alert's entry keeps its time and loses its text. A file
that cannot be cleaned is left out of the package, with a note that names the kind of error only
(an error's own text can carry the file's path), never sent as it is.
The weekly statistics and the model report hold none of this.

![The alert's card for a program: the sentence, the file written to most, two buttons](images/disks_alert_card.png)

**The card** (`StatusPage.DiskAlertCard`, tag `//DISK-WRITE`, shown without taking the focus) has
"Show details", which opens Status → Disks, and a button that puts the program or the folder on
the list of exceptions. The corner cross only closes it. One card is open at a time
(`TrayContext.ShowNextDiskAlertCard`): alerts can follow each other a minute apart, and cards
opened at the same spot would hide each other. The next card opens when the one before it is
closed; a card that waited two minutes or more starts with the time of its alert, because "the
last hour" in its sentence is the hour as it was then, and one that waited past midnight with the date
as well, because of the "today" in it. A subject put on the list of exceptions
while its card waited gets no card.

**Exceptions** (`DiskAlertSkip`, `DiskWrites.AlertSkipped`): a program by its name, with or
without ".exe", in any case; a folder by its path, and a folder on the list covers the folders
under it. A name never matches a folder and a path never matches a program. The list is edited in
three places that write the same setting: the chips in Settings → Automation (`ChipList`, one
drawn control; an entry longer than the card breaks into lines at the path's separators; Tab, the
arrows, Delete and Enter work it from the keyboard), the card's button, and the row menus on
Status → Disks. A change of the switch, a limit or the list goes to the engine through
`MainDeps.DiskAlertChanged` (`TrayContext.ApplyDiskAlert`), not through the general "settings
changed" pass. "+ Add" on the chips
offers the programs seen writing in the last thirty days by name, largest first, so nobody has to
guess a name; its last line asks for a name or a folder path by hand (`AddDiskAlertSkip`). The
row menus' "settings" line opens Settings → Automation, brings the alert's card into view and
flashes it (`MainDeps.OpenDiskAlertSettings`, `SettingsPage.FocusDiskAlert`).

![Settings → Automation: the alert's card with its three limits and the list of exceptions, and the weekly summary](images/disks_alert_settings.png)

### 91.6 The Dashboard widgets

Three widgets (`UI/Dash/Widgets/DiskWidgets.cs`), listed in the catalogue for every model. They
read what the engine already holds in memory, at most every three seconds (the engine samples
every three), and a click on any of them opens Status → Disks.

| Type id | Name | Sizes | What it shows | Settings |
| --- | --- | --- | --- | --- |
| `core.diskToday` | Disk writes | 1x1, 2x1 | written to a disk since midnight, one number with its unit, "Today · Disk C" under it | disk, colour of the number, label |
| `core.diskHours` | Disk writes, hours | 2x1, 4x1, 2x2, 4x2 | one bar per clock hour, the running hour on the right, the last sixty minutes as a figure | disk, hours in view (6, 12, 24, 48), colour of the bars, label |
| `core.diskTop` | Writes the most | 2x1, 2x2, 4x1, 4x2 | the programs that wrote most (`DiskWrites.Programs`), a name, a figure and a bar per row, as many rows as fit | range (last hour, today, seven days), colour of the bars, label |

![The three widgets: today's figure, the programs, the hours in two sizes](images/disks_dash_widgets.png)

**The disk setting** is `sys` (the disk Windows is on, the default), `all`, or a drive letter;
a letter that is not there now (an unplugged drive) shows the "nothing to show" note, and stays
in the setting's row as "Disk E (not connected)". The number of `core.diskToday` takes the colour
of the day's level for one disk (§91.4) and the plain text colour for "all disks", also when one
disk is all there is.

**The hours** come from the per-disk counter (`DiskWrites.HourlyOf`, seven days of clock hours),
so the first two widgets work with file tracking off. The bars and the figure of the last sixty
minutes are of one look at the same drives: the connected ones the setting stands for. The look
is repeated at most every three seconds and at once when the clock hour changes; the hour it was
taken in labels the bars. What decides a repaint is what is drawn: every bar's height in
thousandths of the tallest, the two figures as written, the hour. A tile one row high has no room for the
figure's own line and the scale's figure: the figure moves beside the title when it fits before
the corner of the tile's menu button, else to the middle of the line under the bars. The cursor
over a bar frames it and names its hour and figure (`FollowsPointer`, `PaintPointer`).

**The programs** need file tracking; with it off the tile says which switch it needs
(`dash_disk_need_track`). The bar is a row's part of the largest row. Working the list out reads
every file the engine holds, so it is not done by the window thread: every copy of the widget
shares one answer per range (`DiskWidgetData.Top`), refreshed on a pool thread at most every three
seconds; a widget takes the last answer at once and repaints when a newer one has arrived. The
very first answer of a range is worked out there too, so a tile can open empty for a moment and
then fill in. Every answer has a number of its own, taken from the answer that is there when the
new one is stored. With the switch on and the session
refused (`TrackingError`), the rows are what was counted before, under an amber line that says
tracking is not running.

The type ids go into the weekly statistics like every widget's; their names for the statistics
panel are `core.diskToday`, `core.diskHours`, `core.diskTop` in the panel's `WIDGET_NAMES`
(20 kinds of 40 with them).

### 91.7 Known limits

- A file's last hour is 12 cells of five minutes, a drive's is 60 minutes.
- The week map cannot tell an hour without writes from an hour in which GhostDeck was not running, and
  it does not go further back than seven days.
- 1.50's additions were checked in the isolated probe (the hours of the map, the borders of the week,
  the turn of the year, the alert across a restart and midnight, old saved games) and in the preview
  tool. The weekly card arriving by itself on a Monday, and a whole disk's limit passed on a real
  machine, have not been seen yet.
- The program of a file is the first one seen writing to it; bytes are not split between programs.
- A registry file of one user and of another are told apart only by the pattern of the hive's
  name.
- On the owner's laptop the query by name answered with the session's own identifier on each of
  nine starts (the test log's line `session query by name`); stopping a real orphaned session
  through that query has not been exercised.
- The drive reconciliation ran live with an external drive plugged in and a device taken away
  (kept as a detached drive); two internal drives changing places was checked only in an isolated
  probe with fabricated drives.
- The alert was checked in the isolated probe (limits, order, once a day, exceptions) and its
  card and settings in the preview tool. On the owner's laptop it fired three times on
  5 December 2026 (two folders and one program, each for the last hour; the `alert:` lines of
  the test log); the day's limit has not been passed on a real machine yet.
- One GhostDeck at a time tracks files. The app's single-instance guard is per Windows session
  (per signed-in user), and the kernel session has one name for all of them, so the copy that
  tracks holds a mutex every session sees (`Global\GhostDeck_DiskIo_Owner`, `TakeOwnership`).
  The mutex is held only while a session runs (and for the moment a leftover session is cleaned
  up at the start): a copy with tracking switched off holds nothing. Another user's copy does not
  start tracking while the first one tracks and does not stop a session by name; its view says
  why and it tries again once a minute. The per-disk counters work in every copy. Two copies that
  share one settings folder (the same Windows account signed in twice) are not kept apart in the
  history file. This was read from the code and not tried with two signed-in users.
- The system clock set back by a day or a few (a time zone, a correction) books on days the list
  still has; nothing is lost, and the days that have moved to the archive stay in every range
  that covers them. Set back by more than thirty days, what is written under the wrong date
  lands on days the archive already speaks for: it is kept in the list and counted in every
  range, added to what the archive has of those days, but it is not written to the archive, so
  it leaves the history once those days are older than thirty by the clock; the rings of the
  last hour are not rewound.
- The list's file, the months' files and the spare copy are written one file at a time. One
  interruption at any point of a pass or a "Delete" is covered (§91.3). Not covered are cases
  that need two things to go wrong together, such as an interruption during a pass and a list's
  file that is damaged at the next start, with a spare copy that could not be made anew before:
  then an older day can be written over a newer one, or a month deleted in that state can come back.
- When the session cannot be stopped (Windows refuses the stop), the copy gives up the mutex all
  the same; a session left running then is cleaned up by the next copy that starts tracking.
- A file's name that arrives more than thirty days after its bytes were written (a computer
  asleep for a month) finds its day moved to the archive: those bytes stay out of the lists. The
  drive's own totals are not affected, they are booked when they are read.
- A drive without a serial number that comes back under another number does not take its earlier
  days along, in the list or in the archive (they show as "(not connected)").
- The week position on Status → Disks follows a drive by its model and rounded size: two drives
  of one model and size share it.
- The chips of the exceptions list assume a card at least 80 units wide and do not scroll the page
  to the chip the keyboard moved to.
- Entries in the list of exceptions are compared as text: another spelling of the same folder (a
  short DOS name, a device path) is another entry.
- Two drives of one model that give no serial number cannot be told apart; each keeps the history
  of its number.
- A future version of the three event providers is not decoded until its layout has been read
  from real events; file tracking then shows less, and the test log says how many records.

### 91.8 Where it lives

| What | Where |
| --- | --- |
| counters, session, books, files, archive, export, clearing, the programs, the alert's check | `Core/DiskWrites.cs` |
| the view, the week slide, the alert's card | `UI/StatusDisks.cs` (drawn on the Status canvas), the sub-tab in `UI/StatusPage.cs` |
| the button "Save or copy this view" and the camera of one card: pictures and texts | `UI/StatusDisksShare.cs` |
| the painted buttons on a drive's card | `UI/StatusDisksButtons.cs`; the camera: `Ui.DrawCamera`, used by the cards too |
| the weekly card (§91.9) | `Forms/DiskWeekForm.cs`, `DiskWrites.Week`, `TrayContext.CheckDiskWeek`, `SettingsPage.BuildDiskWeek` |
| the writes in the overlay and in a game's report (§91.10) | `DiskWrites.WritingNow`, `DiskWrites.WrittenTotal`; `Forms/OverlayForm.cs`; `Core/FpsMonitor.cs`, `Forms/SessionReportForm.cs`, `Core/GameSessions.cs` |
| the time the history and its views go by | `Core/Clock.cs`: Windows' own clock; the preview tool and the probe can move it, the app never does |
| the figures under the bars, the temperature, the average day, the week map, who writes, the single files | `UI/StatusDisksCards.cs`; the columns with rounded tops: `Theme.FillBar` (`UI/Theme.cs`), used by the widgets too |
| the Dashboard widgets | `UI/Dash/Widgets/DiskWidgets.cs`, registered in `UI/Dash/DashRegistry.cs` |
| the alert's settings | `SettingsPage.BuildDiskAlert` (Settings → Automation), the chips in `UI/Controls/ChipList.cs` |
| the switches | `AppSettings.DiskTrackFiles` (off by default), `DiskWeeksTogether`, `DiskAlert*`, `DiskWeekCard`; `TrayContext` starts and stops the engine, hands it the alert's limits and keeps both in step with imported settings |
| texts | `Core/Lang.cs`, keys `dw_*` (the view), `da_*` (the alert) and `dwk_*` (the weekly card) |
| test log | `%AppData%\GhostDeck\disk-writes.log`, written by builds x.y.90 and up; at 2 MB it becomes `disk-writes.log.old` and a new one starts |

### 91.9 The weekly card

One card for the calendar week that ended, Monday to Sunday (`DiskWeekForm`, tag `//DISKS`). Off by
default: Settings → Automation → "Weekly disk summary" → "Show the card every week"
(`AppSettings.DiskWeekCard`).

![The weekly card: one disk with its week, the three programs that wrote most](images/disks_week_card.png)

**What it shows.** For every connected disk with writes in that week: the total, the change against the
week before in percent, and the seven days as bars in the colours of the bars in the view, up to 30 GB,
30 to 100 GB, above. Below, the three programs that wrote most to all disks together, with the length of
a bar for each. When the history does not reach back over the whole week before, the card says that there
are no figures for it instead of a percentage. With file tracking off it says where to turn it on.
Everything is read from the history that is there already (`DiskWrites.Week`), the days from the file or
the archive like the bars in the view; the programs are those of files still kept one by one. The disks
come by letter, like the cards in the view.

**As a picture.** The camera beside the ✕ saves the card as a PNG: header, texts, disks and programs on a
solid ground, without the buttons and the shadow (`GhostCardForm.ComposePicture`; a card has the camera
when it overrides `HasPicture`). It names programs and holds no paths.

**At any time.** "Last week's summary" in Status → Disks, next to "Save or copy this view", and "Show last
week now" in Settings open it without waiting, also with the switch off. Asked for again, the card on the
screen is replaced.

**When it comes** (`TrayContext.CheckDiskWeek`): from two minutes after the start, checked once a minute,
once for each week. The Monday of the last week shown is kept in `AppSettings.DiskWeekShown`, which stays
on the computer and is not taken over from an imported settings file. It waits

- while Windows says that a full-screen program, a presentation or the locked screen is in front
  (`SHQueryUserNotificationState` 1 to 4),
- while an alert's card is open,
- when the history file could not be read in this run (§91.3); the week is then not marked as shown and
  the card comes in a run that can read it.

A week is marked as shown only once its card is on the screen (`GhostCardForm.Drawn`: Windows took the
picture of the card). A card that could not be opened or drawn is tried again ten minutes later. A week
in which nothing was counted is marked as shown without a card. Turning the switch on marks the
last ended week as shown, so the first card is about the week that is running, not about one from before.
The card takes no focus and stays until it is closed.

**Its buttons.** "Show details" opens Status → Disks, "Stop showing this card" turns the switch off.
"Show last week now" in the settings opens the same card at once; its second button then only closes it,
and a week without figures gets a card that says so.

### 91.10 In the gaming overlay and in the report after a game

**The overlay's row** "Disk write" (`OverlayMetric.DiskWrite`, bit 21, off by default, chosen in
Settings → Gaming): what is being written to all connected drives together, over the engine's last three
seconds (`DiskWrites.WritingNow`). It is written in MB/s up to a gigabyte, so the unit does not change
from one second to the next. The label stays in English like the other labels of the overlay. The sample
asks for the figure only while the row is switched on, and reads what the engine published after its last
reading of the counters: it never waits for the engine's lock, which a save of a long history can hold for
tens of milliseconds.

![The overlay with every item on, "Disk write" among them](images/overlay_items.png)

**The report after a game** has the line "DISK WRITTEN 12.4 GB · AVG 4.4 MB/s": what was written to all
drives from the game's start to its last frame (`GameSession.DiskBytes`), and the average over that time.
The figure is the difference of two readings of one counter that only grows (`DiskWrites.WrittenTotal`),
so a drive plugged in or taken out during the game does not make it negative. It counts everything that
ran in that time, not the game alone. The line is absent when the counters had not answered yet at the
game's start, and in games saved by an earlier version (`DiskBytes` = -1). JSON: `diskWrittenBytes` (null
when not known); CSV: a last column `disk_written_bytes` (empty when not known).

![The report after a game: average FPS, 1 % low, frame pacing, what was written to the disks](images/gaming_session_popup_disk.png)

## 92. Games: a crosshair or a scene of its own (Settings → Gaming → Games, roadmap #1 and #120, v1.51)

![The list, adding a game, a crosshair for a game, a scene without a crosshair, the scene editor, the report after a game](images/games-six-views.png)

### 92.1 The rule

`GameRule` (`Core/GameRule.cs`, `AppSettings.GameRules`) is a name, a program (`Process`, without ".exe"), its full
path and install folder when they are known, and **one** thing to switch on: `CrosshairPreset` (a preset by name) or
`SceneId`. Never both: a scene can carry a crosshair, and two sources for one thing would need a rule about which one
wins. `ReturnAfter` (on by default) belongs to a scene only; a crosshair always goes back.

`AppSettings.TidyGameRules` runs on load, after an import and after a scene or a preset is deleted or renamed. A game
whose crosshair or scene is gone stays on the list with "Nothing picked", instead of vanishing.

### 92.2 Which game is running

`GameWatch` asks Windows every two seconds which program is in front (`GetForegroundWindow`, then the program's path
through a query-only handle). It runs on a worker, and only while the list has at least one game with something picked:
with an empty list there is no timer at all. Nothing is read from the laptop's controller, and the game's memory is not
touched.

- A game **starts** when its program comes to the front, and **ends** when that program exits. Alt+Tab ends nothing.
- When another game from the list comes to the front, the first one ends for GhostDeck and the second starts.
- A change on the list applies to the running game at once.

`GameMatcher.Find` decides which rule a program belongs to. What says where the program is comes first: the full path,
then the program's name inside a rule's install folder, then any other program of such a folder; of two folders that
fit, the closer one counts. The name alone comes last. It does not count when the rule knows a path and that file still
exists, because two games can both be called `game.exe`; a path that no longer exists (the game was moved, the settings
came from another computer) falls back to the name. When the name fits two rules and nothing else tells them apart,
no rule is taken: a wrong scene is worse than none. By the folder, programs that live beside a game
(crash reporters, installers, launchers, anti-cheat) do not count. `GameMatcher.IsHelper` knows them by their name:
words that mean one thing only are looked for anywhere in it (`crashreport`, `unins`, `launcher`), short ones that
also sit inside the names of games only as a word of their own (`server`, `editor`, `eac`), so *Observer* and
*CrashBandicoot* are games.

One game can be several programs: a starter and the game, the game and a mod manager from its folder. `GameWatch`
keeps every program of the running game it has seen in front, each with how surely it belongs to the rule: by its path
or name, or only by the folder, in how many rounds it was in front, and when it was started (`GetProcessTimes`). The
main program is the surest one, and among equals the one that was in front the longest. When it exits, the program in
front is judged first, and then one question is left (`GoesOn`): is another open program the game itself, or a tool
that outlived the game?

- One known by its path or name is the game.
- One known by the folder is the game when it was started after the program that has gone, and that program looks like a
  starter: it was in front for less than two minutes (`StarterLooks`), or less than the other one, or not at all since
  the other one came up. What had been open before it is a tool.
- When none is left and the program that has gone was in front for less than half a minute (`BriefLooks`), the real game
  may still be loading: the watcher waits up to ten rounds, 20 seconds, for it (`WaitRounds`). Otherwise the game has
  ended at once.

Programs that outlive their game are kept in `_left` until they exit, so a mod manager that is still open, or comes to
the front again, does not start the scene a second time; a new program of the game does. Two limits follow from these
rules: a tool started during a game whose own program was in front for less than two minutes keeps the scene on until it
is closed, and a game closed within its first half minute goes back 20 seconds later.

**A disk that does not answer.** Whether a rule's file is still there decides between "the game has moved" and
"another game with a program of the same name". A network share that is off, or a disk that sleeps, can hold that
question for many seconds, so nobody waits for it: `GameFiles` asks on a worker of its own per file, keeps the answer
for half a minute and tells the window when it has changed. Until the first answer the file counts as being there.
The watcher gives the disk half a second, outside its lock, and looks at the same program again two seconds later when
there is no answer yet; other games start and end meanwhile, and the list can be changed. The game's name, which can
come out of the file, is read on a worker too (*Point to a file*, the report after a game).

### 92.3 A crosshair during a game

The game's crosshair is a copy held by `TrayContext` and handed to the window (`CrosshairForm.GameStyle`). The user's
own look and the on/off switch in the settings are **not written**, so a crash or a power cut in the middle of a game
leaves nothing to repair. The shortcut, the tile, the menu and the CLI (`SwitchCrosshair`) hide and show the game's
crosshair for this game. Another look picked in Settings while the game runs replaces it on the screen at once.

### 92.4 A scene, and the way back

`TakeReturn` reads the present state of the settings **this scene** changes, and only those; then the scene is applied
the normal way (§44) with `ChangeSource.Game`. Whether a fan curve of its own ran is asked of the controller, not of
the settings, whose record of the last curve stays also after a profile has switched it off. A setting that cannot be
read is taken out of the scene and named in the history: without its old value there would be no way back. That
includes what follows a profile: when the turbo mode or the Windows power mode could not be read, the scene's profile
does not bring its own (`Follow`). A Windows without the call that reads the power mode (before 11) has one mode that
only follows the profile, so it follows it there and back. With *After the game, go back* switched off the scene is
applied whole.

The turbo mode and the Windows power mode belong to the scene only where it sets a profile (`GameReturn.SetsProfile`),
or turbo as a setting of its own. A scene of a curve alone sets none, except out of Silent, where the curve needs
Balanced (`ProfilesSetBy`). Without one, both stay as the user has them at the end of the game, also when they were
changed during it: the profile written on the way back only brings the fans back. The same holds for a profile that
the laptop refused.

What goes back is what the scene **changed**. A switch that already was as the scene wants it is taken off the list
(`GameReturn.Back`), so a change made by hand during the game stays. Microphones and HDR displays are remembered one by
one, by the identity Windows gives them: the scene switches those that differ, and only the ones that took the change
are switched back. One that was unplugged meanwhile is skipped, one that is there and refuses is named. For microphones
a reading that covers only a part of them counts as no reading (`Microphone.States` returns null). For displays
`Hdr.States` returns null when Windows does not give the list at all; a single display that does not say how its HDR is
is left out of the list, which cannot be told from an unplugged one by the list alone, so `Hdr.States` reports such a
gap, and a display that is missing from a list with a gap counts as not put back.

The first reading that succeeds decides which devices the scene switches. With the way back on, that is the reading
made before the game (`GameReturn.MicKnown`, `HdrKnown`): the list is not asked for a second time, so a second answer
cannot differ from the first. Each switch still asks the device itself (`Hdr.SetEach` reads the present list again,
`Microphone.SetEach` asks the one device whether it is muted). Where there was no reading before the game, a scene
that came on without the way back asks once more at its own step.

The camera follows the same rule: it goes back only when the scene switched it. When the controller did not answer at
the scene's step, refused the write, or the hard block held the camera off, the camera is taken off the list, so a
camera switched off by hand during the game is not switched on after it (`ApplyScene`, the `webcam` step).

The same holds when *After the game, go back* is off at the start of the game and switched on while it runs. The scene
came on whole then, yet it noted the microphones, the displays and the camera it really switched (`ApplyScene`'s
`note`), and only those go back. Where the microphones or the displays could not be read before the game and the
scene's own step did read them, what that step switched goes back as well. Where they could not be read at either
moment, a game's scene leaves the microphones alone when it is to switch them on, and says so: nothing would know
which ones to switch off again after the game. "Off" is still asked of every microphone at once, as in a scene run by
hand, where the state of the ordinary one can be read. Such a muting cannot be put back: a microphone that was on stays
muted after the game, and the end of the game names it like any other step that did not go back
(`GameReturn.MicMutedForAll`). It does so whenever the scene muted them at once, also when the one that could be read
was muted already: the mute went to every device, and the one for calls may have been on. Nothing is switched on
blindly.

After the game `PutBack` returns the settings by the same paths as a scene: every write goes through the usual guards
(the model's tier, the firmware guard for automatic writes), and each step runs on its own, so one that fails does not
stop the others. What could not go back is named in the change history and counted in the on-screen message, also the
curve assigned to a profile when the profile itself went through; a curve the controller refuses is tried once more
first. The settings' record of the last curve and of the last profile, which the next start of the app reads, and what
the *Fan curve* page shows go back too. The order is the scene's with one exception: Fan Boost that has to go
off goes first and Fan Boost that has to come on goes last, because switching it off writes the fan mode (§90), and
the profile and the curve have the last word on that one.

What changed by itself in the meantime has priority where it has a rule of its own:

| During the game | After it |
|---|---|
| The charger was plugged in or out, and the AC / battery switch is on | The profile of the present power source, with the turbo mode and the Windows power mode it brings |
| The same, with the refresh-rate switch on | The refresh rate of the present power source |
| A schedule window began | The schedule's scene |
| A battery rule acted, and the laptop is still on that power source | The rule acts again. When a schedule window began as well, the newer of the two has the last word |
| The same, and the level or the action of that rule was changed since (`_battFired`) | Nothing: the old rule is not wanted any more, and the battery has not reached the new one yet |
| The Windows power mode or turbo was changed by hand, and the scene brings only a curve | They stay as changed |
| Points were moved on the *Fan curve* page and not saved | They stay on the page, also when it was first opened during the game (`FanCurvePage.PutBack` compares them with what the page was given). The laptop runs the curve from before the game |
| Another profile was picked by hand, and the scene brings only a curve | The profile stays, the scene's curve goes |
| Travel mode was on before the game | The scene leaves the charge limit alone, so there is nothing to put back |
| Travel mode began | It keeps its limit, and goes back to the user's own limit later, not to the scene's. Where GhostDeck does not manage the limit, that is the threshold the laptop held before the game (`TravelPrevOnLaptop`, §63) |
| The panic reset was used | What it reset (profile, fans, camera, touchpad, Windows key lock) stays reset, the rest goes back |
| *After the game, go back* was switched off for this game | Everything stays as the scene left it |
| A fan curve ran before the game | The profile first, then that curve again |
| GhostDeck did not manage the charge limit | The threshold read from the controller before the game is written back once, and GhostDeck goes on not managing it. When no threshold could be read there, the scene leaves the limit alone |

A power test, a path test or a fan test owns the controller while it runs; the game's scene, and the way back, wait
for it (`RunGameSteps`). The way back goes first: when the next game starts before the test is over, its scene has to
find the laptop as it was before any game. When GhostDeck is closed during a game, the settings go back at that moment,
because there is nobody left to do it later (`EndGamesForExit`); an update installed from the *Updates* tab closes the
app the same way. A running test is stopped first and gets 6 seconds, the path test 8, to put its own changes back,
including the profile it had to leave. When a test still holds the controller after that, the settings of Windows go
back all the same, and the settings of the laptop are named in the history.
After a crash, a power cut or a shutdown of Windows during a game nothing is put back: the scene's settings stay, like
those of a scene run by hand.

**True Color** answers from another program, so its requests run one after another in the order they were made
(`_trueColorWork`): the way back after a short game does not overtake that game's own scene. The message on the screen
after a game waits for its answer, and closing the app waits up to 5 seconds.

**The report after a game** can be ready before the game is over: a scene that switches the overlay off also ends the
measuring, when nothing else asked for it. While `GameWatch.Runs` says that the program is still open, the report is
kept and shown at the end of the game; it covers the time that was measured. When another game from the list has
taken over by then (the next game, or the same one under a new choice of scene), the report waits for the end of that
one too (`GameWatch.GameOn`). There is room for one waiting report: a second one that has to wait takes the place of
the first, which stays in the list under Status → Gaming.

**After sleep.** *Restore the profile after sleep* sets the profile 6 seconds after waking up, unless one was set in the
meantime by hand, by the end of a game or by anything else (`_profileSets`).

### 92.5 Where the games on the list come from

| Tab | Source |
|---|---|
| Played recently | The saved game sessions (§29), newest first |
| Installed | The stores' own lists, **after consent** (`GameScanAllowed`) |
| Running now | Programs with a window. Windows' own programs and known tools are left out, the likely games are on top |
| Point to a file | The usual Windows file dialog |

`GameLibrary` reads what each store keeps for itself:

| Store | Where its installed games are listed |
|---|---|
| Steam | `steamapps\libraryfolders.vdf` (the libraries) and `appmanifest_*.acf` in each of them |
| GOG | `HKLM\SOFTWARE\WOW6432Node\GOG.com\Games\<id>`: `gameName`, `path`, `exe`; an entry with `dependsOn` is an add-on |
| Epic, launcher up to 2026 | `%ProgramData%\Epic\EpicGamesLauncher\Data\Manifests\*.item`, one JSON file per game |
| Epic, the new launcher | `%LOCALAPPDATA%\com.epicgames.eglv2\installations.jsonl`: a log, the last line of an `installationId` counts, `deleted` ends it, `parentInstallationId` is an add-on. The names are in `cache\prod\catalog-cache.json`. This launcher removes the `.item` files when it takes over |
| Ubisoft | `HKLM\SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs\<id>`, the name from `Uplay Install <id>` in Windows' uninstall list |
| EA | `Install Dir` under `HKLM\SOFTWARE\[WOW6432Node\]EA Games` and `Electronic Arts`, and Windows' uninstall list, where `Common Files\EAInstaller\<game>\Cleanup.exe` removes a game; the title from `__Installer\installerdata.xml`. The EA app's own list is encrypted and is left alone |
| Battle.net | Windows' uninstall list, the entries of `Blizzard Uninstaller.exe` |

A folder the user added is read one level deep, one game per subfolder; a link to another place is skipped. Whole
disks are never searched: the card does not take one and says to pick a folder on it. `GameLibrary.IsDiskRoot` knows
one by its letter, and asks Windows about a folder that is the mounting point of a volume or a link to one; the root of
a network share is a folder like any other. A store's file that is in use or may not be opened hides its own game only;
where one file is the whole list (Steam's `libraryfolders.vdf`, Epic's `installations.jsonl`), it hides the games it
lists until the next search. Entries that
share one folder (a game and its episodes) are one line, under the shortest name. The files are opened shared, so a
launcher that is open can go on writing them.

Inside a found game's folder (at most five levels and 200 programs, links are not followed) `PickExe` chooses the
program: helpers and the engine's own tools are left out, an Unreal `…-Shipping.exe` wins over the small starter beside
it, then a name close to the game's, then the largest file. A wrong choice still finds the game: a rule also knows the
folder (§92.1).

The search runs on a worker, one at a time, and its result is kept until GhostDeck is closed. When the stores or the
folders are changed while it runs, it starts again with the new choice before it shows anything. The consent and the
folders belong to this computer: a settings import does not carry them over.

**The search field** of the card (`GameLibrary.Matches`) compares small letters without accents, dots and
spaces, and does it the same way in every Windows language, so *prodeus*, *sniezka* and *stalker* find
*Prodeus*, *Śnieżka* and *S.T.A.L.K.E.R.* Every word typed has to be in the game's name or in the name of
its program. When the open view or the picked store has no match, the installed games of all stores are
shown (only after the consent), then the games played recently; the line under a name says where the game
comes from.

![Where to look, the games of all stores in one list, and the search](images/games-find-installed.png)

**The keyboard.** The up and down arrows and Page Up / Page Down walk the list, also with the caret in the search field
(`CardTextHost.ListKey` hands a key to the card first); Enter picks the marked game. With something typed the first
game found is marked from the start. Ctrl+Tab and Ctrl+Shift+Tab change the view, and so do left and right while the
search field is empty. In the views without a list (the consent, *Point to a file*) the arrows walk the ticks and
buttons, and Enter or Space presses the one with the ring. Only what is on the screen can be picked: while the games
are being looked for the list is empty for the keyboard as well, and when a new list arrives the mark stays on its game
or goes. Enter with nothing marked marks the first line; it never closes the card. The store buttons, *Search again* and
*Change where to look* have no key.

### 92.6 The button in the report after a game

`SessionReportForm` has a fifth button, first from the left. It shows the crosshair the game has, its own or its
scene's. While nothing says which one, it is amber, its glow breathes, and a bubble above it says "Pick a crosshair".
A click opens the crosshairs over the report (four in a row, the list scrolls) and stops the countdown: the report then
stays until it is closed. A pick is saved at once, for a new game together with the game itself, and takes the place of
a scene if the game had one. Without presets of their own, users see the ready-made shapes; the one they pick is saved
as a preset.

![No crosshair yet, the list to pick from, and the crosshair set](images/games-after-game-crosshair.png)

The report itself is drawn once and kept; a frame of the animation adds only the bar, the button and the bubble. The
animation runs at about 16 frames a second for at most 30 seconds, and not at all when Windows' animation effects are
switched off.

### 92.7 What is stored, and what leaves the computer

`settings.json` holds the games list (names, programs, paths), the consent and the added folders; `sessions.json` holds
the program's path beside each session, for its icon. None of it is in the weekly statistics. The JSON / CSV export of a
session, which the user saves by hand, names the game's program and not its path. The diagnostic package gets the number of entries instead of the list and of the folders
(`Diagnostics.CleanSettings`). The change history names the game that started or ended, as it already did for sessions;
in the package those entries keep their time and lose their text (`CleanChangeLog`). The file of an FPS snapshot is
named after the game, so the entry about it keeps `ghostdeck-fps-snapshot-(game)-<time>.txt`. Errors of the search are
written to `errors.log` without paths, and the whole file is cleaned once more on its way into the package: a name can
hold spaces and apostrophes, so where the end of a path is not certain the rest of the line goes with it. The names of
scenes and presets are the user's own words and stay in the package; its `report.txt` says so.
An exported settings file contains the games list, like every other setting.

### 92.8 The colour of a scene

`SceneDef.Color` (`#RRGGBB`, null = none, as in scenes from before 1.51) colours the scene's icon and edge on
Scenarios, in the Scenes widget and in the tray menu, the frame of its label on the games list, and the on-screen
message. It travels with an exported scene. The profile's pill on the card keeps the profile's colour.

![The colours in the scene editor, in the tray menu, on the games list and on the scene cards](images/scene-colours.png)

## 93. GhostDeck's own description of the method interface (v1.51)

A Windows that never had the vendor's software has no class for the laptop's method interface
(§62), and every EC call of the app goes through that class. From 1.51 the app can describe
the interface to Windows itself, with the owner's consent.

This section is a summary. The whole record has its own document,
**[OWN-WMI-DESCRIPTION.md](OWN-WMI-DESCRIPTION.md)**: the public sources, the exact text that
is compiled, all 27 methods, how the classes get into Windows and out again, the table of
rules at start, what the owner sees, and what was measured. The plain-language explanation is
in [MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md); the rules of consent are §19.11.

- **What is added:** two class definitions in `root\WMI`, `GhostDeck_Package32` and
  `GhostDeck_Acpi`, carrying the interface's two GUIDs. 27 methods are declared (numbers 3 to
  29); the app calls `Get_EC`, `Get_Data` and `Set_Data`, as before.
- **Where the text comes from:** the Linux kernel documentation of this interface
  ([msi-wmi-platform](https://docs.kernel.org/wmi/devices/msi-wmi-platform.html)) for the
  GUIDs, the method numbers and the data layout, and Microsoft's "WMI Class Qualifiers" for
  the qualifiers. Nothing is taken from the vendor's `msiapcfg.dll`.
- **How:** `IMofCompiler::CompileBuffer`, from memory. No file, no registry value, no driver,
  no service.
- **When:** only where Windows says plainly that the vendor's class is not there
  (`OwnSchema.VendorDescribed`), on a laptop whose firmware names Micro-Star as the maker,
  after the owner agreed. In the app that is a probe through the vendor's classes that ends in
  `ClassMissing`, one more look for the class itself, and a click on the consent card
  (`OwnSchema.Decide`); from a command line it is that look and the command
  `--wmi-description add`. Classes the owner agreed to earlier and Windows has lost since are
  put back at the start without a card. The same rules run from the retry of the start
  (`ProbeAgain`), for a Windows that was not ready at sign-in.
- **Proof:** right after adding, a real `Get_EC` through the new classes. No firmware string
  means the classes this step added are removed again; where that cannot be confirmed, the
  card says so. The line in the change history is written once the laptop has answered.
  Classes put back at a start are on trial until then: after a refusal, three silent retries
  (the limit of the whole start) or an ordinary closing of the app, the app asks Windows to
  delete them again (`EndOwnTrial`, `EndOwnTrialForExit`). A sign-out or shutdown of Windows
  during the trial ends the app without that step; the trial is kept in the settings
  (`AppSettings.OwnSchemaTrial`), and the next start settles it by the same rules.
- **Way back:** *Remove* on the card under Settings → System, and `--wmi-description remove`
  ([CLI.md](CLI.md)). The refusal is stored in the settings before anything is removed, so a
  removed description is not put back at the next start.
- **Scope:** the method interface only. A laptop on the backup path (§81) talks through the
  vendor's data-block classes, which this description does not cover.
- **Measured:** GE78HX, 2026-12-24, next to the vendor's classes: `Get_EC` identical, 254 of
  256 registers identical and the other two live values, reading not slower, the vendor's
  classes untouched. Not measured: a Windows that never had the vendor's description, which
  is why each machine is proven by the read above.
- **Code:** `Core/OwnSchema.cs`; `Ec.UseOwnClasses` and `Ec.ProbeFirmwareWithOwn`;
  `TrayContext.StartOwnSchema`, `ProbeAgain`, `AddOwnSchema`, `RemoveOwnSchema`;
  `Cli.RunWmiDescription`; the test switch `--own-wmi-only`.

## 94. OverDrive of the built-in screen (v1.51)

Settings → Power → *Display* has a switch, *OverDrive (less blur in motion)*, on laptops whose
controller and panel both have the function. OverDrive drives the pixels harder during a colour
change, so they reach the new colour sooner and a moving edge leaves less of a trail. On some
panels the pixel overshoots, which shows as a thin bright or dark edge around fast movement. The
"?" next to the label says this in the app, in all 15 languages.

![The OverDrive switch on the Display card and its explanation](images/settings_overdrive.png)

**The registers** (modern layout, same meaning on every board seen):

| Byte | Bit | Meaning |
|---|---|---|
| `0x2F` | 4 | the laptop supports OverDrive |
| `0x2E` | 4 | OverDrive on |
| `0x2E` | 5 | which of two strengths the panel takes |

`0x2E` bit 1 is the camera switch, so the write is a
read-modify-write under the EC lock (`Ec.SetOverDrive`) and is read back; a controller that did
not take it is reported and the switch returns to what the controller holds.

**When the switch is shown.** All of these:

- the model is recognised, writing is allowed, and the laptop is on the method interface (the
  backup path of §81 has no slot for these bytes);
- `0x2F` bit 4 is set. In our captures it is set on every capture of 40 boards, and on some
  captures only of `1833EMS1`, `15M3EMS1`, `1824EMS1` and `15MMIMS1`, because one board ships with
  different panels;
- the built-in screen is active, also when it shows the same picture as an external monitor, and its identifier (the second part of Windows' monitor path,
  for example `AUO84A6`) is on the list in `Core/PanelOverDrive.cs`. These are the 76 panels MSI's
  own software offers the function for, in two groups: 60 with bit 5 clear, 16 with bit 5 set. A
  panel that is not listed gets no switch, as with MSI's software.

A read of `FF` is not a state of these bytes and counts as a failed read. When the first read of
`0x2F` failed, the row appears once the laptop answers; when `0x2E` cannot be read, the row stays and
the switch is greyed out until it can.

**What is written, and when.** Nothing until the user moves the switch. Switching on writes bit 4
and the panel group's bit 5, as MSI's software does; switching off clears bit 4 only. The choice is
kept in `settings.json` (`PanelOverDriveOn`, absent until then), and is written again when GhostDeck
starts and six seconds after the laptop wakes, only if the controller holds the other state. When
there is nothing to set it on at that moment (the laptop is recognised later, or its screen is off
because the lid is closed), it waits and is looked at once more when the laptop is recognised or the
connected displays change (`TryOverDriveDue`); a move of the switch by hand, or the next sleep, ends
the wait. The choice describes one screen, so it is left out of exported settings and the import
ignores it. MSI Center has its own switch
and applies its own choice when it starts (on, unless turned off there); GhostDeck does not fight
it, and the switch on the page follows what the controller holds.

The diagnostic package names the panel's identifier (a model number, not a serial number), its
group and both flags, so a laptop whose panel is missing from the list can be recognised from it.

Not measured: whether the setting survives a restart or sleep by itself, and the difference in
pixel response time.

## 95. Graphics mode switch (experimental, v1.51)

Settings → *Experimental* → *Graphics mode (MUX)* changes the laptop's graphics mode (Hybrid,
Dedicated card only, Integrated card only: the vendor's *GPU Switch*, the MUX) without the
vendor's software. Off by default, behind a consent, never automatic.

This section is a summary. The whole record has its own document,
**[GPU-SWITCH.md](GPU-SWITCH.md)**: the three modes, which laptops get what, the consent and the
recovery bundle, every address that is written, what stops a switch and what happens when one
fails, the history, the reports and the confirmed list, the status command, the sources.

![One switch, step by step, with the point of no return marked](images/gpu_switch_steps.svg)

- **What is written:** bits 0-1 of byte 5 of the UEFI variable `MsiDCVarData` (vendor GUID
  `DD96BAAF-145E-4F56-B1CF-193256298E99`) get the mode asked for, read-modify-write, the rest of
  the variable, its length and its attributes as read; controller register `0xD1` gets its
  request bits (`01` in bits 0-1, the other six as read a moment earlier); register `0xBE` gets
  `0x02`, which makes the laptop switch itself on; then `shutdown.exe /f /s /t 0`. This is the
  sequence the vendor's software uses for the same switch. Nothing is flashed.
- **What is read:** byte 5 of the variable (bits 2-3 the mode the laptop started in, bit 4 the
  three-mode switch, bit 5 *Integrated only* offered, bit 6 set = *Dedicated only* not offered),
  `Get_AP(0)` data byte 1 (what register `0xD1` holds; bit 1 = a request is taken), and
  `Get_Device(1)` for the older two-mode switch, which is shown and never written.
- **How:** the variable through `GetFirmwareEnvironmentVariableExW` /
  `SetFirmwareEnvironmentVariableExW` with `SeSystemEnvironmentPrivilege`; the registers through
  the method interface (§62) on an instance that reports version 2 or later. No driver.
- **Which laptops:** no model list decides. The three-mode bit in the laptop's own variable
  does; without it the card only shows. A list of confirmed boards (`Devices.GpuSwitchConfirmedOn`,
  `maps.gpuSwitch` in the signed database, §54) changes two things: the consent drops the
  *"I may be the first"* box, and the Scenarios bar and the Dashboard widget are offered from
  the start.
- **The full test:** on a board that is not on the list, the bar and the widget open once that
  laptop has been through every direction between the modes it offers (six with three modes,
  two with two), each with the laptop back in the picked mode (`GpuHistory.Progress`,
  `GpuSwitchHub.Unlocked`, `Convenient`). The Settings card draws the progress as a bar with a
  part per direction, the card after a start counts along, and a widget that is on the
  Dashboard already says how far the test has got. A report of a full test is what puts a
  board on the list; the list compiled into the app holds the project's own laptop (`17S1IMS1`),
  which went the same way, and the boards owners have reported since (the table in
  [GPU-SWITCH.md](GPU-SWITCH.md), section 8).
- **On the Models tab** a confirmed switch is one more feature computed from the database
  (`Devices.GpuSwitchConfirmedFor`): a chip on the detected model's card, a filter and a detail
  line in the list, a tile and a column under Features.
- **Consent** (`GpuConsent`, `Forms/GpuConsentForm.cs`): the safety guide opened, a recovery
  bundle created (the variable as read, the same in the form Linux writes, checksums, the guide,
  a restore script), four boxes, a fifth when the system drive is or may be encrypted, a sixth on
  an unconfirmed board, and a typed phrase. The consent carries a version: a later change of
  what is agreed to asks again. It is stored per machine, together with the board it was given
  on and a mark of the Windows installation (`GpuSwitchConsentBoard`, `GpuSwitchConsentMachine`,
  `GpuConsent.MachineMark`, `AppSettings.GpuSwitchOnFor`), counts only where both match, and is
  not taken over on import. The bundle is not created while a change of mode is waiting.
- **Before anything is written** (`GpuSwitchService.SwitchCore`): no open journal, the variable
  readable and long enough, the three-mode bit, known mode values, the mode offered, nothing
  already asked for, the power adapter connected, the method interface answering, no request
  already taken. A refusal ends with a card that says why. On battery a mode can still be picked
  (`GpuStatus.CanPick`): the question says that the adapter is missing and does not let the
  switch start, while the status command reports `ready: false`.
- **Other programs:** Windows has no lock on a firmware variable that programs could share. The
  variable is read again straight before the write and the write is built from that read, it is
  read back after the write and read once more straight before the signal, which is sent only
  when the variable still holds exactly what was written. A request another program put there in
  the meantime is never written over (`PutBackResult.Foreign`): the switch is then over and its
  journal goes. The laptop's "request taken" mark seen before the signal (another program's
  signal) stops the switch with nothing sent and nothing put back (`GpuResult.OtherSignal`).
- **A journal** (`gpu-switch-journal.json`) is written before the first write and before every
  further write, the signal, the wake-up request and the shutdown (a step that cannot be saved is
  not made), so a start after the shutdown, or after something else, can tell what became of
  the switch.
- **Before the signal** a failure puts the earlier request back into the variable and reads it
  back, unless the variable no longer holds what GhostDeck wrote.
- **The signal is the point of no return.** It is sent once. From there on nothing is put back
  and nothing is sent again: the laptop has the request in its own settings memory, and changing
  the variable afterwards does not take it out. Every step after it is in the journal before it
  is made, and each way of stopping has its own result and its own sentence
  (`GpuResult.PossiblyArmed`, `ArmedNotReady`, `ArmedVarChanged`, `ArmedVarUnread`,
  `ArmedJournalFailed`, `ArmedWakeUnconfirmed`, `ArmedShutdownFailed`). The reason is kept in the
  journal (`GpuJournal.Stop`), so the Settings card and the card at the next start repeat it,
  from one place (`GpuSwitchInfo.StopText`: the reason and the mode that switch asked for). The laptop is not shut down unless it
  confirmed the wake-up request, and the shutdown command's exit code is checked.
- **Withdrawing** is *Stay in the current mode* (`GpuSwitchService.Stay`): the request for the
  mode the laptop is in, signalled once, with no wake-up request and no shutdown. It keeps a
  journal of its own kind (`GpuJournalKind.Stay`), sends a signal only when a request is in the
  variable or the laptop shows one taken, and counts as confirmed only on the laptop's own
  answer to the signal or on a "taken" mark that was not there before. A mark left standing by
  the earlier request is not proof. The short way (the variable alone) is taken only for a
  switch of ours that stopped before its signal, with its own request still in the variable and
  no request shown as taken. The mode the laptop is in has to be one it offers. After the
  laptop's answer the variable is read once more, and a confirmed withdrawal whose journal could
  not be removed is never sent again (`GpuSwitchService.StayHolds`); neither is one whose last
  read did not come back (`GpuStop.StayUnread`: the next look reads and closes it). The flow settles a finished
  switch before it withdraws (`GpuSwitchFlow.Stay`), so a journal is never the only copy of a
  result.
- **After a start** (`TrayContext.CheckGpuSwitchAfterStart`, only when a journal is on the disk):
  one read off the window thread (`GpuSwitchFlow.Settle`), the history gets its entry
  (`gpu-switch-history.json`) before the journal is removed, and a card says *It worked*, or
  that the change waits, was not applied, stopped early, or that the laptop reports something
  else. Whichever read settles the journal first, the result is kept for the card
  (`GpuSwitchApp.TakeSettled`). A variable that cannot be read at that moment decides nothing.
  The status command and the report page read without settling (`GpuSwitchInfo.Read(settle:
  false)`) and leave a damaged history file in place (`GpuHistoryFile(look: true)`). The card is
  shown by whichever read settles (`GpuSwitchApp.Kept`), not only by the check at the start, and
  once per result (`GpuSettled.Key`: a journal that stays is settled again by every read).
- **The firmware of the test:** the history keeps the EC firmware and BIOS of every switch;
  the card and the report name the versions the confirmed directions were made on
  (`GpuHistory.TestedOn`), and after an update the card says the test was made earlier.
- **Three entries, one path:** the Settings card, the Scenarios bar and the Dashboard widget
  `core.gpuMode` all call `GpuSwitchHub.Pick`, which shows the same question and runs the same
  switch under the EC lock.
- **Reports:** *Send a report* opens the form `gpu-switch-report.yml` in the browser with the
  model, the versions and every direction's result filled in. The app sends nothing itself. The
  button is usable once the laptop's full test is complete.
- **The diagnostic package** leaves out the recovery bundle's folder and checksum
  (`Diagnostics.CleanSettings`): the path can hold a Windows account name.
- **Never:** a switch from a scene, a schedule, a shortcut, a link or the command line
  (`--gpu-mode status` only reads); a switch on battery; a write on the older switch; any other
  bit of the variable; a shutdown without the laptop's confirmation that it will switch itself
  on; a write over another program's request.
- **Built to be run without a laptop:** the variable, the method interface, the power state and
  the journal are ports (`Core/GpuSwitch/GpuSwitchPorts.cs`), so every refusal, every failure
  before and after the signal and every outcome after a start is exercised against stand-ins.
- **Measured:** Raider GE78 HX 13V, EC firmware `17S1IMS1.114`, 26 December 2026: Hybrid to
  Integrated card only, the laptop back in Windows with the mode confirmed under two minutes
  after the click. 26-27 December 2026: the full test, all six directions, each with the laptop
  back in the picked mode; in *Dedicated card only* a display on a USB-C port stayed dark.
- **Code:** `Core/GpuSwitch/`; `UI/GpuSwitchHub.cs`, `UI/SettingsGpuSwitch.cs`,
  `UI/Controls/GpuModeStrip.cs`, `UI/Controls/GpuModeBar.cs`,
  `UI/Dash/Widgets/GpuModeWidget.cs`; `Forms/GpuConsentForm.cs`, `Forms/GpuGuideForm.cs`,
  `Forms/GpuSwitchCards.cs`.
