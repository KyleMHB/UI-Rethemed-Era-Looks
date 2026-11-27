using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using RimWorld;
using RimWorldDevTests;
using UIRethemed.Core;
using UnityEngine;
using Verse;

namespace EraLooks.DevTests;

// The quick checks, for every code change: no screenshots, one short batch. Most of what Era Looks does is Harmony patches
// on other mods' internals, found by name or by scanning their IL, so an LFS update can quietly turn one off; the mod then
// logs a warning and carries on. These cases fail on that, and on the behaviour each patch exists for.
// Expected behaviour: GLOSSARY.md, CHANGELOG.md (status colours, plain animal icons) and docs/adr/0003, 0005.
public class ChecksBatch : Batch
{
    private const string Owner = "kylemhb.uirethemederalooks";

    public override string Id => "eralooks-checks";
    public override int SegmentCount => 2;
    public override IReadOnlyList<PlannedCase> Plan { get; } = new[]
    {
        new PlannedCase("eralooks.defs-load", Levels.Mechanical),
        new PlannedCase("eralooks.patches-applied", Levels.Mechanical),
        new PlannedCase("eralooks.status-green", Levels.Mechanical),
        new PlannedCase("eralooks.faction-pattern", Levels.Mechanical),
        new PlannedCase("eralooks.research-pattern", Levels.Mechanical),
        new PlannedCase("eralooks.research-ring", Levels.Mechanical),
        new PlannedCase("eralooks.research-card-text", Levels.Mechanical),
        new PlannedCase("eralooks.research-glow", Levels.Mechanical),
        new PlannedCase("eralooks.reload-keeps-look", Levels.Mechanical),
    };

    public override IEnumerable<Wait> Segment(int index, BatchContext ctx)
    {
        if (index == 1)
        {
            foreach (var w in AfterReload(ctx)) yield return w;
            yield break;
        }
        TestState.Save();
        EraLooksMod.Settings.followEra = true;
        DefsLoad(ctx);
        PatchesApplied(ctx);
        foreach (var w in StatusGreen(ctx)) yield return w;
        FactionPattern(ctx);
        ResearchPattern(ctx);
        ResearchRing(ctx);
        ResearchCardText(ctx);
        ResearchGlow(ctx);

        // The load path: a save and reload with Follow the era on. A NullReferenceException in CoreBridge while a game loaded
        // went unseen until 2026-11-17 (UpdateErrors now logs it, and the run fails on it).
        TestState.Restore();
        TestState.Save();
        EraLooksMod.Settings.followEra = true;
        ctx.Remember("modErrors", CaseErrors.ModMark.ToString());
        ctx.Setup($"Reloading in {Faction.OfPlayer.def.techLevel} with Follow the era on");
        yield return Wait.Reload();
    }

    // Each era look's palette and pattern loads as an LFS Core def with its texture.
    private static void DefsLoad(BatchContext ctx)
    {
        var c = ctx.Begin("eralooks.defs-load");
        var missing = new List<string>();
        foreach (var (_, palette, pattern) in SwitchingBatch.Eras)
        {
            if (DefDatabase<ThemePaletteDef>.GetNamedSilentFail(palette) == null) missing.Add("palette " + palette);
            var def = DefDatabase<PatternDef>.GetNamedSilentFail(pattern);
            if (def == null) missing.Add("pattern " + pattern);
            else if (def.Tex == null) missing.Add($"texture {def.texPath}");
            else ctx.Setup($"{pattern}: texture {def.Tex.width}x{def.Tex.height}, tile {def.TileSize}, weight {def.weight}");
        }
        c.Check(missing.Count == 0, "missing: " + string.Join(", ", missing));
    }

