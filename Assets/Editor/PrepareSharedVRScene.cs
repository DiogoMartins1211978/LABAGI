using System;
using System.IO;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// Run in Unity so prefab references and scene ownership are remapped by Unity.
public static class PrepareSharedVRScene
{
    const string Target = "Assets/Scenes/Test Scene.unity";
    const string Source = "Assets/Scenes/VR_Test.unity";
    const string Profile = "Assets/Settings/Build Profiles/Quest 2 VR.asset";

    [MenuItem("Tools/LABAGI/VR/Prepare Shared Test Scene", true)]
    static bool CanPrepare() => !EditorApplication.isPlayingOrWillChangePlaymode;

    [MenuItem("Tools/LABAGI/VR/Prepare Shared Test Scene")]
    public static void Prepare()
    {
        Scene target = SceneManager.GetSceneByPath(Target);
        if (!target.isLoaded) target = EditorSceneManager.OpenScene(Target, OpenSceneMode.Additive);
        if (target.isDirty)
        {
            Debug.LogError("[VR Migration] Save your current Test Scene edits first, then run Prepare Shared Test Scene again.");
            return;
        }
        var roots = target.GetRootGameObjects();
        var gates = roots.SelectMany(r => r.GetComponentsInChildren<VRPlatformGate>(true)).ToArray();
        if (gates.Length > 0)
        {
            if (gates.Length != 1 || roots.Sum(r => r.GetComponentsInChildren<VRRoomRig>(true).Length) != 1)
                throw new InvalidOperationException("[VR Migration] Resolve duplicate VR setups before continuing.");
            ConfigureQuestProfile();
            Selection.activeGameObject = gates[0].gameObject;
            Debug.Log("[VR Migration] Shared VR setup already exists. Quest profile refreshed; no duplicate created.");
            return;
        }
        if (roots.Any(r => r.GetComponentInChildren<VRRoomRig>(true) != null))
            throw new InvalidOperationException("[VR Migration] An ungated VRRoomRig already exists in Test Scene. Resolve it before migrating.");
        var players = roots.SelectMany(r => r.GetComponentsInChildren<PlayerNodeMover>(true)).ToArray();
        if (players.Length != 1) throw new InvalidOperationException("[VR Migration] Expected exactly one scene PlayerNodeMover.");

        Scene source = SceneManager.GetSceneByPath(Source);
        bool openedSource = !source.isLoaded;
        if (openedSource) source = EditorSceneManager.OpenScene(Source, OpenSceneMode.Additive);
        GameObject group = null;
        try
        {
            var bridges = source.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<VRRoomRig>(true)).ToArray();
            if (bridges.Length != 1) throw new InvalidOperationException("[VR Migration] VR_Test must contain exactly one working VRRoomRig.");
            var sourceBridge = bridges[0];
            var serializedSource = new SerializedObject(sourceBridge);
            var sourceOrigin = serializedSource.FindProperty("origin").objectReferenceValue as XROrigin;
            if (sourceOrigin == null) throw new InvalidOperationException("[VR Migration] VR_Test's XR Origin reference is missing.");

            group = new GameObject("VR Shared Setup (Quest only)", typeof(VRPlatformGate));
            SceneManager.MoveGameObjectToScene(group, target);
            var setup = Object.Instantiate(sourceBridge.gameObject);
            setup.name = "VRSetup";
            SceneManager.MoveGameObjectToScene(setup, target);
            setup.transform.SetParent(group.transform, true);

            var clonedOrigin = setup.GetComponentInChildren<XROrigin>(true);
            if (clonedOrigin == null)
            {
                var rig = Object.Instantiate(sourceOrigin.gameObject);
                rig.name = "XR Origin (Shared Quest Rig)";
                SceneManager.MoveGameObjectToScene(rig, target);
                rig.transform.SetParent(group.transform, true);
                clonedOrigin = rig.GetComponent<XROrigin>();
            }
            var bridge = setup.GetComponent<VRRoomRig>();
            var serializedBridge = new SerializedObject(bridge);
            serializedBridge.FindProperty("player").objectReferenceValue = players[0];
            serializedBridge.FindProperty("origin").objectReferenceValue = clonedOrigin;
            serializedBridge.ApplyModifiedPropertiesWithoutUndo();
            if (setup.GetComponent<VRSceneStartup>() == null) setup.AddComponent<VRSceneStartup>();
            setup.SetActive(true);
            clonedOrigin.gameObject.SetActive(true);
            Undo.RegisterCreatedObjectUndo(group, "Prepare shared Quest scene");
            EditorSceneManager.MarkSceneDirty(target);
            if (!EditorSceneManager.SaveScene(target)) throw new IOException("Could not save shared Test Scene.");
            group = null; // The saved setup now belongs to the user.
            ConfigureQuestProfile();
            SceneManager.SetActiveScene(target);
            Selection.activeGameObject = target.GetRootGameObjects().First(r => r.GetComponent<VRPlatformGate>() != null);
            Debug.Log("[VR Migration] Ready. Test Scene has one Quest-gated rig. Editor/desktop/ordinary Android keep desktop controls. Build Quest 2 VR and start a new slot to test.");
        }
        finally
        {
            if (group != null) Object.DestroyImmediate(group);
            if (openedSource && source.isLoaded) EditorSceneManager.CloseScene(source, true);
        }
    }

    static void ConfigureQuestProfile()
    {
        var profile = AssetDatabase.LoadAssetAtPath<BuildProfile>(Profile);
        if (profile == null) throw new InvalidOperationException("[VR Migration] Quest 2 VR build profile is missing.");
        profile.overrideGlobalScenes = true;
        // Keep gameplay first until the menu's Quest bootstrap has been prepared.
        bool menuReady = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/VR/QuestMenuRig.prefab") != null;
        profile.scenes = (menuReady ? new[] { "Assets/Scenes/Main Menu.unity", Target, Source }
            : new[] { Target, "Assets/Scenes/Main Menu.unity", Source })
            .Select(path => new EditorBuildSettingsScene(path, true)).ToArray();
        profile.scriptingDefines = (profile.scriptingDefines ?? Array.Empty<string>())
            .Concat(new[] { "LABAGI_QUEST" }).Distinct().ToArray();
        var serialized = new SerializedObject(profile);
        var enabled = serialized.FindProperty("m_HasScriptingDefines");
        if (enabled != null) { enabled.boolValue = true; serialized.ApplyModifiedPropertiesWithoutUndo(); }
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssetIfDirty(profile);
    }
}
