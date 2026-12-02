using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using HarmonyLib;
using UnityEngine;

namespace NowOverlayer
{
    // English / Japanese for the mod's own text, following the game's language setting (Korean stays as written;
    // Japanese gets Japanese; every other language gets English). The table (loc\strings.tsv, embedded) maps each
    // Korean literal in the source to its translations; literals are wrapped in Loc.T where they are used.
    // A safety net (GUIContent.Temp) also translates whole IMGUI strings that were fixed earlier, such as statics
    // built before the game picked its language, in either direction.
    public static class Loc
    {
        private static Dictionary<string, string[]> _table; // Korean -> [English, Japanese]
        private static Dictionary<string, string> _reverse;  // English or Japanese -> Korean
        private static int _lang = -1, _langFrame = -1;

        // 0 Korean, 1 English, 2 Japanese
        public static int Lang
        {
            get
            {
                if (_langFrame == Time.frameCount && _lang >= 0) return _lang;
                _langFrame = Time.frameCount;
                SystemLanguage l;
                try
                {
                    l = RDString.language;
                }
                catch (Exception)
                {
                    l = Application.systemLanguage;
                }
                _lang = l == SystemLanguage.Korean ? 0 : l == SystemLanguage.Japanese ? 2 : 1;
                return _lang;
            }
        }

        public static string T(string ko)
        {
            if (ko == null) return null;
            int lang = Lang;
            if (lang == 0) return ko;
            Load();
            return _table.TryGetValue(ko, out string[] t) ? t[lang - 1] : ko;
        }

        // Whole-string translation of text that reached IMGUI untranslated, or translated for another language.
        private static string Net(string s)
        {
            if (string.IsNullOrEmpty(s) || _table == null) return s;
            int lang = Lang;
            if (lang == 0)
                return _reverse.TryGetValue(s, out string ko) ? ko : s;
            if (_table.TryGetValue(s, out string[] t)) return t[lang - 1];
            if (_reverse.TryGetValue(s, out string k) && _table.TryGetValue(k, out t)) return t[lang - 1];
            return s;
        }

        private static void Load()
        {
            if (_table != null) return;
            _table = new Dictionary<string, string[]>();
            _reverse = new Dictionary<string, string>();
            try
            {
                using (Stream st = typeof(Loc).Assembly.GetManifestResourceStream("NowOverlayer.loc.strings.tsv"))
                using (var r = new StreamReader(st, Encoding.UTF8))
                {
                    string line;
                    while ((line = r.ReadLine()) != null)
                    {
                        string[] p = line.Split('\t');
                        if (p.Length < 3) continue;
                        string ko = Unescape(p[0]), en = Unescape(p[1]), ja = Unescape(p[2]);
                        _table[ko] = new[] { en, ja };
                        if (en.Length > 1 && !_reverse.ContainsKey(en)) _reverse[en] = ko;
                        if (ja.Length > 1 && !_reverse.ContainsKey(ja)) _reverse[ja] = ko;
                    }
                }
            }
            catch (Exception e)
            {
                Main.LogError("Translations failed to load", e);
            }
        }

        private static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var b = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\\' && i + 1 < s.Length)
                {
                    char n = s[++i];
                    b.Append(n == 'n' ? '\n' : n == 't' ? '\t' : n);
                }
                else b.Append(s[i]);
            }
            return b.ToString();
        }

        // ---- safety net: IMGUI strings ----

        public static void Patch(Harmony h)
        {
            Load();
            try
            {
                var temp = AccessTools.Method(typeof(GUIContent), "Temp", new[] { typeof(string) });
                if (temp != null) h.Patch(temp, prefix: new HarmonyMethod(typeof(Loc), nameof(TempPrefix)));
            }
            catch (Exception e)
            {
                Main.LogError("Translation hook failed", e);
            }
        }

        private static void TempPrefix(ref string t)
        {
            if (t != null && t.Length > 0 && (Lang != 0 ? HasHangul(t) : _reverse.ContainsKey(t))) t = Net(t);
        }

        private static bool HasHangul(string s)
        {
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c >= '가' && c <= '힣') return true;
            }
            return false;
        }
    }
}
