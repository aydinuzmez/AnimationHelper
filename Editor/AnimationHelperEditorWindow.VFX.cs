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
        [Serializable]
        private sealed class VfxPrefabEntry
        {
            public string AssetPath;
            public string Name;
            public int ParticleSystemCount;
        }

        /// <summary>Result of the last scan; drawing never loads prefabs.</summary>
        [SerializeField]
        private List<VfxPrefabEntry> vfxPrefabs = new List<VfxPrefabEntry>();
        [SerializeField]
        private bool vfxPrefabsScanned;
        [SerializeField]
        private string vfxPrefabFilter = string.Empty;
        private Vector2 vfxPrefabScrollPos;
        private static GUIStyle s_VfxPrefabRowStyle;

        private static GUIStyle VfxPrefabRowStyle
        {
            get
            {
                if (s_VfxPrefabRowStyle == null)
                {
                    s_VfxPrefabRowStyle = new GUIStyle(EditorStyles.miniButton)
                    {
                        alignment = TextAnchor.MiddleLeft,
                        clipping = TextClipping.Ellipsis,
                    };
                }

                return s_VfxPrefabRowStyle;
            }
        }

        private void DrawVfxFinderTab()
        {
            if (!vfxPrefabsScanned)
            {
                GUILayout.FlexibleSpace();
                return;
            }

            vfxPrefabFilter = EditorGUILayout.TextField(vfxPrefabFilter, EditorStyles.toolbarSearchField);
            EditorGUILayout.Space(SpacingTight);

            vfxPrefabScrollPos = EditorGUILayout.BeginScrollView(vfxPrefabScrollPos);
            foreach (var entry in GetFilteredVfxPrefabs())
            {
                DrawVfxPrefabRow(entry);
            }

            EditorGUILayout.EndScrollView();
        }

        private void DrawVfxFinderFooter()
        {
            if (!vfxPrefabsScanned)
            {
                DrawStatus(MessageType.None, "Finds the prefabs that have a Particle System");
            }
            else
            {
                var shown = GetFilteredVfxPrefabs().Count;
                DrawStatus(MessageType.None, shown == vfxPrefabs.Count ? Count(shown, "prefab") : $"{shown} of {vfxPrefabs.Count} prefabs");
            }

            if (DrawMainButton(new GUIContent(
                    vfxPrefabsScanned ? "Scan again" : "Scan project",
                    "Lists every prefab under Assets with a Particle System on it or on a child. Click a name to select the prefab.")))
            {
                // Outside OnGUI: the progress bar would break the current layout pass.
                EditorApplication.delayCall += ScanVfxPrefabs;
            }
        }

        /// <summary>Searches the prefab's name and folder.</summary>
        private List<VfxPrefabEntry> GetFilteredVfxPrefabs()
        {
            return string.IsNullOrWhiteSpace(vfxPrefabFilter)
                ? vfxPrefabs
                : vfxPrefabs.FindAll(e => e.AssetPath.IndexOf(vfxPrefabFilter.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
        }

        private void DrawVfxPrefabRow(VfxPrefabEntry entry)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                var label = new GUIContent(entry.Name, AssetDatabase.GetCachedIcon(entry.AssetPath), entry.AssetPath);
                // MinWidth(0) lets long names shrink instead of widening the whole window content.
                if (GUILayout.Button(label, VfxPrefabRowStyle, GUILayout.MinWidth(0f), GUILayout.Height(ButtonHeightStandard)))
                {
                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(entry.AssetPath);
                    if (prefab != null)
                    {
                        Selection.activeObject = prefab;
                        EditorGUIUtility.PingObject(prefab);
                    }
                    else
                    {
                        ShowNotification(new GUIContent("Prefab not found, scan again."));
                    }
                }

                GUILayout.Label(
                    new GUIContent(entry.ParticleSystemCount.ToString(), "Number of Particle Systems"),
                    EditorStyles.centeredGreyMiniLabel,
                    GUILayout.Width(32f),
                    GUILayout.Height(ButtonHeightStandard));

                if (GUILayout.Button(
                        new GUIContent("Open", "Open in Prefab Mode"),
                        EditorStyles.miniButton,
                        GUILayout.Width(48f),
                        GUILayout.Height(ButtonHeightStandard)))
                {
                    var path = entry.AssetPath;
                    EditorApplication.delayCall += () =>
                    {
                        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                        if (prefab != null)
                        {
                            AssetDatabase.OpenAsset(prefab);
                        }
                    };
                }
            }
        }

        /// <summary>Loads each prefab under Assets, so particles inside nested prefabs and variants are found too.</summary>
        private void ScanVfxPrefabs()
        {
            var found = new List<VfxPrefabEntry>();
            var guids = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets" });
            try
            {
                for (var i = 0; i < guids.Length; i++)
                {
                    var path = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (EditorUtility.DisplayCancelableProgressBar(
                            "Particle System prefabs",
                            path,
                            (float)i / guids.Length))
                    {
                        // Keep the previous list rather than show a partial one.
                        return;
                    }

                    var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                    if (prefab == null)
                    {
                        continue;
                    }

                    var count = prefab.GetComponentsInChildren<ParticleSystem>(true).Length;
                    if (count > 0)
                    {
                        found.Add(new VfxPrefabEntry
                        {
                            AssetPath = path,
                            Name = Path.GetFileNameWithoutExtension(path),
                            ParticleSystemCount = count,
                        });
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }

            found.Sort((a, b) => EditorUtility.NaturalCompare(a.Name, b.Name));
            vfxPrefabs = found;
            vfxPrefabsScanned = true;
            Repaint();
        }
    }
}
#endif
