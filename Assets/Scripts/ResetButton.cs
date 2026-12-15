using UnityEngine;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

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

    void OnEnable() { inter.activated.AddListener(OnPressed); }
    void OnDisable() { inter.activated.RemoveListener(OnPressed); }

    // Trigger while touching or pointing at the button (grip does nothing)
    void OnPressed(ActivateEventArgs args)
    {
        if (args.interactorObject is XRBaseInputInteractor input) input.SendHapticImpulse(0.5f, 0.05f);
        if (spawner != null) spawner.SpawnAll();
        if (strapSpawner != null) strapSpawner.ResetAllStraps();
        if (CargoManifestBoard.Instance != null) CargoManifestBoard.Instance.HideResults();
        if (TaskTablet.Instance != null) TaskTablet.Instance.ComeToPlayer();
    }
}