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
        private const int VfxExplosionBurstCount = 50;
        private const string PrefsVfxParticleMaterialGuid = "AnimationHelper.Prefs.VfxParticleMaterialGuid";
        private const string PrefsVfxSortingLayerName = "AnimationHelper.Prefs.VfxSortingLayerName";
        private const string PrefsVfxSortingOrder = "AnimationHelper.Prefs.VfxSortingOrder";

        private const float VfxPrefabListHeight = 260f;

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

        private void DrawVfxPrefabListSection()
        {
            EditorGUILayout.BeginVertical(SectionPanelStyle);

            DrawSectionTitle("Particle System prefab'ları");
            EditorGUILayout.HelpBox(
                "Assets altında, kendisinde veya alt objelerinde Particle System olan tüm prefab'ları listeler. İsme tıklayınca prefab Project penceresinde seçilir.",
                MessageType.Info);

            EditorGUILayout.Space(SpacingAfterSectionTitle);

            if (GUILayout.Button(vfxPrefabsScanned ? "Yeniden tara" : "Projeyi tara", GUILayout.Height(ButtonHeightPrimary)))
            {
                // Outside OnGUI: the progress bar would break the current layout pass.
                EditorApplication.delayCall += ScanVfxPrefabs;
            }

            if (vfxPrefabsScanned)
            {
                EditorGUILayout.Space(SpacingAfterSectionTitle);
                vfxPrefabFilter = EditorGUILayout.TextField(
                    new GUIContent("Ara", "Prefab adında veya klasör yolunda arar."),
                    vfxPrefabFilter);

                var visible = string.IsNullOrWhiteSpace(vfxPrefabFilter)
                    ? vfxPrefabs
                    : vfxPrefabs.FindAll(e =>
                        e.AssetPath.IndexOf(vfxPrefabFilter.Trim(), StringComparison.OrdinalIgnoreCase) >= 0);
                EditorGUILayout.LabelField("Bulunan", $"{visible.Count} / {vfxPrefabs.Count} prefab", EditorStyles.miniLabel);

                vfxPrefabScrollPos = EditorGUILayout.BeginScrollView(
                    vfxPrefabScrollPos,
                    GUILayout.Height(VfxPrefabListHeight));
                foreach (var entry in visible)
                {
                    DrawVfxPrefabRow(entry);
                }

                EditorGUILayout.EndScrollView();
            }

            EditorGUILayout.EndVertical();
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
                        ShowNotification(new GUIContent("Prefab bulunamadı, yeniden tarayın."));
                    }
                }

                GUILayout.Label(
                    new GUIContent(entry.ParticleSystemCount.ToString(), "Particle System sayısı"),
                    EditorStyles.centeredGreyMiniLabel,
                    GUILayout.Width(32f),
                    GUILayout.Height(ButtonHeightStandard));

                if (GUILayout.Button(
                        new GUIContent("Aç", "Prefab Mode'da aç"),
                        GUILayout.Width(40f),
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
                            "Particle System prefab'ları",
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

        private void DrawVfxTab()
        {
            DrawVfxPrefabListSection();
            EditorGUILayout.Space(HierarchySectionSpacing);

            EditorGUILayout.BeginVertical(SectionPanelStyle);

            DrawSectionTitle("VFX");
            EditorGUILayout.HelpBox(
                "Particle System önizlemeleri — oyun çalışmadan Scene görünümünde oynatılır.",
                MessageType.Info);

            EditorGUILayout.Space(SpacingSubsection);
            DrawSectionTitle("Patlama (Particle System)");
            EditorGUILayout.HelpBox(
                "Patlama, seçili nesnenin **içine değil** — Hierarchy’de onun **hem alt satırına** eklenir (aynı ebeveyn, kardeş sırası). Konum, seçiliyle aynı (yerel transform kopyası).",
                MessageType.Info);

            EditorGUILayout.Space(SpacingAfterSectionTitle);

            DrawSectionTitle("Material");
            EditorGUILayout.HelpBox(
                "Patlama önizlemesinde bu material kullanılır. Boş bırakılırsa varsayılan parçacık materiali atanır.",
                MessageType.Info);

            EditorGUILayout.Space(SpacingAfterSectionTitle);

            Material vfxMaterial = LoadVfxParticleMaterialFromPrefs();
            EditorGUI.BeginChangeCheck();
            vfxMaterial = (Material)EditorGUILayout.ObjectField(
                new GUIContent("Patlama materiali", "Projedeki bir material; ParticleSystemRenderer’a atanır."),
                vfxMaterial,
                typeof(Material),
                false);
            if (EditorGUI.EndChangeCheck())
            {
                if (vfxMaterial != null)
                {
                    string assetPath = AssetDatabase.GetAssetPath(vfxMaterial);
                    if (!string.IsNullOrEmpty(assetPath))
                    {
                        EditorPrefs.SetString(PrefsVfxParticleMaterialGuid, AssetDatabase.AssetPathToGUID(assetPath));
                    }
                }
                else
                {
                    EditorPrefs.DeleteKey(PrefsVfxParticleMaterialGuid);
                }
            }

            EditorGUILayout.Space(SpacingSubsection);
            DrawSectionTitle("Sorting Layer");
            EditorGUILayout.HelpBox(
                "Patlama parçacık efektinin sahnedeki 2D sprite'ların önünde/arkasında doğru sırada görünmesi için Sorting Layer ve Order in Layer belirleyin.",
                MessageType.Info);

            EditorGUILayout.Space(SpacingAfterSectionTitle);

            string vfxSortingLayer = LoadVfxSortingLayerFromPrefs();
            EditorGUI.BeginChangeCheck();
            vfxSortingLayer = DrawSortingLayerPopup(
                new GUIContent("Sorting Layer", "Parçacık efekti için sorting layer"),
                vfxSortingLayer);
            if (EditorGUI.EndChangeCheck())
            {
                EditorPrefs.SetString(PrefsVfxSortingLayerName, vfxSortingLayer);
            }

            int vfxSortingOrder = LoadVfxSortingOrderFromPrefs();
            EditorGUI.BeginChangeCheck();
            vfxSortingOrder = EditorGUILayout.IntField(
                new GUIContent("Order in Layer", "Parçacık efekti için order in layer"),
                vfxSortingOrder);
            if (EditorGUI.EndChangeCheck())
            {
                EditorPrefs.SetInt(PrefsVfxSortingOrder, vfxSortingOrder);
            }

            GameObject selected = Selection.activeGameObject;
            if (selected != null)
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Seçili objenin layer'ını al (+1 Order)", GUILayout.Height(ButtonHeightStandard)))
                    {
                        if (TryGetTargetSortingInfo(selected, out var sLayer, out var sOrder))
                        {
                            EditorPrefs.SetString(PrefsVfxSortingLayerName, sLayer);
                            EditorPrefs.SetInt(PrefsVfxSortingOrder, sOrder + 1);
                            GUI.FocusControl(null);
                        }
                    }
                }
            }

            EditorGUILayout.Space(SpacingSubsection);
            if (selected == null)
            {
                EditorGUILayout.HelpBox("Önce Hierarchy’de bir GameObject seçin.", MessageType.Warning);
            }

            using (new EditorGUI.DisabledScope(selected == null))
            {
                if (GUILayout.Button("Patlamayı oynat", GUILayout.Height(ButtonHeightPrimary)))
                {
                    PlayVfxExplosionBurstPreview();
                }
            }

            EditorGUILayout.EndVertical();
        }

        private static void PlayVfxExplosionBurstPreview()
        {
            Transform selected = Selection.activeTransform;
            if (selected == null)
            {
                return;
            }

            short burstShort = (short)VfxExplosionBurstCount;

            GameObject go = new GameObject("VFX Explosion (Preview)");
            Undo.RegisterCreatedObjectUndo(go, "VFX Explosion Preview");
            Transform parentOfSelection = selected.parent;
            Undo.SetTransformParent(go.transform, parentOfSelection, "VFX Explosion Parent");
            Undo.RecordObject(go.transform, "VFX Explosion order");
            go.transform.SetSiblingIndex(selected.GetSiblingIndex() + 1);
            go.transform.localPosition = selected.localPosition;
            go.transform.localRotation = selected.localRotation;
            go.transform.localScale = Vector3.one;

            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ConfigureExplosionParticleSystem(ps, burstShort);

            ParticleSystemRenderer renderer = ps.GetComponent<ParticleSystemRenderer>();
            TryAssignParticleMaterial(renderer, LoadVfxParticleMaterialFromPrefs());
            renderer.sortingLayerName = LoadVfxSortingLayerFromPrefs();
            renderer.sortingOrder = LoadVfxSortingOrderFromPrefs();

            ps.Play();
        }

        private static void ConfigureExplosionParticleSystem(ParticleSystem ps, short burstCount)
        {
            ParticleSystem.MainModule main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.duration = 2f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.35f, 0.85f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(3.5f, 11f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.06f, 0.24f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1f, 0.92f, 0.35f, 1f),
                new Color(1f, 0.28f, 0.08f, 1f));
            main.gravityModifier = 0.85f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 500;
            main.stopAction = ParticleSystemStopAction.Destroy;

            ParticleSystem.EmissionModule emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = 0f;
            emission.rateOverDistance = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, burstCount, burstCount) });

            ParticleSystem.ShapeModule shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = 0.08f;

            ParticleSystem.SizeOverLifetimeModule sizeOverLifetime = ps.sizeOverLifetime;
            sizeOverLifetime.enabled = true;
            AnimationCurve sizeCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            sizeOverLifetime.size = new ParticleSystem.MinMaxCurve(1f, sizeCurve);

            ParticleSystem.ColorOverLifetimeModule colorOverLifetime = ps.colorOverLifetime;
            colorOverLifetime.enabled = true;
            Gradient grad = new Gradient();
            grad.SetKeys(
                new[]
                {
                    new GradientColorKey(Color.white, 0f),
                    new GradientColorKey(new Color(1f, 0.45f, 0.1f), 0.45f),
                    new GradientColorKey(new Color(0.2f, 0.2f, 0.2f), 1f),
                },
                new[]
                {
                    new GradientAlphaKey(1f, 0f),
                    new GradientAlphaKey(0.85f, 0.4f),
                    new GradientAlphaKey(0f, 1f),
                });
            colorOverLifetime.color = new ParticleSystem.MinMaxGradient(grad);
        }

        private static Material LoadVfxParticleMaterialFromPrefs()
        {
            string guid = EditorPrefs.GetString(PrefsVfxParticleMaterialGuid, string.Empty);
            if (string.IsNullOrEmpty(guid))
            {
                return null;
            }

            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            return AssetDatabase.LoadAssetAtPath<Material>(path);
        }

        private static void TryAssignParticleMaterial(ParticleSystemRenderer renderer, Material userMaterial)
        {
            if (renderer == null)
            {
                return;
            }

            if (userMaterial != null)
            {
                renderer.sharedMaterial = userMaterial;
                return;
            }

            Material mat = AssetDatabase.GetBuiltinExtraResource<Material>("Default-Particle.mat");
            if (mat == null)
            {
                mat = Resources.GetBuiltinResource<Material>("Default-Particle.mat");
            }

            if (mat != null)
            {
                renderer.sharedMaterial = mat;
            }
        }

        private static string LoadVfxSortingLayerFromPrefs()
        {
            return EditorPrefs.GetString(PrefsVfxSortingLayerName, "Default");
        }

        private static int LoadVfxSortingOrderFromPrefs()
        {
            return EditorPrefs.GetInt(PrefsVfxSortingOrder, 1);
        }
    }
}
#endif
