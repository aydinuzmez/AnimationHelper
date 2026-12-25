#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>Animation tab: ready-made motions that are previewed here and pasted in the Animation window.</summary>
    public sealed partial class AnimationHelperEditorWindow
    {
        /// <summary>The number is stored in the preferences, so new motions go to the end.</summary>
        private enum MotionKind
        {
            Jump,
            PopIn,
            PopOut,
            Tap,
            Sway,
            Drop,
            Shake,
            Breathe,
            Float,
            Spin
        }

        /// <summary>X, Y and Z curves of each property the motion drives; null for a property it does not touch.</summary>
        private sealed class MotionCurves
        {
            public AnimationCurve[] Position;
            public AnimationCurve[] Rotation;
            public AnimationCurve[] Scale;

            public float Duration
            {
                get { return (Position ?? Rotation ?? Scale)[1].keys[^1].time; }
            }
        }

        private struct MotionKey
        {
            public int Frame;
            public float Value;
            public float SlopeIn;
            public float SlopeOut;
        }

        private const int MotionCount = 10;
        private static readonly string[] MotionNames =
        {
            "Jump", "Pop In", "Pop Out", "Tap", "Sway", "Drop", "Shake", "Breathe", "Float", "Spin"
        };

        /// <summary>The menu, top to bottom. A new motion needs a place here to be selectable.</summary>
        private static readonly (string Name, MotionKind[] Motions)[] MotionGroups =
        {
            ("Appear", new[] { MotionKind.PopIn, MotionKind.PopOut, MotionKind.Drop }),
            ("Action", new[] { MotionKind.Jump, MotionKind.Tap, MotionKind.Shake }),
            ("Loop", new[] { MotionKind.Sway, MotionKind.Breathe, MotionKind.Float, MotionKind.Spin })
        };

        private static readonly string[] Axes = { "x", "y", "z" };

        private static readonly string[] EulerProperties =
        {
            "localEulerAnglesRaw", "localEulerAnglesBaked", "localEulerAngles"
        };

        private const string PositionProperty = "m_LocalPosition";
        private const string UiPositionProperty = "m_AnchoredPosition";
        private const string ScaleProperty = "m_LocalScale";

        private const string PrefsMotion = "AnimationHelper.Prefs.Motion";
        private const string PrefsPopInDuration = "AnimationHelper.Prefs.PopInDuration";
        private const string PrefsPopInOvershoot = "AnimationHelper.Prefs.PopInOvershoot";
        private const string PrefsPopOutDuration = "AnimationHelper.Prefs.PopOutDuration";
        private const string PrefsPopOutSwell = "AnimationHelper.Prefs.PopOutSwell";
        private const string PrefsTapDuration = "AnimationHelper.Prefs.TapDuration";
        private const string PrefsTapSquash = "AnimationHelper.Prefs.TapSquash";
        private const string PrefsSwayDuration = "AnimationHelper.Prefs.SwayDuration";
        private const string PrefsSwayAngle = "AnimationHelper.Prefs.SwayAngle";
        private const string PrefsMotionDelay = "AnimationHelper.Prefs.MotionDelay.";
        private const string PrefsMotionPause = "AnimationHelper.Prefs.MotionPause.";

        private const float DefaultPopInDuration = 0.35f;
        private const float DefaultPopInOvershoot = 0.15f;
        private const float DefaultPopOutDuration = 0.3f;
        private const float DefaultPopOutSwell = 0.12f;
        private const float DefaultTapDuration = 0.35f;
        private const float DefaultTapSquash = 0.15f;
        private const float DefaultSwayDuration = 2f;
        private const float DefaultSwayAngle = 5f;
        private const int DefaultLoops = 1;
        private const float DefaultPause = 0.5f;

        /// <summary>By <see cref="MotionKind"/>.</summary>
        private static readonly float[] DefaultDelays = { 0.1f, 0.08f, 0.05f, 0.1f, 0.15f, 0.1f, 0.05f, 0.2f, 0.2f, 0f };

        [SerializeField] private MotionKind motion;
        [SerializeField] private float popInDuration;
        [SerializeField] private float popInOvershoot;
        [SerializeField] private float popOutDuration;
        [SerializeField] private float popOutSwell;
        [SerializeField] private float tapDuration;
        [SerializeField] private float tapSquash;
        [SerializeField] private float swayDuration;
        [SerializeField] private float swayAngle;

        // By MotionKind.
        [SerializeField] private int[] motionLoops = new int[MotionCount];
        [SerializeField] private float[] motionPauses = new float[MotionCount];
        [SerializeField] private float[] motionDelays = new float[MotionCount];

        /// <summary>Raised on every settings change, so copied keys are rebuilt.</summary>
        private int motionSettingsVersion;

        private string MotionName => MotionNames[(int)motion];

        /// <summary>An object appears or disappears once; the other motions can repeat.</summary>
        private bool CanLoop => motion != MotionKind.PopIn && motion != MotionKind.PopOut && motion != MotionKind.Drop;

        /// <summary>Ends where it starts without a rest, so its delay shifts the phase instead of adding a wait.</summary>
        private bool IsContinuous =>
            motion == MotionKind.Sway || motion == MotionKind.Breathe || motion == MotionKind.Float || motion == MotionKind.Spin;

        private bool DrivesScale =>
            motion != MotionKind.Sway && motion != MotionKind.Shake && motion != MotionKind.Float && motion != MotionKind.Spin;

        private int Loops => CanLoop ? motionLoops[(int)motion] : 1;

        /// <summary>A window kept open, or an undo, can bring back lists from before a motion was added.</summary>
        private void EnsureMotionLists()
        {
            var known = Mathf.Min(motionLoops.Length, Mathf.Min(motionPauses.Length, motionDelays.Length));
            if (known >= MotionCount)
            {
                return;
            }

            System.Array.Resize(ref motionLoops, MotionCount);
            System.Array.Resize(ref motionPauses, MotionCount);
            System.Array.Resize(ref motionDelays, MotionCount);
            for (var i = known; i < MotionCount; i++)
            {
                motionLoops[i] = DefaultLoops;
                motionPauses[i] = DefaultPause;
                motionDelays[i] = DefaultDelays[i];
            }
        }

        private void LoadMotionPrefs()
        {
            EnsureMotionLists();
            LoadExtraMotionPrefs();
            motion = (MotionKind)Mathf.Clamp(EditorPrefs.GetInt(PrefsMotion, 0), 0, MotionNames.Length - 1);
            popInDuration = EditorPrefs.GetFloat(PrefsPopInDuration, DefaultPopInDuration);
            popInOvershoot = EditorPrefs.GetFloat(PrefsPopInOvershoot, DefaultPopInOvershoot);
            popOutDuration = EditorPrefs.GetFloat(PrefsPopOutDuration, DefaultPopOutDuration);
            popOutSwell = EditorPrefs.GetFloat(PrefsPopOutSwell, DefaultPopOutSwell);
            tapDuration = EditorPrefs.GetFloat(PrefsTapDuration, DefaultTapDuration);
            tapSquash = EditorPrefs.GetFloat(PrefsTapSquash, DefaultTapSquash);
            swayDuration = EditorPrefs.GetFloat(PrefsSwayDuration, DefaultSwayDuration);
            swayAngle = EditorPrefs.GetFloat(PrefsSwayAngle, DefaultSwayAngle);
            for (var i = 0; i < MotionCount; i++)
            {
                // Not remembered: several loops are a one-time choice, and a forgotten one pastes far more keys than expected.
                motionLoops[i] = DefaultLoops;
                motionPauses[i] = EditorPrefs.GetFloat(PrefsMotionPause + i, DefaultPause);
                motionDelays[i] = EditorPrefs.GetFloat(PrefsMotionDelay + i, DefaultDelays[i]);
            }
        }

        private void SaveMotionPrefs()
        {
            motionSettingsVersion++;
            RefreshPreview();
            EditorPrefs.SetInt(PrefsMotion, (int)motion);
            EditorPrefs.SetFloat(PrefsHeight, jumpHeight);
            EditorPrefs.SetFloat(PrefsUiJumpHeight, uiJumpHeight);
            EditorPrefs.SetFloat(PrefsDuration, duration);
            EditorPrefs.SetFloat(PrefsSquash, squashAmount);
            EditorPrefs.SetFloat(PrefsStretch, stretchAmount);
            EditorPrefs.SetInt(PrefsBounceCount, bounceCount);
            EditorPrefs.SetFloat(PrefsBounceStrength, bounceStrength);
            EditorPrefs.SetFloat(PrefsPopInDuration, popInDuration);
            EditorPrefs.SetFloat(PrefsPopInOvershoot, popInOvershoot);
            EditorPrefs.SetFloat(PrefsPopOutDuration, popOutDuration);
            EditorPrefs.SetFloat(PrefsPopOutSwell, popOutSwell);
            EditorPrefs.SetFloat(PrefsTapDuration, tapDuration);
            EditorPrefs.SetFloat(PrefsTapSquash, tapSquash);
            EditorPrefs.SetFloat(PrefsSwayDuration, swayDuration);
            EditorPrefs.SetFloat(PrefsSwayAngle, swayAngle);
            SaveExtraMotionPrefs();
            for (var i = 0; i < MotionCount; i++)
            {
                EditorPrefs.SetFloat(PrefsMotionPause + i, motionPauses[i]);
                EditorPrefs.SetFloat(PrefsMotionDelay + i, motionDelays[i]);
            }
        }

        /// <summary>Resets the shown motion only.</summary>
        private void ResetMotion()
        {
            Undo.RecordObject(this, $"Reset {MotionName} settings");
            switch (motion)
            {
                case MotionKind.Jump:
                    ResetJumpToDefaults();
                    break;
                case MotionKind.PopIn:
                    popInDuration = DefaultPopInDuration;
                    popInOvershoot = DefaultPopInOvershoot;
                    break;
                case MotionKind.PopOut:
                    popOutDuration = DefaultPopOutDuration;
                    popOutSwell = DefaultPopOutSwell;
                    break;
                case MotionKind.Tap:
                    tapDuration = DefaultTapDuration;
                    tapSquash = DefaultTapSquash;
                    break;
                case MotionKind.Sway:
                    swayDuration = DefaultSwayDuration;
                    swayAngle = DefaultSwayAngle;
                    break;
                default:
                    ResetExtraMotion();
                    break;
            }

            motionLoops[(int)motion] = DefaultLoops;
            motionPauses[(int)motion] = DefaultPause;
            motionDelays[(int)motion] = DefaultDelays[(int)motion];
            SaveMotionPrefs();
            Repaint();
        }

        /// <summary>An undo or redo changed the settings behind the window's back.</summary>
        private void OnMotionUndoRedo()
        {
            EnsureMotionLists();
            // A focused number field would keep showing the value from before the undo.
            EditorGUIUtility.editingTextField = false;
            SaveMotionPrefs();
            Repaint();
        }

        private void DrawRepeatSettings()
        {
            var index = (int)motion;
            EditorGUILayout.Space(GroupSpacing);
            if (CanLoop)
            {
                motionLoops[index] = EditorGUILayout.IntSlider(
                    new GUIContent("Loops", "How many loops are pasted one after another. 1 = a single loop."),
                    motionLoops[index],
                    1,
                    10);
                if (!IsContinuous)
                {
                    using (new EditorGUI.DisabledScope(motionLoops[index] == 1))
                    {
                        motionPauses[index] = EditorGUILayout.Slider(
                            new GUIContent("Pause (s)", "How long the object rests between two loops."),
                            motionPauses[index],
                            0f,
                            3f);
                    }
                }
            }

            motionDelays[index] = EditorGUILayout.Slider(
                new GUIContent(
                    "Delay (s)",
                    "With several objects selected, each one starts this much after the one to its left. 0 = all together."),
                motionDelays[index],
                0f,
                2f);
        }

        /// <summary>One row however many motions there are: a grouped menu, and arrows to step through it.</summary>
        private void DrawMotionSelector()
        {
            const float arrowWidth = 24f;
            const float gap = 2f;
            var row = EditorGUILayout.GetControlRect();
            var content = EditorGUI.PrefixLabel(row, new GUIContent("Motion"));
            var next = new Rect(content.xMax - arrowWidth, content.y, arrowWidth, content.height);
            var previous = new Rect(next.x - gap - arrowWidth, content.y, arrowWidth, content.height);
            var menu = new Rect(content.x, content.y, previous.x - gap - content.x, content.height);

            if (EditorGUI.DropdownButton(menu, new GUIContent(MotionName), FocusType.Keyboard))
            {
                BuildMotionMenu().DropDown(menu);
            }

            var step = 0;
            if (GUI.Button(previous, new GUIContent(EditorGUIUtility.IconContent("tab_prev").image, "Previous motion")))
            {
                step = -1;
            }

            if (GUI.Button(next, new GUIContent(EditorGUIUtility.IconContent("tab_next").image, "Next motion")))
            {
                step = 1;
            }

            if (step != 0)
            {
                StepMotion(step);
                // Another motion has other settings, so they are drawn from the next event on.
                GUIUtility.ExitGUI();
            }
        }

        private GenericMenu BuildMotionMenu()
        {
            var menu = new GenericMenu();
            foreach (var group in MotionGroups)
            {
                if (menu.GetItemCount() > 0)
                {
                    menu.AddSeparator(string.Empty);
                }

                menu.AddDisabledItem(new GUIContent(group.Name));
                foreach (var kind in group.Motions)
                {
                    menu.AddItem(new GUIContent(MotionNames[(int)kind]), kind == motion, () => SetMotion(kind));
                }
            }

            return menu;
        }

        /// <summary>Goes through the motions in the order of the menu, and around at its ends.</summary>
        private void StepMotion(int step)
        {
            var order = new List<MotionKind>();
            foreach (var group in MotionGroups)
            {
                order.AddRange(group.Motions);
            }

            SetMotion(order[(order.IndexOf(motion) + step + order.Count) % order.Count]);
        }

        private void SetMotion(MotionKind kind)
        {
            if (kind == motion)
            {
                return;
            }

            Undo.RecordObject(this, "Change motion");
            motion = kind;
            // A focused number field would show its old value in a field of the new motion.
            GUI.FocusControl(null);
            EditorGUIUtility.editingTextField = false;
            SaveMotionPrefs();
            Repaint();
        }

        private void DrawAnimationTab()
        {
            if (Event.current.type != EventType.Layout && Event.current.type != EventType.Repaint)
            {
                // Undo compares the settings at the end of the event, so nothing is stored when none changed.
                Undo.RecordObject(this, $"Change {MotionName} settings");
            }

            DrawMotionSelector();

            EditorGUILayout.Space(GroupSpacing);

            switch (motion)
            {
                case MotionKind.Jump:
                    DrawJumpSettings();
                    break;
                case MotionKind.PopIn:
                    popInDuration = EditorGUILayout.Slider("Duration (s)", popInDuration, 0.1f, 1.5f);
                    popInOvershoot = EditorGUILayout.Slider(
                        new GUIContent("Overshoot", "How far it grows past its size before settling. 0 = none."),
                        popInOvershoot,
                        0f,
                        0.5f);
                    break;
                case MotionKind.PopOut:
                    popOutDuration = EditorGUILayout.Slider("Duration (s)", popOutDuration, 0.1f, 1.5f);
                    popOutSwell = EditorGUILayout.Slider(
                        new GUIContent("Swell", "How far it grows before it shrinks away. 0 = none."),
                        popOutSwell,
                        0f,
                        0.5f);
                    break;
                case MotionKind.Tap:
                    tapDuration = EditorGUILayout.Slider("Duration (s)", tapDuration, 0.1f, 1.5f);
                    tapSquash = EditorGUILayout.Slider(
                        new GUIContent("Squash", "How flat it gets when pressed. Squashes toward the object's pivot."),
                        tapSquash,
                        0.02f,
                        0.5f);
                    break;
                case MotionKind.Sway:
                    swayDuration = EditorGUILayout.Slider(
                        new GUIContent("Loop time (s)", "One loop: a full swing, right and left. It ends where it starts."),
                        swayDuration,
                        0.4f,
                        8f);
                    swayAngle = EditorGUILayout.Slider(
                        new GUIContent("Angle", "Degrees to each side, around the object's pivot."),
                        swayAngle,
                        0.5f,
                        45f);
                    break;
                default:
                    DrawExtraMotionSettings();
                    break;
            }

            DrawRepeatSettings();

            EditorGUILayout.Space(SpacingTight);
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (DrawQuietButton(new GUIContent("Reset", $"Puts the {MotionName} settings back to their defaults.")))
                {
                    ResetMotion();
                }
            }
        }

        private void DrawAnimationFooter()
        {
            DrawAnimationStatus();
            using (new EditorGUILayout.HorizontalScope())
            {
                using (new EditorGUI.DisabledScope(!s_Animating && Selection.activeTransform == null))
                {
                    const float width = 100f;
                    var clicked = s_Animating
                        ? DrawRunningButton(new GUIContent("Stop", "Puts the objects back as they were."), width)
                        : DrawFooterButton(new GUIContent("Preview", "Loops until stopped. Settings can be changed while it plays."), width);
                    if (clicked)
                    {
                        // Starting and stopping move objects, so they must not happen during this GUI event.
                        EditorApplication.delayCall += TogglePreview;
                    }
                }

                using (new EditorGUI.DisabledScope(Selection.activeTransform == null))
                {
                    if (DrawMainButton(new GUIContent("Copy", "Stops the preview. Then press Ctrl/Cmd+V in the Animation window.")))
                    {
                        EditorApplication.delayCall += CopyMotion;
                    }
                }
            }
        }

        private void DrawAnimationStatus()
        {
            if (s_Animating)
            {
                DrawStatus(
                    MessageType.None,
                    s_PreviewPaused
                        ? "Preview waits while you use the Animation window"
                        : $"Previewing {Count(s_PreviewTargets.Count, "object")}");
                return;
            }

            var targets = GetMotionTargets(out var leftOut);
            if (targets.Count == 0)
            {
                DrawStatus(MessageType.Warning, "Select an object in the scene");
                return;
            }

            if (!string.IsNullOrEmpty(motionMessage))
            {
                DrawStatus(motionMessageType, motionMessage, motionDetails);
                return;
            }

            var text = targets.Count == 1 ? targets[0].name : $"{targets.Count} objects, from left to right";
            DrawStatus(MessageType.None, leftOut > 0 ? $"{text} ({leftOut} left out: other root)" : text);
        }

        private static Vector3 Evaluate(AnimationCurve[] axisCurves, float time)
        {
            return new Vector3(axisCurves[0].Evaluate(time), axisCurves[1].Evaluate(time), axisCurves[2].Evaluate(time));
        }

        /// <summary>
        /// Puts the shown motion on the Animation window's clipboard. The clip is only changed when the user pastes there.
        /// Until other keys are copied, the motion follows the selection, so it can be pasted on one object after another.
        /// </summary>
        private void CopyMotion()
        {
            EditorApplication.update -= FollowSelectionWithCopiedMotion;
            // Copying ends the trying out; it also puts the objects back before their pose is read.
            StopPreview();
            var targets = GetMotionTargets(out var leftOut);
            if (targets.Count > 0 && PutMotionOnClipboard(targets, leftOut, true))
            {
                copiedMotionState = new MotionCopyState(targets, motionSettingsVersion);
                EditorApplication.update += FollowSelectionWithCopiedMotion;
            }
        }

        /// <summary>
        /// The selected objects under the active object's animation root, from left to right.
        /// A child of another selected object is not listed: it already moves with its parent.
        /// </summary>
        private static List<Transform> GetMotionTargets(out int leftOut)
        {
            leftOut = 0;
            var active = Selection.activeTransform;
            if (active == null)
            {
                return new List<Transform>();
            }

            var root = FindNearestAnimationRoot(active);
            var selected = Selection.transforms;
            var targets = selected
                .Where(t => FindNearestAnimationRoot(t) == root)
                .OrderBy(t => root != null ? root.InverseTransformPoint(t.position).x : t.position.x)
                .ThenBy(t => t.GetSiblingIndex())
                .ToList();
            leftOut = selected.Length - targets.Count;
            return targets;
        }

        /// <summary>
        /// Key values depend on the object, its pose at the current frame, the open clip and the sliders,
        /// so the copied keys are rebuilt when any of these changes.
        /// </summary>
        private void FollowSelectionWithCopiedMotion()
        {
            if (!AnimationWindowKeyClipboard.HoldsOurKeys)
            {
                EditorApplication.update -= FollowSelectionWithCopiedMotion;
                SetMotionMessage(MessageType.None, string.Empty, string.Empty);
                return;
            }

            var window = AnimationWindowKeyClipboard.FindOpenWindow();
            if (window != null && window.playing)
            {
                return;
            }

            using (RestPoseScope.Enter())
            {
                var targets = GetMotionTargets(out var leftOut);
                if (targets.Count == 0)
                {
                    return;
                }

                var state = new MotionCopyState(targets, motionSettingsVersion);
                if (state.Equals(copiedMotionState))
                {
                    return;
                }

                if (motion == MotionKind.Drop && state.IsRaisedFrom(copiedMotionState, DropHeightOf))
                {
                    // Up in the air by the Drop just pasted. New keys would start from there and drop it from twice the height.
                    return;
                }

                var onlyPoseChanged = state.HasSameTargetsAndSettings(copiedMotionState);
                copiedMotionState = state;
                if (onlyPoseChanged && DrivesScale && targets.Exists(HasNoSize))
                {
                    // Hidden at this frame, for example by the Pop In just pasted. The keys made before are still right.
                    return;
                }

                if (!PutMotionOnClipboard(targets, leftOut, false))
                {
                    // Otherwise a paste would still go to the objects selected before.
                    AnimationWindowKeyClipboard.ClearOurKeys();
                }
            }
        }

        /// <summary>Everything the copied keys depend on.</summary>
        private sealed class MotionCopyState
        {
            private readonly List<Transform> targets;
            private readonly List<(Pose3 Local, Vector3 World)> poses;
            private readonly AnimationClip clip;
            private readonly float time;
            private readonly int settings;

            public MotionCopyState(List<Transform> targets, int settings)
            {
                var window = AnimationWindowKeyClipboard.FindOpenWindow();
                this.targets = targets;
                this.settings = settings;
                poses = targets.ConvertAll(t => (Pose3.Of(t), t.position));
                clip = window != null ? window.animationClip : null;
                time = window != null ? window.time : 0f;
            }

            public bool HasSameTargetsAndSettings(MotionCopyState other)
            {
                return other != null && settings == other.settings && targets.SequenceEqual(other.targets);
            }

            public bool IsRaisedFrom(MotionCopyState other, System.Func<Transform, float> heightOf)
            {
                if (!HasSameTargetsAndSettings(other) || !ReferenceEquals(clip, other.clip))
                {
                    return false;
                }

                for (var i = 0; i < targets.Count; i++)
                {
                    var height = heightOf(targets[i]);
                    var offset = poses[i].Local.Position - other.poses[i].Local.Position;
                    if ((offset - (Vector3.up * height)).magnitude > 0.001f * height)
                    {
                        return false;
                    }
                }

                return true;
            }

            public bool Equals(MotionCopyState other)
            {
                return HasSameTargetsAndSettings(other)
                    && ReferenceEquals(clip, other.clip)
                    && time.Equals(other.time)
                    && poses.SequenceEqual(other.poses);
            }
        }

        private bool PutMotionOnClipboard(List<Transform> targets, int leftOut, bool deselectRows)
        {
            var root = FindNearestAnimationRoot(targets[0]);
            if (root == null)
            {
                SetMotionMessage(
                    MessageType.Warning,
                    "No Animation or Animator on this object",
                    $"\"{targets[0].name}\" has no Animation or Animator on it or above it, so there is no clip to paste into.");
                return false;
            }

            foreach (var target in targets)
            {
                if (DrivesScale && HasNoSize(target))
                {
                    SetMotionMessage(
                        MessageType.Warning,
                        $"{target.name} has scale 0 at this frame",
                        $"\"{target.name}\" has scale 0 at this frame, so its normal size is unknown. " +
                        "Turn off Preview in the Animation window, or go to a frame where the object is visible.");
                    return false;
                }
            }

            var window = AnimationWindowKeyClipboard.FindOpenWindow();
            var openClip = window != null ? window.animationClip : null;
            var frameRate = GetMotionFrameRate();

            var curves = new List<(EditorCurveBinding Binding, AnimationCurve Curve)>();
            void Add(Transform target, string path, string property, AnimationCurve[] axisCurves)
            {
                if (axisCurves == null)
                {
                    return;
                }

                var type = GetBindingType(openClip, target, path, property);
                // The anchored position has no Z.
                var axisCount = property == UiPositionProperty ? 2 : 3;
                for (var i = 0; i < axisCount; i++)
                {
                    // An axis that does not move is still needed in a clip without it, or Unity plays it as 0.
                    // A clip that already animates it must not get flat keys in the middle of that motion.
                    if (!IsFlat(axisCurves[i]) || FindCurve(openClip, type, path, property, Axes[i]) == null)
                    {
                        curves.Add((EditorCurveBinding.FloatCurve(path, type, $"{property}.{Axes[i]}"), axisCurves[i]));
                    }
                }
            }

            var rotationProperty = openClip != null && !openClip.legacy ? "localEulerAnglesRaw" : "localEulerAnglesBaked";
            var length = 0f;
            for (var i = 0; i < targets.Count; i++)
            {
                var path = AnimationUtility.CalculateTransformPath(targets[i], root);
                var motionCurves = BuildMotion(targets[i], i, frameRate);
                Add(targets[i], path, targets[i] is RectTransform ? UiPositionProperty : PositionProperty, motionCurves.Position);
                Add(targets[i], path, rotationProperty, motionCurves.Rotation);
                Add(targets[i], path, ScaleProperty, motionCurves.Scale);
                length = Mathf.Max(length, motionCurves.Duration);
            }

            if (!AnimationWindowKeyClipboard.TryCopy(curves, frameRate, deselectRows, out var error))
            {
                SetMotionMessage(MessageType.Error, "Copying does not work in this Unity version", $"Copying to the Animation window is not supported in this Unity version. {error}");
                return false;
            }

            var message = $"The copied {MotionName} will go to {DescribeTargets(targets)}. " + (openClip != null
                ? $"In the Animation window (\"{openClip.name}\"), click the start frame on the ruler and press Ctrl/Cmd+V."
                : "Open the Animation window on its clip, click the start frame on the ruler and press Ctrl/Cmd+V.");
            message += "\nSelect other objects to paste it there instead.";

            if (IsContinuous)
            {
                message += $"\n{Loops} loop(s). It loops cleanly in a clip that ends {Mathf.RoundToInt(length * frameRate)} frames after the start frame.";
            }

            if (leftOut > 0)
            {
                message += $"\n{leftOut} selected object(s) belong to another Animation or Animator and were left out.";
            }

            var start = window != null ? window.time : 0f;
            var existing = openClip != null ? CountKeysBetween(openClip, curves, start, start + length) : 0;
            if (existing > 0)
            {
                message += $"\nAt the current frame the motion lands on {existing} existing key(s). They stay and mix with it.";
            }

            var summary = existing > 0
                ? $"Copied. Will mix with {Count(existing, "old key")} at this frame"
                : targets.Count == 1
                    ? "Copied. Paste in the Animation window"
                    : $"Copied for {targets.Count} objects. Paste in the Animation window";
            SetMotionMessage(existing > 0 ? MessageType.Warning : MessageType.None, summary, message);
            return true;
        }

        private static bool HasNoSize(Transform target)
        {
            return Mathf.Approximately(target.localScale.x * target.localScale.y, 0f);
        }

        private static string DescribeTargets(List<Transform> targets)
        {
            const int maxNames = 5;
            var names = string.Join(", ", targets.Take(maxNames).Select(t => $"\"{t.name}\""));
            return targets.Count == 1
                ? names
                : $"{targets.Count} objects: {names}{(targets.Count > maxNames ? "…" : string.Empty)}";
        }

        private void SetMotionMessage(MessageType type, string message, string details)
        {
            motionDetails = details;
            motionMessageType = type;
            motionMessage = message;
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

        private static float GetMotionFrameRate()
        {
            var window = AnimationWindowKeyClipboard.FindOpenWindow();
            return window != null && window.animationClip != null ? window.animationClip.frameRate : DefaultFrameRate;
        }

        private static bool IsFlat(AnimationCurve curve)
        {
            var keys = curve.keys;
            return System.Array.TrueForAll(keys, k => k.value == keys[0].value && k.inTangent == 0f && k.outTangent == 0f);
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
                var dot = binding.propertyName.LastIndexOf('.');
                var existing = FindCurve(clip, binding.type, binding.path, binding.propertyName[..dot], binding.propertyName[(dot + 1)..]);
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

        /// <param name="order">Place of the object among the selected ones, from the left; it decides the delay.</param>
        private MotionCurves BuildMotion(Transform target, int order, float frameRate)
        {
            var delay = Mathf.RoundToInt(order * motionDelays[(int)motion] * frameRate);
            MotionCurves once;
            switch (motion)
            {
                case MotionKind.Sway:
                    return BuildSway(target, delay, frameRate);
                case MotionKind.Breathe:
                    return BuildBreathe(target.localScale, delay, frameRate);
                case MotionKind.Float:
                    return BuildFloat(target, delay, frameRate);
                case MotionKind.Spin:
                    return BuildSpin(target, delay, frameRate);
                case MotionKind.Drop:
                    once = BuildDrop(target, frameRate);
                    break;
                case MotionKind.Shake:
                    once = BuildShake(target, frameRate);
                    break;
                case MotionKind.PopIn:
                    once = BuildPopIn(target.localScale, frameRate);
                    break;
                case MotionKind.PopOut:
                    once = BuildPopOut(target.localScale, frameRate);
                    break;
                case MotionKind.Tap:
                    once = BuildTap(target.localScale, frameRate);
                    break;
                default:
                    once = BuildJump(target, frameRate);
                    break;
            }

            AnimationCurve[] Repeat(AnimationCurve[] axisCurves)
            {
                var pause = Mathf.RoundToInt(motionPauses[(int)motion] * frameRate);
                return axisCurves == null
                    ? null
                    : System.Array.ConvertAll(axisCurves, c => RepeatCurve(c, Loops, pause, delay, frameRate));
            }

            return new MotionCurves
            {
                Position = Repeat(once.Position),
                Rotation = Repeat(once.Rotation),
                Scale = Repeat(once.Scale)
            };
        }

        /// <summary>
        /// Loops with a pause between them. A delayed object holds its first value from the start,
        /// so an object that pops in stays hidden until its turn.
        /// </summary>
        private static AnimationCurve RepeatCurve(AnimationCurve once, int loops, int pause, int delay, float frameRate)
        {
            var source = once.keys;
            var length = Mathf.RoundToInt(source[^1].time * frameRate);
            if (IsFlat(once))
            {
                return FlatCurve(source[0].value, delay + (loops * length) + ((loops - 1) * pause), frameRate);
            }

            var keys = new List<MotionKey>();
            if (delay > 0)
            {
                keys.Add(new MotionKey { Frame = 0, Value = source[0].value });
            }

            for (var loop = 0; loop < loops; loop++)
            {
                var start = delay + (loop * (length + pause));
                foreach (var key in source)
                {
                    var frame = start + Mathf.RoundToInt(key.time * frameRate);
                    if (keys.Count > 0 && keys[^1].Frame == frame)
                    {
                        // Without a pause a loop ends on the key the next one starts with.
                        var shared = keys[^1];
                        shared.SlopeOut = key.outTangent;
                        keys[^1] = shared;
                        continue;
                    }

                    keys.Add(new MotionKey { Frame = frame, Value = key.value, SlopeIn = key.inTangent, SlopeOut = key.outTangent });
                }
            }

            return ToCurve(keys, 1f, frameRate);
        }

        private MotionCurves BuildPopIn(Vector3 scale, float frameRate)
        {
            var last = ToFrames(popInDuration, frameRate);
            var peak = Mathf.RoundToInt(last * 0.55f);
            var settle = Mathf.RoundToInt(last * 0.8f);
            var keys = new List<MotionKey>();
            if (popInOvershoot > 0.001f)
            {
                keys.Add(new MotionKey { Frame = 0, SlopeOut = 3f * (1f + popInOvershoot) * frameRate / peak });
                keys.Add(new MotionKey { Frame = peak, Value = 1f + popInOvershoot });
                keys.Add(new MotionKey { Frame = settle, Value = 1f - (popInOvershoot * 0.3f) });
            }
            else
            {
                keys.Add(new MotionKey { Frame = 0, SlopeOut = 3f * frameRate / last });
            }

            keys.Add(new MotionKey { Frame = last, Value = 1f });
            return ScaleMotion(scale, keys, keys, frameRate);
        }

        private MotionCurves BuildPopOut(Vector3 scale, float frameRate)
        {
            var last = ToFrames(popOutDuration, frameRate);
            var swell = Mathf.RoundToInt(last * 0.35f);
            var keys = new List<MotionKey> { new MotionKey { Frame = 0, Value = 1f } };
            var from = 0;
            var top = 1f;
            if (popOutSwell > 0.001f)
            {
                from = swell;
                top = 1f + popOutSwell;
                keys.Add(new MotionKey { Frame = swell, Value = top });
            }

            keys.Add(new MotionKey { Frame = last, Value = 0f, SlopeIn = -3f * top * frameRate / (last - from) });
            return ScaleMotion(scale, keys, keys, frameRate);
        }

        private MotionCurves BuildTap(Vector3 scale, float frameRate)
        {
            var last = ToFrames(tapDuration, frameRate);
            var press = Mathf.RoundToInt(last * 0.25f);
            var release = Mathf.RoundToInt(last * 0.55f);
            var settle = Mathf.RoundToInt(last * 0.8f);

            List<MotionKey> Keys(float amount)
            {
                return new List<MotionKey>
                {
                    new MotionKey { Frame = 0, Value = 1f, SlopeOut = 3f * amount * frameRate / press },
                    new MotionKey { Frame = press, Value = 1f + amount },
                    new MotionKey { Frame = release, Value = 1f - (amount * 0.5f) },
                    new MotionKey { Frame = settle, Value = 1f + (amount * 0.15f) },
                    new MotionKey { Frame = last, Value = 1f }
                };
            }

            return ScaleMotion(scale, Keys(tapSquash * 0.7f), Keys(-tapSquash), frameRate);
        }

        private MotionCurves BuildSway(Transform target, int delay, float frameRate)
        {
            var rest = GetRestEuler(target, FindNearestAnimationRoot(target));
            var last = ToFrames(swayDuration, frameRate) * Loops;
            return new MotionCurves
            {
                Rotation = new[]
                {
                    FlatCurve(rest.x, last, frameRate),
                    FlatCurve(rest.y, last, frameRate),
                    WaveCurve(rest.z, swayAngle, swayDuration, delay, frameRate)
                }
            };
        }

        /// <summary>
        /// A sine with keys at its peaks and zero crossings. The delay shifts the phase instead of adding a pause,
        /// so every object still loops over the same frames.
        /// </summary>
        private AnimationCurve WaveCurve(float center, float amplitude, float seconds, int delay, float frameRate)
        {
            var swing = ToFrames(seconds, frameRate);
            var last = swing * Loops;
            var shift = Mathf.Repeat(delay / (float)swing, 1f);

            var frames = new SortedSet<int> { 0, last };
            for (var quarter = 0; quarter <= (Loops * 4) + 4; quarter++)
            {
                var frame = Mathf.RoundToInt(((quarter * 0.25f) + shift - 1f) * swing);
                // A key right next to the first or last one adds nothing.
                if (frame > 1 && frame < last - 1)
                {
                    frames.Add(frame);
                }
            }

            var keys = new List<MotionKey>();
            foreach (var frame in frames)
            {
                // The last frame uses the first one's phase, so the loop closes exactly.
                var phase = 2f * Mathf.PI * (((frame % swing) / (float)swing) - shift);
                var slope = amplitude * Mathf.Cos(phase) * 2f * Mathf.PI * frameRate / swing;
                keys.Add(new MotionKey
                {
                    Frame = frame,
                    Value = center + (amplitude * Mathf.Sin(phase)),
                    SlopeIn = slope,
                    SlopeOut = slope
                });
            }

            return ToCurve(keys, 1f, frameRate);
        }

        private static int ToFrames(float seconds, float frameRate)
        {
            // Fewer frames than this leave no room for the keys in between.
            return Mathf.Max(6, Mathf.RoundToInt(seconds * frameRate));
        }

        private static MotionCurves ScaleMotion(Vector3 scale, List<MotionKey> width, List<MotionKey> height, float frameRate)
        {
            return new MotionCurves
            {
                Scale = new[]
                {
                    ToCurve(width, scale.x, frameRate),
                    ToCurve(height, scale.y, frameRate),
                    ToCurve(width, scale.z, frameRate)
                }
            };
        }

        private static AnimationCurve FlatCurve(float value, int lastFrame, float frameRate)
        {
            return new AnimationCurve(
                new Keyframe(0f, value, 0f, 0f),
                new Keyframe(lastFrame / frameRate, value, 0f, 0f));
        }

        private static AnimationCurve ToCurve(List<MotionKey> keys, float multiplier, float frameRate)
        {
            var frames = new Keyframe[keys.Count];
            for (var i = 0; i < keys.Count; i++)
            {
                var key = keys[i];
                frames[i] = new Keyframe(
                    key.Frame / frameRate,
                    key.Value * multiplier,
                    key.SlopeIn * multiplier,
                    key.SlopeOut * multiplier);
            }

            var curve = new AnimationCurve(frames);
            for (var i = 0; i < curve.length; i++)
            {
                // Without broken tangents the Animation window makes both sides of a key equal.
                AnimationUtility.SetKeyBroken(curve, i, !Mathf.Approximately(keys[i].SlopeIn, keys[i].SlopeOut));
                AnimationUtility.SetKeyLeftTangentMode(curve, i, AnimationUtility.TangentMode.Free);
                AnimationUtility.SetKeyRightTangentMode(curve, i, AnimationUtility.TangentMode.Free);
            }

            return curve;
        }

        /// <summary>
        /// The object's current angles, with Z on the same turn as the open clip's curve: 350 and -10 look the same,
        /// but a key of each would spin the object.
        /// </summary>
        private static Vector3 GetRestEuler(Transform target, Transform root)
        {
            var angles = target.localEulerAngles;
            var rest = new Vector3(Mathf.DeltaAngle(0f, angles.x), Mathf.DeltaAngle(0f, angles.y), Mathf.DeltaAngle(0f, angles.z));

            var window = AnimationWindowKeyClipboard.FindOpenWindow();
            if (window == null || window.animationClip == null || root == null)
            {
                return rest;
            }

            var path = AnimationUtility.CalculateTransformPath(target, root);
            var type = GetBindingType(window.animationClip, target, path, EulerProperties[0]);
            var existing = FindCurve(window.animationClip, type, path, EulerProperties[0], "z");
            if (existing != null)
            {
                rest.z += 360f * Mathf.Round((existing.Evaluate(window.time) - rest.z) / 360f);
            }

            return rest;
        }

        /// <summary>
        /// Unity records a UI object's keys as RectTransform. Keys stored as Transform, as this tool did before, are
        /// continued as such, or the clip would hold the same property twice.
        /// </summary>
        private static System.Type GetBindingType(AnimationClip clip, Transform target, string path, string property)
        {
            bool HasCurves(System.Type type)
            {
                return System.Array.Exists(Axes, axis => FindCurve(clip, type, path, property, axis) != null);
            }

            return target is RectTransform && (HasCurves(typeof(RectTransform)) || !HasCurves(typeof(Transform)))
                ? typeof(RectTransform)
                : typeof(Transform);
        }

        /// <summary>Where the object is, as the clip stores it: a UI object's place depends on its anchors.</summary>
        private static Vector3 GetPosition(Transform target)
        {
            return target is RectTransform rect ? rect.anchoredPosition3D : target.localPosition;
        }

        private static void SetPosition(Transform target, Vector3 position)
        {
            if (target is RectTransform rect)
            {
                rect.anchoredPosition3D = position;
            }
            else
            {
                target.localPosition = position;
            }
        }

        /// <summary>One unit is about a pixel there, so distances have their own values. A 3D text has a RectTransform but no Canvas.</summary>
        private static bool IsOnCanvas(Transform target)
        {
            return target is RectTransform && target.GetComponentInParent<Canvas>(true) != null;
        }

        /// <summary>Shows the distance that counts for the selected object.</summary>
        private static void DrawDistance(
            string label,
            string tooltip,
            ref float distance,
            float min,
            float max,
            ref float uiDistance,
            float uiMin,
            float uiMax)
        {
            if (Selection.activeTransform != null && IsOnCanvas(Selection.activeTransform))
            {
                uiDistance = EditorGUILayout.Slider(
                    new GUIContent($"{label} (px)", $"{tooltip} In units of the Canvas. Objects outside a Canvas have their own value."),
                    uiDistance,
                    uiMin,
                    uiMax);
            }
            else
            {
                distance = EditorGUILayout.Slider(
                    new GUIContent(label, $"{tooltip} In local units. UI objects have their own value."),
                    distance,
                    min,
                    max);
            }
        }

        /// <summary>Rotation can be stored under several names; any of them counts as the same property.</summary>
        private static AnimationCurve FindCurve(AnimationClip clip, System.Type type, string path, string property, string axis)
        {
            if (clip == null)
            {
                return null;
            }

            var names = System.Array.IndexOf(EulerProperties, property) >= 0 ? EulerProperties : new[] { property };
            foreach (var name in names)
            {
                var curve = AnimationUtility.GetEditorCurve(
                    clip,
                    EditorCurveBinding.FloatCurve(path, type, $"{name}.{axis}"));
                if (curve != null)
                {
                    return curve;
                }
            }

            return null;
        }
    }
}
#endif
