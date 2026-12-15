using UnityEngine;

public enum Phase { Show, Practice, Test }

public static class SessionState
{
    public static int Level = 1;
    public static Phase Phase = Phase.Show;

    /// <summary>Boxes lie in random spots on the table (menu: Settings). Remembered on the device.</summary>
    public static bool RandomBoxes
    {
        get => PlayerPrefs.GetInt("RandomBoxes", 1) == 1;
        set { PlayerPrefs.SetInt("RandomBoxes", value ? 1 : 0); PlayerPrefs.Save(); }
    }

    // What each mode turns on (chosen in the main menu):
    //   Show     - everything visible, plus the full step guide and edge-protector markers on every unprotected edge.
    //   Practice - the normal helpers: colours, tooltips, live manifest alerts, next step on the tablet.
    //   Test     - no status colours or alerts; the trainee checks
    //              their load with the "Check my load" button on the manifest board.

    // The step-by-step guide (StepGuide). These two lines decide where it is on; to keep it to a
    // warm-up level later, only they have to change.

    /// <summary>The next step as text on the tablet.</summary>
    public static bool ShowSteps => Phase != Phase.Test;

    /// <summary>The arrow in the hall and the lit-up controller buttons.</summary>
    public static bool ShowPointers => Phase == Phase.Show;

    /// <summary>Status colours on cargo, tooltip status lines and live manifest alerts.</summary>
    public static bool ShowHints => Phase != Phase.Test;

    /// <summary>Red markers on unprotected strap edges even when no protector is being carried.</summary>
    public static bool AlwaysShowEdgeHints => Phase == Phase.Show;

    /// <summary>Red markers on unprotected strap edges while a protector is being carried.</summary>
    public static bool ShowEdgeHints => Phase != Phase.Test;
}
