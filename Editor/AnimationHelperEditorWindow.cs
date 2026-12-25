#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// Animation Helper: ready-made motions to paste in the Animation window, VFX prefab finder, hierarchy and PSD tools.
    /// </summary>
    public sealed partial class AnimationHelperEditorWindow : EditorWindow
    {
        private const string WindowTitle = "Animation Helper";
        private const string PrefsHeight = "AnimationHelper.Prefs.Height";
        private const string PrefsUiJumpHeight = "AnimationHelper.Prefs.UiJumpHeight";
        private const string PrefsDuration = "AnimationHelper.Prefs.Duration";
        private const string PrefsSquash = "AnimationHelper.Prefs.Squash";
        private const string PrefsStretch = "AnimationHelper.Prefs.Stretch";
        private const string PrefsBounceCount = "AnimationHelper.Prefs.BounceCount";
        private const string PrefsBounceStrength = "AnimationHelper.Prefs.BounceStrength";
        private const string PrefsHelperTab = "AnimationHelper.Prefs.HelperTab";
        private const string PrefsHelperTabVfxMigration = "AnimationHelper.Prefs.HelperTabVfxMigrationDone";
        private const string PrefsExternalPsdPath = "AnimationHelper.Prefs.ExternalPsdFullPath";
        private const string PrefsPsdExportFolderGuid = "AnimationHelper.Prefs.PsdExportFolderGuid";
        private const string PrefsPsdExportUseSubfolder = "AnimationHelper.Prefs.PsdExportUseSubfolder";
        private const string PrefsPsdSortingLayerName = "AnimationHelper.Prefs.PsdSortingLayerName";
        private const string PrefsPsdPixelsPerUnit = "AnimationHelper.Prefs.PsdPixelsPerUnit";
        private const string PrefsPsdPixelsPerUnitMigration = "AnimationHelper.Prefs.PsdPixelsPerUnitMigrationDone";
        private const string PrefsHierarchySortingLayerName = "AnimationHelper.Prefs.HierarchySortingLayerName";
        private const string PrefsHierarchySortingOrder = "AnimationHelper.Prefs.HierarchySortingOrder";
        private const string PrefsHierarchyIncludeChildren = "AnimationHelper.Prefs.HierarchyIncludeChildren";

        private static readonly string[] HelperTabNames = { "Animation", "VFX", "Hierarchy", "PSD", "Paths", "Pivot" };

        private static readonly string[] HelperTabTooltips =
        {
            "Ready-made motions to preview and paste in the Animation window",
            "Find the prefabs that have a Particle System",
            "Sorting layer and order of the selection",
            "Build objects from the layers of a PSD file",
            "Find and fix clip paths that lost their object",
            "Give an object a pivot that starts at zero, or move that pivot"
        };

        /// <summary>Default PPU of earlier versions, which stored it without the user choosing it.</summary>
        private const float LegacyDefaultPsdPixelsPerUnit = 100f;

        private const float DefaultJumpHeight = 1f;
        private const float DefaultUiJumpHeight = 150f;
        private const float DefaultDuration = 0.7f;
        private const float DefaultSquash = 0.3f;
        private const float DefaultStretch = 0.2f;
        private const int DefaultBounceCount = 2;
        private const float DefaultBounceStrength = 0.45f;
        private const float DefaultFrameRate = 60f;

        // Serialized so that Undo covers them; EditorPrefs still holds the last used values.
        [SerializeField] private float jumpHeight = DefaultJumpHeight;
        [SerializeField] private float uiJumpHeight = DefaultUiJumpHeight;
        [SerializeField] private float duration = DefaultDuration;
        [SerializeField] private float squashAmount = DefaultSquash;
        [SerializeField] private float stretchAmount = DefaultStretch;
        [SerializeField] private int bounceCount = DefaultBounceCount;
        [SerializeField] private float bounceStrength = DefaultBounceStrength;
        private string motionMessage = string.Empty;
        private string motionDetails = string.Empty;
        private MessageType motionMessageType = MessageType.None;
        private MotionCopyState copiedMotionState;

        private string externalPsdFullPath = string.Empty;
        private UnityEngine.Object psdExportFolderAsset;
        private bool psdExportUseSubfolder = true;
        private string psdSortingLayerName = "Default";
        private float psdPixelsPerUnit = PsdLayerPngExporter.DefaultSpritePixelsPerUnit;
        private string hierarchySortingLayerName = "Default";
        private int hierarchySortingOrder = 0;
        private bool hierarchyIncludeChildren = true;
        private Vector2 windowScrollPos;

        [MenuItem("Tools/Animation Helper")]
        private static void Open()
        {
            var w = GetWindow<AnimationHelperEditorWindow>(false, WindowTitle);
            w.minSize = new Vector2(340, 400);
        }

        private void OnEnable()
        {
            LoadSettings();

            SceneView.duringSceneGui += OnPivotSceneGui;
            Undo.undoRedoPerformed += OnMotionUndoRedo;
            Undo.undoRedoPerformed += OnPathsUndoRedo;
            AnimationUtility.onCurveWasModified += OnClipCurveModified;
        }

        private void LoadSettings()
        {
            jumpHeight = EditorPrefs.GetFloat(PrefsHeight, DefaultJumpHeight);
            uiJumpHeight = EditorPrefs.GetFloat(PrefsUiJumpHeight, DefaultUiJumpHeight);
            duration = EditorPrefs.GetFloat(PrefsDuration, DefaultDuration);
            squashAmount = EditorPrefs.GetFloat(PrefsSquash, DefaultSquash);
            stretchAmount = EditorPrefs.GetFloat(PrefsStretch, DefaultStretch);
            bounceCount = EditorPrefs.GetInt(PrefsBounceCount, DefaultBounceCount);
            bounceStrength = EditorPrefs.GetFloat(PrefsBounceStrength, DefaultBounceStrength);

            LoadMotionPrefs();

            externalPsdFullPath = EditorPrefs.GetString(PrefsExternalPsdPath, string.Empty);

            psdSortingLayerName = EditorPrefs.GetString(PrefsPsdSortingLayerName, "Default");
            MigrateLegacyPsdPixelsPerUnit();
            psdPixelsPerUnit = EditorPrefs.GetFloat(PrefsPsdPixelsPerUnit, PsdLayerPngExporter.DefaultSpritePixelsPerUnit);
            if (psdPixelsPerUnit <= 0f)
            {
                psdPixelsPerUnit = PsdLayerPngExporter.DefaultSpritePixelsPerUnit;
            }

            hierarchySortingLayerName = EditorPrefs.GetString(PrefsHierarchySortingLayerName, "Default");
            hierarchySortingOrder = EditorPrefs.GetInt(PrefsHierarchySortingOrder, 0);
            hierarchyIncludeChildren = EditorPrefs.GetBool(PrefsHierarchyIncludeChildren, true);

            psdExportUseSubfolder = EditorPrefs.GetBool(PrefsPsdExportUseSubfolder, true);
            psdExportFolderAsset = null;
            var exportFolderGuid = EditorPrefs.GetString(PrefsPsdExportFolderGuid, string.Empty);
            if (!string.IsNullOrEmpty(exportFolderGuid))
            {
                var fp = AssetDatabase.GUIDToAssetPath(exportFolderGuid);
                if (!string.IsNullOrEmpty(fp) && AssetDatabase.IsValidFolder(fp))
                {
                    psdExportFolderAsset = AssetDatabase.LoadAssetAtPath<DefaultAsset>(fp);
                }
            }
        }

        /// <summary>
        /// Runs once per machine: drops a stored PPU equal to the old default so the current default applies.
        /// A 100 entered afterwards is kept.
        /// </summary>
        private static void MigrateLegacyPsdPixelsPerUnit()
        {
            if (EditorPrefs.GetBool(PrefsPsdPixelsPerUnitMigration, false))
            {
                return;
            }

            if (Mathf.Approximately(EditorPrefs.GetFloat(PrefsPsdPixelsPerUnit, 0f), LegacyDefaultPsdPixelsPerUnit))
            {
                EditorPrefs.DeleteKey(PrefsPsdPixelsPerUnit);
            }

            EditorPrefs.SetBool(PrefsPsdPixelsPerUnitMigration, true);
        }

        private void OnDisable()
        {
            Undo.undoRedoPerformed -= OnMotionUndoRedo;
            Undo.undoRedoPerformed -= OnPathsUndoRedo;
            AnimationUtility.onCurveWasModified -= OnClipCurveModified;
            StopPreview();
            EditorApplication.update -= FollowSelectionWithCopiedMotion;
            SceneView.duringSceneGui -= OnPivotSceneGui;
        }

        private void OnSelectionChange()
        {
            var go = Selection.activeGameObject;
            if (go != null && TryGetTargetSortingInfo(go, out var sLayer, out var sOrder))
            {
                hierarchySortingLayerName = sLayer;
                hierarchySortingOrder = sOrder;
            }

            if (pickingPivot)
            {
                StopPickingPivot();
            }

            ForgetBrokenPathsOfOtherObjects(go);
            RefreshClipOverview();
        }

        private void OnHierarchyChange()
        {
            RefreshClipOverview();
        }

        private void OnProjectChange()
        {
            RefreshClipOverview();
        }

        private void OnFocus()
        {
            RefreshClipOverview();
        }

        private void OnGUI()
        {
            var prevLabelWidth = EditorGUIUtility.labelWidth;
            var prevWideMode = EditorGUIUtility.wideMode;
            var prevIndent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;

            var prevFieldWidth = EditorGUIUtility.fieldWidth;
            EditorGUIUtility.wideMode = true;
            EditorGUIUtility.labelWidth = LabelWidth;
            EditorGUIUtility.fieldWidth = SliderFieldWidth;

            try
            {
                OnGUIContent();
            }
            finally
            {
                EditorGUIUtility.labelWidth = prevLabelWidth;
                EditorGUIUtility.fieldWidth = prevFieldWidth;
                EditorGUIUtility.wideMode = prevWideMode;
                EditorGUI.indentLevel = prevIndent;
            }
        }

        private void OnGUIContent()
        {
            var go = Selection.activeGameObject;

            EditorGUI.BeginChangeCheck();

            if (!EditorPrefs.GetBool(PrefsHelperTabVfxMigration, false))
            {
                var tabBeforeVfx = EditorPrefs.GetInt(PrefsHelperTab, 0);
                if (tabBeforeVfx >= 1)
                {
                    EditorPrefs.SetInt(PrefsHelperTab, tabBeforeVfx + 1);
                }

                EditorPrefs.SetBool(PrefsHelperTabVfxMigration, true);
            }

            var visibleTabs = GetVisibleTabs();
            var openTab = EditorPrefs.GetInt(PrefsHelperTab, 0);
            if (!visibleTabs.Contains(openTab))
            {
                openTab = visibleTabs[0];
            }

            var clickedTab = DrawTabRow(visibleTabs, openTab);
            if (clickedTab != openTab)
            {
                OpenTab(clickedTab);
                // Another tab has another layout, so it is drawn from the next event on.
                GUIUtility.ExitGUI();
            }

            // The VFX list scrolls by itself, below its search field.
            var ownScroll = openTab == 1;
            if (!ownScroll)
            {
                windowScrollPos = EditorGUILayout.BeginScrollView(windowScrollPos);
            }

            using (new EditorGUILayout.VerticalScope(BodyStyle, GUILayout.ExpandHeight(ownScroll)))
            {
                DrawTabBody(openTab, go);
            }

            if (!ownScroll)
            {
                EditorGUILayout.EndScrollView();
            }

            EditorGUI.DrawRect(GUILayoutUtility.GetRect(0f, 1f, GUILayout.ExpandWidth(true)), LineColor);
            using (new EditorGUILayout.VerticalScope(FooterStyle))
            {
                DrawTabFooter(openTab, go);
            }

            if (EditorGUI.EndChangeCheck())
            {
                SaveMotionPrefs();

                EditorPrefs.SetBool(PrefsPsdExportUseSubfolder, psdExportUseSubfolder);
                EditorPrefs.SetString(PrefsPsdSortingLayerName, psdSortingLayerName);
                EditorPrefs.SetString(PrefsHierarchySortingLayerName, hierarchySortingLayerName);
                EditorPrefs.SetInt(PrefsHierarchySortingOrder, hierarchySortingOrder);
                EditorPrefs.SetBool(PrefsHierarchyIncludeChildren, hierarchyIncludeChildren);

                if (psdExportFolderAsset != null)
                {
                    var fp = AssetDatabase.GetAssetPath(psdExportFolderAsset);
                    if (!string.IsNullOrEmpty(fp) && AssetDatabase.IsValidFolder(fp))
                    {
                        EditorPrefs.SetString(PrefsPsdExportFolderGuid, AssetDatabase.AssetPathToGUID(fp));
                    }
                }
                else
                {
                    EditorPrefs.DeleteKey(PrefsPsdExportFolderGuid);
                }
            }
        }

        private void OpenTab(int tab)
        {
            // Its Stop button and status are on the Animation tab only.
            StopPreview();
            StopPickingPivot();
            EditorPrefs.SetInt(PrefsHelperTab, tab);
            windowScrollPos = Vector2.zero;
            GUI.FocusControl(null);
            Repaint();
        }

        private void DrawTabBody(int tab, GameObject go)
        {
            switch (tab)
            {
                case 0:
                    DrawAnimationTab();
                    break;
                case 1:
                    DrawVfxFinderTab();
                    break;
                case 2:
                    DrawHierarchyTab(go);
                    break;
                case 3:
                    DrawPsdTab();
                    break;
                case 4:
                    DrawBrokenPathsTab(go);
                    break;
                case 5:
                    DrawPivotTab(go);
                    break;
            }
        }

        private void DrawTabFooter(int tab, GameObject go)
        {
            switch (tab)
            {
                case 0:
                    DrawAnimationFooter();
                    break;
                case 1:
                    DrawVfxFinderFooter();
                    break;
                case 2:
                    DrawHierarchyFooter(go);
                    break;
                case 3:
                    DrawPsdFooter();
                    break;
                case 4:
                    DrawBrokenPathsFooter(go);
                    break;
                case 5:
                    DrawPivotFooter(go);
                    break;
            }
        }

        public static string[] GetProjectSortingLayerNames()
        {
            var layers = SortingLayer.layers;
            if (layers == null || layers.Length == 0)
            {
                return new[] { "Default" };
            }

            var names = new string[layers.Length];
            for (var i = 0; i < layers.Length; i++)
            {
                names[i] = layers[i].name;
            }

            return names;
        }

        public static string DrawSortingLayerPopup(GUIContent label, string currentLayerName)
        {
            var names = GetProjectSortingLayerNames();
            var idx = 0;
            for (var i = 0; i < names.Length; i++)
            {
                if (names[i] == currentLayerName)
                {
                    idx = i;
                    break;
                }
            }

            EditorGUI.BeginChangeCheck();
            var newIdx = EditorGUILayout.Popup(label, idx, names);
            if (EditorGUI.EndChangeCheck() && newIdx >= 0 && newIdx < names.Length)
            {
                return names[newIdx];
            }

            return currentLayerName;
        }

        public static bool TryGetTargetSortingInfo(GameObject go, out string sortingLayer, out int sortingOrder)
        {
            sortingLayer = "Default";
            sortingOrder = 0;
            if (go == null)
            {
                return false;
            }

            var r = go.GetComponent<Renderer>();
            if (r == null)
            {
                r = go.GetComponentInChildren<Renderer>(true);
            }

            if (r != null)
            {
                sortingLayer = r.sortingLayerName;
                sortingOrder = r.sortingOrder;
                return true;
            }

            var c = go.GetComponent<Canvas>();
            if (c == null)
            {
                c = go.GetComponentInChildren<Canvas>(true);
            }

            if (c != null)
            {
                sortingLayer = c.sortingLayerName;
                sortingOrder = c.sortingOrder;
                return true;
            }

            return false;
        }
    }
}
#endif
