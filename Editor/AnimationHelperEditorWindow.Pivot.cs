#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AnimationHelper
{
    /// <summary>
    /// Pivot tab. An object gets two parents: Base holds the place and the rotation, Anim below it starts at zero
    /// and is the one to animate. The artwork keeps only its distance to the pivot and its own scale. The user can
    /// choose other name endings than "Base" and "Anim".
    /// </summary>
    public sealed partial class AnimationHelperEditorWindow
    {
        private const string PrefsPivotBaseEnding = "AnimationHelper.Prefs.PivotBaseEnding";
        private const string PrefsPivotAnimEnding = "AnimationHelper.Prefs.PivotAnimEnding";
        private const string DefaultBaseEnding = "Base";
        private const string DefaultAnimEnding = "Anim";
        /// <summary>The default of earlier versions, used all over the existing prefabs.</summary>
        private const string LegacyAnimEnding = "AnimPos";

        private static readonly string[] PositionProperties = { "m_LocalPosition", "m_AnchoredPosition" };
        private static readonly string[] PositionAndRotationProperties =
        {
            "m_LocalPosition", "m_AnchoredPosition", "m_LocalRotation", "localEulerAngles", "m_LocalEulerAngles"
        };

        /// <summary>What a new pivot, or moving an existing one, means for the selected object and its clips.</summary>
        private sealed class PivotPlan
        {
            public GameObject Selected;
            /// <summary>Set when the selection already is a pivot, which is then moved.</summary>
            public Transform Base;
            public Transform Anim;
            public string BaseName;
            public string AnimName;
            /// <summary>Clip paths that go through the object and get longer by the two new parents.</summary>
            public readonly List<BrokenClipPath> ClipPaths = new List<BrokenClipPath>();
            /// <summary>Clips whose own position or rotation keys do not fit the new place.</summary>
            public readonly HashSet<AnimationClip> UnfitClips = new HashSet<AnimationClip>();

            public bool IsMove => Anim != null;
            public Transform Frame => IsMove ? Anim : Selected.transform;
        }

        private PivotPlan pivotPlan;
        private bool pivotPlanOutdated = true;
        private bool pivotFixClipPaths = true;
        private bool pickingPivot;
        private EntityId pivotPickTarget;
        private string pivotMessage;
        private string pivotMessageDetails;
        private MessageType pivotMessageType;
        private GameObject pivotMessageTarget;

        private static string BaseEnding => GetPivotEnding(PrefsPivotBaseEnding, DefaultBaseEnding);

        private static string AnimEnding => GetPivotEnding(PrefsPivotAnimEnding, DefaultAnimEnding);

        private static string GetPivotEnding(string prefsKey, string defaultEnding)
        {
            var ending = EditorPrefs.GetString(prefsKey, defaultEnding).Trim();
            return ending.Length > 0 ? ending : defaultEnding;
        }

        private void DrawPivotEndingField(string label, string prefsKey, string defaultEnding)
        {
            EditorGUI.BeginChangeCheck();
            var ending = EditorGUILayout.TextField(
                new GUIContent(label, $"Added to the object's name for a new pivot. Empty means {defaultEnding}."),
                EditorPrefs.GetString(prefsKey, defaultEnding));
            if (EditorGUI.EndChangeCheck())
            {
                // A slash in a name breaks clip paths.
                EditorPrefs.SetString(prefsKey, ending.Replace("/", string.Empty));
                pivotPlanOutdated = true;
            }
        }

        /// <summary>The default endings and the old "AnimPos" always count, so pivots made before the user chose others are still found.</summary>
        private static bool IsBaseName(string objectName)
        {
            return objectName.EndsWith(BaseEnding, StringComparison.Ordinal)
                || objectName.EndsWith(DefaultBaseEnding, StringComparison.Ordinal);
        }

        private static bool IsAnimName(string objectName)
        {
            return objectName.EndsWith(AnimEnding, StringComparison.Ordinal)
                || objectName.EndsWith(DefaultAnimEnding, StringComparison.Ordinal)
                || objectName.EndsWith(LegacyAnimEnding, StringComparison.Ordinal);
        }

        private void DrawPivotTab(GameObject go)
        {
            // Only before a layout pass: the notes must be the same for all events of one frame.
            if (Event.current.type == EventType.Layout && (pivotPlanOutdated || pivotPlan?.Selected != go))
            {
                pivotPlanOutdated = false;
                pivotPlan = go != null ? BuildPivotPlan(go) : null;
            }

            DrawPivotEndingField("Base ending", PrefsPivotBaseEnding, DefaultBaseEnding);
            DrawPivotEndingField("Pivot ending", PrefsPivotAnimEnding, DefaultAnimEnding);
            EditorGUILayout.Space(GroupSpacing);

            var plan = pivotPlan;
            EditorGUILayout.LabelField("Base", plan?.BaseName ?? "–", QuietPathStyle);
            EditorGUILayout.LabelField("Pivot", plan?.AnimName ?? "–", QuietPathStyle);
            EditorGUILayout.LabelField("Object", plan == null ? "–" : GetArtworkName(plan), QuietPathStyle);
            if (plan == null)
            {
                return;
            }

            var clips = new HashSet<AnimationClip>();
            var readOnlyClips = new HashSet<AnimationClip>();
            foreach (var path in plan.ClipPaths)
            {
                clips.UnionWith(path.Clips);
                readOnlyClips.UnionWith(path.ReadOnlyClips);
            }

            if (clips.Count + readOnlyClips.Count + plan.UnfitClips.Count > 0)
            {
                EditorGUILayout.Space(GroupSpacing);
            }

            if (clips.Count > 0)
            {
                pivotFixClipPaths = EditorGUILayout.ToggleLeft(
                    new GUIContent("Fix clip paths", "Changes only paths, never keys."),
                    pivotFixClipPaths);
                var names = JoinClipNames(new List<AnimationClip>(clips));
                DrawNote(
                    pivotFixClipPaths ? $"These clips will follow the object: {names}" : $"These clips will lose the object: {names}",
                    pivotFixClipPaths ? QuietTextColor : WarningTextColor);
            }

            if (readOnlyClips.Count > 0)
            {
                DrawNote($"Read-only, will lose the object: {JoinClipNames(new List<AnimationClip>(readOnlyClips))}", WarningTextColor);
            }

            if (plan.UnfitClips.Count > 0)
            {
                DrawNote(GetUnfitKeysText(plan), WarningTextColor);
            }
        }

        private static string GetArtworkName(PivotPlan plan)
        {
            if (!plan.IsMove)
            {
                return plan.Selected != null ? plan.Selected.name : "–";
            }

            return plan.Anim.childCount == 1 ? plan.Anim.GetChild(0).name : $"{plan.Anim.childCount} objects";
        }

        private static string GetUnfitKeysText(PivotPlan plan)
        {
            var names = JoinClipNames(new List<AnimationClip>(plan.UnfitClips));
            return plan.IsMove
                ? $"These clips have position keys on {plan.BaseName} or on the artwork, which will not fit the new place: {names}"
                : $"These clips have position or rotation keys on the object itself, which will not fit below the pivot: {names}";
        }

        private void DrawPivotFooter(GameObject go)
        {
            if (pickingPivot)
            {
                DrawStatus(MessageType.Warning, "Click in the Scene view, or press Esc to cancel");
                if (GUILayout.Button("Cancel", GUILayout.Height(FooterButtonHeight)))
                {
                    StopPickingPivot();
                }

                return;
            }

            var plan = pivotPlan;
            var blocker = plan == null ? "Select an object in the Hierarchy" : GetPivotBlocker(plan);
            if (blocker != null)
            {
                DrawStatus(MessageType.Warning, blocker);
            }
            else if (!string.IsNullOrEmpty(pivotMessage) && pivotMessageTarget == go)
            {
                DrawStatus(pivotMessageType, pivotMessage, pivotMessageDetails);
            }
            else
            {
                DrawStatus(MessageType.None, plan.IsMove ? "Moves the pivot, the artwork stays" : "The artwork stays, the pivot starts at zero");
            }

            using (new EditorGUI.DisabledScope(blocker != null))
            {
                var label = plan != null && plan.IsMove ? "Move pivot in Scene…" : "Pick pivot in Scene…";
                var tooltip = plan != null && plan.IsMove
                    ? "Keys on the pivot are not changed; the motion turns around the new point."
                    : "Adds two parents: the base holds the place and rotation, the pivot below it is at zero and is the one to animate.";
                if (DrawMainButton(new GUIContent(label, tooltip)))
                {
                    StartPickingPivot(go);
                }
            }
        }

        /// <summary>Why the pivot cannot be made or moved now, or null.</summary>
        private static string GetPivotBlocker(PivotPlan plan)
        {
            if (plan.Selected == null)
            {
                return "Select an object in the Hierarchy";
            }

            var t = plan.Frame;
            if (EditorUtility.IsPersistent(t))
            {
                return "Open the prefab first";
            }

            if (AnimationMode.InAnimationMode())
            {
                // The poses on screen come from the clip, and recording would turn the change into keys.
                return "Turn off Preview in the Animation window";
            }

            var scale = t.lossyScale;
            if (Mathf.Approximately(scale.x * scale.y * scale.z, 0f))
            {
                return $"{t.name} has a scale of 0";
            }

            if (plan.IsMove)
            {
                return null;
            }

            var stage = PrefabStageUtility.GetPrefabStage(plan.Selected);
            if (stage != null && stage.prefabContentsRoot == plan.Selected)
            {
                return "Select a part below the prefab's root";
            }

            // Unity does not allow new parents inside an instance.
            return PrefabUtility.IsPartOfPrefabInstance(t) && !PrefabUtility.IsOutermostPrefabInstanceRoot(plan.Selected)
                ? "Part of a prefab. Open that prefab first"
                : null;
        }

        private PivotPlan BuildPivotPlan(GameObject go)
        {
            var plan = new PivotPlan { Selected = go };
            var t = go.transform;
            if (TryGetPivotPair(t, out plan.Base, out plan.Anim))
            {
                plan.BaseName = plan.Base.name;
                plan.AnimName = plan.Anim.name;
                CollectClipsWithKeys(plan.Base, PositionProperties, plan.UnfitClips);
                CollectChildClipsWithKeys(plan.Base, plan.Anim, plan.UnfitClips);
                CollectChildClipsWithKeys(plan.Anim, null, plan.UnfitClips);
                return plan;
            }

            var stem = GetPivotStemName(go.name);
            plan.BaseName = t.parent != null ? GameObjectUtility.GetUniqueNameForSibling(t.parent, stem + BaseEnding) : stem + BaseEnding;
            plan.AnimName = stem + AnimEnding;
            // Base takes the rotation, so rotation keys only stay right when there is none to take.
            CollectClipsWithKeys(
                t,
                t.localRotation == Quaternion.identity ? PositionProperties : PositionAndRotationProperties,
                plan.UnfitClips);
            for (var root = t.parent; root != null; root = root.parent)
            {
                if (IsAnimationRoot(root))
                {
                    CollectClipPathsThrough(t, root, plan.ClipPaths);
                }
            }

            return plan;
        }

        /// <summary>The selection is a pivot when it is an Anim below a Base, or a Base with one Anim.</summary>
        private static bool TryGetPivotPair(Transform t, out Transform baseTransform, out Transform anim)
        {
            baseTransform = null;
            anim = null;
            if (IsAnimName(t.name) && t.parent != null && IsBaseName(t.parent.name))
            {
                baseTransform = t.parent;
                anim = t;
            }
            else if (IsBaseName(t.name))
            {
                foreach (Transform child in t)
                {
                    if (!IsAnimName(child.name))
                    {
                        continue;
                    }

                    if (anim != null)
                    {
                        anim = null;
                        return false;
                    }

                    anim = child;
                }

                baseTransform = anim != null ? t : null;
            }

            return anim != null && anim.childCount > 0;
        }

        /// <summary>Drops the pivot endings, so a wrapped object does not get names like "AnimAnim".</summary>
        private static string GetPivotStemName(string objectName)
        {
            var endings = new[] { AnimEnding, BaseEnding, LegacyAnimEnding, DefaultAnimEnding, DefaultBaseEnding };
            var stem = objectName;
            string ending;
            while ((ending = Array.Find(endings, e => stem.EndsWith(e, StringComparison.Ordinal))) != null)
            {
                stem = stem.Substring(0, stem.Length - ending.Length);
            }

            return string.IsNullOrEmpty(stem) ? objectName : stem;
        }

        private static void CollectChildClipsWithKeys(Transform parent, Transform except, HashSet<AnimationClip> result)
        {
            foreach (Transform child in parent)
            {
                if (child != except)
                {
                    CollectClipsWithKeys(child, PositionProperties, result);
                }
            }
        }

        /// <summary>Adds the clips that animate one of the properties of the object itself.</summary>
        private static void CollectClipsWithKeys(Transform t, string[] properties, HashSet<AnimationClip> result)
        {
            for (var root = t; root != null; root = root.parent)
            {
                if (!IsAnimationRoot(root))
                {
                    continue;
                }

                var path = AnimationUtility.CalculateTransformPath(t, root);
                if (path.Length > 0 && root.Find(path) != t)
                {
                    continue;
                }

                foreach (var clip in GetClips(root))
                {
                    if (GetAllBindings(clip).Exists(binding => binding.path == path
                            && typeof(Transform).IsAssignableFrom(binding.type)
                            && Array.Exists(properties, p => binding.propertyName.StartsWith(p, StringComparison.Ordinal))))
                    {
                        result.Add(clip);
                    }
                }
            }
        }

        private static void CollectClipPathsThrough(Transform t, Transform root, List<BrokenClipPath> result)
        {
            var objectPath = AnimationUtility.CalculateTransformPath(t, root);
            if (root.Find(objectPath) != t)
            {
                // Another object with the same name comes first, and the clips animate that one.
                return;
            }

            var byPath = new Dictionary<string, BrokenClipPath>(StringComparer.Ordinal);
            foreach (var clip in GetClips(root))
            {
                var readOnly = (clip.hideFlags & HideFlags.NotEditable) != 0;
                foreach (var binding in GetAllBindings(clip))
                {
                    if (!IsPathThrough(binding.path, objectPath) || root.Find(binding.path) == null)
                    {
                        continue;
                    }

                    if (!byPath.TryGetValue(binding.path, out var entry))
                    {
                        entry = new BrokenClipPath { Root = root, MissingPath = binding.path };
                        byPath.Add(binding.path, entry);
                        result.Add(entry);
                    }

                    var clips = readOnly ? entry.ReadOnlyClips : entry.Clips;
                    if (!clips.Contains(clip))
                    {
                        clips.Add(clip);
                    }
                }
            }
        }

        private static bool IsPathThrough(string path, string objectPath)
        {
            return path.StartsWith(objectPath, StringComparison.Ordinal)
                && (path.Length == objectPath.Length || path[objectPath.Length] == '/');
        }

        private void ApplyPivot(GameObject go, Vector3 point)
        {
            StopPreview();
            var plan = BuildPivotPlan(go);
            if (GetPivotBlocker(plan) != null)
            {
                Repaint();
                return;
            }

            var fixPaths = pivotFixClipPaths && plan.ClipPaths.Exists(path => path.Clips.Count > 0);
            var warnings = new List<string>();
            if (plan.UnfitClips.Count > 0)
            {
                warnings.Add(GetUnfitKeysText(plan));
            }

            if (fixPaths)
            {
                plan.ClipPaths.ForEach(FindSiblingRootsUsingOldPath);
                FindOtherClipUsers(plan.ClipPaths, plan.ClipPaths[0].Root.gameObject);
                var wouldBreak = new HashSet<string>(StringComparer.Ordinal);
                plan.ClipPaths.ForEach(path => wouldBreak.UnionWith(path.WouldBreak));
                if (wouldBreak.Count > 0)
                {
                    warnings.Add($"The clips are shared. With the new paths they lose this object in: {string.Join(", ", wouldBreak)}");
                }
            }

            // Only asked when an animation gets worse; everything else is one undo away.
            if (warnings.Count > 0
                && !EditorUtility.DisplayDialog(
                    plan.IsMove ? "Move the pivot anyway?" : "Create the pivot anyway?",
                    string.Join("\n\n", warnings) + "\n\nNo key is changed. You can undo this.",
                    plan.IsMove ? "Move" : "Create",
                    "Cancel"))
            {
                return;
            }

            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            pivotMessageType = MessageType.None;
            pivotMessageDetails = null;
            if (plan.IsMove)
            {
                MovePivot(plan.Base, plan.Anim, point);
                pivotMessage = $"Moved {plan.AnimName}";
                pivotMessageTarget = go;
            }
            else
            {
                var anim = CreatePivot(go.transform, point, plan.BaseName, plan.AnimName);
                pivotMessage = $"Animate {plan.AnimName}, it is at zero";
                pivotMessageTarget = anim.gameObject;
                if (fixPaths)
                {
                    FixClipPathsAfterPivot(plan, go.transform);
                }

                Selection.activeGameObject = anim.gameObject;
            }

            Undo.SetCurrentGroupName(plan.IsMove ? "Move pivot" : "Create pivot");
            Undo.CollapseUndoOperations(group);
            RefreshClipOverview();
            SceneView.RepaintAll();
        }

        /// <summary>
        /// Puts Base and Anim above the object. Works in local space only, so Anim is exactly zero and nothing
        /// shifts below a stretched parent.
        /// </summary>
        private static Transform CreatePivot(Transform t, Vector3 point, string baseName, string animName)
        {
            const string undoName = "Create pivot";
            var parent = t.parent;
            var position = t.localPosition;
            var rotation = t.localRotation;
            var scale = t.localScale;
            var rect = t as RectTransform;
            var size = rect != null ? rect.rect.size : Vector2.zero;

            var baseTransform = CreatePivotObject(baseName, t.gameObject, rect != null);
            if (parent == null)
            {
                SceneManager.MoveGameObjectToScene(baseTransform.gameObject, t.gameObject.scene);
            }

            baseTransform.SetParent(parent, false);
            baseTransform.localPosition = parent != null ? parent.InverseTransformPoint(point) : point;
            baseTransform.localRotation = rotation;
            baseTransform.localScale = Vector3.one;

            var anim = CreatePivotObject(animName, t.gameObject, rect != null);
            anim.SetParent(baseTransform, false);
            anim.localPosition = Vector3.zero;
            anim.localRotation = Quaternion.identity;
            anim.localScale = Vector3.one;

            baseTransform.SetSiblingIndex(t.GetSiblingIndex());

            // Both, not only Base: otherwise undo deletes Anim while the object is still below it, and the object with it.
            Undo.RegisterCreatedObjectUndo(baseTransform.gameObject, undoName);
            Undo.RegisterCreatedObjectUndo(anim.gameObject, undoName);

            var offset = Quaternion.Inverse(rotation) * (position - baseTransform.localPosition);
            Undo.SetTransformParent(t, anim, false, undoName);
            Undo.RecordObject(t, undoName);
            t.localRotation = Quaternion.identity;
            t.localScale = scale;
            if (rect != null)
            {
                // A stretched rect would take the size of its new parent.
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, size.x);
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, size.y);
            }

            t.localPosition = offset;
            PrefabUtility.RecordPrefabInstancePropertyModifications(t);
            return anim;
        }

        private static Transform CreatePivotObject(string name, GameObject artwork, bool isRect)
        {
            var go = isRect ? new GameObject(name, typeof(RectTransform)) : new GameObject(name);
            go.layer = artwork.layer;
            if (isRect)
            {
                ((RectTransform)go.transform).sizeDelta = Vector2.zero;
            }

            return go.transform;
        }

        /// <summary>Moves Base and moves everything else back by the same amount, so only the pivot changes place.</summary>
        private static void MovePivot(Transform baseTransform, Transform anim, Vector3 point)
        {
            const string undoName = "Move pivot";
            var worldDelta = point - anim.position;
            var insideAnim = anim.InverseTransformVector(worldDelta);
            var insideBase = baseTransform.InverseTransformVector(worldDelta);
            var parent = baseTransform.parent;

            MoveLocally(baseTransform, parent != null ? parent.InverseTransformVector(worldDelta) : worldDelta, undoName);
            foreach (Transform child in baseTransform)
            {
                if (child != anim)
                {
                    MoveLocally(child, -insideBase, undoName);
                }
            }

            foreach (Transform child in anim)
            {
                MoveLocally(child, -insideAnim, undoName);
            }
        }

        private static void MoveLocally(Transform t, Vector3 delta, string undoName)
        {
            Undo.RecordObject(t, undoName);
            t.localPosition += delta;
            PrefabUtility.RecordPrefabInstancePropertyModifications(t);
        }

        private void FixClipPathsAfterPivot(PivotPlan plan, Transform t)
        {
            // Per clip, the object's old path and its new one; a clip can be played by several of the parents.
            var changes = new Dictionary<AnimationClip, Dictionary<string, string>>();
            foreach (var entry in plan.ClipPaths)
            {
                var newObjectPath = AnimationUtility.CalculateTransformPath(t, entry.Root);
                var oldObjectPath = newObjectPath.Substring(
                    0,
                    newObjectPath.Length - $"{plan.BaseName}/{plan.AnimName}/{t.name}".Length) + t.name;
                var newPath = newObjectPath + entry.MissingPath.Substring(oldObjectPath.Length);
                foreach (var clip in entry.Clips)
                {
                    if (!changes.TryGetValue(clip, out var paths))
                    {
                        paths = new Dictionary<string, string>(StringComparer.Ordinal);
                        changes.Add(clip, paths);
                    }

                    paths[entry.MissingPath] = newPath;
                }
            }

            var errors = new List<string>();
            var skipped = 0;
            foreach (var change in changes)
            {
                var result = AnimationClipPathRemapper.Remap(
                    change.Key,
                    path => change.Value.TryGetValue(path, out var newPath) ? newPath : path);
                skipped += result.SkippedPaths;
                if (result.Error != null)
                {
                    errors.Add(result.Error);
                }
            }

            pivotMessageDetails = $"Fixed the paths in: {JoinClipNames(new List<AnimationClip>(changes.Keys))}. Save the project to keep it.";
            if (errors.Count > 0 || skipped > 0)
            {
                pivotMessageType = errors.Count > 0 ? MessageType.Error : MessageType.Warning;
                pivotMessage = "Pivot created, but look at Paths";
                pivotMessageDetails = errors.Count > 0
                    ? string.Join("\n", errors)
                    : $"{Count(skipped, "path")} left alone, because the clip already animates the new path.";
            }
        }

        private void StartPickingPivot(GameObject go)
        {
            pickingPivot = true;
            pivotPickTarget = go.GetEntityId();
            SceneView.RepaintAll();
            Repaint();
        }

        private void StopPickingPivot()
        {
            pickingPivot = false;
            pivotPickTarget = EntityId.None;
            SceneView.RepaintAll();
            Repaint();
        }

        private void OnPivotSceneGui(SceneView sceneView)
        {
            if (!pickingPivot)
            {
                return;
            }

            var go = EditorUtility.EntityIdToObject(pivotPickTarget) as GameObject;
            var e = Event.current;
            if (go == null || (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape))
            {
                StopPickingPivot();
                return;
            }

            var plan = pivotPlan != null && pivotPlan.Selected == go ? pivotPlan : BuildPivotPlan(go);
            var point = GetPointOnObjectPlane(HandleUtility.GUIPointToWorldRay(e.mousePosition), plan.Frame);
            switch (e.type)
            {
                case EventType.Layout:
                    // Keeps the click from selecting what is under the mouse.
                    HandleUtility.AddDefaultControl(GUIUtility.GetControlID(FocusType.Passive));
                    break;
                case EventType.MouseMove:
                    sceneView.Repaint();
                    break;
                case EventType.Repaint:
                    if (EditorWindow.mouseOverWindow == sceneView)
                    {
                        DrawPivotMarker(point);
                    }

                    break;
                case EventType.MouseDown when e.button == 0 && !e.alt:
                    e.Use();
                    StopPickingPivot();
                    EditorApplication.delayCall += () =>
                    {
                        if (go != null)
                        {
                            ApplyPivot(go, point);
                        }
                    };
                    break;
            }

            Handles.BeginGUI();
            GUI.Label(new Rect(12f, 12f, 330f, 24f), "Click where the pivot should be. Esc cancels.", EditorStyles.helpBox);
            Handles.EndGUI();
        }

        private static void DrawPivotMarker(Vector3 point)
        {
            var camera = Camera.current.transform;
            var radius = HandleUtility.GetHandleSize(point) * 0.1f;
            var previous = Handles.color;
            Handles.color = new Color(0f, 0f, 0f, 0.6f);
            Handles.DrawSolidDisc(point, camera.forward, radius * 1.3f);
            Handles.color = new Color32(0xF4, 0xBC, 0x02, 0xFF);
            Handles.DrawSolidDisc(point, camera.forward, radius);
            Handles.color = previous;
        }

        /// <summary>
        /// The point under the mouse in the plane the object lies in. Seen edge-on that plane has no useful point, so
        /// the one facing the camera is used.
        /// </summary>
        private static Vector3 GetPointOnObjectPlane(Ray ray, Transform t)
        {
            var normal = Mathf.Abs(Vector3.Dot(ray.direction, t.forward)) > 0.05f ? t.forward : ray.direction;
            // Behind the camera is fine too: the 2D view still shows what lies there.
            new Plane(normal, t.position).Raycast(ray, out var distance);
            return ray.GetPoint(distance);
        }
    }
}
#endif
