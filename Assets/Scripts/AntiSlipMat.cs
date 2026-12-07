using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Filtering;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Rubber anti-slip mat strip. Grab one from the supply table and lay it on the mini bed:
/// it snaps flat (0/90 degrees to the bed) and is tagged "AntiSlipMat", which CargoItem
/// already detects (onMat / matCoverage). Mats must go down BEFORE the cargo: you can't
/// drop one under a box, and a mat with cargo on it can't be picked up.
/// Built entirely in code, so no prefab is needed (see <see cref="Create"/>).
/// </summary>
public class AntiSlipMat : MonoBehaviour
{
    // Real strip: 0.25 m x 1.0 m x 8 mm  ->  1:3 mini scale
    // (1.0 m so it shows a little either side of a standard 0.8 m wide load)
    public static Vector3 MiniSize = new Vector3(0.0833f, 0.003f, 0.3333f);
    public static readonly Color RubberColor = new Color(0.36f, 0.36f, 0.38f);   // tints the granulate texture
    // One texture tile per ~3 cm of mat at mini scale
    static Vector2 RubberTiling => new Vector2(MiniSize.x / 0.03f, MiniSize.z / 0.03f);
    public static readonly List<AntiSlipMat> all = new List<AntiSlipMat>();


    [HideInInspector] public StrapSpawner spawner;

    public bool IsOnBed { get; private set; }

    XRGrabInteractable grab;
    Rigidbody rb;
    Vector3 baseScale;
    bool notifiedSpawner;
    XRSelectFilterDelegate coveredFilter;

    Transform preview;
    Renderer previewRend;
    GameObject twin;
    MaterialPropertyBlock mpb;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    // ---------- Construction ----------

    public static AntiSlipMat Create(Vector3 pos, Quaternion rot, Transform parent, StrapSpawner spawner)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = "AntiSlipMat";
        go.tag = "AntiSlipMat";
        int matLayer = LayerMask.NameToLayer("Mat");
        if (matLayer >= 0) go.layer = matLayer;

        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(pos, rot);
        go.transform.localScale = MiniSize;

        var r = go.GetComponent<Renderer>();
        SetColor(r, RubberColor);
        SurfaceTextures.Apply(r, SurfaceTextures.Rubber(), RubberTiling, new MaterialPropertyBlock());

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

    static void SetColor(Renderer r, Color c)
    {
        var block = new MaterialPropertyBlock();
        r.GetPropertyBlock(block);
        block.SetColor(BaseColorId, c);
        block.SetColor(ColorId, c);
        r.SetPropertyBlock(block);
    }

    // ---------- Lifecycle ----------

    void Awake()
    {
        grab = GetComponent<XRGrabInteractable>();
        rb = GetComponent<Rigidbody>();
        baseScale = transform.localScale;
        mpb = new MaterialPropertyBlock();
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
        if (IsOnBed) CargoItem.MarkLayoutChanged();
        IsOnBed = false;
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

        if (ComputeSnap(out Vector3 pos, out Quaternion rot, out bool valid) && valid)
        {
            rb.isKinematic = true;
            transform.SetPositionAndRotation(pos, rot);
            transform.SetParent(BedFrame.Mini.transform, true);
            IsOnBed = true;
            UpdateTwin();
            Sfx.Play(Sfx.Kind.MatSlap, pos, 0.9f, Random.Range(0.92f, 1.08f));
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

        bool overBed = ComputeSnap(out Vector3 pos, out Quaternion rot, out bool valid);
        if (overBed && preview == null)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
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
        if (Mathf.Abs(local.x) > bf.HalfWidth + 0.05f || Mathf.Abs(local.z) > bf.HalfLength + 0.05f
            || local.y < -0.05f || local.y > 0.45f)
            return false;

        // Long side along the bed or across it, whichever is closer to how it's held
        Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, bed.up);
        if (fwd.sqrMagnitude < 0.01f) fwd = Vector3.ProjectOnPlane(transform.up, bed.up);
        bool across = Mathf.Abs(Vector3.Dot(fwd.normalized, bed.right)) > 0.7071f;

        float ex = (across ? MiniSize.z : MiniSize.x) * 0.5f;
        float ez = (across ? MiniSize.x : MiniSize.z) * 0.5f;
        // Snap to a grid so mats land in tidy, predictable spots: half the lashing-point
        // spacing (about 19 cm at full size), lined up with the lashing rows along the bed
        // and centred across it.
        float step = Mathf.Max(0.02f, bf.lashingSpacing * 0.5f);
        float z0 = bf.LashingZ.Count > 0 ? bf.LashingZ[0] : 0f;
        float cx = SnapInside(local.x, 0f, step, bf.HalfWidth - ex);
        float cz = SnapInside(local.z, z0, step, bf.HalfLength - ez);

        rot = bed.rotation * Quaternion.Euler(0f, across ? 90f : 0f, 0f);
        pos = bed.TransformPoint(new Vector3(cx, bf.FloorTopY + MiniSize.y * 0.5f, cz));
        valid = !OverlapsCargo(bed, cx, cz, ex, ez) && !OverlapsMat(bed, cx, cz, ex, ez);
        return true;
    }

    /// <summary>Nearest grid position (origin + k * step) that stays within +-limit.</summary>
    static float SnapInside(float v, float origin, float step, float limit)
    {
        float snapped = origin + Mathf.Round((v - origin) / step) * step;
        while (snapped > limit + 1e-4f) snapped -= step;
        while (snapped < -limit - 1e-4f) snapped += step;
        return Mathf.Clamp(snapped, -limit, limit);   // if the grid has no point inside, fall back to the edge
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
            twin = GameObject.CreatePrimitive(PrimitiveType.Cube);
            twin.name = "AntiSlipMat_Twin";
            Destroy(twin.GetComponent<Collider>());
            twin.transform.SetParent(TruckFrame.Instance.transform, false);
            SetColor(twin.GetComponent<Renderer>(), RubberColor);
            SurfaceTextures.Apply(twin.GetComponent<Renderer>(), SurfaceTextures.Rubber(), RubberTiling, new MaterialPropertyBlock());
        }
        twin.SetActive(true);
        twin.transform.localPosition = bed.InverseTransformPoint(transform.position) * ratio;
        twin.transform.localRotation = Quaternion.Inverse(bed.rotation) * transform.rotation;
        twin.transform.localScale = MiniSize * ratio;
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
