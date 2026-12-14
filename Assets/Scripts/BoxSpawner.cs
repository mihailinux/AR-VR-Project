using System.Collections.Generic;
using UnityEngine;

public class BoxSpawner : MonoBehaviour
{
    [System.Serializable]
    public class BoxType
    {
        public string label;              // same as the box's id in config.json
        public GameObject visualPrefab;   // optional model (e.g. from Free Stylized Cargo Props Pack)
    }

    public GameObject boxPrefab;      // the Cargo_Box prefab
    public Transform supplyTable;     // the SupplyTable cube
    public int columns = 3;
    public float spacingX = 0.5f;
    public float spacingZ = 0.6f;

    [Tooltip("Only the models. Which boxes there are, their sizes and weights: StreamingAssets/Config/config.json")]
    public BoxType[] types = new BoxType[0];

    // Random layout (menu: Settings)
    const float EdgeMargin = 0.03f;   // free strip along the table edge
    const float BoxGap = 0.05f;       // room for a hand between two boxes
    const float MaxTwist = 20f;       // how crooked a box may stand

    /// <summary>Where a box stands on the table: centre and turn in the table's own directions, in metres.</summary>
    struct Spot { public Vector2 pos; public float yaw; public Vector2 half; }

    readonly List<GameObject> spawned = new List<GameObject>();

    void Start() { SpawnAll(); }

    public void SpawnAll()
    {
        // Deactivate first: Destroy is deferred to the end of the frame, and the new boxes
        // spawn in the same spots, so the old ones would otherwise shove them for one frame.
        foreach (var g in spawned) if (g != null) { g.SetActive(false); Destroy(g); }
        spawned.Clear();

        float miniScale = boxPrefab.GetComponent<CargoItem>().miniScale;
        Vector3 top = supplyTable.position + Vector3.up * (supplyTable.lossyScale.y * 0.5f);
        float yaw = BedFrame.Mini != null ? BedFrame.Mini.Yaw : 0f;
        var boxes = GameConfig.Current.boxes;
        Spot[] random = SessionState.RandomBoxes ? RandomLayout(boxes, miniScale) : null;
        int rows = Mathf.CeilToInt(boxes.Length / (float)columns);

        for (int i = 0; i < boxes.Length; i++)
        {
            int col = i % columns, row = i / columns;
            float dx = (col - (columns - 1) / 2f) * spacingX;
            float dz = (row - (rows - 1) / 2f) * spacingZ;
            float turn = yaw;
            if (random != null)
            {
                dx = random[i].pos.x;
                dz = random[i].pos.y;
                turn = supplyTable.eulerAngles.y + random[i].yaw;
            }
            float height = boxes[i].heightM * miniScale;

            // Columns and rows follow the table, so it can be turned in the scene
            Vector3 pos = top + supplyTable.TransformDirection(new Vector3(dx, 0f, dz))
                        + Vector3.up * (height * 0.5f + 0.005f);
            var go = Instantiate(boxPrefab, pos, Quaternion.Euler(0f, turn, 0f), transform);
            go.name = boxes[i].id;
            go.GetComponent<CargoItem>().Configure(boxes[i].Size, boxes[i].massKg, ModelFor(boxes[i].id));
            spawned.Add(go);
        }
    }

    // Tries random spots until no two boxes touch. The biggest go first, they are the hardest to fit.
    // Null if the boxes don't fit on the table: then the fixed grid is used.
    Spot[] RandomLayout(GameConfig.Box[] boxes, float miniScale)
    {
        Vector2 table = new Vector2(supplyTable.lossyScale.x, supplyTable.lossyScale.z) * 0.5f;
        var order = new List<int>();
        for (int i = 0; i < boxes.Length; i++) order.Add(i);
        order.Sort((a, b) => (boxes[b].widthM * boxes[b].lengthM).CompareTo(boxes[a].widthM * boxes[a].lengthM));

        // One extra spot at the end: the strap, mat and edge protector on the table
        var spots = new Spot[boxes.Length + 1];
        var tools = FindAnyObjectByType<StrapSpawner>();
        bool keepTools = tools != null && tools.supplyTable == supplyTable;
        if (keepTools) spots[boxes.Length] = new Spot { pos = tools.ToolArea.center, half = tools.ToolArea.size * 0.5f };

        for (int attempt = 0; attempt < 100; attempt++)
        {
            int placed = 0;
            while (placed < order.Count && TryPlace(boxes[order[placed]], order, placed, spots, keepTools, table, miniScale)) placed++;
            if (placed == order.Count) return spots;
        }
        Debug.LogWarning("BoxSpawner: no random layout found, the boxes may be too big for the table. Using the grid.");
        return null;
    }

    static bool TryPlace(GameConfig.Box box, List<int> order, int placed, Spot[] spots, bool keepTools, Vector2 table, float miniScale)
    {
        for (int i = 0; i < 60; i++)
        {
            var s = new Spot
            {
                half = new Vector2(box.widthM, box.lengthM) * (miniScale * 0.5f),
                yaw = Random.Range(0, 4) * 90f + Random.Range(-MaxTwist, MaxTwist),
            };
            float roomX = table.x - EdgeMargin - Reach(s, Vector2.right);
            float roomZ = table.y - EdgeMargin - Reach(s, Vector2.up);
            if (roomX < 0f || roomZ < 0f) continue;
            s.pos = new Vector2(Random.Range(-roomX, roomX), Random.Range(-roomZ, roomZ));

            bool free = !keepTools || Apart(s, spots[spots.Length - 1]);
            for (int k = 0; k < placed && free; k++) free = Apart(s, spots[order[k]]);
            if (!free) continue;
            spots[order[placed]] = s;
            return true;
        }
        return false;
    }

    // The box's own side directions on the table (Unity turns clockwise seen from above)
    static Vector2 Side(Spot s) { float r = s.yaw * Mathf.Deg2Rad; return new Vector2(Mathf.Cos(r), -Mathf.Sin(r)); }
    static Vector2 Front(Spot s) { float r = s.yaw * Mathf.Deg2Rad; return new Vector2(Mathf.Sin(r), Mathf.Cos(r)); }

    // How far the box reaches from its centre in a direction
    static float Reach(Spot s, Vector2 dir) =>
        Mathf.Abs(Vector2.Dot(Side(s), dir)) * s.half.x + Mathf.Abs(Vector2.Dot(Front(s), dir)) * s.half.y;

    // Two turned rectangles are apart if one of their side directions shows a gap between them
    static bool Apart(Spot a, Spot b)
    {
        foreach (var dir in new[] { Side(a), Front(a), Side(b), Front(b) })
            if (Mathf.Abs(Vector2.Dot(a.pos - b.pos, dir)) >= Reach(a, dir) + Reach(b, dir) + BoxGap) return true;
        return false;
    }

    GameObject ModelFor(string id)
    {
        foreach (var t in types) if (t.label == id) return t.visualPrefab;
        return null;   // a plain box
    }
}