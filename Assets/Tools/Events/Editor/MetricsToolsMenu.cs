using System.IO;
using UnityEditor;
using UnityEngine;

namespace Tools.Events.Editor
{
    public static class MetricsToolsMenu
    {
        [MenuItem("Tools/Metrics/Open Analysis Tools")]
        static void OpenAnalysis() => EditorUtility.RevealInFinder(Path.GetFullPath(Path.Combine(Application.dataPath, "../Tools/Metrics")));

        [MenuItem("Tools/Metrics/Open Recordings")]
        static void OpenRecordings()
        {
            var path = Path.Combine(Application.persistentDataPath, "Metrics");
            Directory.CreateDirectory(path);
            EditorUtility.RevealInFinder(path);
        }
    }
}
