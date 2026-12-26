
using System.Text.Json;
using System.Text.Json.Serialization;

namespace GhostDeck;

// The graphics mode switch reaches the laptop through four narrow doors. The service that
// decides what to do (GpuSwitchService) sees only these, so its every path can be run against
// a made-up laptop; the real doors are in GpuSwitchWindows.cs.

/// <summary>The firmware variable as read: its bytes and the attributes it is stored with.</summary>
public sealed record GpuFirmwareVar(byte[] Data, uint Attributes)
{
    public bool Same(GpuFirmwareVar? other) =>
        other != null && other.Attributes == Attributes && other.Data.AsSpan().SequenceEqual(Data);
}

public interface IGpuVarPort
{
    /// <summary>The whole variable, or null with the reason.</summary>
    GpuFirmwareVar? Read(out string? error);

    /// <summary>Writes the whole variable with the given attributes. The caller reads back.</summary>
    bool Write(GpuFirmwareVar value, out string? error);
}

/// <summary>The 32-byte answer of one firmware method. Byte 0 is its success flag.</summary>
public readonly record struct GpuAcpiAnswer(bool Called, byte[]? Raw, string? Error)
{
    /// <summary>The call came back and the firmware flagged it as done.</summary>
    public bool Good => Called && Raw != null && Raw.Length >= 3 && Raw[0] > 0;

    /// <summary>Data byte i of the answer, which is byte i + 1 of the package.</summary>
    public byte Data(int i) => Raw != null && Raw.Length > i + 1 ? Raw[i + 1] : (byte)0;
}

/// <summary>
/// What is known after a write that changes something in the laptop. Unknown is its own answer:
/// the call was sent and no reply came back, so the firmware may or may not have taken it.
/// </summary>
public enum GpuWrite
{
    Confirmed,   // the firmware answered and flagged it as done
    Refused,     // nothing was sent, or the firmware answered that it did not do it
    Unknown,     // sent, no answer
}

/// <summary>The instance of the method interface that answered, with its interface version.</summary>
public sealed record GpuEndpoint(string Instance, int Major, int Minor);

public interface IGpuAcpiPort
{
    /// <summary>An instance that answers Get_WMI with version 2 or later, or null.</summary>
    GpuEndpoint? Find(out string? error);

    /// <summary>Get_AP(0). Data byte 1 carries the trigger bits.</summary>
    GpuAcpiAnswer GetAp();

    /// <summary>Get_Device(1), read only: where older laptops report their two-mode switch.</summary>
    GpuAcpiAnswer GetDevice();

    /// <summary>Set_Data(address, value). Sent once; never repeated by this door.</summary>
    GpuWrite SetData(byte address, byte value, out string? detail);
}

public interface IGpuPowerPort
{
    bool OnAc();

    /// <summary>
    /// A full shutdown of Windows, at once. False with <see cref="GpuPower.NotFinished"/> as the
    /// error means the command neither failed nor finished: the shutdown is not confirmed.
    /// </summary>
    bool Shutdown(out string? error);
}

public static class GpuPower
{
    /// <summary>The error a power port gives when its shutdown command did not come back: not a refusal, only no word.</summary>
    public const string NotFinished = "the shutdown command did not finish, so the shutdown is not confirmed";
}

/// <summary>How far one switch got. Written to disk before each step that changes the laptop.</summary>
public enum GpuStage
{
    Prepared,
    VarWriteStarting,
    VarWritten,
    TriggerAboutToSend,   // from here on the firmware may have taken the request
    TriggerConfirmed,
    Ready,
    WakeAboutToSend,
    WakeConfirmed,
    ShutdownRequested,
}

/// <summary>What a journal is of: a switch to another mode, or a withdrawal ("stay in the current mode").</summary>
public enum GpuJournalKind { Switch, Stay }

