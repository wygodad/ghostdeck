# Graphics mode switch (experimental)

From 1.51 GhostDeck can change the laptop's graphics mode, **Hybrid**, **Dedicated card only** or
**Integrated card only**, without MSI Center. This is the switch MSI's software calls *GPU Switch*
and most people call the MUX.

The feature is **off by default** and **experimental**. Turning it on takes a few deliberate
steps, every switch asks once more, and every switch ends with the laptop shutting down and
starting again. Nothing in GhostDeck changes the mode by itself: no scene, schedule, shortcut or
command line.

- [1. In short](#1-in-short)
- [2. The three modes](#2-the-three-modes)
- [3. Which laptops get what](#3-which-laptops-get-what)
- [4. Turning it on](#4-turning-it-on)
- [5. Switching](#5-switching)
- [6. What GhostDeck writes, address by address](#6-what-ghostdeck-writes-address-by-address)
- [7. What stops a switch, and what happens when one fails](#7-what-stops-a-switch-and-what-happens-when-one-fails)
- [8. History, reports and the confirmed list](#8-history-reports-and-the-confirmed-list)
- [9. Command line](#9-command-line)
- [10. Files and settings](#10-files-and-settings)
- [11. Sources](#11-sources)
- [12. Where it lives in the code](#12-where-it-lives-in-the-code)

## 1. In short

| | |
|---|---|
| **Where** | Settings → *Experimental* → *Graphics mode (MUX)*. Once the laptop has been through every direction (or its model is on the confirmed list), also a bar on the Scenarios tab and a Dashboard widget. |
| **What it changes** | One firmware setting of the laptop (two bits) and two registers of its controller, then Windows shuts down. Section 6 lists every address. |
| **How long** | The laptop switches off, switches on by itself and starts twice. On the development laptop the whole change took under two minutes. |
| **Which laptops** | GhostDeck asks the laptop. A laptop that reports the three-mode switch can use it; an older two-mode switch is shown and not changed. Section 3. |
| **Tested on** | Developed on a Raider GE78 HX 13V (EC firmware `17S1IMS1`), which has been through the full test: all six directions. Any model whose firmware reports the same switch works the same way, and is marked as unconfirmed until an owner's full test is reported (section 8). |
| **Risk** | Writing to a firmware setting and to the controller is at your own risk. Once the signal has been sent a change cannot be taken back, only switched again. |
| **Automation** | None, on purpose. |

![The Graphics mode card under Settings → Experimental with switching turned on: the three mode tiles, the state, the buttons, and the switches made on this laptop](images/gpu_switch_settings.png)

## 2. The three modes

![Three graphics modes: Hybrid, Dedicated card only, Integrated card only](images/gpu_switch_modes.svg)

| Mode | The laptop's own screen | Other displays | Good for |
|---|---|---|---|
| **Hybrid (both cards)** | driven by the integrated card; the dedicated card joins in for games and heavy programs | all outputs work | every day |
| **Dedicated card only** | wired straight to the dedicated card | displays connected through USB-C may not work | the highest frame rates |
| **Integrated card only** | driven by the integrated card; the dedicated card is switched off | the outputs wired to the dedicated card show nothing | the longest battery life |

The laptop's own screen is meant to work in every mode. Which modes a laptop offers is read from the laptop;
some offer two of the three, and GhostDeck shows only those.

**Why a restart.** Which card owns the panel is settled between the firmware and the graphics
drivers while the laptop starts, so a change of mode needs a start. MSI documents the mode change
as one that needs a restart ([MSI FAQ](https://us.msi.com/faq/8805),
[MSI's MUX explainer](https://uk.msi.com/blog/what-is-mux-switch-what-It-can-do-for-you)); the
[FAQ](FAQ.md#can-ghostdeck-switch-the-mux---discrete-gpu-direct-mode-独显直连) has the longer
explanation, including why other brands' "instant" switches are a different thing.

## 3. Which laptops get what

There is no list of models to be on. GhostDeck asks the laptop three things, in this order.

![Which laptops get what: three questions and what the owner sees after each answer](images/gpu_switch_paths.svg)

1. **Does the laptop have MSI's newer control interface?** The method interface of
   [MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md), version 2 or later. Older laptops (a GS75 from 2019,
   for one) do not have it. The card then says that GhostDeck knows no graphics switch on this
   laptop, and nothing can be turned on.
2. **Does it report the three-mode switch?** One bit of the laptop's firmware setting says so
   (section 6). A laptop without it either has the **older two-mode switch**, which the card
   shows and GhostDeck never changes, or no switch at all.
3. **Is the model on the confirmed list?** Models from which an owner reported a full test:
   every direction between the modes the laptop offers (section 8). On a confirmed model
   switching is offered in three places from the start. On any other model that reports the
   switch it works too, with two differences: the consent has one more box, *"Nobody has
   confirmed the switch on this model yet. I may be the first."*, and the bar and the widget
   open once that laptop has been through every direction itself (section 5). Until then the
   Settings card is the place to switch.

What the card says, state by state:

| The card says | What it means |
|---|---|
| *The switch is recognised and ready.* | Three-mode switch reported, a mode GhostDeck understands, nothing waiting. |
| *This laptop has the older two-mode switch. GhostDeck shows it and does not change it.* | Read only. |
| *This laptop does not report a graphics switch that GhostDeck knows.* | Nothing to turn on. |
| *The switch is there, but the laptop is not answering the calls needed to use it right now.* | The method interface did not answer. Try *Read again*. |
| *The laptop stores the graphics mode in a form GhostDeck does not know, so nothing will be written.* | The setting is too short or holds a mode value GhostDeck has no name for. |
| *A change to "…" is already saved and waits for a full shutdown of the laptop.* | A mode was asked for (by GhostDeck or by MSI's software) and the laptop has not been through a full shutdown since. |
| *Connect the power adapter first. The switch does not start on battery.* | The laptop runs on battery. A mode can still be picked; the question before the switch says the same and does not let it start. |
| *The last "Stay in the current mode" was not confirmed, so a change may still be waiting.* | The withdrawal was sent and the laptop did not confirm it (section 5). |
| *The last switch to "…" stopped after its signal, and it is not known whether the laptop took it.* | The signal went out without the laptop's confirmation, or the setting changed or could not be read after it (section 7). The switch is named by the mode it asked for; a request that stands in the setting now and is another one is said after it. *Stay in the current mode* asks the laptop to stay. |
| *During the last switch to "…" another program sent a request to the laptop, so the laptop may have taken that mode.* | GhostDeck sent nothing itself (section 7). *Stay in the current mode* asks the laptop to stay. |
| *The change is saved in the laptop. The laptop did not confirm that it will switch itself on…* | GhostDeck did not shut the laptop down (section 7). Shut it down yourself. |
| *The last switch worked, but its result could not be saved to the history.* | The history file could not be written. Nothing waits; *Read again* tries again. |
| *Nothing is waiting. GhostDeck's own note of the last operation could not be removed yet.* | The switch or the withdrawal is through and only the journal file could not be removed (a file in use). *Read again* tries again. |
| *GhostDeck's note of the last switch cannot be read, so it is not known whether a change is waiting.* | The journal file is damaged. *Stay in the current mode* looks at the laptop and settles it. |

**A switch that offers two of the three modes.** Some laptops report the three-mode switch and
offer only two of its modes, for example no *Dedicated card only*. The card then has two tiles,
and the laptop's full test has two directions instead of six.

![The card on a laptop whose switch offers two modes: two tiles and a test of two directions](images/gpu_switch_settings_two_modes.png)

## 4. Turning it on

*Turn on switching* on the card opens the consent. Its button works only when every step is done.

![The consent card: the guide, the recovery bundle, the boxes to tick and the phrase to type](images/gpu_switch_consent.png)

1. **Read the safety guide.** *Read here* opens it inside GhostDeck, *Open as a file* in your own
   text editor. It says what the switch does, what to prepare, and what to do, in order, when
   something does not go as expected.
2. **Create the recovery bundle.** *Choose a folder*, best on a USB stick. GhostDeck saves the
   firmware setting exactly as it is now, together with the guide.
3. **Tick the boxes.** Four on every laptop: the bundle is copied outside the laptop; the writes
   are at your own risk; a change cannot be taken back once its signal went out, only switched
   again; when the laptop does not start by itself after the shutdown, you press the power button.
   Two more appear only where they apply: *the system drive is encrypted, I have its recovery
   key outside this laptop* (BitLocker or Windows' device encryption), and *I may be the first*
   on a model nobody has confirmed.
4. **Type the phrase** shown on the card, `ENABLE GPU SWITCH`.

![The safety guide, read inside GhostDeck](images/gpu_switch_guide.png)

**The recovery bundle** is a folder of five files:

| File | What it is |
|---|---|
| `MsiDCVarData.bin` | the firmware setting as Windows gave it |
| `MsiDCVarData.efivarfs.bin` | the same with its four attribute bytes in front, the form Linux writes |
| `recovery.json` | lengths, attributes, checksums, the model and the firmware versions |
| `README-RECOVERY.txt` | the safety guide |
| `restore-msi-gpu-switch.sh` | a script that puts the saved setting back from a Linux live USB |

What the bundle can do is put the firmware setting back exactly as it was, should it ever be
damaged. It does **not** change the mode: once a switch has been signalled, the laptop keeps the
request in its own settings memory (section 7). A Linux live USB is optional; it is the only way
to use the script when Windows does not start.

The bundle is not created while a change of mode is waiting: it would save the setting with
that request in it. Settle the change first (a full shutdown and start, or *Stay in the current
mode*).

*Turn off switching* on the card withdraws the consent. The bundle stays where you saved it.

**The consent belongs to the laptop.** It is stored together with the board it was given on and
with a mark of this Windows installation, and counts only where both match. A settings file
imported, or copied by hand, to another laptop does not turn switching on, not even on another
laptop of the same model. The mark is a hash made on the laptop; it is kept only in the settings
file and is left out of the diagnostic package. Where GhostDeck cannot tell which laptop this is
(no firmware name, no installation identifier), the card says so before the consent opens.

**The buttons carry the colour of what they do.** Amber asks for care: *Turn on switching* and
*Stay in the current mode*. Red turns the feature off. *Read again* only reads and is plain.
*Send a report* is greyed until the laptop's full test is complete, and takes the accent colour
once the report is due.

## 5. Switching

With switching on, the mode is picked in one of three places. All three go through the same
question and the same code.

- **The card under Settings → Experimental**: one tile per mode the laptop offers, each with
  the mode's picture. The same three pictures stand wherever a mode is named: on the bar, on the
  widget, in its menu, and in the triangle and the list of directions on the card.
- **The bar on the Scenarios tab**, under the profiles (once unlocked, see below). The two
  small swatches at the right of its heading switch between the plain look and a colour run
  from performance to battery life; the same choice is a row on the Settings card.
- **The Dashboard widget** *Graphics mode (MUX)* (once unlocked), in three looks: tiles, a single
  tile with a menu, or a list.

**Unlocking the bar and the widget: the full test.** They open on a laptop that has been through
every direction between the modes it offers, with the laptop coming back in the picked mode each
time: six directions with three modes, two with two. The shortest way round is six switches that
end where they began, for example Hybrid → Dedicated → Integrated → Hybrid → Integrated →
Dedicated → Hybrid. The Settings card shows the progress as a bar with one part per direction
and says how many are left; the card after each start counts along. A direction that did not
apply counts once it has worked. Nothing reminds or nags: the count is there for whoever wants
to finish it. On a model that is on the confirmed list already nothing has to be unlocked.

**Which firmware the test was made on.** Under the progress the card names the firmware versions
(EC firmware and BIOS) the confirmed directions were made on. The test is the laptop's history:
after a firmware update it still counts and does not have to be repeated, and the card then says
that it was made on an earlier version instead of implying the new one. The report carries the
same line.

![The card after a firmware update: the test was made on an earlier version](images/gpu_switch_settings_firmware.png)

![The graphics mode bar on the Scenarios tab, under the profiles](images/gpu_switch_scenarios_bar.png)

![The same bar with the colour run](images/gpu_switch_scenarios_bar_gradient.png)

![The Dashboard widget in its three looks and sizes](images/gpu_switch_dashboard_widget.png)

![The menu of the single tile: the modes with their pictures, the present one framed](images/gpu_switch_dashboard_widget_menu.png)

A click on another mode opens **the question**. It says that Windows will shut down at once, that
the laptop will switch on by itself and start twice, which displays the picked mode leaves dark,
whether the power adapter is connected, and, on an encrypted system drive, to have the recovery
key at hand. The button is *Switch and shut down*. Without the power adapter the switch does not
start.

![The question before a switch to "Dedicated card only"](images/gpu_switch_confirm.png)

What happens between that click and the next start:

![One switch, step by step, with the point of no return marked](images/gpu_switch_steps.svg)

**After the start** GhostDeck reads the mode from the laptop and says what became of the switch:

| Card | When |
|---|---|
| *It worked*: the laptop is now in the mode you picked | the laptop started in the mode asked for. The card counts the directions done on this laptop and says what the rest unlocks. It has *Do not show again*; the card of the last direction is shown all the same and has *Send a report*. A switch made after the test is complete shows the count and nothing more. |
| *A graphics mode change is waiting* | the request reached the laptop and the laptop has not been through a full shutdown since. The card repeats what was said when the switch stopped: a request the laptop did not confirm is shown as *not known whether the laptop took it*, not as saved and waiting. The program that has just made the switch does not show this card (Windows is shutting down, or a message has said where it stopped); the next start of the program does. |
| *The graphics mode did not change* | the laptop restarted and is still in the old mode. GhostDeck repeats nothing. |
| *The last switch stopped before the signal went out* | the switch ended early; the card says whether a request is still saved |
| *After the start the laptop reports something else than expected* | neither the old mode nor the one asked for |

![The card after a switch that worked, on a model nobody had confirmed yet](images/gpu_switch_result.png)

Any read that settles a switch shows the card: the check at the program's start, or a later
read on the Settings card when the first one could not reach the laptop. The same result of the
same switch is shown once, however many reads look at it again.

The result is written to the history first and the journal is removed after it, so a result is
not lost when the history cannot be saved at that moment. When the laptop's setting cannot be
read just then, nothing is decided and nothing is recorded: GhostDeck looks again at the next
read.

**Stay in the current mode.** This button appears on the Settings card only while a change is
waiting, which an ordinary switch never leaves behind because the laptop shuts down at once. It
is there for the cases when it does not: Windows did not shut down, or a mode was asked for by
other software and the laptop was not restarted. The button withdraws the waiting change. When
the laptop has already taken the request, that means asking it, in the same way, for the mode it
is in now. Nothing shuts down, and it works on battery too.

How it keeps to what it knows:

- **It settles what is already known first.** A switch the laptop has carried out gets its entry
  in the history before anything else, so the journal is never the only copy of that result. If
  the history cannot be written, nothing is touched and the card says so.
- **It asks the laptop before it decides.** Only one case is settled in the setting alone: a
  switch of GhostDeck's that stopped before its signal, with that switch's own request still in
  the setting and the laptop showing no request taken. Any other picture (another program's
  request in the setting, a request the laptop shows as taken) gets the whole withdrawal.
- **It writes a note of its own first**, like a switch does, so a withdrawal that stops halfway
  is still known at the next start and can be finished with the same button.
- **It sends a signal only when there is something to withdraw**: a request in the setting, or
  the laptop's mark that a request has been taken.
- **It asks only for a mode the laptop offers.** A setting that says the laptop does not offer
  the mode it is in contradicts itself, and nothing is written into it.
- **The signal goes out once.** The withdrawal counts as confirmed when the laptop answers the
  signal itself, or when its "request taken" mark appears where there was none before. A mark
  that was already standing from the earlier request proves nothing about the new one; without
  the laptop's own answer the card then says that the withdrawal was not confirmed, the note
  stays, and the button can be used again.
- **It looks once more after the laptop's answer.** The wait for that answer can take seconds.
  If a request stands in the setting again by then (another program wrote it), the card says so
  instead of "nothing is waiting"; nothing more is sent or written. If that look itself does not
  come back, the laptop's answer still stands and is kept in the note: the card says that the
  state could not be read, the next look reads it and closes the withdrawal, and nothing is sent
  a second time. A new withdrawal starts only when a request is really read in the setting.
- **A confirmed withdrawal is never sent twice.** The note records that the laptop confirmed it
  before the note is removed. A note that cannot be removed at that moment (a file in use) is
  only removed at the next look or the next click.
- **It changes the setting only when the setting still holds what it read**, and it sends the
  signal only when the whole setting is exactly what it wrote. If another program wrote there in
  between, nothing more is written and nothing is sent.

## 6. What GhostDeck writes, address by address

GhostDeck's rule is to write what the vendor's own software writes and nothing more. This
feature keeps to it: the sequence below is the one the vendor's software uses for the same
switch. It is listed here because it reaches further than the profile bytes the rest of the app
works with.

| Step | Where | What is written |
|---|---|---|
| 1 | the UEFI variable `MsiDCVarData`, vendor GUID `DD96BAAF-145E-4F56-B1CF-193256298E99`, **byte 5, bits 0-1** | the mode asked for: `0` Hybrid, `1` Dedicated only, `2` Integrated only. Every other bit of the variable, its length and its attributes are written back exactly as read. |
| 2 | controller register **`0xD1`**, bits 0-1 | the request signal: bits 0-1 become `01`, the other six bits are written back as read a moment earlier |
| 3 | controller register **`0xBE`** | the value `0x02`: the laptop switches itself on after the shutdown |
| 4 | Windows | `shutdown.exe /f /s /t 0`, a full shutdown, not a restart |

What is only read:

- **Byte 5 of the variable** says everything GhostDeck needs to know about the switch:

  | Bits | Meaning |
  |---|---|
  | 0-1 | the mode asked for |
  | 2-3 | the mode the laptop started in |
  | 4 | this firmware has the three-mode switch |
  | 5 | *Integrated card only* is offered |
  | 6 | set: *Dedicated card only* is **not** offered |

  A mode value of `3` is not a mode GhostDeck knows, and nothing is written while it shows. The
  variable holds settings of other functions too, which is why only those two bits are ever
  changed. It is 20 bytes long on the development laptop; any length that reaches byte 5 is read.
- **`Get_AP`** of the method interface, subfeature 0: data byte 1 is what register `0xD1` holds.
  Bit 1 set means the firmware has taken a request.
- **`Get_Device`**, subfeature 1, on laptops without the three-mode bit: whether the older
  two-mode switch is there and which card the panel is on. Shown only.

How the writes travel:

- The variable through Windows' own firmware-variable calls,
  `GetFirmwareEnvironmentVariableExW` and `SetFirmwareEnvironmentVariableExW`, with the
  `SeSystemEnvironmentPrivilege` that an administrator's process can enable. No driver.
- The controller registers through the method interface the whole app uses (`Set_Data`,
  [MSI-WMI-SCHEMA.md](MSI-WMI-SCHEMA.md)), on an instance that reports version 2 or later.

Nothing is flashed. The variable is an ordinary firmware setting of the kind the firmware setup
screen changes.

## 7. What stops a switch, and what happens when one fails

**Before anything is written**, each of these ends the switch with a card that says why:

| Check | The card |
|---|---|
| the firmware setting cannot be read, is too short, or holds an unknown mode | the laptop stores the mode in a form GhostDeck does not know |
| the three-mode bit is clear | no switch that GhostDeck knows |
| the mode asked for is not offered by this laptop | (the tile is not shown at all) |
| a change is already waiting, or an earlier switch has not been settled | a change waits for a full shutdown; *Stay in the current mode* is offered |
| the laptop runs on battery | connect the power adapter first |
| the method interface does not answer | not answering right now |
| the firmware says a request is already taken | another switch is possible after a full shutdown and start |
| *Stay in the current mode*: the mode the laptop is in is not among the modes it offers | nothing is written; the card says why |
| another program changed the setting between GhostDeck's read and its write | nothing was written; try again in a moment |

**A journal** is written to the disk before the first write. Before each further action (the
write of the setting, the signal, the request to switch on, the shutdown) its step is written
first, and an action whose step cannot be written is not taken. A switch that stops keeps the
reason in the journal, so the Settings card and the card at the next start say the same as the
message at that moment. It is how the next start knows what became of a switch that ended with a
shutdown, or with something else.

**Other programs.** Windows has no lock on a firmware setting that programs could share, so
GhostDeck cannot stop another program (the vendor's own software, for one) from writing the same
setting at the same moment. It narrows the gap instead: the setting is read again straight before
it is written and the write is built from that fresh read, it is read back after the write, and
it is read once more straight before the signal. The power adapter is checked at the same
moments, the last time straight before the signal. The signal is sent only when the setting
still holds exactly what GhostDeck wrote. A read that does not come back is said as that, not as
a change by another program.

One more sign of another program is the laptop's own mark that a request has been taken, seen
before GhostDeck has sent its signal. Another program's signal fell in between, and the laptop
may hold the very mode GhostDeck has just written. GhostDeck then sends nothing and puts nothing
back (the setting going back would not take the request out of the laptop), says that the laptop
may have taken the change, and treats the request from then on as one the laptop may hold.

**Before the signal** a failure puts the earlier request back into the variable and reads it
back: the variable did not keep the new value, the power adapter was pulled out, the method
interface stopped answering, the journal could not be saved, the firmware refused the signal.
The card says that nothing was changed, or, should putting it back fail, what to do. One case is
different: when another program has put a request of its own into the setting in the meantime,
GhostDeck does not write over it. It sends no signal, leaves the setting as that program left
it, and says so. GhostDeck's own switch is over at that point (the history has it as stopped);
what waits is the other program's request, and it is shown and handled as that.

**The signal is the point of no return.** It is sent once and never repeated. From there on
nothing is put back, because the laptop has copied the request into its own settings memory and
changing the variable afterwards does not take it out again. GhostDeck stops at the first thing
that does not go as expected and says which one it was:

| What happened | What GhostDeck does and says |
|---|---|
| no answer to the signal, and the laptop does not show a request taken | stops; it is not known whether the change will be applied |
| the signal was taken, the laptop did not report *ready* within five seconds | stops; the change may still be applied at the next full shutdown and start |
| another program changed the setting after the signal | stops without a shutdown; it is not known which mode the laptop will start in |
| the setting could not be read after the signal | stops without a shutdown; it is not known which mode the laptop will start in |
| the journal could not be saved | stops without a shutdown; shut down and start by hand, or use *Stay in the current mode* |
| the laptop did not confirm that it will switch itself on | **does not shut the laptop down.** The change is saved; shut down yourself, and press the power button if the laptop does not start by itself |
| Windows refused the shutdown | the change waits for a full shutdown; shut down yourself |
| the shutdown command did not come back | says that the shutdown is not confirmed; if Windows does not shut down in a moment, shut down yourself |

To change your mind after the signal, switch again, or use *Stay in the current mode*.

**What GhostDeck never does:**

- change the mode from a scene, a schedule, a shortcut, a link or the command line;
- start a switch on battery;
- write anything on a laptop with the older two-mode switch;
- touch any bit of the variable other than bits 0-1 of byte 5, delete the variable, create it, or
  change its length or attributes;
- repeat a switch by itself after the laptop came up in the old mode;
- shut the laptop down when the laptop has not confirmed that it will switch itself on again;
- write over a request that another program has put into the setting.

**An encrypted system drive.** A change of graphics mode changes what the laptop does while it
starts, and on some firmware versions Windows then asks for the drive's recovery key once.
GhostDeck asks Windows whether the system drive is encrypted (BitLocker, or "device encryption"
on Windows Home). When it is, or when that cannot be told, the consent has the extra box and the
question before every switch has the extra line.

**When something does not go as expected**, the safety guide has the list to work down, from
"the laptop switched off and did not start by itself" (press the power button; normally the mode
is applied all the same) to a laptop that shows nothing at all (the vendor's BIOS recovery procedure
or their service). It is the same text in the app and in the recovery bundle.

## 8. History, reports and the confirmed list

GhostDeck keeps a short history of the switches made on the laptop: from which mode to which,
when, and how it ended. The Settings card draws it as a triangle of the modes with an arrow per
direction, next to a list: *worked on (date)*, *not applied on (date)*, *not yet*.

**Send a report** opens a filled-in form in the project's issue tracker in your browser: the
model, the firmware and BIOS versions, the modes the laptop offers and every direction with its
result, and the firmware versions the confirmed directions were made on. GhostDeck sends nothing
by itself; you read the form and send it. The button on the
Settings card can be used once the laptop's full test is complete, and the card of the last
direction has it too. A direction that keeps failing can be reported earlier through the same
form, opened by hand from the project's *New issue* page.

**The confirmed list.** A model is put on the list once an owner reports a full test: every
direction between the modes the laptop offers, with the laptop starting in the picked mode each
time. Being on the list changes two things for every owner of that model: the consent loses the
*"I may be the first"* box, and the Scenarios bar and the Dashboard widget are offered without a
test of their own. Once the report has been checked, the owner who sent it is named next to the
model on the Models tab.

The list today:

| Model | EC firmware | Full test | Reported by |
|---|---|---|---|
| Raider GE78 HX 13V | `17S1IMS1` | all six directions, 26-27 December 2026 (EC `.114`, BIOS `E17S1IMS.114`) | the project's own laptop |
| Vector 16 HX A13V, Raider GE68 HX 14VIG | `15M1IMS2` | all six directions, 27 December 2026, on a Vector 16 HX A13VHG (EC `.112`, BIOS `E15M1IMS.915`) | @dodi6161 ([#473](https://github.com/wygodad/ghostdeck/issues/473)) |
| Vector GP68 HX 13V | `15M1IMS1` | all six directions, 27 December 2026, on a Vector GP68HX 13VH (EC `.114`, BIOS `E15M1IMS.311`) | @mara-zhu ([#474](https://github.com/wygodad/ghostdeck/issues/474)) |
| Sword 16 HX B13V / B14V | `15P2EMS1` | all six directions, 27 December 2026, on a Sword 16 HX B13VFKG (EC `.110`, BIOS `E15P2IMS.110`) | @skandy121 ([#472](https://github.com/wygodad/ghostdeck/issues/472)) |
| Pulse 16 AI C1VGKG / C1VFKG | `15P3EMS1` | all six directions, 27 December 2026, on a Pulse 16 AI C1VFKG (EC `.104`, BIOS `E15P3IMS.106`) | @TingKaiChang-fify ([#475](https://github.com/wygodad/ghostdeck/issues/475)) |
| Katana 15 B12VEK / B12VFK / B12VGK / B12UDXK | `1585EMS2` | all six directions, 28 December 2026, on a Katana 15 B12VEK (EC `.115`, BIOS `E1585IMS.31A`) | @VyMero ([#479](https://github.com/wygodad/ghostdeck/issues/479)) |
| Vector 16 HX AI A2XWGG | `15M4EMS1` | all six directions, 28 December 2026 (EC `.107`, BIOS `E15M4IMS.10C`) | @josebot1195-ux ([#481](https://github.com/wygodad/ghostdeck/issues/481)) |
| Vector 16 HX AI, Raider 16 HX AI A2XWHG / A2XWIG | `15M3EMS1` | all six directions, 28 December 2026, on a Vector 16 HX AI A2XWHG (EC `.113`, BIOS `E15M3IMS.117`) | @pumpkin-bot ([#483](https://github.com/wygodad/ghostdeck/issues/483)) |
| Stealth A18 AI+ A3XWHG / A3XWJG | `183KIMS1` | all six directions, 29 December 2026, on a Stealth A18 AI+ A3XWJG (EC `.105`, BIOS `E183KAMS.107`) | @D4rXiD3 ([#484](https://github.com/wygodad/ghostdeck/issues/484)) |

**On the Models tab** the confirmed switch is a feature like the others: a chip on your laptop's
card, a filter in the list (*Graphics mode (MUX)*), a line in a model's details, and a tile and a
column under *Features*.

![The Models tab, Features: the tile and the column of the graphics mode](images/gpu_switch_models_features.png)

The list is part of the signed model database (`maps.gpuSwitch` in `data/models.json`,
[TECHNICAL.md §54](TECHNICAL.md)), which GhostDeck fetches once a day. A model is therefore
added, or taken off again, without a new release. A database published before the list existed
leaves the list compiled into the app in force.

## 9. Command line

```
GhostDeck.exe --gpu-mode status
```

Read only. One line of JSON:

```json
{"switch":"three-mode","current":"hybrid","requested":"hybrid","waitingForRestart":false,"modes":["hybrid","discrete","integrated"],"ready":true,"blockedBy":null,"enabled":true,"boardConfirmed":true,"error":null}
```

| Field | Meaning |
|---|---|
| `switch` | `three-mode`, `older-two-mode`, `none`, or `unknown` when nothing could be read (`error` says why) |
| `current`, `requested` | the mode the laptop started in and the mode asked for (`hybrid`, `discrete` = dedicated card only, `integrated`); `null` without the three-mode switch |
| `waitingForRestart` | a mode was asked for and the laptop has not started in it yet |
| `modes` | the modes this laptop offers |
| `ready`, `blockedBy` | whether a switch could start now, and what stands in the way (`NoAc` on battery, for example) |
| `enabled` | switching is turned on in Settings, on this laptop |
| `boardConfirmed` | the model is on the confirmed list |

The command only reads. It does not settle a switch that has finished, and it changes none of
GhostDeck's own files: the journal and the history are left for the app's window, and a history
file that is damaged is left where it is.

With GhostDeck running, the app answers. Without it the command asks for administrator rights,
which reading a firmware variable needs. There is no command that switches: a switch shuts the
laptop down and has a question of its own, so it stays in the window. See [CLI.md](CLI.md).

## 10. Files and settings

In `%APPDATA%\GhostDeck`:

| File | What it holds |
|---|---|
| `gpu-switch-journal.json` | the switch, or the withdrawal, in progress, step by step, and why it stopped when it did; removed when the matter is closed |
| `gpu-switch-history.json` | the last 200 switches of this laptop. The entry a direction stands on (its last success, its last failure) is never among those dropped. A damaged file is set aside as `gpu-switch-history.damaged.json`, never overwritten; a file that could not be opened at the moment is left alone and not written over, and a reader that only looks (the status command, the model report) leaves a damaged file in place |
| `settings.json` | the consent, when, on which board and on which Windows installation it was given (a mark, section 4), where the recovery bundle was saved and its checksum, *Do not show again* of the *It worked* card, the look of the Scenarios bar |

The consent belongs to the laptop it was given on: these settings are not taken over when a
settings file is imported from another computer, and a file copied by hand does not turn
switching on either (section 4).

The model report and the diagnostic package (`--diag`) carry a few read-only lines about the
switch: which kind the laptop reports, the first bytes of the variable, the modes offered. The
folder of the recovery bundle, its checksum and the mark of the Windows installation are left
out of the diagnostic package: the folder's path can hold the name of a Windows account, and the
mark is nobody else's business.

## 11. Sources

- Microsoft, firmware variables in Windows:
  [GetFirmwareEnvironmentVariableExW](https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-getfirmwareenvironmentvariableexw),
  [SetFirmwareEnvironmentVariableExW](https://learn.microsoft.com/windows/win32/api/winbase/nf-winbase-setfirmwareenvironmentvariableexw)
  and the privilege they need.
- The UEFI specification, *Variable Services* ([uefi.org](https://uefi.org/specifications)),
  for what a variable's name, vendor GUID and attributes are.
- The Linux kernel documentation of MSI's method interface,
  [msi-wmi-platform](https://docs.kernel.org/wmi/devices/msi-wmi-platform.html), for the
  methods (`Get_AP`, `Get_Device`, `Set_Data`) and the layout of a call. GhostDeck's own
  description of the interface is in [OWN-WMI-DESCRIPTION.md](OWN-WMI-DESCRIPTION.md).
- MSI's public pages on the switch: [MSI FAQ](https://us.msi.com/faq/8805),
  [what a MUX switch is](https://uk.msi.com/blog/what-is-mux-switch-what-It-can-do-for-you).
- An independent open-source implementation of the same switch for other MSI laptops,
  [steelbrain/msi-gpu-mux-switch](https://github.com/steelbrain/msi-gpu-mux-switch) (MIT): the
  same firmware variable, the same signal, checked by its author on three more boards.
- What was measured with GhostDeck itself on the development laptop (Raider GE78 HX 13V, EC
  firmware `17S1IMS1.114`, BIOS `E17S1IMS.114`): the read-only card, the consent and the
  recovery bundle, and the first switch, Hybrid to Integrated card only, on 26 December 2026,
  with the laptop back in Windows and the mode confirmed under two minutes after the click.
  Then the full test: all six directions between the three modes, on 26 and 27 December 2026,
  each with the laptop back in the picked mode. In *Dedicated card only* a display connected
  to a USB-C port stayed dark, as the question before the switch says it may.

## 12. Where it lives in the code

| Part | File |
|---|---|
| the bits and the values | `Core/GpuSwitch/GpuSwitchCodec.cs` |
| the switch itself, the checks, the journal steps, *stay* | `Core/GpuSwitch/GpuSwitchService.cs` |
| the doors to Windows (firmware variable, method interface, power, shutdown) | `Core/GpuSwitch/GpuSwitchPorts.cs`, `GpuSwitchWindows.cs` |
| consent, encryption check, recovery bundle, guide, restore script | `Core/GpuSwitch/GpuRecovery.cs` |
| history, directions, the full test (`GpuHistory.Progress`), the report text | `Core/GpuSwitch/GpuHistory.cs` |
| what the app does around a switch and after a start, the report address | `Core/GpuSwitch/GpuSwitchFlow.cs` |
| the read for the card, the report lines, the status JSON | `Core/GpuSwitch/GpuSwitchInfo.cs` |
| the confirmed list | `Devices.GpuSwitchConfirmedOn` (`Core/Devices.cs`), `maps.gpuSwitch` (`Core/ModelDb.cs`) |
| the feature on the Models tab | `UI/ModelsStats.cs`, `UI/ModelsViews.cs`, `UI/ModelsListView.cs`, `UI/ModelsPage.cs` |
| one place all three entries go through | `UI/GpuSwitchHub.cs` |
| the Settings card | `UI/SettingsGpuSwitch.cs`, `UI/Controls/GpuModeStrip.cs` |
| the Scenarios bar | `UI/Controls/GpuModeBar.cs`, `UI/ScenariosPage.cs` |
| the Dashboard widget | `UI/Dash/Widgets/GpuModeWidget.cs` |
| the cards | `Forms/GpuConsentForm.cs`, `Forms/GpuGuideForm.cs`, `Forms/GpuSwitchCards.cs` |
| the check after a start | `TrayContext.CheckGpuSwitchAfterStart` |
| the report form | `.github/ISSUE_TEMPLATE/gpu-switch-report.yml` |
