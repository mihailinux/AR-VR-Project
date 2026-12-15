using System.Collections.Generic;
using UnityEngine;

public class BedFrame : MonoBehaviour
{
    public static BedFrame Mini { get; private set; }

    public Transform floor;           // drag MiniBed_Floor here
    public float halfWidthM = 0.4f;   // only used if Floor is empty
    public float halfLengthM = 1.0f;

    [Header("Lashing points (rail anchors)")]
    [Tooltip("Spacing between lashing points along each side rail, in MINI-bed meters (0.1333 = 0.4 m real at 1:3).")]
    public float lashingSpacing = 0.4f / 3f;
    public bool showLashingMarkers = true;
    public Color markerColor = new Color(0.98f, 0.82f, 0.2f);      // free: yellow, stands out on the grey rail
    public Color markerHighlight = new Color(0.25f, 0.95f, 0.45f);  // target of the strap being aimed
    public Color markerUsed = new Color(0.9f, 0.3f, 0.1f);          // taken by a strap
    [Tooltip("Height of the rings above the deck, in mini-bed meters. The side rail's outer lip is 0.032 high; lower rings are hidden behind it.")]
    public float markerHeight = 0.032f;

    public float HalfWidth { get; private set; }
    public float HalfLength { get; private set; }
    /// <summary>Bed-local height of the floor's top surface.</summary>
    public float FloorTopY { get; private set; }

    public Vector3 Forward => transform.forward;   // toward the front wall
    public Vector3 Right => transform.right;
    public float Yaw => transform.eulerAngles.y;

    /// <summary>Distance between two neighbouring lashing points on a rail.</summary>
    public float Spacing { get; private set; }
    const float FirstRingFromFront = 0.05f;   // 15 cm at full size

    // ---------- Cargo grid ----------
    // 5 cm at full size. Every box footprint is a multiple of it, so boxes placed on the grid by
    // their edges line up without gaps. Counted from the front wall and from the left rail.

    public const float GridStep = 0.05f / 3f;

    /// <summary>Moves the centre of a footprint (half-size ex, ez) so its edges lie on the grid.</summary>
    public Vector2 SnapToGrid(float cx, float cz, float ex, float ez, float step)
    {
        float left = Mathf.Round((cx - ex + HalfWidth) / step) * step;
        float front = Mathf.Round((HalfLength - cz - ez) / step) * step;
        return new Vector2(left - HalfWidth + ex, HalfLength - front - ez);
    }

    /// <summary>Local Z of every lashing point (same Z on both side rails).</summary>
    public readonly List<float> LashingZ = new List<float>();

    // [side 0 = left (-X), side 1 = right (+X)][index]
    readonly List<Renderer>[] markers = { new List<Renderer>(), new List<Renderer>() };
    // Copies on the full-size trailer, same indexing as markers
    readonly List<Renderer>[] twinMarkers = { new List<Renderer>(), new List<Renderer>() };
    Transform markerRoot;
    // Three shared materials instead of per-renderer property blocks, so the 48 marker parts
    // stay compatible with the SRP Batcher (cheaper on Quest).
    Material matNormal, matUsed, matHighlight;
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    void Awake()
    {
        Mini = this;
        HalfWidth = floor != null ? floor.lossyScale.x * 0.5f : halfWidthM;
        HalfLength = floor != null ? floor.lossyScale.z * 0.5f : halfLengthM;
        FloorTopY = floor != null
            ? transform.InverseTransformPoint(floor.position + floor.up * (floor.lossyScale.y * 0.5f)).y
            : 0f;
        BuildLashingPoints();
    }

