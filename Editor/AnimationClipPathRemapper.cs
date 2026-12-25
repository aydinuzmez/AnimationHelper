#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// Changes object paths inside an AnimationClip by editing only the stored path strings, so no key is rewritten.
    /// <c>AnimationUtility.SetEditorCurve</c> must not be used for this: on rotation curves it replaces the
    /// animator's few Euler keys with one baked key per frame.
    /// </summary>
    internal static class AnimationClipPathRemapper
    {
        private static readonly string[] CurveArrays =
        {
            "m_RotationCurves", "m_CompressedRotationCurves", "m_EulerCurves", "m_PositionCurves", "m_ScaleCurves",
            "m_FloatCurves", "m_PPtrCurves", "m_EditorCurves", "m_EulerEditorCurves",
        };

        internal struct Result
        {
            /// <summary>Object paths that were changed.</summary>
            public int MovedPaths;
            /// <summary>Object paths left alone because the clip already animates the same property at the new path.</summary>
            public int SkippedPaths;
            /// <summary>Set when the keys did not survive unchanged; the clip was put back as it was.</summary>
            public string Error;
        }

        /// <summary>Applies <paramref name="remap" /> to every path in the clip. Registers Undo.</summary>
        /// <param name="clip">Clip to edit.</param>
        /// <param name="remap">Returns the new path, or the same path to leave it alone.</param>
        internal static Result Remap(AnimationClip clip, Func<string, string> remap)
        {
            var result = new Result();
            var moves = CollectMoves(clip, remap, ref result);
            if (moves.Count == 0)
            {
                return result;
            }

            string Move(string path)
            {
                return moves.TryGetValue(path, out var newPath) ? newPath : path;
            }

            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            List<string> expected;
            using (var serializedClip = new SerializedObject(clip))
            {
                expected = Describe(serializedClip, Move);
                foreach (var arrayName in CurveArrays)
                {
                    var curves = serializedClip.FindProperty(arrayName);
                    for (var i = 0; curves != null && i < curves.arraySize; i++)
                    {
                        var path = FindPath(curves.GetArrayElementAtIndex(i));
                        if (path != null && moves.TryGetValue(path.stringValue, out var newPath))
                        {
                            path.stringValue = newPath;
                        }
                    }
                }

                // Unity clears and rebuilds the hashed copy of the paths (m_ClipBindingConstant) by itself.
                serializedClip.ApplyModifiedProperties();
            }

            using (var check = new SerializedObject(clip))
            {
                var actual = Describe(check, path => path);
                if (!SameContent(expected, actual))
                {
                    Undo.RevertAllDownToGroup(group);
                    result.MovedPaths = 0;
                    result.Error = $"\"{clip.name}\" was not changed: its keys would not have stayed the same.";
                    return result;
                }
            }

            EditorUtility.SetDirty(clip);
            EditorApplication.RepaintAnimationWindow();
            result.MovedPaths = moves.Count;
            return result;
        }

        private static Dictionary<string, string> CollectMoves(AnimationClip clip, Func<string, string> remap, ref Result result)
        {
            var propertiesByPath = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            void AddBindings(EditorCurveBinding[] bindings)
            {
                foreach (var binding in bindings)
                {
                    if (!propertiesByPath.TryGetValue(binding.path, out var properties))
                    {
                        properties = new HashSet<string>(StringComparer.Ordinal);
                        propertiesByPath.Add(binding.path, properties);
                    }

                    properties.Add(GetPropertyKey(binding));
                }
            }

            AddBindings(AnimationUtility.GetCurveBindings(clip));
            AddBindings(AnimationUtility.GetObjectReferenceCurveBindings(clip));

            var moves = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var oldPath in new List<string>(propertiesByPath.Keys))
            {
                var newPath = remap(oldPath);
                if (newPath == oldPath)
                {
                    continue;
                }

                if (!propertiesByPath.TryGetValue(newPath, out var existing))
                {
                    existing = new HashSet<string>(StringComparer.Ordinal);
                    propertiesByPath.Add(newPath, existing);
                }

                if (existing.Overlaps(propertiesByPath[oldPath]))
                {
                    result.SkippedPaths++;
                    continue;
                }

                existing.UnionWith(propertiesByPath[oldPath]);
                moves.Add(oldPath, newPath);
            }

            return moves;
        }

        /// <summary>Component plus property without its axis; every form of rotation counts as the same property.</summary>
        private static string GetPropertyKey(EditorCurveBinding binding)
        {
            var name = binding.propertyName;
            if (binding.type == typeof(Transform) &&
                (name.StartsWith("m_LocalRotation", StringComparison.Ordinal) ||
                    name.StartsWith("localEuler", StringComparison.Ordinal)))
            {
                return "Transform.rotation";
            }

            var axis = name.LastIndexOf('.');
            var isAxis = axis >= 0 && axis == name.Length - 2;
            return $"{binding.type?.FullName}.{(isAxis ? name.Substring(0, axis) : name)}";
        }

        private static SerializedProperty FindPath(SerializedProperty curve)
        {
            return curve.FindPropertyRelative("path") ?? curve.FindPropertyRelative("m_Path");
        }

        /// <summary>One line per stored curve: where it is, what it animates and how many keys it has.</summary>
        private static List<string> Describe(SerializedObject serializedClip, Func<string, string> remap)
        {
            var lines = new List<string>();
            foreach (var arrayName in CurveArrays)
            {
                var curves = serializedClip.FindProperty(arrayName);
                for (var i = 0; curves != null && i < curves.arraySize; i++)
                {
                    var curve = curves.GetArrayElementAtIndex(i);
                    var path = FindPath(curve)?.stringValue ?? string.Empty;
                    var attribute = curve.FindPropertyRelative("attribute")?.stringValue ?? string.Empty;
                    var keys = curve.FindPropertyRelative("curve.m_Curve") ?? curve.FindPropertyRelative("curve");
                    var keyCount = keys != null && keys.isArray ? keys.arraySize : -1;
                    lines.Add($"{arrayName}|{remap(path)}|{attribute}|{keyCount}");
                }
            }

            lines.Sort(StringComparer.Ordinal);
            return lines;
        }

        private static bool SameContent(List<string> a, List<string> b)
        {
            if (a.Count != b.Count)
            {
                return false;
            }

            for (var i = 0; i < a.Count; i++)
            {
                if (!string.Equals(a[i], b[i], StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }
    }
}
#endif
