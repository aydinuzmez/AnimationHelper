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
                positionSamples,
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

        private void SaveJumpIntoExistingClip(Transform selected)
        {
            if (targetClip == null)
            {
                EditorUtility.DisplayDialog(
                    "No target clip",
                    "Select an AnimationClip above to write the animation.",
                    "OK");
                return;
            }

            if (selected == null)
            {
                return;
            }

            if (!TryGetClipBindingPathForJump(selected, out var curvePath, out var bindingErr))
            {
                EditorUtility.DisplayDialog(
                    "Animation Helper",
                    bindingErr ?? "Could not compute clip path.",
                    "OK");
                return;
            }

            Undo.RegisterCompleteObjectUndo(targetClip, "BounceSquashStretch clip");

            BuildBounceSquashStretchCurves(
                selected,
                duration,
                jumpHeight,
                bounceCount,
                bounceStrength,
                positionSamples,
                squashAmount,
                stretchAmount,
                out var cx,
                out var cy,
                out var cz,
                out var sx,
                out var sy,
                out var sz);

            SetTransformCurve(targetClip, curvePath, "m_LocalPosition.x", cx);
            SetTransformCurve(targetClip, curvePath, "m_LocalPosition.y", cy);
            SetTransformCurve(targetClip, curvePath, "m_LocalPosition.z", cz);
            SetTransformCurve(targetClip, curvePath, "m_LocalScale.x", sx);
            SetTransformCurve(targetClip, curvePath, "m_LocalScale.y", sy);
            SetTransformCurve(targetClip, curvePath, "m_LocalScale.z", sz);

            EditorUtility.SetDirty(targetClip);
            AssetDatabase.SaveAssets();

            var reselect = selected.gameObject;
            Selection.activeGameObject = reselect;
            EditorGUIUtility.PingObject(targetClip);
            EditorApplication.delayCall += () =>
            {
                if (reselect != null)
                {
                    Selection.activeGameObject = reselect;
                }
            };

            Debug.Log(
                $"BounceSquashStretch written: {AssetDatabase.GetAssetPath(targetClip)} — target: {selected.name}, path: \"{curvePath}\"",
                targetClip);
        }

        private void ResetToDefaults()
        {
            jumpHeight = DefaultJumpHeight;
            duration = DefaultDuration;
            squashAmount = DefaultSquash;
            stretchAmount = DefaultStretch;
            bounceCount = DefaultBounceCount;
            bounceStrength = DefaultBounceStrength;
            positionSamples = DefaultPosSamples;
            EditorPrefs.SetFloat(PrefsHeight, jumpHeight);
            EditorPrefs.SetFloat(PrefsDuration, duration);
            EditorPrefs.SetFloat(PrefsSquash, squashAmount);
            EditorPrefs.SetFloat(PrefsStretch, stretchAmount);
            EditorPrefs.SetInt(PrefsBounceCount, bounceCount);
            EditorPrefs.SetFloat(PrefsBounceStrength, bounceStrength);
            EditorPrefs.SetInt(PrefsPosSamples, positionSamples);
            Repaint();
        }

        private static void SetTransformCurve(AnimationClip clip, string curvePath, string propertyName, AnimationCurve curve)
        {
            var binding = EditorCurveBinding.FloatCurve(curvePath, typeof(Transform), propertyName);
            AnimationUtility.SetEditorCurve(clip, binding, curve);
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
            int posSamples,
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

            float T(float u)
            {
                return u * dur;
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
            var samples = Mathf.Clamp(posSamples, MinPosSamples, MaxPosSamples);
            var yKeys = new Keyframe[samples + 1];
            for (var i = 0; i <= samples; i++)
            {
                var t01 = i / (float)samples;
                var shape = SampleJumpY01(t01, bc, bStr);
                yKeys[i] = new Keyframe(T(t01), by + h * shape);
            }

            posY = new AnimationCurve(yKeys);
            for (var i = 0; i < posY.length; i++)
            {
                AnimationUtility.SetKeyLeftTangentMode(posY, i, AnimationUtility.TangentMode.ClampedAuto);
                AnimationUtility.SetKeyRightTangentMode(posY, i, AnimationUtility.TangentMode.ClampedAuto);
            }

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
                if (Mathf.Abs(scaleList[si].u - scaleList[si - 1].u) < 0.0005f)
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

        /// <summary>Returns normalized height in [0,1]. From 0 to MainJumpEnd it is one sine arc (0 to 1 to 0); after that only the small ground bounces, which start from 0.</summary>
        private static float SampleJumpY01(float t01, int bounceCount, float bounceStrength)
        {
            var tEnd = Mathf.Clamp(MainJumpEnd, 0.05f, 0.98f);

            if (t01 <= tEnd)
            {
                var u = t01 / tEnd;
                return Mathf.Sin(Mathf.PI * u);
            }

            if (bounceCount <= 0 || bounceStrength <= 0.0001f)
            {
                return 0f;
            }

            var p = (t01 - tEnd) / (1f - tEnd);
            var extra = 0f;
            for (var i = 0; i < bounceCount; i++)
            {
                var segStart = i / (float)bounceCount;
                var segEnd = (i + 1) / (float)bounceCount;
                if (p < segStart || p > segEnd + 0.0001f)
                {
                    continue;
                }

                var denom = segEnd - segStart;
                var local = denom > 0.0001f ? (p - segStart) / denom : 0f;
                var bump = Mathf.Sin(Mathf.PI * local);
                var amp = bounceStrength * BounceRelativeMax * Mathf.Pow(BounceRestitution, i);
                extra += amp * bump;
            }

            return Mathf.Clamp01(extra);
        }

        /// <summary>Computes the clip binding path for the selected transform, relative to the Animator or Animation root. Fails if neither root is above the object.</summary>
        private static bool TryGetClipBindingPathForJump(Transform selected, out string curvePath, out string errorMessage)
        {
            curvePath = string.Empty;
            errorMessage = null;

            if (selected == null)
            {
                errorMessage = "No object selected.";
                return false;
            }

            var animator = selected.GetComponentInParent<Animator>(true);
            if (animator != null)
            {
                if (!IsTransformUnderMotionRoot(selected, animator.transform))
                {
                    errorMessage = "Selected object is not under the Animator root.";
                    return false;
                }

                curvePath = AnimationUtility.CalculateTransformPath(selected, animator.transform);
                return true;
            }

            var legacy = selected.GetComponentInParent<Animation>(true);
            if (legacy != null)
            {
                if (!IsTransformUnderMotionRoot(selected, legacy.transform))
                {
                    errorMessage = "Selected object is not under the Animation component root.";
                    return false;
                }

                curvePath = AnimationUtility.CalculateTransformPath(selected, legacy.transform);
                return true;
            }

            errorMessage =
                "Recording requires an Animator or Animation above the selected object (clip path is written relative to that root).";
            return false;
        }
    }
}
#endif
