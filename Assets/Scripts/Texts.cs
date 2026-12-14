using System.Collections.Generic;
using System.Globalization;
using System.IO;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.SceneManagement;

/// <summary>
/// All texts the player can read, loaded from a plain text file instead of the code:
///     Assets/StreamingAssets/Texts/de.txt   (German)
///     Assets/StreamingAssets/Texts/en.txt   (English)
/// "language" in config.json chooses the file. Both must have the same keys. Each line is "key = text"; lines starting with # are
/// comments, \n is a line break and {0}, {1}... are filled in by the game.
///
/// Use Texts.Get("key") or Texts.Get("key", value). A missing key shows up as [key].
/// Texts placed by hand in a scene are swapped on load through the "scene." keys.
/// </summary>
public static class Texts
{
    public const string DefaultLanguage = "de";

    public static string Language { get; private set; } = DefaultLanguage;

    /// <summary>Raised when a file has been read, so texts that are set only once can refresh.</summary>
    public static event System.Action Changed;

    static readonly Dictionary<string, string> table = new Dictionary<string, string>();
    static readonly HashSet<string> reported = new HashSet<string>();
    static CultureInfo culture = CultureInfo.InvariantCulture;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        // Static state survives between Play sessions when domain reload is off
        Changed = null;
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
        GameConfig.Load();   // first: it says which language
        string wanted = GameConfig.Current.language;
        if (!Load(wanted) && wanted != DefaultLanguage)
        {
            GameConfig.Problems.Add($"language '{wanted}' has no Texts/{wanted}.txt, using '{DefaultLanguage}'");
            Load(DefaultLanguage);
        }
    }

    /// <summary>Reads Texts/&lt;language&gt;.txt. The scene must wait for it, so this blocks for a moment.</summary>
    public static bool Load(string language)
    {
        string content = ReadFile("Texts/" + language + ".txt");
        if (content == null)
        {
            Debug.LogError($"Texts: could not read StreamingAssets/Texts/{language}.txt");
            return false;
        }

        Language = language;
        try { culture = CultureInfo.GetCultureInfo(language); }
        catch (CultureNotFoundException) { culture = CultureInfo.InvariantCulture; }

        table.Clear();
        reported.Clear();
        foreach (string raw in content.Split('\n'))
        {
            string line = raw.Trim().TrimStart('﻿');
            if (line.Length == 0 || line[0] == '#') continue;
            int eq = line.IndexOf('=');
            if (eq <= 0) { Debug.LogWarning($"Texts: no '=' in line \"{line}\" ({language}.txt)"); continue; }
            table[line.Substring(0, eq).Trim()] = line.Substring(eq + 1).Trim().Replace("\\n", "\n");
        }
        Changed?.Invoke();
        return true;
    }

    // On the headset StreamingAssets sits inside the APK and can only be read through a web request.
    /// <summary>Content of a file in StreamingAssets, or null.</summary>
    public static string ReadFile(string relative)
    {
        string path = Application.streamingAssetsPath + "/" + relative;
        if (!path.Contains("://")) return File.Exists(path) ? File.ReadAllText(path) : null;

        using (var req = UnityWebRequest.Get(path))
        {
            req.SendWebRequest();
            float giveUp = Time.realtimeSinceStartup + 5f;
            while (!req.isDone && Time.realtimeSinceStartup < giveUp) System.Threading.Thread.Sleep(1);
            return req.isDone && req.result == UnityWebRequest.Result.Success ? req.downloadHandler.text : null;
        }
    }

    public static bool Has(string key) => table.ContainsKey(key);

    public static string Get(string key)
    {
        if (table.TryGetValue(key, out string s)) return s;
        if (reported.Add(key)) Debug.LogWarning($"Texts: '{key}' is missing in {Language}.txt");
        return "[" + key + "]";
    }

    /// <summary>Same, with {0}, {1}... filled in. Numbers use the language's own format (1,2 in German).</summary>
    public static string Get(string key, params object[] args)
    {
        string s = Get(key);
        try { return string.Format(culture, s, args); }
        catch (System.FormatException)
        {
            if (reported.Add(key + "#format")) Debug.LogWarning($"Texts: '{key}' has a wrong {{number}} in {Language}.txt");
            return s;
        }
    }

    /// <summary>Display name of a cargo type; the name itself if the file has none.</summary>
    public static string Cargo(string id) => Has("cargo." + id) ? Get("cargo." + id) : id;

    // ---------- Texts placed in the scenes ----------

    // Scene texts keep their English wording in the scene; "scene.Play = Starten" replaces it.
    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        foreach (var root in scene.GetRootGameObjects())
            foreach (var tmp in root.GetComponentsInChildren<TMP_Text>(true))
            {
                string key = "scene." + StripTags(tmp.text);
                if (!Has(key)) continue;
                bool bold = tmp.text.Contains("<b>");
                tmp.text = bold ? "<b>" + Get(key) + "</b>" : Get(key);
            }
    }

    static string StripTags(string s) =>
        string.IsNullOrEmpty(s) ? "" : System.Text.RegularExpressions.Regex.Replace(s, "<[^>]*>", "").Trim();
}
