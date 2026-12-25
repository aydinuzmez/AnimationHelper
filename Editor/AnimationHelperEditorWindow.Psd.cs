#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    public sealed partial class AnimationHelperEditorWindow
    {
        private void DrawPsdTab()
        {
            var lineHeight = GUILayout.Height(EditorGUIUtility.singleLineHeight);
            using (new EditorGUILayout.HorizontalScope())
            {
                var hasPsd = !string.IsNullOrEmpty(externalPsdFullPath);
                EditorGUILayout.LabelField(
                    new GUIContent("PSD file"),
                    new GUIContent(hasPsd ? Path.GetFileName(externalPsdFullPath) : "None", externalPsdFullPath),
                    QuietPathStyle,
                    GUILayout.MinWidth(0f));
                if (hasPsd && GUILayout.Button(new GUIContent("×", "Forget this file"), GUILayout.Width(20f), lineHeight))
                {
                    externalPsdFullPath = string.Empty;
                    EditorPrefs.DeleteKey(PrefsExternalPsdPath);
                }

                if (GUILayout.Button("Browse…", GUILayout.Width(66f), lineHeight))
                {
                    EditorApplication.delayCall += BrowsePsdFile;
                }
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                // Label goes on the field itself: a separate PrefixLabel reserves the label width twice and overflows the window.
                psdExportFolderAsset = EditorGUILayout.ObjectField(
                    new GUIContent("PNG folder", "Layer PNGs are written here. Drag a folder from the Project window or browse for one under Assets."),
                    psdExportFolderAsset,
                    typeof(DefaultAsset),
                    false,
                    GUILayout.MinWidth(0f));
                if (GUILayout.Button("Browse…", GUILayout.Width(66f), lineHeight))
                {
                    EditorApplication.delayCall += BrowsePngFolder;
                }
            }

            psdExportUseSubfolder = EditorGUILayout.Toggle(
                new GUIContent(
                    "Own subfolder",
                    "On: PNGs go to «PSDFileName_layers» inside the chosen folder. Off: directly into the chosen folder."),
                psdExportUseSubfolder);

            EditorGUILayout.Space(GroupSpacing);
            DrawPsdPixelsPerUnitField();
            DrawPsdSortingLayerPopup();
        }

        private static GUIStyle s_QuietPathStyle;

        private static GUIStyle QuietPathStyle => s_QuietPathStyle ??= new GUIStyle(EditorStyles.label) { clipping = TextClipping.Ellipsis };

        private void BrowsePsdFile()
        {
            var path = EditorUtility.OpenFilePanel("Photoshop PSD", "", "psd");
            if (!string.IsNullOrEmpty(path))
            {
                externalPsdFullPath = path;
                EditorPrefs.SetString(PrefsExternalPsdPath, externalPsdFullPath);
                Repaint();
            }
        }

        private void BrowsePngFolder()
        {
            var abs = EditorUtility.OpenFolderPanel("PNG output folder", Application.dataPath, "");
            if (!string.IsNullOrEmpty(abs))
            {
                var dataPath = Application.dataPath;
                if (!abs.StartsWith(dataPath, StringComparison.OrdinalIgnoreCase))
                {
                    EditorUtility.DisplayDialog(
                        "PSD",
                        "The selected folder must be inside the project Assets folder (e.g. …/MyProject/Assets/Textures).",
                        "OK");
                }
                else
                {
                    var rel = ("Assets" + abs.Substring(dataPath.Length)).Replace("\\", "/");
                    if (AssetDatabase.IsValidFolder(rel))
                    {
                        psdExportFolderAsset = AssetDatabase.LoadAssetAtPath<DefaultAsset>(rel);
                        var g = AssetDatabase.AssetPathToGUID(rel);
                        if (!string.IsNullOrEmpty(g))
                        {
                            EditorPrefs.SetString(PrefsPsdExportFolderGuid, g);
                        }
                    }
                }
            }

            Repaint();
        }

        /// <summary>The status names one missing thing at a time, in the order they are needed.</summary>
        private void DrawPsdFooter()
        {
            var hasPsd = !string.IsNullOrEmpty(externalPsdFullPath) && File.Exists(externalPsdFullPath);
            var hasFolder = psdExportFolderAsset != null &&
                AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(psdExportFolderAsset));
            if (!hasPsd)
            {
                DrawStatus(MessageType.Warning, string.IsNullOrEmpty(externalPsdFullPath) ? "Choose a PSD file" : "The PSD file is no longer there");
            }
            else if (!hasFolder)
            {
                DrawStatus(MessageType.Warning, "Choose a PNG folder under Assets");
            }
            else if (Selection.activeTransform == null)
            {
                DrawStatus(MessageType.Warning, "Select the parent object for the layers");
            }
            else
            {
                DrawStatus(MessageType.None, $"The layers go under {Selection.activeTransform.name}");
            }

            using (new EditorGUI.DisabledScope(!hasPsd || !hasFolder))
            {
                if (DrawMainButton(new GUIContent(
                        "Build hierarchy",
                        "Creates one object per PSD layer under the selected object. Layers hidden in Photoshop are created inactive; layer opacity, blend modes and effects are not applied.\n\n" +
                        "If the layers cannot be read directly, the PSD is copied under Assets and its Sprites are used, which needs the «2D PSD Importer» package.")))
                {
                    // Outside OnGUI: the build opens dialogs, which would break the current layout pass.
                    EditorApplication.delayCall += TryCreatePsdHierarchyFromPsdTab;
                }
            }
        }

        private void DrawPsdPixelsPerUnitField()
        {
            EditorGUI.BeginChangeCheck();
            var newPpu = EditorGUILayout.FloatField(
                new GUIContent(
                    "Pixels per unit",
                    "Applied to exported layer Sprites and used to position hierarchy GameObjects (default: 156)."),
                psdPixelsPerUnit);
            if (EditorGUI.EndChangeCheck())
            {
                psdPixelsPerUnit = Mathf.Max(0.01f, newPpu);
                EditorPrefs.SetFloat(PrefsPsdPixelsPerUnit, psdPixelsPerUnit);
            }
        }

        private void DrawPsdSortingLayerPopup()
        {
            var layers = SortingLayer.layers;
            if (layers == null || layers.Length == 0)
            {
                EditorGUILayout.HelpBox(
                    "No Sorting Layers in the project. Edit → Project Settings → Tags and Layers.",
                    MessageType.Warning);
                return;
            }

            var names = new string[layers.Length];
            for (var i = 0; i < layers.Length; i++)
            {
                names[i] = layers[i].name;
            }

            var idx = 0;
            for (var i = 0; i < names.Length; i++)
            {
                if (names[i] == psdSortingLayerName)
                {
                    idx = i;
                    break;
                }
            }

            EditorGUI.BeginChangeCheck();
            var newIdx = EditorGUILayout.Popup(
                new GUIContent(
                    "Sorting layer",
                    "All created SpriteRenderers use this sorting layer (Tags and Layers)."),
                idx,
                names);
            if (EditorGUI.EndChangeCheck() && newIdx >= 0 && newIdx < names.Length)
            {
                psdSortingLayerName = names[newIdx];
                EditorPrefs.SetString(PrefsPsdSortingLayerName, psdSortingLayerName);
            }
        }

        /// <summary>Falls back to the first defined layer if the saved name is missing.</summary>
        private string ResolvePsdSortingLayerForImport()
        {
            var layers = SortingLayer.layers;
            if (layers == null || layers.Length == 0)
            {
                return "Default";
            }

            if (!string.IsNullOrEmpty(psdSortingLayerName))
            {
                foreach (var sl in layers)
                {
                    if (sl.name == psdSortingLayerName)
                    {
                        return sl.name;
                    }
                }
            }

            return layers[0].name;
        }

        /// <summary>In Unity 6+, the message argument of EditorUtility.DisplayDialog must not be null or whitespace; this returns a safe fallback string.</summary>
        private static string PsdDialogMessage(string message)
        {
            return string.IsNullOrWhiteSpace(message)
                ? "PSD operation failed (no detailed message; see Console)."
                : message;
        }

        /// <summary>
        /// «Build hierarchy» from PSD tab — must not share layout Begin/End with early returns that break GUILayout.
        /// </summary>
        private void TryCreatePsdHierarchyFromPsdTab()
        {
            var rootFolderAssetPath = AssetDatabase.GetAssetPath(psdExportFolderAsset);
            if (string.IsNullOrEmpty(rootFolderAssetPath) || !AssetDatabase.IsValidFolder(rootFolderAssetPath))
            {
                EditorUtility.DisplayDialog(
                    "PSD",
                    "Select a valid PNG output folder under Assets.",
                    "OK");
                return;
            }

            rootFolderAssetPath = rootFolderAssetPath.Replace("\\", "/");

            if (string.IsNullOrEmpty(externalPsdFullPath) || !File.Exists(externalPsdFullPath))
            {
                EditorUtility.DisplayDialog(
                    "PSD",
                    "Select an external PSD file (PSD tab «Browse external PSD…»).",
                    "OK");
                return;
            }

            if (!PsdHierarchyImporter.TryValidateAbsolutePsdPath(externalPsdFullPath, out var ve))
            {
                EditorUtility.DisplayDialog("PSD", PsdDialogMessage(ve), "OK");
                return;
            }

            var fullDiskPath = externalPsdFullPath;

            var stem = Path.GetFileNameWithoutExtension(fullDiskPath);
            var exportFolderAssetPath = psdExportUseSubfolder
                ? $"{rootFolderAssetPath}/{stem}_layers".Replace("\\", "/")
                : rootFolderAssetPath;

            if (!PsdLayerHierarchyReader.TryReadWithPixels(
                    fullDiskPath,
                    out var bottomToTop,
                    out var rgbaByLayer,
                    out var docW,
                    out var docH,
                    out var readErr))
            {
                EditorUtility.DisplayDialog("PSD", PsdDialogMessage(readErr), "OK");
                return;
            }

            var tree = PsdLayerHierarchyReader.BuildTree(bottomToTop);
            var leaves = new List<PsdTreeNode>();
            PsdLayerHierarchyReader.CollectLeavesDepthFirst(tree, leaves);

            var parent = Selection.activeTransform;
            if (parent == null)
            {
                EditorUtility.DisplayDialog(
                    "PSD",
                    "No parent: select a GameObject in the Hierarchy (new objects are created as children).",
                    "OK");
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.SetCurrentGroupName("PSD hierarchy + PNG");
            var group = Undo.GetCurrentGroup();

            var ppu = psdPixelsPerUnit > 0f ? psdPixelsPerUnit : PsdLayerPngExporter.DefaultSpritePixelsPerUnit;

            Dictionary<PsdTreeNode, Sprite> spritesByNode;
            var exportOk = PsdLayerPngExporter.TryExportPngsFromDecodedRgba(
                exportFolderAssetPath,
                leaves,
                rgbaByLayer,
                bottomToTop,
                tree,
                ppu,
                ConfirmPsdPngOverwrite,
                out spritesByNode,
                out var exportCancelled,
                out var exportErr);

            if (exportCancelled)
            {
                Undo.CollapseUndoOperations(group);
                return;
            }

            if (!exportOk)
            {
                if (!PsdUnityPsdImportBridge.TryAssignSpritesFromUnityImportedPsd(
                        fullDiskPath,
                        exportFolderAssetPath,
                        stem,
                        leaves,
                        ppu,
                        out spritesByNode,
                        out var unityErr))
                {
                    var combined = string.IsNullOrWhiteSpace(exportErr)
                        ? unityErr
                        : $"{exportErr}\n\n— Unity PSD Importer (fallback) —\n{unityErr}";
                    EditorUtility.DisplayDialog("PSD", PsdDialogMessage(combined), "OK");
                    Undo.CollapseUndoOperations(group);
                    return;
                }

                Debug.Log(
                    "[PSD] Custom layer decoder could not export PNGs; Sprites assigned via Unity 2D PSD Importer.");
            }

            PsdHierarchyImporter.CreateGameObjectsFromTree(
                parent,
                tree,
                spritesByNode,
                docW,
                docH,
                ppu,
                ResolvePsdSortingLayerForImport());
            Undo.CollapseUndoOperations(group);

            ReportPsdLayersWithoutImage(leaves, spritesByNode);
        }

        private static bool ConfirmPsdPngOverwrite(IReadOnlyList<string> existingAssetPaths)
        {
            var names = new List<string>(existingAssetPaths.Count);
            foreach (var path in existingAssetPaths)
            {
                names.Add(Path.GetFileName(path));
            }

            var folder = Path.GetDirectoryName(existingAssetPaths[0])?.Replace("\\", "/");
            return EditorUtility.DisplayDialog(
                "Replace existing PNGs?",
                $"{existingAssetPaths.Count} PNG file(s) already exist in {folder}:\n\n{JoinForDialog(names)}\n\n" +
                "They will be replaced and their Sprite import settings reset. This cannot be undone with Undo.",
                "Replace",
                "Cancel");
        }

        /// <summary>
        /// Leaves without a sprite became empty GameObjects. Unreadable ones get a dialog; layers with no pixels
        /// in the PSD are expected and only logged.
        /// </summary>
        private static void ReportPsdLayersWithoutImage(
            List<PsdTreeNode> leaves,
            IReadOnlyDictionary<PsdTreeNode, Sprite> spritesByNode)
        {
            var unreadable = new List<string>();
            var empty = new List<string>();
            foreach (var leaf in leaves)
            {
                if (spritesByNode.ContainsKey(leaf))
                {
                    continue;
                }

                var hasPixels = leaf.LayerWidth > 0 && leaf.LayerHeight > 0;
                (hasPixels ? unreadable : empty).Add(leaf.Name);
            }

            if (empty.Count > 0)
            {
                Debug.Log($"[PSD] {empty.Count} layer(s) have no pixels and were created empty: {string.Join(", ", empty)}");
            }

            if (unreadable.Count == 0)
            {
                return;
            }

            Debug.LogWarning(
                $"[PSD] {unreadable.Count} layer(s) could not be read and were created empty: {string.Join(", ", unreadable)}");
            EditorUtility.DisplayDialog(
                "PSD",
                $"{unreadable.Count} of {leaves.Count} layers could not be read and were created as empty GameObjects:\n\n" +
                $"{JoinForDialog(unreadable)}\n\n" +
                "Try rasterizing them in Photoshop and build again. The full list is in the Console.",
                "OK");
        }

        private static string JoinForDialog(List<string> names)
        {
            const int maxShown = 8;
            var shown = string.Join("\n", names.GetRange(0, Mathf.Min(maxShown, names.Count)));
            return names.Count > maxShown ? $"{shown}\n… and {names.Count - maxShown} more" : shown;
        }
    }
}
#endif
