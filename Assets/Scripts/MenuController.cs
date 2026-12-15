using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class MenuController : MonoBehaviour
{
    [SerializeField] GameObject panelMain;
    [SerializeField] GameObject panelLevels;
    [SerializeField] GameObject panelSettings;
    [SerializeField] TMP_Text randomBoxesLabel;
    [SerializeField] string gameSceneName = "SampleScene";   // change to your scene name

    static readonly Color ChosenColor = new Color(0.12f, 0.42f, 0.85f);
    static readonly Color TextColor = new Color(0.196f, 0.196f, 0.196f);

    void Start()
    {
        // The modes go above the levels: a level starts right away, so the mode has to be picked first
        for (int i = 0; i < 3; i++)
        {
            var b = panelLevels.transform.Find((Phase)i + " Button");
            if (b != null) b.SetSiblingIndex(i);
        }
        RefreshPhase();
    }

    void OnEnable() => Texts.Changed += RefreshPhase;
    void OnDisable() => Texts.Changed -= RefreshPhase;

    /// <summary>Shows which mode is on: its button is blue, and Play names it.</summary>
    void RefreshPhase()
    {
        for (int i = 0; i < 3; i++)
        {
            bool chosen = (int)SessionState.Phase == i;
            var b = panelLevels.transform.Find((Phase)i + " Button");
            if (b == null) continue;
            b.GetComponent<Image>().color = chosen ? ChosenColor : Color.white;
            var label = b.GetComponentInChildren<TMP_Text>(true);
            label.text = PhaseText(i);
            label.color = chosen ? Color.white : TextColor;
        }
        var play = panelMain.transform.Find("Play Button");
        if (play != null) play.GetComponentInChildren<TMP_Text>(true).text = Texts.Get("menu.play", PhaseText((int)SessionState.Phase));
    }

    static string PhaseText(int phase) => Texts.Get("menu.mode." + ((Phase)phase).ToString().ToLowerInvariant());

    public void ShowMain()     => Show(panelMain);
    public void ShowLevels()   => Show(panelLevels);
    public void ShowSettings() { Show(panelSettings); RefreshSettings(); }

    void Show(GameObject panel)
    {
        panelMain.SetActive(panel == panelMain);
        panelLevels.SetActive(panel == panelLevels);
        panelSettings.SetActive(panel == panelSettings);
    }

    public void ToggleRandomBoxes()
    {
        SessionState.RandomBoxes = !SessionState.RandomBoxes;
        RefreshSettings();
    }

    void RefreshSettings() =>
        randomBoxesLabel.text = Texts.Get(SessionState.RandomBoxes ? "menu.randomboxes.on" : "menu.randomboxes.off");

    public void SetPhase(int phase) { SessionState.Phase = (Phase)phase; RefreshPhase(); }

    public void StartLevel(int level)
    {
        SessionState.Level = level;
        ScreenFade.Instance.LoadScene(gameSceneName);
    }

    public void Play() => StartLevel(1);

    public void Quit() => Application.Quit();
}