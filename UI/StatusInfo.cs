namespace GhostDeck;

/// <summary>
/// Snapshot of app/device state for the Status tab. (The old standalone StatusForm
/// window was replaced by <see cref="StatusPage"/> in the tabbed MainForm.)
/// </summary>
public sealed record StatusInfo(
    ProfileId Profile, bool Active, bool Known, string Device,
    string TierText, Color TierColor,
    int Switches, TimeSpan InProfile, bool Autostart, string AppVersion,
    // Telemetry-only machines (issue #48): no EC interface in firmware, but the vendor WMI
    // data blocks report live CPU/GPU temperature. Temperatures are real, everything the EC
    // would provide (fans, RPM, profiles) is not.
    bool Telemetry = false,
    // Backup WMI path (TECHNICAL §81): the firmware refuses the method interface and the app
    // works with this model through its data blocks.
    bool BackupPath = false,
    // Monitoring-only because Windows has no definition of the interface at all (the probe
    // ended ClassMissing / InstanceMissing), as opposed to the firmware refusing the call.
    bool SchemaMissing = false);

/// <summary>
/// GhostDeck's own description of the laptop's method interface (Core/OwnSchema.cs), as the
/// card under Settings → System shows it. Present = our two classes are in Windows; Leftover =
/// only a part of ours is (one class, or an older set): of no use, and it can be removed; InUse =
/// the app talks through them now; CanAdd = Windows has no description at all on a laptop of this
/// make, so adding ours is on offer; TestSwitch = started with --own-wmi-only.
/// </summary>
public sealed record OwnSchemaView(bool Present, bool Leftover, bool InUse, bool CanAdd, bool TestSwitch)
{
    /// <summary>The card exists only where it has something to say. A laptop that works through the
    /// vendor's description and holds none of ours never sees it.</summary>
    public bool Show => Present || Leftover || CanAdd || TestSwitch;
}
