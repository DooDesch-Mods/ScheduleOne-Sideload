using System;
using System.Linq;
using MelonLoader;

[assembly: MelonInfo(typeof(AAEarlyScanProbe.Probe), "AAEarlyScanProbe", "1.0.0", "probe")]
[assembly: MelonGame("TVGS", "Schedule I")]
[assembly: MelonPriority(-10000)]

namespace AAEarlyScanProbe
{
    // Calls HarmonyLib.AccessTools.AllTypes() before any other mod's init, as the mod in the chihime report did.
    public class Probe : MelonMod
    {
        public override void OnInitializeMelon()
        {
            int count = HarmonyLib.AccessTools.AllTypes().Count();
            LoggerInstance.Msg($"[earlyscan] AllTypes() returned {count} types");
            bool sideloadLoaded = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "Sideload");
            LoggerInstance.Msg($"[earlyscan] Sideload assembly loaded at scan time: {sideloadLoaded}");
        }
    }
}
