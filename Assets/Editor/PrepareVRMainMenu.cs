using System;
using System.Linq;
using Unity.XR.CoreUtils;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class PrepareVRMainMenu
{
    const string MenuPath = "Assets/Scenes/Main Menu.unity";
    const string GamePath = "Assets/Scenes/Test Scene.unity";
    const string RigPath = "Assets/Prefabs/VR/QuestMenuRig.prefab";

    [MenuItem("Tools/LABAGI/VR/Prepare Main Menu Startup", true)]
    static bool CanPrepare() => !EditorApplication.isPlayingOrWillChangePlaymode;

    [MenuItem("Tools/LABAGI/VR/Prepare Main Menu Startup")]
    public static void Prepare()
    {
        var previous = SceneManager.GetActiveScene();
        Scene menu = SceneManager.GetSceneByPath(MenuPath);
        bool openedMenu = !menu.isLoaded;
        if (openedMenu) menu = EditorSceneManager.OpenScene(MenuPath, OpenSceneMode.Additive);
        Scene game = SceneManager.GetSceneByPath(GamePath);
        bool openedGame = !game.isLoaded;
        GameObject scratch = null;
        try
        {
            if (menu.isDirty) throw new InvalidOperationException("Save Main Menu edits before preparing VR startup.");
            var startup = menu.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<VRMainMenuStartup>(true)).ToArray();
            if (startup.Length > 1) throw new InvalidOperationException("Multiple VR menu startups found.");
            if (startup.Length == 0)
            {
                if (openedGame) game = EditorSceneManager.OpenScene(GamePath, OpenSceneMode.Additive);
                var gates = game.GetRootGameObjects().Where(r => r.GetComponent<VRPlatformGate>() != null).ToArray();
                var origins = gates.SelectMany(r => r.GetComponentsInChildren<XROrigin>(true)).ToArray();
                if (origins.Length != 1) throw new InvalidOperationException("Expected one tested Quest rig in Test Scene.");
                scratch = UnityEngine.Object.Instantiate(origins[0].gameObject);
                scratch.name = "Quest Menu Rig";
                if (!AssetDatabase.IsValidFolder("Assets/Prefabs/VR")) AssetDatabase.CreateFolder("Assets/Prefabs", "VR");
                var prefab = PrefabUtility.SaveAsPrefabAsset(scratch, RigPath);
                UnityEngine.Object.DestroyImmediate(scratch);
                scratch = null;
                if (prefab == null) throw new InvalidOperationException("Could not save the Quest menu rig.");
                var group = new GameObject("VR Menu Startup (Quest only)", typeof(VRPlatformGate));
                SceneManager.MoveGameObjectToScene(group, menu);
                var rig = (GameObject)PrefabUtility.InstantiatePrefab(prefab, menu);
                rig.transform.SetParent(group.transform, false);
                rig.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                var bootstrap = group.AddComponent<VRMainMenuStartup>();
                var serialized = new SerializedObject(bootstrap);
                serialized.FindProperty("origin").objectReferenceValue = rig.GetComponent<XROrigin>();
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Undo.RegisterCreatedObjectUndo(group, "Prepare VR main menu startup");
                EditorSceneManager.MarkSceneDirty(menu);
                if (!EditorSceneManager.SaveScene(menu)) throw new InvalidOperationException("Could not save Main Menu.");
            }
            var profile = AssetDatabase.LoadAssetAtPath<BuildProfile>("Assets/Settings/Build Profiles/Quest 2 VR.asset");
            if (profile == null) throw new InvalidOperationException("Quest build profile is missing.");
            profile.overrideGlobalScenes = true;
            profile.scenes = new[] { MenuPath, GamePath, "Assets/Scenes/VR_Test.unity" }
                .Select(p => new EditorBuildSettingsScene(p, true)).ToArray();
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssetIfDirty(profile);
            Debug.Log("[VR] Main Menu is now the first Quest scene, with a gated startup rig. Desktop menu is unchanged. Build and Run to test a cold launch.");
        }
        finally
        {
            if (scratch != null) UnityEngine.Object.DestroyImmediate(scratch);
            if (previous.isLoaded) SceneManager.SetActiveScene(previous);
            if (openedMenu && menu.isLoaded) EditorSceneManager.CloseScene(menu, true);
            if (openedGame && game.isLoaded) EditorSceneManager.CloseScene(game, true);
        }
    }
}
