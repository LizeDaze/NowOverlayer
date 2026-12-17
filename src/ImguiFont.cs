using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;
using TcFontAsset = UnityEngine.TextCore.Text.FontAsset;
using TcTextSettings = UnityEngine.TextCore.Text.TextSettings;

namespace NowOverlayer
{
    // Gmarket Sans Medium for the IMGUI screens (settings menu, UMM pages).
    // Unity 6 IMGUI draws text through TextCore: each GUIStyle.font is looked up in the runtime TextSettings
    // (m_FontLookup, keyed by the Font's hash) and converted to a FontAsset the first time. A font made with
    // CreateDynamicFontFromOSFont can't be converted (no font data), which is why it drew no text before. Here the
    // FontAsset is built straight from the TTF file and registered under a placeholder Font, so IMGUI never converts
    // it. The game's own font stays as the fallback for characters Gmarket lacks (Japanese kana, symbols).
    public static class ImguiFont
    {
        private static Font _font;
        private static TcFontAsset _asset;
        private static bool _failed;
        private static UnityEngine.Object _registeredIn;

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

        // The font to put on our GUIStyles, or null (then they keep the game's font). Call from OnGUI.
        public static Font Get()
        {
            if (_failed) return null;
            try
            {
                if (_asset == null)
                {
                    string path = Path.Combine(Main.Mod.Path, "Font", "Gmarket Sans Medium.ttf");
                    if (!File.Exists(path))
                    {
                        _failed = true;
                        return null;
                    }
                    _asset = TcFontAsset.CreateFontAsset(path, 0, 90, 9, GlyphRenderMode.SDFAA, 1024, 1024);
                    if (_asset == null)
                    {
                        _failed = true;
                        return null;
                    }
                    _asset.isMultiAtlasTexturesEnabled = true;
                    typeof(TcFontAsset).GetField("IsEditorFont", Any)?.SetValue(_asset, true);
                    Keep(_asset);
                    _font = new Font("Gmarket Sans Medium") { hideFlags = HideFlags.HideAndDontSave };
                }
                Register();
                return _font;
            }
            catch (Exception e)
            {
                _failed = true;
                Main.LogError("Menu font failed to load (keeping the game font)", e);
                return null;
            }
        }

        private static void Keep(TcFontAsset a)
        {
            a.hideFlags = HideFlags.HideAndDontSave;
            if (a.material) a.material.hideFlags = HideFlags.HideAndDontSave;
            if (a.atlasTextures != null)
                foreach (Texture2D t in a.atlasTextures)
                    if (t) t.hideFlags = HideFlags.HideAndDontSave;
        }

        // (Re)register in the runtime text settings; Unity can recreate that object, so this is checked every call.
        private static void Register()
        {
            Type rts = typeof(GUIStyle).Assembly.GetType("UnityEngine.RuntimeTextSettings");
            var settings = rts?.GetProperty("defaultTextSettings", Any)?.GetValue(null) as TcTextSettings;
            if (settings == null) return;
            if (ReferenceEquals(settings, _registeredIn) && _registeredIn) return;

            Type ts = typeof(TcTextSettings);
            // initialise the lookup with the game's default font, which is also our fallback (best effort: Unity
            // 6000.3 builds the asset without a fallback list and may take other arguments here)
            try
            {
                MethodInfo cached = null;
                foreach (MethodInfo mi in ts.GetMethods(Any))
                {
                    if (mi.Name == "GetCachedFontAsset" && mi.GetParameters().Length == 1 && mi.GetParameters()[0].ParameterType == typeof(Font)) cached = mi;
                }
                Font def = GUI.skin != null ? GUI.skin.font : null;
                if (!def) def = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                var fallback = def && cached != null ? cached.Invoke(settings, new object[] { def }) as TcFontAsset : null;
                if (_asset.fallbackFontAssetTable == null) _asset.fallbackFontAssetTable = new List<TcFontAsset>();
                if (fallback != null && fallback != _asset && !_asset.fallbackFontAssetTable.Contains(fallback))
                    _asset.fallbackFontAssetTable.Add(fallback);
            }
            catch (Exception e)
            {
                Main.Log("Menu font: no fallback font (" + e.GetType().Name + ")");
            }

            FieldInfo lookupF = ts.GetField("m_FontLookup", Any);
            var lookup = lookupF?.GetValue(settings) as Dictionary<int, TcFontAsset>;
            if (lookup == null)
            {
                lookup = new Dictionary<int, TcFontAsset>();
                lookupF?.SetValue(settings, lookup);
            }
            lookup[_font.GetHashCode()] = _asset;

            try
            {
                var refs = ts.GetField("m_FontReferences", Any)?.GetValue(settings) as IList;
                Type map = ts.GetNestedType("FontReferenceMap", Any);
                if (refs != null && map != null) refs.Add(Activator.CreateInstance(map, _font, _asset));
            }
            catch (Exception e)
            {
                Main.Log("Menu font: reference list skipped (" + e.GetType().Name + ")");
            }
            _registeredIn = settings;
        }

        // Puts the font on every given style (sizes stay; a style without a size gets 14 so it doesn't fall to 0).
        public static void Apply(IEnumerable<GUIStyle> styles)
        {
            Font f = Get();
            if (!f) return;
            if (!Works(f))
            {
                _failed = true;
                Main.Log("Menu font did not measure right; keeping the game font");
                return;
            }
            foreach (GUIStyle s in styles)
            {
                if (s == null) continue;
                s.font = f;
                if (s.fontSize <= 0) s.fontSize = 14;
            }
        }

        // Self-check: text of different lengths must measure differently (the old failure drew one cached string for
        // everything, or nothing at all).
        private static bool Works(Font f)
        {
            try
            {
                var s = new GUIStyle { font = f, fontSize = 20 };
                float one = s.CalcSize(new GUIContent("가A")).x, four = s.CalcSize(new GUIContent("가A가A가A가A")).x;
                return one > 4f && four > one * 2.5f;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }
}
