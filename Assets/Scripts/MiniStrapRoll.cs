using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using TMPro;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

[RequireComponent(typeof(Rigidbody), typeof(XRGrabInteractable))]
public class MiniStrapRoll : MonoBehaviour
{
    [HideInInspector] public StrapSpawner spawner;

    [Header("Materials")]
    public Material strapMaterial;
    public Material previewMaterial;

    [Header("Strap Dimensions (Mini Scale)")]
    public float miniBeltWidth = 0.035f;
    public float beltThickness = 0.0015f;
    public float hoverOffset = 0.004f;      // gap between belt and cargo top
    public float sideClearance = 0.004f;    // belt passes this far outside the cargo edge
    public int raySamples = 40;

    // Ratchet forces come from config.json (1 daN = 10 N)
    float maxPretensionN, forcePerStrokeN;
    [Header("Ratchet & Tension Specs")]
    public float currentPretensionN = 0f;

    [Header("Handling")]
    public float removeHoldSeconds = 0.8f;
    public float droppedDespawnSeconds = 2.5f;
    public float edgeAngleThreshold = 15f;  // bends sharper than this count as a cargo edge

    [Header("Live Status (Read by Validator)")]
    public bool isPlacedOnBed = false;
    public bool isDiagonalMode = false;
    public int leftLashIndex = -1;          // lashing point on the left rail (-X)
    public int rightLashIndex = -1;         // lashing point on the right rail (+X)
    public List<CargoItem> securedCargo = new List<CargoItem>();

    public static readonly List<MiniStrapRoll> allStraps = new List<MiniStrapRoll>();

    // ---------- Cargo edges the belt bends over (for edge protectors) ----------

    public class StrapEdge
    {
        public Vector3 localPos;    // bed-local position of the cargo corner
        public Vector3 localInto;   // bed-local horizontal direction pointing into the cargo top
        public EdgeProtector protector;
        public Transform hint;      // red marker shown while a protector is being carried
        public Transform twinCopy;  // protector copy on the full-size twin truck
    }

    public readonly List<StrapEdge> edges = new List<StrapEdge>();

    public int UnprotectedEdgeCount
    {
        get
        {
            int n = 0;
            foreach (var e in edges) if (e.protector == null) n++;
            return n;
        }
    }

    // ---------- Internals ----------

    const float RatchetDistance = 0.12f;   // ratchet axle this far up the belt from the ring (less on low cargo)
    static float AnchorY => BedFrame.Mini.markerHeight + 0.006f;   // on the lashing ring, which sits on top of the side rail
    const float ClickDegrees = 14f;
    const int ClicksPerStroke = 5;
    const float CrankMaxAngle = 75f;
    static readonly bool RatchetSounds = true;   // set false to silence the ratchet (recordings: Assets/Resources/Sfx)
    const float RemoveButtonOffset = 0.055f;   // distance along the rail from the ratchet

    /// <summary>Belt colour without tension. Above 1 on purpose: keeps the orange bright in the shade.</summary>
    static readonly Color BeltColor = new Color(1.5f, 0.6f, 0.02f);

    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");
    static int cargoMask = -1;
    static readonly RaycastHit[] hitBuffer = new RaycastHit[16];

    Rigidbody rb;
    XRGrabInteractable grab;
    MeshRenderer rollRenderer;
    readonly Renderer[] rollEnds = new Renderer[2];
    static Material rollEndMat;
    Collider rollCollider;
    bool notifiedSpawner;
    IXRSelectInteractor holdingHand;
    Vector3 rollScale;
    MaterialPropertyBlock mpb;

    struct Placement
    {
        public bool valid;
        public bool diag;
        public int left, right;
        public Vector3 lStart, lEnd;   // bed-local anchors (left rail -> right rail)
    }

    Vector3 localStartAnchor;
    Vector3 localEndAnchor;

    // Ghost preview while carrying the roll
    GameObject ghostGo;
    Mesh ghostMesh;
    MeshRenderer ghostRenderer;
    int ghostLeft = -2, ghostRight = -2;
    // Ghost cache: the contour only changes when the lashing points or the cargo layout change,
    // so don't redo ~50 raycasts and a mesh rebuild every frame while the roll is carried.
    int ghostKeyLeft = -2, ghostKeyRight = -2, ghostKeyLayout = -1;
    bool ghostHasCargo;
    readonly List<Vector3> ghostPts = new List<Vector3>();
    readonly List<CargoItem> ghostCargo = new List<CargoItem>();

    // Placed strap
    GameObject placedRoot;
    Mesh strapMesh;
    MeshRenderer strapRenderer;
    readonly List<Vector3> contourPts = new List<Vector3>();   // bed-local hull, before slack
    int contourVersion = -1;
    float builtTension = -1f;

    Transform crankBase;    // ratchet frame, sits on the belt
    Transform crankPivot;   // its handle
    Transform spool;        // axle and toothed wheels, turns with each stroke
    Transform spoolWebbing;
    Renderer spoolWebbingRenderer, feedRenderer, loopRenderer;
    Transform nearHook, farHook;
    TextMeshPro tensionText;
    Transform tensionBacking;
    float readoutUntil;     // the tension number stays a moment after pumping
    XRSimpleInteractable crankGrab, removeGrab;
    IXRSelectInteractor crankHand;
    float prevHandAngle;
    float strokeAccumulator;
    float returnAccumulator;

    IXRHoverInteractor removeHand;   // controller holding its trigger on the red button
    float removeHoldStart;
    Transform removeFill;

    GameObject twinRoot;
    MeshRenderer twinRenderer;

    // ======================================================================
    // 1. LIFECYCLE
    // ======================================================================

    void Awake()
    {
        maxPretensionN = GameConfig.Current.strap.maxForceDaN * 10f;
        forcePerStrokeN = GameConfig.Current.strap.forcePerStrokeDaN * 10f;
        rb = GetComponent<Rigidbody>();
        grab = GetComponent<XRGrabInteractable>();
        rollRenderer = GetComponent<MeshRenderer>();
        rollCollider = GetComponent<Collider>();
        rollScale = transform.localScale;
        mpb = new MaterialPropertyBlock();
        DressRoll();
        ItemTooltip.Add(gameObject, TooltipVisible, TooltipAnchor, TooltipText);
        if (cargoMask == -1) cargoMask = LayerMask.GetMask("Cargo");
    }

    void OnEnable()
    {
        allStraps.Add(this);
        grab.selectEntered.AddListener(OnRollGrabbed);
        grab.selectExited.AddListener(OnRollReleased);
        grab.activated.AddListener(OnTrigger);
    }

    void OnDisable()
    {
        allStraps.Remove(this);
        grab.selectEntered.RemoveListener(OnRollGrabbed);
        grab.selectExited.RemoveListener(OnRollReleased);
        grab.activated.RemoveListener(OnTrigger);
    }

    void OnDestroy()
    {
        foreach (var e in edges)
            if (e.protector != null) Destroy(e.protector.gameObject);
        edges.Clear();

        if (ghostGo != null) Destroy(ghostGo);
        if (placedRoot != null) Destroy(placedRoot);
        if (twinRoot != null) Destroy(twinRoot);
        if (ghostMesh != null) Destroy(ghostMesh);
        if (strapMesh != null) Destroy(strapMesh);

        if (BedFrame.Mini != null) BedFrame.Mini.RefreshMarkers();
    }

    void LateUpdate()
    {
        if (!isPlacedOnBed)
        {
            UpdateGhost();
            return;
        }

        UpdatePlacedStrap();
        UpdateCranking();
        UpdateRemoveHold();
        UpdateEdgeHints();
        UpdateReadout();
    }

