using System.Collections.Generic;
using TMPro;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Tells a beginner what to do next: one step as text (shown on the task tablet), an arrow over the
/// thing the step is about, and the button to use lit up on the controller with a small label.
///
/// There is no fixed script to fall out of. Four times a second it looks at what is in the hands and
/// on the truck and picks the first thing that is missing, so it still helps after a detour.
/// Where it is switched on: <see cref="SessionState.ShowSteps"/> and <see cref="SessionState.ShowPointers"/>.
/// Lives on the same object as the task tablet, which creates it.
/// </summary>
public class StepGuide : MonoBehaviour
{
    enum Btn { None, Grip, Trigger, Teleport }

    struct Step
    {
        public string id;        // a new id = a new step (sound)
        public string text;
        public Btn button;
        public string label;     // text key of the sign on the controller
        public Vector3? target;  // where the arrow points
        public bool heldHand;    // only the hand that holds something, otherwise both
    }

    /// <summary>The current step for the tablet, or null when the guide is off.</summary>
    public string StepText => SessionState.ShowSteps ? step.text : null;

    static readonly Color GuideColor = new Color(0.38f, 0.65f, 0.98f);   // blue: green and red already mean right and wrong
    const float TooFar = 1.25f;       // further than this from the truck's side: teleport first
    const float MatInset = 0.1f;      // first mat this far from the front wall...
    const float MatSpacing = 0.2f;    // ...and the second this far behind it (mini metres)

    Step step;
    float nextLook;
    StrapSpawner tools;

    // What is in the hands right now
    readonly List<IXRInteractor> interactors = new List<IXRInteractor>();
    XRInteractionManager manager;
    CargoItem heldBox;
    AntiSlipMat heldMat;
    EdgeProtector heldEdge;
    MiniStrapRoll heldRoll;
    int heldSide;   // -1 left, +1 right, 0 unknown

    void OnDestroy()
    {
        LightButton(Btn.None, 0);
        if (arrow != null) Destroy(arrow.gameObject);
        foreach (var h in hands) if (h.sign != null) Destroy(h.sign.gameObject);
        if (glow != null) Destroy(glow);
    }

    void Update()
    {
        if (!SessionState.ShowSteps) return;
        if (Time.time >= nextLook)
        {
            nextLook = Time.time + 0.25f;
            LookAtHands();
            string before = step.id;
            step = NextStep();
            if (!SessionState.ShowPointers) step.text = Vague(step);
            if (before != null && before != step.id && SessionState.ShowPointers)
                Sfx.Play(Sfx.Kind.UiTick, transform.position, 0.5f);
            LightButton(SessionState.ShowPointers ? step.button : Btn.None, step.heldHand ? heldSide : 0);
        }
        if (SessionState.ShowPointers) { MoveArrow(); MoveSigns(); }
    }

    // ---------- What to do next ----------

    void LookAtHands()
    {
        heldBox = null; heldMat = null; heldEdge = null; heldRoll = null; heldSide = 0;
        if (manager == null) manager = FindAnyObjectByType<XRInteractionManager>();
        if (manager == null) return;
        manager.GetRegisteredInteractors(interactors);
        foreach (var i in interactors)
        {
            if (!(i is IXRSelectInteractor s) || !s.hasSelection) continue;
            Transform t = s.interactablesSelected[0].transform;
            if (t.TryGetComponent(out CargoItem box)) heldBox = box;
            else if (t.TryGetComponent(out AntiSlipMat mat)) heldMat = mat;
            else if (t.TryGetComponent(out EdgeProtector edge)) heldEdge = edge;
            else if (t.TryGetComponent(out MiniStrapRoll roll)) heldRoll = roll;
            else if (t.GetComponentInParent<TaskTablet>() != null) continue;   // reading the tablet changes nothing
            heldSide = SideOf(i.transform);
        }
    }

    static int SideOf(Transform t)
    {
        for (; t != null; t = t.parent)
        {
            if (t.name.StartsWith("Left")) return -1;
            if (t.name.StartsWith("Right")) return 1;
        }
        return 0;
    }

