#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// Animation Helper: ready-made motions to paste in the Animation window, VFX, hierarchy and PSD tools.
    /// </summary>
    public sealed partial class AnimationHelperEditorWindow : EditorWindow
    {
        private const string WindowTitle = "Animation Helper";
        private const string PrefsHeight = "AnimationHelper.Prefs.Height";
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

        private static readonly string[] HelperTabNames = { "Animation", "VFX", "Hierarchy", "PSD" };

        /// <summary>Default PPU of earlier versions, which stored it without the user choosing it.</summary>
        private const float LegacyDefaultPsdPixelsPerUnit = 100f;

        private const float DefaultJumpHeight = 1f;
        private const float DefaultDuration = 0.7f;
        private const float DefaultSquash = 0.3f;
        private const float DefaultStretch = 0.2f;
        private const int DefaultBounceCount = 2;
        private const float DefaultBounceStrength = 0.45f;
        private const float DefaultFrameRate = 60f;

        /// <summary>Vertical spacing between Hierarchy cards (including under tabs).</summary>
        private const float HierarchySectionSpacing = 10f;

        /// <summary>Vertical inset from the editor window top/bottom.</summary>
        private const float WindowPaddingV = 8f;

        /// <summary>Space after a section title (bold label) before its controls.</summary>
        private const float SpacingAfterSectionTitle = 4f;

        /// <summary>Space between major blocks (e.g. after intro HelpBox, before tabs).</summary>
        private const float SpacingMajorBlock = 12f;

        /// <summary>Space between subsections inside a panel (e.g. PNG vs SpriteRenderer).</summary>
        private const float SpacingSubsection = 10f;

        /// <summary>Space between stacked HelpBoxes at the bottom of a tab.</summary>
        private const float SpacingStackedHelpBox = 8f;

        /// <summary>Tight vertical gap inside Inspector-style foldouts (Animation tab).</summary>
        private const float SpacingJumpSubsection = 6f;

        /// <summary>Primary action buttons (Preview/Copy, Build hierarchy).</summary>
        private const float ButtonHeightPrimary = 28f;

        /// <summary>Secondary row buttons (browse, clear).</summary>
        private const float ButtonHeightStandard = 22f;

        // Serialized so that Undo covers them; EditorPrefs still holds the last used values.
        [SerializeField] private float jumpHeight = DefaultJumpHeight;
        [SerializeField] private float duration = DefaultDuration;
        [SerializeField] private float squashAmount = DefaultSquash;
        [SerializeField] private float stretchAmount = DefaultStretch;
        [SerializeField] private int bounceCount = DefaultBounceCount;
        [SerializeField] private float bounceStrength = DefaultBounceStrength;
        private string motionMessage = string.Empty;
        private MessageType motionMessageType = MessageType.None;
        private MotionCopyState copiedMotionState;

        /// <summary>Scene pick mode: create (selectionName)AnimPos at click, then (selectionName)Base wrapper.</summary>
        private static bool s_HierarchyAwaitingScenePickReparent;
        private static EntityId s_HierarchyScenePickReparentTargetEntityId;

        private string externalPsdFullPath = string.Empty;
        private UnityEngine.Object psdExportFolderAsset;
        private bool psdExportUseSubfolder = true;
        private string psdSortingLayerName = "Default";
        private float psdPixelsPerUnit = PsdLayerPngExporter.DefaultSpritePixelsPerUnit;
        private string hierarchySortingLayerName = "Default";
        private int hierarchySortingOrder = 0;
        private bool hierarchyIncludeChildren = true;
        private Vector2 windowScrollPos;

        /// <summary>Tab toolbar row height: one editor line plus vertical padding, with a 36px minimum so labels are not clipped on scaled UI.</summary>
        private static float HelperTabToolbarHeight =>
            Mathf.Max(36f, EditorGUIUtility.singleLineHeight + 16f);

        private GUIStyle _helperTabGridStyle;

        private GUIStyle HelperTabGridStyle
        {
            get
            {
                if (_helperTabGridStyle == null)
                {
                    _helperTabGridStyle = new GUIStyle(EditorStyles.toolbarButton);
                    var fs = EditorStyles.toolbarButton.fontSize;
                    if (fs < 8)
                    {
                        fs = 12;
                    }

                    _helperTabGridStyle.fontSize = Mathf.Clamp(fs, 11, 13);
                    _helperTabGridStyle.fontStyle = FontStyle.Bold;
                    _helperTabGridStyle.stretchHeight = false;
                    _helperTabGridStyle.alignment = TextAnchor.MiddleCenter;
                    // toolbarButton adds margins that ignore GUILayout.Height — flatten so row height is respected.
                    _helperTabGridStyle.margin = new RectOffset(0, 0, 0, 0);
                    var p = _helperTabGridStyle.padding;
                    _helperTabGridStyle.padding = new RectOffset(p.left + 6, p.right + 6, 4, 4);
                }

                // Re-apply: line height / UI scale can change while the window stays open.
                _helperTabGridStyle.fixedHeight = HelperTabToolbarHeight;
                return _helperTabGridStyle;
            }
        }

        private GUIStyle _sectionPanelStyle;

        /// <summary>HelpBox with slightly larger padding for tab content panels.</summary>
        private GUIStyle SectionPanelStyle
        {
            get
            {
                if (_sectionPanelStyle == null)
                {
                    _sectionPanelStyle = new GUIStyle(EditorStyles.helpBox);
                    var p = _sectionPanelStyle.padding;
                    // No extra horizontal inset: outer layout uses EditorStyles.inspectorDefaultMargins (same as Sprite Renderer / Inspector fields).
                    _sectionPanelStyle.padding = new RectOffset(
                        0,
                        0,
                        Mathf.Max(p.top, 12),
                        Mathf.Max(p.bottom, 12));
                }

                return _sectionPanelStyle;
            }
        }

        /// <summary>Horizontal inset similar to default Inspector content (avoid RectOffset static fields — not allowed on EditorWindow).</summary>
        private const int InspectorSideMarginPx = 13;

        /// <summary>While resizing or docking, position.width and EditorGUIUtility.currentViewWidth can differ for one frame. Use the larger value so the label column does not jump.</summary>
        private float HostViewWidthPixels()
        {
            var pw = position.width;
            var cv = EditorGUIUtility.currentViewWidth;
            if (pw > 1f && cv > 1f)
            {
                return Mathf.Max(pw, cv);
            }

            if (pw > 1f)
            {
                return pw;
            }

            if (cv > 1f)
            {
                return cv;
            }

            return 400f;
        }

        /// <summary>Matches the Inspector: label width = (hostViewWidth - 53) * 0.45... The 53px is Inspector chrome; 0.45 is the label ratio.</summary>
        private static float ComputeInspectorLabelWidth(float hostViewWidth)
        {
            const float kInspectorChrome = 53f;
            const float kLabelRatio = 0.45f;
            return Mathf.Clamp((hostViewWidth - kInspectorChrome) * kLabelRatio, 100f, 800f);
        }

        private static void DrawSectionTitle(string title)
        {
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
            EditorGUILayout.Space(SpacingAfterSectionTitle);
        }

        [MenuItem("Tools/Animation Helper")]
        private static void Open()
        {
            var w = GetWindow<AnimationHelperEditorWindow>(false, WindowTitle);
            w.minSize = new Vector2(340, 400);
        }

        private void OnEnable()
        {
            jumpHeight = EditorPrefs.GetFloat(PrefsHeight, DefaultJumpHeight);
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
            var exportFolderGuid = EditorPrefs.GetString(PrefsPsdExportFolderGuid, string.Empty);
            if (!string.IsNullOrEmpty(exportFolderGuid))
            {
                var fp = AssetDatabase.GUIDToAssetPath(exportFolderGuid);
                if (!string.IsNullOrEmpty(fp) && AssetDatabase.IsValidFolder(fp))
                {
                    psdExportFolderAsset = AssetDatabase.LoadAssetAtPath<DefaultAsset>(fp);
                }
            }

            SceneView.duringSceneGui -= HierarchyScenePickReparentGui;
            SceneView.duringSceneGui += HierarchyScenePickReparentGui;
            Undo.undoRedoPerformed += OnMotionUndoRedo;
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
            StopPreview();
            EditorApplication.update -= FollowSelectionWithCopiedMotion;
            SceneView.duringSceneGui -= HierarchyScenePickReparentGui;
            CancelScenePickReparentCore();
        }

        private void OnSelectionChange()
        {
            var go = Selection.activeGameObject;
            if (go != null && TryGetTargetSortingInfo(go, out var sLayer, out var sOrder))
            {
                hierarchySortingLayerName = sLayer;
                hierarchySortingOrder = sOrder;
            }

            Repaint();
        }

        private void OnGUI()
        {
            var prevLabelWidth = EditorGUIUtility.labelWidth;
            var prevWideMode = EditorGUIUtility.wideMode;
            var prevIndent = EditorGUI.indentLevel;
            EditorGUI.indentLevel = 0;

            var hostW = HostViewWidthPixels();

            // Same rules as the default Inspector IMGUI (Sprite Renderer, etc.) — wideMode uses same width as label column.
            EditorGUIUtility.wideMode = hostW > 330f;
            EditorGUIUtility.labelWidth = ComputeInspectorLabelWidth(hostW);

            try
            {
                OnGUIContent();
            }
            finally
            {
                EditorGUIUtility.labelWidth = prevLabelWidth;
                EditorGUIUtility.wideMode = prevWideMode;
                EditorGUI.indentLevel = prevIndent;
            }
        }

        private void OnGUIContent()
        {
            windowScrollPos = EditorGUILayout.BeginScrollView(windowScrollPos);
            EditorGUILayout.BeginHorizontal();
            GUILayout.Space(InspectorSideMarginPx);
            EditorGUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            GUILayout.Space(WindowPaddingV);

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

            var helperTab = Mathf.Clamp(EditorPrefs.GetInt(PrefsHelperTab, 0), 0, HelperTabNames.Length - 1);
            var tabH = HelperTabToolbarHeight;
            var tabStyle = HelperTabGridStyle;
            // SelectionGrid: one selected tab, equal cell width/height (Toolbar/Toggle row was uneven for some skins).
            var newHelperTab = GUILayout.SelectionGrid(
                helperTab,
                HelperTabNames,
                HelperTabNames.Length,
                tabStyle,
                GUILayout.Height(tabH),
                GUILayout.MinHeight(tabH),
                GUILayout.MaxHeight(tabH),
                GUILayout.ExpandWidth(true));

            if (newHelperTab != helperTab)
            {
                EditorPrefs.SetInt(PrefsHelperTab, newHelperTab);
            }

            helperTab = newHelperTab;

            EditorGUILayout.Space(HierarchySectionSpacing);

            if (helperTab == 0)
            {
                DrawAnimationTab(go);
            }

            if (helperTab == 1)
            {
                DrawVfxTab();
            }

            if (helperTab == 2)
            {
                DrawHierarchyTab(go);
            }

            if (helperTab == 3)
            {
                DrawPsdTab();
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

            if (go == null && helperTab == 0)
            {
                EditorGUILayout.Space(SpacingStackedHelpBox);
                EditorGUILayout.HelpBox("No GameObject selected.", MessageType.Warning);
            }
            else if (s_Animating)
            {
                EditorGUILayout.Space(SpacingStackedHelpBox);
                EditorGUILayout.LabelField(
                    $"Previewing \"{(s_Target != null ? s_Target.name : string.Empty)}\"" +
                    (s_PreviewPaused ? " — paused while you are in the Animation window" : "…"),
                    EditorStyles.wordWrappedMiniLabel);
            }

            GUILayout.Space(WindowPaddingV);
            EditorGUILayout.EndVertical();
            GUILayout.Space(InspectorSideMarginPx);
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.EndScrollView();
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
