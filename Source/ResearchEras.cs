using System;
using HarmonyLib;
using RimWorld;
using UIRethemed.Core;
using UnityEngine;
using Verse;

namespace EraLooks;

// The Research integration's entry point: it registers every hook on UI Rethemed - Research (the project icon squares here, and
// ResearchRings and ResearchCards for the rings and era cards) and holds what they share, the era look of a tech level.
// Research has no public API and its types are internal, so every hook is found by name and skipped with one warning if a
// Research update renames it (the same approach as FactionEras, docs/adr/0005). The square hooks open Core's public
// Theme.PatternScope around a method that draws a project's icon square, so only the square changes and the rest of the window
// keeps the colony's look.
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

    // What Research shows for a tech level: the era's pattern and palette accent (its green), each null to leave that part to
    // Research (the setting off, the player's own pick for the level, or a level with no era look).
    private struct EraLook
    {
        public string paletteName, patternName;
        public PatternDef pattern;
        public Color? accent;
    }

    // One per tech level, filled when asked. An entry is reused while the level's palette and pattern names are the ones it was
    // built for, so a settings or look change takes effect on the next draw without a hook for it, and nothing is looked up
    // or parsed per frame.
    private static readonly EraLook[] looks = new EraLook[8];
    private static readonly bool[] looked = new bool[8];

    private static EraLook LookOf(TechLevel level)
    {
        if (EraLooksMod.Settings is not { researchEras: true } || (int)level < 0 || (int)level >= looks.Length) return default;
        var (palette, pattern) = CoreBridge.LookFor(level);
        int i = (int)level;
        if (looked[i] && looks[i].paletteName == palette && looks[i].patternName == pattern) return looks[i];
        var def = palette == null ? null : DefDatabase<ThemePaletteDef>.GetNamedSilentFail(palette);
        Color? accent = def != null && ColorUtility.TryParseHtmlString("#" + def.green, out var parsed) ? parsed : null;
        looked[i] = true;
        return looks[i] = new EraLook
        {
            paletteName = palette,
            patternName = pattern,
            pattern = pattern == null ? null : DefDatabase<PatternDef>.GetNamedSilentFail(pattern),
            accent = accent,
        };
    }

    // The pattern set for the tech level, or null to leave the square to Research: with the setting off, for a level the
    // player keeps their own pick for, and for a level with no era look.
    internal static PatternDef PatternOf(TechLevel level) => LookOf(level).pattern;

    // The era's palette accent (its green) for a ring or card, or null to keep Research's: the setting is off, the player keeps
    // their own palette for the level, or the level has no era look.
    internal static Color? AccentOf(TechLevel level) => LookOf(level).accent;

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
