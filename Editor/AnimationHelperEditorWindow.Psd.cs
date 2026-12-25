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
            EditorGUILayout.BeginVertical(SectionPanelStyle);

            DrawSectionTitle("PSD → Hierarchy");
            EditorGUILayout.HelpBox(
                "Pick an external PSD file. Layers are read with the built-in raw decoder first; if PNG export fails, the file is copied under Assets and layer Sprites are matched. " +
                "That fallback requires the «2D PSD Importer» package (com.unity.2d.psdimporter) from Package Manager.\n\n" +
                "Layers hidden in Photoshop are created inactive. Layer opacity, blend modes and effects are not applied.",
                MessageType.Info);

            EditorGUILayout.Space(SpacingSubsection);

            EditorGUILayout.LabelField("External PSD", EditorStyles.boldLabel);
            EditorGUILayout.Space(SpacingAfterSectionTitle);
            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Browse external PSD…", GUILayout.Height(ButtonHeightStandard)))
                {
                    var p = EditorUtility.OpenFilePanel("Photoshop PSD", "", "psd");
                    if (!string.IsNullOrEmpty(p))
                    {
                        externalPsdFullPath = p;
                        EditorPrefs.SetString(PrefsExternalPsdPath, externalPsdFullPath);
                    }
                }

                if (GUILayout.Button("Clear", GUILayout.Width(72), GUILayout.Height(ButtonHeightStandard)))
                {
                    externalPsdFullPath = string.Empty;
                    EditorPrefs.DeleteKey(PrefsExternalPsdPath);
                }
            }

            if (!string.IsNullOrEmpty(externalPsdFullPath))
            {
                EditorGUILayout.Space(4f);
                EditorGUILayout.LabelField("External", externalPsdFullPath, EditorStyles.miniLabel);
            }

            EditorGUILayout.Space(SpacingMajorBlock);

            DrawSectionTitle("PNG output");
            using (new EditorGUILayout.HorizontalScope())
            {
                // Label goes on the field itself: a separate PrefixLabel reserves the label width twice and overflows the window.
                psdExportFolderAsset = EditorGUILayout.ObjectField(
                    new GUIContent(
                        "Folder (Assets)",
                        "Drag a folder from the Project window or use Browse to pick a path under Assets."),
                    psdExportFolderAsset,
                    typeof(DefaultAsset),
                    false,
                    GUILayout.ExpandWidth(true));

                if (GUILayout.Button("Browse…", GUILayout.Width(96), GUILayout.Height(ButtonHeightStandard)))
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
                }
            }

            EditorGUILayout.Space(4f);
            psdExportUseSubfolder = EditorGUILayout.Toggle(
                new GUIContent(
                    "Subfolder: fileName_layers",
                    "When enabled, PNGs are written under «PSDFileName_layers» inside the chosen folder; when disabled, directly into the selected folder."),
                psdExportUseSubfolder);

            EditorGUILayout.Space(SpacingSubsection);
            DrawSectionTitle("Sprite & SpriteRenderer");
            DrawPsdPixelsPerUnitField();
            DrawPsdSortingLayerPopup();

            var useExternal = !string.IsNullOrEmpty(externalPsdFullPath) && File.Exists(externalPsdFullPath);
            var exportFolderOk = psdExportFolderAsset != null &&
                AssetDatabase.IsValidFolder(AssetDatabase.GetAssetPath(psdExportFolderAsset));
            var canRun = useExternal && exportFolderOk;

            EditorGUILayout.Space(SpacingMajorBlock);
            using (new EditorGUI.DisabledScope(!canRun))
            {
                if (GUILayout.Button("Build hierarchy", GUILayout.Height(ButtonHeightPrimary)))
                {
                    // Outside OnGUI: the build opens dialogs, which would break the current layout pass.
                    EditorApplication.delayCall += TryCreatePsdHierarchyFromPsdTab;
                }
            }

            DrawPsdWarnings(useExternal, exportFolderOk);

            EditorGUILayout.EndVertical();
        }

        private void DrawPsdWarnings(bool useExternal, bool exportFolderOk)
        {
            var needParent = Selection.activeTransform == null;
            var needFolder = !exportFolderOk;
            var needPsd = !useExternal;
            if (!needParent && !needFolder && !needPsd)
            {
                return;
            }

            EditorGUILayout.Space(SpacingStackedHelpBox);
            if (needParent)
            {
                EditorGUILayout.HelpBox(
                    "Select a parent GameObject in the Hierarchy to attach layers under.",
                    MessageType.Warning);
            }

            if (needFolder)
            {
                if (needParent)
                {
                    EditorGUILayout.Space(SpacingStackedHelpBox);
                }

                EditorGUILayout.HelpBox(
                    "Choose a project folder under Assets for PNG output.",
                    MessageType.Warning);
            }

            if (needPsd)
            {
                if (needParent || needFolder)
                {
                    EditorGUILayout.Space(SpacingStackedHelpBox);
                }

                EditorGUILayout.HelpBox(
                    "Use «Browse external PSD…» to select a .psd file on disk.",
                    MessageType.Warning);
            }
        }

        private void DrawPsdPixelsPerUnitField()
        {
            EditorGUI.BeginChangeCheck();
            var newPpu = EditorGUILayout.FloatField(
                new GUIContent(
                    "Pixels Per Unit",
                    "Pixels Per Unit applied to exported layer Sprites and used to position hierarchy GameObjects (default: 156)."),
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
                    "Sorting Layer",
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