    // Practice: the goal only, not how to do it
    static string Vague(Step s)
    {
        if (s.id == null || s.id == "done") return s.text;
        string[] groups = { "mat", "box", "restack", "strap", "edge", "pump", "teleport" };
        foreach (string g in groups)
            if (s.id.StartsWith(g)) return Texts.Get("guide.vague." + g);
        return s.text;
    }

    // Teleporting comes first, before anything is picked up: once the rig has moved, this is done
    XROrigin rig;
    Vector3 rigStart;
    bool hasMoved;

    bool HasTeleported()
    {
        if (hasMoved) return true;
        if (rig == null)
        {
            rig = FindAnyObjectByType<XROrigin>();
            if (rig == null) return true;
            rigStart = rig.transform.position;
        }
        Vector3 d = rig.transform.position - rigStart;
        d.y = 0f;
        hasMoved = d.magnitude > 0.4f;
        return hasMoved;
    }

    Step NextStep()
    {
        var bf = BedFrame.Mini;
        if (bf == null) return default;
        if (tools == null) tools = FindAnyObjectByType<StrapSpawner>();

        // 0. Learn to teleport: go to the truck once, before anything is picked up
        if (!HasTeleported())
            return Say("teleport.first", Texts.Get("guide.teleport.first"), Btn.Teleport, "guide.btn.teleport", TruckFloor(bf, 0f));

        // 1. Something in the hand: what to do with it
        if (heldMat != null)
        {
            Vector3 p = MatSpot(bf);
            return AtTruck(bf, p, "mat.place", Texts.Get("guide.mat.place"), Btn.Grip, "guide.btn.letgo", p);
        }
        if (heldBox != null)
        {
            bool onMats = FreeMats(out float z) > 0;
            Vector3? p = onMats ? bf.transform.TransformPoint(new Vector3(0f, bf.FloorTopY + 0.05f, z)) : (Vector3?)null;
            return AtTruck(bf, p ?? bf.transform.position, "box.place",
                Texts.Get(onMats ? "guide.box.place.mats" : "guide.box.place"), Btn.Grip, "guide.btn.letgo", p);
        }
        if (heldEdge != null)
        {
            Vector3? p = OpenEdge(bf);
            if (p == null) return Say("edge.none", Texts.Get("guide.edge.none"), Btn.Grip, "guide.btn.letgo", null, true);
            return AtTruck(bf, p.Value, "edge.place", Texts.Get("guide.edge.place"), Btn.Grip, "guide.btn.letgo", p);
        }
        if (heldRoll != null) return RollStep(bf);

        // 2. A box that breaks a stacking rule
        foreach (var b in CargoItem.all)
            if (b != null && b.StackViolation != null)
                return Say("restack", Texts.Get("guide.restack", b.StackViolation), Btn.Grip, "guide.btn.hold", Top(b));

        // 3. Straps that aren't finished: edge protectors first, then tighten
        var strap = GameConfig.Current.strap;
        float goal = Mathf.Min(strap.goodForceDaN, strap.maxForceDaN);
        bool anyStrap = false;
        MiniStrapRoll loose = null;
        foreach (var s in MiniStrapRoll.allStraps)
        {
            if (s == null || !s.isPlacedOnBed) continue;
            anyStrap = true;
            if (s.currentPretensionN * 0.1f < goal - 0.5f && (loose == null || s.IsPumping)) loose = s;
        }
        if (loose != null && loose.IsPumping)
            return Say("pump", Texts.Get("guide.pump", loose.currentPretensionN * 0.1f, goal), Btn.Grip, "guide.btn.keep", null, true);
        if (OpenEdge(bf) != null)
            return Say("edge.take", Texts.Get("guide.edge.take"), Btn.Grip, "guide.btn.hold", ToolSpot(tools != null ? tools.TableProtector : null));
        if (loose != null)
            return AtTruck(bf, loose.HandleWorld, "pump.take", Texts.Get("guide.pump.take"), Btn.Grip, "guide.btn.hold", loose.HandleWorld + Vector3.up * 0.02f, false);

        // 4. A box on the truck that nothing holds yet. At least one strap, so that everyone learns it.
        bool anyLoaded = false;
        CargoItem open = null, waiting = null;
        foreach (var b in CargoItem.all)
        {
            if (b == null) continue;
            if (!b.onBed)
            {
                // Heaviest first: light boxes may stand on heavy ones, not the other way round
                if (waiting == null || b.massKg > waiting.massKg) waiting = b;
                continue;
            }
            anyLoaded = true;
            b.GetStrapSummary(out int straps, out _);
            if (straps == 0 && (!b.formFitFront || !anyStrap) && !HasBoxOnTop(b)) open = b;
        }
        if (open != null)
            return Say("strap.take", Texts.Get("guide.strap.take", open.DisplayName), Btn.Grip, "guide.btn.hold", ToolSpot(tools != null ? tools.TableRoll : null));

        // 5. Load the next box; the first one gets its mats
        if (waiting != null)
        {
            int mats = FreeMats(out _);
            if (!anyLoaded && mats < 2)
                return Say("mat.take" + mats, Texts.Get("guide.mat.take", mats + 1, 2), Btn.Grip, "guide.btn.hold", ToolSpot(tools != null ? tools.TableMat : null));
            return Say("box.take", Texts.Get("guide.box.take", waiting.DisplayName), Btn.Grip, "guide.btn.hold", Top(waiting));
        }

        return Say("done", Texts.Get("guide.done"), Btn.None, null, null);
    }

