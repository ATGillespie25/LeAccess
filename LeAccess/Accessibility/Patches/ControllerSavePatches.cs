using HarmonyLib;
using LeAccess.Accessibility.Controls;
using Rewired.Data;

namespace LeAccess.Accessibility.Patches;

// Rewired saves a pad's controller maps, enabled flags included, as it disconnects: the bindings held off go back first.
[HarmonyPatch(typeof(UserDataStore_PlayerPrefs), nameof(UserDataStore_PlayerPrefs.OnControllerPreDisconnect))]
internal static class HeldBindingSavePatch
{
    public static void Prefix() => ModifierHold.ReleaseAll("controller disconnecting");
}
