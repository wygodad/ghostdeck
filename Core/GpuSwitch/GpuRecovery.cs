using System.Management;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace GhostDeck;

/// <summary>
/// The owner's consent to the graphics mode switch. It carries a version: when what the owner
/// has to know before switching changes, the number goes up and the consent is asked again.
/// </summary>
public static class GpuConsent
{
    public const int Version = 1;

    /// <summary>What has to be typed to turn the feature on. The same words in every language.</summary>
    public const string Phrase = "ENABLE GPU SWITCH";

    public static bool PhraseOk(string? typed) =>
        typed != null && string.Equals(string.Join(' ', typed.Split(' ', StringSplitOptions.RemoveEmptyEntries)), Phrase, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the whole switch was run on this board and checked after the restart. The list is
    /// kept with the model tables (Devices.GpuSwitchConfirmedOn) and travels in the signed
    /// database. A board that is not on it still gets the switch when its firmware reports it;
    /// the consent then says that nobody has confirmed it on this model yet.
    /// </summary>
    public static bool BoardConfirmed(string? firmware) => Devices.GpuSwitchConfirmedOn(firmware);

    /// <summary>
    /// Windows' own identifier of this installation. Replaceable, so the checks run without the
    /// registry. Empty when it cannot be read.
    /// </summary>
    public static Func<string> MachineId { get; set; } = ReadMachineGuid;

    private static string? _machineGuid;
    private static (string Id, string Board, string Mark) _mark;

    private static string ReadMachineGuid()
    {
        if (_machineGuid != null) return _machineGuid;
        try
        {
            using var hive = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64);
            using var key = hive.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            _machineGuid = key?.GetValue("MachineGuid") as string ?? "";
        }
        catch { _machineGuid = ""; }
        return _machineGuid;
    }

    /// <summary>
    /// The mark kept next to the consent: this Windows installation together with the board. A
    /// settings file carried whole to another laptop, even one of the same model, brings the
    /// consent's number and its board with it; the mark does not match there. It is a hash made on
    /// this computer, it is kept only in the settings file, and the diagnostic package leaves it
    /// out. Empty when the board or the installation cannot be told: no consent can be given then.
    /// </summary>
    public static string MachineMark(string? board)
    {
        string id = MachineId(), b = (board ?? "").Trim().ToUpperInvariant();   // dpi-ok: a board code, not interface text
        if (id.Length == 0 || b.Length == 0) return "";
        var cached = _mark;
        if (cached.Id == id && cached.Board == b) return cached.Mark;
        string mark = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("GhostDeck graphics mode consent|" + id + "|" + b)), 0, 16);
        _mark = (id, b, mark);
        return mark;
    }

    /// <summary>
    /// Whether the system drive is encrypted (BitLocker, or "device encryption" on Windows Home).
    /// A change of graphics mode changes what the laptop does while it starts, and on some
    /// firmware versions Windows then asks for the recovery key. Null: Windows did not say.
    /// </summary>
    public static bool? SystemDriveEncrypted()
    {
        try
        {
            string drive = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").TrimEnd('\\');
            using var searcher = new ManagementObjectSearcher(@"root\cimv2\Security\MicrosoftVolumeEncryption",
                "SELECT ProtectionStatus, ConversionStatus FROM Win32_EncryptableVolume WHERE DriveLetter='" + drive + "'");
            foreach (ManagementObject volume in searcher.Get())
                using (volume)
                {
                    object? p = volume["ProtectionStatus"], c = volume["ConversionStatus"];
                    if (p == null || c == null) return null;   // Windows did not say
                    uint protection = Convert.ToUInt32(p), conversion = Convert.ToUInt32(c);
                    if (protection == 1 || conversion is 1 or 2 or 4) return true;   // on, encrypted, being encrypted, paused half-way
                    // the only sure "no": protection off and the drive fully decrypted. Protection
                    // "unknown" (2) or a decryption still under way is not one.
                    return protection == 0 && conversion == 0 ? false : null;
                }
            return null;
        }
        catch { return null; }
    }
}

/// <summary>What the recovery bundle records about the laptop it was made on.</summary>
public sealed record GpuBundleInfo(string Model, string Bios, string Firmware, string AppVersion, DateTime CreatedUtc);

/// <summary>
/// The recovery bundle: the firmware variable exactly as it was before the first switch, in the
/// form Windows gives it and in the form a Linux live system writes it, with what is needed to
/// put it back by hand. Made before the feature can be turned on, so that a copy of the known
/// good state exists outside the laptop.
/// </summary>
public static class GpuRecoveryBundle
{
    public const string VarFile = "MsiDCVarData.bin";
    public const string EfiFile = "MsiDCVarData.efivarfs.bin";
    public const string JsonFile = "recovery.json";
    public const string GuideFile = "README-RECOVERY.txt";
    public const string ScriptFile = "restore-msi-gpu-switch.sh";

