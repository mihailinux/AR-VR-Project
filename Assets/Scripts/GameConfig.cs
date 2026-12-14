using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// All game values (box sizes, weights, strap forces, friction...), read from a file so they can be
/// changed without a new build: Assets/StreamingAssets/Config/config.json. Fields: docs/CONFIG.md.
///
/// On the headset that file sits inside the APK, where nobody can edit it. So the first start copies it
/// to the app's own folder (Android/data/[package]/files/config.json) and the game reads the copy.
/// A file that can't be read, or a value that makes no sense, falls back to the default and is
/// listed in <see cref="Problems"/>.
/// </summary>
[Serializable]
public class GameConfig
{
    [Serializable]
    public class Box
    {
        public string id = "";
        public float widthM, heightM, lengthM;
        public float massKg;
        public float maxTopLoadKg;
        public bool thisWayUp, fragile, noStack;

        public Vector3 Size => new Vector3(widthM, heightM, lengthM);
    }

    [Serializable]
    public class Strap
    {
        public float maxForceDaN = 500f;
        public float forcePerStrokeDaN = 100f;
        public float minForceDaN = 50f;    // below this a strap counts as not tightened
        public float goodForceDaN = 200f;  // from here on the force is shown in green
    }

    [Serializable] public class Mat { public float minCoverage = 0.35f; }
    [Serializable] public class FormFit { public float maxGapM = 0.08f; }
    [Serializable] public class Friction { public float withoutMat = 0.3f, withMat = 0.6f; }
    [Serializable] public class Curve { public float speedKmh = 50f, radiusM = 30f; }

    public int version = 1;
    public string language = Texts.DefaultLanguage;   // file name in StreamingAssets/Texts: "de" or "en"
    public Box[] boxes = DefaultBoxes();
    public Strap strap = new Strap();
    public Mat mat = new Mat();
    public FormFit formFit = new FormFit();
    public Friction friction = new Friction();   // friction and curve: not used yet, for the drive test
    public Curve curve = new Curve();

    const string FileName = "config.json";
    const int MaxBoxes = 6;   // places on the supply table

    static GameConfig current;

    /// <summary>The values in use.</summary>
    public static GameConfig Current
    {
        get { if (current == null) Load(); return current; }
    }

    /// <summary>What was wrong with the file (empty when all is fine).</summary>
    public static readonly List<string> Problems = new List<string>();

    // ---------- Loading ----------

    /// <summary>Reads the file again. Called by Texts at every start, before the first scene loads.</summary>
    public static void Load()
    {
        Problems.Clear();
        string shipped = Texts.ReadFile("Config/" + FileName);
        string content = Application.platform == RuntimePlatform.Android ? DeviceCopy(shipped) : shipped;

        current = Parse(content);
        if (current == null && content != shipped) current = Parse(shipped);
        if (current == null) current = new GameConfig();
        current.Check();

        foreach (string p in Problems) Debug.LogWarning("GameConfig: " + p);
    }

