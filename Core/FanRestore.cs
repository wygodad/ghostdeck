namespace GhostDeck;

/// <summary>
/// Gives the fans back after a test that wrote its own curves (the two-table test on two pages,
/// the fan sweep). One refused write used to end the whole restore: the test's flat curve stayed
/// in the controller, with the custom-curve fan mode on. So the restore is tried three times, and
/// the tables and the fan mode are separate steps: the firmware reads the tables only in the
/// custom-curve mode (docs/TWO-FAN-TABLES.md, 5), so a mode that is back takes the fans out of the
/// test even while the tables are not.
/// </summary>
public static class FanRestore
{
    public const int Tries = 3;

    /// <summary>Between two tries. Closing the app waits six seconds for a test, so all of them have to fit.</summary>
    public const int PauseMs = 500;

    /// <param name="tables">Writes the curve tables found before the test.</param>
    /// <param name="mode">Writes the fan mode found before the test.</param>
    /// <param name="curveMode">That mode is the custom-curve one: it must not go on over the test's tables.</param>
    /// <param name="autoMode">Writes the profile's ordinary fan mode: what is left when a custom curve was on and its tables cannot be written.</param>
    /// <returns>True when both the tables and the mode went through; false = the user has to be told.</returns>
    public static bool PutBack(Action tables, Action mode, bool curveMode, Action autoMode, int pauseMs = PauseMs)
    {
        static bool Do(Action act) { try { act(); return true; } catch { return false; } }
        bool tablesBack = false, modeBack = false;
        for (int i = 0; i < Tries; i++)
        {
            if (i > 0) Thread.Sleep(pauseMs);
            tablesBack = tablesBack || Do(tables);
            if (tablesBack || !curveMode) modeBack = modeBack || Do(mode);
            if (tablesBack && modeBack) return true;
        }
        if (curveMode && !tablesBack) Do(autoMode);
        return false;
    }
}
