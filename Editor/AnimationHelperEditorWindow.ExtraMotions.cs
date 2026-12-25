#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>Animation tab: settings and curves of Drop, Shake, Breathe, Float and Spin.</summary>
    public sealed partial class AnimationHelperEditorWindow
    {
        private const string PrefsDropHeight = "AnimationHelper.Prefs.DropHeight";
        private const string PrefsUiDropHeight = "AnimationHelper.Prefs.UiDropHeight";
        private const string PrefsDropDuration = "AnimationHelper.Prefs.DropDuration";
        private const string PrefsDropBounces = "AnimationHelper.Prefs.DropBounces";
        private const string PrefsDropSquash = "AnimationHelper.Prefs.DropSquash";
        private const string PrefsShakeDuration = "AnimationHelper.Prefs.ShakeDuration";
        private const string PrefsShakeDistance = "AnimationHelper.Prefs.ShakeDistance";
        private const string PrefsUiShakeDistance = "AnimationHelper.Prefs.UiShakeDistance";
        private const string PrefsShakeCount = "AnimationHelper.Prefs.ShakeCount";
        private const string PrefsBreatheDuration = "AnimationHelper.Prefs.BreatheDuration";
        private const string PrefsBreatheAmount = "AnimationHelper.Prefs.BreatheAmount";
        private const string PrefsFloatDuration = "AnimationHelper.Prefs.FloatDuration";
        private const string PrefsFloatDistance = "AnimationHelper.Prefs.FloatDistance";
        private const string PrefsUiFloatDistance = "AnimationHelper.Prefs.UiFloatDistance";
        private const string PrefsSpinDuration = "AnimationHelper.Prefs.SpinDuration";
        private const string PrefsSpinClockwise = "AnimationHelper.Prefs.SpinClockwise";

        private const float DefaultDropHeight = 3f;
        private const float DefaultUiDropHeight = 600f;
        private const float DefaultDropDuration = 0.7f;
        private const int DefaultDropBounces = 2;
        private const float DefaultDropSquash = 0.2f;
        private const float DefaultShakeDuration = 0.4f;
        private const float DefaultShakeDistance = 0.1f;
        private const float DefaultUiShakeDistance = 15f;
        private const int DefaultShakeCount = 4;
        private const float DefaultBreatheDuration = 2.5f;
        private const float DefaultBreatheAmount = 0.04f;
        private const float DefaultFloatDuration = 2.5f;
        private const float DefaultFloatDistance = 0.1f;
        private const float DefaultUiFloatDistance = 15f;
        private const float DefaultSpinDuration = 2f;
        private const bool DefaultSpinClockwise = true;

        /// <summary>Each bounce goes this much as high as the one before it.</summary>
        private const float DropRestitution = 0.16f;

        [SerializeField] private float dropHeight;
        [SerializeField] private float uiDropHeight;
        [SerializeField] private float dropDuration;
        [SerializeField] private int dropBounces;
        [SerializeField] private float dropSquash;
        [SerializeField] private float shakeDuration;
        [SerializeField] private float shakeDistance;
        [SerializeField] private float uiShakeDistance;
        [SerializeField] private int shakeCount;
        [SerializeField] private float breatheDuration;
        [SerializeField] private float breatheAmount;
        [SerializeField] private float floatDuration;
        [SerializeField] private float floatDistance;
        [SerializeField] private float uiFloatDistance;
        [SerializeField] private float spinDuration;
        [SerializeField] private bool spinClockwise;

        private void LoadExtraMotionPrefs()
        {
            dropHeight = EditorPrefs.GetFloat(PrefsDropHeight, DefaultDropHeight);
            uiDropHeight = EditorPrefs.GetFloat(PrefsUiDropHeight, DefaultUiDropHeight);
            dropDuration = EditorPrefs.GetFloat(PrefsDropDuration, DefaultDropDuration);
            dropBounces = EditorPrefs.GetInt(PrefsDropBounces, DefaultDropBounces);
            dropSquash = EditorPrefs.GetFloat(PrefsDropSquash, DefaultDropSquash);
            shakeDuration = EditorPrefs.GetFloat(PrefsShakeDuration, DefaultShakeDuration);
            shakeDistance = EditorPrefs.GetFloat(PrefsShakeDistance, DefaultShakeDistance);
            uiShakeDistance = EditorPrefs.GetFloat(PrefsUiShakeDistance, DefaultUiShakeDistance);
            shakeCount = EditorPrefs.GetInt(PrefsShakeCount, DefaultShakeCount);
            breatheDuration = EditorPrefs.GetFloat(PrefsBreatheDuration, DefaultBreatheDuration);
            breatheAmount = EditorPrefs.GetFloat(PrefsBreatheAmount, DefaultBreatheAmount);
            floatDuration = EditorPrefs.GetFloat(PrefsFloatDuration, DefaultFloatDuration);
            floatDistance = EditorPrefs.GetFloat(PrefsFloatDistance, DefaultFloatDistance);
            uiFloatDistance = EditorPrefs.GetFloat(PrefsUiFloatDistance, DefaultUiFloatDistance);
            spinDuration = EditorPrefs.GetFloat(PrefsSpinDuration, DefaultSpinDuration);
            spinClockwise = EditorPrefs.GetBool(PrefsSpinClockwise, DefaultSpinClockwise);
        }

        private void SaveExtraMotionPrefs()
        {
            EditorPrefs.SetFloat(PrefsDropHeight, dropHeight);
            EditorPrefs.SetFloat(PrefsUiDropHeight, uiDropHeight);
            EditorPrefs.SetFloat(PrefsDropDuration, dropDuration);
            EditorPrefs.SetInt(PrefsDropBounces, dropBounces);
            EditorPrefs.SetFloat(PrefsDropSquash, dropSquash);
            EditorPrefs.SetFloat(PrefsShakeDuration, shakeDuration);
            EditorPrefs.SetFloat(PrefsShakeDistance, shakeDistance);
            EditorPrefs.SetFloat(PrefsUiShakeDistance, uiShakeDistance);
            EditorPrefs.SetInt(PrefsShakeCount, shakeCount);
            EditorPrefs.SetFloat(PrefsBreatheDuration, breatheDuration);
            EditorPrefs.SetFloat(PrefsBreatheAmount, breatheAmount);
            EditorPrefs.SetFloat(PrefsFloatDuration, floatDuration);
            EditorPrefs.SetFloat(PrefsFloatDistance, floatDistance);
            EditorPrefs.SetFloat(PrefsUiFloatDistance, uiFloatDistance);
            EditorPrefs.SetFloat(PrefsSpinDuration, spinDuration);
            EditorPrefs.SetBool(PrefsSpinClockwise, spinClockwise);
        }

        private void ResetExtraMotion()
        {
            switch (motion)
            {
                case MotionKind.Drop:
                    dropHeight = DefaultDropHeight;
                    uiDropHeight = DefaultUiDropHeight;
                    dropDuration = DefaultDropDuration;
                    dropBounces = DefaultDropBounces;
                    dropSquash = DefaultDropSquash;
                    break;
                case MotionKind.Shake:
                    shakeDuration = DefaultShakeDuration;
                    shakeDistance = DefaultShakeDistance;
                    uiShakeDistance = DefaultUiShakeDistance;
                    shakeCount = DefaultShakeCount;
                    break;
                case MotionKind.Breathe:
                    breatheDuration = DefaultBreatheDuration;
                    breatheAmount = DefaultBreatheAmount;
                    break;
                case MotionKind.Float:
                    floatDuration = DefaultFloatDuration;
                    floatDistance = DefaultFloatDistance;
                    uiFloatDistance = DefaultUiFloatDistance;
                    break;
                case MotionKind.Spin:
                    spinDuration = DefaultSpinDuration;
                    spinClockwise = DefaultSpinClockwise;
                    break;
            }
        }

        private void DrawExtraMotionSettings()
        {
            switch (motion)
            {
                case MotionKind.Drop:
                    DrawDistance("Height", "How far above its place it starts.", ref dropHeight, 0.1f, 20f, ref uiDropHeight, 10f, 3000f);
                    dropDuration = EditorGUILayout.Slider(
                        new GUIContent("Duration (s)", "The fall and the bounces together."),
                        dropDuration,
                        0.2f,
                        2f);
                    dropBounces = EditorGUILayout.IntSlider(
                        new GUIContent("Bounces", "Small bounces after landing. 0 = none."),
                        dropBounces,
                        0,
                        4);
                    dropSquash = EditorGUILayout.Slider(
                        new GUIContent("Squash", "How flat it gets when it lands. Squashes toward the object's pivot. 0 = none."),
                        dropSquash,
                        0f,
                        0.5f);
                    break;
                case MotionKind.Shake:
                    shakeDuration = EditorGUILayout.Slider("Duration (s)", shakeDuration, 0.1f, 1.5f);
                    DrawDistance("Distance", "How far to each side at the start; it fades out.", ref shakeDistance, 0.01f, 1f, ref uiShakeDistance, 1f, 200f);
                    shakeCount = EditorGUILayout.IntSlider(
                        new GUIContent("Shakes", "How many times it goes right and left."),
                        shakeCount,
                        1,
                        10);
                    break;
                case MotionKind.Breathe:
                    breatheDuration = EditorGUILayout.Slider(
                        new GUIContent("Loop time (s)", "One loop: one breath in and out. It ends where it starts."),
                        breatheDuration,
                        0.4f,
                        8f);
                    breatheAmount = EditorGUILayout.Slider(
                        new GUIContent("Amount", "How much taller it gets; it gets narrower by half of it. Grows from the object's pivot."),
                        breatheAmount,
                        0.005f,
                        0.3f);
                    break;
                case MotionKind.Float:
                    floatDuration = EditorGUILayout.Slider(
                        new GUIContent("Loop time (s)", "One loop: up, down and back. It ends where it starts."),
                        floatDuration,
                        0.4f,
                        8f);
                    DrawDistance("Distance", "How far up and down from its place.", ref floatDistance, 0.01f, 2f, ref uiFloatDistance, 1f, 300f);
                    break;
                case MotionKind.Spin:
                    spinDuration = EditorGUILayout.Slider(
                        new GUIContent("Loop time (s)", "One loop: one full turn at constant speed."),
                        spinDuration,
                        0.2f,
                        20f);
                    spinClockwise = EditorGUILayout.Toggle("Clockwise", spinClockwise);
                    break;
            }
        }

        private float DropHeightOf(Transform target)
        {
            return IsOnCanvas(target) ? uiDropHeight : dropHeight;
        }

        /// <summary>A fall under gravity: every arc is a parabola, and lower bounces are shorter too.</summary>
        private MotionCurves BuildDrop(Transform target, float frameRate)
        {
            var last = ToFrames(dropDuration, frameRate);
            var total = 1f;
            for (var i = 1; i <= dropBounces; i++)
            {
                total += 2f * Mathf.Pow(DropRestitution, i * 0.5f);
            }

            // Without bounces the end is kept free for the squash.
            var land = Mathf.RoundToInt(last * (dropBounces == 0 ? 0.75f : 1f / total));
            var fall = land / frameRate;
            var dropFrom = DropHeightOf(target);
            var speed = 2f * dropFrom / fall;
            var height = new List<MotionKey>
            {
                new MotionKey { Frame = 0, Value = dropFrom },
                new MotionKey { Frame = land, SlopeIn = -speed }
            };

            var end = (float)land;
            for (var i = 1; i <= dropBounces; i++)
            {
                end += 2f * land * Mathf.Pow(DropRestitution, i * 0.5f);
                var start = height[^1].Frame;
                var stop = i == dropBounces ? last : Mathf.Min(last, Mathf.RoundToInt(end));
                if (stop - start < 2)
                {
                    // Shorter than two frames: there is no room for a peak.
                    break;
                }

                var peak = (start + stop) / 2;
                var top = dropFrom * Mathf.Pow(DropRestitution, i);
                var takeoff = height[^1];
                takeoff.SlopeOut = 2f * top * frameRate / (peak - start);
                height[^1] = takeoff;
                height.Add(new MotionKey { Frame = peak, Value = top });
                height.Add(new MotionKey { Frame = stop, SlopeIn = -2f * top * frameRate / (stop - peak) });
            }

            if (height[^1].Frame < last)
            {
                height.Add(new MotionKey { Frame = last });
            }

            var rest = GetPosition(target);
            for (var i = 0; i < height.Count; i++)
            {
                var key = height[i];
                key.Value += rest.y;
                height[i] = key;
            }

            return new MotionCurves
            {
                Position = new[]
                {
                    FlatCurve(rest.x, last, frameRate),
                    ToCurve(height, 1f, frameRate),
                    FlatCurve(rest.z, last, frameRate)
                },
                Scale = LandingSquash(target.localScale, land, last, frameRate)
            };
        }

        private AnimationCurve[] LandingSquash(Vector3 scale, int land, int last, float frameRate)
        {
            if (dropSquash < 0.001f)
            {
                // The size does not change, so the clip gets no scale keys.
                return null;
            }

            var squash = Mathf.Max(1, Mathf.RoundToInt(last * 0.06f));

            List<MotionKey> Keys(float amount)
            {
                var keys = new List<MotionKey> { new MotionKey { Frame = 0, Value = 1f } };
                if (land - squash > 0)
                {
                    keys.Add(new MotionKey { Frame = land - squash, Value = 1f });
                }

                keys.Add(new MotionKey { Frame = land, Value = 1f + amount });
                var recovered = land + (squash * 3);
                if (recovered < last)
                {
                    keys.Add(new MotionKey { Frame = recovered, Value = 1f });
                }

                keys.Add(new MotionKey { Frame = last, Value = 1f });
                return keys;
            }

            return ScaleMotion(scale, Keys(dropSquash * 0.7f), Keys(-dropSquash), frameRate).Scale;
        }

        /// <summary>Right and left around the object's place, less far each time.</summary>
        private MotionCurves BuildShake(Transform target, float frameRate)
        {
            var rest = GetPosition(target);
            var distance = IsOnCanvas(target) ? uiShakeDistance : shakeDistance;
            var last = ToFrames(shakeDuration, frameRate);
            // Every side needs two frames, or a key would land on its neighbour.
            var sides = Mathf.Min(shakeCount * 2, last / 2);
            var keys = new List<MotionKey> { new MotionKey { Frame = 0, Value = rest.x } };
            for (var i = 0; i < sides; i++)
            {
                var along = (i + 0.5f) / sides;
                var reach = distance * (1f - (i / (float)sides));
                keys.Add(new MotionKey
                {
                    Frame = Mathf.FloorToInt(along * last),
                    Value = rest.x + (i % 2 == 0 ? reach : -reach)
                });
            }

            keys.Add(new MotionKey { Frame = last, Value = rest.x });
            return new MotionCurves
            {
                Position = new[]
                {
                    ToCurve(keys, 1f, frameRate),
                    FlatCurve(rest.y, last, frameRate),
                    FlatCurve(rest.z, last, frameRate)
                }
            };
        }

        private MotionCurves BuildBreathe(Vector3 scale, int delay, float frameRate)
        {
            var last = ToFrames(breatheDuration, frameRate) * Loops;
            return new MotionCurves
            {
                Scale = new[]
                {
                    WaveCurve(scale.x, scale.x * breatheAmount * -0.5f, breatheDuration, delay, frameRate),
                    WaveCurve(scale.y, scale.y * breatheAmount, breatheDuration, delay, frameRate),
                    FlatCurve(scale.z, last, frameRate)
                }
            };
        }

        private MotionCurves BuildFloat(Transform target, int delay, float frameRate)
        {
            var rest = GetPosition(target);
            var distance = IsOnCanvas(target) ? uiFloatDistance : floatDistance;
            var last = ToFrames(floatDuration, frameRate) * Loops;
            return new MotionCurves
            {
                Position = new[]
                {
                    FlatCurve(rest.x, last, frameRate),
                    WaveCurve(rest.y, distance, floatDuration, delay, frameRate),
                    FlatCurve(rest.z, last, frameRate)
                }
            };
        }

        /// <summary>A straight line over full turns; the last frame looks like the first one.</summary>
        private MotionCurves BuildSpin(Transform target, int delay, float frameRate)
        {
            var rest = GetRestEuler(target, FindNearestAnimationRoot(target));
            var turn = ToFrames(spinDuration, frameRate);
            var last = turn * Loops;
            var direction = spinClockwise ? -360f : 360f;
            var speed = direction * frameRate / turn;
            var start = rest.z - (direction * Mathf.Repeat(delay / (float)turn, 1f));
            var keys = new List<MotionKey>
            {
                new MotionKey { Frame = 0, Value = start, SlopeIn = speed, SlopeOut = speed },
                new MotionKey { Frame = last, Value = start + (direction * Loops), SlopeIn = speed, SlopeOut = speed }
            };

            return new MotionCurves
            {
                Rotation = new[]
                {
                    FlatCurve(rest.x, last, frameRate),
                    FlatCurve(rest.y, last, frameRate),
                    ToCurve(keys, 1f, frameRate)
                }
            };
        }
    }
}
#endif
