using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UIRethemed.Core;
using UnityEngine;
using Verse;

namespace EraLooks;

// Shows each era's texture as a muted backdrop on its ring in UI Rethemed - Research's ring view, and gives the ring its fill and
// line in the era's palette accent. The rings don't show progress; the era cards do. Research's types are internal, so
// everything is found by name and a hook that can't be applied is skipped with one warning (as ResearchEras).
//
// RingView.Bands draws each ring's fill and line in the section's colour, with the textures in between through
// RingView.Patterns. A prefix on Bands lends the sections their accent colours for the call, and a prefix on Patterns draws the
// era textures itself with Research's own PatternRing, keeping Research's zoom fade and tile-count guards. For a section with
// no era look (setting off, own pick, unknown level) nothing changes and Research draws its own band.
internal static class ResearchRings
{
    // How strong an era's texture is on its ring before Core's pattern strength and the zoom fade, the same whatever the era's progress.
    private const float RingAlpha = 0.1f;

    private delegate void DrawRing(Vector2 centre, float inner, float outer, Rect view, Texture2D tex, Vector2 tile, Vector2 anchor, Color color);

    private delegate float TilesIn(Vector2 centre, float inner, float outer, Rect view, Vector2 tile);

    private static DrawRing drawRing;
    private static TilesIn tilesIn;
    private static AccessTools.FieldRef<object, TechLevel> levelOf;
    private static AccessTools.FieldRef<object, Color> colorOf;
    private static AccessTools.FieldRef<object, float[]> innerOf;
    private static AccessTools.FieldRef<object, float[]> outerOf;
    private static Func<bool> bandPatterns;

    // The sections' own colours while Bands runs, to put back afterwards.
    private static readonly List<Color> saved = new List<Color>();

    // True while Patterns runs: TechPatternDef.For then holds Research's own band back for sections drawn here.
    private static bool inPatterns;
    private static readonly HashSet<object> drawnHere = new HashSet<object>();

    internal static void Patch(Harmony harmony, Type sectionType)
    {
        var ringView = AccessTools.TypeByName("UIRethemed.Research.RingView");
        var bands = ringView == null ? null : AccessTools.Method(ringView, "Bands");
        var patterns = ringView == null ? null : AccessTools.Method(ringView, "Patterns");
        var patternDef = AccessTools.TypeByName("UIRethemed.Research.TechPatternDef");
        var patternFor = patternDef == null ? null : AccessTools.Method(patternDef, "For", new[] { sectionType });
        var ring = AccessTools.TypeByName("UIRethemed.Research.PatternRing");
        var draw = ring == null ? null : AccessTools.Method(ring, "Draw");
        var tiles = ring == null ? null : AccessTools.Method(ring, "TilesIn");
        var result = AccessTools.TypeByName("UIRethemed.Research.RingResult");
        var level = AccessTools.Field(sectionType, "level");
        var color = AccessTools.Field(sectionType, "color");
        var inner = result == null ? null : AccessTools.Field(result, "sectionInner");
        var outer = result == null ? null : AccessTools.Field(result, "sectionOuter");
        var settings = AccessTools.TypeByName("UIRethemed.Research.UIRethemedResearchSettings");
        var band = settings == null ? null : AccessTools.Field(settings, "bandPatterns");
        var current = AccessTools.Field(AccessTools.TypeByName("UIRethemed.Research.UIRethemedResearchMod"), "Settings");

        if (bands == null || patterns == null || patternFor == null || draw == null || tiles == null || level == null || color == null
            || inner == null || outer == null || band == null || current == null
            || color.FieldType != typeof(Color) || inner.FieldType != typeof(float[]) || outer.FieldType != typeof(float[])
            || draw.GetParameters().Length != 8 || tiles.GetParameters().Length != 5)
        {
            // not translated
            Log.Warning("[EraLooks] This version of UI Rethemed - Research draws its rings differently, so its rings keep Research's own look instead of showing each era.");
            return;
        }
        drawRing = (DrawRing)draw.CreateDelegate(typeof(DrawRing));
        tilesIn = (TilesIn)tiles.CreateDelegate(typeof(TilesIn));
        levelOf = AccessTools.FieldRefAccess<object, TechLevel>(level);
        colorOf = AccessTools.FieldRefAccess<object, Color>(color);
        innerOf = AccessTools.FieldRefAccess<object, float[]>(inner);
        outerOf = AccessTools.FieldRefAccess<object, float[]>(outer);
        bandPatterns = () => current.GetValue(null) is { } s && (bool)band.GetValue(s);

        harmony.Patch(bands, prefix: new HarmonyMethod(typeof(ResearchRings), nameof(BandsPrefix)), finalizer: new HarmonyMethod(typeof(ResearchRings), nameof(BandsFinalizer)));
        harmony.Patch(patterns, prefix: new HarmonyMethod(typeof(ResearchRings), nameof(PatternsPrefix)), finalizer: new HarmonyMethod(typeof(ResearchRings), nameof(PatternsFinalizer)));
        harmony.Patch(patternFor, prefix: new HarmonyMethod(typeof(ResearchRings), nameof(ForPrefix)));
    }

