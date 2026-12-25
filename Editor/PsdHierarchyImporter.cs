#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// Builds a GameObject hierarchy from a PSD tree; optionally adds SpriteRenderers on leaves.
    /// </summary>
    internal static class PsdHierarchyImporter
    {
        internal static void CreateGameObjectsFromTree(Transform parent, PsdTreeNode root)
        {
            CreateGameObjectsFromTree(parent, root, null, 0, 0, 100f, "Default");
        }

        internal static void CreateGameObjectsFromTree(
            Transform parent,
            PsdTreeNode root,
            IReadOnlyDictionary<PsdTreeNode, Sprite> spritesByNode)
        {
            CreateGameObjectsFromTree(parent, root, spritesByNode, 0, 0, 100f, "Default");
        }

        /// <summary>
        ///     Creates a GameObject hierarchy under <paramref name="parent" /> from the PSD layer tree,
        ///     giving each leaf its sprite and a sequential sorting order. Layers hidden in Photoshop are created inactive.
        /// </summary>
        /// <param name="parent">Transform the created hierarchy is parented under.</param>
        /// <param name="root">Root PSD tree node whose children are instantiated.</param>
        /// <param name="spritesByNode">Map from each PSD tree node to its imported sprite.</param>
        /// <param name="documentWidthPixels">PSD header width in pixels; 0 skips positioning.</param>
        /// <param name="documentHeightPixels">PSD header height in pixels.</param>
        /// <param name="pixelsPerUnit">Same PPU as Sprite/PNG (position units).</param>
        /// <param name="sortingLayerName">Sorting layer name defined in the project (Tags and Layers).</param>
        internal static void CreateGameObjectsFromTree(
            Transform parent,
            PsdTreeNode root,
            IReadOnlyDictionary<PsdTreeNode, Sprite> spritesByNode,
            int documentWidthPixels,
            int documentHeightPixels,
            float pixelsPerUnit,
            string sortingLayerName)
        {
            if (parent == null || root == null)
            {
                return;
            }

            var layerName = string.IsNullOrEmpty(sortingLayerName) ? "Default" : sortingLayerName;

            var docOk = documentWidthPixels > 0 && documentHeightPixels > 0 && pixelsPerUnit > 0f;
            var sequentialSorting =
                BuildSequentialSortingOrderByPsdStack(spritesByNode);
            foreach (var child in root.Children)
            {
                CreateRecursive(
                    parent,
                    child,
                    spritesByNode,
                    sequentialSorting,
                    null,
                    documentWidthPixels,
                    documentHeightPixels,
                    pixelsPerUnit,
                    layerName,
                    docOk);
            }
        }

        /// <summary>
        /// File indices can skip (1,2,3,7…) because of groups/dividers. Maps only leaves that got Sprites
        /// to sequential 0…N-1 order by PSD stack order.
        /// </summary>
        private static IReadOnlyDictionary<PsdTreeNode, int> BuildSequentialSortingOrderByPsdStack(
            IReadOnlyDictionary<PsdTreeNode, Sprite> spritesByNode)
        {
            if (spritesByNode == null || spritesByNode.Count == 0)
            {
                return null;
            }

            var keys = new List<PsdTreeNode>(spritesByNode.Keys);
            keys.Sort(ComparePsdStackOrder);

            var dict = new Dictionary<PsdTreeNode, int>(spritesByNode.Count);
            for (var i = 0; i < keys.Count; i++)
            {
                dict[keys[i]] = i;
            }

            return dict;
        }

        private static int ComparePsdStackOrder(PsdTreeNode a, PsdTreeNode b)
        {
            var ai = a.SourceBottomToTopLayerIndex;
            var bi = b.SourceBottomToTopLayerIndex;
            if (ai < 0)
            {
                ai = int.MaxValue;
            }

            if (bi < 0)
            {
                bi = int.MaxValue;
            }

            return ai.CompareTo(bi);
        }

        private static void CreateRecursive(
            Transform parent,
            PsdTreeNode node,
            IReadOnlyDictionary<PsdTreeNode, Sprite> spritesByNode,
            IReadOnlyDictionary<PsdTreeNode, int> sequentialSortingOrder,
            PsdTreeNode parentPsdNode,
            int documentWidthPixels,
            int documentHeightPixels,
            float pixelsPerUnit,
            string sortingLayerName,
            bool documentDimensionsOk)
        {
            const string undoName = "PSD hierarchy";
            var goName = string.IsNullOrEmpty(node.Name) ? "Layer" : node.Name;
            var go = new GameObject(goName);
            Undo.RegisterCreatedObjectUndo(go, undoName);
            Undo.SetTransformParent(go.transform, parent, undoName);

            if (documentDimensionsOk)
            {
                Undo.RecordObject(go.transform, undoName);
                go.transform.localPosition = ComputePsdLocalPosition(
                    node,
                    parentPsdNode,
                    documentWidthPixels,
                    documentHeightPixels,
                    pixelsPerUnit);
            }
            else
            {
                Undo.RecordObject(go.transform, undoName);
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                go.transform.localScale = Vector3.one;
            }

            if (!node.IsGroup && spritesByNode != null && spritesByNode.TryGetValue(node, out var spr) && spr != null)
            {
                var sr = Undo.AddComponent<SpriteRenderer>(go);
                sr.sprite = spr;
                sr.sortingLayerName = sortingLayerName;
                if (sequentialSortingOrder != null &&
                    sequentialSortingOrder.TryGetValue(node, out var stackOrder))
                {
                    sr.sortingOrder = stackOrder;
                }
                else
                {
                    sr.sortingOrder = node.SourceBottomToTopLayerIndex >= 0 ? node.SourceBottomToTopLayerIndex : 0;
                }
            }

            foreach (var c in node.Children)
            {
                CreateRecursive(
                    go.transform,
                    c,
                    spritesByNode,
                    sequentialSortingOrder,
                    node,
                    documentWidthPixels,
                    documentHeightPixels,
                    pixelsPerUnit,
                    sortingLayerName,
                    documentDimensionsOk);
            }

            if (node.IsHidden)
            {
                go.SetActive(false);
            }
        }

        /// <summary>
        /// Converts layer center in document pixels to Unity local position relative to parent PSD node (or doc center at root); Y is flipped.
        /// </summary>
        private static Vector3 ComputePsdLocalPosition(
            PsdTreeNode node,
            PsdTreeNode parentPsdNode,
            int documentWidthPixels,
            int documentHeightPixels,
            float pixelsPerUnit)
        {
            if (!TryGetLayerCenterDocPx(node, out var nodeCenter))
            {
                return Vector3.zero;
            }

            Vector2 refCenter;
            if (parentPsdNode == null)
            {
                refCenter = new Vector2(documentWidthPixels * 0.5f, documentHeightPixels * 0.5f);
            }
            else if (!TryGetLayerCenterDocPx(parentPsdNode, out refCenter))
            {
                refCenter = new Vector2(documentWidthPixels * 0.5f, documentHeightPixels * 0.5f);
            }

            var d = nodeCenter - refCenter;
            return new Vector3(d.x / pixelsPerUnit, -d.y / pixelsPerUnit, 0f);
        }

        private static bool TryGetLayerCenterDocPx(PsdTreeNode node, out Vector2 center)
        {
            center = default;
            if (node == null || node.LayerWidth <= 0 || node.LayerHeight <= 0)
            {
                return false;
            }

            center = new Vector2(
                (node.LayerBoundsLeft + node.LayerBoundsRight) * 0.5f,
                (node.LayerBoundsTop + node.LayerBoundsBottom) * 0.5f);
            return true;
        }

        internal static bool TryGetFullPathFromAsset(UnityEngine.Object asset, out string fullPath, out string error)
        {
            fullPath = null;
            error = null;

            if (asset == null)
            {
                error = "Select a PSD file.";
                return false;
            }

            var assetPath = AssetDatabase.GetAssetPath(asset);
            if (string.IsNullOrEmpty(assetPath))
            {
                error = "Select a PSD file inside the project.";
                return false;
            }

            if (!assetPath.EndsWith(".psd", System.StringComparison.OrdinalIgnoreCase))
            {
                error = "File must have a .psd extension.";
                return false;
            }

            if (!assetPath.StartsWith("Assets/", System.StringComparison.Ordinal))
            {
                error = "Only PSD files under Assets are supported.";
                return false;
            }

            var rel = assetPath.Substring("Assets/".Length);
            fullPath = Path.GetFullPath(Path.Combine(Application.dataPath, rel));
            if (!File.Exists(fullPath))
            {
                error = "File not found on disk.";
                return false;
            }

            return true;
        }

        /// <summary>Any absolute disk path to a .psd file (including outside the project).</summary>
        internal static bool TryValidateAbsolutePsdPath(string fullPath, out string error)
        {
            error = null;
            if (string.IsNullOrWhiteSpace(fullPath))
            {
                error = "PSD path is empty.";
                return false;
            }

            fullPath = fullPath.Trim();
            if (!fullPath.EndsWith(".psd", StringComparison.OrdinalIgnoreCase))
            {
                error = "File must have a .psd extension.";
                return false;
            }

            if (!File.Exists(fullPath))
            {
                error = "File not found.";
                return false;
            }

            return true;
        }
    }
}
#endif
