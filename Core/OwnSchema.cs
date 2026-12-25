using System.Management;
using System.Runtime.InteropServices;
using System.Text;

namespace GhostDeck;

public enum OwnSchemaState
{
    Missing,   // none of ours in Windows (or a half-added / older set, which Add replaces)
    Present,   // both classes are there, in this version
    Foreign,   // a class of our name that does not carry our marker: never touched
}

/// <summary>What the start does about the description, see <see cref="OwnSchema.Decide"/>.</summary>
public enum OwnSchemaStep { None, Use, AddQuietly, Ask }

/// <summary>
/// GhostDeck's own description of the laptop's method interface, for a Windows that has none.
///
/// The interface lives in the firmware and is carried by Windows' own driver (wmiacpi.sys), but
/// Windows shows it as a class only once it has a description of it. On these laptops that
/// description comes with the vendor's software (msiapcfg.dll, MSI_ACPI and Package_32); a fresh
/// Windows has none, and the app could not reach the controller there (discussion #56). Here the
/// same interface is described under names of our own and handed to Windows' MOF compiler from
/// memory. Nothing of the vendor's is used, copied or changed: no file, no MofImagePath, no
/// class of theirs. The record is docs/OWN-WMI-DESCRIPTION.md (its section 3.1 prints the text
/// built here, so a change of the text below goes there too); the plain-language explanation
/// is docs/MSI-WMI-SCHEMA.md.
///
/// Written from public sources only:
///  - both GUIDs, the method numbers and directions, the 32-byte package: Linux kernel
///    documentation, "MSI WMI Platform Features" (docs.kernel.org/wmi/devices/msi-wmi-platform.html);
///  - the qualifiers of a class served by Windows' WDM provider (WMI, Dynamic, Provider, guid):
///    Microsoft, "WMI Class Qualifiers";
///  - the compiler: IMofCompiler, Windows SDK (wbemcli.h).
/// The methods are the publicly described ones that take the 32-byte package (numbers 3-29).
/// Declaring a method calls nothing; the app calls Get_EC, Get_Data and Set_Data.
/// </summary>
public static class OwnSchema
{
    public const string AcpiClass = "GhostDeck_Acpi";
    public const string PackageClass = "GhostDeck_Package32";

    // Every class of ours says so in its Description; the version changes with the text below,
    // so an older set is replaced.
    private const string Marker = "GhostDeck schema";
    private const string Version = Marker + " v1:";

    private const string Ns = @"root\WMI";
    private const string MethodsGuid = "{ABBC0F6E-8EA1-11d1-00A0-C90629100000}";
    private const string PackageGuid = "{ABBC0F63-8EA1-11d1-00A0-C90629100000}";

    // AppSettings.OwnSchemaConsent
    public const int ConsentNone = 0, ConsentGiven = 1, ConsentDeclined = 2;

    /// <summary>
    /// The test switch (--own-wmi-only): the app behaves as on a Windows without the vendor's
    /// description. Their classes are not called at all, so everything goes through ours.
    /// </summary>
    public static bool OnlyOwn { get; set; }

    /// <summary>"Remove" pressed while the app talks through these classes: they go after the tray has shut down.</summary>
    public static bool RemoveAtExit { get; set; }

    private enum Dir { Out, In, InOut }

    // number, name, direction of the Data parameter (kernel documentation, WmiMethodId 3-29)
    private static readonly (int Id, string Name, Dir Dir)[] Methods =
    {
        (3, "Get_EC", Dir.Out), (4, "Set_EC", Dir.In),
        (5, "Get_BIOS", Dir.InOut), (6, "Set_BIOS", Dir.InOut),
        (7, "Get_SMBUS", Dir.InOut), (8, "Set_SMBUS", Dir.InOut),
        (9, "Get_MasterBattery", Dir.InOut), (10, "Set_MasterBattery", Dir.InOut),
        (11, "Get_SlaveBattery", Dir.InOut), (12, "Set_SlaveBattery", Dir.InOut),
        (13, "Get_Temperature", Dir.InOut), (14, "Set_Temperature", Dir.InOut),
        (15, "Get_Thermal", Dir.InOut), (16, "Set_Thermal", Dir.InOut),
        (17, "Get_Fan", Dir.InOut), (18, "Set_Fan", Dir.InOut),
        (19, "Get_Device", Dir.InOut), (20, "Set_Device", Dir.InOut),
        (21, "Get_Power", Dir.InOut), (22, "Set_Power", Dir.InOut),
        (23, "Get_Debug", Dir.InOut), (24, "Set_Debug", Dir.InOut),
        (25, "Get_AP", Dir.InOut), (26, "Set_AP", Dir.InOut),
        (27, "Get_Data", Dir.InOut), (28, "Set_Data", Dir.InOut),
        (29, "Get_WMI", Dir.Out),
    };

