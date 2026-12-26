namespace GhostDeck;

/// <summary>The graphics modes of the firmware switch, with the firmware's own numbers.</summary>
public enum GpuMode : byte
{
    Hybrid = 0,       // both cards, the panel on the integrated one
    Discrete = 1,     // the panel on the dedicated card
    Integrated = 2,   // the dedicated card switched off
}

/// <summary>
/// What byte 5 of the firmware variable says. Bits 0-1: the mode asked for. Bits 2-3: the mode
/// the laptop started in. Bit 4: this firmware has the three-mode switch. Bit 5: "integrated
/// only" is offered. Bit 6 set: "dedicated only" is not offered.
/// </summary>
public readonly record struct GpuVarState(byte Raw)
{
    public int RequestedRaw => Raw & 0x03;
    public int CurrentRaw => (Raw >> 2) & 0x03;
    public bool NewSwitch => (Raw & 0x10) != 0;
    public bool IntegratedOffered => (Raw & 0x20) != 0;
    public bool DiscreteOffered => (Raw & 0x40) == 0;

    /// <summary>Value 3 is not a mode this code knows; nothing is written while it shows.</summary>
    public bool Known => RequestedRaw <= 2 && CurrentRaw <= 2;
    public GpuMode Current => (GpuMode)CurrentRaw;
    public GpuMode Requested => (GpuMode)RequestedRaw;

    /// <summary>A mode was asked for and the laptop has not started in it yet.</summary>
    public bool Pending => RequestedRaw != CurrentRaw;

    /// <summary>The modes this firmware offers, in the order they are shown.</summary>
    public IReadOnlyList<GpuMode> Modes()
    {
        var list = new List<GpuMode>();
        foreach (var m in new[] { GpuMode.Hybrid, GpuMode.Discrete, GpuMode.Integrated })
            if (Offers(m)) list.Add(m);
        return list;
    }

    public bool Offers(GpuMode mode) => NewSwitch && mode switch
    {
        GpuMode.Hybrid => true,
        GpuMode.Discrete => DiscreteOffered,
        GpuMode.Integrated => IntegratedOffered,
        _ => false,
    };
}

/// <summary>
/// The numbers of the graphics mode switch and the three calculations it needs. Pure: no
/// hardware is touched here, so every rule can be checked on made-up values.
/// </summary>
public static class GpuSwitchCodec
{
    public const string VariableName = "MsiDCVarData";
    public const string VariableGuid = "{DD96BAAF-145E-4F56-B1CF-193256298E99}";

    /// <summary>The byte of the variable that holds the mode; the variable must reach it.</summary>
    public const int ModeByte = 5;

    public const byte TriggerRegister = 0xD1;
    public const byte WakeRegister = 0xBE;
    public const byte WakeValue = 0x02;

    public static GpuVarState? Decode(byte[]? data) =>
        data != null && data.Length > ModeByte ? new GpuVarState(data[ModeByte]) : null;

    /// <summary>
    /// A copy of the variable with the asked-for mode put into bits 0-1 of byte 5. Every other
    /// bit and byte stays as read: the same variable carries other settings of the laptop.
    /// </summary>
    public static byte[] Stage(byte[] data, GpuMode target) => WithRequested(data, (byte)target);

    /// <summary>The same edit with a raw value 0-2, for putting an earlier request back.</summary>
    public static byte[] WithRequested(byte[] data, int requested)
    {
        if (data.Length <= ModeByte) throw new ArgumentException("the variable is shorter than six bytes", nameof(data));
        if (requested < 0 || requested > 2) throw new ArgumentOutOfRangeException(nameof(requested));
        var staged = (byte[])data.Clone();
        staged[ModeByte] = (byte)((staged[ModeByte] & 0xFC) | requested);
        return staged;
    }

    /// <summary>
    /// The value sent to the trigger register, from byte 1 of the Get_AP answer: bits 0-1 become
    /// 01, the other six are kept. Never a constant: the register is shared with other functions.
    /// </summary>
    public static byte TriggerValue(byte apByte) => (byte)((apByte & 0xFC) | 0x01);

    /// <summary>Bit 1 of the same byte: the firmware has taken the request.</summary>
    public static bool Ready(byte apByte) => (apByte & 0x02) != 0;

    public static string Hex(byte[] data) => Convert.ToHexString(data);
}
