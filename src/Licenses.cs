using System;
using System.IO;
using System.Reflection;

namespace NowOverlayer
{
    // Licenses of bundled third-party files, embedded in the dll (licenses\*.txt) and written next to the mod as
    // Licenses\<name> on start, so every way the mod arrives (installer, auto update, manual) carries them.
    // Gmarket Sans is SIL OFL 1.1: it may be bundled and redistributed, not sold on its own, and its license must
    // travel with it.
    public static class Licenses
    {
        public static void Write()
        {
            try
            {
                Assembly asm = typeof(Licenses).Assembly;
                string dir = Path.Combine(Main.Mod.Path, "Licenses");
                foreach (string res in asm.GetManifestResourceNames())
                {
                    if (!res.EndsWith(".txt", StringComparison.OrdinalIgnoreCase) || res.IndexOf(".licenses.", StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string name = res.Substring(res.IndexOf(".licenses.", StringComparison.OrdinalIgnoreCase) + ".licenses.".Length);
                    byte[] data;
                    using (Stream s = asm.GetManifestResourceStream(res))
                    using (var ms = new MemoryStream())
                    {
                        s.CopyTo(ms);
                        data = ms.ToArray();
                    }
                    string path = Path.Combine(dir, name);
                    if (File.Exists(path) && new FileInfo(path).Length == data.Length) continue;
                    Directory.CreateDirectory(dir);
                    File.WriteAllBytes(path, data);
                }
            }
            catch (Exception e)
            {
                Main.LogError("Writing licenses failed", e);
            }
        }
    }
}