    // Every patch the loaded mods allow is in place, and no "[EraLooks] ... changed" warning was logged at startup.
    private static void PatchesApplied(BatchContext ctx)
    {
        var c = ctx.Begin("eralooks.patches-applied");
        var counts = new Dictionary<string, int>();
        foreach (var method in Harmony.GetAllPatchedMethods())
        {
            var info = Harmony.GetPatchInfo(method);
            foreach (var patch in info.Prefixes.Concat(info.Postfixes).Concat(info.Transpilers).Concat(info.Finalizers))
            {
                if (patch.owner != Owner) continue;
                string key = patch.PatchMethod.DeclaringType.Name + "." + patch.PatchMethod.Name;
                counts[key] = counts.TryGetValue(key, out int n) ? n + 1 : 1;
            }
        }
        ctx.Setup("Patches: " + string.Join(", ", counts.OrderBy(p => p.Key).Select(p => $"{p.Key} x{p.Value}")));

        // Each check: the patch method, the least number of methods it should patch, and why.
        var wanted = new List<(string patch, int least, string what)>
        {
            ("CoreBridge.Update", 2, "the once-a-frame update on Root_Play and Root_Entry"),
            ("PatternScroll.Tiled", 1, "Core's Theme.Tiled"),
            ("StatusColours.Redirect", 1, "status reads of green in the UI Rethemed modules"),
        };
        // Animals' row, name, group name, card, details header and rename band.
        if (AccessTools.TypeByName("UIRethemed.Animals.AnimalTable") != null) wanted.Add(("PlainAnimals.Prefix", 6,"the animal icon and header draws"));
        if (AccessTools.TypeByName("UIRethemed.Factions.FactionsApi") != null)
        {
            wanted.Add(("FactionEras.RowPrefix", 1, "Factions' FactionRail.Row"));
            wanted.Add(("FactionEras.LitFacePostfix", 1, "Core's CoreWidgets.LitFace"));
            wanted.Add(("FactionEras.ScopePrefix", 3, "Factions' Settlements, Overview and Leader pages"));
        }
        if (AccessTools.TypeByName("UIRethemed.Research.TechSection") != null)
        {
            wanted.Add(("ResearchEras.NodePrefix", 5, "Research's node square, details hero and Unlocks, queue card and search row"));
            wanted.Add(("ResearchEras.TargetPrefix", 1, "Research's details requirement rows"));
            wanted.Add(("ResearchEras.CardPrefix", 2, "Research's tooltip card head and Unlocks"));
            wanted.Add(("ResearchRings.BandsPrefix", 1, "Research's ring view bands (marks when the accent applies)"));
            wanted.Add(("ResearchRings.BandsPostfix", 1, "Research's ring view bands (the current era's glow)"));
            wanted.Add(("ResearchRings.PatternsPrefix", 1, "Research's ring patterns (the era texture on each ring)"));
            wanted.Add(("ResearchRings.ColorPostfix", 1, "Research's section colour while the rings draw"));
            wanted.Add(("ResearchRings.BandPatternPrefix", 1, "Research's own band pattern, held back where an era texture shows"));
            wanted.Add(("ResearchCards.DrawPrefix", 1, "Research's era card (TreeView.DrawCard, shared by the tree and ring views)"));
        }
        var short_ = wanted.Where(w => (counts.TryGetValue(w.patch, out int n) ? n : 0) < w.least)
            .Select(w => $"{w.patch} patched {(counts.TryGetValue(w.patch, out int n) ? n : 0)}, expected at least {w.least} ({w.what})").ToList();

        var warnings = Log.Messages.Where(m => m.type == LogMessageType.Warning && m.text != null && m.text.StartsWith("[EraLooks]"))
            .Select(m => m.text).Distinct().ToList();
        foreach (var w in warnings) c.Evidence("warning: " + w);
        c.Check(short_.Count == 0 && warnings.Count == 0, string.Join("; ", short_.Concat(warnings)));
    }

