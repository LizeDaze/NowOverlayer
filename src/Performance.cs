using System;
using System.Diagnostics;

namespace NowOverlayer
{
    // Frame-time helpers: the game process priority switch (Settings.BoostPriority). AboveNormal, not High, so the
    // game wins over background apps without starving Windows, OBS or the audio driver.
    public static class Performance
    {
        public static void Apply()
        {
            try
            {
                Process.GetCurrentProcess().PriorityClass = Main.Settings.BoostPriority ? ProcessPriorityClass.AboveNormal : ProcessPriorityClass.Normal;
            }
            catch (Exception e)
            {
                Main.LogError("Process priority failed", e);
            }
        }
    }
}
