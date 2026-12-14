using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Roll of anti-slip mat. Grab one from the supply table and let go over the mini bed: it unrolls
/// into a strip across the full width, so the player only chooses where along the bed it goes.
/// CargoItem reads <see cref="CoverageUnder"/> to see how much of a box stands on mats.
/// Mats must go down BEFORE the cargo: a strip can't go under a box, and a strip with cargo on it
/// can't be picked up. Picking up a free strip rolls it up again.
/// Built entirely in code, so no prefab is needed (see <see cref="Create"/>).
/// </summary>
public class AntiSlipMat : MonoBehaviour
{
    // Real strip: 0.25 m wide, 8 mm thick, across the bed between the side rails (1:3 mini scale).
    // X = width, Y = thickness, Z = length
    public static Vector3 MiniSize => new Vector3(0.25f / 3f, 0.003f,
        2f * ((BedFrame.Mini != null ? BedFrame.Mini.HalfWidth : 0.4f) - RailGap));
    const float RailGap = 0.02f;             // keeps the lashing rings free
    public const float RollRadius = 0.026f;  // 2.3 m of 8 mm mat, wound up
    const float UnrollSeconds = 0.45f;
    public static readonly List<AntiSlipMat> all = new List<AntiSlipMat>();


    [HideInInspector] public StrapSpawner spawner;

    public bool IsOnBed { get; private set; }

    XRGrabInteractable grab;
    Rigidbody rb;
    BoxCollider col;
    Transform flat, roll;   // the laid-out strip and the wound-up roll
    Vector3 baseScale;
    bool notifiedSpawner;
    XRSelectFilterDelegate coveredFilter;

    bool overBed, spotFree;   // while carried
    Transform preview;
    Renderer previewRend;
    GameObject twin;
    MaterialPropertyBlock mpb;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    // ---------- Construction ----------

    public static AntiSlipMat Create(Vector3 pos, Quaternion rot, Transform parent, StrapSpawner spawner)
    {
        var go = new GameObject("AntiSlipMat") { tag = "AntiSlipMat" };
        int matLayer = LayerMask.NameToLayer("Mat");
        if (matLayer >= 0) go.layer = matLayer;

        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(pos, rot);
        go.AddComponent<BoxCollider>();
        BuildStrip(go.transform);
        BuildRoll(go.transform);

        var body = go.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = true;
        body.mass = 0.3f;

        var g = go.AddComponent<XRGrabInteractable>();
        g.useDynamicAttach = true;
        g.throwOnDetach = false;

        var mat = go.AddComponent<AntiSlipMat>();
        mat.spawner = spawner;
        return mat;
    }

    static Transform BuildStrip(Transform parent)
    {
        var t = Part("Strip", PrimitiveType.Cube, parent);
        SurfaceTextures.Apply(t.GetComponent<Renderer>(), SurfaceTextures.Mat(), new Vector2(1f, MiniSize.z / MiniSize.x), new MaterialPropertyBlock());
        return t;
    }

    static Material rollEndMat;

    // Lies on its side: the axis runs along the strip's width
    static void BuildRoll(Transform parent)
    {
        var root = new GameObject("Roll").transform;
        root.SetParent(parent, false);

        var side = Part("Side", PrimitiveType.Cylinder, root);
        side.localRotation = Quaternion.Euler(0f, 0f, 90f);
        side.localScale = new Vector3(RollRadius * 2f, MiniSize.x * 0.5f, RollRadius * 2f);
        SurfaceTextures.Apply(side.GetComponent<Renderer>(), SurfaceTextures.Mat(false), new Vector2(2f, 1f), new MaterialPropertyBlock());

        if (rollEndMat == null)
        {
            rollEndMat = new Material(RuntimeMaterials.LitShader) { name = "MatRollEnd" };
            rollEndMat.SetTexture(SurfaceTextures.BaseMapId, SurfaceTextures.RollEnd(new Color(0.3f, 0.32f, 0.36f)));
            rollEndMat.SetColor(BaseColorId, Color.white);
        }
        for (int i = -1; i <= 1; i += 2)
        {
            var end = Part("End", PrimitiveType.Cylinder, root);
            end.localPosition = new Vector3(i * MiniSize.x * 0.498f, 0f, 0f);
            end.localRotation = side.localRotation;
            end.localScale = new Vector3(RollRadius * 2.002f, 0.0004f, RollRadius * 2.002f);
            end.GetComponent<Renderer>().sharedMaterial = rollEndMat;
        }
    }