    // Under an era palette with its own green, a status read shows Core's standard green while the accent keeps the era's.
    // Under the player's own pick, both show the theme's green.
    private static IEnumerable<Wait> StatusGreen(BatchContext ctx)
    {
        var c = ctx.Begin("eralooks.status-green");
        var status = AccessTools.PropertyGetter(AccessTools.TypeByName("EraLooks.StatusColours"), "HighlightGreen");
        var defaults = AccessTools.Field(AccessTools.TypeByName("UIRethemed.Core.ThemeLook"), "Defaults")?.GetValue(null);
        if (status == null || defaults == null || !CoreLooks.Ready)
        {
            c.Error("StatusColours.HighlightGreen, Core's ThemeLook.Defaults or its setters not found");
            yield break;
        }
        string standard = Hex(Traverse.Create(defaults).Field<Color>("HighlightGreen").Value);
        var era = SwitchingBatch.Eras.FirstOrDefault(e => CoreLooks.Green(e.look) is string g && g != standard);
        if (era.look == null)
        {
            c.SetupFailed("no era palette has a green of its own");
            yield break;
        }
        Faction.OfPlayer.def.techLevel = era.era;
        yield return Wait.Frames(5);
        string accent = Hex(Theme.HighlightGreen), shown = Hex((Color)status.Invoke(null, null));
        ctx.Setup($"{era.era} ({era.look}): accent {accent}, status green {shown}, standard {standard}");
        var wrong = new List<string>();
        if (accent == standard) wrong.Add($"{era.era}'s accent is the standard green, so the era palette didn't apply");
        if (shown != standard) wrong.Add($"{era.era} status green {shown}, expected the standard {standard}");

        EraLooksMod.Settings.followEra = false;
        CoreLooks.Apply("UIRethemedCore_Midnight", "UIRethemedCore_Grid");
        yield return Wait.Frames(5);
        string ownAccent = Hex(Theme.HighlightGreen), ownShown = Hex((Color)status.Invoke(null, null));
        ctx.Setup($"Own pick (midnight): accent {ownAccent}, status green {ownShown}");
        if (ownShown != ownAccent) wrong.Add($"own pick status green {ownShown}, expected it to pass through as {ownAccent}");
        EraLooksMod.Settings.followEra = true;
        c.Check(wrong.Count == 0, string.Join("; ", wrong));
    }

    // With Show each faction's era on, a faction's pattern is its tech level's; off, or with the player's own pick for that
    // level, it is left to Factions (null).
    private static void FactionPattern(BatchContext ctx)
    {
        var c = ctx.Begin("eralooks.faction-pattern");
        var patternOf = AccessTools.Method(AccessTools.TypeByName("EraLooks.FactionEras"), "PatternOf");
        var faction = Find.FactionManager.AllFactionsVisible.FirstOrDefault(f => !f.IsPlayer && EraLooksSettings.GroupOf(f.def.techLevel) != null);
        if (patternOf == null || faction == null)
        {
            c.SetupFailed(patternOf == null ? "FactionEras.PatternOf not found" : "no visible faction with an era");
            return;
        }
        var group = EraLooksSettings.GroupOf(faction.def.techLevel).Value;
        string Of() => (patternOf.Invoke(null, new object[] { faction }) as PatternDef)?.defName ?? "null";
        var settings = EraLooksMod.Settings;

        settings.factionEras = true;
        string on = Of();
        settings.SetPattern(group, EraLooksSettings.OwnPick);
        string own = Of();
        settings.ResetLooks();
        settings.factionEras = false;
        string off = Of();
        string want = EraLooksSettings.DefaultPattern(group);
        ctx.Setup($"{faction.Name} ({group}): on {on}, own pick {own}, off {off}");
        c.Check(on == want && own == "null" && off == "null", $"expected on {want}, own pick null, off null");
    }

