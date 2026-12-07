using System.Collections.Generic;
using UnityEngine;

public class StrapSpawner : MonoBehaviour
{
    public GameObject strapRollPrefab;
    public Transform supplyTable;
    public Vector3 tableOffset = new Vector3(-0.35f, 0.04f, 0f);

    [Header("Edge protectors")]
    public bool spawnEdgeProtectors = true;
    public Vector3 protectorOffset = new Vector3(-0.22f, 0f, 0f);

    [Header("Anti-slip mats")]
    public bool spawnAntiSlipMats = true;
    public Vector3 matOffset = new Vector3(0.5f, 0f, 0.25f);

    private MiniStrapRoll currentTableRoll;
    private EdgeProtector currentTableProtector;
    private AntiSlipMat currentTableMat;

    void Start()
    {
        if (supplyTable == null)
        {
            var found = GameObject.Find("SupplyTable");
            if (found != null) supplyTable = found.transform;
        }
        SpawnFreshRoll();
        SpawnFreshProtector();
        SpawnFreshMat();
    }

    Vector3 TableTop => supplyTable.position + Vector3.up * (supplyTable.lossyScale.y * 0.5f);
    float BedYaw => BedFrame.Mini != null ? BedFrame.Mini.Yaw : 0f;

    public void SpawnFreshRoll()
    {
        if (strapRollPrefab == null || supplyTable == null) return;

        Vector3 spawnPos = TableTop + supplyTable.TransformDirection(tableOffset);
        var go = Instantiate(strapRollPrefab, spawnPos, Quaternion.Euler(0f, BedYaw, 0f), transform);
        currentTableRoll = go.GetComponent<MiniStrapRoll>();
        if (currentTableRoll != null) currentTableRoll.spawner = this;
    }

    public void SpawnFreshProtector()
    {
        if (!spawnEdgeProtectors || supplyTable == null) return;

        // Rests on the table like an upside-down "L" (top flap flat, side flap hanging)
        Vector3 pos = TableTop + supplyTable.TransformDirection(protectorOffset)
                    + Vector3.up * EdgeProtector.Flap;
        currentTableProtector = EdgeProtector.Create(pos, Quaternion.Euler(0f, BedYaw, 0f), transform, this);
    }

    public void SpawnFreshMat()
    {
        if (!spawnAntiSlipMats || supplyTable == null) return;

        Vector3 pos = TableTop + supplyTable.TransformDirection(matOffset)
                    + Vector3.up * (AntiSlipMat.MiniSize.y * 0.5f + 0.001f);
        currentTableMat = AntiSlipMat.Create(pos, Quaternion.Euler(0f, BedYaw, 0f), transform, this);
    }

    public void NotifyMatTaken(AntiSlipMat taken)
    {
        if (taken == currentTableMat)
        {
            currentTableMat = null;
            SpawnFreshMat();
        }
    }

    public void NotifyRollTaken(MiniStrapRoll takenRoll)
    {
        if (takenRoll == currentTableRoll)
        {
            currentTableRoll = null;
            SpawnFreshRoll();
        }
    }

    public void NotifyProtectorTaken(EdgeProtector taken)
    {
        if (taken == currentTableProtector)
        {
            currentTableProtector = null;
            SpawnFreshProtector();
        }
    }

    public void ResetAllStraps()
    {
        // Copy first: destroying straps edits the static list
        foreach (var s in new List<MiniStrapRoll>(MiniStrapRoll.allStraps))
            if (s != null) Destroy(s.gameObject);

        foreach (var stray in FindObjectsByType<MiniStrapRoll>())
            if (stray != null) Destroy(stray.gameObject);

        foreach (var p in FindObjectsByType<EdgeProtector>())
            if (p != null) Destroy(p.gameObject);

        foreach (var m in FindObjectsByType<AntiSlipMat>())
            if (m != null) Destroy(m.gameObject);

        currentTableRoll = null;
        currentTableProtector = null;
        currentTableMat = null;
        SpawnFreshRoll();
        SpawnFreshProtector();
        SpawnFreshMat();
    }
}
