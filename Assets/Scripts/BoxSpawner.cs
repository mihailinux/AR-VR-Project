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
        int rows = Mathf.CeilToInt(boxes.Length / (float)columns);

        for (int i = 0; i < boxes.Length; i++)
        {
            int col = i % columns, row = i / columns;
            float dx = (col - (columns - 1) / 2f) * spacingX;
            float dz = (row - (rows - 1) / 2f) * spacingZ;
            float height = boxes[i].heightM * miniScale;

            // Columns and rows follow the table, so it can be turned in the scene
            Vector3 pos = top + supplyTable.TransformDirection(new Vector3(dx, 0f, dz))
                        + Vector3.up * (height * 0.5f + 0.005f);
            var go = Instantiate(boxPrefab, pos, Quaternion.Euler(0f, yaw, 0f), transform);
            go.name = boxes[i].id;
            go.GetComponent<CargoItem>().Configure(boxes[i].Size, boxes[i].massKg, ModelFor(boxes[i].id));
            spawned.Add(go);
        }
    }

    GameObject ModelFor(string id)
    {
        foreach (var t in types) if (t.label == id) return t.visualPrefab;
        return null;   // a plain box
    }
}