#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    public sealed partial class AnimationHelperEditorWindow
    {
        private void PlayJump(Transform selected)
        {
            if (s_Animating)
            {
                return;
            }

            if (selected == null)
            {
                return;
            }

            Undo.RegisterCompleteObjectUndo(selected, "BounceSquashStretch preview");

            BuildBounceSquashStretchCurves(
                selected,
                duration,
                jumpHeight,
                bounceCount,
                bounceStrength,
                GetJumpFrameRate(),
                squashAmount,
                stretchAmount,
                out s_CurvePosX,
                out s_CurvePosY,
                out s_CurvePosZ,
                out s_CurveScaleX,
                out s_CurveScaleY,
                out s_CurveScaleZ);

            s_Target = selected;
            s_StartLocalPosition = selected.localPosition;
            s_StartLocalScale = selected.localScale;
            s_Elapsed = 0f;
            s_Duration = Mathf.Max(0.05f, duration);
            s_LastEditorTime = EditorApplication.timeSinceStartup;

            s_Animating = true;
            EditorApplication.update += OnEditorUpdate;
        }

        /// <summary>
        /// Puts the jump on the Animation window's clipboard. The clip is only changed when the user pastes there.
        /// Until other keys are copied, the jump follows the selection, so it can be pasted on one object after another.
        /// </summary>
        private void CopyJump(Transform selected)
        {
            if (selected == null)
            {
                return;
            }

            EditorApplication.update -= FollowSelectionWithCopiedJump;
            if (PutJumpOnClipboard(selected, true))
            {
                copiedJumpState = GetJumpCopyState(selected);
                EditorApplication.update += FollowSelectionWithCopiedJump;
            }
        }

        /// <summary>
        /// Key values depend on the object, its pose at the current frame, the open clip and the sliders,
        /// so the copied keys are rebuilt when any of these changes.
        /// </summary>
        private void FollowSelectionWithCopiedJump()
        {
            if (!AnimationWindowKeyClipboard.HoldsOurKeys)
            {
                EditorApplication.update -= FollowSelectionWithCopiedJump;
                SetJumpMessage(MessageType.None, string.Empty);
                return;
            }

            var go = Selection.activeGameObject;
            var window = AnimationWindowKeyClipboard.FindOpenWindow();
            if (go == null || s_Animating || (window != null && window.playing))
            {
                return;
            }

            var state = GetJumpCopyState(go.transform);
            if (state.Equals(copiedJumpState))
            {
                return;
            }

            copiedJumpState = state;
            if (!PutJumpOnClipboard(go.transform, false))
            {
                // Otherwise a paste would still go to the object selected before.
                AnimationWindowKeyClipboard.ClearOurKeys();
            }
        }

        private JumpCopyState GetJumpCopyState(Transform selected)
        {
            var window = AnimationWindowKeyClipboard.FindOpenWindow();
            return new JumpCopyState
            {
                Target = selected,
                Clip = window != null ? window.animationClip : null,
                Time = window != null ? window.time : 0f,
                Position = selected.localPosition,
                Scale = selected.localScale,
                Settings = (duration, jumpHeight, bounceCount, bounceStrength, squashAmount, stretchAmount)
            };
        }

        private struct JumpCopyState : System.IEquatable<JumpCopyState>
        {
            public Transform Target;
            public AnimationClip Clip;
            public float Time;
            public Vector3 Position;
            public Vector3 Scale;
            public (float, float, int, float, float, float) Settings;

            public bool Equals(JumpCopyState other)
            {
                return ReferenceEquals(Target, other.Target)
                    && ReferenceEquals(Clip, other.Clip)
                    && Time.Equals(other.Time)
                    && Position.Equals(other.Position)
                    && Scale.Equals(other.Scale)
                    && Settings.Equals(other.Settings);
            }
        }

        private bool PutJumpOnClipboard(Transform selected, bool deselectRows)
        {
            if (selected is RectTransform)
            {
                SetJumpMessage(MessageType.Warning, "UI objects (Rect Transform) are not supported; the jump moves Transform position.");
                return false;
            }

            var root = FindNearestAnimationRoot(selected);
            if (root == null)
            {
                SetJumpMessage(
                    MessageType.Warning,
                    $"\"{selected.name}\" has no Animation or Animator on it or above it, so there is no clip to paste into.");
                return false;
            }

            var window = AnimationWindowKeyClipboard.FindOpenWindow();
            var openClip = window != null ? window.animationClip : null;
            var frameRate = GetJumpFrameRate();

            BuildBounceSquashStretchCurves(
                selected,
                duration,
                jumpHeight,
                bounceCount,
                bounceStrength,
                frameRate,
                squashAmount,
                stretchAmount,
                out var posX,
                out var posY,
                out var posZ,
                out var scaleX,
                out var scaleY,
                out var scaleZ);

            var path = AnimationUtility.CalculateTransformPath(selected, root);
            var curves = new List<(EditorCurveBinding Binding, AnimationCurve Curve)>();
            void Add(string property, AnimationCurve curve)
            {
                curves.Add((EditorCurveBinding.FloatCurve(path, typeof(Transform), property), curve));
            }

            // X and Z do not move. A clip without them needs them, or Unity plays them as 0;
            // a clip that already animates them must not get flat keys in the middle of that motion.
            if (!HasCurve(openClip, path, "m_LocalPosition.x"))
            {
                Add("m_LocalPosition.x", posX);
            }

            Add("m_LocalPosition.y", posY);
            if (!HasCurve(openClip, path, "m_LocalPosition.z"))
            {
                Add("m_LocalPosition.z", posZ);
            }

            Add("m_LocalScale.x", scaleX);
            Add("m_LocalScale.y", scaleY);
            Add("m_LocalScale.z", scaleZ);

            if (!AnimationWindowKeyClipboard.TryCopy(curves, frameRate, deselectRows, out var error))
            {
                SetJumpMessage(MessageType.Error, $"Copying to the Animation window is not supported in this Unity version. {error}");
                return false;
            }

            var message = $"The copied jump will go to \"{selected.name}\". " + (openClip != null
                ? $"In the Animation window (\"{openClip.name}\"), click the start frame on the ruler and press Ctrl/Cmd+V."
                : "Open the Animation window on its clip, click the start frame on the ruler and press Ctrl/Cmd+V.");
            message += "\nSelect another object to paste it there instead.";

            var start = window != null ? window.time : 0f;
            var existing = openClip != null ? CountKeysBetween(openClip, curves, start, start + posY.keys[^1].time) : 0;
            if (existing > 0)
            {
                message += $"\nAt the current frame the jump lands on {existing} existing key(s). They stay and mix with it.";
            }

            SetJumpMessage(existing > 0 ? MessageType.Warning : MessageType.Info, message);
            return true;
        }

        private void SetJumpMessage(MessageType type, string message)
        {
            jumpMessageType = type;
            jumpMessage = message;
            Repaint();
        }

        /// <summary>Same root as the Animation window uses: the closest one at or above the object.</summary>
        private static Transform FindNearestAnimationRoot(Transform t)
        {
            while (t != null && !IsAnimationRoot(t))
            {
                t = t.parent;
            }

            return t;
        }

        private static float GetJumpFrameRate()
        {
            var window = AnimationWindowKeyClipboard.FindOpenWindow();
            return window != null && window.animationClip != null ? window.animationClip.frameRate : DefaultFrameRate;
        }

        private static bool HasCurve(AnimationClip clip, string path, string property)
        {
            return clip != null
                && AnimationUtility.GetEditorCurve(clip, EditorCurveBinding.FloatCurve(path, typeof(Transform), property)) != null;
        }

        private static int CountKeysBetween(
            AnimationClip clip,
            List<(EditorCurveBinding Binding, AnimationCurve Curve)> curves,
            float start,
            float end)
        {
            const float tolerance = 0.0001f;
            var count = 0;
            foreach (var (binding, _) in curves)
            {
                var existing = AnimationUtility.GetEditorCurve(clip, binding);
                if (existing == null)
                {
                    continue;
                }

                foreach (var key in existing.keys)
                {
                    if (key.time >= start - tolerance && key.time <= end + tolerance)
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        private void ResetToDefaults()
        {
            jumpHeight = DefaultJumpHeight;
            duration = DefaultDuration;
            squashAmount = DefaultSquash;
            stretchAmount = DefaultStretch;
            bounceCount = DefaultBounceCount;
            bounceStrength = DefaultBounceStrength;
            EditorPrefs.SetFloat(PrefsHeight, jumpHeight);
            EditorPrefs.SetFloat(PrefsDuration, duration);
            EditorPrefs.SetFloat(PrefsSquash, squashAmount);
            EditorPrefs.SetFloat(PrefsStretch, stretchAmount);
            EditorPrefs.SetInt(PrefsBounceCount, bounceCount);
            EditorPrefs.SetFloat(PrefsBounceStrength, bounceStrength);
            Repaint();
        }

        /// <summary>Fraction of the timeline where the main jump arc lands (sin reaches 0). After this, only the smaller ground bounces play.</summary>
        private const float MainJumpEnd = 0.72f;

        /// <summary>Max contribution of the first small bounce (normalized; main peak 1.0).</summary>
        private const float BounceRelativeMax = 0.26f;

        /// <summary>Per-bounce amplitude multiplier (energy loss each landing).</summary>
        private const float BounceRestitution = 0.5f;

        private enum ScaleBlendKind
        {
            Neutral,
            Squash,
            Stretch
        }

        private static void BuildBounceSquashStretchCurves(
            Transform motionRoot,
            float duration,
            float jumpHeight,
            int bounceCnt,
            float bounceStr,
            float frameRate,
            float squash,
            float stretch,
            out AnimationCurve posX,
            out AnimationCurve posY,
            out AnimationCurve posZ,
            out AnimationCurve scaleX,
            out AnimationCurve scaleY,
            out AnimationCurve scaleZ)
        {
            var dur = Mathf.Max(0.05f, duration);
            var h = Mathf.Max(0.01f, jumpHeight);

            var bx = motionRoot.localPosition.x;
            var by = motionRoot.localPosition.y;
            var bz = motionRoot.localPosition.z;
            var bs = motionRoot.localScale;

            // Keys sit on whole frames, as the Animation window expects.
            var lastFrame = Mathf.Max(4, Mathf.RoundToInt(dur * frameRate));

            float T(float u)
            {
                return Mathf.Round(u * lastFrame) / frameRate;
            }

            Vector3 BlendYamlScale(Vector3 yaml, ScaleBlendKind kind)
            {
                switch (kind)
                {
                    case ScaleBlendKind.Squash:
                        return Vector3.Lerp(Vector3.one, yaml, squash);
                    case ScaleBlendKind.Stretch:
                        return Vector3.Lerp(Vector3.one, yaml, stretch);
                    default:
                        return yaml;
                }
            }

            posX = new AnimationCurve(
                new Keyframe(T(0f), bx, 0f, 0f),
                new Keyframe(T(1f), bx, 0f, 0f));

            posZ = new AnimationCurve(
                new Keyframe(T(0f), bz, 0f, 0f),
                new Keyframe(T(1f), bz, 0f, 0f));

            var bc = Mathf.Clamp(bounceCnt, 0, 8);
            var bStr = Mathf.Clamp01(bounceStr);
            posY = BuildJumpHeightCurve(lastFrame, frameRate, by, h, bc, bStr);

            // --- m_LocalScale: preset squash/stretch values; uses the same normalized time as the Y curve (MainJumpEnd = landing) ---
            var me = Mathf.Clamp(MainJumpEnd, 0.05f, 0.98f);
            var yamlSquash = new Vector3(1.3f, 0.7f, 1.3f);
            var yamlStretch = new Vector3(0.85f, 1.2f, 0.85f);
            var yamlStretchLight = new Vector3(0.9f, 1.12f, 0.9f);

            var apexU = me * 0.5f;
            var pushU = Mathf.Max(0.035f, me * 0.06f);
            if (pushU > apexU - 0.02f)
            {
                pushU = Mathf.Max(0.03f, apexU * 0.22f);
            }

            var preLandU = me * 0.9f;
            var usePreLand = preLandU > apexU + 0.04f && preLandU < me - 0.02f;

            var scaleList = new List<(float u, Vector3 yaml, ScaleBlendKind kind)>(10)
            {
                (0f, Vector3.one, ScaleBlendKind.Neutral),
                (pushU, yamlSquash, ScaleBlendKind.Squash),
                (apexU, yamlStretch, ScaleBlendKind.Stretch)
            };

            if (usePreLand)
            {
                scaleList.Add((preLandU, yamlStretch, ScaleBlendKind.Stretch));
            }

            scaleList.Add((me, yamlSquash, ScaleBlendKind.Squash));

            if (bc > 0 && bStr > 0.0001f)
            {
                var uBounceMid = me + 0.5f * (1f - me);
                if (uBounceMid > me + 0.02f && uBounceMid < 1f - 0.02f)
                {
                    scaleList.Add((uBounceMid, yamlStretchLight, ScaleBlendKind.Stretch));
                }
            }

            scaleList.Add((1f, Vector3.one, ScaleBlendKind.Neutral));

            scaleList.Sort((a, b) => a.u.CompareTo(b.u));
            for (var si = 1; si < scaleList.Count; si++)
            {
                if (Mathf.Abs(T(scaleList[si].u) - T(scaleList[si - 1].u)) < 0.5f / frameRate)
                {
                    scaleList.RemoveAt(si);
                    si--;
                }
            }

            var keysX = new Keyframe[scaleList.Count];
            var keysY = new Keyframe[scaleList.Count];
            var keysZ = new Keyframe[scaleList.Count];
            for (var i = 0; i < scaleList.Count; i++)
            {
                var v = Vector3.Scale(bs, BlendYamlScale(scaleList[i].yaml, scaleList[i].kind));
                var t = T(scaleList[i].u);
                keysX[i] = new Keyframe(t, v.x);
                keysY[i] = new Keyframe(t, v.y);
                keysZ[i] = new Keyframe(t, v.z);
            }

            scaleX = new AnimationCurve(keysX);
            scaleY = new AnimationCurve(keysY);
            scaleZ = new AnimationCurve(keysZ);
        }

        /// <summary>
        /// One key per takeoff, peak and landing. The slope at the ground is that of a sine arc, so two keys per arc
        /// stay within about 1% of it; the slope breaks at each landing, which is the bounce.
        /// </summary>
        private static AnimationCurve BuildJumpHeightCurve(
            int lastFrame,
            float frameRate,
            float baseY,
            float height,
            int bounceCount,
            float bounceStrength)
        {
            var landFrame = Mathf.Clamp(Mathf.RoundToInt(MainJumpEnd * lastFrame), 2, lastFrame - 1);
            var arcs = new List<(int Start, int End, float Height)> { (0, landFrame, height) };

            if (bounceStrength > 0.0001f)
            {
                for (var i = 0; i < bounceCount; i++)
                {
                    var start = arcs[^1].End;
                    var end = Mathf.RoundToInt(Mathf.Lerp(landFrame, lastFrame, (i + 1) / (float)bounceCount));
                    if (end - start < 2)
                    {
                        // Shorter than two frames: there is no room for a peak.
                        continue;
                    }

                    var amplitude = bounceStrength * BounceRelativeMax * Mathf.Pow(BounceRestitution, i);
                    arcs.Add((start, end, height * amplitude));
                }
            }

            var keys = new List<Keyframe>();
            var slopeIn = 0f;
            foreach (var (start, end, arcHeight) in arcs)
            {
                var peak = (start + end) / 2;
                keys.Add(new Keyframe(start / frameRate, baseY, slopeIn, GroundSlope(arcHeight, peak - start, frameRate)));
                keys.Add(new Keyframe(peak / frameRate, baseY + arcHeight, 0f, 0f));
                slopeIn = -GroundSlope(arcHeight, end - peak, frameRate);
            }

            var finalFrame = arcs[^1].End;
            keys.Add(new Keyframe(finalFrame / frameRate, baseY, slopeIn, 0f));
            if (finalFrame < lastFrame)
            {
                keys.Add(new Keyframe(lastFrame / frameRate, baseY, 0f, 0f));
            }

            var curve = new AnimationCurve(keys.ToArray());
            for (var i = 0; i < curve.length; i++)
            {
                // Broken tangents, or the Animation window makes both sides of a landing equal.
                AnimationUtility.SetKeyBroken(curve, i, true);
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Free);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Free);
            }

            return curve;
        }

        private static float GroundSlope(float arcHeight, int frames, float frameRate)
        {
            return arcHeight * Mathf.PI * 0.5f * frameRate / frames;
        }
    }
}
#endif