    // With Era looks in the research tree on, a project's square takes its tech level's pattern; with the player's own pick for
    // that level, or the setting off, it is left to Research (null). Checked on each tech level with an era look.
    private static void ResearchPattern(BatchContext ctx)
    {
        var c = ctx.Begin("eralooks.research-pattern");
        var patternOf = AccessTools.Method(AccessTools.TypeByName("EraLooks.ResearchEras"), "PatternOf");
        if (patternOf == null || AccessTools.TypeByName("UIRethemed.Research.TechSection") == null)
        {
            c.SetupFailed(patternOf == null ? "ResearchEras.PatternOf not found" : "UI Rethemed - Research isn't loaded");
            return;
        }
        // Research lists its sections only once its window has been built, so check every level with an era look.
        var levels = Enum.GetValues(typeof(TechLevel)).Cast<TechLevel>().Where(l => EraLooksSettings.GroupOf(l) != null).ToList();
        if (levels.Count == 0)
        {
            c.SetupFailed("no tech level has an era look");
            return;
        }
        var settings = EraLooksMod.Settings;
        using var guard = new SettingsGuard();
        string Of(TechLevel level) => (patternOf.Invoke(null, new object[] { level }) as PatternDef)?.defName ?? "null";
        var wrong = new List<string>();

        settings.researchEras = true;
        foreach (var level in levels)
        {
            string want = EraLooksSettings.DefaultPattern(EraLooksSettings.GroupOf(level).Value), got = Of(level);
            if (got != want) wrong.Add($"{level} on: {got}, expected {want}");
        }
        var first = levels[0];
        var group = EraLooksSettings.GroupOf(first).Value;
        settings.SetPattern(group, EraLooksSettings.OwnPick);
        string own = Of(first);
        if (own != "null") wrong.Add($"{first} own pick: {own}, expected null");
        settings.ResetLooks();
        // A picked pattern shows in place of the era's.
        var picked = DefDatabase<PatternDef>.AllDefsListForReading.First(d => d.defName != EraLooksSettings.DefaultPattern(group));
        settings.SetPattern(group, picked.defName);
        string pick = Of(first);
        if (pick != picked.defName) wrong.Add($"{first} picked {picked.defName}: {pick}");
        settings.ResetLooks();
        settings.researchEras = false;
        string off = Of(first);
        if (off != "null") wrong.Add($"{first} off: {off}, expected null");
        settings.researchEras = true;
        ctx.Setup($"{string.Join(", ", levels)}: each level its default pattern; {first} own pick {own}, picked {pick}, off {off}");
        c.Check(wrong.Count == 0, string.Join("; ", wrong));
    }