    /// <summary>The MOF text handed to the compiler (ASCII).</summary>
    public static string MofText()
    {
        var sb = new StringBuilder();
        sb.Append("#pragma namespace(\"\\\\\\\\.\\\\root\\\\WMI\")\r\n\r\n");
        sb.Append("[WMI, Locale(\"MS\\\\0x409\"),\r\n");
        sb.Append($" Description(\"{Version} 32-byte package\"),\r\n");
        sb.Append($" guid(\"{PackageGuid}\")]\r\n");
        sb.Append($"class {PackageClass}\r\n{{\r\n");
        sb.Append("    [WmiDataId(1), read, write, Description(\"32 bytes of data\")] uint8 Bytes[32];\r\n");
        sb.Append("};\r\n\r\n");
        sb.Append("[WMI, Dynamic, Provider(\"WmiProv\"), Locale(\"MS\\\\0x409\"),\r\n");
        sb.Append($" Description(\"{Version} firmware methods\"),\r\n");
        sb.Append($" guid(\"{MethodsGuid}\")]\r\n");
        sb.Append($"class {AcpiClass}\r\n{{\r\n");
        sb.Append("    [key, read] string InstanceName;\r\n");
        sb.Append("    [read] boolean Active;\r\n");
        foreach (var (id, name, dir) in Methods)
        {
            string what = name.StartsWith("Set", StringComparison.Ordinal) ? "Set the contents of a package" : "Return the contents of a package";
            string d = dir switch { Dir.Out => "out", Dir.In => "in", _ => "in, out" };
            sb.Append($"    [WmiMethodId({id}), Implemented, read, write, Description(\"{what}\")] void {name}([{d}, id(0)] {PackageClass} Data);\r\n");
        }
        sb.Append("};\r\n");
        return sb.ToString();
    }

    /// <summary>
    /// What the start does when the probe through the vendor's classes has ended. Only a Windows
    /// that has no such class at all is ours to help: a class that is there and refuses the call,
    /// or has no instance, is the firmware speaking, and a description changes nothing about it.
    /// </summary>
    public static OwnSchemaStep Decide(FirmwareProbeStatus vendor, OwnSchemaState? own, int consent, bool msiLaptop)
    {
        if (vendor != FirmwareProbeStatus.ClassMissing) return OwnSchemaStep.None;
        if (own == OwnSchemaState.Present) return OwnSchemaStep.Use;     // added earlier: nothing changes in Windows
        if (own != OwnSchemaState.Missing) return OwnSchemaStep.None;    // a foreign class of our name, or the look failed: hands off
        if (!msiLaptop) return OwnSchemaStep.None;                       // nothing is added on another make of computer
        return consent switch
        {
            ConsentGiven => OwnSchemaStep.AddQuietly,   // the owner agreed on this machine and Windows lost the classes since
            ConsentNone => OwnSchemaStep.Ask,
            _ => OwnSchemaStep.None,                    // removed by the owner: Settings → System adds them again
        };
    }

    private enum One { Missing, Current, Older, Foreign }

    private static One Look(string className)
    {
        try
        {
            using var cls = new ManagementClass(Ns, className, null);
            cls.Get();
            string? desc = null;
            foreach (QualifierData q in cls.Qualifiers)
                if (string.Equals(q.Name, "Description", StringComparison.OrdinalIgnoreCase)) desc = q.Value as string;
            if (desc == null || !desc.StartsWith(Marker, StringComparison.Ordinal)) return One.Foreign;
            return desc.StartsWith(Version, StringComparison.Ordinal) ? One.Current : One.Older;
        }
        catch (ManagementException ex) when (ex.ErrorCode is ManagementStatus.InvalidClass or ManagementStatus.NotFound)
        {
            return One.Missing;
        }
    }

    /// <summary>Are our classes in Windows? Throws what WMI throws when it cannot be asked.</summary>
    public static OwnSchemaState State()
    {
        One a = Look(AcpiClass), p = Look(PackageClass);
        if (a == One.Foreign || p == One.Foreign) return OwnSchemaState.Foreign;
        return a == One.Current && p == One.Current ? OwnSchemaState.Present : OwnSchemaState.Missing;
    }

    /// <summary>The same, null when WMI could not be asked.</summary>
    public static OwnSchemaState? TryState()
    {
        try { return State(); }
        catch (Exception ex) when (IsWmiFailure(ex)) { return null; }
    }

    /// <summary>
    /// Adds the two classes (administrator). A set of ours that is older or half there is taken
    /// out first; a class of our name that is not ours stops it. Null = added and seen in
    /// Windows, else what went wrong. On failure nothing of ours is left behind.
    /// </summary>
    public static string? Add()
    {
        try
        {
            One a = Look(AcpiClass), p = Look(PackageClass);
            if (a == One.Foreign || p == One.Foreign)
                return $"a class named {(a == One.Foreign ? AcpiClass : PackageClass)} is already in Windows and is not GhostDeck's";
            if (a == One.Current && p == One.Current) return null;
            if (a != One.Missing || p != One.Missing)
            {
                if (Remove() is { } left) return left;
            }
            string? err = Compile(MofText());
            if (err == null && (Look(AcpiClass) != One.Current || Look(PackageClass) != One.Current))
                err = "the classes did not appear in Windows after the compiler accepted them";
            if (err != null) Remove();
            return err;
        }
        catch (Exception ex) when (IsWmiFailure(ex))
        {
            return ex.GetType().Name + ": " + ex.Message;
        }
    }

