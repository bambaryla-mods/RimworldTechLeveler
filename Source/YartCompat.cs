using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace TechLeveler;

// YART (Yet Another Research Tree) groups research into era bands by vanilla TechLevel. This makes it use the
// mod's tier ladder instead (see TierLevels): every tier gets its own band, colour and label.
// YART is reached by reflection only (no hard dependency); everything is skipped when it is not loaded.
public static class YartCompat
{
	const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

	static PropertyInfo nodeDef;
	static Func<TechLevel, Color> vanillaColor;

	public static void Init(Harmony harmony)
	{
		var node = AccessTools.TypeByName("YART.Data.ResearchNode");
		var colors = AccessTools.TypeByName("YART.Data.ActiveColors");
		var window = AccessTools.TypeByName("YART.MainTabWindow_YART");
		if (node == null || colors == null || window == null) return;

		try
		{
			nodeDef = node.GetProperty("Def", All);
			var era = colors.GetMethod("Era", All);
			vanillaColor = AccessTools.MethodDelegate<Func<TechLevel, Color>>(era);
			harmony.Patch(node.GetProperty("TechLevel", All).GetGetMethod(), postfix: new HarmonyMethod(typeof(YartCompat), nameof(NodeTechLevel)));
			harmony.Patch(era, prefix: new HarmonyMethod(typeof(YartCompat), nameof(EraColor)));
			harmony.Patch(window.GetMethod("TechLevelLabel", All), prefix: new HarmonyMethod(typeof(YartCompat), nameof(EraLabel)));
			harmony.Patch(window.GetMethod("CostFactorWarningText", All), prefix: new HarmonyMethod(typeof(YartCompat), nameof(CostWarning)));
			Log.Message("[TechLeveler] YART detected: research tree bands follow Tech Leveler tiers.");
		}
		catch (Exception e)
		{
			Log.Warning($"[TechLeveler] Could not patch YART, its bands stay vanilla: {e}");
		}
	}

	// ResearchNode.TechLevel getter. Proxy and dummy nodes copy an already-remapped level, so only real levels are touched.
	static void NodeTechLevel(object __instance, ref TechLevel __result)
	{
		if (TierLevels.IsPseudo(__result) || __result == TechLevel.Undefined) return;
		if (nodeDef.GetValue(__instance) is not ResearchProjectDef def) return;
		var tier = TechTierDatabase.TierOf(def);
		if (tier != null) __result = TierLevels.ToPseudo(tier);
	}

	static bool CostWarning(ResearchProjectDef def, ref string __result)
	{
		if (!TierLevels.TryCostNote(def, out var note)) return true;
		__result = note;
		return false;
	}

	static bool EraLabel(TechLevel tl, ref string __result)
	{
		if (!TierLevels.IsPseudo(tl)) return true;
		__result = TierLevels.TierOf(tl)?.LabelCap.ToString() ?? tl.ToString();
		return false;
	}

	static bool EraColor(TechLevel tl, ref Color __result)
	{
		if (!TierLevels.IsPseudo(tl)) return true;
		__result = TierLevels.ColorOf(tl, vanillaColor);
		return false;
	}
}