    void BuildLashingPoints()
    {
        LashingZ.Clear();
        float spacing = Mathf.Max(0.05f, lashingSpacing);
        int count = Mathf.Max(2, Mathf.FloorToInt((2f * HalfLength - FirstRingFromFront - 0.01f) / spacing) + 1);
        Spacing = spacing;
        // Counted from the front wall, so the rings line up with the cargo grid
        for (int i = count - 1; i >= 0; i--)
            LashingZ.Add(HalfLength - FirstRingFromFront - i * spacing);

        if (!showLashingMarkers) return;

        var root = new GameObject("LashingPoints").transform;
        root.SetParent(transform, false);
        markerRoot = root;

        for (int side = 0; side < 2; side++)
        {
            // On top of the side rail, just inside the outer edge
            float x = (side == 0 ? -1f : 1f) * (HalfWidth - 0.006f);
            for (int i = 0; i < LashingZ.Count; i++)
            {
                // Small D-ring look: a flat plate on the rail plus a loop bar
                var ring = new GameObject($"Lash_{(side == 0 ? "L" : "R")}{i:00}").transform;
                ring.SetParent(root, false);
                ring.localPosition = new Vector3(x, markerHeight, LashingZ[i]);

                var plate = MakePart(ring, new Vector3(0f, 0.002f, 0f), new Vector3(0.020f, 0.004f, 0.036f));
                var loop = MakePart(ring, new Vector3(0f, 0.010f, 0f), new Vector3(0.007f, 0.014f, 0.025f));
                markers[side].Add(plate);
                markers[side].Add(loop);
            }
        }

        var baseMat = markers[0][0].sharedMaterial;
        matNormal = MakeMat(baseMat, markerColor);
        matUsed = MakeMat(baseMat, markerUsed);
        matHighlight = MakeMat(baseMat, markerHighlight);
        RefreshMarkers();
    }

    // The full-size trailer gets the same rings (scaled up), tinted together with the mini ones.
    void Start()
    {
        if (markerRoot == null || TruckFrame.Instance == null) return;
        float ratio = TruckFrame.Instance.HalfWidth / HalfWidth;
        var twin = Instantiate(markerRoot.gameObject, TruckFrame.Instance.transform, false).transform;
        twin.name = "LashingPoints_Twin";
        twin.localPosition = Vector3.zero;
        twin.localRotation = Quaternion.identity;
        twin.localScale = Vector3.one * ratio;
        for (int side = 0; side < 2; side++)
            for (int i = 0; i < LashingZ.Count; i++)
            {
                var ring = twin.Find($"Lash_{(side == 0 ? "L" : "R")}{i:00}");
                twinMarkers[side].Add(ring.GetChild(0).GetComponent<Renderer>());
                twinMarkers[side].Add(ring.GetChild(1).GetComponent<Renderer>());
            }
        RefreshMarkers();
    }

    static Material MakeMat(Material src, Color c)
    {
        var m = new Material(src);
        if (m.HasProperty(BaseColorId)) m.SetColor(BaseColorId, c);
        if (m.HasProperty(ColorId)) m.SetColor(ColorId, c);
        return m;
    }

    void OnDestroy()
    {
        if (Mini == this) Mini = null;
        Destroy(matNormal); Destroy(matUsed); Destroy(matHighlight);
    }

    static Renderer MakePart(Transform parent, Vector3 pos, Vector3 scale)
    {
        var go = RuntimeMaterials.Primitive(PrimitiveType.Cube);
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = pos;
        go.transform.localScale = scale;
        var r = go.GetComponent<Renderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return r;
    }

    /// <summary>Local X of the rail on a side (0 = left/-X, 1 = right/+X).</summary>
    public float RailX(int side) => side == 0 ? -HalfWidth : HalfWidth;

    /// <summary>
    /// Re-tints the rail markers: used points orange, the (optional) previewed pair green.
    /// </summary>
    public void RefreshMarkers(int previewLeft = -1, int previewRight = -1)
    {
        if (matNormal == null) return;
        for (int side = 0; side < 2; side++)
        {
            int preview = side == 0 ? previewLeft : previewRight;
            for (int i = 0; i < LashingZ.Count; i++)
            {
                Material m = i == preview ? matHighlight
                           : MiniStrapRoll.IsLashingPointUsed(side, i, null) ? matUsed
                           : matNormal;
                markers[side][i * 2].sharedMaterial = m;
                markers[side][i * 2 + 1].sharedMaterial = m;
                if (twinMarkers[side].Count > i * 2 + 1)
                {
                    twinMarkers[side][i * 2].sharedMaterial = m;
                    twinMarkers[side][i * 2 + 1].sharedMaterial = m;
                }
            }
        }
    }
}