    public static string FolderName(DateTime createdUtc) =>
        "GhostDeck-GpuSwitch-Recovery-" + createdUtc.ToLocalTime().ToString("yyyy-MM-dd-HHmm");

    public static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>
    /// The variable as Linux efivarfs stores it: four bytes of attributes, little-endian, then
    /// the data. Prepared here so that nobody has to put bytes together during a recovery.
    /// </summary>
    public static byte[] EfiVarFs(GpuFirmwareVar v)
    {
        var bytes = new byte[4 + v.Data.Length];
        BitConverter.TryWriteBytes(bytes.AsSpan(0, 4), v.Attributes);
        if (!BitConverter.IsLittleEndian) bytes.AsSpan(0, 4).Reverse();
        v.Data.CopyTo(bytes, 4);
        return bytes;
    }

    public static IReadOnlyList<(string Name, byte[] Bytes)> Build(GpuFirmwareVar v, GpuBundleInfo info)
    {
        byte[] efi = EfiVarFs(v);
        var state = GpuSwitchCodec.Decode(v.Data);
        var json = new SortedDictionary<string, object?>(StringComparer.Ordinal)
        {
            ["variable"] = GpuSwitchCodec.VariableName,
            ["guid"] = GpuSwitchCodec.VariableGuid.Trim('{', '}'),
            ["attributes"] = "0x" + v.Attributes.ToString("X8"),
            ["dataLength"] = v.Data.Length,
            ["efivarfsLength"] = efi.Length,
            ["sha256Data"] = Sha256(v.Data),
            ["sha256Efivarfs"] = Sha256(efi),
            ["byte5"] = state is { } s ? "0x" + s.Raw.ToString("X2") : null,
            ["model"] = info.Model,
            ["bios"] = info.Bios,
            ["firmware"] = info.Firmware,
            ["createdAt"] = info.CreatedUtc.ToString("yyyy-MM-ddTHH:mm:ssZ"),
            ["ghostDeck"] = info.AppVersion,
        };
        string jsonText = JsonSerializer.Serialize(json, new JsonSerializerOptions { WriteIndented = true });
        return new (string, byte[])[]
        {
            (VarFile, (byte[])v.Data.Clone()),
            (EfiFile, efi),
            (JsonFile, Encoding.UTF8.GetBytes(jsonText + "\n")),
            (GuideFile, Encoding.UTF8.GetBytes(GuideText.Replace("\r\n", "\n").Replace("\n", "\r\n"))),
            (ScriptFile, Encoding.UTF8.GetBytes(ScriptText.Replace("\r\n", "\n"))),   // a shell script keeps LF
        };
    }

