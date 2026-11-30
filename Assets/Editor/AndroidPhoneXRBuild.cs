using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Profile;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.XR.Management;

// Android and Quest share XR settings. Exclude the loaders only while building
// a phone player: disabling Initialize XR on Startup still includes native XR
// pre-initialization and the Quest offscreen-only display configuration.
[InitializeOnLoad]
public sealed class AndroidPhoneXRBuild : IPreprocessBuildWithReport, IPostprocessBuildWithReport
{
    const string BackupKey = "EchoesBelow.AndroidPhoneXRBuild.Loaders";

    [Serializable]
    sealed class Backup { public string[] paths; }

    public int callbackOrder => -10000;

    static AndroidPhoneXRBuild() => EditorApplication.update += RestoreWhenIdle;

    public void OnPreprocessBuild(BuildReport report)
    {
        if (report.summary.platform != BuildTarget.Android) return;
        Restore();
        var profile = BuildProfile.GetActiveBuildProfile();
        var defines = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android).Split(';')
            .Concat(profile != null ? profile.scriptingDefines ?? Array.Empty<string>() : Array.Empty<string>());
        if (defines.Contains("LABAGI_QUEST")) return;

        var manager = AndroidManager();
        if (manager == null || manager.activeLoaders.Count == 0) return;
        var paths = manager.activeLoaders.Select(AssetDatabase.GetAssetPath).ToArray();
        if (paths.Any(string.IsNullOrEmpty))
            throw new BuildFailedException("Cannot preserve the Android XR loader settings.");
        SessionState.SetString(BackupKey, JsonUtility.ToJson(new Backup { paths = paths }));
        if (!manager.TrySetLoaders(new List<XRLoader>()))
            throw new BuildFailedException("Cannot disable XR loaders for the Android phone build.");
    }

    public void OnPostprocessBuild(BuildReport report) => Restore();

    // Postprocess callbacks are skipped on build failures. Also recover after
    // a domain reload without leaving the shared Quest configuration disabled.
    static void RestoreWhenIdle()
    {
        if (!BuildPipeline.isBuildingPlayer && !EditorApplication.isCompiling) Restore();
    }

    static XRManagerSettings AndroidManager() =>
        XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android)?.Manager;

    static void Restore()
    {
        var json = SessionState.GetString(BackupKey, "");
        if (string.IsNullOrEmpty(json)) return;
        var manager = AndroidManager();
        var loaders = JsonUtility.FromJson<Backup>(json).paths
            .Select(AssetDatabase.LoadAssetAtPath<XRLoader>).ToList();
        if (manager == null || loaders.Any(loader => loader == null) || !manager.TrySetLoaders(loaders))
            throw new BuildFailedException("Cannot restore Android XR loaders after the phone build.");
        EditorUtility.SetDirty(manager);
        AssetDatabase.SaveAssetIfDirty(manager);
        SessionState.EraseString(BackupKey);
    }
}
