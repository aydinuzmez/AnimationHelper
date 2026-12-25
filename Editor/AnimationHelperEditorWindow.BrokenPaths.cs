#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// Broken Paths tab: finds clip paths that no longer lead to an object and repairs the ones the user approves.
    /// </summary>
    public sealed partial class AnimationHelperEditorWindow
    {
        /// <summary>One missing path under one animation root, with every clip that uses it.</summary>
        private sealed class BrokenClipPath
        {
            public Transform Root;
            public string MissingPath;
            public Transform Target;
            public bool Selected;
            public bool Ambiguous;
            /// <summary>The user opened the object field to choose another target.</summary>
            public bool EditTarget;
            public readonly List<AnimationClip> Clips = new List<AnimationClip>();
            public readonly List<AnimationClip> ReadOnlyClips = new List<AnimationClip>();
            public readonly HashSet<Type> ComponentTypes = new HashSet<Type>();
            /// <summary>Other prefabs and scenes that use one of the clips.</summary>
            public readonly List<string> OtherUsers = new List<string>();
            /// <summary>Users where the old path still works, so a fix here breaks the animation there.</summary>
            public readonly List<string> WouldBreak = new List<string>();
        }

        private readonly List<BrokenClipPath> brokenClipPaths = new List<BrokenClipPath>();
        private string brokenPathsMessage = string.Empty;
        private string brokenPathsDetails = string.Empty;
        private MessageType brokenPathsMessageType = MessageType.None;

        private void DrawBrokenPathsTab(GameObject go)
        {
            // Errors list what went wrong for each clip, which does not fit in the status line.
            if (brokenPathsMessageType == MessageType.Error)
            {
                DrawNote(brokenPathsDetails, ErrorTextColor);
            }

            if (brokenClipPaths.Count == 0)
            {
                DrawClipOverview(go);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                DrawTickAllToggle();
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(go == null))
                {
                    if (DrawQuietButton(new GUIContent("Scan again", "Looks at the object that is selected now.")))
                    {
                        RequestBrokenPathScan(go);
                    }
                }
            }

            foreach (var issue in brokenClipPaths)
            {
                DrawBrokenClipPathRow(issue);
            }
        }

        /// <summary>Ticks only rows that are safe to fix; a doubtful one has to be ticked by hand.</summary>
        private void DrawTickAllToggle()
        {
            var safe = brokenClipPaths.FindAll(IsSafeToFix);
            var ticked = safe.FindAll(issue => issue.Selected).Count;
            using (new EditorGUI.DisabledScope(safe.Count == 0))
            {
                EditorGUI.showMixedValue = ticked > 0 && ticked < safe.Count;
                EditorGUI.BeginChangeCheck();
                var all = EditorGUILayout.ToggleLeft(
                    new GUIContent("All", "Ticks every row without a warning."),
                    safe.Count > 0 && ticked == safe.Count,
                    GUILayout.Width(60f));
                EditorGUI.showMixedValue = false;
                if (EditorGUI.EndChangeCheck())
                {
                    safe.ForEach(issue => issue.Selected = all);
                }
            }
        }

        private void DrawBrokenPathsFooter(GameObject go)
        {
            if (brokenClipPaths.Count > 0)
            {
                var ticked = brokenClipPaths.FindAll(issue => issue.Selected && CanFixBrokenPath(issue)).Count;
                DrawStatus(MessageType.None, $"{brokenClipPaths.Count} missing, {ticked} ticked", brokenPathsDetails);
                using (new EditorGUI.DisabledScope(ticked == 0))
                {
                    if (DrawMainButton(new GUIContent(ticked == 1 ? "Fix 1 path" : $"Fix {ticked} paths", "Changes only paths, never keys. Asks first.")))
                    {
                        EditorApplication.delayCall += FixSelectedBrokenPaths;
                    }
                }

                return;
            }

            if (!string.IsNullOrEmpty(brokenPathsMessage))
            {
                DrawStatus(brokenPathsMessageType, brokenPathsMessage, brokenPathsDetails);
            }
            else
            {
                DrawClipOverviewStatus(go);
            }

            using (new EditorGUI.DisabledScope(go == null || overviewBrokenPaths == 0))
            {
                if (DrawMainButton(new GUIContent(
                        "Find missing paths",
                        "Finds curves in the selected object's clips that point to an object that was moved or renamed.")))
                {
                    RequestBrokenPathScan(go);
                }
            }
        }

        private void RequestBrokenPathScan(GameObject go)
        {
            // Outside OnGUI: the progress bar would break the current layout pass.
            EditorApplication.delayCall += () =>
            {
                if (go != null)
                {
                    ScanBrokenClipPaths(go);
                }
            };
        }

        private void DrawBrokenClipPathRow(BrokenClipPath issue)
        {
            EditorGUILayout.Space(SpacingTight);
            EditorGUI.DrawRect(GUILayoutUtility.GetRect(0f, 1f, GUILayout.ExpandWidth(true)), LineColor);
            EditorGUILayout.Space(SpacingTight);

            var canFix = CanFixBrokenPath(issue);
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!canFix))
                {
                    issue.Selected = EditorGUILayout.Toggle(issue.Selected && canFix, GUILayout.Width(18f));
                }

                using (new EditorGUILayout.VerticalScope())
                {
                    DrawBrokenClipPathSummary(issue, canFix);
                    if (issue.EditTarget || !canFix || issue.Ambiguous)
                    {
                        DrawBrokenClipPathTarget(issue);
                    }

                    DrawBrokenClipPathNotes(issue);
                }
            }
        }

        private void DrawBrokenClipPathSummary(BrokenClipPath issue, bool canFix)
        {
            var clips = JoinClipNames(issue.Clips.Count > 0 ? issue.Clips : issue.ReadOnlyClips);
            var root = issue.Root != null ? issue.Root.name : "missing, scan again";
            using (new EditorGUILayout.HorizontalScope())
            {
                var nameRect = GUILayoutUtility.GetRect(0f, EditorGUIUtility.singleLineHeight, GUILayout.ExpandWidth(true));
                GUI.Label(nameRect, new GUIContent(clips, $"Clips: {clips}\nAnimation root: {root}"), QuietPathStyle);
                if (canFix && !issue.Ambiguous && DrawQuietButton(new GUIContent(issue.EditTarget ? "Done" : "Change", "Choose another object for these curves.")))
                {
                    issue.EditTarget = !issue.EditTarget;
                    // The object field changes the layout.
                    GUIUtility.ExitGUI();
                }
            }

            var newPath = canFix ? AnimationUtility.CalculateTransformPath(issue.Target, issue.Root) : null;
            var line = GUILayoutUtility.GetRect(0f, 16f, GUILayout.ExpandWidth(true));
            var tooltip = $"{issue.MissingPath}\n→ {newPath ?? "?"}";
            var arrowWidth = QuietTextStyle.CalcSize(new GUIContent(" → ")).x;
            var half = (line.width - arrowWidth) * 0.5f;
            var oldText = ShortenToWidth(issue.MissingPath, newPath == null ? line.width : half);
            var oldRect = new Rect(line.x, line.y, QuietTextStyle.CalcSize(new GUIContent(oldText)).x, line.height);
            DrawText(oldRect, new GUIContent(oldText, tooltip), QuietTextStyle, QuietTextColor);
            if (newPath != null)
            {
                DrawText(new Rect(oldRect.xMax, line.y, arrowWidth, line.height), new GUIContent(" → "), QuietTextStyle, QuietTextColor);
                var newRect = new Rect(oldRect.xMax + arrowWidth, line.y, line.xMax - oldRect.xMax - arrowWidth, line.height);
                DrawText(newRect, new GUIContent(ShortenToWidth(newPath, newRect.width), tooltip), QuietTextStyle, StrongTextColor);
            }
        }

        /// <summary>Cuts out the middle: the start and the end tell two paths apart.</summary>
        private static string ShortenToWidth(string text, float width)
        {
            if (width <= 1f || QuietTextStyle.CalcSize(new GUIContent(text)).x <= width)
            {
                return text;
            }

            for (var length = text.Length - 1; length > 2; length--)
            {
                var end = (length + 1) * 2 / 3;
                var shortened = text[..(length - end)] + "…" + text[^end..];
                if (QuietTextStyle.CalcSize(new GUIContent(shortened)).x <= width)
                {
                    return shortened;
                }
            }

            return "…";
        }

        private static void DrawBrokenClipPathTarget(BrokenClipPath issue)
        {
            EditorGUI.BeginChangeCheck();
            var target = (Transform)EditorGUILayout.ObjectField(issue.Target, typeof(Transform), true, GUILayout.MinWidth(0f));
            if (EditorGUI.EndChangeCheck())
            {
                issue.Target = target;
                issue.Ambiguous = false;
                issue.EditTarget = true;
                issue.Selected = CanFixBrokenPath(issue) && issue.WouldBreak.Count == 0;
            }
        }

        private static void DrawBrokenClipPathNotes(BrokenClipPath issue)
        {
            if (issue.ReadOnlyClips.Count > 0)
            {
                DrawNote($"Read-only, cannot be fixed here (imported from a model): {JoinClipNames(issue.ReadOnlyClips)}", QuietTextColor);
            }

            if (issue.Target == null)
            {
                DrawNote("No object with this name. Choose the right one, or leave it if this object is not meant to have it.", WarningTextColor);
            }
            else if (issue.Root != null && !IsTransformUnderMotionRoot(issue.Target, issue.Root))
            {
                DrawNote($"This object is not under \"{issue.Root.name}\".", WarningTextColor);
            }
            else if (issue.Ambiguous)
            {
                DrawNote("Several objects have this name. Check this one before ticking it.", WarningTextColor);
            }

            var missingComponents = GetMissingComponentNames(issue);
            if (missingComponents.Length > 0)
            {
                DrawNote($"The object has no {missingComponents}, so those curves will still do nothing.", WarningTextColor);
            }

            if (issue.WouldBreak.Count > 0)
            {
                DrawNote(
                    $"The old path still works in: {string.Join(", ", issue.WouldBreak)}. Fixing it here breaks the animation there.",
                    ErrorTextColor);
            }
            else if (issue.OtherUsers.Count > 0)
            {
                DrawNote($"Clips also used by: {string.Join(", ", issue.OtherUsers)}.", QuietTextColor);
            }
        }

        private static bool IsSafeToFix(BrokenClipPath issue)
        {
            return CanFixBrokenPath(issue)
                && !issue.Ambiguous
                && issue.WouldBreak.Count == 0
                && GetMissingComponentNames(issue).Length == 0;
        }

        private static bool CanFixBrokenPath(BrokenClipPath issue)
        {
            return issue.Root != null
                && issue.Target != null
                && issue.Clips.Count > 0
                && IsTransformUnderMotionRoot(issue.Target, issue.Root);
        }

        private static string JoinClipNames(List<AnimationClip> clips)
        {
            var names = new List<string>(clips.Count);
            foreach (var clip in clips)
            {
                if (clip != null)
                {
                    names.Add(clip.name);
                }
            }

            return string.Join(", ", names);
        }

        private static string GetMissingComponentNames(BrokenClipPath issue)
        {
            if (issue.Target == null)
            {
                return string.Empty;
            }

            var names = new List<string>();
            foreach (var type in issue.ComponentTypes)
            {
                if (!HasAnimatedType(issue.Target, type))
                {
                    names.Add(type.Name);
                }
            }

            return string.Join(", ", names);
        }

        private static bool HasAnimatedType(Transform target, Type type)
        {
            return type == null
                || type == typeof(GameObject)
                || !typeof(Component).IsAssignableFrom(type)
                || target.GetComponent(type) != null;
        }

        private void ScanBrokenClipPaths(GameObject go)
        {
            ClearBrokenPaths();

            var roots = FindAnimationRoots(go);
            if (roots.Count == 0)
            {
                // The overview says what is missing.
                RefreshClipOverview();
                return;
            }

            var clipCount = 0;
            foreach (var root in roots)
            {
                clipCount += CollectBrokenPaths(root);
            }

            foreach (var issue in brokenClipPaths)
            {
                SuggestTarget(issue);
                FindSiblingRootsUsingOldPath(issue);
            }

            if (brokenClipPaths.Count > 0)
            {
                FindOtherClipUsers(brokenClipPaths, roots[0].gameObject);
            }

            foreach (var issue in brokenClipPaths)
            {
                issue.Selected = IsSafeToFix(issue);
            }

            brokenPathsDetails = $"{brokenClipPaths.Count} missing path(s) in {clipCount} clip(s) of \"{go.name}\".";
            RefreshClipOverview();
        }

        /// <summary>
        /// The nearest animation root at or above the object, plus every root below it. Selecting a prefab's root
        /// therefore covers all of its animations; selecting a part covers the animation that drives it.
        /// </summary>
        private static List<Transform> FindAnimationRoots(GameObject go)
        {
            var roots = new List<Transform>();
            for (var t = go.transform; t != null; t = t.parent)
            {
                if (IsAnimationRoot(t))
                {
                    roots.Add(t);
                    break;
                }
            }

            foreach (var t in go.GetComponentsInChildren<Transform>(true))
            {
                if (IsAnimationRoot(t) && !roots.Contains(t))
                {
                    roots.Add(t);
                }
            }

            return roots;
        }

        /// <summary>
        /// Another animation root in the same hierarchy may play the same clip and still have the old path.
        /// </summary>
        private static void FindSiblingRootsUsingOldPath(BrokenClipPath issue)
        {
            foreach (var t in issue.Root.root.GetComponentsInChildren<Transform>(true))
            {
                if (t != issue.Root && UsesOldPath(t, issue))
                {
                    issue.WouldBreak.Add($"{t.name} (same hierarchy)");
                }
            }
        }

        private static bool UsesOldPath(Transform root, BrokenClipPath issue)
        {
            return IsAnimationRoot(root)
                && root.Find(issue.MissingPath) != null
                && Array.Exists(AnimationUtility.GetAnimationClips(root.gameObject), c => c != null && issue.Clips.Contains(c));
        }

        private static bool IsAnimationRoot(Transform t)
        {
            return t.GetComponent<Animation>() != null || t.GetComponent<Animator>() != null;
        }

        /// <summary>Adds an issue per missing path and returns how many clips were checked.</summary>
        private int CollectBrokenPaths(Transform root)
        {
            var issuesByPath = new Dictionary<string, BrokenClipPath>(StringComparer.Ordinal);
            var clips = GetClips(root);
            foreach (var clip in clips)
            {
                var readOnly = (clip.hideFlags & HideFlags.NotEditable) != 0;
                foreach (var binding in GetAllBindings(clip))
                {
                    if (string.IsNullOrEmpty(binding.path) || root.Find(binding.path) != null)
                    {
                        continue;
                    }

                    if (!issuesByPath.TryGetValue(binding.path, out var issue))
                    {
                        issue = new BrokenClipPath { Root = root, MissingPath = binding.path };
                        issuesByPath.Add(binding.path, issue);
                        brokenClipPaths.Add(issue);
                    }

                    issue.ComponentTypes.Add(binding.type);
                    var clipList = readOnly ? issue.ReadOnlyClips : issue.Clips;
                    if (!clipList.Contains(clip))
                    {
                        clipList.Add(clip);
                    }
                }
            }

            return clips.Count;
        }

        private static HashSet<AnimationClip> GetClips(Transform root)
        {
            var clips = new HashSet<AnimationClip>(AnimationUtility.GetAnimationClips(root.gameObject));
            clips.RemoveWhere(c => c == null);
            return clips;
        }

        private static List<EditorCurveBinding> GetAllBindings(AnimationClip clip)
        {
            var bindings = new List<EditorCurveBinding>(AnimationUtility.GetCurveBindings(clip));
            bindings.AddRange(AnimationUtility.GetObjectReferenceCurveBindings(clip));
            return bindings;
        }

        /// <summary>
        /// Suggests the object with the same name whose path is closest to the missing one, preferring objects that
        /// have the animated components.
        /// </summary>
        private static void SuggestTarget(BrokenClipPath issue)
        {
            var oldSegments = issue.MissingPath.Split('/');
            var wantedName = oldSegments[oldSegments.Length - 1];
            var bestScore = -1;

            foreach (var t in issue.Root.GetComponentsInChildren<Transform>(true))
            {
                if (t == issue.Root || t.name != wantedName)
                {
                    continue;
                }

                var hasComponents = true;
                foreach (var type in issue.ComponentTypes)
                {
                    hasComponents &= HasAnimatedType(t, type);
                }

                var path = AnimationUtility.CalculateTransformPath(t, issue.Root);
                var score = CountCommonSegments(oldSegments, path.Split('/')) + (hasComponents ? 1000 : 0);
                if (score > bestScore)
                {
                    bestScore = score;
                    issue.Target = t;
                    issue.Ambiguous = false;
                }
                else if (score == bestScore)
                {
                    issue.Ambiguous = true;
                }
            }
        }

        /// <summary>Length of the longest run of names both paths share in the same order (gaps allowed).</summary>
        private static int CountCommonSegments(string[] a, string[] b)
        {
            var lengths = new int[a.Length + 1, b.Length + 1];
            for (var i = 1; i <= a.Length; i++)
            {
                for (var j = 1; j <= b.Length; j++)
                {
                    lengths[i, j] = a[i - 1] == b[j - 1]
                        ? lengths[i - 1, j - 1] + 1
                        : Mathf.Max(lengths[i - 1, j], lengths[i, j - 1]);
                }
            }

            return lengths[a.Length, b.Length];
        }

        /// <summary>
        /// Clips can be shared. Lists the other prefabs and scenes using them, and the prefabs where the old path
        /// still resolves. Scenes are only named, since checking them would mean opening them.
        /// </summary>
        private static void FindOtherClipUsers(List<BrokenClipPath> issues, GameObject owner)
        {
            var clipPaths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var issue in issues)
            {
                foreach (var clip in issue.Clips)
                {
                    clipPaths.Add(AssetDatabase.GetAssetPath(clip));
                }
            }

            clipPaths.Remove(string.Empty);
            if (clipPaths.Count == 0)
            {
                return;
            }

            // An Animator reaches its clips through a controller, so users may depend on that instead of on the clip.
            var controllersToClips = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var guid in AssetDatabase.FindAssets("t:AnimatorController t:AnimatorOverrideController"))
            {
                var controllerPath = AssetDatabase.GUIDToAssetPath(guid);
                foreach (var dependency in AssetDatabase.GetDependencies(controllerPath, true))
                {
                    if (!clipPaths.Contains(dependency))
                    {
                        continue;
                    }

                    if (!controllersToClips.TryGetValue(controllerPath, out var list))
                    {
                        list = new List<string>();
                        controllersToClips.Add(controllerPath, list);
                    }

                    list.Add(dependency);
                }
            }

            var ownAssets = GetOwnAssetPaths(owner);
            var guids = AssetDatabase.FindAssets("t:Prefab t:Scene", new[] { "Assets" });
            try
            {
                for (var i = 0; i < guids.Length; i++)
                {
                    var userPath = AssetDatabase.GUIDToAssetPath(guids[i]);
                    if (i % 20 == 0)
                    {
                        EditorUtility.DisplayProgressBar("Missing clip paths", "Checking who else uses these clips…", (float)i / guids.Length);
                    }

                    if (ownAssets.Contains(userPath))
                    {
                        continue;
                    }

                    var usedClips = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var dependency in AssetDatabase.GetDependencies(userPath, false))
                    {
                        if (clipPaths.Contains(dependency))
                        {
                            usedClips.Add(dependency);
                        }
                        else if (controllersToClips.TryGetValue(dependency, out var viaController))
                        {
                            usedClips.UnionWith(viaController);
                        }
                    }

                    if (usedClips.Count > 0)
                    {
                        RecordOtherUser(issues, userPath, usedClips);
                    }
                }
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        private static void RecordOtherUser(List<BrokenClipPath> issues, string userPath, HashSet<string> usedClips)
        {
            var userName = Path.GetFileName(userPath);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(userPath);
            foreach (var issue in issues)
            {
                if (!issue.Clips.Exists(c => usedClips.Contains(AssetDatabase.GetAssetPath(c))))
                {
                    continue;
                }

                issue.OtherUsers.Add(userName);
                if (prefab == null)
                {
                    continue;
                }

                foreach (var t in prefab.GetComponentsInChildren<Transform>(true))
                {
                    if (UsesOldPath(t, issue))
                    {
                        issue.WouldBreak.Add(userName);
                        break;
                    }
                }
            }
        }

        /// <summary>Assets the scanned object itself lives in: its prefab, the prefab open in Prefab Mode, and its scene.</summary>
        private static HashSet<string> GetOwnAssetPaths(GameObject root)
        {
            var paths = new HashSet<string>(StringComparer.Ordinal)
            {
                AssetDatabase.GetAssetPath(root),
                PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(root),
                root.scene.path ?? string.Empty,
            };

            var stage = PrefabStageUtility.GetPrefabStage(root);
            if (stage != null)
            {
                paths.Add(stage.assetPath);
            }

            return paths;
        }

        private void FixSelectedBrokenPaths()
        {
            var remapByClip = new Dictionary<AnimationClip, Dictionary<string, string>>();
            var pathCount = 0;
            var wouldBreak = new HashSet<string>(StringComparer.Ordinal);
            foreach (var issue in brokenClipPaths)
            {
                if (!issue.Selected || !CanFixBrokenPath(issue))
                {
                    continue;
                }

                pathCount++;
                wouldBreak.UnionWith(issue.WouldBreak);
                var newPath = AnimationUtility.CalculateTransformPath(issue.Target, issue.Root);
                foreach (var clip in issue.Clips)
                {
                    if (clip == null)
                    {
                        continue;
                    }

                    if (!remapByClip.TryGetValue(clip, out var remap))
                    {
                        remap = new Dictionary<string, string>(StringComparer.Ordinal);
                        remapByClip.Add(clip, remap);
                    }

                    if (remap.TryGetValue(issue.MissingPath, out var otherPath) && otherPath != newPath)
                    {
                        // One clip holds one path, so it cannot serve two roots that need different ones.
                        EditorUtility.DisplayDialog(
                            "Missing clip paths",
                            $"\"{clip.name}\" is shared by several animation roots, and the ticked rows give \"{issue.MissingPath}\" " +
                            $"different new paths:\n\n{otherPath}\n{newPath}\n\n" +
                            "Untick one of them, or give one root its own copy of the clip. Nothing was changed.",
                            "OK");
                        return;
                    }

                    remap[issue.MissingPath] = newPath;
                }
            }

            if (remapByClip.Count == 0)
            {
                return;
            }

            var clipNames = JoinForDialog(new List<AnimationClip>(remapByClip.Keys).ConvertAll(c => c.name));
            var breakWarning = wouldBreak.Count > 0
                ? $"\n\nThis breaks the animation in: {string.Join(", ", wouldBreak)}."
                : string.Empty;
            if (!EditorUtility.DisplayDialog(
                    "Fix missing clip paths?",
                    $"{pathCount} path(s) will be changed in {remapByClip.Count} clip(s):\n\n{clipNames}{breakWarning}\n\nOnly paths change, never keys. You can undo this.",
                    "Fix",
                    "Cancel"))
            {
                return;
            }

            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            var moved = 0;
            var skipped = 0;
            var errors = new List<string>();
            foreach (var pair in remapByClip)
            {
                var result = AnimationClipPathRemapper.Remap(
                    pair.Key,
                    path => pair.Value.TryGetValue(path, out var newPath) ? newPath : path);
                moved += result.MovedPaths;
                skipped += result.SkippedPaths;
                if (result.Error != null)
                {
                    errors.Add(result.Error);
                }
            }

            Undo.SetCurrentGroupName("Fix missing clip paths");
            Undo.CollapseUndoOperations(group);

            // The rows are out of date now; the user scans again to see what is left.
            brokenClipPaths.Clear();
            brokenPathsMessageType = skipped > 0 ? MessageType.Warning : MessageType.None;
            brokenPathsMessage = skipped > 0
                ? $"Fixed {Count(moved, "path")}, left {skipped} alone"
                : $"Fixed {Count(pathCount, "path")}. Save the project to keep it";
            brokenPathsDetails = $"Changed {moved} path(s) in {remapByClip.Count} clip(s); keys are unchanged. Save the project to keep it.";
            if (skipped > 0)
            {
                brokenPathsDetails +=
                    $" {skipped} path(s) were left alone because the clip already animates that property on the new object.";
            }

            if (errors.Count > 0)
            {
                brokenPathsMessageType = MessageType.Error;
                brokenPathsMessage = $"{Count(errors.Count, "clip")} could not be fixed";
                brokenPathsDetails += "\n" + string.Join("\n", errors);
            }

            RefreshClipOverview();
        }
    }
}
#endif
