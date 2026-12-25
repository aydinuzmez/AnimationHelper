#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AnimationHelper
{
    /// <summary>
    /// Looping preview of the shown motion. It moves the real objects, so their own pose is put back
    /// when the preview stops and whenever something reads or saves it.
    /// </summary>
    public sealed partial class AnimationHelperEditorWindow
    {
        /// <summary>Rest between two loops, so that a short motion can be read. Sway loops without one.</summary>
        private const float PreviewPause = 0.4f;

        private static readonly List<PreviewTarget> s_PreviewTargets = new List<PreviewTarget>();
        private static float s_PreviewLength;
        private static float s_PreviewPause;
        private static float s_Elapsed;
        private static double s_LastEditorTime;
        private static bool s_Animating;

        /// <summary>The object has its own pose while the user is in the Animation window; the preview goes on afterwards.</summary>
        private static bool s_PreviewPaused;

        private struct Pose3
        {
            public Vector3 Position;
            public Quaternion Rotation;
            public Vector3 Scale;

            public static Pose3 Of(Transform t)
            {
                return new Pose3 { Position = t.localPosition, Rotation = t.localRotation, Scale = t.localScale };
            }
        }

        private sealed class PreviewTarget
        {
            public readonly Transform Transform;
            public Pose3 StartPose;
            public MotionCurves Curves;

            /// <summary>The pose the preview set last; anything else means someone moved the object.</summary>
            private Pose3 appliedPose;

            public PreviewTarget(Transform transform)
            {
                Transform = transform;
                AdoptPose();
            }

            public bool WasMovedByOthers =>
                Transform == null
                || !Transform.localPosition.Equals(appliedPose.Position)
                || !Transform.localRotation.Equals(appliedPose.Rotation)
                || !Transform.localScale.Equals(appliedPose.Scale);

            /// <summary>Takes the pose the object has now as its own.</summary>
            public void AdoptPose()
            {
                StartPose = Pose3.Of(Transform);
                appliedPose = StartPose;
            }

            public void PutBack()
            {
                Transform.localPosition = StartPose.Position;
                Transform.localRotation = StartPose.Rotation;
                Transform.localScale = StartPose.Scale;
                appliedPose = Pose3.Of(Transform);
            }

            /// <summary>Like <see cref="PutBack"/>, but a property someone else changed keeps that change.</summary>
            public void PutBackUnlessChanged()
            {
                if (Transform == null)
                {
                    return;
                }

                if (Transform.localPosition.Equals(appliedPose.Position))
                {
                    Transform.localPosition = StartPose.Position;
                }

                if (Transform.localRotation.Equals(appliedPose.Rotation))
                {
                    Transform.localRotation = StartPose.Rotation;
                }

                if (Transform.localScale.Equals(appliedPose.Scale))
                {
                    Transform.localScale = StartPose.Scale;
                }
            }

            public void Apply(float elapsed)
            {
                var time = Mathf.Min(elapsed, Curves.Duration);
                if (Curves.Position != null)
                {
                    Transform.localPosition = Evaluate(Curves.Position, time);
                }

                if (Curves.Rotation != null)
                {
                    Transform.localRotation = Quaternion.Euler(Evaluate(Curves.Rotation, time));
                }

                if (Curves.Scale != null)
                {
                    Transform.localScale = Evaluate(Curves.Scale, time);
                }

                appliedPose = Pose3.Of(Transform);
            }
        }

        /// <summary>While it is open, the previewed objects have their own pose. Does nothing when no preview plays.</summary>
        private readonly struct RestPoseScope : IDisposable
        {
            private readonly bool active;

            private RestPoseScope(bool active)
            {
                this.active = active;
            }

            public static RestPoseScope Enter()
            {
                if (!s_Animating || s_PreviewPaused || WasMovedByOthers())
                {
                    return default;
                }

                PutTargetsBack();
                return new RestPoseScope(true);
            }

            public void Dispose()
            {
                if (active && s_Animating)
                {
                    ApplyPreview();
                }
            }
        }

        private void TogglePreview()
        {
            if (s_Animating)
            {
                StopPreview();
                Repaint();
                return;
            }

            var targets = GetMotionTargets(out _);
            if (targets.Count == 0)
            {
                return;
            }

            s_PreviewTargets.Clear();
            s_PreviewTargets.AddRange(targets.ConvertAll(t => new PreviewTarget(t)));
            s_Elapsed = 0f;
            s_LastEditorTime = EditorApplication.timeSinceStartup;
            s_Animating = true;
            s_PreviewPaused = false;
            RefreshPreview();

            EditorApplication.update += OnEditorUpdate;
            EditorApplication.playModeStateChanged += OnPreviewPlayModeChanged;
            EditorSceneManager.sceneSaving += OnPreviewSceneSaving;
            PrefabStage.prefabSaving += OnPreviewPrefabSaving;
            Repaint();
        }

        /// <summary>Rebuilds the playing motion from the current settings and keeps playing.</summary>
        private void RefreshPreview()
        {
            if (!s_Animating || s_PreviewTargets.Exists(t => t.Transform == null))
            {
                return;
            }

            if (s_PreviewPaused)
            {
                // The objects have their own pose now, whatever the Animation window made of it.
                s_PreviewTargets.ForEach(t => t.AdoptPose());
            }
            else if (WasMovedByOthers())
            {
                return;
            }

            // The motion starts from the object's own pose, not from the one the preview gave it.
            // This also puts back properties that the new motion does not drive.
            PutTargetsBack();
            var frameRate = GetMotionFrameRate();
            s_PreviewLength = 0f;
            for (var i = 0; i < s_PreviewTargets.Count; i++)
            {
                s_PreviewTargets[i].Curves = BuildMotion(s_PreviewTargets[i].Transform, i, frameRate);
                s_PreviewLength = Mathf.Max(s_PreviewLength, s_PreviewTargets[i].Curves.Duration);
            }

            s_PreviewPause = motion == MotionKind.Sway ? 0f : PreviewPause;
            if (!s_PreviewPaused)
            {
                ApplyPreview();
            }
        }

        private void OnEditorUpdate()
        {
            if (s_PreviewTargets.Exists(t => t.Transform == null) || (!s_PreviewPaused && WasMovedByOthers()))
            {
                StopPreview();
                Repaint();
                return;
            }

            if (s_PreviewPaused != IsUserInAnimationWindow())
            {
                TogglePreviewPause();
            }

            if (s_PreviewPaused)
            {
                return;
            }

            var now = EditorApplication.timeSinceStartup;
            s_Elapsed += Mathf.Min((float)(now - s_LastEditorTime), 0.12f);
            s_LastEditorTime = now;
            s_Elapsed = Mathf.Repeat(s_Elapsed, s_PreviewLength + s_PreviewPause);

            ApplyPreview();
            SceneView.RepaintAll();
        }

        /// <summary>
        /// The Animation window takes the pose it finds as the object's original one and later puts it back,
        /// so it must never find a pose of the preview. The mouse is over the window before it can be clicked.
        /// </summary>
        private static bool IsUserInAnimationWindow()
        {
            return mouseOverWindow is AnimationWindow || focusedWindow is AnimationWindow;
        }

        private void TogglePreviewPause()
        {
            if (s_PreviewPaused)
            {
                RefreshPreview();
                s_PreviewPaused = false;
                s_LastEditorTime = EditorApplication.timeSinceStartup;
            }
            else
            {
                PutTargetsBack();
                s_PreviewPaused = true;
                SceneView.RepaintAll();
            }

            Repaint();
        }

        private static void ApplyPreview()
        {
            s_PreviewTargets.ForEach(t => t.Apply(s_Elapsed));
        }

        private static void PutTargetsBack()
        {
            s_PreviewTargets.ForEach(t => t.PutBack());
        }

        /// <summary>The user moved an object, or the Animation window posed it for another frame.</summary>
        private static bool WasMovedByOthers()
        {
            return s_PreviewTargets.Exists(t => t.WasMovedByOthers);
        }

        private void StopPreview()
        {
            EditorApplication.update -= OnEditorUpdate;
            EditorApplication.playModeStateChanged -= OnPreviewPlayModeChanged;
            EditorSceneManager.sceneSaving -= OnPreviewSceneSaving;
            PrefabStage.prefabSaving -= OnPreviewPrefabSaving;
            if (!s_Animating)
            {
                return;
            }

            if (!s_PreviewPaused)
            {
                s_PreviewTargets.ForEach(t => t.PutBackUnlessChanged());
            }

            s_Animating = false;
            s_PreviewPaused = false;
            s_PreviewTargets.Clear();
            SceneView.RepaintAll();
        }

        private void OnPreviewPlayModeChanged(PlayModeStateChange change)
        {
            StopPreview();
        }

        private static void OnPreviewSceneSaving(Scene scene, string path)
        {
            PutBackForSaving();
        }

        private static void OnPreviewPrefabSaving(GameObject prefabRoot)
        {
            PutBackForSaving();
        }

        /// <summary>The next editor update poses the object again, so the preview goes on after the save.</summary>
        private static void PutBackForSaving()
        {
            if (s_Animating && !s_PreviewPaused && !WasMovedByOthers())
            {
                PutTargetsBack();
            }
        }
    }
}
#endif
