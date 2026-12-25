#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// Paths tab before a scan: the clips of the selected object and how many of their paths are broken. Reads only
    /// the selected object, so it stays current by itself; who else uses the clips is left to the scan.
    /// </summary>
    public sealed partial class AnimationHelperEditorWindow
    {
        private const float OverviewRowHeight = 20f;
        private const float OverviewStateWidth = 80f;

        private sealed class ClipOverview
        {
            public string Name;
            public int BrokenPaths;
        }

        private sealed class RootOverview
        {
            public string Name;
            public string Component;
            public GameObject Object;
            public readonly List<ClipOverview> Clips = new List<ClipOverview>();
        }

        private readonly List<RootOverview> clipOverview = new List<RootOverview>();
        private bool clipOverviewOutdated = true;
        private int overviewClips;
        private int overviewBrokenClips;
        /// <summary>Counted once per animation root, so it equals the number of rows a scan gives.</summary>
        private int overviewBrokenPaths;

        private void RefreshClipOverview()
        {
            clipOverviewOutdated = true;
            pivotPlanOutdated = true;
            Repaint();
        }

        /// <summary>The result of a fix may no longer be true after an undo or redo.</summary>
        private void OnPathsUndoRedo()
        {
            if (brokenClipPaths.Count == 0)
            {
                ClearBrokenPaths();
            }

            pivotMessage = null;
            RefreshClipOverview();
        }

        private void ClearBrokenPaths()
        {
            brokenClipPaths.Clear();
            brokenPathsMessage = string.Empty;
            brokenPathsDetails = string.Empty;
            brokenPathsMessageType = MessageType.None;
        }

        private void OnClipCurveModified(AnimationClip clip, EditorCurveBinding binding, AnimationUtility.CurveModifiedType type)
        {
            RefreshClipOverview();
        }

        /// <summary>
        /// Selecting another animated object goes back to its overview. The rows stay while the user looks around in
        /// the scanned object, or selects something that is not in the Hierarchy.
        /// </summary>
        private void ForgetBrokenPathsOfOtherObjects(GameObject go)
        {
            if (go == null || brokenClipPaths.Exists(issue => issue.Root != null
                    && (go.transform.IsChildOf(issue.Root) || issue.Root.IsChildOf(go.transform))))
            {
                return;
            }

            ClearBrokenPaths();
        }

        private void DrawClipOverview(GameObject go)
        {
            // Only before a layout pass: the rows must be the same for all events of one frame.
            if (clipOverviewOutdated && Event.current.type == EventType.Layout)
            {
                clipOverviewOutdated = false;
                CollectClipOverview(go);
            }

            foreach (var root in clipOverview)
            {
                var header = GUILayoutUtility.GetRect(0f, OverviewRowHeight, GUILayout.ExpandWidth(true));
                SplitOverviewRow(header, out var nameRect, out var componentRect);
                DrawShowObjectButton(nameRect, root.Name, root.Object);
                DrawText(nameRect, new GUIContent(root.Name), QuietPathStyle, StrongTextColor);
                DrawText(componentRect, new GUIContent(root.Component), QuietButtonStyle, QuietTextColor);
                EditorGUI.DrawRect(new Rect(header.x, header.yMax, header.width, 1f), LineColor);
                GUILayout.Space(SpacingTight);

                foreach (var clip in root.Clips)
                {
                    DrawClipOverviewRow(clip, root.Object);
                }

                if (root.Clips.Count == 0)
                {
                    DrawText(
                        GUILayoutUtility.GetRect(0f, OverviewRowHeight, GUILayout.ExpandWidth(true)),
                        new GUIContent("No clips"),
                        QuietTextStyle,
                        QuietTextColor);
                }

                GUILayout.Space(GroupSpacing);
            }
        }

        private static void DrawClipOverviewRow(ClipOverview row, GameObject animatedObject)
        {
            var rect = GUILayoutUtility.GetRect(0f, OverviewRowHeight, GUILayout.ExpandWidth(true));
            SplitOverviewRow(rect, out var nameRect, out var stateRect);

            DrawShowObjectButton(nameRect, row.Name, animatedObject);

            var broken = row.BrokenPaths > 0;
            DrawText(nameRect, new GUIContent(row.Name), QuietPathStyle, broken ? EditorStyles.label.normal.textColor : QuietTextColor);
            DrawText(
                stateRect,
                new GUIContent(broken ? $"{row.BrokenPaths} missing" : "OK"),
                QuietButtonStyle,
                broken ? WarningTextColor : QuietTextColor);
        }

        private static void DrawShowObjectButton(Rect rect, string name, GameObject animatedObject)
        {
            EditorGUIUtility.AddCursorRect(rect, MouseCursor.Link);
            if (GUI.Button(rect, new GUIContent(string.Empty, $"{name}\nClick to show the animated object."), GUIStyle.none))
            {
                // Only points at it: selecting a part would shorten this list to that part.
                EditorGUIUtility.PingObject(animatedObject);
            }
        }

        private static void SplitOverviewRow(Rect row, out Rect left, out Rect right)
        {
            left = new Rect(row.x, row.y, Mathf.Max(0f, row.width - OverviewStateWidth), row.height);
            right = new Rect(left.xMax, row.y, row.width - left.width, row.height);
        }

        private void DrawClipOverviewStatus(GameObject go)
        {
            if (go == null)
            {
                DrawStatus(MessageType.Warning, "Select an object in the Hierarchy");
            }
            else if (clipOverview.Count == 0)
            {
                DrawStatus(
                    MessageType.Warning,
                    $"No Animation or Animator on {go.name}",
                    $"No Animation or Animator found on \"{go.name}\", its parents or its children.");
            }
            else if (overviewClips == 0)
            {
                DrawStatus(MessageType.Warning, $"{go.name} has no clips");
            }
            else if (overviewBrokenPaths == 0)
            {
                DrawStatus(MessageType.None, "No missing paths");
            }
            else
            {
                DrawStatus(MessageType.None, $"{Count(overviewBrokenPaths, "missing path")} in {Count(overviewBrokenClips, "clip")}");
            }
        }

        private void CollectClipOverview(GameObject go)
        {
            clipOverview.Clear();
            overviewClips = 0;
            overviewBrokenPaths = 0;
            var allClips = new HashSet<AnimationClip>();
            var brokenClips = new HashSet<AnimationClip>();
            var pathsByClip = new Dictionary<AnimationClip, HashSet<string>>();
            var roots = go != null ? FindAnimationRoots(go) : new List<Transform>();
            foreach (var root in roots)
            {
                var overview = new RootOverview
                {
                    Name = root.name,
                    Object = root.gameObject,
                    Component = root.GetComponent<Animator>() != null ? nameof(Animator) : nameof(Animation)
                };
                clipOverview.Add(overview);

                var missingInRoot = new HashSet<string>(StringComparer.Ordinal);
                foreach (var clip in GetClips(root))
                {
                    if (!pathsByClip.TryGetValue(clip, out var paths))
                    {
                        paths = new HashSet<string>(StringComparer.Ordinal);
                        foreach (var binding in GetAllBindings(clip))
                        {
                            paths.Add(binding.path);
                        }

                        paths.Remove(string.Empty);
                        pathsByClip.Add(clip, paths);
                    }

                    var broken = 0;
                    foreach (var path in paths)
                    {
                        if (root.Find(path) == null)
                        {
                            broken++;
                            missingInRoot.Add(path);
                        }
                    }

                    allClips.Add(clip);
                    if (broken > 0)
                    {
                        brokenClips.Add(clip);
                    }

                    overview.Clips.Add(new ClipOverview { Name = clip.name, BrokenPaths = broken });
                }

                overviewBrokenPaths += missingInRoot.Count;
            }

            overviewClips = allClips.Count;
            overviewBrokenClips = brokenClips.Count;
        }
    }
}
#endif
