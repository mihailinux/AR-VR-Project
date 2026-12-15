using System.Collections;
using System.Text;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

/// <summary>
/// Task tablet (the "task card" from the requirements): lists the cargo that has to be loaded.
/// It floats beside the player like an open window. Grab it with either hand and let go anywhere:
/// it stays there, turned toward the player, and comes along when the player teleports or turns.
/// The reset button brings it back to its first place.
/// Above the list it shows the next step from <see cref="StepGuide"/>, when that is switched on.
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

    // Size of the screen in metres (about a large tablet)
    const float W = 0.34f, H = 0.27f;

    /// <summary>Height of the work platform.</summary>
    public const float FloorY = 0.10f;

    // First place, seen from the player: to the right of the view, so it covers neither table nor truck
    const float Ahead = 0.46f, Aside = 0.40f, BelowEyes = 0.28f;
    const float MoveSeconds = 0.3f;

    // Pose in the hand while held: just above and in front of the controller,
    // tilted so the screen faces the eyes when the hand is held in front of the chest.
    static readonly Vector3 HandOffset = new Vector3(0f, 0.07f, 0.12f);
    static readonly Vector3 HandEuler = new Vector3(45f, 0f, 0f);


    TextMeshPro text;       // the list
    TextMeshPro stepText;   // the next step, above it
    StepGuide guide;
    string lastStep;
    float nextRefresh;
    string lastText;

    XRGrabInteractable grab;
    Transform player;       // XR rig: moves when the player teleports or turns, not when they walk
    Coroutine moving;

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
        MakeGrabbable();
        guide = gameObject.AddComponent<StepGuide>();
        Refresh();
    }

    IEnumerator Start()
    {
        yield return new WaitForSeconds(0.3f);   // until the headset reports where the head is
        ComeToPlayer();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    // ---------- Floating and grabbing ----------

    /// <summary>Floats to its first place beside the player.</summary>
    public void ComeToPlayer()
    {
        var cam = Camera.main;
        if (cam == null || grab.isSelected) return;
        if (player == null)
        {
            var rig = FindAnyObjectByType<XROrigin>();
            if (rig != null) player = rig.transform;
        }
        transform.SetParent(player, true);

        Vector3 fwd = cam.transform.forward;
        fwd.y = 0f;
        fwd = fwd.sqrMagnitude > 0.001f ? fwd.normalized : Vector3.forward;
        MoveTo(cam.transform.position + fwd * Ahead + Vector3.Cross(Vector3.up, fwd) * Aside + Vector3.down * BelowEyes);
    }

    float hiddenSince = -1f;
    static readonly RaycastHit[] viewHits = new RaycastHit[16];

    // After a teleport the tablet can end up behind the trailer's front wall or inside a box.
    // When it stays hidden for a moment, it moves to the nearest place where it can be seen.
    void KeepInSight()
    {
        var cam = Camera.main;
        if (cam == null || player == null || grab.isSelected || moving != null) { hiddenSince = -1f; return; }
        Vector3 eye = cam.transform.position, off = transform.position - eye;
        if (InSight(eye, off)) { hiddenSince = -1f; return; }
        if (hiddenSince < 0f) { hiddenSince = Time.time; return; }
        if (Time.time - hiddenSince < 0.5f) return;
        hiddenSince = -1f;

        // The other side of the view, and both sides closer to the player
        Vector3 fwd = cam.transform.forward;
        fwd.y = 0f;
        Vector3 other = off - 2f * Vector3.Dot(off, Vector3.Cross(Vector3.up, fwd.normalized)) * Vector3.Cross(Vector3.up, fwd.normalized);
        foreach (Vector3 o in new[] { off * 0.75f, other, other * 0.75f, off * 0.55f, other * 0.55f })
            if (InSight(eye, o)) { MoveTo(eye + o); return; }
    }

    // Fixed things only (truck, loaded boxes, hall): hands and tools may pass in front of it
    bool InSight(Vector3 eye, Vector3 off)
    {
        Vector3 side = Vector3.Cross(Vector3.up, off).normalized * (W * 0.5f);
        for (int k = -1; k <= 1; k++)
        {
            Vector3 d = off + side * k;
            int n = Physics.RaycastNonAlloc(eye, d, viewHits, d.magnitude, ~0, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                var c = viewHits[i].collider;
                if (c.transform.IsChildOf(transform) || c.transform.IsChildOf(player)) continue;
                var box = c.GetComponentInParent<CargoItem>();
                if (box != null ? box.placedOnBed && !box.isHeld
                    : c.attachedRigidbody == null && (!c.isTrigger || c.name == "MiniFrontWall")) return false;
            }
        }
        return true;
    }

    // Glides to a place and turns its screen to the player's eyes
    void MoveTo(Vector3 worldPos)
    {
        if (moving != null) StopCoroutine(moving);
        moving = StartCoroutine(Glide(worldPos));
    }

    IEnumerator Glide(Vector3 worldPos)
    {
        var cam = Camera.main;
        Quaternion worldRot = transform.rotation;
        Vector3 look = cam != null ? worldPos - cam.transform.position : Vector3.zero;
        if (look.sqrMagnitude > 0.001f) worldRot = Quaternion.LookRotation(look);

        // In the rig's space, so a teleport during the glide doesn't leave it behind
        Transform p = transform.parent;
        Vector3 p0 = transform.localPosition, p1 = p != null ? p.InverseTransformPoint(worldPos) : worldPos;
        Quaternion r0 = transform.localRotation, r1 = p != null ? Quaternion.Inverse(p.rotation) * worldRot : worldRot;
        for (float t = 0f; t < MoveSeconds; t += Time.deltaTime)
        {
            float u = Mathf.SmoothStep(0f, 1f, t / MoveSeconds);
            transform.localPosition = Vector3.Lerp(p0, p1, u);
            transform.localRotation = Quaternion.Slerp(r0, r1, u);
            yield return null;
        }
        transform.localPosition = p1;
        transform.localRotation = r1;
        moving = null;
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
            if (moving != null) { StopCoroutine(moving); moving = null; }
        });
        grab.selectExited.AddListener(_ =>
        {
            if (!grab.isSelected && isActiveAndEnabled) StartCoroutine(StayHere());
        });
    }

    // Let go: stays where it is, only turns to the player. The grab puts the old parent back first.
    IEnumerator StayHere()
    {
        yield return null;
        if (grab.isSelected) yield break;
        if (player != null && transform.parent != player) transform.SetParent(player, true);
        MoveTo(transform.position);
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

        float z = -depth * 0.5f - 0.0012f;
        text = MakeText("TabletText", z, 0.19f);
        stepText = MakeText("TabletStep", z, 0.23f);
    }

    TextMeshPro MakeText(string name, float z, float maxSize)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.localPosition = new Vector3(0f, 0f, z);
        var t = go.AddComponent<TextMeshPro>();
        t.alignment = TextAlignmentOptions.TopLeft;
        t.enableAutoSizing = true;
        t.fontSizeMin = 0.08f;
        t.fontSizeMax = maxSize;
        t.color = new Color(0.9f, 0.92f, 0.95f);
        t.textWrappingMode = TextWrappingModes.Normal;
        return t;
    }

    // The step gets the top part of the screen, the list the rest
    void Layout(bool withStep)
    {
        const float stepH = 0.105f, pad = 0.007f;
        float listH = H - 2f * pad - (withStep ? stepH + pad : 0f);
        stepText.gameObject.SetActive(withStep);
        Place(stepText, H * 0.5f - pad, stepH);
        Place(text, -H * 0.5f + pad + listH, listH);
    }

    static void Place(TextMeshPro t, float top, float height)
    {
        t.rectTransform.sizeDelta = new Vector2(W - 0.02f, height);
        Vector3 p = t.transform.localPosition;
        t.transform.localPosition = new Vector3(0f, top - height * 0.5f, p.z);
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
        KeepInSight();
    }

    void Refresh()
    {
        if (text == null) return;

        string next = guide != null ? guide.StepText : null;
        if (next != lastStep || lastText == null)
        {
            lastStep = next;
            bool show = !string.IsNullOrEmpty(next);
            Layout(show);
            if (show) stepText.text = $"<size=75%><b><color=#60A5FA>{Texts.Get("guide.next")}</color></b></size>\n{next}";
        }

        bool hints = SessionState.ShowHints;

        int total = 0, done = 0;
        var lines = new StringBuilder();
        foreach (var item in CargoItem.all)
        {
            if (item == null) continue;
            total++;
            bool loaded = item.onBed && !item.isHeld;
            item.GetStrapSummary(out int straps, out float daN);
            bool secured = loaded && (item.formFitFront || (straps > 0 && daN >= GameConfig.Current.strap.minForceDaN));
            bool complete = hints ? secured : loaded;
            if (complete) done++;

            string name = $"{item.DisplayName} <color=#9CA3AF><size=80%>{item.massKg:0} kg</size></color>";
            if (complete)
                lines.AppendLine($"<color=#4ADE80><b>[x]</b></color> <color=#6B7280><s>{item.DisplayName}</s></color>");
            else if (loaded && hints)
                lines.AppendLine($"<color=#FBBF24><b>[•]</b></color> {name} <color=#FBBF24><size=80%>{Texts.Get("tablet.secure")}</size></color>");
            else
                lines.AppendLine($"<color=#6B7280><b>[  ]</b></color> {name}");
        }

        var sb = new StringBuilder();
        sb.AppendLine($"<b><color=#60A5FA>{Texts.Get("tablet.title")}</color></b>  <color=#E5E7EB><b>{done} / {total}</b></color>");
        sb.AppendLine("<size=40%> </size>");
        sb.Append(lines);
        if (total > 0 && done == total)
            sb.AppendLine(hints
                ? $"\n<color=#4ADE80><b>{Texts.Get("tablet.done")}</b></color>"
                : $"\n<color=#4ADE80><b>{Texts.Get("tablet.done.test")}</b></color>");

        string s = sb.ToString();
        if (s == lastText) return;
        lastText = s;
        text.text = s;
    }
}
