using System.Collections;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Task tablet (the "task card" from the requirements): lists the cargo that has to be loaded.
/// It rests on a small stand next to the start spot. Grab it with either hand to read it;
/// let go and it glides back to its stand, so it can never be lost or dropped on the floor.
/// Each line ticks itself off as the job gets done:
///   [ ]  not loaded yet
///   [•]  on the truck, still needs securing (form-fit or a tensioned strap)
///   [x]  done (crossed out)
/// In Test mode it only ticks off "loaded", so it gives away nothing about securing.
/// Spawns itself in any scene with a mini bed, like the manifest board.
/// </summary>
public class TaskTablet : MonoBehaviour
{
    public static TaskTablet Instance { get; private set; }

    // Size of the screen in metres (about a small tablet)
    const float W = 0.20f, H = 0.15f;

    // Stand: foot position on the dock, front-left of the start spot (within arm's reach of it)
    public static Vector3 StandPosition = new Vector3(-0.55f, 0.10f, -3.85f);
    // The spot the resting tablet is turned toward (the player's head at the start)
    public static Vector3 StandFacing = new Vector3(0f, 1.5f, -4.23f);
    const float StandHeight = 1.0f;
    const float RestTiltDeg = 35f;     // leaned back so the screen faces up toward the eyes
    const float ReturnSeconds = 0.3f;

    // Pose in the hand while held: just above and in front of the controller,
    // tilted so the screen faces the eyes when the hand is held in front of the chest.
    static readonly Vector3 HandOffset = new Vector3(0f, 0.05f, 0.09f);
    static readonly Vector3 HandEuler = new Vector3(45f, 0f, 0f);

    const float MinStrapDaN = 50f;   // same threshold the manifest uses for "tensioned"

    TextMeshPro text;
    float nextRefresh;
    string lastText;