    /// <summary>Reads one file's content. Null (and an entry in Problems) when it isn't valid JSON.</summary>
    public static GameConfig Parse(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) { Problems.Add(FileName + " is missing or empty"); return null; }
        try { return JsonUtility.FromJson<GameConfig>(json); }
        catch (ArgumentException e) { Problems.Add($"{FileName} is not valid JSON: {e.Message}"); return null; }
    }

    // The editable copy on the headset. A newer version in the APK replaces it; the old one is kept.
    static string DeviceCopy(string shipped)
    {
        string path = Path.Combine(Application.persistentDataPath, FileName);
        try
        {
            if (File.Exists(path))
            {
                string own = File.ReadAllText(path);
                if (VersionOf(own) >= VersionOf(shipped)) return own;
                File.Copy(path, Path.Combine(Application.persistentDataPath, "config_old.json"), true);
            }
            if (shipped != null) File.WriteAllText(path, shipped);
        }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
        {
            Problems.Add($"could not use {path}: {e.Message}");
        }
        return shipped;
    }

    [Serializable] class VersionOnly { public int version; }

    // A copy that can't be read counts as newest, so someone's edits are never replaced because of a typo
    static int VersionOf(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return 0;
        try { return JsonUtility.FromJson<VersionOnly>(json).version; }
        catch (ArgumentException) { return int.MaxValue; }
    }

    // ---------- Checking ----------

    /// <summary>Replaces values the game can't work with by their defaults.</summary>
    public void Check()
    {
        var good = new List<Box>();
        foreach (var b in boxes ?? new Box[0])
        {
            if (string.IsNullOrEmpty(b.id)) Problems.Add("a box has no id and was left out");
            else if (!(InRange(b.widthM, 0.1f, 2.4f) && InRange(b.lengthM, 0.1f, 2.4f) && InRange(b.heightM, 0.1f, 2.5f)))
                Problems.Add($"box '{b.id}' was left out: width and length must be 0.1 to 2.4 m, height 0.1 to 2.5 m");
            else if (!InRange(b.massKg, 0.1f, 20000f))
                Problems.Add($"box '{b.id}' was left out: massKg must be above 0");
            else if (good.Count == MaxBoxes) Problems.Add($"box '{b.id}' was left out: the table only holds {MaxBoxes}");
            else good.Add(b);
        }
        if (good.Count == 0) { Problems.Add("no usable boxes, using the built-in ones"); good.AddRange(DefaultBoxes()); }
        boxes = good.ToArray();

        var s = new Strap();
        Fix(ref strap.maxForceDaN, 1f, 10000f, s.maxForceDaN, "strap.maxForceDaN");
        Fix(ref strap.forcePerStrokeDaN, 1f, 10000f, s.forcePerStrokeDaN, "strap.forcePerStrokeDaN");
        Fix(ref strap.minForceDaN, 0f, strap.maxForceDaN, Mathf.Min(s.minForceDaN, strap.maxForceDaN), "strap.minForceDaN");
        Fix(ref strap.goodForceDaN, 0f, 10000f, s.goodForceDaN, "strap.goodForceDaN");
        Fix(ref mat.minCoverage, 0.01f, 1f, new Mat().minCoverage, "mat.minCoverage");
        Fix(ref formFit.maxGapM, 0f, 1f, new FormFit().maxGapM, "formFit.maxGapM");
        Fix(ref friction.withoutMat, 0.01f, 2f, new Friction().withoutMat, "friction.withoutMat");
        Fix(ref friction.withMat, 0.01f, 2f, new Friction().withMat, "friction.withMat");
        Fix(ref curve.speedKmh, 1f, 200f, new Curve().speedKmh, "curve.speedKmh");
        Fix(ref curve.radiusM, 1f, 1000f, new Curve().radiusM, "curve.radiusM");
    }

    static bool InRange(float v, float min, float max) => v >= min && v <= max;

    static void Fix(ref float v, float min, float max, float fallback, string field)
    {
        if (InRange(v, min, max)) return;
        Problems.Add($"{field} = {v} is not between {min} and {max}, using {fallback}");
        v = fallback;
    }

    /// <summary>The box type with this id, or null.</summary>
    public Box FindBox(string id) => Array.Find(boxes, b => b.id == id);

    // Only used when the file can't be read
    static Box[] DefaultBoxes() => new[]
    {
        new Box { id = "Palette Kartons", widthM = 0.8f, heightM = 1.0f, lengthM = 1.2f, massKg = 600f, maxTopLoadKg = 400f, thisWayUp = true },
        new Box { id = "Holzkiste", widthM = 0.8f, heightM = 0.9f, lengthM = 1.2f, massKg = 850f, maxTopLoadKg = 1000f, thisWayUp = true },
        new Box { id = "Hohe Kiste", widthM = 0.6f, heightM = 1.6f, lengthM = 0.8f, massKg = 300f, thisWayUp = true, noStack = true },
        new Box { id = "Gitterbox", widthM = 1.0f, heightM = 1.0f, lengthM = 1.2f, massKg = 400f, maxTopLoadKg = 1500f },
        new Box { id = "Karton mittel", widthM = 0.4f, heightM = 0.4f, lengthM = 0.6f, massKg = 20f, thisWayUp = true, fragile = true },
    };
}