    // ======================================================================
    // 2. GRAB, RELEASE, DROP
    // ======================================================================

    void OnRollGrabbed(SelectEnterEventArgs args)
    {
        holdingHand = args.interactorObject;
        Unhook();
        StopAllCoroutines();               // cancel a pending "dropped" despawn
        transform.localScale = rollScale;  // undo a half-finished despawn shrink

        if (!notifiedSpawner && spawner != null)
        {
            notifiedSpawner = true;
            spawner.NotifyRollTaken(this);
        }
    }

    void OnRollReleased(SelectExitEventArgs args)
    {
        HideGhost();
        holdingHand = null;
        Unhook();
        if (!gameObject.activeInHierarchy) return;   // removed while held (reset button)
        if (isPlacedOnBed) return;   // the trigger just attached it, which also takes it out of the hand

        // Let go without attaching: the roll falls like a real object, then gets tidied away.
        // (A fresh roll is already waiting on the supply table.)
        rb.isKinematic = false;
        rb.useGravity = true;
        StartCoroutine(DespawnWhenIdle());
    }

    // Trigger while holding the roll: attach to the lit-up ring, first on the near rail, then on the far one.
    void OnTrigger(ActivateEventArgs args)
    {
        // Not held: the trigger was pressed while only pointing at the roll
        if (!grab.isSelected || isPlacedOnBed || BedFrame.Mini == null) return;
        var input = args.interactorObject as XRBaseInputInteractor;

        if (hookIndex < 0)
        {
            UpdateHook();
            if (aimIndex >= 0) HookTo(aimIndex, input);
            return;
        }

        if (EvaluatePlacement(out Placement p)
            && ComputeContour(BedFrame.Mini.transform, p.lStart, p.lEnd, ghostPts, ghostCargo))
        {
            if (input != null) input.SendHapticImpulse(0.45f, 0.06f);
            PlaceStrapAt(p);
        }
        else if (input != null) input.SendHapticImpulse(0.8f, 0.15f);   // refused: no cargo under the belt
    }

    IEnumerator DespawnWhenIdle()
    {
        float idle = 0f;
        float bedY = BedFrame.Mini != null ? BedFrame.Mini.transform.position.y : 0f;
        while (idle < droppedDespawnSeconds)
        {
            yield return null;
            if (grab.isSelected) yield break;
            if (transform.position.y < bedY - 1.5f) break;   // fell through / off the world
            idle = rb.linearVelocity.sqrMagnitude < 0.0004f ? idle + Time.deltaTime : 0f;
        }

        Vector3 start = transform.localScale;
        for (float t = 0f; t < 0.25f; t += Time.deltaTime)
        {
            if (grab.isSelected) { transform.localScale = start; yield break; }
            transform.localScale = start * (1f - t / 0.25f);
            yield return null;
        }
        Destroy(gameObject);
    }

    // ======================================================================
    // 3. PLACEMENT + LASHING POINTS
    // ======================================================================
    //
    // Two steps, all from the near side of the bed (nobody has to reach behind it):
    //   1. Hold the roll near a ring on the near rail: it lights up. Trigger = hook on (buzz + pop).
    //   2. The outline appears. Move the hand along the bed to choose the ring on the far rail,
    //      then press the trigger again. Opposite ring = straight, any other ring = diagonal.
    // Nothing attaches without the trigger. Pulling the roll away from the bed unhooks it again;
    // letting go drops it.

    const int FarRail = 0, NearRail = 1;      // bed -X / +X; the near rail is the player's side
    const float AimRange = 0.25f;             // the nearest ring lights up from this close
    const float UnhookPull = 0.30f;           // pulled this far off the bed: unhooked
    const float StraightMagnet = 0.8f;        // in ring spacings: hand this close to opposite = straight
    const float KeepTarget = 0.65f;           // in ring spacings: keep the chosen ring until the hand is this far off

    int hookIndex = -1;      // ring on the near rail this roll is hooked to while carried
    int aimIndex = -1;       // ring that would be hooked next (highlighted)
    int farIndex = -1;       // ring chosen on the far rail

    // Read by the step guide
    public int HookedRing => hookIndex;
    public bool IsAiming => aimIndex >= 0;
    public bool PreviewHasCargo => ghostHasCargo;
    public bool IsPumping => crankHand != null;
    public Vector3 HandleWorld => crankPivot != null ? crankPivot.TransformPoint(new Vector3(0f, 0.1f, 0f)) : transform.position;

    public static bool IsLashingPointUsed(int side, int index, MiniStrapRoll except)
    {
        foreach (var s in allStraps)
        {
            if (s == null || s == except || !s.isPlacedOnBed) continue;
            if ((side == FarRail ? s.leftLashIndex : s.rightLashIndex) == index) return true;
        }
        return false;
    }

