using System;
using HarmonyLib;
using RimWorld;
using UIRethemed.Core;
using Verse;

namespace EraLooks;

// Shows each research project's own tech level as its icon square's pattern in UI Rethemed - Research. Research has no public
// API and its types are internal, so every hook is found by name and skipped with one warning if a Research update renames it
// (the same approach as FactionEras, docs/adr/0005). Each hook opens Core's public Theme.PatternScope around a method
// that draws a project's icon square, so only the square changes and the rest of the window keeps the colony's look.
internal static class ResearchEras
{
    private const string SectionType = "UIRethemed.Research.TechSection";
    private const string NodeType = "UIRethemed.Research.ResearchNode";

    private static AccessTools.FieldRef<object, object> sectionOf;
    private static AccessTools.FieldRef<object, TechLevel> levelOf;
    private static AccessTools.FieldRef<object, object> cardNode;

    internal static void Patch(Harmony harmony)
    {
        var sectionType = AccessTools.TypeByName(SectionType);
        var nodeType = AccessTools.TypeByName(NodeType);
        if (sectionType == null || nodeType == null) return; // Research isn't loaded
        ResearchRings.Patch(harmony, sectionType);
        ResearchCards.Patch(harmony);

        var section = AccessTools.Field(nodeType, "section");
        var level = AccessTools.Field(sectionType, "level");
        if (section == null || level == null || level.FieldType != typeof(TechLevel))
        {
            // not translated
            Log.Warning("[EraLooks] This version of UI Rethemed - Research keeps its project eras differently, so its project icon squares show the colony's pattern instead of each project's era.");
            return;
        }
        sectionOf = AccessTools.FieldRefAccess<object, object>(section);
        levelOf = AccessTools.FieldRefAccess<object, TechLevel>(level);

        var finalizer = new HarmonyMethod(typeof(ResearchEras), nameof(ScopeFinalizer));
        var byNode = new HarmonyMethod(typeof(ResearchEras), nameof(NodePrefix));
        var byTarget = new HarmonyMethod(typeof(ResearchEras), nameof(TargetPrefix));
        var byCard = new HarmonyMethod(typeof(ResearchEras), nameof(CardPrefix));
        var missed = false;

        // Each: the type, the method and the name of the parameter that holds the project. The tooltip card keeps its project in a field.
        foreach (var (type, method, parameter) in new[]
        {
            ("NodeCard", "DrawSlot", "node"),
            ("DetailsPanel", "Hero", "node"),
            ("DetailsPanel", "Unlocks", "node"),
            ("DetailsPanel", "DrawRow", "target"),
            ("QueueStrip", "Contents", "node"),
            ("SearchResults", "DrawProject", "node"),
            ("ResearchCard", "Head", null),
            ("ResearchCard", "Unlocks", null),
        })
        {
            var target = AccessTools.Method(AccessTools.TypeByName("UIRethemed.Research." + type), method);
            var prefix = parameter == "node" ? byNode : parameter == "target" ? byTarget : byCard;
            if (target == null || (parameter != null && !Array.Exists(target.GetParameters(), p => p.Name == parameter && p.ParameterType == nodeType)))
            {
                missed = true;
                continue;
            }
            if (parameter == null)
            {
                var field = AccessTools.Field(target.DeclaringType, "node");
                if (field == null || field.FieldType != nodeType)
                {
                    missed = true;
                    continue;
                }
                cardNode ??= AccessTools.FieldRefAccess<object, object>(field);
            }
            harmony.Patch(target, prefix: prefix, finalizer: finalizer);
        }
        if (missed)
            // not translated
            Log.Warning("[EraLooks] This version of UI Rethemed - Research draws its project icon squares differently, so some of them show the colony's pattern instead of each project's era.");
    }

    // The pattern set for the tech level, or null to leave the square to Research: with the setting off, for a level the
    // player keeps their own pick for, and for a level with no era look.
    internal static PatternDef PatternOf(TechLevel level)
    {
        if (EraLooksMod.Settings is not { researchEras: true }) return null;
        var name = CoreBridge.LookFor(level).pattern;
        return name == null ? null : DefDatabase<PatternDef>.GetNamedSilentFail(name);
    }

    // The pattern for a Research project node (ResearchNode), null when it has no section.
    internal static PatternDef PatternOfNode(object node)
    {
        var section = node == null ? null : sectionOf(node);
        return section == null ? null : PatternOf(levelOf(section));
    }

    private static void NodePrefix(object node, out PatternScopeToken __state) => __state = Theme.PatternScope(PatternOfNode(node));

    private static void TargetPrefix(object target, out PatternScopeToken __state) => __state = Theme.PatternScope(PatternOfNode(target));

    private static void CardPrefix(object __instance, out PatternScopeToken __state) => __state = Theme.PatternScope(PatternOfNode(cardNode(__instance)));

    private static Exception ScopeFinalizer(Exception __exception, PatternScopeToken __state)
    {
        __state.Dispose();
        return __exception;
    }
}
