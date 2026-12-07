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

    [Header("Forearm Z-Spin Settings")]
    public float wristRollThreshold = 28f;  // spin past this to enter diagonal mode
    public float wristRollRelease = 18f;    // spin back under this to leave it (hysteresis)

    [Header("Ratchet & Tension Specs")]
    public float maxPretensionN = 5000f;    // 500 daN
    public float forcePerStrokeN = 1000f;   // tension gained by one full handle stroke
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

    const float AnchorY = 0.018f;   // on the lashing ring, which sits on top of the trailer's side rail
    const float ClickDegrees = 14f;
    const int ClicksPerStroke = 5;
    const float CrankMaxAngle = 75f;
    static readonly bool RatchetSounds = false;   // ratchet clicks switched off for now; set true to bring them back
    const float RemoveButtonOffset = 0.055f;   // distance along the rail from the ratchet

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
    bool diagLatched;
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

    Transform crankPivot;
    TextMeshPro tensionText;
    IXRSelectInteractor crankHand;
    float prevHandAngle;
    float strokeAccumulator;
    float returnAccumulator;

    IXRSelectInteractor removeHand;
    float removeHoldStart;
    Transform removeFill;

    GameObject twinRoot;
    MeshRenderer twinRenderer;

    // ======================================================================
    // 1. LIFECYCLE
    // ======================================================================

    void Awake()
    {
        rb = GetComponent<Rigidbody>();
        grab = GetComponent<XRGrabInteractable>();
        rollRenderer = GetComponent<MeshRenderer>();
        rollCollider = GetComponent<Collider>();
        rollScale = transform.localScale;
        mpb = new MaterialPropertyBlock();
        DressRoll();
        if (cargoMask == -1) cargoMask = LayerMask.GetMask("Cargo");
    }

    void OnEnable()
    {
        allStraps.Add(this);
        grab.selectEntered.AddListener(OnRollGrabbed);
        grab.selectExited.AddListener(OnRollReleased);
    }

    void OnDisable()
    {
        allStraps.Remove(this);
        grab.selectEntered.RemoveListener(OnRollGrabbed);
        grab.selectExited.RemoveListener(OnRollReleased);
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
        FaceTextTowardCamera();
    }

    // ======================================================================
    // 2. GRAB, RELEASE, DROP
    // ======================================================================

    void OnRollGrabbed(SelectEnterEventArgs args)
    {
        holdingHand = args.interactorObject;
        diagLatched = false;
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

        bool ok = EvaluatePlacement(out Placement p)
               && ComputeContour(BedFrame.Mini.transform, p.lStart, p.lEnd, ghostPts, ghostCargo);
        holdingHand = null;

        if (ok)
        {
            if (args.interactorObject is XRBaseInputInteractor input)
                input.SendHapticImpulse(0.45f, 0.06f);
            PlaceStrapAt(p);
        }
        else
        {
            // Not a valid spot: let the roll fall like a real object, then tidy it away.
            // (A fresh roll is already waiting on the supply table.)
            rb.isKinematic = false;
            rb.useGravity = true;
            StartCoroutine(DespawnWhenIdle());
        }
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

    // Forearm pronation/supination around the controller's forward axis.
    // Returns -1 / 0 / +1, with hysteresis so it doesn't flicker at the threshold.
    int GetWristRollSign()
    {
        Transform wrist = holdingHand != null ? holdingHand.transform : transform;
        Vector3 fwd = wrist.forward.normalized;

        Vector3 refUp = Vector3.ProjectOnPlane(Vector3.up, fwd);
        if (refUp.sqrMagnitude < 0.01f)
            refUp = Vector3.ProjectOnPlane(Vector3.forward, fwd);
        refUp.Normalize();

        float rollDeg = Vector3.SignedAngle(refUp, wrist.up, fwd);
        float limit = diagLatched ? wristRollRelease : wristRollThreshold;
        diagLatched = Mathf.Abs(rollDeg) >= limit;

        if (!diagLatched) return 0;
        return rollDeg > 0f ? 1 : -1;
    }

    // ======================================================================
    // 3. PLACEMENT + LASHING POINTS
    // ======================================================================

    public static bool IsLashingPointUsed(int side, int index, MiniStrapRoll except)
    {
        foreach (var s in allStraps)
        {
            if (s == null || s == except || !s.isPlacedOnBed) continue;
            if ((side == 0 ? s.leftLashIndex : s.rightLashIndex) == index) return true;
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

    int NearestFreeLashingPair(float localZ)
    {
        var bf = BedFrame.Mini;
        int best = -1;
        float bestD = float.MaxValue;
        for (int i = 0; i < bf.LashingZ.Count; i++)
        {
            if (IsLashingPointUsed(0, i, this) || IsLashingPointUsed(1, i, this)) continue;
            float d = Mathf.Abs(bf.LashingZ[i] - localZ);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    // Box in the hand's Z-row across the width of the mini bed
    CargoItem FindTargetBox(Vector3 bedLocalPos)
    {
        Transform bed = BedFrame.Mini.transform;
        CargoItem bestBox = null;
        float bestScore = float.MaxValue;

        foreach (var item in CargoItem.all)
        {
            if (item == null || !item.placedOnBed || item.isHeld) continue;

            Vector3 ol = bed.InverseTransformPoint(item.transform.position);
            float extZ = BedExtentZ(item, bed);

            if (Mathf.Abs(bedLocalPos.z - ol.z) <= extZ + 0.08f)
            {
                float score = Mathf.Abs(bedLocalPos.x - ol.x) + ol.y * 0.5f;
                if (score < bestScore) { bestScore = score; bestBox = item; }
            }
        }
        return bestBox;
    }

    static float BedExtentZ(CargoItem item, Transform bed)
    {
        Vector3 oh = item.transform.lossyScale * 0.5f;
        bool aligned = Mathf.Abs(Vector3.Dot(item.transform.right, bed.right)) > 0.7f;
        return aligned ? oh.z : oh.x;
    }

    // Returns true when the roll is over the bed and a free lashing point pair exists.
    // Whether there is actually cargo under the path is checked by ComputeContour.
    bool EvaluatePlacement(out Placement p)
    {
        p = default;
        p.left = p.right = -1;

        var bf = BedFrame.Mini;
        if (bf == null || bf.LashingZ.Count == 0) return false;

        Transform bed = bf.transform;
        Vector3 local = bed.InverseTransformPoint(transform.position);
        if (Mathf.Abs(local.x) > bf.HalfWidth + 0.1f || Mathf.Abs(local.z) > bf.HalfLength || local.y <= -0.05f)
            return false;

        int rollSign = GetWristRollSign();
        CargoItem targetBox = rollSign != 0 ? FindTargetBox(local) : null;

        if (targetBox != null)
        {
            // Diagonal: from the lashing point nearest one end of the box (left rail)
            // to the one nearest the other end (right rail).
            p.diag = true;
            float boxZ = bed.InverseTransformPoint(targetBox.transform.position).z;
            float extZ = BedExtentZ(targetBox, bed);

            p.left = NearestFreeLashing(0, boxZ - rollSign * extZ);
            p.right = NearestFreeLashing(1, boxZ + rollSign * extZ);

            if (p.left >= 0 && p.left == p.right)
            {
                int alt = p.right + rollSign;
                if (alt >= 0 && alt < bf.LashingZ.Count && !IsLashingPointUsed(1, alt, this)) p.right = alt;
            }
        }
        else
        {
            int i = NearestFreeLashingPair(local.z);
            p.left = p.right = i;
        }

        if (p.left < 0 || p.right < 0) return false;

        p.lStart = new Vector3(bf.RailX(0), AnchorY, bf.LashingZ[p.left]);
        p.lEnd = new Vector3(bf.RailX(1), AnchorY, bf.LashingZ[p.right]);
        p.valid = true;
        return true;
    }

    // ======================================================================
    // 4. GHOST PREVIEW
    // ======================================================================

    void UpdateGhost()
    {
        if (!grab.isSelected || BedFrame.Mini == null) { HideGhost(); return; }

        bool overBed = EvaluatePlacement(out Placement p);
        if (!overBed) { HideGhost(); return; }

        Transform bed = BedFrame.Mini.transform;
        if (ghostGo == null) CreateGhost(bed);
        if (!ghostGo.activeSelf) ghostGo.SetActive(true);

        if (p.left != ghostKeyLeft || p.right != ghostKeyRight || CargoItem.LayoutVersion != ghostKeyLayout)
        {
            ghostKeyLeft = p.left; ghostKeyRight = p.right; ghostKeyLayout = CargoItem.LayoutVersion;
            ghostHasCargo = ComputeContour(bed, p.lStart, p.lEnd, ghostPts, ghostCargo);
            BuildStrapMesh(ghostMesh, ghostPts, p.lStart, p.lEnd, 0f);
        }
        bool hasCargo = ghostHasCargo;

        Color c = !hasCargo ? new Color(0.95f, 0.25f, 0.2f, 0.45f)      // nothing to strap here
                : p.diag ? new Color(0.25f, 0.65f, 1f, 0.55f)            // diagonal mode
                : new Color(0.25f, 0.85f, 0.35f, 0.5f);                  // straight
        SetColor(ghostRenderer, c);

        int l = hasCargo ? p.left : -1, r = hasCargo ? p.right : -1;
        if (l != ghostLeft || r != ghostRight)
        {
            ghostLeft = l; ghostRight = r;
            BedFrame.Mini.RefreshMarkers(l, r);
        }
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

        BuildRatchet(bed);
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
        }
    }

    void BuildRatchet(Transform bed)
    {
        var crankBase = new GameObject("RatchetCrank").transform;
        crankBase.SetParent(placedRoot.transform, false);
        crankBase.localPosition = localEndAnchor + new Vector3(0.025f, 0.02f, 0f);
        crankBase.localRotation = Quaternion.Euler(0f, 180f, 0f);

        // Ratchet body (fixed part sitting on the rail)
        var body = MakeCube("RatchetBody", crankBase, new Vector3(0f, -0.008f, 0f), new Vector3(0.022f, 0.016f, 0.04f));
        SetColor(body, new Color(0.55f, 0.57f, 0.6f));

        crankPivot = new GameObject("CrankPivot").transform;
        crankPivot.SetParent(crankBase, false);

        var handle = MakeCube("CrankHandle", crankPivot, new Vector3(0f, 0.045f, 0f), new Vector3(0.015f, 0.09f, 0.015f));
        handle.GetComponent<BoxCollider>().size = new Vector3(2.0f, 1.3f, 2.0f);
        SetColor(handle, new Color(0.2f, 0.2f, 0.22f));

        var grip = MakeCube("CrankGrip", crankPivot, new Vector3(0f, 0.088f, 0f), new Vector3(0.02f, 0.018f, 0.03f));
        Destroy(grip.GetComponent<Collider>());
        SetColor(grip, new Color(0.9f, 0.2f, 0.15f));

        var simpleInteractable = handle.gameObject.AddComponent<XRSimpleInteractable>();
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
            // Handle springs back: the pawl rattles over the teeth
            if (RatchetSounds && prevHandAngle > ClickDegrees)
                Sfx.Play(Sfx.Kind.RatchetClick, crankPivot.position, 0.3f, 0.97f);
            crankPivot.localRotation = Quaternion.identity;
        });

        var textGo = new GameObject("TensionReadout");
        textGo.transform.SetParent(crankBase, false);
        textGo.transform.localPosition = new Vector3(-0.03f, 0.13f, 0f);

        tensionText = textGo.AddComponent<TextMeshPro>();
        tensionText.fontSize = 0.35f;
        tensionText.alignment = TextAlignmentOptions.Center;
        tensionText.rectTransform.sizeDelta = new Vector2(0.4f, 0.15f);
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
        simple.selectEntered.AddListener(args => { removeHand = args.interactorObject; removeHoldStart = Time.time; });
        simple.selectExited.AddListener(_ => { removeHand = null; SetRemoveFill(0f); });
    }

    void UpdateRemoveHold()
    {
        if (removeHand == null) return;
        float t = (Time.time - removeHoldStart) / Mathf.Max(0.05f, removeHoldSeconds);
        SetRemoveFill(t);
        if (t >= 1f)
        {
            if (removeHand is XRBaseInputInteractor input) input.SendHapticImpulse(0.7f, 0.1f);
            removeHand = null;
            RemoveStrapFromBed();
        }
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

    void FaceTextTowardCamera()
    {
        var cam = Camera.main;
        if (tensionText == null || cam == null) return;
        Vector3 toCam = tensionText.transform.position - cam.transform.position;
        toCam.y = 0f;
        if (toCam.sqrMagnitude > 0.001f)
            tensionText.transform.rotation = Quaternion.LookRotation(toCam);
    }

    void UpdateCranking()
    {
        if (crankHand == null || crankPivot == null) return;

        float angle = Mathf.Clamp(GetCrankHandAngle(), 0f, CrankMaxAngle);
        crankPivot.localRotation = Quaternion.Euler(0f, 0f, angle);

        float delta = angle - prevHandAngle;
        if (delta > 0f) { strokeAccumulator += delta; returnAccumulator = 0f; }
        else
        {
            // Return stroke: the pawl slides back over the teeth with lighter clicks, no tension gained
            returnAccumulator -= delta;
            if (returnAccumulator >= ClickDegrees)
            {
                returnAccumulator -= ClickDegrees;
                if (RatchetSounds) Sfx.Play(Sfx.Kind.RatchetClick, crankPivot.position, 0.3f, Random.Range(0.95f, 1.0f));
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
                if (ratio >= 1f) Sfx.Play(Sfx.Kind.RatchetFull, crankPivot.position);
                else Sfx.Play(Sfx.Kind.RatchetClick, crankPivot.position, 0.8f, Mathf.Lerp(0.88f, 0.98f, ratio) * Random.Range(0.98f, 1.02f));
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
        Color beltColor = Color.Lerp(new Color(1f, 0.55f, 0.05f), new Color(0.15f, 0.85f, 0.25f), ratio);

        SetColor(strapRenderer, beltColor);
        SetColor(twinRenderer, beltColor);

        if (tensionText != null)
        {
            float daN = currentPretensionN * 0.1f;
            float maxDaN = maxPretensionN * 0.1f;
            string line = $"{daN:0} / {maxDaN:0} daN";
            if (currentPretensionN <= 0f) line += "\n<size=70%>pump the handle</size>";
            tensionText.text = line;
            tensionText.color = beltColor;
        }
    }

    // ======================================================================
    // 6. CONTOUR: RAYCASTS + EDGE REFINEMENT + UPPER CONVEX HULL
    // ======================================================================

    struct Sample { public bool hit; public float y; public CargoItem cargo; }

    Sample CastAt(Transform bed, Vector3 lStart, Vector3 lEnd, float t)
    {
        var s = new Sample();
        Vector3 basePt = bed.TransformPoint(Vector3.Lerp(lStart, lEnd, t));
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

    // Red "place a protector here" markers, only while someone carries a protector.
    void UpdateEdgeHints()
    {
        bool show = SessionState.AlwaysShowEdgeHints
                 || (SessionState.ShowEdgeHints && EdgeProtector.HeldCount > 0);
        foreach (var e in edges)
        {
            bool want = show && e.protector == null;
            if (want && e.hint == null)
            {
                var t = new GameObject("EdgeHint").transform;
                t.SetParent(placedRoot.transform, false);
                t.localPosition = e.localPos;
                t.localRotation = Quaternion.LookRotation(e.localInto, Vector3.up);
                EdgeProtector.BuildShape(t, new Color(1f, 0.2f, 0.15f), false, 1.08f);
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

        if (rollEndMat == null)
        {
            Color belt = new Color(0.82f, 0.41f, 0.12f);
            var m = rollRenderer.sharedMaterial;
            if (m != null && m.HasProperty(BaseColorId)) belt = m.GetColor(BaseColorId);
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return;
            rollEndMat = new Material(shader) { name = "StrapRollEnd" };
            rollEndMat.SetTexture(SurfaceTextures.BaseMapId, SurfaceTextures.RollEnd(belt));
            rollEndMat.SetColor(BaseColorId, Color.white);
        }
        for (int i = 0; i < 2; i++)
        {
            var end = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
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
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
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
