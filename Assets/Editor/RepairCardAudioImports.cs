using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Resolve the existing GUIDs rather than guessing replacement sounds by name.
public static class RepairCardAudioImports
{
    const string Folder = "Assets/Audio/Card Effects";
    static readonly Regex References = new Regex(@"(?m)^  (cardSound|shinySound): \{fileID: -?\d+, guid: (\w+), type: \d+\}");

    static string[] CardPaths() => AssetDatabase.FindAssets("t:CardData")
        .Select(AssetDatabase.GUIDToAssetPath).Where(p => p.EndsWith(".asset", StringComparison.OrdinalIgnoreCase)).ToArray();

    [MenuItem("Tools/LABAGI/Audio/Repair Card Audio Imports", true)]
    static bool CanRepair() => !EditorApplication.isPlayingOrWillChangePlaymode;

    [MenuItem("Tools/LABAGI/Audio/Repair Card Audio Imports")]
    public static void Repair()
    {
        // Snapshot GUID references before reimporting assets with failed imports.
        var references = CardPaths().ToDictionary(p => p, p => References.Matches(File.ReadAllText(p))
            .Cast<Match>().Select(m => (field: m.Groups[1].Value, guid: m.Groups[2].Value)).ToArray());
        var report = new StringBuilder();
        int imported = 0, repaired = 0;
        var errors = new List<string>();
        foreach (string path in Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories)
                     .Where(p => new[] { ".wav", ".mp3", ".ogg" }.Contains(Path.GetExtension(p).ToLowerInvariant())))
        {
            var assetPath = path.Replace('\\', '/');
            if (IsPointer(assetPath)) { errors.Add("Git LFS audio not downloaded: " + assetPath); continue; }
            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(assetPath);
            if (clip == null || clip.samples <= 0) errors.Add("Audio import failed: " + assetPath);
            else imported++;
        }
        foreach (var pair in references)
        {
            AssetDatabase.ImportAsset(pair.Key, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var card = AssetDatabase.LoadAssetAtPath<CardData>(pair.Key);
            if (card == null) { errors.Add("Card import failed: " + pair.Key); continue; }
            var serialized = new SerializedObject(card);
            foreach (var reference in pair.Value)
            {
                string clipPath = AssetDatabase.GUIDToAssetPath(reference.guid);
                var clip = AssetDatabase.LoadAssetAtPath<AudioClip>(clipPath);
                if (clip == null || clip.samples <= 0)
                {
                    errors.Add(pair.Key + ": unresolved " + reference.field + " -> " + clipPath);
                    continue;
                }
                var property = serialized.FindProperty(reference.field);
                if (property.objectReferenceValue != clip)
                {
                    property.objectReferenceValue = clip;
                    repaired++;
                }
                AssetDatabase.TryGetGUIDAndLocalFileIdentifier(clip, out string guid, out long localId);
                report.AppendLine(pair.Key + ": " + reference.field + "=" + clip.name + "; samples=" + clip.samples
                    + "; guid=" + guid + "; fileID=" + localId);
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
            // Rewrite references to Unity's actual imported local file IDs.
            EditorUtility.SetDirty(card);
            AssetDatabase.SaveAssetIfDirty(card);
        }
        report.Insert(0, "Imported clips: " + imported + "; repaired references: " + repaired + "\n");
        foreach (var error in errors) report.AppendLine("ERROR: " + error);
        Directory.CreateDirectory("Temp");
        File.WriteAllText("Temp/card-audio-import-report.txt", report.ToString());
        if (errors.Count > 0) throw new InvalidOperationException("[Card Audio] Repair incomplete:\n" + string.Join("\n", errors));
        Debug.Log("[Card Audio] Repair complete: " + imported + " clips imported; " + repaired
            + " references repaired. Card assets resaved and validated. Make a new full build.");
    }

    public static void ValidateForBuild()
    {
        foreach (var path in CardPaths())
        {
            var card = AssetDatabase.LoadAssetAtPath<CardData>(path);
            if (card == null) continue;
            var serialized = new SerializedObject(card);
            foreach (Match match in References.Matches(File.ReadAllText(path)))
            {
                var property = serialized.FindProperty(match.Groups[1].Value);
                var clip = property.objectReferenceValue as AudioClip;
                if (clip == null || clip.samples <= 0 || IsPointer(AssetDatabase.GUIDToAssetPath(match.Groups[2].Value)))
                    throw new BuildFailedException("Card audio is missing: " + path + " / " + match.Groups[1].Value
                        + ". Run Tools > LABAGI > Audio > Repair Card Audio Imports before building.");
            }
        }
    }

    static bool IsPointer(string path)
    {
        if (!File.Exists(path)) return false;
        using var stream = File.OpenRead(path);
        var header = new byte[48];
        int count = stream.Read(header, 0, header.Length);
        return Encoding.ASCII.GetString(header, 0, count).StartsWith("version https://git-lfs.github.com/spec/v1", StringComparison.Ordinal);
    }
}

public sealed class CardAudioBuildValidation : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;
    public void OnPreprocessBuild(BuildReport report) => RepairCardAudioImports.ValidateForBuild();
}
