#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// Puts curves on the Animation window's own key clipboard, so they can be pasted there with Ctrl/Cmd+V.
    /// The clipboard is internal to Unity and reached through reflection: when a Unity version changes it,
    /// <see cref="TryCopy"/> returns false and nothing is touched. No clip is ever written here.
    /// </summary>
    internal static class AnimationWindowKeyClipboard
    {
        private const BindingFlags AnyMember =
            BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

        /// <summary>The clip behind the last copied keys; they need it for as long as they are on the clipboard.</summary>
        private static AnimationClip s_source;

        private static FieldInfo s_clipboardField;
        private static object s_firstKey;
        private static int s_keyCount;

        /// <summary>False once the user copied other keys in the Animation window; those must not be replaced.</summary>
        public static bool HoldsOurKeys
        {
            get
            {
                return s_clipboardField?.GetValue(null) is IList keys
                    && keys.Count == s_keyCount
                    && (s_keyCount == 0 || ReferenceEquals(keys[0], s_firstKey));
            }
        }

        /// <summary>Empties the clipboard if the keys on it are ours.</summary>
        public static void ClearOurKeys()
        {
            if (HoldsOurKeys)
            {
                SetKeys((IList)Activator.CreateInstance(s_clipboardField.FieldType));
            }
        }

        private static void SetKeys(IList keys)
        {
            s_clipboardField.SetValue(null, keys);
            s_keyCount = keys.Count;
            s_firstKey = keys.Count > 0 ? keys[0] : null;
        }

        /// <summary>The open Animation window, or null. Never opens one.</summary>
        public static AnimationWindow FindOpenWindow()
        {
            return Resources.FindObjectsOfTypeAll<AnimationWindow>().FirstOrDefault();
        }

        public static bool TryCopy(
            IReadOnlyList<(EditorCurveBinding Binding, AnimationCurve Curve)> curves,
            float frameRate,
            bool deselectRows,
            out string error)
        {
            // The clipboard keys refer to a clip only for their curve; this one is never saved.
            var source = new AnimationClip { frameRate = frameRate, legacy = true, hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var assembly = typeof(AnimationWindow).Assembly;
                var stateType = assembly.GetType("UnityEditorInternal.AnimationWindowState", true);
                var curveType = assembly.GetType("UnityEditorInternal.AnimationWindowCurve", true);
                // Unity 6.3 and later wrap the clip; before, the window curve takes the clip itself.
                var clipType = assembly.GetType("UnityEditor.AnimationWindowBuiltin.AnimationWindowClip");

                var clipboardField = stateType.GetField("s_KeyframeClipboard", AnyMember)
                    ?? throw new MissingFieldException(stateType.Name, "s_KeyframeClipboard");
                var keyframesProperty = curveType.GetProperty("keyframes", AnyMember)
                    ?? throw new MissingMemberException(curveType.Name, "keyframes");

                foreach (var (binding, curve) in curves)
                {
                    AnimationUtility.SetEditorCurve(source, binding, curve);
                }

                var windowClip = clipType != null
                    ? Activator.CreateInstance(clipType, AnyMember, null, new object[] { source }, null)
                    : source;
                var keys = (IList)Activator.CreateInstance(clipboardField.FieldType);
                foreach (var (binding, _) in curves)
                {
                    var windowCurve = Activator.CreateInstance(
                        curveType, AnyMember, null, new[] { windowClip, binding, typeof(float) }, null);
                    foreach (var key in (IEnumerable)keyframesProperty.GetValue(windowCurve))
                    {
                        keys.Add(key);
                    }
                }

                if (keys.Count != curves.Sum(c => c.Curve.length))
                {
                    throw new InvalidOperationException("The Animation window read a different number of keys.");
                }

                if (deselectRows)
                {
                    DeselectRows(stateType);
                }

                s_clipboardField = clipboardField;
                SetKeys(keys);
                if (s_source != null)
                {
                    UnityEngine.Object.DestroyImmediate(s_source);
                }

                s_source = source;
                error = null;
                return true;
            }
            catch (Exception e)
            {
                UnityEngine.Object.DestroyImmediate(source);
                error = (e is TargetInvocationException && e.InnerException != null ? e.InnerException : e).Message;
                return false;
            }
        }

        /// <summary>
        /// The window pastes into the selected rows when it can match them, even on another object.
        /// With no row selected it always uses the copied object's own path.
        /// </summary>
        private static void DeselectRows(Type stateType)
        {
            var window = FindOpenWindow();
            if (window == null)
            {
                return;
            }

            var stateProperty = typeof(AnimationWindow).GetProperty("state", AnyMember)
                ?? throw new MissingMemberException(nameof(AnimationWindow), "state");
            var deselect = stateType.GetMethod("ClearHierarchySelection", AnyMember, null, Type.EmptyTypes, null)
                ?? throw new MissingMethodException(stateType.Name, "ClearHierarchySelection");
            var state = stateProperty.GetValue(window);
            if (state != null)
            {
                deselect.Invoke(state, null);
                window.Repaint();
            }
        }
    }
}
#endif