    XRGrabInteractable grab;
    Vector3 restPos;
    Quaternion restRot;
    Coroutine returning;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void HookSceneLoads()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        AutoCreate();
    }

    static void OnSceneLoaded(Scene s, LoadSceneMode m) => AutoCreate();

    static void AutoCreate()
    {
        if (Instance != null || BedFrame.Mini == null) return;
        new GameObject("TaskTablet").AddComponent<TaskTablet>();
    }

    void Awake()
    {
        if (Instance != null && Instance != this) { Destroy(gameObject); return; }
        Instance = this;
        Build();
        BuildStand();
        MakeGrabbable();
        Refresh();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------- Stand and grabbing ----------

    void BuildStand()
    {
        // Where the tablet rests: on top of the stand, turned toward the start spot
        Vector3 away = StandPosition - StandFacing;
        away.y = 0f;
        Quaternion yaw = Quaternion.LookRotation(away.normalized, Vector3.up);
        restRot = yaw * Quaternion.Euler(RestTiltDeg, 0f, 0f);
        restPos = StandPosition + Vector3.up * (StandHeight + 0.075f);
        transform.SetPositionAndRotation(restPos, restRot);

        var mat = new Material(RuntimeMaterials.UnlitColorShader) { color = new Color(0.25f, 0.27f, 0.3f) };
        var stand = new GameObject("TabletStand").transform;
        stand.SetPositionAndRotation(StandPosition, yaw);
        StandPart(stand, PrimitiveType.Cylinder, new Vector3(0f, StandHeight * 0.5f, 0.04f), new Vector3(0.04f, StandHeight * 0.5f, 0.04f), Quaternion.identity, mat);
        StandPart(stand, PrimitiveType.Cube, new Vector3(0f, 0.01f, 0.04f), new Vector3(0.22f, 0.02f, 0.22f), Quaternion.identity, mat);
        // Slanted rest plate behind the tablet and a small lip under its bottom edge
        Quaternion tilt = Quaternion.Euler(RestTiltDeg, 0f, 0f);
        StandPart(stand, PrimitiveType.Cube, new Vector3(0f, StandHeight + 0.075f, 0f) + tilt * new Vector3(0f, 0f, 0.008f),
                  new Vector3(0.16f, 0.12f, 0.006f), tilt, mat);
        StandPart(stand, PrimitiveType.Cube, new Vector3(0f, StandHeight + 0.075f, 0f) + tilt * new Vector3(0f, -(H * 0.5f + 0.012f), -0.004f),
                  new Vector3(0.18f, 0.006f, 0.022f), tilt, mat);
    }

    static void StandPart(Transform parent, PrimitiveType type, Vector3 localPos, Vector3 scale, Quaternion localRot, Material mat)
    {
        var go = RuntimeMaterials.Primitive(type);
        go.name = "StandPart";
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localRotation = localRot;
        go.transform.localScale = scale;
        var r = go.GetComponent<Renderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    void MakeGrabbable()
    {
        var box = gameObject.AddComponent<BoxCollider>();
        box.size = new Vector3(W + 0.02f, H + 0.02f, 0.014f);

        var body = gameObject.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = false;

        // The point on the tablet that lines up with the hand, so it sits readable in the hand
        var attach = new GameObject("Attach").transform;
        attach.SetParent(transform, false);
        Quaternion inv = Quaternion.Inverse(Quaternion.Euler(HandEuler));
        attach.localRotation = inv;
        attach.localPosition = inv * -HandOffset;

        grab = gameObject.AddComponent<XRGrabInteractable>();
        grab.attachTransform = attach;
        grab.useDynamicAttach = false;
        grab.throwOnDetach = false;
        grab.movementType = XRBaseInteractable.MovementType.Instantaneous;
        grab.selectEntered.AddListener(_ =>
        {
            if (returning != null) { StopCoroutine(returning); returning = null; }
        });
        grab.selectExited.AddListener(_ =>
        {
            if (!grab.isSelected && isActiveAndEnabled) returning = StartCoroutine(ReturnToStand());
        });
    }

    IEnumerator ReturnToStand()
    {
        Vector3 p0 = transform.position;
        Quaternion r0 = transform.rotation;
        for (float t = 0f; t < ReturnSeconds; t += Time.deltaTime)
        {
            float u = Mathf.SmoothStep(0f, 1f, t / ReturnSeconds);
            transform.SetPositionAndRotation(Vector3.Lerp(p0, restPos, u), Quaternion.Slerp(r0, restRot, u));
            yield return null;
        }
        transform.SetPositionAndRotation(restPos, restRot);
        returning = null;
    }

    // ---------- Construction ----------

    void Build()
    {
        // Dark mode: near-black aluminium body, very dark screen, light text
        var bodyMat = new Material(RuntimeMaterials.LitShader);
        bodyMat.SetColor("_BaseColor", new Color(0.09f, 0.095f, 0.11f));
        bodyMat.SetFloat("_Smoothness", 0.55f);
        bodyMat.SetFloat("_Metallic", 0.6f);
        var screenMat = new Material(RuntimeMaterials.UnlitColorShader) { color = new Color(0.055f, 0.065f, 0.085f) };
        var lensMat = new Material(RuntimeMaterials.UnlitColorShader) { color = new Color(0.02f, 0.02f, 0.025f) };

        const float bezel = 0.009f, depth = 0.007f;
        // Body: rounded slab like a real tablet
        Part("TabletBody", RoundedSlab(W + 2f * bezel, H + 2f * bezel, depth, 0.014f, 6), Vector3.zero, bodyMat);
        // Screen: rounded glass just proud of the front face
        Part("TabletScreen", RoundedSlab(W, H, 0.0008f, 0.007f, 6), new Vector3(0f, 0f, -depth * 0.5f - 0.0004f), screenMat);
        // Front camera dot in the top bezel
        Part("TabletCamera", RoundedSlab(0.0035f, 0.0035f, 0.0006f, 0.00175f, 4),
             new Vector3(0f, H * 0.5f + bezel * 0.5f, -depth * 0.5f - 0.0003f), lensMat);

        var textGo = new GameObject("TabletText");
        textGo.transform.SetParent(transform, false);
        textGo.transform.localPosition = new Vector3(0f, 0f, -depth * 0.5f - 0.0012f);
        text = textGo.AddComponent<TextMeshPro>();
        text.rectTransform.sizeDelta = new Vector2(W - 0.018f, H - 0.014f);
        text.alignment = TextAlignmentOptions.TopLeft;
        text.enableAutoSizing = true;
        text.fontSizeMin = 0.05f;
        text.fontSizeMax = 0.11f;
        text.color = new Color(0.9f, 0.92f, 0.95f);
        text.textWrappingMode = TextWrappingModes.Normal;
    }

    void Part(string name, Mesh mesh, Vector3 localPos, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = localPos;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    /// <summary>A flat box with rounded corners (front faces -Z), centred on the origin.</summary>
    static Mesh RoundedSlab(float w, float h, float d, float radius, int cornerSegs)
    {
        radius = Mathf.Min(radius, Mathf.Min(w, h) * 0.5f);
        // Outline, counter-clockwise seen from the back (+Z)
        var outline = new System.Collections.Generic.List<Vector2>();
        Vector2[] centres = {
            new Vector2(w * 0.5f - radius, h * 0.5f - radius), new Vector2(-w * 0.5f + radius, h * 0.5f - radius),
            new Vector2(-w * 0.5f + radius, -h * 0.5f + radius), new Vector2(w * 0.5f - radius, -h * 0.5f + radius) };
        for (int c = 0; c < 4; c++)
            for (int i = 0; i <= cornerSegs; i++)
            {
                float a = (c * 90f + 90f * i / cornerSegs) * Mathf.Deg2Rad;
                outline.Add(centres[c] + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius);
            }
        int n = outline.Count;
        var verts = new System.Collections.Generic.List<Vector3>();
        var norms = new System.Collections.Generic.List<Vector3>();
        var tris = new System.Collections.Generic.List<int>();
        float zf = -d * 0.5f, zb = d * 0.5f;

        // Front (fan from the centre, facing -Z)
        int f0 = verts.Count;
        verts.Add(new Vector3(0f, 0f, zf)); norms.Add(Vector3.back);
        for (int i = 0; i < n; i++) { verts.Add(new Vector3(outline[i].x, outline[i].y, zf)); norms.Add(Vector3.back); }
        for (int i = 0; i < n; i++) { tris.Add(f0); tris.Add(f0 + 1 + (i + 1) % n); tris.Add(f0 + 1 + i); }

        // Back (facing +Z)
        int b0 = verts.Count;
        verts.Add(new Vector3(0f, 0f, zb)); norms.Add(Vector3.forward);
        for (int i = 0; i < n; i++) { verts.Add(new Vector3(outline[i].x, outline[i].y, zb)); norms.Add(Vector3.forward); }
        for (int i = 0; i < n; i++) { tris.Add(b0); tris.Add(b0 + 1 + i); tris.Add(b0 + 1 + (i + 1) % n); }

        // Rim
        for (int i = 0; i < n; i++)
        {
            Vector2 p = outline[i], q = outline[(i + 1) % n];
            Vector2 e = (q - p).normalized;
            Vector3 nrm = new Vector3(e.y, -e.x, 0f);
            int s = verts.Count;
            verts.Add(new Vector3(p.x, p.y, zf)); verts.Add(new Vector3(q.x, q.y, zf));
            verts.Add(new Vector3(q.x, q.y, zb)); verts.Add(new Vector3(p.x, p.y, zb));
            for (int k = 0; k < 4; k++) norms.Add(nrm);
            tris.Add(s); tris.Add(s + 1); tris.Add(s + 2);
            tris.Add(s); tris.Add(s + 2); tris.Add(s + 3);
        }

        var mesh = new Mesh { name = "RoundedSlab" };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    // ---------- Content ----------

    void Update()
    {
        if (Time.time < nextRefresh) return;
        nextRefresh = Time.time + 0.25f;
        Refresh();
    }

    void Refresh()
    {
        if (text == null) return;
        bool hints = SessionState.ShowHints;

        int total = 0, done = 0;
        var lines = new StringBuilder();
        foreach (var item in CargoItem.all)
        {
            if (item == null) continue;
            total++;
            bool loaded = item.onBed && !item.isHeld;
            item.GetStrapSummary(out int straps, out float daN);
            bool secured = loaded && (item.formFitFront || (straps > 0 && daN >= MinStrapDaN));
            bool complete = hints ? secured : loaded;
            if (complete) done++;

            string name = $"{item.name} <color=#9CA3AF><size=80%>{item.massKg:0} kg</size></color>";
            if (complete)
                lines.AppendLine($"<color=#4ADE80><b>[x]</b></color> <color=#6B7280><s>{item.name}</s></color>");
            else if (loaded && hints)
                lines.AppendLine($"<color=#FBBF24><b>[•]</b></color> {name} <color=#FBBF24><size=80%>secure it</size></color>");
            else
                lines.AppendLine($"<color=#6B7280><b>[  ]</b></color> {name}");
        }

        var sb = new StringBuilder();
        sb.AppendLine("<b><color=#60A5FA>LOADING ORDER</color></b>");
        sb.AppendLine(hints
            ? "<size=80%>Load every item onto the truck and secure it.</size>"
            : "<size=80%>Load every item onto the truck.</size>");
        sb.AppendLine($"<size=80%><color=#9CA3AF>Done: <color=#E5E7EB><b>{done} / {total}</b></color></color></size>");
        sb.AppendLine();
        sb.Append(lines);
        if (total > 0 && done == total)
            sb.AppendLine(hints
                ? "\n<color=#4ADE80><b>All cargo loaded and secured.</b></color>"
                : "\n<color=#4ADE80><b>All loaded. Press Check my load.</b></color>");

        string s = sb.ToString();
        if (s == lastText) return;
        lastText = s;
        text.text = s;
    }
}
