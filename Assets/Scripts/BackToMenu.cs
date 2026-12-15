using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Interaction.Toolkit;
using UnityEngine.XR.Interaction.Toolkit.Interactables;
using UnityEngine.XR.Interaction.Toolkit.Interactors;

/// <summary>
/// Button that goes back to the main menu. Needs two trigger presses, because leaving loses the
/// load: after the first press the label asks for a second one for a few seconds.
/// </summary>
[RequireComponent(typeof(XRSimpleInteractable))]
public class BackToMenu : MonoBehaviour
{
    [SerializeField] string menuSceneName = "MainMenu";
    [SerializeField] TMP_Text label;
    [SerializeField] float confirmSeconds = 3f;

    static readonly Color ButtonColor = new Color(0.12f, 0.35f, 0.75f);

    XRSimpleInteractable inter;
    string normalText;
    Coroutine asking;
    bool leaving;

    void Awake()
    {
        inter = GetComponent<XRSimpleInteractable>();
        var r = GetComponent<Renderer>();
        if (r == null) return;
        var block = new MaterialPropertyBlock();
        block.SetColor("_BaseColor", ButtonColor);
        block.SetColor("_Color", ButtonColor);
        r.SetPropertyBlock(block);
    }

    void OnEnable() { inter.activated.AddListener(OnPressed); }
    void OnDisable() { inter.activated.RemoveListener(OnPressed); }

    // Trigger while touching or pointing at the button, like the reset button
    void OnPressed(ActivateEventArgs args)
    {
        if (leaving) return;
        if (args.interactorObject is XRBaseInputInteractor input) input.SendHapticImpulse(0.5f, 0.05f);
        Sfx.Play(Sfx.Kind.UiTick, transform.position, 0.7f);

        if (asking == null) { asking = StartCoroutine(AskAgain()); return; }

        leaving = true;
        if (ScreenFade.Instance != null) ScreenFade.Instance.LoadScene(menuSceneName);
        else SceneManager.LoadScene(menuSceneName);
    }

    IEnumerator AskAgain()
    {
        if (label != null)
        {
            normalText = label.text;
            label.text = "<b>" + Texts.Get("menu.back.confirm") + "</b>";
        }
        yield return new WaitForSeconds(confirmSeconds);
        if (leaving) yield break;
        if (label != null) label.text = normalText;
        asking = null;
    }
}
