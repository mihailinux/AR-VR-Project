using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.SceneManagement;
using TMPro;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

public class CargoManifestBoard : MonoBehaviour
{
    public static CargoManifestBoard Instance { get; private set; }

    [Header("Refresh Rate")]
    public float refreshInterval = 0.25f;

    private TextMeshPro boardText;
    private float nextRefresh;
    private readonly HashSet<string> reportedStack = new HashSet<string>();

    // Test mode: results stay hidden until the trainee presses "Check my load"
    public bool ResultsRevealed { get; private set; }
    private Renderer checkButtonRend;
    private TextMeshPro checkButtonText;

    // Fixed spot on a post to the right of the player (standing at the dock, facing the trucks),
    // turned toward the work area in front of the mini trailer. It does not follow the player.
    public static Vector3 DefaultPosition = new Vector3(1.3f, 1.35f, -3.2f);
    public static Vector3 DefaultFacing = new Vector3(0f, 0f, -3.5f);
    const float FloorY = 0.10f;   // top of the dock

    // Automatically spawns the board in every scene with a mini bed, no Editor setup needed.
    // (AfterSceneLoad only fires for the FIRST scene, which is the main menu in a build,
    // so we also listen for later scene loads.)
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void HookSceneLoads()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        AutoCreateBoard();
    }

    static void OnSceneLoaded(Scene s, LoadSceneMode m) => AutoCreateBoard();

    private static void AutoCreateBoard()
    {
        if (Instance != null || BedFrame.Mini == null) return;

        var go = new GameObject("CargoManifestBoard");
        go.AddComponent<CargoManifestBoard>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        BuildBoardGeometry();
    }

    private void BuildBoardGeometry()
    {
        // The readable side is the board's -Z side, so +Z points away from the player.
        Vector3 away = DefaultPosition - DefaultFacing;
        away.y = 0f;
        transform.position = DefaultPosition;
        transform.rotation = Quaternion.LookRotation(away.normalized, Vector3.up) * Quaternion.Euler(10f, 0f, 0f);   // tilted back a little, like a lectern

        // Post from the dock floor up to the bottom of the board
        float postTop = DefaultPosition.y - 0.2f;
        var post = RuntimeMaterials.Primitive(PrimitiveType.Cylinder);
        post.name = "BoardPost";
        Destroy(post.GetComponent<Collider>());
        post.transform.SetParent(transform, false);
        post.transform.rotation = Quaternion.identity;
        post.transform.position = new Vector3(DefaultPosition.x, (FloorY + postTop) * 0.5f, DefaultPosition.z) + transform.forward * 0.03f;
        post.transform.localScale = new Vector3(0.05f, (postTop - FloorY) * 0.5f, 0.05f);
        var postMat = new Material(RuntimeMaterials.UnlitColorShader) { color = new Color(0.25f, 0.27f, 0.3f) };
        post.GetComponent<Renderer>().material = postMat;

        // Outer metallic border frame
        var frame = RuntimeMaterials.Primitive(PrimitiveType.Cube);
        frame.name = "BoardFrame";
        Destroy(frame.GetComponent<Collider>());
        frame.transform.SetParent(transform, false);
        frame.transform.localScale = new Vector3(0.68f, 0.44f, 0.015f);
        var frameMat = new Material(RuntimeMaterials.UnlitColorShader);
        frameMat.color = new Color(0.18f, 0.20f, 0.24f);
        frame.GetComponent<Renderer>().material = frameMat;

        // Dark matte screen surface
        var screen = RuntimeMaterials.Primitive(PrimitiveType.Quad);
        screen.name = "BoardScreen";
        Destroy(screen.GetComponent<Collider>());
        screen.transform.SetParent(transform, false);
        screen.transform.localPosition = new Vector3(0f, 0f, -0.0085f);
        screen.transform.localScale = new Vector3(0.64f, 0.40f, 1f);
        var screenMat = new Material(RuntimeMaterials.UnlitColorShader);
        screenMat.color = new Color(0.06f, 0.07f, 0.10f);
        screen.GetComponent<Renderer>().material = screenMat;

        // TextMeshPro display surface
        var textGo = new GameObject("ManifestText");
        textGo.transform.SetParent(transform, false);
        textGo.transform.localPosition = new Vector3(0f, 0f, -0.010f);

        boardText = textGo.AddComponent<TextMeshPro>();
        boardText.fontSize = 0.19f;
        boardText.alignment = TextAlignmentOptions.TopLeft;
        boardText.rectTransform.sizeDelta = new Vector2(0.60f, 0.36f);
        boardText.color = Color.white;

        if (!SessionState.ShowHints) BuildCheckButton();
    }

    // "Check my load" button beside the board (Test mode only)
    private void BuildCheckButton()
    {
        var btn = RuntimeMaterials.Primitive(PrimitiveType.Cube);
        btn.name = "CheckLoadButton";
        btn.transform.SetParent(transform, false);
        btn.transform.localPosition = new Vector3(0.43f, -0.12f, -0.01f);
        btn.transform.localScale = new Vector3(0.16f, 0.08f, 0.03f);
        checkButtonRend = btn.GetComponent<Renderer>();
        checkButtonRend.material = new Material(RuntimeMaterials.UnlitColorShader);

        var textGo = new GameObject("Label");
        textGo.transform.SetParent(btn.transform, false);
        textGo.transform.localPosition = new Vector3(0f, 0f, -0.6f);
        textGo.transform.localScale = new Vector3(1f / 0.16f, 1f / 0.08f, 1f / 0.03f);   // undo the cube's scale
        checkButtonText = textGo.AddComponent<TextMeshPro>();
        checkButtonText.fontSize = 0.17f;
        checkButtonText.alignment = TextAlignmentOptions.Center;
        checkButtonText.rectTransform.sizeDelta = new Vector2(0.15f, 0.07f);
        checkButtonText.color = Color.white;

        var inter = btn.AddComponent<XRSimpleInteractable>();
        inter.selectEntered.AddListener(args =>
        {
            ResultsRevealed = !ResultsRevealed;
            UpdateCheckButton();
            RefreshManifest();
            Sfx.Play(Sfx.Kind.UiTick, btn.transform.position, 0.7f);
            if (args.interactorObject is XRBaseInputInteractor input) input.SendHapticImpulse(0.25f, 0.03f);
        });
        UpdateCheckButton();
    }

    private void UpdateCheckButton()
    {
        if (checkButtonRend == null) return;
        checkButtonRend.material.color = ResultsRevealed ? new Color(0.35f, 0.37f, 0.42f) : new Color(0.1f, 0.55f, 0.3f);
        checkButtonText.text = ResultsRevealed ? "<b>Hide results</b>" : "<b>Check my load</b>";
    }

    /// <summary>Hides the Test-mode results again (called on reset).</summary>
    public void HideResults()
    {
        ResultsRevealed = false;
        UpdateCheckButton();
        if (boardText != null) RefreshManifest();
    }

    void Update()
    {
        if (boardText == null || Time.time < nextRefresh) return;
        nextRefresh = Time.time + refreshInterval;
        RefreshManifest();
    }

    public void RefreshManifest()
    {
        var items = CargoItem.all;
        int totalBoxes = items.Count;
        int loadedBoxes = 0;
        float totalLoadedKg = 0f;

        int activeStraps = 0;
        int uncrankedStraps = 0;
        int unprotectedEdges = 0;
        foreach (var s in MiniStrapRoll.allStraps)
        {
            if (s != null && s.isPlacedOnBed)
            {
                activeStraps++;
                if (s.currentPretensionN < 500f) uncrankedStraps++;
                unprotectedEdges += s.UnprotectedEdgeCount;
            }
        }

        foreach (var item in items)
        {
            if (item != null && item.onBed)
            {
                loadedBoxes++;
                totalLoadedKg += item.massKg;
            }
        }

        bool hidden = !SessionState.ShowHints && !ResultsRevealed;
        string mode = SessionState.Phase == Phase.Test ? "TEST" : SessionState.Phase == Phase.Practice ? "PRACTICE" : "SHOW";

        StringBuilder sb = new StringBuilder();
        sb.AppendLine($"<b><color=#38BDF8>CARGO MANIFEST & LOAD STATUS</color></b>   <color=#64748B>[{mode} MODE]</color>");
        sb.AppendLine($"<color=#94A3B8>Loaded: {loadedBoxes}/{totalBoxes} Boxes ({totalLoadedKg:0} kg)   |   Straps: {activeStraps}</color>");
        sb.AppendLine("<color=#334155>------------------------------------------------------------</color>");

        if (hidden)
        {
            foreach (var item in items)
            {
                if (item == null) continue;
                string st = item.isHeld ? "<color=#E879F9>[In Hand]</color>"
                          : item.onBed ? "<color=#CBD5E1>Loaded</color>"
                          : "<color=#94A3B8>Not loaded</color>";
                sb.AppendLine($"<b>{item.name}</b>  <color=#CBD5E1>{item.massKg:0}kg</color>  →  {st}");
            }
            sb.AppendLine();
            sb.AppendLine("<color=#FDE047>Load and secure the cargo, then press <b>Check my load</b>.</color>");
            SetText(sb);
            return;
        }

        List<string> warnings = new List<string>();
        reportedStack.Clear();

        foreach (var item in items)
        {
            if (item == null) continue;

            item.GetStrapSummary(out int strapCount, out float totalDaN);
            string specs = $"{item.massKg:0}kg ({item.realSizeM.x:0.0}×{item.realSizeM.y:0.0}×{item.realSizeM.z:0.0}m)";
            string status;

            if (item.isHeld)
            {
                status = "<color=#E879F9>[In Hand]</color>";
            }
            else if (item.onSupply)
            {
                status = "<color=#94A3B8>On Table</color>";
            }
            else if (!item.onBed)
            {
                status = "<color=#F87171>Off Bed</color>";
            }
            else
            {
                List<string> badges = new List<string>();
                if (item.formFitFront) badges.Add("<color=#4ADE80>Form-Fit OK</color>");
                if (strapCount > 0)
                {
                    string c = totalDaN >= 200f ? "#4ADE80" : "#FACC15";
                    badges.Add($"<color={c}>Strap {totalDaN:0}daN</color>");
                }
                if (item.stackedOn != null) badges.Add("<color=#38BDF8>Stacked</color>");
                string matBadge = item.onMat ? "<color=#60A5FA>Anti-Slip OK</color>" : null;

                if (badges.Count == 0)
                {
                    status = "<color=#FB923C>UNSECURED</color>" + (matBadge != null ? " + " + matBadge : "");
                    warnings.Add(item.onMat
                        ? $"• <b>{item.name}</b> is on an anti-slip mat but still needs Form-Fit or Strap"
                        : $"• <b>{item.name}</b> is loose on bed (needs Form-Fit or Strap)");
                }
                else
                {
                    if (matBadge != null) badges.Add(matBadge);
                    status = string.Join(" + ", badges);
                }

                // Geometric & handling callouts
                if (item.realSizeM.y > item.realSizeM.x * 2.0f && strapCount == 0)
                    warnings.Add($"• <b>{item.name}</b> is tall ({item.realSizeM.y:0.0}m) — high tipping risk without strap");

                // Handling marks / stacking rules (one alert per broken rule)
                if (item.StackViolation != null && reportedStack.Add(item.StackViolation))
                    warnings.Add($"• <b>Stacking:</b> {item.StackViolation} — move <b>{item.name}</b>");
            }

            sb.AppendLine($"<b>{item.name}</b>  <color=#CBD5E1>{specs}</color>  →  {status}");
        }

        if (unprotectedEdges > 0)
            warnings.Insert(0, $"• <b>{unprotectedEdges} cargo edge(s)</b> under straps without edge protector — grab protectors from the supply table");

        if (uncrankedStraps > 0)
            warnings.Insert(0, $"• <b>{uncrankedStraps} strap(s)</b> under 50 daN — pump the ratchet handle on the right rail");

        bool testResult = !SessionState.ShowHints;   // revealed Test-mode results
        if (testResult && loadedBoxes < totalBoxes)
            warnings.Insert(0, $"• <b>{totalBoxes - loadedBoxes} box(es)</b> not loaded on the truck");

        if (warnings.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine(testResult
                ? $"<color=#F87171><b>NOT READY: {warnings.Count} issue(s) found</b></color>"
                : "<color=#FACC15><b>LOAD CHECKLIST ALERTS:</b></color>");
            int maxAlerts = Mathf.Min(warnings.Count, 3);
            for (int i = 0; i < maxAlerts; i++)
                sb.AppendLine($"<color=#FDE047>{warnings[i]}</color>");
            if (warnings.Count > maxAlerts)
                sb.AppendLine($"<color=#94A3B8>+ {warnings.Count - maxAlerts} more</color>");
        }
        else if (loadedBoxes > 0)
        {
            sb.AppendLine();
            sb.AppendLine(testResult
                ? "<color=#4ADE80><b>PASSED: all cargo loaded and secured!</b></color>"
                : "<color=#4ADE80><b>All loaded cargo secured — ready for FAHRTEST!</b></color>");
        }

        SetText(sb);
    }

    private void SetText(StringBuilder sb)
    {
        string text = sb.ToString();
        if (text != boardText.text) boardText.text = text;   // skip TMP mesh rebuilds when unchanged
    }
}