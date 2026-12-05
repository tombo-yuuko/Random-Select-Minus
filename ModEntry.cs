using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace RandomSelectMinus;

[ModInitializer(nameof(Init))]
public static class ModEntry
{
    public const string Id = "RandomSelectMinus";

    public static void Init()
    {
        Settings.Load();
        new Harmony(Id).PatchAll(typeof(ModEntry).Assembly);
        Log.Info($"[{Id}] Loaded. Excluded from Random: {Settings.Describe()}");
    }
}
