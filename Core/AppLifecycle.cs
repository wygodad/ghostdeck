using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace GhostDeck;

/// <summary>
/// Shutdown awareness + last-chance exception handling.
///
/// Every EC read goes through WMI, and WMI stops serving BEFORE our process is killed on a
/// Windows shutdown / logoff: each Get_Data then throws ManagementException "Shutting down".
/// The overlay timer polled the EC once a second straight on the UI thread, so that exception
/// escaped into the message loop and WinForms put up its ThreadExceptionDialog - a crash box on
/// the way down (reported on v1.23.1).
///
/// Two layers: <see cref="ShuttingDown"/> stops the pollers as soon as Windows announces the
/// session is ending, and the installed handlers make sure NO stray exception can ever raise a
/// dialog again - transient WMI noise is dropped, anything else is appended to errors.log.
/// </summary>
public static class AppLifecycle
{
    /// <summary>Windows is logging off / shutting down: stop touching the EC.</summary>
    public static volatile bool ShuttingDown;

    private static string LogPath => Path.Combine(AppSettings.Dir, "errors.log");
    private const long MaxLogBytes = 128 * 1024;

    /// <summary>Wired once from Program.Main, before the message loop starts.</summary>
    public static void Install()
    {
        SystemEvents.SessionEnding += (_, _) => ShuttingDown = true;
        SystemEvents.SessionEnded += (_, _) => ShuttingDown = true;

        // CatchException routes UI-thread exceptions to our handler instead of the built-in
        // "unhandled exception" dialog with Continue/Quit.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Report(e.Exception, "ui");
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Report(e.ExceptionObject as Exception, "domain");
    }

    /// <summary>
    /// True for failures that only mean "WMI is momentarily out": nothing to fix, nothing worth
    /// telling the user about. The caller skips that one read and tries again next time - a failed
    /// EC call drops the shared WMI session, so the next one reconnects on its own.
    /// </summary>
    public static bool IsTransient(Exception? ex)
    {
        switch (ex)
        {
            // NOTE: ManagementStatus.ShuttingDown (WBEM_E_SHUTTING_DOWN) does NOT mean Windows is
            // shutting down. It is what WMI answers while its provider host (WmiPrvSE.exe) or the
            // Winmgmt service is being recycled, which happens during normal work. It must never
            // set the ShuttingDown flag - that would stop all EC polling for the rest of the session.
            case ManagementException me:
                return me.ErrorCode is ManagementStatus.ShuttingDown or ManagementStatus.CallCanceled
                    or ManagementStatus.ServerTooBusy or ManagementStatus.Timedout;
            // RPC server unavailable / call failed: the WMI host is restarting or already gone
            case COMException com:
                return (uint)com.HResult is 0x800706BA or 0x800706BE or 0x80010108;
            default:
                return ShuttingDown;
        }
    }

    /// <summary>
    /// Human-readable reason for an EC access failure, for the report wizard's error box.
    /// The interesting case is `ManagementStatus.NotSupported` ("Unsupported"): the firmware
    /// answers the WMI call but refuses that request. Seen on a Delta 15 A5EFK (issue #48)
    /// whose MSI_ACPI does declare Get_Data/Set_Data, so the message stays factual about what
    /// happened and asks for a report instead of blaming a missing interface.
    /// </summary>
    public static string DescribeEcFailure(Exception? ex) => ex switch
    {
        ManagementException { ErrorCode: ManagementStatus.NotSupported } => Lang.T("ec_err_unsupported"),
        ManagementException { ErrorCode: ManagementStatus.AccessDenied } => Lang.T("ec_err_denied"),
        // class not registered at all - the fresh-Windows case from discussion #56
        ManagementException { ErrorCode: ManagementStatus.InvalidClass or ManagementStatus.NotFound } => Lang.T("ec_err_missing"),
        EcPathException => Lang.T("ec_err_backup_path"),   // before its base type below
        InvalidOperationException => Lang.T("ec_err_missing"),
        _ => ex?.Message ?? "",
    };

    /// <summary>One line in the same log for an event that is not an exception (a refused update, say). Never throws.</summary>
    public static void Note(string message)
    {
        try
        {
            Directory.CreateDirectory(AppSettings.Dir);
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxLogBytes) File.Delete(LogPath);
            File.AppendAllText(LogPath, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [note] {message}{Environment.NewLine}");
        }
        catch { }
    }

    /// <summary>
    /// The text without the places it names: a file's or a folder's path carries the Windows
    /// account's name, and in the search for games the games themselves.
    /// </summary>
    internal static string WithoutPaths(string text) =>
        System.Text.RegularExpressions.Regex.Replace(text, @"[^\r\n]+", line => LineWithoutPaths(line.Value));

    private static readonly System.Text.RegularExpressions.Regex PathStart = new(@"\b[A-Za-z]:[\\/]|\\\\");

    // A name can hold spaces, commas and apostrophes, so where a path ends is only certain at a double
    // quote and at a colon. In single quotes it ends at the last one of the line; without quotes
    // everything up to a colon, or to the end of the line, goes. Rather too much than half a name.
    private static string LineWithoutPaths(string line)
    {
        var sb = new System.Text.StringBuilder();
        int at = 0;
        while (PathStart.Match(line, at) is { Success: true } m)
        {
            sb.Append(line, at, m.Index - at).Append("(path)");
            char before = m.Index > 0 ? line[m.Index - 1] : ' ';
            int end = -1;
            if (before == '\'')
            {
                for (int i = line.Length - 1; i > m.Index && end < 0; i--)
                    if (line[i] == '\'' && (i + 1 == line.Length || !char.IsLetterOrDigit(line[i + 1]))) end = i;
                if (end > 0 && line.IndexOfAny(new[] { '\\', '/' }, end) >= 0) end = -1;   // the path goes on behind it
            }
            else
                for (int i = m.Index + 2; i < line.Length && end < 0; i++)
                    if (line[i] == '"' || line[i] == ':' && before != '"' && (i + 1 == line.Length || line[i + 1] is not ('\\' or '/'))) end = i;
            if (end < 0) return sb.ToString();
            at = end;
        }
        return sb.Append(line, at, line.Length - at).ToString();
    }

    /// <summary>Swallow a transient failure, record anything else. Never throws.</summary>
    /// <param name="paths">False = the entry is written without file and folder paths.</param>
    public static void Report(Exception? ex, string where, bool paths = true)
    {
        if (ex == null || IsTransient(ex)) return;
        try
        {
            Directory.CreateDirectory(AppSettings.Dir);
            if (File.Exists(LogPath) && new FileInfo(LogPath).Length > MaxLogBytes) File.Delete(LogPath);
            File.AppendAllText(LogPath,
                $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{where}] (0x{ex.HResult:X8}) {(paths ? ex.ToString() : WithoutPaths(ex.ToString()))}{Environment.NewLine}{Environment.NewLine}");
        }
        catch { }
    }
}