    /// <summary>
    /// Removes our classes, the method class first. A class of the same name without our marker
    /// is left alone. Null = none of ours is left, else what went wrong.
    /// </summary>
    public static string? Remove()
    {
        string? problem = null;
        foreach (string name in new[] { AcpiClass, PackageClass })
        {
            try
            {
                if (Look(name) is One.Current or One.Older)
                {
                    using var cls = new ManagementClass(Ns, name, null);
                    cls.Delete();
                }
            }
            catch (Exception ex) when (IsWmiFailure(ex))
            {
                problem ??= name + ": " + ex.GetType().Name + ": " + ex.Message;
            }
        }
        return problem;
    }

    /// <summary>One line for the diagnostic package.</summary>
    public static string Describe()
    {
        try
        {
            return $"{AcpiClass}: {Look(AcpiClass)}, {PackageClass}: {Look(PackageClass)}";
        }
        catch (Exception ex) when (IsWmiFailure(ex))
        {
            return "could not be read (" + ex.GetType().Name + ": " + ex.Message + ")";
        }
    }

    private static bool IsWmiFailure(Exception ex) =>
        ex is ManagementException or COMException or UnauthorizedAccessException or InvalidCastException or TypeLoadException;

    // ---- Windows' MOF compiler (IMofCompiler, wbemcli.h), fed from memory ----
    // From memory, so there is no file another process could swap between writing and compiling.

    private static readonly Guid ClsidMofCompiler = new("6daf9757-2e37-11d2-aec9-00c04fb68820");

    // WBEM_COMPILE_STATUS_INFO
    [StructLayout(LayoutKind.Sequential)]
    private struct CompileStatusInfo
    {
        public int PhaseError;
        public int HResult;
        public int ObjectNum;
        public int FirstLine;
        public int LastLine;
        public uint OutFlags;
    }

    [ComImport, Guid("6daf974e-2e37-11d2-aec9-00c04fb68820"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMofCompiler
    {
        [PreserveSig]
        int CompileFile(
            [MarshalAs(UnmanagedType.LPWStr)] string fileName,
            [MarshalAs(UnmanagedType.LPWStr)] string? serverAndNamespace,
            [MarshalAs(UnmanagedType.LPWStr)] string? user,
            [MarshalAs(UnmanagedType.LPWStr)] string? authority,
            [MarshalAs(UnmanagedType.LPWStr)] string? password,
            int optionFlags, int classFlags, int instanceFlags, ref CompileStatusInfo info);

        [PreserveSig]
        int CompileBuffer(
            int buffSize,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 0)] byte[] buffer,
            [MarshalAs(UnmanagedType.LPWStr)] string? serverAndNamespace,
            [MarshalAs(UnmanagedType.LPWStr)] string? user,
            [MarshalAs(UnmanagedType.LPWStr)] string? authority,
            [MarshalAs(UnmanagedType.LPWStr)] string? password,
            int optionFlags, int classFlags, int instanceFlags, ref CompileStatusInfo info);

        [PreserveSig]
        int CreateBMOF(
            [MarshalAs(UnmanagedType.LPWStr)] string textFileName,
            [MarshalAs(UnmanagedType.LPWStr)] string bmofFileName,
            [MarshalAs(UnmanagedType.LPWStr)] string? serverAndNamespace,
            int optionFlags, int classFlags, int instanceFlags, ref CompileStatusInfo info);
    }

    /// <summary>Parses the text and changes nothing (WBEM_FLAG_CHECK_ONLY). Null = it parses.</summary>
    public static string? CheckSyntax()
    {
        try { return Compile(MofText(), checkOnly: true); }
        catch (Exception ex) when (IsWmiFailure(ex)) { return ex.GetType().Name + ": " + ex.Message; }
    }

    private static string? Compile(string mof, bool checkOnly = false)
    {
        object? com = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidMofCompiler, throwOnError: true)!;
            com = Activator.CreateInstance(type);
            if (com is not IMofCompiler compiler) return "Windows' MOF compiler is not available";
            // the text buffer is ASCII and not zero-terminated (IMofCompiler::CompileBuffer)
            byte[] text = Encoding.ASCII.GetBytes(mof);
            var info = default(CompileStatusInfo);
            int hr = compiler.CompileBuffer(text.Length, text, null, null, null, null, checkOnly ? 1 : 0, 0, 0, ref info);
            return hr == 0 ? null
                : $"the MOF compiler returned 0x{hr:X8} (phase {info.PhaseError}, 0x{info.HResult:X8}, lines {info.FirstLine}-{info.LastLine})";
        }
        finally
        {
            if (com != null && Marshal.IsComObject(com)) Marshal.ReleaseComObject(com);
        }
    }
}
