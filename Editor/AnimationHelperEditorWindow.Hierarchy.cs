#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    public sealed partial class AnimationHelperEditorWindow
    {
        /// <summary>What the last draw of the Hierarchy tab found on the selection; its footer works on the same objects.</summary>
        private List<Renderer> sortingRenderers = new List<Renderer>();
        private List<Canvas> sortingCanvases = new List<Canvas>();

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

        /// <summary>Unity stores the order in 16 bits. An order past these ends would be cut off, and the differences lost.</summary>
        private const int MinSortingOrder = -32768;
        private const int MaxSortingOrder = 32767;

        private void DrawHierarchyTab()
        {
            sortingRenderers = GetTargetRenderers(Selection.gameObjects, hierarchyIncludeChildren);
            sortingCanvases = GetTargetCanvases(Selection.gameObjects, hierarchyIncludeChildren);

            hierarchySortingAmount = Mathf.Clamp(
                EditorGUILayout.IntField(
                    new GUIContent("Amount", "Add and Subtract move every order by this much. The differences between the orders stay."),
                    hierarchySortingAmount),
                0,
                MaxSortingOrder - MinSortingOrder);

            hierarchyIncludeChildren = EditorGUILayout.Toggle(
                new GUIContent(
                    "Include children",
                    "Covers every Renderer and Canvas below the selection. A nested Canvas that takes its sorting from a parent Canvas (Override Sorting off) is skipped unless it is selected itself."),
                hierarchyIncludeChildren);

            EditorGUILayout.LabelField("Orders now", DescribeSortingOrders());
        }

        private void DrawHierarchyFooter(GameObject go)
        {
            var hasTargets = TryGetSortingOrderRange(sortingRenderers, sortingCanvases, out var min, out var max);
            var canAdd = hasTargets && max + hierarchySortingAmount <= MaxSortingOrder;
            var canSubtract = hasTargets && min - hierarchySortingAmount >= MinSortingOrder;
            if (go == null)
            {
                DrawStatus(MessageType.Warning, "Select an object in the Hierarchy");
            }
            else if (!hasTargets)
            {
                DrawStatus(MessageType.Warning, "No Renderer or Canvas on the selection");
            }
            else if (!canAdd)
            {
                DrawStatus(MessageType.Warning, $"Add would go past {MaxSortingOrder}, the highest order");
            }
            else if (!canSubtract)
            {
                DrawStatus(MessageType.Warning, $"Subtract would go past {MinSortingOrder}, the lowest order");
            }
            else
            {
                var selected = Selection.gameObjects.Length > 1 ? $"{Selection.gameObjects.Length} objects" : go.name;
                var found = new List<string>();
                if (sortingRenderers.Count > 0)
                {
                    found.Add(Count(sortingRenderers.Count, "renderer"));
                }

                if (sortingCanvases.Count > 0)
                {
                    found.Add(Count(sortingCanvases.Count, "canvas", "canvases"));
                }

                DrawStatus(MessageType.None, $"{selected}: {string.Join(", ", found)}");
            }

            using (new EditorGUI.DisabledScope(hierarchySortingAmount == 0))
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!canSubtract))
                {
                    if (DrawFooterButton(new GUIContent("Subtract", "Lowers every order by the amount."), 100f))
                    {
                        ShiftSortingOrder(-hierarchySortingAmount);
                    }
                }

                using (new EditorGUI.DisabledScope(!canAdd))
                {
                    if (DrawMainButton(new GUIContent("Add", "Raises every order by the amount.")))
                    {
                        ShiftSortingOrder(hierarchySortingAmount);
                    }
                }
            }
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

        private string DescribeSortingOrders()
        {
            if (!TryGetSortingOrderRange(sortingRenderers, sortingCanvases, out var min, out var max))
            {
                return "–";
            }

            return min == max ? min.ToString() : $"{min} to {max}";
        }

        private void ShiftSortingOrder(int delta)
        {
            var targets = new List<UnityEngine.Object>(sortingRenderers);
            targets.AddRange(sortingCanvases);
            // Two clicks in a row are two steps to undo.
            Undo.IncrementCurrentGroup();
            Undo.RecordObjects(
                targets.ToArray(),
                delta > 0 ? $"Add {delta} to Sorting Orders" : $"Subtract {-delta} from Sorting Orders");
            foreach (var r in sortingRenderers)
            {
                r.sortingOrder += delta;
                EditorUtility.SetDirty(r);
            }

            foreach (var c in sortingCanvases)
            {
                c.overrideSorting = true;
                c.sortingOrder += delta;
                EditorUtility.SetDirty(c);
            }
        }
    }
}
#endif
