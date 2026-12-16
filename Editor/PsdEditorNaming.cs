#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace AnimationHelper
{
    internal static class PsdEditorNaming
    {
        internal static string LastPathSegment(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                return string.Empty;
            }

            s = s.Replace('\\', '/').Trim();
            var idx = s.LastIndexOf('/');
            return idx >= 0 ? s.Substring(idx + 1) : s;
        }

        internal static string SanitizeHierarchyName(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return "Layer";
            }

            var sb = new StringBuilder(s.Length);
            foreach (var ch in s.Trim())
            {
                if (ch == '\0')
                {
                    continue;
                }

                if (ch == '/' || ch == '\\')
                {
                    sb.Append('_');
                }
                else
                {
                    sb.Append(ch);
                }
            }

            var t = sb.ToString();
            return t.Length > 200 ? t.Substring(0, 200) : t;
        }

        internal static string UniqueHierarchyName(string baseName, HashSet<string> seen)
        {
            var safe = SanitizeHierarchyName(baseName);
            if (string.IsNullOrEmpty(safe))
            {
                safe = "Layer";
            }

            var n = safe;
            var i = 1;
            while (seen.Contains(n))
            {
                i++;
                n = $"{safe} ({i})";
            }

            seen.Add(n);
            return n;
        }

        internal static string SanitizeFileName(string s)
        {
            if (string.IsNullOrWhiteSpace(s))
            {
                return "Layer";
            }

            var invalid = Path.GetInvalidFileNameChars();
            var sb = new StringBuilder(s.Length);
            foreach (var ch in s.Trim())
            {
                if (ch == '\0')
                {
                    continue;
                }

                var bad = false;
                foreach (var inv in invalid)
                {
                    if (ch == inv)
                    {
                        bad = true;
                        break;
                    }
                }

                sb.Append(bad ? '_' : ch);
            }

            var t = sb.ToString();
            if (t.Length > 120)
            {
                t = t.Substring(0, 120);
            }

            return string.IsNullOrEmpty(t) ? "Layer" : t;
        }

        internal static string MakeUniqueFileStem(string baseStem, HashSet<string> usedStems)
        {
            var n = baseStem;
            var i = 1;
            while (usedStems.Contains(n))
            {
                i++;
                n = $"{baseStem}_{i}";
            }

            usedStems.Add(n);
            return n;
        }
    }
}
#endif
