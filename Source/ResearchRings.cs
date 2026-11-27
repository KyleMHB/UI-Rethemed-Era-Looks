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
// RingView.Patterns. While Bands runs, a postfix on TechSection's colour getter returns the accent, and a prefix on Patterns draws
// the era textures itself with Research's own PatternRing, keeping Research's zoom fade and tile-count guards; a prefix on
// RingView.BandPattern then holds Research's own band back for those sections. For a section with no era look (setting off,
// own pick, unknown level) nothing changes and Research draws its own band.
internal static class ResearchRings
{
    // How strong an era's texture is on its ring before Core's pattern strength and the zoom fade, the same whatever the era's progress.
    private const float RingAlpha = 0.1f;

    private delegate void DrawRing(Vector2 centre, float inner, float outer, Rect view, Texture2D tex, Vector2 tile, Vector2 anchor, Color color);

    private delegate float TilesIn(Vector2 centre, float inner, float outer, Rect view, Vector2 tile);

    private static DrawRing drawRing;
    private static TilesIn tilesIn;
    private static AccessTools.FieldRef<object, TechLevel> levelOf;
    private static AccessTools.FieldRef<object, float[]> innerOf;
    private static AccessTools.FieldRef<object, float[]> outerOf;
    private static Func<bool> bandPatterns;

    // True while Bands runs: a section's colour then reads as its era accent.
    private static bool inBands;

    // True while Patterns runs: RingView.BandPattern then holds Research's own band back for sections drawn here.
    private static bool inPatterns;
    private static readonly HashSet<object> drawnHere = new HashSet<object>();

    internal static void Patch(Harmony harmony, Type sectionType)
    {
        var ringView = AccessTools.TypeByName("UIRethemed.Research.RingView");
        var bands = ringView == null ? null : AccessTools.Method(ringView, "Bands");
        var patterns = ringView == null ? null : AccessTools.Method(ringView, "Patterns");
        var bandPattern = ringView == null ? null : AccessTools.Method(ringView, "BandPattern");
        var ring = AccessTools.TypeByName("UIRethemed.Research.PatternRing");
        var draw = ring == null ? null : AccessTools.Method(ring, "Draw");
        var tiles = ring == null ? null : AccessTools.Method(ring, "TilesIn");
        var result = AccessTools.TypeByName("UIRethemed.Research.RingResult");
        var level = AccessTools.Field(sectionType, "level");
        var color = AccessTools.PropertyGetter(sectionType, "color");
        var inner = result == null ? null : AccessTools.Field(result, "sectionInner");
        var outer = result == null ? null : AccessTools.Field(result, "sectionOuter");
        var settings = AccessTools.TypeByName("UIRethemed.Research.UIRethemedResearchSettings");
        var band = settings == null ? null : AccessTools.Field(settings, "bandPatterns");
        var current = AccessTools.Field(AccessTools.TypeByName("UIRethemed.Research.UIRethemedResearchMod"), "Settings");

        if (bands == null || patterns == null || bandPattern == null || draw == null || tiles == null || level == null || color == null
            || inner == null || outer == null || band == null || current == null
            || color.ReturnType != typeof(Color) || inner.FieldType != typeof(float[]) || outer.FieldType != typeof(float[])
            || draw.GetParameters().Length != 8 || tiles.GetParameters().Length != 5
            || !Array.Exists(bandPattern.GetParameters(), p => p.Name == "section") || bandPattern.ReturnType != typeof(bool))
        {
            // not translated
            Log.Warning("[EraLooks] This version of UI Rethemed - Research draws its rings differently, so its rings keep Research's own look instead of showing each era.");
            return;
        }
        drawRing = (DrawRing)draw.CreateDelegate(typeof(DrawRing));
        tilesIn = (TilesIn)tiles.CreateDelegate(typeof(TilesIn));
        levelOf = AccessTools.FieldRefAccess<object, TechLevel>(level);
        innerOf = AccessTools.FieldRefAccess<object, float[]>(inner);
        outerOf = AccessTools.FieldRefAccess<object, float[]>(outer);
        bandPatterns = () => current.GetValue(null) is { } s && (bool)band.GetValue(s);

        harmony.Patch(bands, prefix: new HarmonyMethod(typeof(ResearchRings), nameof(BandsPrefix)), postfix: new HarmonyMethod(typeof(ResearchRings), nameof(BandsPostfix)), finalizer: new HarmonyMethod(typeof(ResearchRings), nameof(BandsFinalizer)));
        harmony.Patch(color, postfix: new HarmonyMethod(typeof(ResearchRings), nameof(ColorPostfix)));
        harmony.Patch(patterns, prefix: new HarmonyMethod(typeof(ResearchRings), nameof(PatternsPrefix)), finalizer: new HarmonyMethod(typeof(ResearchRings), nameof(PatternsFinalizer)));
        harmony.Patch(bandPattern, prefix: new HarmonyMethod(typeof(ResearchRings), nameof(BandPatternPrefix)));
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

    private static void BandsPrefix() => inBands = true;

    private static Exception BandsFinalizer(Exception __exception)
    {
        inBands = false;
        return __exception;
    }

    // The current era's ring glows in its accent over what Research drew.
    private static void BandsPostfix(Rect view, object rings, IList sections, Vector2 origin, float scale)
    {
        var inners = innerOf(rings);
        var outers = outerOf(rings);
        Rounded.BeginBatch();
        try
        {
            for (int i = 0; i < sections.Count && i < outers.Length; i++)
            {
                var level = levelOf(sections[i]);
                if (!ResearchGlow.IsCurrent(level) || AccentOf(level) is not { } accent) continue;
                float inner = inners[i] * scale, outer = outers[i] * scale;
                if (Band(view, origin, inner, outer)) ResearchGlow.Ring(origin, inner, outer, accent);
            }
        }
        finally
        {
            Rounded.EndBatch();
        }
    }

    // Inside Bands a section's colour is its era accent, keeping the alpha Research gives it. TechSection.color is a property
    // that Research computes from the level, so it can't be written ahead of the call.
    private static void ColorPostfix(object __instance, ref Color __result)
    {
        if (inBands && AccentOf(levelOf(__instance)) is { } accent) __result = new Color(accent.r, accent.g, accent.b, __result.a);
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

    // Research's own band for a section whose era texture was drawn is held back: no texture, so Research draws none.
    private static bool BandPatternPrefix(object section, out Texture2D tex, out Vector2 tileSize, out float weight, ref bool __result)
    {
        tex = null;
        tileSize = default;
        weight = 0f;
        if (!inPatterns || section == null || !drawnHere.Contains(section)) return true;
        __result = false;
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