    // A ring takes its tech level's era accent (the palette's green) and holds Research's own colour back when the setting is off or
    // the player keeps their own palette for that level. The ring's texture is ResearchPattern's pattern.
    private static void ResearchRing(BatchContext ctx)
    {
        var c = ctx.Begin("eralooks.research-ring");
        var accentOf = AccessTools.Method(AccessTools.TypeByName("EraLooks.ResearchEras"), "AccentOf");
        if (accentOf == null || AccessTools.TypeByName("UIRethemed.Research.TechSection") == null)
        {
            c.SetupFailed(accentOf == null ? "ResearchEras.AccentOf not found" : "UI Rethemed - Research isn't loaded");
            return;
        }
        var levels = Enum.GetValues(typeof(TechLevel)).Cast<TechLevel>().Where(l => EraLooksSettings.GroupOf(l) != null).ToList();
        if (levels.Count == 0)
        {
            c.SetupFailed("no tech level has an era look");
            return;
        }
        var settings = EraLooksMod.Settings;
        using var guard = new SettingsGuard();
        string Of(TechLevel level) => accentOf.Invoke(null, new object[] { level }) is Color color ? Hex(color) : "null";
        string Green(EraGroup group)
        {
            var palette = DefDatabase<ThemePaletteDef>.GetNamed(EraLooksSettings.DefaultPalette(group));
            return ColorUtility.TryParseHtmlString("#" + palette.green, out var color) ? Hex(color) : "unparsed " + palette.green;
        }
        var wrong = new List<string>();

        settings.researchEras = true;
        foreach (var level in levels)
        {
            string want = Green(EraLooksSettings.GroupOf(level).Value), got = Of(level);
            if (got != want) wrong.Add($"{level} on: {got}, expected {want}");
        }
        var first = levels[0];
        var group = EraLooksSettings.GroupOf(first).Value;
        settings.SetPalette(group, EraLooksSettings.OwnPick);
        string own = Of(first);
        if (own != "null") wrong.Add($"{first} own palette: {own}, expected null");
        // A picked palette's own green shows.
        var picked = DefDatabase<ThemePaletteDef>.AllDefsListForReading.First(d => d.defName != EraLooksSettings.DefaultPalette(group) && ColorUtility.TryParseHtmlString("#" + d.green, out _));
        settings.SetPalette(group, picked.defName);
        string pick = Of(first);
        ColorUtility.TryParseHtmlString("#" + picked.green, out var pickedGreen);
        if (pick != Hex(pickedGreen)) wrong.Add($"{first} picked {picked.defName}: {pick}, expected {Hex(pickedGreen)}");
        settings.ResetLooks();
        settings.researchEras = false;
        string off = Of(first);
        if (off != "null") wrong.Add($"{first} off: {off}, expected null");
        settings.researchEras = true;
        ctx.Setup($"{string.Join(", ", levels.Select(l => $"{l} {Of(l)}"))}; {first} own palette {own}, picked {pick}, off {off}");
        c.Check(wrong.Count == 0, string.Join("; ", wrong));
    }

    // An era card counts "x / y researched" until every project is done, then "All N researched".
    private static void ResearchCardText(BatchContext ctx)
    {
        var c = ctx.Begin("eralooks.research-card-text");
        var textOf = AccessTools.Method(AccessTools.TypeByName("EraLooks.ResearchCards"), "CountText");
        if (textOf == null || AccessTools.TypeByName("UIRethemed.Research.TechSection") == null)
        {
            c.SetupFailed(textOf == null ? "ResearchCards.CountText not found" : "UI Rethemed - Research isn't loaded");
            return;
        }
        string Of(int finished, int total) => (string)textOf.Invoke(null, new object[] { finished, total });
        string partial = Of(72, 117), done = Of(22, 22), none = Of(0, 309);
        ctx.Setup($"72/117: \"{partial}\"; 22/22: \"{done}\"; 0/309: \"{none}\"");
        var wrong = new List<string>();
        if (!partial.Contains("72") || !partial.Contains("117")) wrong.Add($"unfinished era shows \"{partial}\"");
        if (!done.Contains("22") || done.Contains("/")) wrong.Add($"finished era shows \"{done}\", expected All 22 researched");
        if (!none.Contains("309")) wrong.Add($"empty era shows \"{none}\"");
        c.Check(wrong.Count == 0, string.Join("; ", wrong));
    }

