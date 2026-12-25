#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    public sealed partial class AnimationHelperEditorWindow
    {
        private void DrawJumpSettings()
        {
            jumpHeight = EditorGUILayout.Slider("Height (local Y)", jumpHeight, 0.05f, 2f);
            duration = EditorGUILayout.Slider("Duration (s)", duration, 0.1f, 2f);
            bounceCount = EditorGUILayout.IntSlider(
                new GUIContent("Bounce count", "0 = main sine jump only. 1+ = small sequential bounces after landing (near ground)."),
                bounceCount,
                0,
                8);
            bounceStrength = EditorGUILayout.Slider(
                new GUIContent("Bounce strength", "Extra bounce amplitude (after normalized peak)."),
                bounceStrength,
                0f,
                1f);

            EditorGUILayout.Space(SpacingJumpSubsection);
            EditorGUILayout.LabelField("Squash & stretch", EditorStyles.boldLabel);
            squashAmount = EditorGUILayout.Slider(
                new GUIContent("Squash", "Y-axis squeeze / wider XZ-style keys. 0 = off, 1 = full YAML-style, 2 = double deviation."),
                squashAmount,
                0f,
                2f);
            stretchAmount = EditorGUILayout.Slider(
                new GUIContent("Stretch", "Stretch on Y / narrower XZ-style keys. 0 = off, 1 = full YAML-style."),
                stretchAmount,
                0f,
                2f);
        }

        private MotionCurves BuildJump(Transform target, float frameRate)
        {
            BuildBounceSquashStretchCurves(
                target,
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
            return new MotionCurves
            {
                Position = new[] { posX, posY, posZ },
                Scale = new[] { scaleX, scaleY, scaleZ }
            };
        }

        private void ResetJumpToDefaults()
        {
            jumpHeight = DefaultJumpHeight;
            duration = DefaultDuration;
            squashAmount = DefaultSquash;
            stretchAmount = DefaultStretch;
            bounceCount = DefaultBounceCount;
            bounceStrength = DefaultBounceStrength;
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
