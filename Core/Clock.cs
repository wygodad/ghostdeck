namespace GhostDeck;

/// <summary>
/// The time as the disk history and its views see it. The app never moves it; a test or the
/// preview tool does, to show an afternoon at night or to walk over midnight and into a new week.
/// </summary>
internal static class Clock
{
    internal static TimeSpan ShiftForTest { get; set; }
    public static DateTime Now => DateTime.Now + ShiftForTest;
    public static DateTime Today => Now.Date;
}
