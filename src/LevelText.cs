using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

namespace NowOverlayer
{
    // The colors a custom level gives its own title: the level's text color (level settings, or a Set Default Text
    // event while it plays) and <color> tags typed into the song / artist name.
    public static class LevelText
    {
        private static Color _color;
        private static string _hex;

        // RRGGBB of the game's caption right now; null outside custom levels.
        public static string CaptionHex()
        {
            if (!ADOBase.customLevel || Overlay.Instance == null || !Overlay.Instance.Playing) return null;
            scrVfx vfx = scrVfx.instance;
            if (!vfx || vfx.currentColourScheme == null) return null;
            Color c = vfx.currentColourScheme.colourText;
            if (_hex == null || c != _color)
            {
                _color = c;
                _hex = ColorUtility.ToHtmlStringRGB(c);
            }
            return _hex;
        }

        private static readonly Regex Tag = new Regex("<[^>]*>");
        private static readonly Regex ColorTag = new Regex("^<color\\s*=\\s*[\"']?\\s*(#?[0-9a-z]+)\\s*[\"']?\\s*>$", RegexOptions.IgnoreCase);

        // "artist - song" with its colors. The two are joined first, like the game's caption: many levels open a tag in
        // the artist and close it in the song.
        public static string Caption(string artist, string song, bool hasArtist)
        {
            return KeepColors(hasArtist ? (artist ?? "").Trim() + " - " + song : artist + song);
        }

        // Drops every tag but colors. Names become hex: the game's Text knows more of them than TextMeshPro does.
        public static string KeepColors(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var open = new Stack<bool>(); // per <color>: was it kept
            string r = Tag.Replace(s, m =>
            {
                if (m.Value.Equals("</color>", StringComparison.OrdinalIgnoreCase))
                {
                    return open.Count > 0 && open.Pop() ? "</color>" : "";
                }
                Match c = ColorTag.Match(m.Value);
                string hex = c.Success ? ToHex(c.Groups[1].Value) : null;
                if (!c.Success) return "";
                // see-through text (levels that draw their own title hide the caption with it) stays readable here
                bool keep = hex != null && !(hex.Length == 8 && Convert.ToInt32(hex.Substring(6), 16) < 0x20);
                open.Push(keep);
                if (!keep) return "";
                return "<color=#" + hex + ">";
            });
            foreach (bool kept in open)
                if (kept) r += "</color>";
            return r;
        }

        private static string ToHex(string v)
        {
            if (v[0] != '#') return Names.TryGetValue(v, out string n) ? n : null;
            v = v.Substring(1);
            if (!Regex.IsMatch(v, "^[0-9a-fA-F]+$")) return null;
            if (v.Length == 3 || v.Length == 4)
            {
                string w = "";
                foreach (char ch in v) w += new string(ch, 2);
                return w;
            }
            return v.Length == 6 || v.Length == 8 ? v : null;
        }

        // Unity rich text color names
        private static readonly Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "aqua", "00FFFF" }, { "black", "000000" }, { "blue", "0000FF" }, { "brown", "A52A2A" }, { "cyan", "00FFFF" },
            { "darkblue", "0000A0" }, { "fuchsia", "FF00FF" }, { "green", "008000" }, { "grey", "808080" }, { "gray", "808080" },
            { "lightblue", "ADD8E6" }, { "lime", "00FF00" }, { "magenta", "FF00FF" }, { "maroon", "800000" }, { "navy", "000080" },
            { "olive", "808000" }, { "orange", "FFA500" }, { "purple", "800080" }, { "red", "FF0000" }, { "silver", "C0C0C0" },
            { "teal", "008080" }, { "white", "FFFFFF" }, { "yellow", "FFFF00" }
        };
    }
}
