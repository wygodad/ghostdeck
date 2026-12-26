# The MSI WMI schema: what GhostDeck needs from Windows, and the one thing a fresh Windows is missing

> *Unofficial project - not affiliated with or endorsed by MSI. "MSI" and "MSI Center" are
> trademarks of Micro-Star International, used here descriptively only.*

This document explains how GhostDeck reaches the hardware, which system component that path
depends on, and what a freshly installed Windows is missing: a description of MSI's hardware
interface. That description arrives with MSI Center, and since 1.51 GhostDeck can supply one
of its own instead. It comes out of the investigation in
[discussion #56](https://github.com/wygodad/ghostdeck/discussions/56), with every claim below
either measured on real hardware or backed by a public source.

## The three layers

Hardware access is a chain of three independent layers:

```
GhostDeck.exe  (user mode, admin)
   |  System.Management (WMI)
   v
A. SCHEMA          the DESCRIPTION of the method class and its methods
   |               the vendor's: a compiled MOF resource inside msiapcfg.dll
   |               or GhostDeck's own: two class definitions it adds itself
   v
B. TRANSPORT       wmiacpi.sys - Microsoft's built-in ACPI-WMI driver
   |               (device ACPI\PNP0C14; no MSI component in this layer)
   v
C. IMPLEMENTATION  the laptop's firmware: ACPI _WDG table + AML methods
   |               (what the board actually supports)
   v
Embedded Controller
```

The layers really are independent. A machine can have the schema without the firmware
implementation (then every call returns `NotSupported` -
[issue #48](https://github.com/wygodad/ghostdeck/issues/48) is exactly that case), and a
machine can have a fully working firmware without the schema - then the `MSI_ACPI` class
does not exist in Windows at all, and no user-mode software can call it. That second case
is what a fresh Windows install looks like, and it is what discussion #56 reported.

## Where the schema comes from

Windows needs a machine-readable description (a compiled MOF, "BMOF") before it will expose
an ACPI-WMI interface as a WMI class. Microsoft documents three places it can come from, in
priority order: a DLL named by the `MofImagePath` registry value under the `WmiAcpi` service
key, a resource inside `wmiacpi.sys` itself, or a BMOF embedded in the firmware.

MSI uses only the first: a small resource-only DLL, `msiapcfg.dll`, Authenticode-signed by
Micro-Star International. It describes 17 classes (`MSI_ACPI`, `MSI_CPU`, `MSI_VGA`,
`MSI_Power`, the `Package_*` buffer types and others). The "MSI NBFoundation Service"
package, which installs together with MSI Center, deploys it to `C:\Windows\SysWOW64\` and
sets `HKLM\SYSTEM\CurrentControlSet\Services\WmiAcpi\MofImagePath` to point at it. From that
moment Windows' own `wmiacpi.sys` publishes the classes and keeps doing so on every boot.

MSI does **not** embed this schema in the firmware (confirmed independently by the
[msi-ec](https://github.com/BeardOverflow/msi-ec/discussions/98) reverse-engineering work),
and MSI offers **no standalone download** of the component for current laptop models - it
ships only with MSI Center.

## What this means in practice

- **Fresh Windows install:** the `MSI_ACPI` class does not exist, so GhostDeck cannot reach
  the EC through it. There are two ways out. GhostDeck offers to add **its own description**
  of the interface (next section), and works from that moment. Or **MSI Center is installed
  once**, which deploys the vendor's schema; the class simply appears and GhostDeck uses it.
- **MSI Center does not need to run.** Measured on the development machine (2026-08-11):
  GhostDeck stays fully functional with every MSI service stopped.
- **A one-time installation is enough.** Also measured: after uninstalling MSI Center, its
  SDK and the NBFoundation Service completely (zero MSI software left, services deregistered),
  the deployed DLL, the registry value and the registered classes remain, and GhostDeck keeps
  working across reboots. Even MSI's own "MSI Center Cleaner Master" cleanup tool leaves them
  in place. Reinstalling MSI Center later restores the full package cleanly. (All of this was
  measured on one machine, a Raider GE78HX; treat the uninstall part with that caveat.)
- **Independently confirmed on a second machine (2026-08-19).** The reporter whose fresh-install
  observation started this investigation ran the diagnostic script on his GE76 Raider
  (discussion #56): the working `MSI_ACPI` class (29 methods) maps to the same Micro-Star-signed
  `msiapcfg.dll` MOF resource, `MofImagePath` points at that file, and the NBFoundation package
  that deployed it is present - the same picture as the development machine in every checked
  detail.
- Residual note: with all MSI software removed there is no service left watching the file,
  so a future major Windows upgrade or WMI repository rebuild could in principle orphan the
  schema. The fix is the same one-time MSI Center installation.

## GhostDeck's own description of the interface (since 1.51)

A description is not the interface. The interface is in the firmware and is carried by
Windows' own driver; the description only tells Windows which class to show it as, which
method has which number, and what the data looks like. MSI's file is one such description.
GhostDeck can write another.

**What is added.** Two WMI class definitions in the `root\WMI` namespace, under GhostDeck's
own names:

- `GhostDeck_Package32`: the 32-byte package every method takes and returns;
- `GhostDeck_Acpi`: the method block, with the 27 publicly documented methods that use that
  package (numbers 3 to 29, `Get_EC` to `Get_WMI`). GhostDeck itself calls three of them:
  `Get_EC`, `Get_Data` and `Set_Data`, the same three as through MSI's class.

They point at the same two interface GUIDs as MSI's classes, so the calls reach the same
firmware through the same Windows driver.

![Two descriptions, one interface: MSI's classes and GhostDeck's own classes lead through the same Windows driver to the same firmware and the same controller](images/own_wmi_two_descriptions.svg)

**Where the text comes from.** It is written from public sources: the GUIDs, method numbers
and data layout from the Linux kernel documentation of this interface
([msi-wmi-platform](https://docs.kernel.org/wmi/devices/msi-wmi-platform.html)), the class
qualifiers from Microsoft's driver documentation. Nothing is taken from `msiapcfg.dll`, and
that file is neither bundled nor needed.

**How it gets into Windows.** GhostDeck hands the text to Windows' own MOF compiler from
memory. No file is written, `MofImagePath` is not touched, nothing goes into `SysWOW64`, and
no driver or service is involved. Microsoft describes classes added to `root\wmi` this way
as registered with the system until they are deleted.

**The rules.**

- It is offered only on a laptop whose firmware names Micro-Star as the maker, and only when
  Windows has no description of the interface at all. Where MSI's schema is present,
  GhostDeck uses it and adds nothing.
- Never without your word: a card asks at start, the *Add* button under Settings → System
  asks the same question, and the command `GhostDeck.exe --wmi-description add` is the same
  word, typed.
- It is kept only when it works. Right after adding, GhostDeck reads the controller's
  firmware string through the new classes. If the laptop does not answer, the definitions
  are removed again and the card says so; installing MSI Center once remains the way then.
- It can be removed at any time: *Remove* on the card *Description of the laptop's commands*
  under Settings → System, or `GhostDeck.exe --wmi-description remove`. The two definitions
  stay in Windows when GhostDeck's file is deleted, which is why the way back does not depend
  on one copy of the program. GhostDeck stores your refusal before it removes anything, so a
  removed description is not put back at the next start.
- Once you have agreed on a machine, definitions that Windows later loses (a repaired WMI
  repository, a reset) are added again at the next start, with a line in the change history.
  They are kept on the same condition: when the laptop refuses, stays silent, or GhostDeck is
  closed in the ordinary way before it has answered through them, GhostDeck removes them
  again. (When Windows itself is signed out or shut down in those few tens of seconds,
  GhostDeck does not get to do that; it remembers the unfinished check, and the next start
  finishes it the same way.) *Remove* ends the adding again.

![The card that asks before GhostDeck adds its own description of the laptop's commands](images/own_wmi_ask.png)

**What was measured.** On the development machine (Raider GE78HX, EC `17S1IMS1.114`,
Windows 11 26H2, 2026-12-24), next to MSI's own classes: the two definitions compiled in
71 ms and answered 6 ms later, with no restart of anything; `Get_EC` returned the same 32
bytes through both descriptions; of the 256 EC registers read through both, 254 were
identical and the other two were live values that also changed between two reads through
MSI's class; reading was not slower; MSI's classes were unchanged while GhostDeck's were
present and after they were removed. The whole app has since run through its own classes on
that machine.

**What was not measured.** A Windows that never had MSI's schema. That is why the app proves
every machine by itself with a real read before it keeps anything, and why a machine where
the proof fails is left exactly as it was.

**Scope.** This describes the method interface only. Older laptops that GhostDeck reaches
through the backup WMI path ([BACKUP-PATH.md](BACKUP-PATH.md)) use other classes of MSI's
schema, which GhostDeck's description does not cover; on a fresh Windows those laptops still
need MSI Center installed once.

The engineering record has its own document: [OWN-WMI-DESCRIPTION.md](OWN-WMI-DESCRIPTION.md).
It has the exact text that is added, every method, the rules of the start in a table and the
full measurements.

## Why GhostDeck does not deploy MSI's file

The other technical route would be to ship `msiapcfg.dll` itself. At least one open-source
project (HandheldCompanion, for the MSI Claw) bundles this exact DLL, writes `MofImagePath`
and restarts the ACPI-WMI device to make the classes appear, and a community repository
(xchwarze/msi) goes further still and redistributes the whole NBFoundation package extracted
from official installers. GhostDeck does neither:

- redistributing an MSI-signed system component raises licensing questions the project
  cannot resolve;
- it would mean writing to `HKLM` and `SysWOW64` and taking on the role of an installer of
  vendor system components, and overwriting a registry value another package may have set.

Its own description needs none of that.

## What stays true about safety

The security story is unchanged by any of this. GhostDeck installs and bundles **no kernel
driver** (no WinRing0, no NTIOLib, no MsIo64), and disables no Windows security feature. The
transport layer is Microsoft's own `wmiacpi.sys`, present in every Windows installation. The
MSI schema file is a passive data resource - a class description, not executable driver code.
GhostDeck's own description is the same kind of thing: two class definitions and no code.

## References

- [Discussion #56](https://github.com/wygodad/ghostdeck/discussions/56) - the report and
  investigation this document comes from
- [Issue #48](https://github.com/wygodad/ghostdeck/issues/48) - the mirror case: schema
  present, firmware implementation absent
- Microsoft: [Publishing a WMI Schema](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/publishing-a-wmi-schema),
  [Setting the MofImagePath Registry Value](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/setting-the-mofimagepath-registry-value),
  [WMI ACPI Sample](https://learn.microsoft.com/en-us/samples/microsoft/windows-driver-samples/wmi-acpi-sample)
- [BeardOverflow/msi-ec discussion #98](https://github.com/BeardOverflow/msi-ec/discussions/98) -
  firmware does not carry the BMOF
- [Linux kernel: msi-wmi-platform](https://docs.kernel.org/wmi/devices/msi-wmi-platform.html) -
  the same interface documented from the kernel side; the source of GhostDeck's own
  description
- Microsoft: [WMI Class Qualifiers](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/wmi-class-qualifiers),
  [Troubleshooting Specific WMI Problems](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/troubleshooting-specific-wmi-problems)
  (classes compiled into `root\wmi` are registered with the system until deleted),
  [IMofCompiler::CompileBuffer](https://learn.microsoft.com/en-us/windows/win32/api/wbemcli/nf-wbemcli-imofcompiler-compilebuffer)
- [Valkirie/HandheldCompanion](https://github.com/Valkirie/HandheldCompanion) - the project
  that bundles and deploys the DLL for the MSI Claw
- [xchwarze/msi](https://github.com/xchwarze/msi) - community redistribution of the
  NBFoundation package extracted from official installers