    /// <summary>
    /// Writes the bundle into a new folder and reads every file back. True only when each file on
    /// the disk is byte for byte what was meant to be there.
    /// </summary>
    public static bool Write(string folder, IReadOnlyList<(string Name, byte[] Bytes)> files, out string? error)
    {
        try
        {
            if (Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
            {
                error = "the folder already exists and is not empty";
                return false;
            }
            Directory.CreateDirectory(folder);
            foreach (var (name, bytes) in files)
            {
                string path = Path.Combine(folder, name);
                using (var fs = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    fs.Write(bytes, 0, bytes.Length);
                    fs.Flush(flushToDisk: true);
                }
                if (!File.ReadAllBytes(path).AsSpan().SequenceEqual(bytes))
                {
                    error = name + " read back differently from what was written";
                    return false;
                }
            }
            error = null;
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>The guide, also opened from the consent card; the bundle carries it as a text file.</summary>
    public const string GuideText = """
GhostDeck graphics mode switch: safety and recovery
====================================================

This file was saved together with your recovery bundle. Keep a copy of the
whole folder outside the laptop: a USB stick, another computer.


WHAT THE SWITCH DOES

1. GhostDeck writes the mode you chose into one firmware setting of the laptop
   (the UEFI variable MsiDCVarData: two bits of its byte 5). Everything else
   in that variable stays exactly as it was.
2. It sends one signal to the laptop's controller. The laptop copies the
   request into its own settings memory and, normally, confirms that it has it.
3. Windows shuts down completely. While the laptop starts again it applies
   the mode, restarts once more by itself, and comes up in the new mode.

This is the sequence the vendor's own software uses. GhostDeck adds nothing
to it and leaves nothing out.

Once the signal in step 2 has been sent, the request may be in the laptop's
own memory, whether or not the laptop confirmed it. Changing the variable back
afterwards does not take it out again. When a signal went out and no
confirmation came, GhostDeck stops there, shuts nothing down and says so. To
change your mind, switch again (to the mode the laptop is in now, or to any
other); GhostDeck's card offers this.


BEFORE YOU SWITCH

- Save your work. Windows shuts down.
- Keep the laptop on its power adapter.
- If the system drive is encrypted (BitLocker, or "device encryption"), have
  the recovery key at hand outside this laptop. On some firmware versions a
  change of graphics mode makes Windows ask for it once. You find the key in
  your Microsoft account: account.microsoft.com/devices/recoverykey
- In "integrated card only" mode the outputs wired to the dedicated card show
  nothing. In "dedicated card only" mode displays on USB-C ports may show
  nothing. The laptop's own screen is meant to work in every mode.
- The laptop starts twice after a change. That is the firmware applying it.
- Optional: a Linux live USB that starts on this laptop. With it you can put
  the saved variable back when Windows does not start (see the end of this
  file). It repairs the variable only; it does not change the mode.


IF SOMETHING DOES NOT GO AS EXPECTED

Work down this list. Do not begin with the last step.

A. The laptop switched off and did not start by itself.
   Press the power button. Normally the mode is applied all the same and
   only the automatic start did not happen. After the start GhostDeck's
   card says whether the laptop is in the mode you chose.

B. Windows starts, and the mode is not the one you chose.
   Open GhostDeck, Settings, Experimental. The card says how far the last
   switch got. Do not start another one until you have read it.

C. GhostDeck says a change is already saved and waits for a full shutdown.
   Shut Windows down fully and start the laptop again. A full shutdown:
   hold Shift while you click "Shut down", or run  shutdown /s /t 0
   (with Windows' fast startup on, a plain "Shut down" is not a full one).
   To stay in the mode the laptop is in, use "Stay in the current mode" on
   GhostDeck's card.

D. Windows starts in a mode you do not want.
   Switch back the same way, with GhostDeck or with the vendor's software.

E. Windows does not start, but the laptop shows its logo and you can open
   the firmware setup.
   - The mode is held in the laptop's own settings memory. The vendor's
     support pages describe, for a laptop that shows nothing after power on,
     a reset of the controller and then restoring the firmware (BIOS)
     settings to their defaults. Follow the page for your exact model.
     As far as the project knows, a cleared settings memory means the
     hybrid mode. Nobody has tried this on hardware for GhostDeck, so
     take it as a lead, not as a promise.
   - Some models have a graphics mode setting in the firmware setup
     ("MSI VGA MODE"). As far as the project knows, the laptop overwrites
     it from its own memory at start, so do not count on it.
   - This bundle lets you put the saved firmware variable back exactly as it
     was, from a Linux live USB (see below). That repairs the variable if it
     was damaged. By itself it does not change the mode the laptop starts in.

F. The laptop shows nothing at all, no logo and no firmware setup.
   No software can help from here. Use the vendor's BIOS recovery procedure
   for your model, or their service.


WHAT NOT TO DO

- Do not delete the variable and do not create a new one in its place.
- Do not change its name, its GUID or its attributes, and do not write only
  a part of it.
- Do not repeat a switch that did not finish. Read the state first.


PUTTING THE SAVED VARIABLE BACK FROM LINUX

You need a live USB of a Linux started in UEFI mode, and this folder.

1. Start the laptop from the USB.
2. Open a terminal in this folder.
3. Run:  sudo bash restore-msi-gpu-switch.sh

The script checks that Linux was started in UEFI mode, finds the existing
variable by its exact name, checks the backup against recovery.json, keeps a
copy of the present value, writes the backup in one write, reads it back and
compares. It never deletes or creates a variable, and it stops at the first
thing that is not as expected. Afterwards:  sudo poweroff  and start the
laptop normally.

Use it only on the laptop this bundle was made on.


FILES IN THIS FOLDER

MsiDCVarData.bin            the variable as Windows gave it
MsiDCVarData.efivarfs.bin   the same with its four attribute bytes in front,
                            the form Linux writes
recovery.json               lengths, attributes, checksums, model, versions
restore-msi-gpu-switch.sh   the Linux script described above
README-RECOVERY.txt         this file
""";

    public const string ScriptText = """
#!/bin/bash
# GhostDeck recovery bundle: puts the saved MsiDCVarData variable back, exactly as saved.
# Run from the bundle folder on the laptop the bundle was made on:  sudo bash restore-msi-gpu-switch.sh
# It never deletes a variable and never creates one. It stops at the first unexpected thing.
set -u

NAME="MsiDCVarData-dd96baaf-145e-4f56-b1cf-193256298e99"
DIR="/sys/firmware/efi/efivars"
HERE="$(cd "$(dirname "$0")" && pwd)"
BACKUP="$HERE/MsiDCVarData.efivarfs.bin"
INFO="$HERE/recovery.json"

stop() { echo "STOP: $1"; exit 1; }

[ "$(id -u)" = "0" ] || stop "run this with sudo."
[ -d /sys/firmware/efi ] || stop "this Linux was not started in UEFI mode."
mountpoint -q "$DIR" || mount -t efivarfs none "$DIR" || stop "efivarfs could not be mounted."
# every program used below has to be there: one that is missing gives an empty answer, and an
# empty answer must never pass for "the same"
for TOOL in find sed tr sha256sum cut stat head od grep cmp cp dd date; do
  command -v "$TOOL" >/dev/null 2>&1 || stop "the program '$TOOL' is missing in this Linux. Nothing was written."
done
[ -f "$BACKUP" ] || stop "MsiDCVarData.efivarfs.bin is not in this folder."
[ -f "$INFO" ] || stop "recovery.json is not in this folder."

VAR="$(find "$DIR" -maxdepth 1 -iname "$NAME" -print -quit)"
[ -n "$VAR" ] || stop "the variable does not exist on this laptop. Nothing was created."

WANT="$(sed -n 's/.*"sha256Efivarfs": *"\([0-9a-fA-F]*\)".*/\1/p' "$INFO" | tr 'A-F' 'a-f')"
HAVE="$(sha256sum "$BACKUP" | cut -d' ' -f1)"
[ -n "$WANT" ] || stop "recovery.json has no checksum of the backup."
[ "$WANT" = "$HAVE" ] || stop "the backup does not match its checksum in recovery.json."

SIZE="$(stat -c %s "$BACKUP")"
NOWSIZE="$(stat -c %s "$VAR")"
[ "$SIZE" = "$NOWSIZE" ] || stop "the variable on this laptop is $NOWSIZE bytes, the backup is $SIZE. Not the same layout."
# the first four bytes of the file are the variable's attributes: they have to be the same too
ATTR="$(head -c 4 "$BACKUP" | od -An -tx1 | tr -d ' \n')"
NOWATTR="$(head -c 4 "$VAR" | od -An -tx1 | tr -d ' \n')"
echo "$ATTR" | grep -Eq '^[0-9a-f]{8}$' || stop "the attributes of the backup could not be read."
echo "$NOWATTR" | grep -Eq '^[0-9a-f]{8}$' || stop "the attributes of the variable on this laptop could not be read."
[ "$ATTR" = "$NOWATTR" ] || stop "the variable on this laptop has attributes $NOWATTR, the backup has $ATTR. Not the same layout."

if cmp -s "$BACKUP" "$VAR"; then
  echo "The variable already equals the backup. Nothing to do."
  exit 0
fi

echo "Variable: $VAR"
echo "Backup:   $BACKUP ($SIZE bytes)"
printf "Type YES to write the backup into the variable: "
read -r ANSWER
[ "$ANSWER" = "YES" ] || stop "not confirmed. Nothing was written."

KEEP="$HERE/MsiDCVarData-before-linux-restore-$(date +%Y%m%d-%H%M%S).efivarfs.bin"
cp -- "$VAR" "$KEEP" || stop "the present value could not be copied to $KEEP."
echo "Present value kept in: $KEEP"

WASLOCKED=0
if lsattr "$VAR" 2>/dev/null | cut -d' ' -f1 | grep -q i; then
  WASLOCKED=1
  chattr -i "$VAR" || stop "the write protection of the variable could not be lifted."
fi

# nocreat: the variable has to be there at the moment of the write too; nothing is ever created
dd if="$BACKUP" of="$VAR" bs="$SIZE" count=1 conv=nocreat status=none
WROTE=$?
if [ "$WASLOCKED" = "1" ]; then
  chattr +i "$VAR" || echo "Note: the write protection of the variable could not be put back. Linux sets it again when it is started next."
fi
[ "$WROTE" = "0" ] || stop "the write failed. The present value is in $KEEP."

cmp -s "$BACKUP" "$VAR" || stop "the variable read back differently from the backup. The earlier value is in $KEEP."
echo "Done: the variable equals the backup. Now run  sudo poweroff  and start the laptop normally."
""";
}