    Step RollStep(BedFrame bf)
    {
        // Line up with the box that needs it, or with any loaded box
        CargoItem box = null;
        foreach (var b in CargoItem.all)
        {
            if (b == null || !b.onBed || HasBoxOnTop(b)) continue;
            b.GetStrapSummary(out int straps, out _);
            if (box == null || straps == 0) box = b;
        }
        if (box == null) return Say("strap.early", Texts.Get("guide.strap.early"), Btn.Grip, "guide.btn.letgo", null, true);

        if (heldRoll.HookedRing >= 0)
        {
            bool ok = heldRoll.PreviewHasCargo;
            return Say(ok ? "strap.over" : "strap.nocargo", Texts.Get(ok ? "guide.strap.over" : "guide.strap.nocargo"),
                ok ? Btn.Trigger : Btn.Grip, ok ? "guide.btn.press" : "guide.btn.keep", Ring(bf, 0, heldRoll.HookedRing), true);
        }

        int ring = FreeRing(bf, bf.transform.InverseTransformPoint(box.transform.position).z);
        if (ring < 0) return Say("strap.early", Texts.Get("guide.strap.early"), Btn.Grip, "guide.btn.letgo", null, true);
        Vector3 at = Ring(bf, 1, ring);
        if (heldRoll.IsAiming)
            return Say("strap.hook", Texts.Get("guide.strap.hook"), Btn.Trigger, "guide.btn.press", at, true);
        return AtTruck(bf, at, "strap.ring", Texts.Get("guide.strap.ring"), Btn.Grip, "guide.btn.keep", at);
    }

    static Step Say(string id, string text, Btn button, string label, Vector3? target, bool heldHand = false) =>
        new Step { id = id, text = text, button = button, label = label, target = target, heldHand = heldHand };

    // A step that happens at the truck: too far away = teleport there first
    static Step AtTruck(BedFrame bf, Vector3 place, string id, string text, Btn button, string label, Vector3? target, bool heldHand = true)
    {
        var cam = Camera.main;
        if (cam != null)
        {
            float z = bf.transform.InverseTransformPoint(place).z;
            z = Mathf.Clamp(z, -bf.HalfLength + 0.2f, bf.HalfLength - 0.2f);
            Vector3 d = cam.transform.position - bf.transform.TransformPoint(new Vector3(bf.HalfWidth, 0f, z));
            d.y = 0f;
            if (d.magnitude > TooFar)
            {
                return Say("teleport", Texts.Get("guide.teleport"), Btn.Teleport, "guide.btn.teleport", TruckFloor(bf, z));
            }
        }
        return Say(id, text, button, label, target, heldHand);
    }

    // ---------- Places ----------

    /// <summary>The floor beside the truck's long side, at bed-local z.</summary>
    static Vector3 TruckFloor(BedFrame bf, float z)
    {
        Vector3 floor = bf.transform.TransformPoint(new Vector3(bf.HalfWidth + 0.45f, 0f, z));
        floor.y = TaskTablet.FloorY + 0.05f;
        return floor;
    }

