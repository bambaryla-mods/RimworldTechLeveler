using System.Collections;
using System.Reflection;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace TechLeveler;

// [LFS] UI Rethemed - Research draws one section (and one filter button on its title bar) per vanilla TechLevel.
// This makes it use the mod's tier ladder instead (see TierLevels): every tier gets its own section, colour, label
// and filter button, and the cost note in the details panel names tiers.
// Its types are internal, so it is reached by reflection only; everything is skipped when it is not loaded.
// Selecting a project needs nothing here: it keeps the vanilla window and patches its Select.
public static class LfsResearchCompat
{
	const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;

	static Type sectionType;
	static FieldInfo nodes, nodeDef, nodeAge, nodeSection;
	static FieldInfo sectionKey, sectionOrder, sectionLevel, sectionName, sectionIcon;
	static MethodInfo techIcon;
	static Func<TechLevel, Color> vanillaColor;

	static readonly Dictionary<TechTierDef, object> sections = new();
	static List<TechLevel> ages;

	public static void Init(Harmony harmony)
	{
		const string ns = "UIRethemed.Research.";
		var data = AccessTools.TypeByName(ns + "ResearchData");
		if (data == null) return;

		// Everything is looked up before the first patch, and a patch that fails takes the earlier ones back out:
		// half of these would leave sections with no colour or filter buttons that match nothing.
		var own = new Harmony(harmony.Id + ".lfsresearch");
		try
		{
			var node = TypeOf(ns + "ResearchNode");
			var side = TypeOf(ns + "SideAge");
			var colors = TypeOf(ns + "ResearchColors");
			sectionType = TypeOf(ns + "TechSection");
			nodes = FieldOf(data, "nodes");
			nodeDef = FieldOf(node, "def");
			nodeAge = FieldOf(node, "age");
			nodeSection = FieldOf(node, "section");
			sectionKey = FieldOf(sectionType, "key");
			sectionOrder = FieldOf(sectionType, "order");
			sectionLevel = FieldOf(sectionType, "level");
			sectionName = FieldOf(sectionType, "name");
			sectionIcon = FieldOf(sectionType, "icon");
			var ageTotal = FieldOf(data, "ageTotal");
			var ageFinished = FieldOf(data, "ageFinished");
			techIcon = MethodOf(TypeOf(ns + "ResearchWidgets"), "TechIcon");
			var tech = MethodOf(colors, "Tech");
			vanillaColor = AccessTools.MethodDelegate<Func<TechLevel, Color>>(tech);
			var buildTabs = MethodOf(data, "BuildTabs");
			var allAges = data.GetProperty("AllAges", All)?.GetGetMethod(true) ?? throw new MissingMemberException(data.FullName, "AllAges");
			var isSide = MethodOf(side, "IsSide");
			var pattern = MethodOf(colors, "BandPattern");
			var strength = MethodOf(colors, "BandStrength");
			var costText = MethodOf(TypeOf(ns + "DetailsPanel"), "CostText");

			own.Patch(buildTabs, prefix: Patch(nameof(BuildTabs)));
			own.Patch(allAges, prefix: Patch(nameof(AllAges)));
			own.Patch(isSide, postfix: Patch(nameof(IsSide)));
			own.Patch(tech, prefix: Patch(nameof(TechColor)));
			own.Patch(techIcon, prefix: Patch(nameof(ToVanillaLevel)));
			own.Patch(pattern, prefix: Patch(nameof(ToVanillaLevel)));
			own.Patch(strength, prefix: Patch(nameof(ToVanillaLevel)));
			own.Patch(costText, prefix: Patch(nameof(CostText)));
			own.Patch(AccessTools.Method(typeof(TechLevelUtility), nameof(TechLevelUtility.ToStringHuman)), prefix: Patch(nameof(LevelLabel)));

			// Its project counts per age, indexed by level. It only ever grows these, so once is enough.
			ageTotal.SetValue(null, new int[byte.MaxValue + 1]);
			ageFinished.SetValue(null, new int[byte.MaxValue + 1]);
			Log.Message("[TechLeveler] UI Rethemed - Research detected: its sections follow Tech Leveler tiers.");
		}
		catch (Exception e)
		{
			own.UnpatchAll(own.Id);
			Log.Warning($"[TechLeveler] Could not patch UI Rethemed - Research, its sections stay vanilla: {e}");
		}
	}

