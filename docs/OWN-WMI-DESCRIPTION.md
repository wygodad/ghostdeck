# GhostDeck's own description of the laptop's WMI interface

> *Unofficial project - not affiliated with or endorsed by MSI. "MSI" and "MSI Center" are
> trademarks of Micro-Star International, used here descriptively only.*

Since 1.51 GhostDeck can work on a Windows that never had MSI Center. Such a Windows has no
description of the laptop's control interface, and GhostDeck can add one of its own: two WMI
class definitions, written from public documentation. This document is the engineering record
of that feature: where the text comes from, the exact text, how it gets into Windows and out
again, the rules the app follows, and what was measured.

The plain-language explanation, with the three layers of hardware access and the story of
[discussion #56](https://github.com/wygodad/ghostdeck/discussions/56), is in
[MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md). The short answers are in the [FAQ](FAQ.md).

---

## 1. The short version

- The interface GhostDeck talks to lives in the laptop's firmware and is carried by Windows'
  own driver, `wmiacpi.sys`. Windows shows it as a WMI class only once it has a description of
  it. MSI's description comes with MSI Center. A fresh Windows has none.
- GhostDeck's description is two class definitions in the `root\WMI` namespace, under its own
  names: `GhostDeck_Package32` and `GhostDeck_Acpi`. They carry the same two interface GUIDs
  as MSI's classes, so a call through them reaches the same firmware through the same driver.
- The text is written from the Linux kernel documentation of this interface and from
  Microsoft's driver documentation. MSI's file is not read, copied, bundled or needed.
- Nothing else is added: no file, no registry value, no driver, no service.
- It is added only after the owner agreed, only on an MSI laptop, only where Windows has no
  description at all, and it is kept only when a real read through it succeeds. The owner
  agrees with a click on the card, or by typing the command (§9). Where they agreed before and
  Windows has lost the classes since, the classes are put back at the start without a card,
  and the change history says so (§7).
- It can be removed from Settings → System and from a command line.

![Two descriptions, one interface: MSI's classes and GhostDeck's own classes carry the same two interface GUIDs, so both lead through Windows' ACPI-WMI driver to the same firmware method interface and the same controller](images/own_wmi_two_descriptions.svg)

## 2. The public sources

| What | Source |
|---|---|
| The two interface GUIDs, the class layout, the method names and numbers, the direction of each method's data, the 32-byte package | Linux kernel documentation, [MSI WMI Platform Features (`msi-wmi-platform`)](https://docs.kernel.org/wmi/devices/msi-wmi-platform.html), section "WMI interface description". It prints the MOF listing of the interface: the classes `Package`, `Package_32` and `MSI_ACPI` with methods 1 to 29. |
| How a call is laid out | The same page: every method takes a 32-byte buffer, the first input byte selects the subfeature to be accessed, and the first output byte says whether the call succeeded (zero on failure). This is how GhostDeck has always called `Get_Data` and `Set_Data`: byte 0 carries the EC address, and the value is byte 1 of the answer, right after the status byte. |
| What `Get_EC` returns | The same page: a flag byte and the controller's firmware version string. GhostDeck reads the firmware string from it to recognise the model. |
| The qualifiers a class must have to be served by Windows' WDM provider (`WMI`, `Dynamic`, `Provider("WmiProv")`, `guid`, `WmiDataId`, `WmiMethodId`) | Microsoft, [WMI Class Qualifiers](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/wmi-class-qualifiers) |
| The compiler | Microsoft, [IMofCompiler::CompileBuffer](https://learn.microsoft.com/en-us/windows/win32/api/wbemcli/nf-wbemcli-imofcompiler-compilebuffer) (Windows SDK, `wbemcli.h`) |
| That a class compiled into `root\wmi` is registered with the system and stays until deleted | Microsoft, [Troubleshooting Specific WMI Problems](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/troubleshooting-specific-wmi-problems) |

One call, as the app makes it through either description:

![One call, one 32-byte package: reading register 0xD4 with Get_Data sends the address in byte 0; the answer carries the status in byte 0 and the value in byte 1](images/own_wmi_call_package.svg)

The kernel page also carries a warning that applies to any software on this interface: poking
the embedded controller at random can damage the machine. A description calls nothing.
GhostDeck's writes are the ones listed in [TECHNICAL.md](TECHNICAL.md) §19.9, and they are the
same whichever description the calls go through.

## 3. What is added to Windows

Two class definitions in `root\WMI`:

| Class | What it is | GUID |
|---|---|---|
| `GhostDeck_Package32` | the 32-byte package every method takes and returns | `ABBC0F63-8EA1-11d1-00A0-C90629100000` |
| `GhostDeck_Acpi` | the method block: `InstanceName`, `Active` and 27 methods | `ABBC0F6E-8EA1-11d1-00A0-C90629100000` |

### 3.1 The text

This is everything GhostDeck hands to Windows, as `OwnSchema.MofText()` builds it:

```
#pragma namespace("\\\\.\\root\\WMI")

[WMI, Locale("MS\\0x409"),
 Description("GhostDeck schema v1: 32-byte package"),
 guid("{ABBC0F63-8EA1-11d1-00A0-C90629100000}")]
class GhostDeck_Package32
{
    [WmiDataId(1), read, write, Description("32 bytes of data")] uint8 Bytes[32];
};

[WMI, Dynamic, Provider("WmiProv"), Locale("MS\\0x409"),
 Description("GhostDeck schema v1: firmware methods"),
 guid("{ABBC0F6E-8EA1-11d1-00A0-C90629100000}")]
class GhostDeck_Acpi
{
    [key, read] string InstanceName;
    [read] boolean Active;
    [WmiMethodId(3), Implemented, read, write, Description("Return the contents of a package")] void Get_EC([out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(4), Implemented, read, write, Description("Set the contents of a package")] void Set_EC([in, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(5), Implemented, read, write, Description("Return the contents of a package")] void Get_BIOS([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(6), Implemented, read, write, Description("Set the contents of a package")] void Set_BIOS([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(7), Implemented, read, write, Description("Return the contents of a package")] void Get_SMBUS([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(8), Implemented, read, write, Description("Set the contents of a package")] void Set_SMBUS([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(9), Implemented, read, write, Description("Return the contents of a package")] void Get_MasterBattery([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(10), Implemented, read, write, Description("Set the contents of a package")] void Set_MasterBattery([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(11), Implemented, read, write, Description("Return the contents of a package")] void Get_SlaveBattery([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(12), Implemented, read, write, Description("Set the contents of a package")] void Set_SlaveBattery([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(13), Implemented, read, write, Description("Return the contents of a package")] void Get_Temperature([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(14), Implemented, read, write, Description("Set the contents of a package")] void Set_Temperature([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(15), Implemented, read, write, Description("Return the contents of a package")] void Get_Thermal([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(16), Implemented, read, write, Description("Set the contents of a package")] void Set_Thermal([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(17), Implemented, read, write, Description("Return the contents of a package")] void Get_Fan([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(18), Implemented, read, write, Description("Set the contents of a package")] void Set_Fan([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(19), Implemented, read, write, Description("Return the contents of a package")] void Get_Device([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(20), Implemented, read, write, Description("Set the contents of a package")] void Set_Device([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(21), Implemented, read, write, Description("Return the contents of a package")] void Get_Power([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(22), Implemented, read, write, Description("Set the contents of a package")] void Set_Power([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(23), Implemented, read, write, Description("Return the contents of a package")] void Get_Debug([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(24), Implemented, read, write, Description("Set the contents of a package")] void Set_Debug([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(25), Implemented, read, write, Description("Return the contents of a package")] void Get_AP([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(26), Implemented, read, write, Description("Set the contents of a package")] void Set_AP([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(27), Implemented, read, write, Description("Return the contents of a package")] void Get_Data([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(28), Implemented, read, write, Description("Set the contents of a package")] void Set_Data([in, out, id(0)] GhostDeck_Package32 Data);
    [WmiMethodId(29), Implemented, read, write, Description("Return the contents of a package")] void Get_WMI([out, id(0)] GhostDeck_Package32 Data);
};
```

`GhostDeck.exe --wmi-description status` tells whether these two classes are in Windows, and
anyone can read them there with `Get-CimClass -Namespace root/WMI -ClassName GhostDeck_Acpi`.

### 3.2 The methods

![27 methods declared, numbers 3 to 29; GhostDeck calls three of them: Get_EC, Get_Data and Set_Data](images/own_wmi_methods.svg)

| No. | Method | Data | Called by GhostDeck |
|---|---|---|---|
| 3 | `Get_EC` | out | **yes**: the firmware string, and the proof after adding (§6) |
| 4 | `Set_EC` | in | no |
| 5, 6 | `Get_BIOS`, `Set_BIOS` | in, out | no |
| 7, 8 | `Get_SMBUS`, `Set_SMBUS` | in, out | no |
| 9, 10 | `Get_MasterBattery`, `Set_MasterBattery` | in, out | no |
| 11, 12 | `Get_SlaveBattery`, `Set_SlaveBattery` | in, out | no |
| 13, 14 | `Get_Temperature`, `Set_Temperature` | in, out | no |
| 15, 16 | `Get_Thermal`, `Set_Thermal` | in, out | no |
| 17, 18 | `Get_Fan`, `Set_Fan` | in, out | no |
| 19, 20 | `Get_Device`, `Set_Device` | in, out | no |
| 21, 22 | `Get_Power`, `Set_Power` | in, out | no |
| 23, 24 | `Get_Debug`, `Set_Debug` | in, out | no |
| 25, 26 | `Get_AP`, `Set_AP` | in, out | no |
| 27 | `Get_Data` | in, out | **yes**: reading an EC register |
| 28 | `Set_Data` | in, out | **yes**: writing an EC register |
| 29 | `Get_WMI` | out | no |

Declaring a method calls nothing. The app calls the same three methods as it does through
MSI's class. The other 24 are declared so that the description matches the public one and a
later feature does not need a second version of the classes.

### 3.3 How it differs from MSI's classes

- **The names.** `GhostDeck_Acpi` and `GhostDeck_Package32` instead of `MSI_ACPI` and
  `Package_32`. A name of its own means GhostDeck never creates, replaces or deletes a class
  that MSI's software owns, and the two descriptions can sit side by side.
- **The marker.** Both classes start their `Description` with `GhostDeck schema v1:`. That is
  how the app tells its own classes from a class of the same name that is not its own, which
  it never touches. The version in the marker lets a later text replace an older set.
- **Fewer methods.** MSI's class on the development machine has 40 methods. GhostDeck's has
  the 27 that the kernel documentation lists with the 32-byte package. Left out are the two
  that take the 16-byte package (numbers 1 and 2: they would need a third class and nothing in
  the app calls them) and the ones the public listing does not have.

Everything above the class names is unchanged: the same package layout, the same three
methods, one call at a time under the same lock in `Core/Ec.cs`. The kernel documentation
notes that the firmware's control method is not thread-safe, so that discipline matters with
either description.

## 4. How it is added

The text is built in memory and handed to Windows' own MOF compiler through
`IMofCompiler::CompileBuffer`, the COM class behind `mofcomp.exe`.

- **From memory, not from a file.** The compile runs in an elevated process. With no file on
  disk there is nothing another process could swap between writing and compiling.
- **No reliance on compiler flags.** Microsoft documents the class and instance flags of
  `CompileBuffer` as ignored, so nothing depends on a "create only" flag. The names are the
  app's own, and both are looked up before compiling.
- **No `#pragma autorecover`.** That would need a file on disk for Windows to recompile from.
  The app itself puts the classes back when Windows loses them (§7).

`OwnSchema.Add` does this, in order:

1. looks both names up. A class of either name without the marker stops everything;
2. if both are there in the current version, there is nothing to do;
3. removes a set of its own that is older or only half there;
4. compiles the text;
5. looks both classes up again. If either is missing, or the compiler reported an error, it
   removes whatever it added and returns the reason. A look that fails right after the
   compiler has run ends the same way.

The result (`OwnSchemaAdded`) says three things: whether both classes are in Windows now,
whether this call put them there, and, with an error, whether taking them out again could be
confirmed. A caller takes out again only what its own call added: a complete set in the current
version that was in Windows before the call stays as it was. An older or half set is another
matter: step 3 replaces it, so it is gone also when the adding fails afterwards. A failed call
ends in one of three ways, and the app says which (§6, §9):

- **it could not be added**: Windows did not answer a look, a class of the name is not
  GhostDeck's, or the compiler refused. The message says only that, and claims nothing about
  what is in Windows (an older or half set may have been replaced on the way). The result
  also says whether the call got as far as changing Windows (`Changed`): one that did not
  decides nothing, and the stored consent stays as it was;
- **added and taken out again**: the laptop did not answer, and nothing of the description is
  left;
- **not confirmed**: the removal could not be confirmed, so something of the description may
  still be in Windows, and the message says where to look.

## 5. Why Windows serves classes added this way

`wmiacpi.sys` registers the interface GUIDs it finds in the firmware's `_WDG` table whether or
not Windows has a description of them. The WDM provider (`WmiProv`) then serves any class in
`root\WMI` by its `guid` qualifier. A class definition that names a registered GUID is
therefore answered by the firmware behind that GUID, whatever the class is called.

Microsoft describes the same thing from a driver author's side in "Troubleshooting Specific
WMI Problems": compiling a driver's MOF with `mofcomp -N:root/wmi` "actually registers the new
WMI class data with the system", and classes added that way stay until they are deleted.

It follows that the description helps only where the firmware has the method interface. A
laptop whose firmware does not list the method GUID answers `NotSupported` through any
description ([issue #48](https://github.com/wygodad/ghostdeck/issues/48)).

## 6. The proof on every machine

The feature was built and measured on a machine that also has MSI's description (§10). A
Windows that never had it could not be measured in advance, so the app does not assume: it
proves each machine with a real call before it keeps anything.

![After Add: the two classes are compiled, looked up again, and a real Get_EC call through them decides. An answer keeps the description; anything else removes it again](images/own_wmi_add_and_proof.svg)

After *Add* (`TrayContext.AddOwnSchema`):

1. the app looks for MSI's class itself once more (`OwnSchema.VendorDescribed`): the card can
   wait for hours, and MSI's software may have been installed in the meantime. If the class is
   there, nothing is added, a card says so, and the app goes on through MSI's classes. If
   Windows does not say whether it is there, nothing is added either, and the card asks to
   try again: only a plain "no" lets the description in;
2. `OwnSchema.Add` compiles the two classes;
3. the app switches its session to them (`Ec.UseOwnClasses`, which also drops the cached
   firmware string, so the next probe is a real call);
4. it calls `Get_EC` through the new classes;
5. **a firmware string came back:** the classes stay, the consent is stored, a line goes into
   the change history, and the app comes alive at once through the same path as a late probe
   (`AfterLateProbe`): the model is recognised, the hotkeys that need the controller are
   registered, and a scene schedule window that is running comes into force at the next poll.
   No restart of the app or of Windows;
6. **anything else:** the classes this click added are removed again, the consent is set to
   "not again", and a card says so with the reason. With the removal confirmed the machine is
   as it was, and installing MSI Center once remains the way. Classes that were in Windows before the click
   are left as they were. If the removal cannot be confirmed, the card says that the
   description, or a part of it, may still be in Windows, and Settings → System shows it with
   *Remove* (§8, §9).

The cards that close an *Add*:

![The cards after Add: the laptop answered; it answered but the model is not in the database; it did not answer and the description was taken out again; the removal could not be confirmed; the description could not be added; MSI's description is there after all](images/own_wmi_add_results.png)

The same proof guards the classes put back at the start (§7). Their line in the change history
is written once the laptop has answered through them. While it has not, because Windows is
still coming up right after sign-in, the retry of the start asks again, up to three times, ten
seconds apart (three is the limit for the whole start, whatever the retries were for). If the
laptop stays silent to the end, the app removes the classes this start put back, and the
history has both lines. "Removes" means that the app asks Windows to delete them: when Windows
refuses, the history says that instead. Three more rules of that trial
(`TrayContext.EndOwnTrial`, `EndOwnTrialForExit`):

- a refusal for good that comes only at a retry ends the trial at once: the classes are
  removed and the consent is set to "not again", as at a start that got that answer straight
  away;
- the data blocks of the backup path are asked only after that, so their answer is never
  taken for a proof of these classes;
- when GhostDeck is closed during the trial (*Exit*, or an update installed from the app), the
  classes this start put back are removed on the way out. The consent stays, and the next
  start tries again. Classes that were in Windows before this start are not on trial and stay.

**A trial that Windows cuts short.** When Windows is signed out or shut down during the
trial, the app is ended without its ordinary way out and cannot remove anything. For that the
trial is also written into the settings (`AppSettings.OwnSchemaTrial`, set when the trial
begins and cleared when it is settled), and the next start settles it by the same rules: an
answer keeps the classes and writes the line into the history, a refusal takes them out and
sets the consent to "not again", and silence leaves it to the retry of that start.

The whole trial in one picture:

![Classes put back at the start are on trial: an answer keeps them, silence through three retries removes them and keeps the consent, a refusal for good removes them and withdraws the consent; closing GhostDeck removes them on the way out, and a Windows sign-out or shutdown leaves a note that the next start settles](images/own_wmi_trial.svg)

## 7. The rules of the start

`OwnSchema.Decide` takes four things: the outcome of the probe through MSI's classes, the
state of GhostDeck's own classes, the stored consent, and whether the firmware names
Micro-Star as the maker (`Smbios.IsMsi`, SMBIOS "System Manufacturer").

![What GhostDeck decides at start: nothing is added unless MSI's class is missing, no complete set of GhostDeck's own classes is there and no foreign class of their name, the laptop is an MSI one, and the owner has agreed on this machine](images/own_wmi_start_decision.svg)

The same as a table:

| Probe through MSI's classes | Own classes | Consent | What happens |
|---|---|---|---|
| anything but `ClassMissing` | any | any | nothing. A class that is there and refuses the call, or has no instance, is the firmware speaking, and a description changes nothing about it |
| `ClassMissing` | present | any | they are used. Nothing changes in Windows |
| `ClassMissing` | missing | given | they are added again without a card. The line in the change history is written once the laptop has answered through them (§6) |
| `ClassMissing` | missing | never asked | the consent card, on an MSI laptop only |
| `ClassMissing` | missing | removed by the owner | nothing. The card under Settings → System offers *Add* |
| `ClassMissing` | a class of the name that is not GhostDeck's, or the state could not be read | any | nothing |

`AppSettings.OwnSchemaConsent` holds 0 (never asked), 1 (agreed) or 2 (removed by the owner,
or an attempt that failed). It belongs to the machine: it is not carried over when settings
are imported from a file. It is kept with the settings of the Windows account, while the
classes are in Windows for every account: on a computer where two accounts run GhostDeck, one
account's *Remove* does not withdraw the consent the other one gave.

More rules:

- **One more look before anything is added or asked.** `ClassMissing` is concluded from a
  call, and a call can end "not found" for another reason. So the app also asks Windows for
  MSI's class itself (`OwnSchema.VendorDescribed`). If the class is there, or Windows cannot
  be asked, nothing is added and nobody is asked.
- **The same rules run again from the retry of the start.** When Windows is not ready right
  after sign-in, the first probe ends as a passing failure, which says nothing about the
  description. The retry that finds Windows answering and MSI's class missing then uses
  GhostDeck's own classes, puts them back, or shows the card, exactly as the start would have
  (`TrayContext.ProbeAgain`).
- Classes put back at the start that the laptop refuses for good, at once or at a retry, are
  removed again, and the consent is set to 2, so they are not put back at every start.
- *Add* under Settings → System is offered by the same word: only where Windows says plainly
  that MSI's class is missing.
- The card is not shown, and *Add* is not offered under Settings → System, where the method
  class is missing but MSI's data-block classes answer. That is an older MSI description
  without the method class, on firmware that has no method interface for GhostDeck's classes
  to describe either (such laptops are the subject of [BACKUP-PATH.md](BACKUP-PATH.md)).
- *Later* on the card leaves the consent at 0, so the card returns at the next start.

A one-shot command and the diagnostic package use `Ec.ProbeFirmwareWithOwn`: MSI's classes
first, and where Windows has none of them, GhostDeck's own when they were added earlier.
Nothing is ever added on those paths.

## 8. Removing

*Remove* on the Settings card asks first. Then the owner's "no" is stored in the settings file
**before** anything is removed (`OwnSchema.Decline`). With the earlier consent still on disk,
the next start would find the classes gone and put them back without asking. If the file
cannot be written, nothing is removed and a card says why. After that:

- **classes the laptop has not answered through** are deleted at once, and the app does not
  restart: a spare next to MSI's description that arrived later, classes on trial (§6), or a
  set from before the start that stays silent;
- **classes the laptop has answered through** are deleted after the tray has shut down
  (`Program.cs`, after `Application.Run` returns), so nothing is cut off in the middle of a
  write. The app then starts again. The restart goes through `cmd` with a wait of about two
  seconds: while the old process is alive its "show your window" event still exists, and a new
  instance would only signal it and leave.

Which of the two it is, is looked at when the owner confirms, not when the question came up
(`RemoveOwnSchemaNow`): the retry of the start goes on behind an open question, and a trial
that ended by itself in the meantime leaves nothing to remove and nothing to write twice. The
other way round, the laptop can answer through the classes while the question is open. Removing
would then restart the app, which that question did not say, so it is asked again in its other
wording before anything is removed (`RemoveAnswerStands`).

![The two questions of Remove, for a description that is not in use and for one GhostDeck works through, and the card shown when the decision could not be saved](images/own_wmi_remove.png)

The line in the change history is written after the removal, and says so when Windows kept a
class.

`OwnSchema.Remove` deletes the method class first, then the package, and only classes that
carry the marker. A part that is left behind (one class of the two, after a removal that
Windows refused half-way) is of no use to the app: the Settings card names it and offers
*Remove*, and *Add* replaces it.

The two definitions stay in Windows when GhostDeck's executable is deleted. That is why the
way back does not depend on one copy of the program: any copy of GhostDeck can remove them,
from the card or from a command line (§9).

## 9. What the owner sees

**The consent card**, at start and after *Add* under Settings → System:

![The card that asks before GhostDeck adds its own description of the laptop's commands](images/own_wmi_ask.png)

**The card *Description of the laptop's commands* under Settings → System.** It exists only
where it has something to say (`OwnSchemaView.Show`): GhostDeck's classes are in Windows, or
they could be added. It names the state in one sentence (in use, present but not in use,
incomplete or out of date, missing) and has one button, *Add* or *Remove*. "In use" is said
only once the laptop has answered through the classes: not for classes on trial (§6), and not
for a set from before the start that stays silent. A laptop that works through MSI's
description and holds none of GhostDeck's never sees this card.

![The card Description of the laptop's commands under Settings → System in its four states: not added, added and in use, in Windows but not in use, incomplete or out of date](images/own_wmi_settings_card.png)

**The change history** gets a line when the description is added, removed, or put back at
start after Windows lost it. Each line is written after the fact: once the laptop has answered
through the classes, or once they are gone. Classes that were put back at a start and removed
again without an answer leave both lines, since Windows was changed twice.

**The diagnostic package**: `wmi-interface.txt` names the classes in use and the state of
GhostDeck's own.

**The command line** ([CLI.md](CLI.md)):

| Command | What it does |
|---|---|
| `GhostDeck.exe --wmi-description status` | read-only, no administrator rights: is MSI's description in Windows, and is GhostDeck's own |
| `GhostDeck.exe --wmi-description add` | adds GhostDeck's description under the same rules as the card (an MSI laptop, MSI's class missing, kept only after a successful read). When the read fails, only what the command itself added is taken out again, and the answer says when something of it may still be in Windows. Administrator |
| `GhostDeck.exe --wmi-description remove` | stores the refusal in the settings, then removes the description. Nothing is removed when the settings cannot be written. Administrator |

`add` and `remove` refuse while the tray app is running (the card is the way there). The
command runs locally only: it never travels over the app's pipe and cannot be reached through
a `ghostdeck://` link.

## 10. Measured, and not measured

Raider GE78HX, EC `17S1IMS1.114`, Windows 11 26H2 (build 26300), 2026-12-24. A stand-alone
probe added the same two definitions next to MSI's classes and made the same calls through
both:

![Measured: 254 of 256 EC registers identical through both descriptions, the other two (0x68 and 0xDD) live values; the whole read took 3138 ms through GhostDeck's classes and 3846 ms through MSI's](images/own_wmi_measured.svg)

| Check | Result |
|---|---|
| Compiling both classes | 71 ms |
| First instance of the own method class | after 6 ms, at the first try, with no restart of anything |
| Instance | `ACPI\PNP0C14\0_0`, the same one MSI's class has |
| `Get_EC` through the own classes against MSI's | all 32 bytes identical |
| `Get_Data`, all 256 registers | 254 identical. The other two (`0x68`, `0xDD`) also differed between two reads through MSI's class: live values. Every answer had status 1 |
| Time of a 256-register read | 3138 ms through the own classes, 3846 ms through MSI's |
| The compiled package against MSI's `Package_32` | the same: `uint8[]`, `MAX=32`, `WmiDataId=1` |
| MSI's classes while the own were present, and after removal | unchanged (`Get_EC`, `MofImagePath`, 40 methods) |
| After removal | neither class left, looked up on a new connection |

All 27 declared methods match MSI's class on that machine in name, number and direction of
the data. On 2026-12-25 the whole app ran through its own classes on that machine, with the
test switch of §12.

**Not measured:** a Windows that never had MSI's description. That is the reason for §6: every
machine is proven by a real read, and a machine where the proof fails is left as it was.

## 11. Scope, and what GhostDeck still does not do

- **The method interface only.** Older laptops that GhostDeck reaches through the backup WMI
  path ([BACKUP-PATH.md](BACKUP-PATH.md)) talk through other classes of MSI's schema
  (`MSI_System`, `MSI_CPU` and others). The kernel documentation does not describe those, and
  GhostDeck's description does not cover them. On a fresh Windows such a laptop still needs
  MSI Center installed once.
- **No MSI file.** GhostDeck does not bundle `msiapcfg.dll` and does not write the
  `MofImagePath` registry value. Redistributing an MSI-signed system component has unresolved
  licensing, and that registry value belongs to whoever set it.
- **No driver, no service.** The transport is Microsoft's `wmiacpi.sys`, which every Windows
  has. A class definition is passive data, not code.
- **Nothing where MSI's description is present.** GhostDeck uses MSI's classes there and adds
  nothing.

The consent rules are part of the project's "installs nothing" promise:
[TECHNICAL.md](TECHNICAL.md) §19.10 and §19.11.

## 12. Testing on a machine that has MSI's description

`GhostDeck.exe --own-wmi-only` starts the tray app as it would start on a Windows without
MSI's description: the probe through MSI's classes is not made, and the backup path and MSI's
data blocks are not used. The consent card comes up, and after *Add* everything goes through
GhostDeck's own classes. The device line of the tray menu carries `(test)`. The switch changes
nothing in Windows by itself and is not stored: the next ordinary start behaves as always.

## 13. Where the code is

| File | What |
|---|---|
| `Core/OwnSchema.cs` | the text, `Decide`, `State`, `TryLook`, `VendorDescribed`, `Add`, `Remove`, `Decline`, the compiler interface |
| `Core/Ec.cs` | `UseOwnClasses`, `ThroughOwnClasses`, `ProbeFirmwareWithOwn`; `SessionLocked` takes the class names from the pair in use |
| `TrayContext.cs` | `StartOwnSchema`, `ProbeAgain` (the retry of the start), `EndOwnTrial`, `EndOwnTrialForExit` and `MarkOwnTrial` (classes put back and not proven), the consent card, `AddOwnSchema`, `RemoveOwnSchema` and `RemoveOwnSchemaNow`, `AfterLateProbe` |
| `Core/AppSettings.cs` | `OwnSchemaConsent`, `OwnSchemaTrial`: both belong to the machine and are not imported from a file |
| `Program.cs` | the test switch; removal after the tray has shut down, and the restart |
| `UI/SettingsPage.cs` | the card under Settings → System |
| `Core/Cli.cs` | `--wmi-description` |
| `Core/Smbios.cs` | `IsMsi` |
| `Core/Diagnostics.cs` | the two lines in `wmi-interface.txt` |

## 14. References

- Linux kernel documentation:
  [MSI WMI Platform Features (`msi-wmi-platform`)](https://docs.kernel.org/wmi/devices/msi-wmi-platform.html) -
  the public description of this interface, and the source of GhostDeck's own
- Microsoft: [WMI Class Qualifiers](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/wmi-class-qualifiers)
- Microsoft: [Troubleshooting Specific WMI Problems](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/troubleshooting-specific-wmi-problems)
- Microsoft: [IMofCompiler::CompileBuffer](https://learn.microsoft.com/en-us/windows/win32/api/wbemcli/nf-wbemcli-imofcompiler-compilebuffer)
- Microsoft: [Publishing a WMI Schema](https://learn.microsoft.com/en-us/windows-hardware/drivers/kernel/publishing-a-wmi-schema)
- [MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md) - the three layers, MSI's own schema file, and the
  investigation of discussion #56
- [TECHNICAL.md](TECHNICAL.md) §62 (the schema investigation), §19.10 and §19.11 (what
  GhostDeck adds to a system, and under which rules)
