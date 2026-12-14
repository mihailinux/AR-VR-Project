using TMPro;
using UnityEngine;

public class MenuController : MonoBehaviour
{
    [SerializeField] GameObject panelMain;
    [SerializeField] GameObject panelLevels;
    [SerializeField] GameObject panelSettings;
    [SerializeField] TMP_Text randomBoxesLabel;
    [SerializeField] string gameSceneName = "SampleScene";   // change to your scene name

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

    public void SetPhase(int phase) => SessionState.Phase = (Phase)phase;

    public void StartLevel(int level)
    {
        SessionState.Level = level;
        ScreenFade.Instance.LoadScene(gameSceneName);
    }

    public void Play() => StartLevel(1);

    public void Quit() => Application.Quit();
}