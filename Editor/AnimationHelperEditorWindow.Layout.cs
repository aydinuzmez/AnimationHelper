#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace AnimationHelper
{
    /// <summary>
    /// The frame all tabs share: one row of tabs, a scrolling body, and a fixed footer with one status line and the
    /// tab's buttons. The accent colour marks only the open tab and the tab's main button; orange means running.
    /// </summary>
    public sealed partial class AnimationHelperEditorWindow
    {
        private const float TabRowHeight = 28f;
        private const float SettingsButtonWidth = 28f;
        private const float ContentPadding = 12f;
        private const float LabelWidth = 110f;
        private const float SliderFieldWidth = 48f;
        private const float StatusHeight = 18f;
        private const float FooterButtonHeight = 30f;
        private const float GroupSpacing = 10f;
        private const float CornerRadius = 3f;

        /// <summary>Tight gap between related controls.</summary>
        private const float SpacingTight = 4f;

        /// <summary>Rows of the lists.</summary>
        private const float ButtonHeightStandard = 18f;

        private static readonly Color AccentColor = new Color32(0x3A, 0x79, 0xBB, 0xFF);
        private static readonly Color AccentPressedColor = new Color32(0x2F, 0x64, 0x9C, 0xFF);

        private static readonly Color RunningColor = new Color32(0xBF, 0x5B, 0x17, 0xFF);
        private static readonly Color RunningPressedColor = new Color32(0x9C, 0x49, 0x10, 0xFF);

        private static Color LineColor => EditorGUIUtility.isProSkin
            ? new Color32(0x23, 0x23, 0x23, 0xFF)
            : new Color32(0x99, 0x99, 0x99, 0xFF);

        private static Color QuietTextColor => EditorGUIUtility.isProSkin
            ? new Color32(0xAB, 0xAB, 0xAB, 0xFF)
            : new Color32(0x55, 0x55, 0x55, 0xFF);

        private static Color StrongTextColor => EditorGUIUtility.isProSkin
            ? Color.white
            : Color.black;

        private static Color WarningTextColor => EditorGUIUtility.isProSkin
            ? new Color32(0xF4, 0xBC, 0x02, 0xFF)
            : new Color32(0x6B, 0x4E, 0x00, 0xFF);

        private static Color ErrorTextColor => EditorGUIUtility.isProSkin
            ? new Color32(0xFF, 0x7B, 0x72, 0xFF)
            : new Color32(0xA3, 0x10, 0x10, 0xFF);

        private static Color ChoiceColor => EditorGUIUtility.isProSkin
            ? new Color32(0x2F, 0x2F, 0x2F, 0xFF)
            : new Color32(0xDA, 0xDA, 0xDA, 0xFF);

        private static Color SelectedChoiceColor => EditorGUIUtility.isProSkin
            ? new Color32(0x67, 0x67, 0x67, 0xFF)
            : new Color32(0xFA, 0xFA, 0xFA, 0xFF);

        private static GUIStyle s_CenteredTextStyle;
        private static GUIStyle s_QuietTextStyle;
        private static GUIStyle s_StatusTextStyle;
        private static GUIStyle s_QuietButtonStyle;
        private static GUIStyle s_BodyStyle;
        private static GUIStyle s_FooterStyle;

        private static GUIStyle CenteredTextStyle => s_CenteredTextStyle ??= new GUIStyle(EditorStyles.label)
        {
            alignment = TextAnchor.MiddleCenter,
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0)
        };

        private static GUIStyle QuietTextStyle => s_QuietTextStyle ??= new GUIStyle(EditorStyles.label)
        {
            fontSize = 11,
            alignment = TextAnchor.MiddleLeft,
            padding = new RectOffset(0, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0)
        };

        /// <summary>Only for drawing in a given rect: a style with an ellipsis measures as almost no width.</summary>
        private static GUIStyle StatusTextStyle => s_StatusTextStyle ??= new GUIStyle(QuietTextStyle) { clipping = TextClipping.Ellipsis };

        private static GUIStyle QuietButtonStyle => s_QuietButtonStyle ??= new GUIStyle(EditorStyles.label)
        {
            fontSize = 11,
            alignment = TextAnchor.MiddleRight,
            padding = new RectOffset(6, 0, 0, 0),
            margin = new RectOffset(0, 0, 0, 0)
        };

        private static GUIStyle BodyStyle => s_BodyStyle ??= new GUIStyle
        {
            padding = new RectOffset((int)ContentPadding, (int)ContentPadding, 10, 8)
        };

        private static GUIStyle FooterStyle => s_FooterStyle ??= new GUIStyle
        {
            padding = new RectOffset((int)ContentPadding, (int)ContentPadding, 6, 12)
        };

        private readonly struct TextColorScope : IDisposable
        {
            private readonly Color previous;

            public TextColorScope(Color color)
            {
                previous = GUI.contentColor;
                // contentColor multiplies the style's own colour, so that one is divided out.
                var own = EditorStyles.label.normal.textColor;
                GUI.contentColor = new Color(
                    color.r / Mathf.Max(own.r, 0.01f),
                    color.g / Mathf.Max(own.g, 0.01f),
                    color.b / Mathf.Max(own.b, 0.01f),
                    1f);
            }

            public void Dispose()
            {
                GUI.contentColor = previous;
            }
        }

        private static void DrawText(Rect rect, GUIContent content, GUIStyle style, Color color)
        {
            if (Event.current.type == EventType.Repaint)
            {
                var colored = style.normal.textColor;
                style.normal.textColor = color;
                style.Draw(rect, content, false, false, false, false);
                style.normal.textColor = colored;
            }

            // Draw alone registers no tooltip.
            if (!string.IsNullOrEmpty(content.tooltip))
            {
                GUI.Label(rect, new GUIContent(string.Empty, content.tooltip));
            }
        }

        private static void DrawRounded(Rect rect, Color color)
        {
            if (Event.current.type == EventType.Repaint)
            {
                GUI.DrawTexture(rect, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, CornerRadius);
            }
        }

        private static float[] GetTabWidths(IReadOnlyList<int> tabs, float totalWidth)
        {
            var widths = new float[tabs.Count];
            var sum = 0f;
            for (var i = 0; i < widths.Length; i++)
            {
                widths[i] = Mathf.Ceil(CenteredTextStyle.CalcSize(new GUIContent(HelperTabNames[tabs[i]])).x);
                sum += widths[i];
            }

            // The space around the names is equal, so short names do not get more of the row than they need.
            var extra = (totalWidth - sum) / widths.Length;
            for (var i = 0; i < widths.Length; i++)
            {
                widths[i] = Mathf.Max(0f, widths[i] + extra);
            }

            return widths;
        }

        /// <summary>Draws the tabs and the settings button; returns the open tab.</summary>
        private int DrawTabRow(List<int> visibleTabs, int openTab)
        {
            var row = GUILayoutUtility.GetRect(0f, TabRowHeight, GUILayout.ExpandWidth(true));
            EditorGUI.DrawRect(new Rect(row.x, row.yMax - 1f, row.width, 1f), LineColor);

            var clickedTab = openTab;
            var widths = GetTabWidths(visibleTabs, row.width - SettingsButtonWidth);
            var rect = new Rect(row.x, row.y, 0f, row.height);
            for (var i = 0; i < visibleTabs.Count; i++)
            {
                var tab = visibleTabs[i];
                rect.width = widths[i];
                if (GUI.Button(rect, new GUIContent(string.Empty, HelperTabTooltips[tab]), GUIStyle.none))
                {
                    clickedTab = tab;
                }

                DrawText(rect, new GUIContent(HelperTabNames[tab]), CenteredTextStyle, tab == openTab ? StrongTextColor : EditorStyles.label.normal.textColor);
                if (tab == openTab)
                {
                    EditorGUI.DrawRect(new Rect(rect.x, rect.yMax - 2f, rect.width, 2f), AccentColor);
                }

                rect.x += rect.width;
            }

            var settingsRect = new Rect(row.xMax - SettingsButtonWidth, row.y, SettingsButtonWidth, row.height);
            var icon = new GUIContent(EditorGUIUtility.IconContent("SettingsIcon")) { tooltip = "Settings" };
            if (GUI.Button(settingsRect, icon, CenteredTextStyle))
            {
                PopupWindow.Show(settingsRect, new SettingsPopup(this));
            }

            return clickedTab;
        }

        /// <summary>Always one line high, so the buttons below never move. The full text is in the tooltip.</summary>
        private static void DrawStatus(MessageType type, string text, string details = null)
        {
            var color = type == MessageType.Error ? ErrorTextColor : type == MessageType.Warning ? WarningTextColor : QuietTextColor;
            var rect = GUILayoutUtility.GetRect(0f, StatusHeight, GUILayout.ExpandWidth(true));
            DrawText(rect, new GUIContent(text, string.IsNullOrEmpty(details) ? text : details), StatusTextStyle, color);
            GUILayout.Space(4f);
        }

        /// <summary>The one accent button of a tab.</summary>
        private static bool DrawMainButton(GUIContent content)
        {
            if (!GUI.enabled)
            {
                return GUILayout.Button(content, GUILayout.Height(FooterButtonHeight));
            }

            return DrawColoredButton(content, AccentColor, AccentPressedColor, GUILayout.ExpandWidth(true));
        }

        /// <summary>Stops something that is running now.</summary>
        private static bool DrawRunningButton(GUIContent content, float width)
        {
            return DrawColoredButton(content, RunningColor, RunningPressedColor, GUILayout.Width(width));
        }

        private static bool DrawColoredButton(GUIContent content, Color color, Color pressedColor, GUILayoutOption width)
        {
            var rect = GUILayoutUtility.GetRect(content, GUI.skin.button, GUILayout.Height(FooterButtonHeight), width);
            var pressed = rect.Contains(Event.current.mousePosition) && GUIUtility.hotControl != 0;
            var clicked = GUI.Button(rect, new GUIContent(string.Empty, content.tooltip), GUIStyle.none);
            DrawRounded(rect, pressed ? pressedColor : color);
            DrawText(rect, new GUIContent(content.text), CenteredTextStyle, Color.white);
            return clicked;
        }

        private static string Count(int count, string singular, string plural = null)
        {
            return count == 1 ? $"1 {singular}" : $"{count} {plural ?? singular + "s"}";
        }

        private static bool DrawFooterButton(GUIContent content, float width)
        {
            return GUILayout.Button(content, GUILayout.Height(FooterButtonHeight), GUILayout.Width(width));
        }

        /// <summary>A text-only button at the right edge, for actions that should not compete with the main one.</summary>
        private static bool DrawQuietButton(GUIContent content)
        {
            using (new TextColorScope(QuietTextColor))
            {
                return GUILayout.Button(content, QuietButtonStyle, GUILayout.ExpandWidth(false), GUILayout.Height(EditorGUIUtility.singleLineHeight));
            }
        }

        /// <summary>A grid of buttons of which one is chosen.</summary>
        private static int DrawChoices(int selected, string[] names, int perRow)
        {
            const float height = 24f;
            const float gap = 2f;
            var rows = Mathf.CeilToInt(names.Length / (float)perRow);
            var area = GUILayoutUtility.GetRect(0f, (rows * (height + gap)) - gap, GUILayout.ExpandWidth(true));
            var width = (area.width - (gap * (perRow - 1))) / perRow;
            for (var i = 0; i < names.Length; i++)
            {
                var rect = new Rect(area.x + (i % perRow * (width + gap)), area.y + (i / perRow * (height + gap)), width, height);
                var isSelected = i == selected;
                if (GUI.Button(rect, GUIContent.none, GUIStyle.none))
                {
                    selected = i;
                }

                DrawRounded(rect, isSelected ? SelectedChoiceColor : ChoiceColor);
                DrawText(rect, new GUIContent(names[i]), CenteredTextStyle, isSelected ? StrongTextColor : EditorStyles.label.normal.textColor);
            }

            return selected;
        }

        private static void DrawNote(string text, Color color)
        {
            using (new TextColorScope(color))
            {
                GUILayout.Label(text, EditorStyles.wordWrappedMiniLabel, GUILayout.MinWidth(0f));
            }
        }
    }
}
#endif