    int NearestFreeLashing(int side, float localZ)
    {
        var bf = BedFrame.Mini;
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < bf.LashingZ.Count; i++)
        {
            if (IsLashingPointUsed(side, i, this)) continue;
            float d = Mathf.Abs(bf.LashingZ[i] - localZ);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    void Unhook()
    {
        hookIndex = aimIndex = farIndex = -1;
    }

    // Step 1: find the ring on the near rail to light up, or unhook when the roll is pulled away.
    void UpdateHook()
    {
        var bf = BedFrame.Mini;
        Vector3 local = bf.transform.InverseTransformPoint(transform.position);
        int last = aimIndex;
        aimIndex = -1;

        if (hookIndex >= 0)
        {
            bool away = local.x > bf.HalfWidth + UnhookPull || local.x < -bf.HalfWidth - UnhookPull
                     || Mathf.Abs(local.z) > bf.HalfLength + UnhookPull
                     || local.y < -UnhookPull || local.y > 1.0f;
            if (away) Unhook();
            return;
        }

        // Stay on the lit ring until the hand is clearly at the next one, so a shake can't switch it
        bool keep = last >= 0 && !IsLashingPointUsed(NearRail, last, this)
                 && Mathf.Abs(local.z - bf.LashingZ[last]) <= KeepTarget * bf.Spacing;
        int i = keep ? last : NearestFreeLashing(NearRail, local.z);
        if (i < 0) return;
        Vector3 ring = new Vector3(bf.RailX(NearRail), AnchorY, bf.LashingZ[i]);
        if (Vector3.Distance(local, ring) > AimRange) return;
        aimIndex = i;
        // A light tick each time another ring lights up
        if (i != last && holdingHand is XRBaseInputInteractor input) input.SendHapticImpulse(0.2f, 0.02f);
    }

    void HookTo(int ring, XRBaseInputInteractor input)
    {
        var bf = BedFrame.Mini;
        hookIndex = ring;
        aimIndex = farIndex = -1;
        Sfx.Play(Sfx.Kind.Snap, bf.transform.TransformPoint(new Vector3(bf.RailX(NearRail), AnchorY, bf.LashingZ[ring])), 0.8f);
        if (input != null) input.SendHapticImpulse(0.5f, 0.06f);
    }

    // Step 2: the far end follows the hand along the bed, from ring to ring.
    // Returns true when both ends have a ring. Whether there is cargo under the belt is
    // checked by ComputeContour.
    bool EvaluatePlacement(out Placement p)
    {
        p = default;
        p.left = p.right = -1;

        var bf = BedFrame.Mini;
        if (bf == null || hookIndex < 0) return false;

        float handZ = bf.transform.InverseTransformPoint(transform.position).z;
        float spacing = bf.Spacing;

        if (Mathf.Abs(handZ - bf.LashingZ[hookIndex]) < StraightMagnet * spacing
            && !IsLashingPointUsed(FarRail, hookIndex, this))
        {
            farIndex = hookIndex;
        }
        else if (farIndex < 0 || farIndex == hookIndex || IsLashingPointUsed(FarRail, farIndex, this)
                 || Mathf.Abs(handZ - bf.LashingZ[farIndex]) > KeepTarget * spacing)
        {
            farIndex = NearestFreeLashing(FarRail, handZ);
        }
        if (farIndex < 0) return false;

        p.left = farIndex;
        p.right = hookIndex;
        p.diag = p.left != p.right;
        p.lStart = new Vector3(bf.RailX(FarRail), AnchorY, bf.LashingZ[p.left]);
        p.lEnd = new Vector3(bf.RailX(NearRail), AnchorY, bf.LashingZ[p.right]);
        p.valid = true;
        return true;
    }

    // ======================================================================
    // 4. GHOST PREVIEW
    // ======================================================================

    void UpdateGhost()
    {
        if (!grab.isSelected || BedFrame.Mini == null) { HideGhost(); return; }

        UpdateHook();
        if (!EvaluatePlacement(out Placement p))
        {
            // Not hooked yet: no outline, just light up the ring the roll is heading for
            if (ghostGo != null && ghostGo.activeSelf) ghostGo.SetActive(false);
            ghostKeyLeft = ghostKeyRight = -2;
            HighlightRings(-1, aimIndex);
            return;
        }

        Transform bed = BedFrame.Mini.transform;
        if (ghostGo == null) CreateGhost(bed);
        if (!ghostGo.activeSelf) ghostGo.SetActive(true);

        if (p.left != ghostKeyLeft || p.right != ghostKeyRight || CargoItem.LayoutVersion != ghostKeyLayout)
        {
            // A light tick each time the far end jumps to another ring
            if (ghostKeyLeft >= 0 && p.left != ghostKeyLeft && holdingHand is XRBaseInputInteractor input)
                input.SendHapticImpulse(0.2f, 0.02f);
            ghostKeyLeft = p.left; ghostKeyRight = p.right; ghostKeyLayout = CargoItem.LayoutVersion;
            ghostHasCargo = ComputeContour(bed, p.lStart, p.lEnd, ghostPts, ghostCargo);
            BuildStrapMesh(ghostMesh, ghostPts, p.lStart, p.lEnd, 0f);
        }

        Color c = !ghostHasCargo ? new Color(0.95f, 0.25f, 0.2f, 0.45f)  // nothing to strap here
                : p.diag ? new Color(0.25f, 0.65f, 1f, 0.55f)            // diagonal
                : new Color(0.25f, 0.85f, 0.35f, 0.5f);                  // straight
        SetColor(ghostRenderer, c);
        HighlightRings(p.left, p.right);
    }

    void HighlightRings(int far, int near)
    {
        if (far == ghostLeft && near == ghostRight) return;
        ghostLeft = far; ghostRight = near;
        BedFrame.Mini.RefreshMarkers(far, near);
    }

    void CreateGhost(Transform bed)
    {
        ghostGo = new GameObject(name + "_Ghost");
        ghostGo.transform.SetParent(bed, false);
        ghostMesh = new Mesh { name = "StrapGhost" };
        ghostMesh.MarkDynamic();
        ghostGo.AddComponent<MeshFilter>().sharedMesh = ghostMesh;
        ghostRenderer = ghostGo.AddComponent<MeshRenderer>();
        ghostRenderer.sharedMaterial = previewMaterial != null ? previewMaterial : strapMaterial;
        ghostRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    void HideGhost()
    {
        if (ghostGo != null && ghostGo.activeSelf) ghostGo.SetActive(false);
        ghostKeyLeft = ghostKeyRight = -2;
        if (ghostLeft != -2 || ghostRight != -2)
        {
            ghostLeft = ghostRight = -2;
            if (BedFrame.Mini != null) BedFrame.Mini.RefreshMarkers();
        }
    }

    // ======================================================================
    // 5. PLACED STRAP: MESH, CRANK, REMOVE, TWIN
    // ======================================================================

    void PlaceStrapAt(Placement p)
    {
        isPlacedOnBed = true;
        isDiagonalMode = p.diag;
        leftLashIndex = p.left;
        rightLashIndex = p.right;
        localStartAnchor = p.lStart;
        localEndAnchor = p.lEnd;
        currentPretensionN = 0f;

        grab.enabled = false;
        rollRenderer.enabled = false;
        foreach (var e in rollEnds) if (e != null) e.enabled = false;
        rollCollider.enabled = false;
        rb.isKinematic = true;

        Transform bed = BedFrame.Mini.transform;

        placedRoot = new GameObject(name + "_Placed");
        placedRoot.transform.SetParent(bed, false);

        strapMesh = new Mesh { name = "Strap" };
        strapMesh.MarkDynamic();
        placedRoot.AddComponent<MeshFilter>().sharedMesh = strapMesh;
        strapRenderer = placedRoot.AddComponent<MeshRenderer>();
        strapRenderer.sharedMaterial = strapMaterial;
        SurfaceTextures.Apply(strapRenderer, SurfaceTextures.Webbing(), Vector2.one, mpb);   // UVs are in belt widths

        BuildRatchet();
        BuildRemoveButton(bed);

        if (TruckFrame.Instance != null)
        {
            // Twin shares the exact same mesh; the parent transform does the 1:3 scaling.
            float scaleRatio = TruckFrame.Instance.HalfWidth / BedFrame.Mini.HalfWidth;
            twinRoot = new GameObject(name + "_Twin");
            twinRoot.transform.SetParent(TruckFrame.Instance.transform, false);
            twinRoot.transform.localScale = Vector3.one * scaleRatio;
            twinRoot.AddComponent<MeshFilter>().sharedMesh = strapMesh;
            twinRenderer = twinRoot.AddComponent<MeshRenderer>();
            twinRenderer.sharedMaterial = strapMaterial;
            SurfaceTextures.Apply(twinRenderer, SurfaceTextures.Webbing(), Vector2.one, mpb);
        }

        contourVersion = -1;
        builtTension = -1f;
        UpdatePlacedStrap();
        UpdateTensionVisuals();
        BedFrame.Mini.RefreshMarkers();
        Sfx.Play(Sfx.Kind.StrapZip, StrapCenterWorld(), 1f);
    }

    Vector3 StrapCenterWorld()
    {
        if (BedFrame.Mini == null) return transform.position;
        return BedFrame.Mini.transform.TransformPoint((localStartAnchor + localEndAnchor) * 0.5f + Vector3.up * 0.2f);
    }

    void UpdatePlacedStrap()
    {
        if (BedFrame.Mini == null || strapMesh == null) return;

        bool rebuild = false;
        if (contourVersion != CargoItem.LayoutVersion)
        {
            contourVersion = CargoItem.LayoutVersion;
            // With no cargo left underneath this returns a flat belt between the rails,
            // so the strap never vanishes and leaves the ratchet floating.
            ComputeContour(BedFrame.Mini.transform, localStartAnchor, localEndAnchor, contourPts, securedCargo);
            RebuildEdges();
            rebuild = true;
        }

        if (rebuild || !Mathf.Approximately(builtTension, currentPretensionN))
        {
            builtTension = currentPretensionN;
            float slack = 1f - Mathf.Clamp01(currentPretensionN / maxPretensionN);
            BuildStrapMesh(strapMesh, contourPts, localStartAnchor, localEndAnchor, slack);
            PlaceRatchetOnBelt();
        }
    }

    // Puts the ratchet and the two end hooks on the belt as it was just built (so they follow the
    // cargo and the slack). Uses meshPts, the belt's centre line from the far rail to the near rail.
    void PlaceRatchetOnBelt()
    {
        int n = meshPts.Count;
        if (crankBase == null || n < 2) return;

        // The last stretch runs free from the cargo edge down to the near ring
        float span = Vector3.Distance(contourPts[contourPts.Count - 2], localEndAnchor);
        float axle = Mathf.Clamp(span - StrapRatchet.FrameAbove - 0.01f, StrapRatchet.FrameBelow + 0.008f, RatchetDistance);

        Vector3 low = PointFromNearEnd(axle - StrapRatchet.FrameBelow);
        Vector3 high = PointFromNearEnd(Mathf.Min(axle + StrapRatchet.FrameAbove, span - 0.002f));
        Quaternion rot = BeltRotation(high - low, 1f);
        Vector3 along = rot * Vector3.up, outward = rot * Vector3.left;
        crankBase.localPosition = low + along * StrapRatchet.FrameBelow + outward * StrapRatchet.AxleHeight;
        crankBase.localRotation = rot;
        // On low cargo the belt reaches the edge sooner
        feedRenderer.transform.localScale = new Vector3(1f, Mathf.Clamp01((span - axle) / StrapRatchet.FeedLength), 1f);
        tensionText.transform.localPosition = crankBase.localPosition + outward * 0.03f + Vector3.up * 0.155f;

        // Hooks sit just above the belt ends, gripping the rings
        const float hookUp = 0.006f;
        nearHook.localPosition = PointFromNearEnd(hookUp);
        nearHook.localRotation = BeltRotation(PointFromNearEnd(0.03f) - localEndAnchor, 1f);
        Vector3 farDir = meshPts[1] - meshPts[0];
        farHook.localPosition = localStartAnchor + farDir.normalized * hookUp;
        farHook.localRotation = BeltRotation(farDir, -1f);
    }

    Vector3 PointFromNearEnd(float distance)
    {
        for (int i = meshPts.Count - 1; i > 0; i--)
        {
            float d = Vector3.Distance(meshPts[i], meshPts[i - 1]);
            if (distance <= d || i == 1) return Vector3.LerpUnclamped(meshPts[i], meshPts[i - 1], distance / Mathf.Max(d, 1e-5f));
            distance -= d;
        }
        return meshPts[0];
    }

    // Rotation of a part lying on the belt: +Y along the belt (away from the rail), -X out of the belt.
    // side: +1 at the near rail, -1 at the far rail.
    Quaternion BeltRotation(Vector3 along, float side)
    {
        Vector3 flat = localEndAnchor - localStartAnchor; flat.y = 0f;
        Vector3 outward = Vector3.Cross(along, Vector3.Cross(Vector3.up, flat)).normalized;
        if (Vector3.Dot(outward, flat.normalized * side + Vector3.up) < 0f) outward = -outward;
        return Quaternion.LookRotation(Vector3.Cross(-outward, along.normalized), along);
    }

    void BuildRatchet()
    {
        Transform root = placedRoot.transform;
        crankBase = new GameObject("Ratchet").transform;
        crankBase.SetParent(root, false);   // position: PlaceRatchetOnBelt
        float width = miniBeltWidth / StrapRatchet.Belt;
        crankBase.localScale = new Vector3(1f, 1f, width);

        StrapRatchet.Part("Frame", crankBase, StrapRatchet.Frame, StrapRatchet.Steel);
        spool = StrapRatchet.Part("Spool", crankBase, StrapRatchet.Spool, StrapRatchet.DarkSteel).transform;
        spoolWebbingRenderer = StrapRatchet.Part("SpoolWebbing", spool, StrapRatchet.Webbing, strapMaterial);
        spoolWebbing = spoolWebbingRenderer.transform;
        feedRenderer = StrapRatchet.Part("Feed", crankBase, StrapRatchet.Feed, strapMaterial);
        loopRenderer = StrapRatchet.Part("Loop", crankBase, StrapRatchet.Loop, strapMaterial);
        SurfaceTextures.Apply(loopRenderer, SurfaceTextures.Webbing(), Vector2.one, mpb);
        SurfaceTextures.Apply(spoolWebbingRenderer, SurfaceTextures.Webbing(), Vector2.one, mpb);
        SurfaceTextures.Apply(feedRenderer, SurfaceTextures.Webbing(), Vector2.one, mpb);

        nearHook = StrapRatchet.Part("NearHook", root, StrapRatchet.Hook, StrapRatchet.Steel).transform;
        farHook = StrapRatchet.Part("FarHook", root, StrapRatchet.Hook, StrapRatchet.Steel).transform;

        nearHook.localScale = farHook.localScale = new Vector3(1f, 1f, width);

        crankPivot = new GameObject("CrankPivot").transform;
        crankPivot.SetParent(crankBase, false);
        var handle = StrapRatchet.Part("CrankHandle", crankPivot, StrapRatchet.Handle, StrapRatchet.Steel);
        StrapRatchet.Part("CrankGrip", crankPivot, StrapRatchet.Grip, StrapRatchet.Rubber);
        var grabBox = handle.gameObject.AddComponent<BoxCollider>();
        grabBox.center = new Vector3(-0.004f, 0.062f, 0f);
        grabBox.size = new Vector3(0.028f, 0.115f, 0.05f / width);

        var simpleInteractable = handle.gameObject.AddComponent<XRSimpleInteractable>();
        crankGrab = simpleInteractable;
        simpleInteractable.selectEntered.AddListener(args =>
        {
            crankHand = args.interactorObject;
            prevHandAngle = Mathf.Clamp(GetCrankHandAngle(), 0f, CrankMaxAngle);
            strokeAccumulator = 0f;
            returnAccumulator = 0f;
        });
        simpleInteractable.selectExited.AddListener(args =>
        {
            crankHand = null;
            readoutUntil = Time.time + 1.5f;
            // Handle springs back: the pawl rattles over the teeth
            if (RatchetSounds && prevHandAngle > ClickDegrees)
                Sfx.Play(Sfx.Kind.RatchetReturn, crankPivot.position, 0.3f, 0.95f);
            crankPivot.localRotation = Quaternion.identity;
        });

        var textGo = new GameObject("TensionReadout");
        textGo.transform.SetParent(root, false);

        tensionText = textGo.AddComponent<TextMeshPro>();
        tensionText.fontSize = 0.35f;
        tensionText.alignment = TextAlignmentOptions.Center;
        tensionText.rectTransform.sizeDelta = new Vector2(0.4f, 0.15f);
        tensionBacking = ItemTooltip.Backing(textGo.transform, Vector2.one);
        textGo.transform.localScale = Vector3.one * 0.7f;
        textGo.SetActive(false);
    }

    void BuildRemoveButton(Transform bed)
    {
        // Same rail as the ratchet (the trainee can't reach the far side of the bed), offset
        // along the rail so the crank handle's swing never touches it.
        var root = new GameObject("RemoveStrap").transform;
        root.SetParent(placedRoot.transform, false);
        Vector3 alongRail = new Vector3(0f, 0f, RemoveButtonOffset);
        // Point toward the middle of the bed so the button never hangs off the end of the rail
        if (localEndAnchor.z > 0f) alongRail = -alongRail;
        root.localPosition = localEndAnchor + new Vector3(0.025f, 0.02f, 0f) + alongRail;

        var btn = MakeCube("RemoveStrapButton", root, Vector3.zero, new Vector3(0.025f, 0.025f, 0.025f));
        btn.GetComponent<BoxCollider>().size = new Vector3(1.3f, 1.3f, 1.3f);
        SetColor(btn, new Color(0.85f, 0.15f, 0.15f));

        // White fill bar above the button that grows while the button is held
        var fill = MakeCube("HoldFill", root, new Vector3(0f, 0.02f, 0f), new Vector3(0.0001f, 0.005f, 0.006f));
        Destroy(fill.GetComponent<Collider>());
        SetColor(fill, Color.white);
        removeFill = fill.transform;

        var simple = btn.gameObject.AddComponent<XRSimpleInteractable>();
        removeGrab = simple;
        // Trigger, not grip. Needs "Allow Hovered Activate" on the Near-Far Interactors.
        simple.activated.AddListener(args => { removeHand = args.interactorObject as IXRHoverInteractor; removeHoldStart = Time.time; });
        simple.deactivated.AddListener(_ => StopRemoving());
    }

    void UpdateRemoveHold()
    {
        if (removeHand == null) return;
        if (!removeGrab.interactorsHovering.Contains(removeHand)) { StopRemoving(); return; }   // pointed away
        float t = (Time.time - removeHoldStart) / Mathf.Max(0.05f, removeHoldSeconds);
        SetRemoveFill(t);
        if (t >= 1f)
        {
            if (removeHand is XRBaseInputInteractor input) input.SendHapticImpulse(0.7f, 0.1f);
            removeHand = null;
            RemoveStrapFromBed();
        }
    }

    void StopRemoving()
    {
        removeHand = null;
        SetRemoveFill(0f);
    }

    void SetRemoveFill(float t)
    {
        if (removeFill == null) return;
        t = Mathf.Clamp01(t);
        removeFill.localScale = new Vector3(Mathf.Max(0.0001f, 0.03f * t), 0.005f, 0.006f);
    }

    public void RemoveStrapFromBed()
    {
        if (isPlacedOnBed) Sfx.Play(Sfx.Kind.StrapRelease, StrapCenterWorld(), 1f, Random.Range(0.97f, 1.03f));
        Destroy(gameObject);
        CargoItem.MarkLayoutChanged();
    }

    // The tension number floats above the ratchet only while this strap is being pumped.
    // Otherwise it is in the tooltip, so a row of straps doesn't hide the load behind signs.
    void UpdateReadout()
    {
        if (tensionText == null) return;
        bool show = ReadoutVisible;
        if (tensionText.gameObject.activeSelf != show) tensionText.gameObject.SetActive(show);
        if (show) ItemTooltip.FaceCamera(tensionText.transform);
    }

    bool ReadoutVisible => crankHand != null || Time.time < readoutUntil;

    string TensionLine => $"{currentPretensionN * 0.1f:0} / {maxPretensionN * 0.1f:0} daN";

    // ---------- Tooltip ----------

    // A placed strap shows it while its ratchet handle or red button is pointed at (not while pumping)
    bool TooltipVisible() => !isPlacedOnBed
        ? grab.isHovered || grab.isSelected
        : !ReadoutVisible && ((crankGrab != null && crankGrab.isHovered) || (removeGrab != null && removeGrab.isHovered));

    Vector3 TooltipAnchor() => isPlacedOnBed && tensionText != null
        ? tensionText.transform.position
        : transform.position + Vector3.up * 0.13f;

    string TooltipText()
    {
        string title = Texts.Get("strap.name");
        if (!isPlacedOnBed)
        {
            string rollFacts = Texts.Get("strap.facts", maxPretensionN * 0.1f);
            if (!grab.isSelected) return ItemTooltip.Format(title, rollFacts, ItemTooltip.TakeLine("strap.how"));

            string how, color = "#FDE68A";
            if (hookIndex < 0)
            {
                how = aimIndex >= 0 ? "strap.trigger" : "strap.hook";
                if (aimIndex >= 0) color = "#4ADE80";
            }
            else
            {
                how = ghostHasCargo ? "strap.choose" : "strap.nocargo";
                color = ghostHasCargo ? "#4ADE80" : "#F87171";
            }
            return ItemTooltip.Format(title, rollFacts, Texts.Get(how), color);
        }

        if (removeGrab.isHovered) return ItemTooltip.Format(title, null, Texts.Get("strap.remove"), "#F87171");
        string facts = TensionLine;
        int open = UnprotectedEdgeCount;
        if (SessionState.ShowHints && open > 0) facts += "\n" + Texts.Get("strap.edges", open);
        return ItemTooltip.Format(title, facts, Texts.Get(currentPretensionN < maxPretensionN ? "strap.crank" : "strap.full"));
    }

    void UpdateCranking()
    {
        if (crankHand == null || crankPivot == null) return;

        float angle = Mathf.Clamp(GetCrankHandAngle(), 0f, CrankMaxAngle);
        crankPivot.localRotation = Quaternion.Euler(0f, 0f, angle);

        float delta = angle - prevHandAngle;
        if (delta > 0f)
        {
            strokeAccumulator += delta;
            returnAccumulator = 0f;
            if (currentPretensionN < maxPretensionN) spool.Rotate(0f, 0f, delta, Space.Self);
        }
        else
        {
            // Return stroke: the pawl slides back over the teeth with lighter clicks, no tension gained
            returnAccumulator -= delta;
            if (returnAccumulator >= ClickDegrees)
            {
                returnAccumulator -= ClickDegrees;
                if (RatchetSounds) Sfx.Play(Sfx.Kind.RatchetReturn, crankPivot.position, 0.22f, Random.Range(0.95f, 1.05f));
            }
        }
        prevHandAngle = angle;

        bool changed = false;
        while (strokeAccumulator >= ClickDegrees && currentPretensionN < maxPretensionN)
        {
            strokeAccumulator -= ClickDegrees;
            currentPretensionN = Mathf.Min(currentPretensionN + forcePerStrokeN / ClicksPerStroke, maxPretensionN);
            changed = true;
        }
        if (currentPretensionN >= maxPretensionN) strokeAccumulator = 0f;

        if (changed)
        {
            float ratio = currentPretensionN / maxPretensionN;
            if (RatchetSounds)
            {
                if (ratio >= 1f) Sfx.Play(Sfx.Kind.RatchetFull, crankPivot.position, 0.4f);   // a deep clunk, loud at full volume
                else Sfx.Play(Sfx.Kind.RatchetClick, crankPivot.position, 0.5f, Mathf.Lerp(0.9f, 1f, ratio) * Random.Range(0.98f, 1.02f));
            }

            if (crankHand is XRBaseInputInteractor input)
                input.SendHapticImpulse(currentPretensionN >= maxPretensionN ? 0.9f : 0.65f, 0.04f);
            UpdateTensionVisuals();
        }
    }

    /// <summary>Sets the pretension directly (e.g. for a validator, a tutorial step or tests).</summary>
    public void SetPretension(float newtons)
    {
        currentPretensionN = Mathf.Clamp(newtons, 0f, maxPretensionN);
        UpdateTensionVisuals();
    }

    float GetCrankHandAngle()
    {
        Vector3 localHand = crankPivot.parent.InverseTransformPoint(crankHand.transform.position);
        return Mathf.Atan2(-localHand.x, localHand.y) * Mathf.Rad2Deg;
    }

    void UpdateTensionVisuals()
    {
        float ratio = Mathf.Clamp01(currentPretensionN / maxPretensionN);

        SetColor(strapRenderer, BeltColor);
        SetColor(twinRenderer, BeltColor);
        SetColor(spoolWebbingRenderer, BeltColor);
        SetColor(feedRenderer, BeltColor);
        SetColor(loopRenderer, BeltColor);
        if (spoolWebbing != null)
        {
            // The spool fills up as the belt is wound on
            float r = Mathf.Lerp(StrapRatchet.SpoolEmpty, StrapRatchet.SpoolFull, ratio);
            spoolWebbing.localScale = new Vector3(r, r, 1f);
        }

        if (tensionText != null)
        {
            string line = TensionLine;
            tensionText.text = line;
            tensionText.color = Color.Lerp(new Color(1f, 0.65f, 0.2f), new Color(0.3f, 0.9f, 0.45f), ratio);
            Vector2 size = tensionText.GetPreferredValues(line);
            tensionBacking.localScale = new Vector3(size.x + 0.02f, size.y + 0.012f, 1f);
        }
    }

    // ======================================================================
    // 6. CONTOUR: RAYCASTS + EDGE REFINEMENT + UPPER CONVEX HULL
    // ======================================================================

    struct Sample { public bool hit; public float y; public CargoItem cargo; }

    // Highest surface under the belt at t, over its full width: a diagonal belt also rests on a
    // corner that only its edge crosses. Only cargo under the middle of the belt counts as strapped.
    Sample CastAt(Transform bed, Vector3 lStart, Vector3 lEnd, float t)
    {
        Vector3 p = Vector3.Lerp(lStart, lEnd, t);
        Vector3 dir = lEnd - lStart; dir.y = 0f;
        Vector3 side = Vector3.Cross(Vector3.up, dir.normalized) * (miniBeltWidth * 0.48f);

        Sample s = CastDown(bed, p);
        for (int k = -1; k <= 1; k += 2)
        {
            Sample e = CastDown(bed, p + side * k);
            if (e.hit && (!s.hit || e.y > s.y)) { s.hit = true; s.y = e.y; }
        }
        return s;
    }

    Sample CastDown(Transform bed, Vector3 localPoint)
    {
        var s = new Sample();
        Vector3 basePt = bed.TransformPoint(localPoint);
        Vector3 rayTop = basePt + bed.up * 1.2f;

        int n = Physics.RaycastNonAlloc(rayTop, -bed.up, hitBuffer, 1.25f, cargoMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var h = hitBuffer[i];
            var cargo = h.collider.GetComponentInParent<CargoItem>();
            if (cargo != null && cargo.isHeld) continue;      // ignore boxes in someone's hand
            if (h.distance < best)
            {
                best = h.distance;
                s.hit = true;
                s.y = bed.InverseTransformPoint(h.point).y;
                s.cargo = cargo;
            }
        }
        return s;
    }

    static bool SameSurface(Sample a, Sample b)
        => a.hit == b.hit && (!a.hit || Mathf.Abs(a.y - b.y) < 0.002f);

    /// <summary>
    /// Fills <paramref name="outLocal"/> with the belt path (bed-local) from lStart to lEnd,
    /// draped over any cargo. Returns false when no cargo is under the path.
    /// </summary>
    bool ComputeContour(Transform bed, Vector3 lStart, Vector3 lEnd, List<Vector3> outLocal, List<CargoItem> cargoOut)
    {
        outLocal.Clear();
        cargoOut.Clear();

        Vector3 flat = lEnd - lStart; flat.y = 0f;
        float length = flat.magnitude;
        if (length < 0.001f) return false;

        float clearT = sideClearance / length;
        var pts = workPts;               // x = t along strap, y = bed-local height
        pts.Clear();
        int samples = Mathf.Max(4, raySamples);

        Sample prev = CastAt(bed, lStart, lEnd, 0f);
        float prevT = 0f;
        if (prev.hit) AddHit(pts, 0f, prev, cargoOut);

        for (int i = 1; i <= samples; i++)
        {
            float t = (float)i / samples;
            Sample cur = CastAt(bed, lStart, lEnd, t);

            if (!SameSurface(prev, cur))
            {
                // Binary-search the exact edge so the belt wraps the real corner, not a sample near it.
                float lo = prevT, hi = t;
                for (int k = 0; k < 7; k++)
                {
                    float mid = (lo + hi) * 0.5f;
                    if (SameSurface(prev, CastAt(bed, lStart, lEnd, mid))) lo = mid; else hi = mid;
                }
                if (prev.hit) pts.Add(new Vector2(lo + clearT, prev.y));
                if (cur.hit) pts.Add(new Vector2(hi - clearT, cur.y));
            }

            if (cur.hit) AddHit(pts, t, cur, cargoOut);
            prev = cur;
            prevT = t;
        }

        if (cargoOut.Count == 0)
        {
            // Nothing to drape over: a straight belt between the rails (drawn red in the preview)
            outLocal.Add(lStart);
            outLocal.Add(lEnd);
            return false;
        }

        // Boxes underneath a strapped box are held down too.
        for (int i = 0; i < cargoOut.Count; i++)
        {
            var below = cargoOut[i].stackedOn;
            if (below != null && !cargoOut.Contains(below)) cargoOut.Add(below);
        }

        for (int i = 0; i < pts.Count; i++)
            pts[i] = new Vector2(Mathf.Clamp(pts[i].x, 0.0005f, 0.9995f), pts[i].y + hoverOffset);
        pts.Sort(ByX);
        pts.Insert(0, new Vector2(0f, AnchorY));
        pts.Add(new Vector2(1f, AnchorY));

        // Upper convex hull in (distance, height) space = how a tensioned belt lies over cargo
        var hull = workHull;
        hull.Clear();
        foreach (var p in pts)
        {
            Vector2 q = new Vector2(p.x * length, p.y);
            while (hull.Count >= 2)
            {
                Vector2 a = hull[hull.Count - 2], b = hull[hull.Count - 1];
                float cross = (b.x - a.x) * (q.y - a.y) - (b.y - a.y) * (q.x - a.x);
                if (cross >= -1e-7f) hull.RemoveAt(hull.Count - 1); else break;
            }
            hull.Add(q);
        }

        foreach (var h in hull)
        {
            Vector3 lp = Vector3.Lerp(lStart, lEnd, h.x / length);
            lp.y = h.y;
            outLocal.Add(lp);
        }
        return true;
    }

    readonly List<Vector2> workPts = new List<Vector2>();
    readonly List<Vector2> workHull = new List<Vector2>();
    static readonly System.Comparison<Vector2> ByX = (a, b) => a.x.CompareTo(b.x);

    static void AddHit(List<Vector2> pts, float t, Sample s, List<CargoItem> cargoOut)
    {
        pts.Add(new Vector2(t, s.y));
        if (s.cargo != null && !cargoOut.Contains(s.cargo)) cargoOut.Add(s.cargo);
    }

    // ======================================================================
    // 7. STRAP MESH (flat belt with a little thickness, follows the contour)
    // ======================================================================

    readonly List<Vector3> meshPts = new List<Vector3>();
    readonly List<Vector3> verts = new List<Vector3>();
    readonly List<Vector3> norms = new List<Vector3>();
    readonly List<Vector2> uvs = new List<Vector2>();
    readonly List<int> tris = new List<int>();
    readonly List<Vector3> ptUp = new List<Vector3>();
    readonly List<float> ptV = new List<float>();

    void BuildStrapMesh(Mesh mesh, List<Vector3> contour, Vector3 lStart, Vector3 lEnd, float slack)
    {
        mesh.Clear();
        if (contour.Count < 2) return;

        // Slack: free spans (rail -> cargo edge) sag, spans lying on cargo lift off a little.
        meshPts.Clear();
        float sag = 0.012f * slack;
        float lift = 0.004f * slack;
        for (int i = 0; i < contour.Count - 1; i++)
        {
            Vector3 a = contour[i], b = contour[i + 1];
            bool freeSpan = i == 0 || i == contour.Count - 2;
            bool aEnd = i == 0, bEnd = i + 1 == contour.Count - 1;
            Vector3 aL = aEnd ? a : a + Vector3.up * lift;
            Vector3 bL = bEnd ? b : b + Vector3.up * lift;

            meshPts.Add(aL);
            if (freeSpan && sag > 0.0001f)
            {
                const int sub = 6;
                for (int k = 1; k < sub; k++)
                {
                    float u = (float)k / sub;
                    meshPts.Add(Vector3.Lerp(aL, bL, u) - Vector3.up * (sag * Mathf.Sin(u * Mathf.PI)));
                }
            }
        }
        meshPts.Add(contour[contour.Count - 1]);

        Vector3 dir = lEnd - lStart; dir.y = 0f; dir.Normalize();
        Vector3 across = Vector3.Cross(Vector3.up, dir).normalized;   // belt width direction
        float hw = miniBeltWidth * 0.5f, ht = beltThickness * 0.5f;

        verts.Clear(); norms.Clear(); uvs.Clear(); tris.Clear();

        // Per-point normal = average of neighbouring segment normals
        int n = meshPts.Count;
        ptUp.Clear();
        for (int i = 0; i < n; i++)
        {
            Vector3 acc = Vector3.zero;
            if (i > 0) acc += Vector3.Cross(meshPts[i] - meshPts[i - 1], across).normalized;
            if (i < n - 1) acc += Vector3.Cross(meshPts[i + 1] - meshPts[i], across).normalized;
            if (acc.sqrMagnitude < 1e-6f) acc = Vector3.up;
            acc.Normalize();
            if (Vector3.Dot(acc, Vector3.up) < -0.1f) acc = -acc;
            ptUp.Add(acc);
        }

        float vAcc = 0f;
        ptV.Clear();
        for (int i = 0; i < n; i++)
        {
            if (i > 0) vAcc += Vector3.Distance(meshPts[i], meshPts[i - 1]) / miniBeltWidth;
            ptV.Add(vAcc);
        }

        // 4 faces: top, bottom, side +across, side -across.
        // (up sign, across sign) of the left edge, then of the right edge, then the face normal.
        AddFace(n,  1f,  1f,  1f, -1f, across, ht, hw, 0);
        AddFace(n, -1f, -1f, -1f,  1f, across, ht, hw, 1);
        AddFace(n, -1f,  1f,  1f,  1f, across, ht, hw, 2);
        AddFace(n,  1f, -1f, -1f, -1f, across, ht, hw, 3);

        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
    }

    // face: 0 top (+up), 1 bottom (-up), 2 side (+across), 3 side (-across)
    void AddFace(int n, float lUp, float lAcross, float rUp, float rAcross,
                 Vector3 across, float ht, float hw, int face)
    {
        int start = verts.Count;
        for (int i = 0; i < n; i++)
        {
            Vector3 p = meshPts[i], u = ptUp[i];
            Vector3 normal = face == 0 ? u : face == 1 ? -u : face == 2 ? across : -across;
            verts.Add(p + u * (ht * lUp) + across * (hw * lAcross)); norms.Add(normal); uvs.Add(new Vector2(0f, ptV[i]));
            verts.Add(p + u * (ht * rUp) + across * (hw * rAcross)); norms.Add(normal); uvs.Add(new Vector2(1f, ptV[i]));
        }
        for (int i = 0; i < n - 1; i++)
        {
            int a = start + i * 2, b = a + 1, c = a + 2, d = a + 3;
            // Pick the winding whose face normal agrees with the intended normal
            Vector3 fn = Vector3.Cross(verts[b] - verts[a], verts[c] - verts[a]);
            if (Vector3.Dot(fn, norms[a]) >= 0f)
            {
                tris.Add(a); tris.Add(b); tris.Add(c);
                tris.Add(b); tris.Add(d); tris.Add(c);
            }
            else
            {
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
        }
    }

    // ======================================================================
    // 8. CARGO EDGES + EDGE PROTECTORS
    // ======================================================================

    void RebuildEdges()
    {
        var old = new List<StrapEdge>(edges);
        edges.Clear();

        for (int i = 1; i < contourPts.Count - 1; i++)
        {
            Vector3 a = contourPts[i - 1], b = contourPts[i], c = contourPts[i + 1];
            Vector3 dIn = (b - a).normalized, dOut = (c - b).normalized;
            if (Vector3.Angle(dIn, dOut) < edgeAngleThreshold) continue;

            Vector3 flatDir = localEndAnchor - localStartAnchor; flatDir.y = 0f; flatDir.Normalize();
            // The cargo top is on the side of the flatter segment
            Vector3 into = Mathf.Abs(dOut.y) < Mathf.Abs(dIn.y) ? flatDir : -flatDir;
            Vector3 corner = b + into * sideClearance - Vector3.up * hoverOffset;
            into = SquareToBox(corner, into);

            edges.Add(new StrapEdge { localPos = corner, localInto = into });
        }

        // Keep protectors that still sit on (almost) the same edge; drop the others.
        foreach (var o in old)
        {
            if (o.hint != null) Destroy(o.hint.gameObject);
            if (o.twinCopy != null) Destroy(o.twinCopy.gameObject);
            if (o.protector == null) continue;

            StrapEdge match = null;
            foreach (var e in edges)
                if (e.protector == null && Vector3.Distance(e.localPos, o.localPos) < 0.015f) { match = e; break; }

            if (match != null) { match.protector = o.protector; o.protector.SnapTo(this, edges.IndexOf(match)); }
            else o.protector.DetachAndDrop();
        }
        RefreshTwinProtectors();
    }

    /// <summary>
    /// Turns the direction "into the cargo top" square to the box face the belt crosses there,
    /// so a protector under a diagonal belt still sits flat on the box edge.
    /// </summary>
    Vector3 SquareToBox(Vector3 corner, Vector3 into)
    {
        Transform bed = BedFrame.Mini.transform;
        float best = 0.02f;
        Vector3 result = into;
        foreach (var c in securedCargo)
        {
            if (c == null) continue;
            Vector3 h = c.transform.lossyScale * 0.5f;
            Vector3 o = bed.InverseTransformPoint(c.transform.position);
            if (Mathf.Abs(o.y + h.y - corner.y) > 0.01f) continue;
            float ez = BedExtentZ(c, bed), ex = h.x + h.z - ez;
            float dx = corner.x - o.x, dz = corner.z - o.z;
            if (Mathf.Abs(dx) > ex + 0.02f || Mathf.Abs(dz) > ez + 0.02f) continue;
            float gapX = Mathf.Abs(ex - Mathf.Abs(dx)), gapZ = Mathf.Abs(ez - Mathf.Abs(dz));
            if (gapX < best) { best = gapX; result = new Vector3(-Mathf.Sign(dx), 0f, 0f); }
            if (gapZ < best) { best = gapZ; result = new Vector3(0f, 0f, -Mathf.Sign(dz)); }
        }
        return result;
    }

    static float BedExtentZ(CargoItem item, Transform bed)
    {
        Vector3 oh = item.transform.lossyScale * 0.5f;
        bool aligned = Mathf.Abs(Vector3.Dot(item.transform.right, bed.right)) > 0.7f;
        return aligned ? oh.z : oh.x;
    }

    public void GetEdgePose(int index, out Vector3 worldPos, out Quaternion worldRot)
    {
        Transform bed = BedFrame.Mini.transform;
        var e = edges[index];
        worldPos = bed.TransformPoint(e.localPos);
        worldRot = bed.rotation * Quaternion.LookRotation(e.localInto, Vector3.up);
    }

    /// <summary>Nearest strap edge (on any placed strap) that has no protector yet.</summary>
    public static bool FindFreeEdgeNear(Vector3 worldPos, float maxDist, EdgeProtector self,
                                        out MiniStrapRoll strap, out int edgeIndex)
    {
        strap = null;
        edgeIndex = -1;
        if (BedFrame.Mini == null) return false;
        Transform bed = BedFrame.Mini.transform;
        float best = maxDist;

        foreach (var s in allStraps)
        {
            if (s == null || !s.isPlacedOnBed) continue;
            for (int i = 0; i < s.edges.Count; i++)
            {
                var e = s.edges[i];
                if (e.protector != null && e.protector != self) continue;
                float d = Vector3.Distance(worldPos, bed.TransformPoint(e.localPos));
                if (d < best) { best = d; strap = s; edgeIndex = i; }
            }
        }
        return strap != null;
    }

    /// <summary>
    /// Free strap edge closest to a pointing ray (origin + dir, up to maxLength long),
    /// accepted when it lies within maxDist of the ray. Lets the trainee aim at an edge.
    /// </summary>
    public static bool FindFreeEdgeAlongRay(Vector3 origin, Vector3 dir, float maxLength, float maxDist,
                                            EdgeProtector self, out MiniStrapRoll strap, out int edgeIndex)
    {
        strap = null;
        edgeIndex = -1;
        if (BedFrame.Mini == null || dir.sqrMagnitude < 1e-6f) return false;
        Transform bed = BedFrame.Mini.transform;
        dir.Normalize();
        float best = maxDist;

        foreach (var s in allStraps)
        {
            if (s == null || !s.isPlacedOnBed) continue;
            for (int i = 0; i < s.edges.Count; i++)
            {
                var e = s.edges[i];
                if (e.protector != null && e.protector != self) continue;
                Vector3 p = bed.TransformPoint(e.localPos);
                float along = Vector3.Dot(p - origin, dir);
                if (along < 0f || along > maxLength) continue;
                float d = Vector3.Distance(p, origin + dir * along);
                if (d < best) { best = d; strap = s; edgeIndex = i; }
            }
        }
        return strap != null;
    }

    public void AttachProtector(int index, EdgeProtector p)
    {
        if (index < 0 || index >= edges.Count) return;
        edges[index].protector = p;
        RefreshTwinProtectors();
    }

    public void DetachProtector(EdgeProtector p)
    {
        foreach (var e in edges)
            if (e.protector == p) e.protector = null;
        RefreshTwinProtectors();
    }

    void RefreshTwinProtectors()
    {
        foreach (var e in edges)
        {
            bool want = e.protector != null && twinRoot != null;
            if (want && e.twinCopy == null)
            {
                var t = new GameObject("EdgeProtector_Twin").transform;
                t.SetParent(twinRoot.transform, false);
                t.localPosition = e.localPos;
                t.localRotation = Quaternion.LookRotation(e.localInto, Vector3.up);
                EdgeProtector.BuildShape(t, EdgeProtector.ProtectorColor, false);
                e.twinCopy = t;
            }
            else if (!want && e.twinCopy != null)
            {
                Destroy(e.twinCopy.gameObject);
                e.twinCopy = null;
            }
        }
    }

    static Material edgeHintMat;

    // One see-through red for all markers, softly pulsing so it reads as "something goes here"
    static Material EdgeHintMaterial()
    {
        if (edgeHintMat == null) edgeHintMat = new Material(RuntimeMaterials.SeeThrough) { name = "EdgeHint" };
        float wave = 0.5f + 0.5f * Mathf.Sin(Time.time * 3.5f);
        edgeHintMat.SetColor(BaseColorId, new Color(1f, 0.12f, 0.08f, Mathf.Lerp(0.3f, 0.65f, wave)));
        return edgeHintMat;
    }

    // Red "place a protector here" markers in the shape of a protector. Show mode: on every free
    // edge. Practice: only while someone carries a protector. Test: never.
    void UpdateEdgeHints()
    {
        bool show = SessionState.AlwaysShowEdgeHints
                 || (SessionState.ShowEdgeHints && EdgeProtector.HeldCount > 0);
        Material mat = show ? EdgeHintMaterial() : null;
        foreach (var e in edges)
        {
            bool want = show && e.protector == null;
            if (want && e.hint == null)
            {
                var t = new GameObject("EdgeHint").transform;
                t.SetParent(placedRoot.transform, false);
                t.localPosition = e.localPos;
                t.localRotation = Quaternion.LookRotation(e.localInto, Vector3.up);
                EdgeProtector.BuildShape(t, Color.red, false, 1.3f, mat);
                e.hint = t;
            }
            if (e.hint != null && e.hint.gameObject.activeSelf != want) e.hint.gameObject.SetActive(want);
        }
    }

    // ======================================================================
    // HELPERS
    // ======================================================================

    // The roll you pick up looks like wound webbing: woven texture around the outside and
    // the layered ends with a cardboard core on both flat sides.
    void DressRoll()
    {
        if (rollRenderer == null) return;
        // Side: one webbing tile per belt width (the roll's height), about 4 around
        SurfaceTextures.Apply(rollRenderer, SurfaceTextures.Webbing(false), new Vector2(4f, 1f), mpb);
        SetColor(rollRenderer, BeltColor);

        if (rollEndMat == null)
        {
            var shader = RuntimeMaterials.LitShader;
            if (shader == null) return;
            rollEndMat = new Material(shader) { name = "StrapRollEnd" };
            rollEndMat.SetTexture(SurfaceTextures.BaseMapId, SurfaceTextures.RollEnd(new Color(1f, 0.45f, 0.02f)));
            rollEndMat.SetColor(BaseColorId, Color.white);
        }
        for (int i = 0; i < 2; i++)
        {
            var end = RuntimeMaterials.Primitive(PrimitiveType.Cylinder);
            end.name = i == 0 ? "RollEndTop" : "RollEndBottom";
            DestroyImmediate(end.GetComponent<Collider>());   // never seen by the grab interactable
            end.transform.SetParent(transform, false);
            end.transform.localPosition = new Vector3(0f, i == 0 ? 0.995f : -0.995f, 0f);
            end.transform.localScale = new Vector3(1.001f, 0.01f, 1.001f);
            var r = end.GetComponent<Renderer>();
            r.sharedMaterial = rollEndMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            rollEnds[i] = r;
        }
    }

    static Renderer MakeCube(string name, Transform parent, Vector3 localPos, Vector3 localScale)
    {
        var go = RuntimeMaterials.Primitive(PrimitiveType.Cube);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = localScale;
        return go.GetComponent<Renderer>();
    }

    void SetColor(Renderer r, Color c)
    {
        if (r == null) return;
        r.GetPropertyBlock(mpb);
        mpb.SetColor(BaseColorId, c);
        mpb.SetColor(ColorId, c);
        r.SetPropertyBlock(mpb);
    }
}
