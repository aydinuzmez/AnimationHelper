#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// The gear button beside the tabs: which tabs are shown, and a reset of everything the window remembers.
    /// </summary>
    public sealed partial class AnimationHelperEditorWindow
    {
        /// <summary>Bit mask by tab index. Hidden rather than shown tabs are stored, so a tab added later is visible.</summary>
        private const string PrefsHiddenTabs = "AnimationHelper.Prefs.HiddenTabs";

        private static List<int> GetVisibleTabs()
        {
            var hidden = EditorPrefs.GetInt(PrefsHiddenTabs, 0);
            var visible = new List<int>();
            for (var i = 0; i < HelperTabNames.Length; i++)
            {
                if ((hidden & (1 << i)) == 0)
                {
                    visible.Add(i);
                }
            }

            // Never leave the window without a tab.
            if (visible.Count == 0)
            {
                visible.Add(0);
            }

            return visible;
        }

        private void SetTabVisible(int tab, bool visible)
        {
            var hidden = EditorPrefs.GetInt(PrefsHiddenTabs, 0);
            EditorPrefs.SetInt(PrefsHiddenTabs, visible ? hidden & ~(1 << tab) : hidden | (1 << tab));
            Repaint();
        }

        private void ResetAllSettings()
        {
            foreach (var field in typeof(AnimationHelperEditorWindow).GetFields(BindingFlags.NonPublic | BindingFlags.Static))
            {
                // The migration marks stay: without them an old migration would run again on new values.
                if (field.IsLiteral
                    && field.FieldType == typeof(string)
                    && field.Name.StartsWith("Prefs", StringComparison.Ordinal)
                    && !field.Name.EndsWith("Migration", StringComparison.Ordinal))
                {
                    EditorPrefs.DeleteKey((string)field.GetRawConstantValue());
                }
            }

            for (var i = 0; i < MotionCount; i++)
            {
                EditorPrefs.DeleteKey(PrefsMotionDelay + i);
                EditorPrefs.DeleteKey(PrefsMotionPause + i);
            }

            // A focused field would keep showing its old value.
            GUI.FocusControl(null);
            EditorGUIUtility.editingTextField = false;
            LoadSettings();
            SaveMotionPrefs();
            Repaint();
        }

        private sealed class SettingsPopup : PopupWindowContent
        {
            private const float Width = 200f;
            private const float Padding = 8f;
            private const float ResetButtonHeight = 22f;

            private readonly AnimationHelperEditorWindow owner;

            public SettingsPopup(AnimationHelperEditorWindow owner)
            {
                this.owner = owner;
            }

            public override Vector2 GetWindowSize()
            {
                var line = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
                return new Vector2(Width, (line * (HelperTabNames.Length + 1)) + ResetButtonHeight + (Padding * 4f));
            }

            public override void OnGUI(Rect rect)
            {
                GUILayout.BeginArea(new Rect(Padding, Padding, rect.width - (Padding * 2f), rect.height - (Padding * 2f)));
                EditorGUILayout.LabelField("Visible tabs", EditorStyles.boldLabel);

                var visibleTabs = GetVisibleTabs();
                for (var i = 0; i < HelperTabNames.Length; i++)
                {
                    var visible = visibleTabs.Contains(i);
                    using (new EditorGUI.DisabledScope(visible && visibleTabs.Count == 1))
                    {
                        if (EditorGUILayout.ToggleLeft(new GUIContent(HelperTabNames[i], HelperTabTooltips[i]), visible) != visible)
                        {
                            owner.SetTabVisible(i, !visible);
                        }
                    }
                }

                GUILayout.FlexibleSpace();
                if (GUILayout.Button(new GUIContent("Reset all settings", "Also shows hidden tabs and forgets the PSD file and PNG folder. Clips, prefabs and scenes are not changed."), GUILayout.Height(ResetButtonHeight)))
                {
                    editorWindow.Close();
                    EditorApplication.delayCall += owner.ResetAllSettings;
                }

                GUILayout.EndArea();
            }
        }
    }
}
#endif
