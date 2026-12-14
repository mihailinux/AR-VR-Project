using System.Collections;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// L-shaped corner protector. Grab one from the supply table and release it near a
/// cargo edge a strap bends over: it snaps onto that edge. Built entirely in code,
/// so no prefab is needed (see <see cref="Create"/>).
/// </summary>
public class EdgeProtector : MonoBehaviour
{
    public static readonly Color ProtectorColor = new Color(0.98f, 0.78f, 0.12f);
    public static int HeldCount;

    public const float Length = 0.05f;    // along the edge (wider than the 35 mm belt)
    public const float Flap = 0.025f;     // each leg of the L
    public const float Thick = 0.003f;
    public const float SnapRadius = 0.07f;
    public const float AimReach = 0.6f;     // aim at an edge from up to this far away...
    public const float AimTolerance = 0.03f; // ...as long as the controller ray passes this close to it

    [HideInInspector] public StrapSpawner spawner;

    public MiniStrapRoll AttachedStrap { get; private set; }

    XRGrabInteractable grab;
    Rigidbody rb;
    bool notifiedSpawner;
    bool held, targetFound;
    Vector3 baseScale;
    Transform preview;

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    // ---------- Construction ----------

    public static EdgeProtector Create(Vector3 pos, Quaternion rot, Transform parent, StrapSpawner spawner)
    {
        var go = new GameObject("EdgeProtector");
        go.transform.SetParent(parent, false);
        go.transform.SetPositionAndRotation(pos, rot);

        BuildShape(go.transform, ProtectorColor, true);

        // One generous collider so it is easy to grab
        var col = go.AddComponent<BoxCollider>();
        col.center = new Vector3(0f, -Flap * 0.35f, Flap * 0.35f);
        col.size = new Vector3(Length * 1.2f, Flap * 1.4f, Flap * 1.4f);

        var body = go.AddComponent<Rigidbody>();
        body.isKinematic = true;
        body.useGravity = true;
        body.mass = 0.2f;

        var g = go.AddComponent<XRGrabInteractable>();
        g.useDynamicAttach = true;
        g.throwOnDetach = false;

        var ep = go.AddComponent<EdgeProtector>();
        ep.spawner = spawner;
        return ep;
    }

    /// <summary>
    /// Builds the L shape under <paramref name="parent"/>. Origin = the cargo corner,
    /// local +Z points into the cargo top, local -Y runs down the cargo side.
    /// With a <paramref name="material"/> that one is used as it is and the colour is ignored.
    /// </summary>
    public static void BuildShape(Transform parent, Color color, bool castShadows, float scale = 1f, Material material = null)
    {
        var mpb = new MaterialPropertyBlock();
        mpb.SetColor(BaseColorId, color);
        mpb.SetColor(ColorId, color);

        Part(parent, "Top", new Vector3(0f, Thick * 0.5f, Flap * 0.5f) * scale,
             new Vector3(Length, Thick, Flap + Thick) * scale, mpb, castShadows, material);
        Part(parent, "Side", new Vector3(0f, -Flap * 0.5f, -Thick * 0.5f) * scale,
             new Vector3(Length, Flap + Thick, Thick) * scale, mpb, castShadows, material);
    }

