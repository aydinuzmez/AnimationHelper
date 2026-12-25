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

        private static void RepaintAnimationHelperWindows()
        {
            var windows = Resources.FindObjectsOfTypeAll<AnimationHelperEditorWindow>();
            for (var i = 0; i < windows.Length; i++)
            {
                windows[i].Repaint();
            }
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

        private void DrawHierarchyTab(GameObject go)
        {
            sortingRenderers = GetTargetRenderers(Selection.gameObjects, hierarchyIncludeChildren);
            sortingCanvases = GetTargetCanvases(Selection.gameObjects, hierarchyIncludeChildren);
            var hasTargets = sortingRenderers.Count + sortingCanvases.Count > 0;

            hierarchySortingLayerName = DrawSortingLayerPopup(
                new GUIContent("Sorting layer", "The layer to apply."),
                hierarchySortingLayerName);

            using (new EditorGUILayout.HorizontalScope())
            {
                hierarchySortingOrder = EditorGUILayout.IntField(
                    new GUIContent("Order in layer", "The order to apply."),
                    hierarchySortingOrder);

                using (new EditorGUI.DisabledScope(!hasTargets))
                {
                    var height = GUILayout.Height(EditorGUIUtility.singleLineHeight);
                    if (GUILayout.Button(new GUIContent("-1", "Lowers the order of every target now."), GUILayout.Width(36f), height))
                    {
                        ShiftSortingOrder(sortingRenderers, sortingCanvases, -1);
                    }

                    if (GUILayout.Button(new GUIContent("+1", "Raises the order of every target now."), GUILayout.Width(36f), height))
                    {
                        ShiftSortingOrder(sortingRenderers, sortingCanvases, +1);
                    }
                }
            }

            hierarchyIncludeChildren = EditorGUILayout.Toggle(
                new GUIContent(
                    "Include children",
                    "Covers every Renderer and Canvas below the selection. A nested Canvas that takes its sorting from a parent Canvas (Override Sorting off) is skipped unless it is selected itself."),
                hierarchyIncludeChildren);

            EditorGUILayout.Space(GroupSpacing);
            GetSortingStatus(sortingRenderers, sortingCanvases, out var currentLayer, out var currentOrder);
            EditorGUILayout.LabelField("Now", hasTargets ? $"{currentLayer}, order {currentOrder}" : "–");

            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                using (new EditorGUI.DisabledScope(!hasTargets))
                {
                    if (DrawQuietButton(new GUIContent("Use the selection's values", "Fills in the layer and order of the selected object."))
                        && TryGetTargetSortingInfo(go, out var sLayer, out var sOrder))
                    {
                        hierarchySortingLayerName = sLayer;
                        hierarchySortingOrder = sOrder;
                        GUI.FocusControl(null);
                    }
                }
            }
        }

        private void DrawHierarchyFooter(GameObject go)
        {
            var renderers = sortingRenderers;
            var canvases = sortingCanvases;
            var count = renderers.Count + canvases.Count;
            if (go == null)
            {
                DrawStatus(MessageType.Warning, "Select an object in the Hierarchy");
            }
            else if (count == 0)
            {
                DrawStatus(MessageType.Warning, "No Renderer or Canvas on the selection");
            }
            else
            {
                var selected = Selection.gameObjects.Length > 1 ? $"{Selection.gameObjects.Length} objects" : go.name;
                var found = new List<string>();
                if (renderers.Count > 0)
                {
                    found.Add(Count(renderers.Count, "renderer"));
                }

                if (canvases.Count > 0)
                {
                    found.Add(Count(canvases.Count, "canvas", "canvases"));
                }

                DrawStatus(MessageType.None, $"{selected}: {string.Join(", ", found)}");
            }

            using (new EditorGUI.DisabledScope(count == 0))
            using (new EditorGUILayout.HorizontalScope())
            {
                if (DrawFooterButton(new GUIContent("Layer only", "Applies the sorting layer and keeps each order."), 76f))
                {
                    ApplySortingLayerToTargets(renderers, canvases, hierarchySortingLayerName, false, 0, false);
                }

                if (DrawFooterButton(new GUIContent("Order only", "Applies the order and keeps each sorting layer."), 76f))
                {
                    RequestApplySortingOrder(renderers, canvases, null, hierarchySortingOrder);
                }

                if (DrawMainButton(new GUIContent("Apply both", "Applies the sorting layer and the order.")))
                {
                    RequestApplySortingOrder(renderers, canvases, hierarchySortingLayerName, hierarchySortingOrder);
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
                        "The orders differ",
                        $"The {renderers.Count + canvases.Count} targets have different orders, from {min} to {max}.\n\n" +
                        $"Keep differences: the lowest becomes {order} and the others move by the same amount.\n" +
                        $"Make all equal: every order becomes {order}, which can change what is drawn in front.",
                        "Keep differences",
                        "Cancel",
                        "Make all equal");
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