    static Vector3 Top(CargoItem b) => b.transform.position + Vector3.up * (b.transform.lossyScale.y * 0.5f + 0.02f);

    static Vector3? ToolSpot(Component tool) => tool != null ? tool.transform.position + Vector3.up * 0.05f : (Vector3?)null;

    static Vector3 Ring(BedFrame bf, int side, int i) =>
        bf.transform.TransformPoint(new Vector3(bf.RailX(side), bf.markerHeight + 0.03f, bf.LashingZ[i]));

    static int FreeRing(BedFrame bf, float z)
    {
        int best = -1;
        for (int i = 0; i < bf.LashingZ.Count; i++)
        {
            if (MiniStrapRoll.IsLashingPointUsed(0, i, null) || MiniStrapRoll.IsLashingPointUsed(1, i, null)) continue;
            if (best < 0 || Mathf.Abs(bf.LashingZ[i] - z) < Mathf.Abs(bf.LashingZ[best] - z)) best = i;
        }
        return best;
    }

    static bool HasBoxOnTop(CargoItem b)
    {
        foreach (var o in CargoItem.all) if (o != null && o.stackedOn == b && !o.isHeld) return true;
        return false;
    }

    /// <summary>Mats on the truck with nothing on them, and the middle between them (bed-local z).</summary>
    static int FreeMats(out float z)
    {
        int n = 0;
        z = 0f;
        foreach (var m in AntiSlipMat.all)
        {
            if (m == null || !m.IsOnBed || m.IsCovered()) continue;
            z += BedFrame.Mini.transform.InverseTransformPoint(m.transform.position).z;
            n++;
        }
        if (n > 0) z /= n;
        return n;
    }

    static Vector3 MatSpot(BedFrame bf)
    {
        float z = bf.HalfLength - MatInset;
        if (FreeMats(out float other) > 0)
            z = other - MatSpacing > -bf.HalfLength + MatInset ? other - MatSpacing : other + MatSpacing;
        return bf.transform.TransformPoint(new Vector3(0f, bf.FloorTopY + 0.04f, z));
    }

    /// <summary>The unprotected strap edge nearest to the player's side, or null.</summary>
    static Vector3? OpenEdge(BedFrame bf)
    {
        Vector3? best = null;
        float bestX = float.MinValue;   // +X is the player's side
        foreach (var s in MiniStrapRoll.allStraps)
        {
            if (s == null || !s.isPlacedOnBed) continue;
            foreach (var e in s.edges)
                if (e.protector == null && e.localPos.x > bestX)
                {
                    bestX = e.localPos.x;
                    best = bf.transform.TransformPoint(e.localPos) + Vector3.up * 0.03f;
                }
        }
        return best;
    }

    // ---------- Arrow ----------

    Transform arrow;

    void MoveArrow()
    {
        bool show = step.target.HasValue;
        if (arrow == null)
        {
            if (!show) return;
            arrow = new GameObject("GuideArrow").transform;
            arrow.gameObject.AddComponent<MeshFilter>().sharedMesh = ArrowMesh();
            var r = arrow.gameObject.AddComponent<MeshRenderer>();
            r.sharedMaterial = Glow;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }
        if (arrow.gameObject.activeSelf != show) arrow.gameObject.SetActive(show);
        if (!show) return;

        var cam = Camera.main;
        float dist = cam != null ? Vector3.Distance(cam.transform.position, step.target.Value) : 1f;
        arrow.localScale = Vector3.one * Mathf.Clamp(dist * 1.1f, 0.9f, 2.6f);   // readable from further away too
        arrow.position = step.target.Value + Vector3.up * (0.012f * (1f + Mathf.Sin(Time.time * 4f)));
    }

    /// <summary>Solid arrow pointing down, tip at the origin, 11 cm tall.</summary>
    static Mesh ArrowMesh()
    {
        const int seg = 16;
        // radius and height of each ring, from the tip up
        Vector2[] rings = { new Vector2(0f, 0f), new Vector2(0.03f, 0.05f), new Vector2(0.012f, 0.05f), new Vector2(0.012f, 0.11f), new Vector2(0f, 0.11f) };
        var verts = new List<Vector3>();
        var tris = new List<int>();
        foreach (var r in rings)
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                verts.Add(new Vector3(Mathf.Cos(a) * r.x, r.y, Mathf.Sin(a) * r.x));
            }
        for (int k = 0; k < rings.Length - 1; k++)
            for (int i = 0; i < seg; i++)
            {
                int a = k * seg + i, b = k * seg + (i + 1) % seg, c = a + seg, d = b + seg;
                tris.Add(a); tris.Add(c); tris.Add(b);
                tris.Add(b); tris.Add(c); tris.Add(d);
            }
        var mesh = new Mesh { name = "GuideArrow" };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    // ---------- Controller buttons ----------