    static Transform Part(string name, PrimitiveType type, Transform parent)
    {
        var go = RuntimeMaterials.Primitive(type);
        go.name = name;
        DestroyImmediate(go.GetComponent<Collider>());   // never seen by the grab interactable
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    /// <summary>0 = wound up, 1 = fully laid out. In between the roll runs from the near rail to the far one.</summary>
    void SetUnrolled(float t)
    {
        Vector3 size = MiniSize;
        bool laid = t > 0f;
        flat.gameObject.SetActive(laid);
        roll.gameObject.SetActive(t < 1f);
        PoseStrip(flat, t);
        roll.localScale = new Vector3(1f, Mathf.Sqrt(1f - t * 0.95f), Mathf.Sqrt(1f - t * 0.95f));
        roll.localPosition = laid ? new Vector3(0f, RollRadius * roll.localScale.y, size.z * (0.5f - t)) : Vector3.zero;
        col.size = laid ? size : new Vector3(size.x, RollRadius * 2f, RollRadius * 2f);
        if (twin != null) PoseStrip(twin.transform.GetChild(0), t);
    }

    static void PoseStrip(Transform strip, float t)
    {
        Vector3 size = MiniSize;
        strip.localScale = new Vector3(size.x, size.y, size.z * Mathf.Max(t, 0.001f));
        strip.localPosition = new Vector3(0f, 0f, size.z * 0.5f * (1f - t));
    }

    IEnumerator Unroll()
    {
        for (float t = 0.02f; t < 1f; t += Time.deltaTime / UnrollSeconds)
        {
            SetUnrolled(t);
            yield return null;
        }
        SetUnrolled(1f);
        Sfx.Play(Sfx.Kind.MatSlap, transform.position, 0.9f, Random.Range(0.92f, 1.08f));
    }

    // ---------- Tooltip ----------

    Vector3 TooltipAnchor()
    {
        // A laid strip: above its end on the player's side, where no box hides the panel
        Vector3 p = transform.position;
        if (IsOnBed) p += transform.forward * (MiniSize.z * 0.5f);
        return p + Vector3.up * 0.13f;
    }

    string TooltipText()
    {
        var f = GameConfig.Current.friction;
        float ratio = 3f;
        string facts = Texts.Get("mat.facts", MiniSize.z * ratio, MiniSize.x * ratio) + "\n" + Texts.Get("mat.friction", f.withMat, f.withoutMat);
        string status = null, color = "#FDE68A";
        if (grab.isSelected && overBed)
        {
            status = Texts.Get(spotFree ? "mat.release" : "mat.blocked");
            color = spotFree ? "#4ADE80" : "#F87171";
        }
        else if (IsOnBed) status = Texts.Get(IsCovered() ? "mat.covered" : "mat.placed");
        else status = grab.isSelected ? Texts.Get("mat.carry") : ItemTooltip.TakeLine("mat.how");
        return ItemTooltip.Format(Texts.Get("mat.name"), facts, status, color);
    }

    // ---------- Lifecycle ----------

    void Awake()
    {
        grab = GetComponent<XRGrabInteractable>();
        rb = GetComponent<Rigidbody>();
        col = GetComponent<BoxCollider>();
        flat = transform.Find("Strip");
        roll = transform.Find("Roll");
        baseScale = transform.localScale;
        mpb = new MaterialPropertyBlock();
        SetUnrolled(0f);
        ItemTooltip.Add(gameObject, () => grab.isHovered || grab.isSelected, TooltipAnchor, TooltipText);
    }

    void OnEnable()
    {
        all.Add(this);
        coveredFilter ??= new XRSelectFilterDelegate((_, __) => !IsCovered());
        grab.selectFilters.Add(coveredFilter);
        grab.selectEntered.AddListener(OnGrabbed);
        grab.selectExited.AddListener(OnReleased);
    }

    void OnDisable()
    {
        all.Remove(this);
        if (coveredFilter != null) grab.selectFilters.Remove(coveredFilter);
        grab.selectEntered.RemoveListener(OnGrabbed);
        grab.selectExited.RemoveListener(OnReleased);
    }

    void OnDestroy()
    {
        if (preview != null) Destroy(preview.gameObject);
        if (twin != null) Destroy(twin);
        if (IsOnBed) CargoItem.MarkLayoutChanged();
    }

    void OnGrabbed(SelectEnterEventArgs args)
    {
        StopAllCoroutines();
        transform.localScale = baseScale;
        if (IsOnBed)
        {
            CargoItem.MarkLayoutChanged();
            // The strip rolls up into the hand, wherever along its length it was grabbed
            var attach = grab.GetAttachTransform(args.interactorObject);
            if (attach != null && attach != transform) attach.localPosition = Vector3.zero;
        }
        IsOnBed = false;
        SetUnrolled(0f);
        if (twin != null) twin.SetActive(false);

        if (!notifiedSpawner && spawner != null)
        {
            notifiedSpawner = true;
            spawner.NotifyMatTaken(this);
        }
    }

    void OnReleased(SelectExitEventArgs args)
    {
        if (preview != null) preview.gameObject.SetActive(false);
        if (!gameObject.activeInHierarchy) return;   // removed while held (reset button)

        if (ComputeSnap(out Vector3 pos, out Quaternion rot, out bool valid) && valid)
        {
            rb.isKinematic = true;
            transform.SetPositionAndRotation(pos, rot);
            transform.SetParent(BedFrame.Mini.transform, true);
            IsOnBed = true;
            UpdateTwin();
            StartCoroutine(Unroll());
            CargoItem.MarkLayoutChanged();
            if (args.interactorObject is XRBaseInputInteractor input) input.SendHapticImpulse(0.35f, 0.05f);
        }
        else
        {
            transform.SetParent(spawner != null ? spawner.transform : null, true);
            rb.isKinematic = false;
            rb.useGravity = true;
            StartCoroutine(DespawnWhenIdle());
        }
    }

    void LateUpdate()
    {
        if (!grab.isSelected) return;

        overBed = ComputeSnap(out Vector3 pos, out Quaternion rot, out bool valid);
        spotFree = valid;
        if (overBed && preview == null)
        {
            var go = RuntimeMaterials.Primitive(PrimitiveType.Cube);
            go.name = "AntiSlipMat_Preview";
            Destroy(go.GetComponent<Collider>());
            go.transform.localScale = MiniSize + new Vector3(0.002f, 0.001f, 0.002f);
            preview = go.transform;
            previewRend = go.GetComponent<Renderer>();
            previewRend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        if (preview != null)
        {
            if (preview.gameObject.activeSelf != overBed) preview.gameObject.SetActive(overBed);
            if (overBed)
            {
                preview.SetPositionAndRotation(pos, rot);
                previewRend.GetPropertyBlock(mpb);
                Color c = valid ? new Color(0.25f, 0.85f, 0.35f) : new Color(0.95f, 0.25f, 0.2f);
                mpb.SetColor(BaseColorId, c);
                mpb.SetColor(ColorId, c);
                previewRend.SetPropertyBlock(mpb);
            }
        }
    }

    // ---------- Placement ----------

    /// <summary>
    /// Where the mat would land on the bed. Returns false when not over the bed;
    /// <paramref name="valid"/> is false when that spot is under cargo or overlaps another mat.
    /// </summary>
    bool ComputeSnap(out Vector3 pos, out Quaternion rot, out bool valid)
    {
        pos = transform.position;
        rot = transform.rotation;
        valid = false;

        var bf = BedFrame.Mini;
        if (bf == null) return false;
        Transform bed = bf.transform;

        Vector3 local = bed.InverseTransformPoint(transform.position);
        if (Mathf.Abs(local.x) > bf.HalfWidth + 0.15f || Mathf.Abs(local.z) > bf.HalfLength + 0.05f
            || local.y < -0.05f || local.y > 0.45f)
            return false;

        // Always straight across the bed; the strip's +Z end is at the player's rail (bed +X)
        float ex = MiniSize.z * 0.5f, ez = MiniSize.x * 0.5f;
        // Same grid as the boxes, in double steps (10 cm at full size) so mats are easy to line up
        const float step = BedFrame.GridStep * 2f;
        float cz = KeepInside(bf.SnapToGrid(0f, local.z, ex, ez, step).y, step, bf.HalfLength - ez);

        rot = bed.rotation * Quaternion.Euler(0f, 90f, 0f);
        pos = bed.TransformPoint(new Vector3(0f, bf.FloorTopY + MiniSize.y * 0.5f, cz));
        valid = !OverlapsCargo(bed, 0f, cz, ex, ez) && !OverlapsMat(bed, 0f, cz, ex, ez);
        return true;
    }

    /// <summary>Steps a grid position back until it lies within +-limit.</summary>
    static float KeepInside(float v, float step, float limit)
    {
        while (v > limit + 1e-4f) v -= step;
        while (v < -limit - 1e-4f) v += step;
        return Mathf.Clamp(v, -limit, limit);
    }

    static bool RectsOverlap(float ax, float az, float aex, float aez, float bx, float bz, float bex, float bez)
        => Mathf.Abs(ax - bx) < aex + bex - 0.001f && Mathf.Abs(az - bz) < aez + bez - 0.001f;

    static void Footprint(Transform t, Transform bed, Vector3 halfSize, out float x, out float z, out float ex, out float ez)
    {
        Vector3 l = bed.InverseTransformPoint(t.position);
        bool aligned = Mathf.Abs(Vector3.Dot(t.right, bed.right)) > 0.7071f;
        x = l.x; z = l.z;
        ex = aligned ? halfSize.x : halfSize.z;
        ez = aligned ? halfSize.z : halfSize.x;
    }

    static bool OverlapsCargo(Transform bed, float cx, float cz, float ex, float ez)
    {
        foreach (var c in CargoItem.all)
        {
            if (c == null || c.isHeld || !c.placedOnBed) continue;
            Footprint(c.transform, bed, c.transform.lossyScale * 0.5f, out float x, out float z, out float bx, out float bz);
            if (RectsOverlap(cx, cz, ex, ez, x, z, bx, bz)) return true;
        }
        return false;
    }

    bool OverlapsMat(Transform bed, float cx, float cz, float ex, float ez)
    {
        foreach (var m in all)
        {
            if (m == null || m == this || !m.IsOnBed) continue;
            Footprint(m.transform, bed, MiniSize * 0.5f, out float x, out float z, out float bx, out float bz);
            if (RectsOverlap(cx, cz, ex, ez, x, z, bx, bz)) return true;
        }
        return false;
    }

    /// <summary>True when a placed mat lies under the given bed-local footprint.</summary>
    public static bool AnyUnder(Transform bed, float cx, float cz, float ex, float ez)
    {
        foreach (var m in all)
        {
            if (m == null || !m.IsOnBed) continue;
            Footprint(m.transform, bed, MiniSize * 0.5f, out float x, out float z, out float bx, out float bz);
            if (RectsOverlap(cx, cz, ex, ez, x, z, bx, bz)) return true;
        }
        return false;
    }

    /// <summary>Share (0 to 1) of a box's footprint that stands on mats. Mats never overlap each other.</summary>
    public static float CoverageUnder(Transform boxOnFloor)
    {
        if (BedFrame.Mini == null) return 0f;
        Transform bed = BedFrame.Mini.transform;
        Footprint(boxOnFloor, bed, boxOnFloor.lossyScale * 0.5f, out float cx, out float cz, out float ex, out float ez);
        float area = 0f;
        foreach (var m in all)
        {
            if (m == null || !m.IsOnBed) continue;
            Footprint(m.transform, bed, MiniSize * 0.5f, out float x, out float z, out float bx, out float bz);
            float w = Mathf.Min(cx + ex, x + bx) - Mathf.Max(cx - ex, x - bx);
            float l = Mathf.Min(cz + ez, z + bz) - Mathf.Max(cz - ez, z - bz);
            if (w > 0f && l > 0f) area += w * l;
        }
        return Mathf.Clamp01(area / (4f * ex * ez));
    }

    /// <summary>True while any placed cargo stands on this mat.</summary>
    public bool IsCovered()
    {
        if (!IsOnBed || BedFrame.Mini == null) return false;
        Transform bed = BedFrame.Mini.transform;
        Footprint(transform, bed, MiniSize * 0.5f, out float x, out float z, out float ex, out float ez);
        return OverlapsCargo(bed, x, z, ex, ez);
    }

    // ---------- Twin on the full-size truck ----------

    void UpdateTwin()
    {
        if (TruckFrame.Instance == null || BedFrame.Mini == null) return;
        float ratio = TruckFrame.Instance.HalfWidth / BedFrame.Mini.HalfWidth;
        Transform bed = BedFrame.Mini.transform;

        if (twin == null)
        {
            twin = new GameObject("AntiSlipMat_Twin");
            twin.transform.SetParent(TruckFrame.Instance.transform, false);
            twin.transform.localScale = Vector3.one * ratio;
            BuildStrip(twin.transform);
        }
        twin.SetActive(true);
        twin.transform.localPosition = bed.InverseTransformPoint(transform.position) * ratio;
        twin.transform.localRotation = Quaternion.Inverse(bed.rotation) * transform.rotation;
    }

    // ---------- Drop / despawn ----------

    IEnumerator DespawnWhenIdle()
    {
        float idle = 0f;
        float bedY = BedFrame.Mini != null ? BedFrame.Mini.transform.position.y : 0f;
        while (idle < 2.5f)
        {
            yield return null;
            if (grab.isSelected) yield break;
            if (transform.position.y < bedY - 1.5f) break;
            idle = rb.linearVelocity.sqrMagnitude < 0.0004f ? idle + Time.deltaTime : 0f;
        }
        for (float t = 0f; t < 0.25f; t += Time.deltaTime)
        {
            if (grab.isSelected) { transform.localScale = baseScale; yield break; }
            transform.localScale = baseScale * (1f - t / 0.25f);
            yield return null;
        }
        Destroy(gameObject);
    }
}