    // Only the colony's era is the current one, and follows it as the era changes; the setting off leaves none. The glow breathes
    // while Core's animations are on and holds still while they are off.
    private static void ResearchGlow(BatchContext ctx)
    {
        var c = ctx.Begin("eralooks.research-glow");
        var type = AccessTools.TypeByName("EraLooks.ResearchGlow");
        var isCurrent = type == null ? null : AccessTools.Method(type, "IsCurrent");
        var strength = type == null ? null : AccessTools.Method(type, "Strength");
        if (isCurrent == null || strength == null || AccessTools.TypeByName("UIRethemed.Research.TechSection") == null)
        {
            c.SetupFailed(isCurrent == null || strength == null ? "ResearchGlow.IsCurrent or Strength not found" : "UI Rethemed - Research isn't loaded");
            return;
        }
        bool Current(TechLevel level) => (bool)isCurrent.Invoke(null, new object[] { level });
        float Strength(float time) => (float)strength.Invoke(null, new object[] { time });
        var levels = Enum.GetValues(typeof(TechLevel)).Cast<TechLevel>().Where(l => EraLooksSettings.GroupOf(l) != null).ToList();
        if (levels.Count == 0)
        {
            c.SetupFailed("no tech level has an era look");
            return;
        }
        var settings = EraLooksMod.Settings;
        var core = UIRethemedCoreMod.Settings;
        bool animations = core.animations;
        using var guard = new SettingsGuard();
        var wrong = new List<string>();

        settings.researchEras = true;
        foreach (var era in levels)
        {
            Faction.OfPlayer.def.techLevel = era;
            var lit = levels.Where(Current).ToList();
            if (lit.Count != 1 || lit[0] != era) wrong.Add($"colony in {era}: glowing {(lit.Count == 0 ? "none" : string.Join("+", lit))}");
        }
        settings.researchEras = false;
        if (levels.Any(Current)) wrong.Add("setting off: an era still glows");
        settings.researchEras = true;

        float movingA, movingB, stillA, stillB;
        try
        {
            core.animations = true;
            movingA = Strength(0f);
            movingB = Strength(1f);
            core.animations = false;
            stillA = Strength(0f);
            stillB = Strength(1f);
        }
        finally
        {
            core.animations = animations;
        }
        if (Mathf.Approximately(movingA, movingB)) wrong.Add($"animations on: strength stays {movingA}");
        if (!Mathf.Approximately(stillA, stillB)) wrong.Add($"animations off: strength moves {stillA} to {stillB}");
        ctx.Setup($"One era glows per colony era over {levels.Count} levels; animations on {movingA:0.00}/{movingB:0.00}, off {stillA:0.00}/{stillB:0.00}");
        c.Check(wrong.Count == 0, string.Join("; ", wrong));
    }

    private static IEnumerable<Wait> AfterReload(BatchContext ctx)
    {
        var c = ctx.Begin("eralooks.reload-keeps-look");
        yield return Wait.Frames(10);
        var era = Faction.OfPlayer.def.techLevel;
        var group = EraLooksSettings.GroupOf(era);
        string want = group == null ? null : EraLooksSettings.DefaultPattern(group.Value);
        string shown = Theme.CurrentPatternDef?.defName;
        long before = long.Parse(ctx.Recall("modErrors") ?? "0"), errors = CaseErrors.ModMark - before;
        ctx.Setup($"After reload in {era}: pattern {shown}, palette {EraLooksMod.ShownLook ?? "own pick"}, {errors} Era Looks errors while loading");
        c.Check(shown == want && errors == 0, $"expected pattern {want} and no Era Looks errors");
        TestState.Restore();
    }

    // Puts back what the Research cases change: the research setting, every era's palette and pattern pick, and the colony's tech
    // level, so a later case, or the player's own settings after a run, don't see them.
    private sealed class SettingsGuard : IDisposable
    {
        private readonly bool researchEras = EraLooksMod.Settings.researchEras;
        private readonly TechLevel era = Faction.OfPlayer.def.techLevel;
        private readonly EraLooks.EraGroup[] groups = (EraLooks.EraGroup[])Enum.GetValues(typeof(EraLooks.EraGroup));
        private readonly string[] palettes, patterns;

        internal SettingsGuard()
        {
            palettes = groups.Select(g => EraLooksMod.Settings.PaletteFor(g)).ToArray();
            patterns = groups.Select(g => EraLooksMod.Settings.PatternFor(g)).ToArray();
        }

        public void Dispose()
        {
            var settings = EraLooksMod.Settings;
            settings.researchEras = researchEras;
            Faction.OfPlayer.def.techLevel = era;
            for (int i = 0; i < groups.Length; i++)
            {
                settings.SetPalette(groups[i], palettes[i]);
                settings.SetPattern(groups[i], patterns[i]);
            }
        }
    }

    private static string Hex(Color c) => ColorUtility.ToHtmlStringRGB(c);
}