    // The era's palette accent (its green) for a ring, or null to keep Research's: the setting is off, the player keeps their own
    // palette for the level, or the level has no era look.
    internal static Color? AccentOf(TechLevel level)
    {
        if (EraLooksMod.Settings is not { researchEras: true }) return null;
        var name = CoreBridge.LookFor(level).palette;
        var palette = name == null ? null : DefDatabase<ThemePaletteDef>.GetNamedSilentFail(name);
        return palette != null && ColorUtility.TryParseHtmlString("#" + palette.green, out var accent) ? accent : null;
    }

    private static void BandsPrefix(IList sections)
    {
        saved.Clear();
        foreach (var section in sections)
        {
            var own = colorOf(section);
            saved.Add(own);
            if (AccentOf(levelOf(section)) is { } accent) colorOf(section) = new Color(accent.r, accent.g, accent.b, own.a);
        }
    }

    private static Exception BandsFinalizer(IList sections, Exception __exception)
    {
        for (int i = 0; i < sections.Count && i < saved.Count; i++) colorOf(sections[i]) = saved[i];
        saved.Clear();
        return __exception;
    }

    // Draws the era textures, then lets Research's Patterns run for the sections left to it.
    private static void PatternsPrefix(Rect view, object rings, IList sections, Vector2 origin, float scale)
    {
        drawnHere.Clear();
        inPatterns = true;
        if (!bandPatterns()) return;
        float zoom = 2f * scale;
        float fade = Mathf.InverseLerp(0.12f, 0.25f, zoom);
        if (fade <= 0f) return;
        var inners = innerOf(rings);
        var outers = outerOf(rings);
        for (int i = 0; i < sections.Count && i < outers.Length; i++)
        {
            var section = sections[i];
            if (AccentOf(levelOf(section)) is not { } accent || ResearchEras.PatternOf(levelOf(section)) is not { } def) continue;
            var tex = def.TexFor(Surface.Background);
            if (tex == null || !def.TilesOn(Surface.Background)) continue;
            drawnHere.Add(section);
            float inner = inners[i] * scale, outer = outers[i] * scale;
            if (!Band(view, origin, inner, outer)) continue;
            var tile = def.TileSizeFor(Surface.Background) * zoom;
            float tileFade = fade * Mathf.InverseLerp(5000f, 2500f, tilesIn(origin, inner, outer, view, tile));
            if (tileFade <= 0f) continue;
            var tint = Faces.Fade(accent, Mathf.Clamp01(RingAlpha * Theme.PatternStrength * def.weight) * tileFade);
            drawRing(origin, inner, outer, view, tex, tile, origin, tint);
        }
    }

    private static Exception PatternsFinalizer(Exception __exception)
    {
        inPatterns = false;
        drawnHere.Clear();
        return __exception;
    }

    // Research's own band for a section whose era texture was drawn is held back.
    private static bool ForPrefix(object section, ref object __result)
    {
        if (!inPatterns || section == null || !drawnHere.Contains(section)) return true;
        __result = null;
        return false;
    }

    // RingView.Band and Crosses, which take the internal RingResult and so can't be called from here: whether the ring's band
    // is on screen at all.
    private static bool Band(Rect view, Vector2 origin, float inner, float outer)
    {
        if (outer <= inner || outer > 30000f) return false;
        var nearest = new Vector2(Mathf.Clamp(origin.x, view.xMin, view.xMax), Mathf.Clamp(origin.y, view.yMin, view.yMax));
        float near = Vector2.Distance(origin, nearest);
        float far = Mathf.Max(Mathf.Max(Vector2.Distance(origin, new Vector2(view.xMin, view.yMin)), Vector2.Distance(origin, new Vector2(view.xMax, view.yMin))),
            Mathf.Max(Vector2.Distance(origin, new Vector2(view.xMin, view.yMax)), Vector2.Distance(origin, new Vector2(view.xMax, view.yMax))));
        return near <= outer && far >= inner;
    }
}
