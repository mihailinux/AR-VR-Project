using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// One-click APK build for the Meta Quest 2 / 3.
/// Menu: Build > Build Quest APK. Output: Builds/LoadSecuring.apk (next to the Assets folder).
/// Also callable without opening the editor:
///   Unity.exe -batchmode -quit -projectPath [project] -buildTarget Android -executeMethod BuildApk.Build
/// </summary>
public static class BuildApk
{
    public const string OutputPath = "Builds/LoadSecuring.apk";

    // The Quest 2 runs Android 12L (API 32). An APK that asks for a newer Android refuses to install,
    // so the minimum must stay at or below 32. 29 is the lowest level Meta supports.
    const int QuestMinSdk = 29;

    [MenuItem("Build/Build Quest APK")]
    public static void Build()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
        {
            Fail("Android Build Support is not installed for this Unity version. " +
                 "Add it in Unity Hub: Installs > (this version) > Add modules > Android Build Support, " +
                 "with OpenJDK and Android SDK & NDK Tools ticked.");
            return;
        }

        PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)QuestMinSdk;
        PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        EditorUserBuildSettings.buildAppBundle = false;   // a plain .apk, not a Play Store .aab

        string[] scenes = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
        if (scenes.Length == 0) { Fail("No scenes are enabled in the build list."); return; }

        Directory.CreateDirectory(Path.GetDirectoryName(OutputPath));
        var options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = OutputPath,
            target = BuildTarget.Android,
            targetGroup = BuildTargetGroup.Android,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;
        if (summary.result == BuildResult.Succeeded)
        {
            Debug.Log($"[BuildApk] OK: {Path.GetFullPath(OutputPath)} ({summary.totalSize / (1024f * 1024f):0.0} MB, {summary.totalTime.TotalMinutes:0.0} min)");
            if (!Application.isBatchMode) EditorUtility.RevealInFinder(OutputPath);
        }
        else
        {
            Fail($"Build {summary.result}: {summary.totalErrors} error(s). See the Console.");
        }
    }

    static void Fail(string message)
    {
        Debug.LogError("[BuildApk] " + message);
        if (Application.isBatchMode) EditorApplication.Exit(1);
        else EditorUtility.DisplayDialog("Build Quest APK", message, "OK");
    }
}

/// <summary>
/// Removes the XR Device Simulator / XR Interaction Simulator from every scene while building.
/// They stay in the scenes for testing in the editor with mouse and keyboard, but in a headset
/// build they take over the controllers, so they must not ship.
/// </summary>
public class StripSimulatorsFromBuild : IProcessSceneWithReport
{
    public int callbackOrder => 0;

    public void OnProcessScene(Scene scene, BuildReport report)
    {
        if (report == null) return;   // entering Play mode in the editor: keep the simulator

        foreach (GameObject root in scene.GetRootGameObjects())
            foreach (MonoBehaviour mb in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (mb == null) continue;
                string type = mb.GetType().Name;
                if (type != "XRDeviceSimulator" && type != "XRInteractionSimulator") continue;
                Debug.Log($"[BuildApk] Removed '{mb.gameObject.name}' from {scene.name} for the build");
                Object.DestroyImmediate(mb.gameObject);
            }
    }
}
