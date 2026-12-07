public enum Phase { Show, Practice, Test }

public static class SessionState
{
    public static int Level = 1;
    public static Phase Phase = Phase.Show;

    // What each mode turns on (chosen in the main menu):
    //   Show     - everything visible, plus edge-protector markers on every unprotected edge.
    //   Practice - the normal helpers: colours, tooltips, live manifest alerts.
    //   Test     - no status colours or alerts; the trainee checks
    //              their load with the "Check my load" button on the manifest board.

    /// <summary>Status colours on cargo, tooltip status lines and live manifest alerts.</summary>
    public static bool ShowHints => Phase != Phase.Test;

    /// <summary>Red markers on unprotected strap edges even when no protector is being carried.</summary>
    public static bool AlwaysShowEdgeHints => Phase == Phase.Show;

    /// <summary>Red markers on unprotected strap edges while a protector is being carried.</summary>
    public static bool ShowEdgeHints => Phase != Phase.Test;
}