    static void Part(Transform parent, string name, Vector3 pos, Vector3 size, MaterialPropertyBlock mpb, bool shadows, Material material)
    {
        var go = RuntimeMaterials.Primitive(PrimitiveType.Cube);
        go.name = name;
        // Immediate: the grab interactable added next collects child colliders in its Awake
        DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = size;
        var r = go.GetComponent<Renderer>();
        if (material != null) r.sharedMaterial = material;
        else r.SetPropertyBlock(mpb);
        if (!shadows) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    // ---------- Lifecycle ----------

    void Awake()
    {
        grab = GetComponent<XRGrabInteractable>();
        rb = GetComponent<Rigidbody>();
        baseScale = transform.localScale;
        ItemTooltip.Add(gameObject, () => grab.isHovered || grab.isSelected,
            () => transform.position + Vector3.up * 0.13f, TooltipText);
    }

    string TooltipText()
    {
        string status = held ? Texts.Get(targetFound ? "edge.release" : "edge.carry")
                      : AttachedStrap != null ? Texts.Get("edge.placed")
                      : ItemTooltip.TakeLine("edge.how");
        return ItemTooltip.Format(Texts.Get("edge.name"), Texts.Get("edge.facts"), status, held && targetFound ? "#4ADE80" : "#FDE68A");
    }

    void OnEnable()
    {
        grab.selectEntered.AddListener(OnGrabbed);
        grab.selectExited.AddListener(OnReleased);
    }

    void OnDisable()
    {
        grab.selectEntered.RemoveListener(OnGrabbed);
        grab.selectExited.RemoveListener(OnReleased);
        if (held) { held = false; HeldCount = Mathf.Max(0, HeldCount - 1); }
    }

    void OnDestroy()
    {
        if (AttachedStrap != null) AttachedStrap.DetachProtector(this);
        if (preview != null) Destroy(preview.gameObject);
    }

    void OnGrabbed(SelectEnterEventArgs args)
    {
        StopAllCoroutines();
        transform.localScale = baseScale;
        if (!held) { held = true; HeldCount++; }

        if (AttachedStrap != null)
        {
            AttachedStrap.DetachProtector(this);
            AttachedStrap = null;
        }

        if (!notifiedSpawner && spawner != null)
        {
            notifiedSpawner = true;
            spawner.NotifyProtectorTaken(this);
        }
    }

    void OnReleased(SelectExitEventArgs args)
    {
        if (held) { held = false; HeldCount = Mathf.Max(0, HeldCount - 1); }
        if (preview != null) preview.gameObject.SetActive(false);
        if (!gameObject.activeInHierarchy) return;   // removed while held (reset button)

        if (FindTarget(args.interactorObject, out var strap, out int edge))
        {
            strap.AttachProtector(edge, this);
            SnapTo(strap, edge);
            Sfx.Play(Sfx.Kind.Snap, transform.position);
            if (args.interactorObject is XRBaseInputInteractor input) input.SendHapticImpulse(0.4f, 0.05f);
        }
        else
        {
            DetachAndDrop();
        }
    }

    void LateUpdate()
    {
        if (!held) return;

        bool found = FindTarget(grab.firstInteractorSelecting, out var strap, out int edge);
        targetFound = found;
        if (found)
        {
            if (preview == null)
            {
                preview = new GameObject("EdgeProtector_Preview").transform;
                BuildShape(preview, new Color(0.3f, 0.95f, 0.4f), false, 1.04f);
            }
            strap.GetEdgePose(edge, out Vector3 p, out Quaternion r);
            preview.SetPositionAndRotation(p, r);
        }
        if (preview != null && preview.gameObject.activeSelf != found) preview.gameObject.SetActive(found);
    }

    /// <summary>
    /// Edge the protector would go onto: either one right next to it, or the one the
    /// holding controller is pointing at (easier with the simulator and at arm's length).
    /// </summary>
    bool FindTarget(IXRSelectInteractor hand, out MiniStrapRoll strap, out int edge)
    {
        if (MiniStrapRoll.FindFreeEdgeNear(transform.position, SnapRadius, this, out strap, out edge))
            return true;
        if (hand == null) return false;
        Transform t = hand.transform;
        return MiniStrapRoll.FindFreeEdgeAlongRay(t.position, t.forward, AimReach, AimTolerance, this, out strap, out edge);
    }

    // ---------- Attach / drop ----------

    public void SnapTo(MiniStrapRoll strap, int edgeIndex)
    {
        AttachedStrap = strap;
        strap.GetEdgePose(edgeIndex, out Vector3 p, out Quaternion r);
        rb.isKinematic = true;
        transform.SetPositionAndRotation(p, r);
        if (BedFrame.Mini != null) transform.SetParent(BedFrame.Mini.transform, true);
    }

    public void DetachAndDrop()
    {
        if (AttachedStrap != null) AttachedStrap.DetachProtector(this);
        AttachedStrap = null;
        transform.SetParent(spawner != null ? spawner.transform : null, true);
        rb.isKinematic = false;
        rb.useGravity = true;
        StopAllCoroutines();
        if (gameObject.activeInHierarchy) StartCoroutine(DespawnWhenIdle());
    }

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