    class Hand
    {
        public int side;
        public Transform root;
        public Renderer grip, trigger, teleport;
        public Renderer lit;
        public Material litBefore;
        public Transform sign;
        public TextMeshPro signText;
    }

    readonly Hand[] hands = { new Hand { side = -1 }, new Hand { side = 1 } };
    Material glow;

    Material Glow => glow != null ? glow : glow = new Material(RuntimeMaterials.UnlitColorShader) { color = GuideColor };

    void FindHands()
    {
        var rig = FindAnyObjectByType<XROrigin>();
        if (rig == null) return;
        var parts = rig.GetComponentsInChildren<MeshRenderer>(true);
        foreach (var h in hands)
        {
            if (h.root != null) continue;
            foreach (var r in parts)
            {
                if (SideOf(r.transform) != h.side) continue;
                // Part names of the XRI controller model
                if (r.name == "Bumper") h.grip = r;
                else if (r.name == "Trigger") h.trigger = r;
                else if (r.name == "Button_B") h.teleport = r;
                else continue;
                h.root = r.transform.parent;
            }
        }
    }

    void LightButton(Btn button, int side)
    {
        if (button != Btn.None && (hands[0].root == null || hands[1].root == null)) FindHands();
        foreach (var h in hands)
        {
            Renderer want = side != 0 && side != h.side ? null
                : button == Btn.Grip ? h.grip : button == Btn.Trigger ? h.trigger : button == Btn.Teleport ? h.teleport : null;
            if (want != h.lit)
            {
                if (h.lit != null) h.lit.sharedMaterial = h.litBefore;
                h.lit = want;
                if (want != null) { h.litBefore = want.sharedMaterial; want.sharedMaterial = Glow; }
            }
            if (want == null)
            {
                if (h.sign != null) h.sign.gameObject.SetActive(false);
                continue;
            }
            if (h.sign == null) BuildSign(h);
            h.sign.gameObject.SetActive(want.gameObject.activeInHierarchy);
            // The teleport button is called B on the right controller and Y on the left one
            string key = button == Btn.Teleport && h.side < 0 ? "guide.btn.teleport.left" : step.label;
            string text = "<b>" + Texts.Get(key) + "</b>";
            if (h.signText.text != text) h.signText.text = text;
        }
    }

    static void BuildSign(Hand h)
    {
        h.sign = new GameObject("GuideSign").transform;
        h.sign.localScale = Vector3.one * 0.32f;
        var textGo = new GameObject("Text");
        textGo.transform.SetParent(h.sign, false);
        h.signText = textGo.AddComponent<TextMeshPro>();
        h.signText.fontSize = 0.24f;
        h.signText.alignment = TextAlignmentOptions.Center;
        h.signText.color = Color.white;
        h.signText.textWrappingMode = TextWrappingModes.NoWrap;
        h.signText.rectTransform.sizeDelta = new Vector2(0.24f, 0.045f);
        ItemTooltip.Backing(h.sign, new Vector2(0.25f, 0.045f));
    }

    void MoveSigns()
    {
        var cam = Camera.main;
        if (glow != null) glow.color = Color.Lerp(GuideColor, Color.white, 0.25f + 0.25f * Mathf.Sin(Time.time * 5f));
        if (cam == null) return;
        Vector3 right = Vector3.Cross(Vector3.up, cam.transform.forward).normalized;
        foreach (var h in hands)
        {
            if (h.lit == null || h.sign == null) continue;
            // Beside the controller, on the outside, level with the button
            h.sign.position = h.lit.bounds.center + right * (h.side * 0.075f);
            h.sign.rotation = Quaternion.LookRotation(h.sign.position - cam.transform.position);
        }
    }
}
