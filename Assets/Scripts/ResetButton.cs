using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;

[RequireComponent(typeof(XRSimpleInteractable))]
public class ResetButton : MonoBehaviour
{
    public BoxSpawner spawner;
    public StrapSpawner strapSpawner;
    XRSimpleInteractable inter;

    void Awake()
    {
        inter = GetComponent<XRSimpleInteractable>();
        if (spawner == null) spawner = FindAnyObjectByType<BoxSpawner>();
        if (strapSpawner == null) strapSpawner = FindAnyObjectByType<StrapSpawner>();

        // Red, so it reads as a button and not part of the stand
        var r = GetComponent<Renderer>();
        if (r != null)
        {
            var block = new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetColor("_BaseColor", new Color(0.85f, 0.15f, 0.12f));
            block.SetColor("_Color", new Color(0.85f, 0.15f, 0.12f));
            r.SetPropertyBlock(block);
        }
    }

    void OnEnable() { inter.selectEntered.AddListener(OnPressed); }
    void OnDisable() { inter.selectEntered.RemoveListener(OnPressed); }

    void OnPressed(SelectEnterEventArgs args)
    {
        if (spawner != null) spawner.SpawnAll();
        if (strapSpawner != null) strapSpawner.ResetAllStraps();
        if (CargoManifestBoard.Instance != null) CargoManifestBoard.Instance.HideResults();
    }
}