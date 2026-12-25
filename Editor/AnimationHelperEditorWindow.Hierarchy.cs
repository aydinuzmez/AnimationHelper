#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    public sealed partial class AnimationHelperEditorWindow
    {
        private static GUIStyle s_ScenePickBannerLabelStyle;

        private static GUIStyle ScenePickBannerLabelStyle
        {
            get
            {
                if (s_ScenePickBannerLabelStyle == null)
                {
                    s_ScenePickBannerLabelStyle = new GUIStyle(EditorStyles.boldLabel)
                    {
                        normal = { textColor = Color.white },
                        wordWrap = true,
                        fontSize = 13,
                    };
                }

                return s_ScenePickBannerLabelStyle;
            }
        }

        private static readonly Color ScenePickBannerFill = new Color(0.5f, 0.06f, 0.06f, 0.96f);
        private static readonly Color ScenePickBannerTopAccent = new Color(1f, 0.38f, 0.38f, 1f);

        private void DrawHierarchyTab(GameObject go)
        {
            DrawHierarchySortingLayerSection(go);

            EditorGUILayout.Space(HierarchySectionSpacing);

            EditorGUILayout.BeginVertical(SectionPanelStyle);

            DrawSectionTitle("Hierarchy → clip path");
            EditorGUILayout.HelpBox(
                "A target clip must be selected. «1» saves the current path; then you can move, rename, or reparent the same object in the Hierarchy (all change the path). «2» writes matching paths in the clip to the new location.\n\n" +
                "More than one clip (Idle, Win…)? Pick the next clip above and press «2» again; the saved path stays until you clear it.",
                MessageType.Info);

            EditorGUILayout.Space(SpacingSubsection);

            var hasBaseline = !string.IsNullOrEmpty(reparentBaselinePath)
                && (!string.IsNullOrEmpty(reparentTargetGlobalId) || reparentTargetInstanceId != 0);
            using (new EditorGUI.DisabledScope(go == null || targetClip == null))
            {
                if (GUILayout.Button("1. Save path (selected object)", GUILayout.Height(ButtonHeightPrimary)))
                {
                    SaveReparentBaseline(go);
                }
            }

            if (targetClip == null)
            {
                EditorGUILayout.Space(SpacingStackedHelpBox);
                EditorGUILayout.HelpBox("Select a target Animation clip above to update clip paths.", MessageType.Warning);
            }

            EditorGUILayout.Space(4f);
            EditorGUILayout.LabelField(
                "Saved",
                hasBaseline
                    ? $"path: \"{reparentBaselinePath}\" | inst:{reparentTargetInstanceId} | gid: {TruncateForLabel(reparentTargetGlobalId, 44)}"
                    : "none",
                EditorStyles.miniLabel);

            using (new EditorGUI.DisabledScope(go == null || targetClip == null || !hasBaseline))
            {
                if (GUILayout.Button("2. Update clip paths (new Hierarchy)", GUILayout.Height(ButtonHeightPrimary)))
                {
                    ApplyClipPathsAfterManualReparent(go);
                }
            }

            using (new EditorGUI.DisabledScope(!hasBaseline))
            {
                if (GUILayout.Button("Clear saved path", GUILayout.Height(ButtonHeightStandard)))
                {
                    ClearReparentBaseline();
                }
            }

            if (!string.IsNullOrEmpty(reparentResultMessage))
            {
                EditorGUILayout.Space(SpacingStackedHelpBox);
                EditorGUILayout.HelpBox(reparentResultMessage, reparentResultType);
            }

            EditorGUILayout.EndVertical();

            EditorGUILayout.Space(HierarchySectionSpacing);

            EditorGUILayout.BeginVertical(SectionPanelStyle);
            DrawSectionTitle("AnimPos / Base (Scene pick)");
            var stem = go != null ? GetAnimPosHierarchyStemName(go.name) : "Selection";
            var stemLabel = TruncateForLabel(stem, 42);
            EditorGUILayout.HelpBox(
                "Left-click in the Scene view to confirm (raycast → else ground Y=0 → else 5m along the view).\n\n" +
                "• **AnimPos** — empty at the hit; the selection is parented under it (world pose kept).\n" +
                "• **Base** — duplicate local transform; **AnimPos** is parented under **Base**.\n\n" +
                $"Hierarchy: **{stemLabel}Base** → **{stemLabel}AnimPos** → selection.\n" +
                "**Cancel** (same button) or **Esc** in Scene — exit pick mode.",
                MessageType.Info);

            EditorGUILayout.Space(SpacingSubsection);

            if (s_HierarchyAwaitingScenePickReparent)
            {
                if (GUILayout.Button("Cancel pick", GUILayout.Height(ButtonHeightPrimary)))
                {
                    CancelScenePickReparent();
                }
            }
            else
            {
                using (new EditorGUI.DisabledScope(go == null))
                {
                    if (GUILayout.Button("Create AnimPos & Base at pick…", GUILayout.Height(ButtonHeightPrimary)))
                    {
                        BeginScenePickCreateEmptyReparent(go);
                    }
                }
            }

            if (s_HierarchyAwaitingScenePickReparent)
            {
                EditorGUILayout.Space(SpacingStackedHelpBox);
                EditorGUILayout.HelpBox(
                    "Pick mode: click in Scene to place AnimPos, or press Cancel / Esc to abort.",
                    MessageType.Info);
            }

            if (go == null)
            {
                EditorGUILayout.Space(SpacingStackedHelpBox);
                EditorGUILayout.HelpBox("Select a GameObject in the Hierarchy.", MessageType.Warning);
            }

            EditorGUILayout.EndVertical();
        }

        /// <summary>Removes trailing "AnimPos"/"Base" suffixes so re-running on an already-wrapped object does not produce names like "...AnimPosAnimPos".</summary>
        private static string GetAnimPosHierarchyStemName(string gameObjectName)
        {
            if (string.IsNullOrEmpty(gameObjectName))
            {
                return "Object";
            }

            var s = gameObjectName;
            var guard = 0;
            while (guard++ < 32)
            {
                var before = s;
                while (s.EndsWith("AnimPos", StringComparison.Ordinal))
                {
                    s = s.Substring(0, s.Length - "AnimPos".Length);
                }

                while (s.EndsWith("Base", StringComparison.Ordinal))
                {
                    s = s.Substring(0, s.Length - "Base".Length);
                }

                if (s == before)
                {
                    break;
                }
            }

            return string.IsNullOrEmpty(s) ? gameObjectName : s;
        }

        /// <summary>Creates "(stem)AnimPos" at the picked point and parents the selection under it. Then creates "(stem)Base" with the same local transform and parents AnimPos under Base.</summary>
        private static void CreatePivotAtScenePickAndParentSelection(GameObject childGo, Vector3 worldPickPosition)
        {
            if (childGo == null)
            {
                return;
            }

            var t = childGo.transform;
            var oldParent = t.parent;
            var siblingIndex = t.GetSiblingIndex();
            const string undoName = "Create AnimPos & Base at pick";

            var stem = GetAnimPosHierarchyStemName(childGo.name);
            var animPosName = stem + "AnimPos";
            var baseName = stem + "Base";

            Undo.IncrementCurrentGroup();

            var animPosGo = new GameObject(animPosName);
            Undo.RegisterCreatedObjectUndo(animPosGo, undoName);
            var animPosTf = animPosGo.transform;

            Undo.SetTransformParent(animPosTf, oldParent, undoName);
            Undo.RecordObject(animPosTf, undoName);
            animPosTf.SetSiblingIndex(siblingIndex);
            animPosTf.position = worldPickPosition;
            animPosTf.rotation = Quaternion.identity;
            animPosTf.localScale = Vector3.one;

            Undo.SetTransformParent(t, animPosTf, undoName);

            var animPosParent = animPosTf.parent;
            var animPosSiblingIndex = animPosTf.GetSiblingIndex();
            var copyLocalPos = animPosTf.localPosition;
            var copyLocalRot = animPosTf.localRotation;
            var copyLocalScl = animPosTf.localScale;

            var baseGo = new GameObject(baseName);
            Undo.RegisterCreatedObjectUndo(baseGo, undoName);
            var baseTf = baseGo.transform;
            Undo.SetTransformParent(baseTf, animPosParent, undoName);
            Undo.RecordObject(baseTf, undoName);
            baseTf.SetSiblingIndex(animPosSiblingIndex);
            baseTf.localPosition = copyLocalPos;
            baseTf.localRotation = copyLocalRot;
            baseTf.localScale = copyLocalScl;

            Undo.SetTransformParent(animPosTf, baseTf, undoName);

#if UNITY_2018_3_OR_NEWER
            if (PrefabUtility.IsPartOfPrefabInstance(baseGo))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(baseTf);
            }

            if (PrefabUtility.IsPartOfPrefabInstance(animPosGo))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(animPosTf);
            }

            if (PrefabUtility.IsPartOfPrefabInstance(childGo))
            {
                PrefabUtility.RecordPrefabInstancePropertyModifications(t);
            }
