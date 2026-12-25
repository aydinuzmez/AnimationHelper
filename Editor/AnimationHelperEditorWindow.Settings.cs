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

        private const float SettingsButtonWidth = 30f;
        private const float TwoRowTabHeight = 24f;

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

        private static List<float> GetNeededTabWidths(List<string> names, GUIStyle style)
        {
            return names.ConvertAll(name =>
            {
                var widest = 0f;
                foreach (var word in name.Split(' '))
                {
                    style.CalcMinMaxWidth(new GUIContent(word), out _, out var width);
                    widest = Mathf.Max(widest, Mathf.Ceil(width));
                }

                return widest;
            });
        }

        private static float Sum(List<float> widths)
        {
            var sum = 0f;
            widths.ForEach(width => sum += width);
            return sum;
        }

        /// <summary>Equal tab widths, or in a narrow row widths by the longest word, so that no name is cut off.</summary>
        private static List<float> GetTabWidths(List<float> needed, float totalWidth)
        {
            var equal = totalWidth / needed.Count;
            if (needed.TrueForAll(width => width <= equal))
            {
                return needed.ConvertAll(_ => equal);
            }

            var extra = (totalWidth - Sum(needed)) / needed.Count;
            return needed.ConvertAll(width => Mathf.Max(0f, width + extra));
        }

        /// <summary>One row of tabs, or two when the window is too narrow for all names.</summary>
        private int DrawTabsAndSettingsButton(List<string> names, int selected)
        {
            const float scrollBarWidth = 15f;
            var style = HelperTabGridStyle;
            var needed = GetNeededTabWidths(names, style);
            var available = position.width - (InspectorSideMarginPx * 2f) - scrollBarWidth - SettingsButtonWidth;
            var rows = names.Count > 1 && Sum(needed) > available ? 2 : 1;
            var perRow = Mathf.CeilToInt(names.Count / (float)rows);
            var rowHeight = rows == 1 ? HelperTabToolbarHeight : TwoRowTabHeight;

            var area = GUILayoutUtility.GetRect(0f, rowHeight * rows, GUILayout.ExpandWidth(true));
            style.fixedHeight = rowHeight;
            for (var first = 0; first < names.Count; first += perRow)
            {
                var count = Mathf.Min(perRow, names.Count - first);
                var widths = GetTabWidths(needed.GetRange(first, count), area.width - SettingsButtonWidth);
                var rect = new Rect(area.x, area.y + (rowHeight * (first / perRow)), 0f, rowHeight);
                for (var i = first; i < first + count; i++)
                {
                    rect.width = widths[i - first];
                    if (GUI.Toggle(rect, i == selected, names[i], style) && i != selected)
                    {
                        selected = i;
                    }

                    rect.x += rect.width;
                }
            }

            style.fixedHeight = area.height;
            DrawSettingsButton(new Rect(area.xMax - SettingsButtonWidth, area.y, SettingsButtonWidth, area.height), style);
            return selected;
        }

        private void DrawSettingsButton(Rect rect, GUIStyle style)
        {
            var content = new GUIContent(EditorGUIUtility.IconContent("SettingsIcon")) { tooltip = "Settings" };
            if (GUI.Button(rect, content, style))
            {
                PopupWindow.Show(rect, new SettingsPopup(this));
            }
        }

        private void RequestResetAllSettings()
        {
            if (EditorUtility.DisplayDialog(
                    "Reset all settings?",
                    "Motion, hierarchy and PSD settings, the chosen PSD file and export folder, and hidden tabs go back to their defaults.\n\n" +
                    "Your clips, prefabs and scenes are not changed. This cannot be undone.",
                    "Reset",
                    "Cancel"))
            {
                ResetAllSettings();
            }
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

            private readonly AnimationHelperEditorWindow owner;

            public SettingsPopup(AnimationHelperEditorWindow owner)
            {
                this.owner = owner;
            }

            public override Vector2 GetWindowSize()
            {
                var line = EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing;
                return new Vector2(Width, (line * (HelperTabNames.Length + 1)) + ButtonHeightStandard + (Padding * 4f));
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
                        if (EditorGUILayout.ToggleLeft(HelperTabNames[i], visible) != visible)
                        {
                            owner.SetTabVisible(i, !visible);
                        }
                    }
                }

                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Reset all settings…", GUILayout.Height(ButtonHeightStandard)))
                {
                    editorWindow.Close();
                    EditorApplication.delayCall += owner.RequestResetAllSettings;
                }

                GUILayout.EndArea();
            }
        }
    }
}
#endif