/// <summary>
/// Why an operation stopped where its journal stands. Kept in the journal, so a later look (the
/// card in Settings, the card after the program starts again) says the same as the message at
/// the moment it stopped, and does not take a doubtful request for a certain one.
/// </summary>
public enum GpuStop
{
    None,
    PutBackFailed,       // before the signal: the earlier request could not be put back
    ForeignRequest,      // before the signal: another program put a request of its own into the variable
    OtherSignal,         // before the signal: the laptop reported a request taken, though none was sent from here
    NoAnswer,            // the signal went out, no answer came and the laptop does not show it taken
    NotReady,            // the signal was taken, the laptop did not report ready in time
    VarChanged,          // after the signal the variable holds something else
    VarUnread,           // after the signal the variable could not be read
    JournalFailed,       // a step could not be put on the disk
    WakeUnconfirmed,     // the laptop did not confirm that it will switch itself on
    ShutdownFailed,      // Windows refused the shutdown
    ShutdownUnconfirmed, // the shutdown command did not come back: Windows did not say whether it is shutting down
    StayUnconfirmed,     // a withdrawal: the laptop did not confirm the signal
    StayRequestAgain,    // a withdrawal: confirmed, and then a request was read in the variable again
    StayUnread,          // a withdrawal: confirmed, and the variable could not be read afterwards (the next look reads it; nothing is sent again)
}

public sealed class GpuJournal
{
    public int Version { get; set; } = 1;
    public GpuJournalKind Kind { get; set; }
    /// <summary>For a withdrawal: the mode the withdrawn request asked for, and when that switch began, as far as known.</summary>
    public GpuMode? Withdraws { get; set; }
    public DateTime? WithdrawsStartedUtc { get; set; }
    public DateTime StartedUtc { get; set; }
    public string Firmware { get; set; } = "";
    public GpuMode From { get; set; }
    public GpuMode To { get; set; }
    public string VarBefore { get; set; } = "";   // hex of the whole variable
    public string VarTarget { get; set; } = "";
    public uint Attributes { get; set; }
    public string Instance { get; set; } = "";
    public string Wmi { get; set; } = "";
    public GpuStage Stage { get; set; }
    public string Trigger { get; set; } = "";
    public bool WakeUnconfirmed { get; set; }
    /// <summary>Why the operation stopped at <see cref="Stage"/>, when it did not run to its end.</summary>
    public GpuStop Stop { get; set; }

    /// <summary>A journal file exists and cannot be read: treated as an open operation.</summary>
    [JsonIgnore]
    public bool Unreadable { get; set; }

    [JsonIgnore]
    public bool PastTrigger => Unreadable || Stage >= GpuStage.TriggerAboutToSend;

    /// <summary>
    /// A switch that stopped past its signal without the laptop's word that the request is
    /// taken as asked: whether the mode will change at the next start is not known.
    /// </summary>
    [JsonIgnore]
    public bool Doubtful => Stop is GpuStop.OtherSignal or GpuStop.NoAnswer or GpuStop.NotReady or GpuStop.VarChanged or GpuStop.VarUnread;

    /// <summary>
    /// A withdrawal whose signal the laptop confirmed (the stage says so), also one whose last
    /// look at the variable did not come back. Whether it holds is read from the laptop; a
    /// journal like this is only waiting for that look and to be removed.
    /// </summary>
    [JsonIgnore]
    public bool StayConfirmed => !Unreadable && Kind == GpuJournalKind.Stay && Stage >= GpuStage.Ready && Stop is GpuStop.None or GpuStop.StayUnread;
}

public interface IGpuJournalPort
{
    GpuJournal? Load();

    /// <summary>True only when the journal is on the disk, not merely handed to Windows.</summary>
    bool Save(GpuJournal journal);

    bool Clear();
}

/// <summary>
/// The journal as a file next to the settings. Each save goes to a second file that is flushed
/// to the disk and then swapped in, because the step after a save may be the shutdown of Windows.
/// </summary>
public sealed class GpuJournalFile : IGpuJournalPort
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string FilePath => Path.Combine(AppSettings.Dir, "gpu-switch-journal.json");

    public GpuJournal? Load()
    {
        string path = FilePath;
        if (!File.Exists(path)) return null;
        try
        {
            return JsonSerializer.Deserialize<GpuJournal>(File.ReadAllText(path), Options)
                   ?? new GpuJournal { Unreadable = true };
        }
        catch { return new GpuJournal { Unreadable = true }; }
    }

    public bool Save(GpuJournal journal)
    {
        string path = FilePath, tmp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(journal, Options);
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch { return false; }
    }

    public bool Clear()
    {
        try
        {
            File.Delete(FilePath);
            File.Delete(FilePath + ".tmp");
        }
        catch { }
        return !File.Exists(FilePath);
    }
}
