#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace AnimationHelper
{
    /// <summary>
    /// Looping preview of the shown motion. It moves the real object, so the object's own pose is put back
    /// when the preview stops and whenever something reads or saves it.
    /// </summary>
    public sealed partial class AnimationHelperEditorWindow
    {
        /// <summary>Rest between two loops, so that a short motion can be read. Sway loops without one.</summary>
        private const float PreviewPause = 0.4f;

        private static Transform s_Target;
        private static Pose3 s_StartPose;

        /// <summary>The pose the preview set last; anything else means someone moved the object.</summary>
        private static Pose3 s_AppliedPose;

        private static MotionCurves s_PreviewCurves;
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

        /// <summary>While it is open, the previewed object has its own pose. Does nothing when no preview plays.</summary>
        private readonly struct RestPoseScope : IDisposable
        {
            private readonly Pose3 previewPose;
            private readonly bool active;

            private RestPoseScope(Pose3 previewPose)
            {
                this.previewPose = previewPose;
                active = true;
            }

            public static RestPoseScope Enter()
            {
                if (!s_Animating || s_PreviewPaused || s_Target == null || WasMovedByOthers())
                {
                    return default;
                }

                var scope = new RestPoseScope(Pose3.Of(s_Target));
                SetPose(s_StartPose);
                return scope;
            }

            public void Dispose()
            {
                if (active && s_Animating && s_Target != null)
                {
                    SetPose(previewPose);
                }
            }
        }

        private void TogglePreview(Transform selected)
        {
            if (s_Animating)
            {
                StopPreview();
                Repaint();
                return;
            }

            if (selected == null)
            {
                return;
            }

            s_Target = selected;
            s_StartPose = Pose3.Of(selected);
            s_AppliedPose = s_StartPose;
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
            if (!s_Animating || s_Target == null)
            {
                return;
            }

            if (s_PreviewPaused)
            {
                // The object has its own pose now, whatever the Animation window made of it.
                s_StartPose = Pose3.Of(s_Target);
                s_AppliedPose = s_StartPose;
            }
            else if (WasMovedByOthers())
            {
                return;
            }

            // The motion starts from the object's own pose, not from the one the preview gave it.
            // This also puts back properties that the new motion does not drive.
            SetPose(s_StartPose);
            s_PreviewCurves = BuildMotion(s_Target, GetMotionFrameRate());
            s_PreviewPause = motion == MotionKind.Sway ? 0f : PreviewPause;
            if (!s_PreviewPaused)
            {
                ApplyPreview();
            }
        }

        private void OnEditorUpdate()
        {
            if (s_Target == null || (!s_PreviewPaused && WasMovedByOthers()))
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
            s_Elapsed = Mathf.Repeat(s_Elapsed, s_PreviewCurves.Duration + s_PreviewPause);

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
                SetPose(s_StartPose);
                s_PreviewPaused = true;
                SceneView.RepaintAll();
            }

            Repaint();
        }

        private static void ApplyPreview()
        {
            var time = Mathf.Min(s_Elapsed, s_PreviewCurves.Duration);
            if (s_PreviewCurves.Position != null)
            {
                s_Target.localPosition = Evaluate(s_PreviewCurves.Position, time);
            }

            if (s_PreviewCurves.Rotation != null)
            {
                s_Target.localRotation = Quaternion.Euler(Evaluate(s_PreviewCurves.Rotation, time));
            }

            if (s_PreviewCurves.Scale != null)
            {
                s_Target.localScale = Evaluate(s_PreviewCurves.Scale, time);
            }

            s_AppliedPose = Pose3.Of(s_Target);
        }

        private static void SetPose(Pose3 pose)
        {
            s_Target.localPosition = pose.Position;
            s_Target.localRotation = pose.Rotation;
            s_Target.localScale = pose.Scale;
            s_AppliedPose = Pose3.Of(s_Target);
        }

        /// <summary>The user moved the object, or the Animation window posed it for another frame.</summary>
        private static bool WasMovedByOthers()
        {
            return !s_Target.localPosition.Equals(s_AppliedPose.Position)
                || !s_Target.localRotation.Equals(s_AppliedPose.Rotation)
                || !s_Target.localScale.Equals(s_AppliedPose.Scale);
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

            if (s_Target != null && !s_PreviewPaused)
            {
                // A property someone else changed during the preview keeps that change.
                if (s_Target.localPosition.Equals(s_AppliedPose.Position))
                {
                    s_Target.localPosition = s_StartPose.Position;
                }

                if (s_Target.localRotation.Equals(s_AppliedPose.Rotation))
                {
                    s_Target.localRotation = s_StartPose.Rotation;
                }

                if (s_Target.localScale.Equals(s_AppliedPose.Scale))
                {
                    s_Target.localScale = s_StartPose.Scale;
                }
            }

            s_Animating = false;
            s_PreviewPaused = false;
            s_Target = null;
            s_PreviewCurves = null;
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
            if (s_Animating && !s_PreviewPaused && s_Target != null && !WasMovedByOthers())
            {
                SetPose(s_StartPose);
            }
        }
    }
}
#endif
