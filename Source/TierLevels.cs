using RimWorld;
using UnityEngine;
using Verse;

namespace TechLeveler;

// Research trees group projects by vanilla TechLevel. To make them use the mod's tier ladder instead, every tier gets
// a pseudo TechLevel of PseudoBase + tier.order, which sorts correctly against other pseudo levels and can be told
// apart from a real one. Shared by the research tree compats.
public static class TierLevels
{
	public const int PseudoBase = 100;

	// How far each tier fades towards the next level's colour. The colours themselves stay live: the tree owns them.
	static readonly Dictionary<TechTierDef, float> fades = new();

	public static bool IsPseudo(TechLevel level) => (int)level >= PseudoBase;

	public static TechLevel ToPseudo(TechTierDef tier) => (TechLevel)(PseudoBase + tier.order);

	public static TechTierDef TierOf(TechLevel pseudo)
	{
		int order = (int)pseudo - PseudoBase;
		foreach (var t in TechTierDatabase.Tiers)
			if (t.order == order) return t;
		return null;
	}

	// Tiers that share a vanilla level (e.g. Ultra and its virtual successors) fade from that level's colour
	// towards the next real level's colour, so neighbouring bands stay distinguishable.
	public static Color ColorOf(TechLevel pseudo, Func<TechLevel, Color> vanillaColor)
	{
		var tier = TierOf(pseudo);
		if (tier == null) return Color.gray;
		if (!fades.TryGetValue(tier, out float fade))
		{
			var same = TechTierDatabase.Tiers.Where(t => t.vanillaLevel == tier.vanillaLevel).ToList();
			fades[tier] = fade = (float)same.IndexOf(tier) / same.Count;
		}
		var next = (TechLevel)Math.Min((int)tier.vanillaLevel + 1, (int)TechLevel.Archotech);
		return Color.Lerp(vanillaColor(tier.vanillaLevel), vanillaColor(next), fade);
	}

	// The "your faction is X-level, the research is Y-level" note with tier names instead of vanilla level names.
	// False when the tree should write its own; a null note means the project costs nothing extra.
	public static bool TryCostNote(ResearchProjectDef def, out string note)
	{
		note = null;
		var player = GameComponent_TechTier.Instance?.current;
		var proj = TechTierDatabase.TierOf(def);
		if (player == null || proj == null || def.IsFinished) return false;
		float costFactor = def.CostFactor(Faction.OfPlayer.def.techLevel);
		if (costFactor == 1f) return true;

		string head = proj == player && GameComponent_TechTier.Instance.proto
			? "TechLeveler_ProtoNote".Translate(proj.LabelCap).ToString()
			: "TechLevelTooLow".Translate(player.LabelCap, proj.LabelCap, (1f / costFactor).ToStringPercent()).ToString();
		note = head + " " + "ResearchCostComparison".Translate(def.Cost.ToString("F0"), def.CostApparent.ToString("F0"));
		return true;
	}
}