#endif

            Undo.SetCurrentGroupName(undoName);
            Selection.activeGameObject = animPosGo;
        }

        private void BeginScenePickCreateEmptyReparent(GameObject go)
        {
            if (go == null)
            {
                return;
            }

            s_HierarchyAwaitingScenePickReparent = true;
            s_HierarchyScenePickReparentTargetEntityId = go.GetEntityId();
            SceneView.RepaintAll();
            Repaint();
        }

        /// <summary>Clears Scene pick mode (Esc, Cancel button, or window closed).</summary>
        private static void CancelScenePickReparentCore()
        {
            s_HierarchyAwaitingScenePickReparent = false;
            s_HierarchyScenePickReparentTargetEntityId = EntityId.None;
            SceneView.RepaintAll();
            RepaintAnimationHelperWindows();
        }

        private void CancelScenePickReparent()
        {
            if (!s_HierarchyAwaitingScenePickReparent)
            {
                return;
            }

            CancelScenePickReparentCore();
            Repaint();
        }

        private static void HierarchyScenePickReparentGui(SceneView sceneView)
        {
            if (!s_HierarchyAwaitingScenePickReparent)
            {
                return;
            }

            Handles.BeginGUI();
            const string pickBannerText =
                "Animation Helper — Scene click: place AnimPos at hit, add Base. Cancel (window) or Esc — abort.";
            const float bannerMarginLeft = 18f;
            const float bannerMarginTop = 16f;
            const float bannerMarginRight = 14f;
            var bannerW = Mathf.Min(540f, sceneView.position.width - bannerMarginLeft - bannerMarginRight);
            var labelStyle = ScenePickBannerLabelStyle;
            var textH = labelStyle.CalcHeight(new GUIContent(pickBannerText), bannerW - 24f);
            var bannerH = Mathf.Max(76f, textH + 24f);
            var bannerRect = new Rect(bannerMarginLeft, bannerMarginTop, bannerW, bannerH);
            EditorGUI.DrawRect(bannerRect, ScenePickBannerFill);
            EditorGUI.DrawRect(new Rect(bannerRect.x, bannerRect.y, bannerRect.width, 3f), ScenePickBannerTopAccent);
            GUI.Label(new Rect(bannerRect.x + 12f, bannerRect.y + 10f, bannerRect.width - 24f, bannerRect.height - 20f), pickBannerText, labelStyle);
            Handles.EndGUI();

            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                CancelScenePickReparentCore();
                e.Use();
                return;
            }

            if (e.type != EventType.MouseDown || e.button != 0 || e.alt)
            {
                return;
            }

            if (EditorWindow.mouseOverWindow != sceneView)
            {
                return;
            }

            var ray = HandleUtility.GUIPointToWorldRay(e.mousePosition);
            Vector3 worldPt;
            if (Physics.Raycast(ray, out RaycastHit hit, 1e5f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                worldPt = hit.point;
            }
            else if (TryIntersectWorldYPlane(ray, 0f, out worldPt))
            {
            }
            else
            {
                worldPt = ray.origin + ray.direction.normalized * 5f;
            }

            var go = EditorUtility.EntityIdToObject(s_HierarchyScenePickReparentTargetEntityId) as GameObject;
            s_HierarchyAwaitingScenePickReparent = false;
            s_HierarchyScenePickReparentTargetEntityId = EntityId.None;
            e.Use();

            if (go != null)
            {
                CreatePivotAtScenePickAndParentSelection(go, worldPt);
            }

            SceneView.RepaintAll();
            RepaintAnimationHelperWindows();
        }

        private static bool TryIntersectWorldYPlane(Ray ray, float planeY, out Vector3 hitPoint)
        {
            var dir = ray.direction;
            if (Mathf.Abs(dir.y) < 1e-5f)
            {
                hitPoint = default;
                return false;
            }

            var tRay = (planeY - ray.origin.y) / dir.y;
            if (tRay < 0f)
            {
                hitPoint = default;
                return false;
            }

            hitPoint = ray.origin + dir * tRay;
            return true;
        }

        private static void RepaintAnimationHelperWindows()
        {
            var windows = Resources.FindObjectsOfTypeAll<AnimationHelperEditorWindow>();
            for (var i = 0; i < windows.Length; i++)
            {
                windows[i].Repaint();
            }
        }

        private void SaveReparentBaseline(GameObject go)
        {
            if (go == null || targetClip == null)
            {
                return;
            }

            ResolveAnimationRoot(go.transform, targetClip, out var motionRoot, out _);
            if (motionRoot == null || !IsTransformUnderMotionRoot(go.transform, motionRoot))
            {
                EditorUtility.DisplayDialog(
                    "Animation Helper",
                    "Selected object is not under the animation root or the root could not be resolved.",
                    "OK");
                return;
            }

            ClearReparentBaseline();
            reparentBaselinePath = AnimationUtility.CalculateTransformPath(go.transform, motionRoot);
            reparentTargetInstanceId = go.transform.GetInstanceID();
            reparentMotionRootInstanceId = motionRoot.GetInstanceID();
            reparentTargetGlobalId = GlobalObjectId.GetGlobalObjectIdSlow(go).ToString();
            reparentMotionRootGlobalId = GlobalObjectId.GetGlobalObjectIdSlow(motionRoot.gameObject).ToString();
        }

        private void ApplyClipPathsAfterManualReparent(GameObject go)
        {
            if (go == null || targetClip == null)
            {
                return;
            }

            if (!SelectionMatchesReparentTarget(go))
            {
                EditorUtility.DisplayDialog(
                    "Animation Helper",
                    "Select the same GameObject you used for «1. Save path» (instance / GlobalObjectId mismatch).",
                    "OK");
                return;
            }

            ResolveAnimationRoot(go.transform, targetClip, out var motionRoot, out _);
            if (motionRoot == null || !MotionRootMatchesSaved(motionRoot))
            {
                EditorUtility.DisplayDialog(
                    "Animation Helper",
                    "Animation root does not match the saved baseline (Animator/scene may have changed). Refresh the save.",
                    "OK");
                return;
            }

            if (!IsTransformUnderMotionRoot(go.transform, motionRoot))
            {
                EditorUtility.DisplayDialog(
                    "Animation Helper",
                    "Object is outside the animation root; clip paths cannot be updated.",
                    "OK");
                return;
            }

            var newPath = AnimationUtility.CalculateTransformPath(go.transform, motionRoot);
            if (reparentBaselinePath == newPath)
            {
                EditorUtility.DisplayDialog(
                    "Animation Helper",
                    "Path did not change (no move/rename in Hierarchy, or same path).",
                    "OK");
                return;
            }

            // When the new path starts with the old one, a second pass would match its own result and nest the path again.
            if (reparentUpdatedClips.Contains(targetClip)
                && newPath.StartsWith(reparentBaselinePath + "/", StringComparison.Ordinal)
                && !EditorUtility.DisplayDialog(
                    "Animation Helper",
                    $"\"{targetClip.name}\" was already updated with this saved path. Continue only if you undid that update.",
                    "Update again",
                    "Cancel"))
            {
                return;
            }

            Undo.IncrementCurrentGroup();
            Undo.RegisterCompleteObjectUndo(targetClip, "Hierarchy clip path update");
            var movedCurves = ReplaceAnimationClipHierarchyPaths(targetClip, reparentBaselinePath, newPath);
            Undo.SetCurrentGroupName("Hierarchy → clip path");

            if (movedCurves == 0)
            {
                reparentResultType = MessageType.Warning;
                reparentResultMessage =
                    $"No curves in \"{targetClip.name}\" use the saved path \"{reparentBaselinePath}\". The clip was not changed.";
                return;
            }

            EditorUtility.SetDirty(targetClip);
            if (!reparentUpdatedClips.Contains(targetClip))
            {
                reparentUpdatedClips.Add(targetClip);
            }

            reparentResultType = MessageType.Info;
            reparentResultMessage =
                $"Updated {movedCurves} curve(s) in \"{targetClip.name}\": \"{reparentBaselinePath}\" → \"{newPath}\".";
        }

        private void ClearReparentBaseline()
        {
            reparentUpdatedClips.Clear();
            reparentResultMessage = string.Empty;
            reparentResultType = MessageType.None;
            reparentBaselinePath = string.Empty;
            reparentTargetInstanceId = 0;
            reparentMotionRootInstanceId = 0;
            reparentTargetGlobalId = string.Empty;
            reparentMotionRootGlobalId = string.Empty;
        }

        private bool SelectionMatchesReparentTarget(GameObject go)
        {
            if (go == null)
            {
                return false;
            }

            if (reparentTargetInstanceId != 0 && go.transform.GetInstanceID() == reparentTargetInstanceId)
            {
                return true;
            }

            if (string.IsNullOrEmpty(reparentTargetGlobalId))
            {
                return false;
            }

            if (!GlobalObjectId.TryParse(reparentTargetGlobalId, out var gid))
            {
                return false;
            }

            var obj = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid);
            if (obj == null)
            {
                return false;
            }

            if (obj is GameObject g)
            {
                return g == go;
            }

            if (obj is Transform t)
            {
                return t.gameObject == go;
            }

            return false;
        }

        private bool MotionRootMatchesSaved(Transform motionRoot)
        {
            if (motionRoot == null)
            {
                return false;
            }

            if (reparentMotionRootInstanceId != 0 && motionRoot.GetInstanceID() == reparentMotionRootInstanceId)
            {
                return true;
            }

            if (string.IsNullOrEmpty(reparentMotionRootGlobalId))
            {
                return false;
            }

            if (!GlobalObjectId.TryParse(reparentMotionRootGlobalId, out var gid))
            {
                return false;
            }

            var obj = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(gid);
            if (obj is GameObject g)
            {
                return g.transform == motionRoot;
            }

            if (obj is Transform t)
            {
                return t == motionRoot;
            }

            return false;
        }

        private static string TruncateForLabel(string s, int maxChars)
        {
            if (string.IsNullOrEmpty(s))
            {
                return "—";
            }

            return s.Length <= maxChars ? s : s.Substring(0, maxChars) + "…";
        }

        private static bool IsTransformUnderMotionRoot(Transform t, Transform motionRoot)
        {
            if (t == null || motionRoot == null)
            {
                return false;
            }

            if (t == motionRoot)
            {
                return true;
            }

            return t.IsChildOf(motionRoot);
        }

        private static string RemapHierarchyPath(string path, string oldSegmentPath, string newSegmentPath)
        {
            if (oldSegmentPath == newSegmentPath)
            {
                return path;
            }

            if (path == oldSegmentPath)
            {
                return newSegmentPath;
            }

            if (!string.IsNullOrEmpty(oldSegmentPath)
                && path.Length > oldSegmentPath.Length
                && path.StartsWith(oldSegmentPath + "/", StringComparison.Ordinal))
            {
                return newSegmentPath + path.Substring(oldSegmentPath.Length);
            }

            return path;
        }

        /// <summary>Returns how many curves were moved from <paramref name="oldPath" /> to <paramref name="newPath" />.</summary>
        private static int ReplaceAnimationClipHierarchyPaths(AnimationClip clip, string oldPath, string newPath)
        {
            if (clip == null || oldPath == newPath)
            {
                return 0;
            }

            var floatBindings = AnimationUtility.GetCurveBindings(clip);
            var floatMoves = new List<(EditorCurveBinding from, EditorCurveBinding to, AnimationCurve curve)>();
            for (var i = 0; i < floatBindings.Length; i++)
            {
                var binding = floatBindings[i];
                var remapped = RemapHierarchyPath(binding.path, oldPath, newPath);
                if (remapped == binding.path)
                {
                    continue;
                }

                var curve = AnimationUtility.GetEditorCurve(clip, binding);
                if (curve == null)
                {
                    continue;
                }

                var toBinding = binding;
                toBinding.path = remapped;
                floatMoves.Add((binding, toBinding, curve));
            }

            for (var i = 0; i < floatMoves.Count; i++)
            {
                AnimationUtility.SetEditorCurve(clip, floatMoves[i].from, null);
            }

            for (var i = 0; i < floatMoves.Count; i++)
            {
                var m = floatMoves[i];
                AnimationUtility.SetEditorCurve(clip, m.to, m.curve);
            }

            var objBindings = AnimationUtility.GetObjectReferenceCurveBindings(clip);
            var objMoves = new List<(EditorCurveBinding from, EditorCurveBinding to, ObjectReferenceKeyframe[] keys)>();
            for (var i = 0; i < objBindings.Length; i++)
            {
                var binding = objBindings[i];
                var remapped = RemapHierarchyPath(binding.path, oldPath, newPath);
                if (remapped == binding.path)
                {
                    continue;
                }

                var keys = AnimationUtility.GetObjectReferenceCurve(clip, binding);
                if (keys == null)
                {
                    continue;
                }

                var toBinding = binding;
                toBinding.path = remapped;
                objMoves.Add((binding, toBinding, keys));
            }

            for (var i = 0; i < objMoves.Count; i++)
            {
                AnimationUtility.SetObjectReferenceCurve(clip, objMoves[i].from, null);
            }

            for (var i = 0; i < objMoves.Count; i++)
            {
                var m = objMoves[i];
                AnimationUtility.SetObjectReferenceCurve(clip, m.to, m.keys);
            }

            return floatMoves.Count + objMoves.Count;
        }

        private static void ResolveAnimationRoot(Transform selected, AnimationClip clip, out Transform motionRoot, out string curvePath)
        {
            curvePath = string.Empty;
            motionRoot = selected;

            if (selected == null)
            {
                return;
            }

            var animator = selected.GetComponentInParent<Animator>(true);
            if (animator != null)
            {
                motionRoot = animator.transform;
                curvePath = string.Empty;
                return;
            }

            var legacy = selected.GetComponentInParent<Animation>(true);
            if (legacy != null)
            {
                motionRoot = legacy.transform;
                curvePath = string.Empty;
                return;
            }

            if (clip != null && TryGetShortestTransformPathFromClip(clip, out var fromClip))
            {
                curvePath = fromClip;
                var sceneRoot = selected.root;
                var found = string.IsNullOrEmpty(fromClip) ? sceneRoot : sceneRoot.Find(fromClip);
                motionRoot = found != null ? found : selected;
                if (found == null)
                {
                    curvePath = string.Empty;
                }

                return;
            }

            motionRoot = selected;
            curvePath = string.Empty;
        }

        private static bool TryGetShortestTransformPathFromClip(AnimationClip clip, out string path)
        {
            path = string.Empty;
            if (clip == null)
            {
                return false;
            }

            var bindings = AnimationUtility.GetCurveBindings(clip);
            string bestPath = null;
            var bestDepth = int.MaxValue;

            for (var i = 0; i < bindings.Length; i++)
            {
                var b = bindings[i];
                if (b.type != typeof(Transform))
                {
                    continue;
                }

                if (!b.propertyName.StartsWith("m_LocalPosition") && !b.propertyName.StartsWith("m_LocalScale"))
                {
                    continue;
                }

                var depth = string.IsNullOrEmpty(b.path) ? 0 : b.path.Split('/').Length;
                if (depth < bestDepth)
                {
                    bestDepth = depth;
                    bestPath = b.path;
                }
            }

            if (bestPath == null)
            {
                return false;
            }

            path = bestPath ?? string.Empty;
            return true;
        }

        private void DrawHierarchySortingLayerSection(GameObject go)
        {
            EditorGUILayout.BeginVertical(SectionPanelStyle);

            DrawSectionTitle("Sorting Layer & Order");
            EditorGUILayout.HelpBox(
                "Seçili GameObject ve alt objelerindeki Renderer (SpriteRenderer, ParticleSystem vb.) ve Canvas bileşenlerinin Sorting Layer ve Order in Layer değerlerini düzenleyin.\n\n" +
                "Sıralamayı üst Canvas'tan alan iç Canvas'lar (Override Sorting kapalı) doğrudan seçilmedikçe atlanır.",
                MessageType.Info);

            EditorGUILayout.Space(SpacingSubsection);

            if (go == null)
            {
                EditorGUILayout.HelpBox("Hierarchy'de bir GameObject seçin.", MessageType.Warning);
                EditorGUILayout.EndVertical();
                return;
            }

            var selectionList = Selection.gameObjects;
            var renderers = GetTargetRenderers(selectionList, hierarchyIncludeChildren);
            var canvases = GetTargetCanvases(selectionList, hierarchyIncludeChildren);
            var totalCount = renderers.Count + canvases.Count;

            string targetSummary;
            if (selectionList != null && selectionList.Length > 1)
            {
                targetSummary = $"{selectionList.Length} nesne seçili ({totalCount} renderer/canvas)";
            }
            else
            {
                targetSummary = $"\"{go.name}\" {(hierarchyIncludeChildren ? "ve alt objeleri" : "")} ({totalCount} renderer/canvas)";
            }

            EditorGUILayout.LabelField("Hedef", targetSummary, EditorStyles.miniLabel);

            if (totalCount > 0)
            {
                GetSortingStatus(renderers, canvases, out var currentLayer, out var currentOrder);
                EditorGUILayout.LabelField("Mevcut Durum", $"Layer: {currentLayer} | Order: {currentOrder}", EditorStyles.miniLabel);
            }
            else
            {
                EditorGUILayout.HelpBox(
                    $"Seçili nesnede{(hierarchyIncludeChildren ? " veya alt objelerinde" : "")} Renderer ya da Canvas bileşeni bulunamadı.",
                    MessageType.Warning);
            }

            EditorGUILayout.Space(4f);

            hierarchySortingLayerName = DrawSortingLayerPopup(
                new GUIContent("Sorting Layer", "Uygulanacak Sorting Layer"),
                hierarchySortingLayerName);

            using (new EditorGUILayout.HorizontalScope())
            {
                hierarchySortingOrder = EditorGUILayout.IntField(
                    new GUIContent("Order in Layer", "Uygulanacak Order in Layer"),
                    hierarchySortingOrder);

                using (new EditorGUI.DisabledScope(totalCount == 0))
                {
                    if (GUILayout.Button("-1", GUILayout.Width(36), GUILayout.Height(ButtonHeightStandard)))
                    {
                        ShiftSortingOrder(renderers, canvases, -1);
                    }

                    if (GUILayout.Button("+1", GUILayout.Width(36), GUILayout.Height(ButtonHeightStandard)))
                    {
                        ShiftSortingOrder(renderers, canvases, +1);
                    }
                }
            }

            hierarchyIncludeChildren = EditorGUILayout.Toggle(
                new GUIContent("Alt objeleri dahil et (Include children)", "Seçili nesnenin alt hiyerarşisindeki tüm renderer'ları kapsar."),
                hierarchyIncludeChildren);

            EditorGUILayout.Space(SpacingSubsection);

            using (new EditorGUI.DisabledScope(totalCount == 0))
            {
                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Sorting Layer'ı Uygula", GUILayout.Height(ButtonHeightPrimary)))
                    {
                        ApplySortingLayerToTargets(renderers, canvases, hierarchySortingLayerName, false, 0, false);
                    }

                    if (GUILayout.Button("Layer ve Order'ı Uygula", GUILayout.Height(ButtonHeightPrimary)))
                    {
                        RequestApplySortingOrder(renderers, canvases, hierarchySortingLayerName, hierarchySortingOrder);
                    }
                }

                EditorGUILayout.Space(4f);

                using (new EditorGUILayout.HorizontalScope())
                {
                    if (GUILayout.Button("Sadece Order'ı Uygula", GUILayout.Height(ButtonHeightStandard)))
                    {
                        RequestApplySortingOrder(renderers, canvases, null, hierarchySortingOrder);
                    }

                    if (GUILayout.Button("Seçiliden Al", GUILayout.Height(ButtonHeightStandard)))
                    {
                        if (TryGetTargetSortingInfo(go, out var sLayer, out var sOrder))
                        {
                            hierarchySortingLayerName = sLayer;
                            hierarchySortingOrder = sOrder;
                        }
                    }
                }
            }

            EditorGUILayout.EndVertical();
        }

        private static List<Renderer> GetTargetRenderers(GameObject[] selection, bool includeChildren)
        {
            var list = new List<Renderer>();
            if (selection == null) return list;

            foreach (var sGo in selection)
            {
                if (sGo == null) continue;
                if (includeChildren)
                {
                    var rends = sGo.GetComponentsInChildren<Renderer>(true);
                    foreach (var r in rends)
                    {
                        if (r != null && !list.Contains(r))
                        {
                            list.Add(r);
                        }
                    }
                }
                else
                {
                    var rends = sGo.GetComponents<Renderer>();
                    foreach (var r in rends)
                    {
                        if (r != null && !list.Contains(r))
                        {
                            list.Add(r);
                        }
                    }
                }
            }

            return list;
        }

        private static List<Canvas> GetTargetCanvases(GameObject[] selection, bool includeChildren)
        {
            var list = new List<Canvas>();
            if (selection == null) return list;

            foreach (var sGo in selection)
            {
                if (sGo == null) continue;
                if (includeChildren)
                {
                    var canvases = sGo.GetComponentsInChildren<Canvas>(true);
                    foreach (var c in canvases)
                    {
                        if (c != null && !list.Contains(c)
                            && (!InheritsCanvasSorting(c) || Array.IndexOf(selection, c.gameObject) >= 0))
                        {
                            list.Add(c);
                        }
                    }
                }
                else
                {
                    var canvases = sGo.GetComponents<Canvas>();
                    foreach (var c in canvases)
                    {
                        if (c != null && !list.Contains(c))
                        {
                            list.Add(c);
                        }
                    }
                }
            }

            return list;
        }

        /// <summary>True for a nested Canvas that draws with its parent Canvas; writing an order to it would detach it.</summary>
        private static bool InheritsCanvasSorting(Canvas canvas)
        {
            var parent = canvas.transform.parent;
            return !canvas.overrideSorting && parent != null && parent.GetComponentInParent<Canvas>(true) != null;
        }

        private static bool TryGetSortingOrderRange(List<Renderer> renderers, List<Canvas> canvases, out int min, out int max)
        {
            min = int.MaxValue;
            max = int.MinValue;
            foreach (var r in renderers)
            {
                if (r == null) continue;
                min = Mathf.Min(min, r.sortingOrder);
                max = Mathf.Max(max, r.sortingOrder);
            }

            foreach (var c in canvases)
            {
                if (c == null) continue;
                min = Mathf.Min(min, c.sortingOrder);
                max = Mathf.Max(max, c.sortingOrder);
            }

            return min <= max;
        }

        /// <summary>
        /// Applies the order; when the targets have different orders, first asks whether to keep their relative order.
        /// Runs after the current GUI event because the dialog would break its layout pass.
        /// </summary>
        private static void RequestApplySortingOrder(List<Renderer> renderers, List<Canvas> canvases, string layerName, int order)
        {
            EditorApplication.delayCall += () =>
            {
                var keepRelative = false;
                if (TryGetSortingOrderRange(renderers, canvases, out var min, out var max) && min != max)
                {
                    var choice = EditorUtility.DisplayDialogComplex(
                        "Order değerleri farklı",
                        $"Hedefteki {renderers.Count + canvases.Count} renderer/canvas'ın order değerleri farklı ({min} ile {max} arası).\n\n" +
                        $"Sırayı koru: en düşük order {order} olur, diğerleri aynı farkla kayar.\n" +
                        $"Hepsini eşitle: tümü {order} olur, parçaların çizim sırası bozulabilir.",
                        "Sırayı koru",
                        "Vazgeç",
                        "Hepsini eşitle");
                    if (choice == 1)
                    {
                        return;
                    }

                    keepRelative = choice == 0;
                }

                ApplySortingLayerToTargets(renderers, canvases, layerName, true, order, keepRelative);
                RepaintAnimationHelperWindows();
            };
        }

        private static void GetSortingStatus(List<Renderer> renderers, List<Canvas> canvases, out string layerStatus, out string orderStatus)
        {
            string firstLayer = null;
            int? firstOrder = null;
            bool mixedLayer = false;
            bool mixedOrder = false;

            if (renderers != null)
            {
                foreach (var r in renderers)
                {
                    if (r == null) continue;
                    if (firstLayer == null) firstLayer = r.sortingLayerName;
                    else if (firstLayer != r.sortingLayerName) mixedLayer = true;

                    if (!firstOrder.HasValue) firstOrder = r.sortingOrder;
                    else if (firstOrder.Value != r.sortingOrder) mixedOrder = true;
                }
            }

            if (canvases != null)
            {
                foreach (var c in canvases)
                {
                    if (c == null) continue;
                    if (firstLayer == null) firstLayer = c.sortingLayerName;
                    else if (firstLayer != c.sortingLayerName) mixedLayer = true;

                    if (!firstOrder.HasValue) firstOrder = c.sortingOrder;
                    else if (firstOrder.Value != c.sortingOrder) mixedOrder = true;
                }
            }

            layerStatus = mixedLayer ? "«Mixed»" : (firstLayer ?? "None");
            orderStatus = mixedOrder ? "«Mixed»" : (firstOrder.HasValue ? firstOrder.Value.ToString() : "None");
        }

        private static void ApplySortingLayerToTargets(List<Renderer> renderers, List<Canvas> canvases, string layerName, bool applyOrder, int order, bool keepRelative)
        {
            var delta = keepRelative && TryGetSortingOrderRange(renderers, canvases, out var minOrder, out _) ? order - minOrder : 0;
            var objectsToRecord = new List<UnityEngine.Object>();
            if (renderers != null)
            {
                foreach (var r in renderers)
                {
                    if (r != null) objectsToRecord.Add(r);
                }
            }

            if (canvases != null)
            {
                foreach (var c in canvases)
                {
                    if (c != null) objectsToRecord.Add(c);
                }
            }

            if (objectsToRecord.Count == 0) return;

            Undo.RecordObjects(objectsToRecord.ToArray(), "Change Sorting Layer/Order");

            int layerId = !string.IsNullOrEmpty(layerName) ? SortingLayer.NameToID(layerName) : 0;

            if (renderers != null)
            {
                foreach (var r in renderers)
                {
                    if (r == null) continue;
                    if (!string.IsNullOrEmpty(layerName))
                    {
                        r.sortingLayerName = layerName;
                        if (layerId != 0) r.sortingLayerID = layerId;
                    }
                    if (applyOrder)
                    {
                        r.sortingOrder = keepRelative ? r.sortingOrder + delta : order;
                    }
                    EditorUtility.SetDirty(r);
                }
            }

            if (canvases != null)
            {
                foreach (var c in canvases)
                {
                    if (c == null) continue;
                    c.overrideSorting = true;
                    if (!string.IsNullOrEmpty(layerName))
                    {
                        c.sortingLayerName = layerName;
                        if (layerId != 0) c.sortingLayerID = layerId;
                    }
                    if (applyOrder)
                    {
                        c.sortingOrder = keepRelative ? c.sortingOrder + delta : order;
                    }
                    EditorUtility.SetDirty(c);
                }
            }
        }

        private static void ShiftSortingOrder(List<Renderer> renderers, List<Canvas> canvases, int delta)
        {
            var objectsToRecord = new List<UnityEngine.Object>();
            if (renderers != null)
            {
                foreach (var r in renderers)
                {
                    if (r != null) objectsToRecord.Add(r);
                }
            }

            if (canvases != null)
            {
                foreach (var c in canvases)
                {
                    if (c != null) objectsToRecord.Add(c);
                }
            }

            if (objectsToRecord.Count == 0) return;

            Undo.RecordObjects(objectsToRecord.ToArray(), "Shift Sorting Order");

            if (renderers != null)
            {
                foreach (var r in renderers)
                {
                    if (r == null) continue;
                    r.sortingOrder += delta;
                    EditorUtility.SetDirty(r);
                }
            }

            if (canvases != null)
            {
                foreach (var c in canvases)
                {
                    if (c == null) continue;
                    c.overrideSorting = true;
                    c.sortingOrder += delta;
                    EditorUtility.SetDirty(c);
                }
            }
        }
    }
}
#endif