	static HarmonyMethod Patch(string name) => new(typeof(LfsResearchCompat), name);
	static Type TypeOf(string name) => AccessTools.TypeByName(name) ?? throw new TypeLoadException(name);
	static FieldInfo FieldOf(Type type, string name) => type.GetField(name, All) ?? throw new MissingFieldException(type.FullName, name);
	static MethodInfo MethodOf(Type type, string name) => type.GetMethod(name, All) ?? throw new MissingMethodException(type.FullName, name);

	// Runs after every project got its section and before tabs, filters and layouts read them. Sections without a level
	// (Anomaly's knowledge categories, side wheels) are left alone, as are levels without a tier (Animal).
	static void BuildTabs()
	{
		foreach (var node in (IEnumerable)nodes.GetValue(null))
		{
			var section = nodeSection.GetValue(node);
			if (section == null) continue;
			var level = (TechLevel)sectionLevel.GetValue(section);
			if (level == TechLevel.Undefined || TierLevels.IsPseudo(level)) continue;
			// A project with no level of its own was given the latest one among its prerequisites.
			var tier = TechTierDatabase.TierOf((ResearchProjectDef)nodeDef.GetValue(node)) ?? TechTierDatabase.ForVanillaLevel(level);
			if (tier == null) continue;
			nodeSection.SetValue(node, SectionOf(tier));
			nodeAge.SetValue(node, (int)TierLevels.ToPseudo(tier));
		}
	}

	static object SectionOf(TechTierDef tier)
	{
		if (sections.TryGetValue(tier, out var section)) return section;
		section = Activator.CreateInstance(sectionType, true);
		sectionKey.SetValue(section, tier.defName);
		// Between the plain Animal level (1) and the knowledge categories (100 and up).
		sectionOrder.SetValue(section, 10 + TechTierDatabase.IndexOf(tier));
		sectionLevel.SetValue(section, TierLevels.ToPseudo(tier));
		sectionName.SetValue(section, tier.LabelCap.ToString());
		sectionIcon.SetValue(section, techIcon.Invoke(null, new object[] { tier.vanillaLevel }));
		return sections[tier] = section;
	}

	// The levels that get a filter button.
	static bool AllAges(ref List<TechLevel> __result)
	{
		if (ages == null)
		{
			var found = new HashSet<TechLevel>();
			foreach (var r in DefDatabase<ResearchProjectDef>.AllDefsListForReading)
			{
				if (r.knowledgeCategory != null) continue;
				var level = r.techLevel == TechLevel.Undefined ? TechLevel.Neolithic : r.techLevel;
				var tier = TechTierDatabase.TierOf(r) ?? TechTierDatabase.ForVanillaLevel(level);
				found.Add(tier != null ? TierLevels.ToPseudo(tier) : level);
			}
			ages = found.OrderBy(l => l).ToList();
		}
		__result = ages;
		return false;
	}

	// It counts every age past Archotech as one of its side wheels, and drops those from the filter in the tabs view.
	static void IsSide(int age, ref bool __result) => __result &= age < TierLevels.PseudoBase;

	static bool TechColor(TechLevel level, ref Color __result)
	{
		if (!TierLevels.IsPseudo(level)) return true;
		__result = TierLevels.ColorOf(level, vanillaColor);
		return false;
	}

	// Icons and band patterns: a tier wears those of the vanilla level it stands for.
	static void ToVanillaLevel(ref TechLevel level)
	{
		if (TierLevels.IsPseudo(level)) level = TierLevels.TierOf(level)?.vanillaLevel ?? TechLevel.Undefined;
	}

	// The filter buttons' names come from this vanilla method, which throws on anything but a real level.
	static bool LevelLabel(TechLevel tl, ref string __result)
	{
		if (!TierLevels.IsPseudo(tl)) return true;
		__result = TierLevels.TierOf(tl)?.LabelCap.ToString() ?? tl.ToString();
		return false;
	}

	static bool CostText(object node, ref string __result)
	{
		if (!TierLevels.TryCostNote((ResearchProjectDef)nodeDef.GetValue(node), out var note)) return true;
		__result = note;
		return false;
	}
}
