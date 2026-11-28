using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UIRethemed.Core;
using UnityEngine;
using Verse;

namespace EraLooks;

// Draws the era cards of UI Rethemed - Research (icon, era name, "x / y researched") with their era's texture, progress fill and
// accent border. Research's TreeView.DrawCard is shared by the tree view and the ring view, so one prefix covers both. The prefix
// replaces the card's draw with the same layout; for a level with no era look, a level set to the player's own pick, or with the
// setting off, it leaves the card to Research. If a Research update renames the draw, the cards keep Research's own look and the
// mod writes one warning to the log (docs/adr/0005).
internal static class ResearchCards
{
    private const string TreeViewType = "UIRethemed.Research.TreeView";
    private const string SectionType = "UIRethemed.Research.TechSection";

    // The card's progress colour: a faint base across the card, brighter on the finished part.
    private const float BaseAlpha = 0.10f;
    private const float FilledAlpha = 0.32f;
    // The texture's strength behind the text; it is full under the icon.
    private const float TextPattern = 0.10f;

    private static AccessTools.FieldRef<object, TechLevel> levelOf;
    private static AccessTools.FieldRef<object, string> nameOf;
    private static AccessTools.FieldRef<object, Texture> iconOf;
    private static Func<object, Color> colorOf;
    private static Func<object, Color> textOf;
    // Research's own card calls, kept so the card still registers for clicks and brightens on hover: Places.NoteCard(card, section)
    // and Places.CardHover(card). Each call reuses its argument array: the UI draws on one thread.
    private static FastInvokeHandler noteCard;
    private static FastInvokeHandler cardHover;
    private static readonly object[] noteArgs = new object[2];
    private static readonly object[] hoverArgs = new object[1];
    private static AccessTools.FieldRef<object, int> totalOf;
    private static AccessTools.FieldRef<object, int> finishedOf;

    internal static void Patch(Harmony harmony)
    {
        var sectionType = AccessTools.TypeByName(SectionType);
        var treeView = AccessTools.TypeByName(TreeViewType);
        if (sectionType == null) return; // Research isn't loaded
        var draw = treeView == null ? null : AccessTools.Method(treeView, "DrawCard");
        var places = AccessTools.TypeByName("UIRethemed.Research.Places");
        var note = places == null ? null : AccessTools.Method(places, "NoteCard");
        var hover = places == null ? null : AccessTools.Method(places, "CardHover");
        var level = AccessTools.Field(sectionType, "level");
        var name = AccessTools.Field(sectionType, "name");
        var icon = AccessTools.Field(sectionType, "icon");
        // The colours are fields in some Research versions and properties in others.
        colorOf = ColorReader(sectionType, "color");
        textOf = ColorReader(sectionType, "text");
        var total = AccessTools.Field(sectionType, "total");
        var finished = AccessTools.Field(sectionType, "finished");
        var args = draw?.GetParameters();
        if (draw == null || note == null || hover == null || hover.ReturnType != typeof(float) || note.GetParameters().Length != 2 || hover.GetParameters().Length != 1
            || args.Length != 3 || args[0].ParameterType != typeof(Rect) || args[1].ParameterType != sectionType || args[2].ParameterType != typeof(bool)
            || level?.FieldType != typeof(TechLevel) || name?.FieldType != typeof(string) || !typeof(Texture).IsAssignableFrom(icon?.FieldType)
            || colorOf == null || textOf == null || total?.FieldType != typeof(int) || finished?.FieldType != typeof(int))
        {
            // not translated
            Log.Warning("[EraLooks] This version of UI Rethemed - Research draws its era cards differently, so they keep Research's own look instead of showing each era.");
            return;
        }
        levelOf = AccessTools.FieldRefAccess<object, TechLevel>(level);
        nameOf = AccessTools.FieldRefAccess<object, string>(name);
        iconOf = AccessTools.FieldRefAccess<object, Texture>(icon);
        totalOf = AccessTools.FieldRefAccess<object, int>(total);
        finishedOf = AccessTools.FieldRefAccess<object, int>(finished);
        noteCard = MethodInvoker.GetHandler(note);
        cardHover = MethodInvoker.GetHandler(hover);
        harmony.Patch(draw, prefix: new HarmonyMethod(typeof(ResearchCards), nameof(DrawPrefix)));
    }

    private static Func<object, Color> ColorReader(Type type, string name)
    {
        var getter = AccessTools.PropertyGetter(type, name);
        if (getter != null && getter.ReturnType == typeof(Color))
        {
            var call = MethodInvoker.GetHandler(getter);
            return o => (Color)call(o, null);
        }
        var field = AccessTools.Field(type, name);
        if (field == null || field.FieldType != typeof(Color)) return null;
        var read = AccessTools.FieldRefAccess<object, Color>(field);
        return o => read(o);
    }

    // The card's texts for a count, kept until the language or the faint text colour changes: the count line and the tooltip, which
    // adds Research's hint line in the faint colour.
    private struct CardText
    {
        public string count, tip;
        public Color faint;
    }

    private static readonly Dictionary<(int finished, int total), CardText> texts = new Dictionary<(int, int), CardText>();
    private static LoadedLanguage textsLanguage;

    private static CardText TextFor(int finished, int total)
    {
        if (textsLanguage != LanguageDatabase.activeLanguage)
        {
            texts.Clear();
            textsLanguage = LanguageDatabase.activeLanguage;
        }
        var faint = Theme.TextFaint;
        if (texts.TryGetValue((finished, total), out var text) && text.faint == faint) return text;
        string count = CountText(finished, total);
        text = new CardText { count = count, faint = faint, tip = count + "\n\n" + ColoredText.Colorize("UIRethemedResearch_SectionCardTip".Translate().Resolve(), faint) };
        return texts[(finished, total)] = text;
    }

    // "x / y researched" with Research's own text, or "All N researched" once every project of the era is done.
    internal static string CountText(int finished, int total) =>
        total > 0 && finished >= total
            ? "EraLooksMod_AllResearched".Translate(total).Resolve()
            : "UIRethemedResearch_SectionCount".Translate(finished, total).Resolve();

    // Returns false to skip Research's own draw.
    private static bool DrawPrefix(Rect card, object section, bool small)
    {
        var level = levelOf(section);
        var pattern = ResearchEras.PatternOf(level);
        // The glow goes first: the card's own fill covers the part of it behind the card. With a level Research draws itself it still
        // glows, if the era has an accent.
        if (pattern == null)
        {
            if (Event.current.type == EventType.Repaint && ResearchGlow.IsCurrent(level) && ResearchEras.AccentOf(level) is { } own) ResearchGlow.Card(card, own);
            return true;
        }

        var accent = ResearchEras.AccentOf(level) ?? colorOf(section);
        int finished = finishedOf(section), total = totalOf(section);
        bool done = total > 0 && finished >= total;
        noteArgs[0] = card;
        noteArgs[1] = section;
        noteCard(null, noteArgs);
        hoverArgs[0] = card;
        float hover = (float)cardHover(null, hoverArgs);
        float progress = total > 0 ? Mathf.Clamp01((float)finished / total) : 0f;

        float slotSize = small ? 24f : 34f, pad = small ? 4f : 5f;
        var slot = new Rect(card.x + pad, card.y + pad, slotSize, slotSize);

        if (Event.current.type == EventType.Repaint)
        {
            if (ResearchGlow.IsCurrent(level)) ResearchGlow.Card(card, accent);
            var back = Color.Lerp(Theme.BG, Theme.BGLight, 0.5f * hover);
            Rounded.Fill(card, back);
            using (Theme.PatternScope(pattern))
                DrawTexture(card, slot.xMax + pad, accent, back);
            Rounded.Fill(card, Faces.Fade(accent, BaseAlpha));
            if (done) Rounded.Fill(card, Faces.Fade(accent, FilledAlpha));
            else if (progress > 0f)
                Rounded.Fill(new Rect(card.x, card.y, Mathf.Max(4f, Mathf.Round(card.width * progress)), card.height), Faces.Fade(accent, FilledAlpha), Corners.TopLeft | Corners.BottomLeft);
            Rounded.Border(card, Color.Lerp(accent, Color.white, 0.3f * hover));
        }

        // The slot draws its own pattern, so it needs the card's era too, or it shows the colony's.
        using (Theme.PatternScope(pattern))
            Faces.Slot(slot, accent, 0.6f);
        GUI.color = textOf(section);
        CoreWidgets.CenteredIcon(slot, iconOf(section), small ? 16f : 22f);
        GUI.color = Color.white;

        float textX = slot.xMax + 8f, right = card.xMax - 8f;
        if (done)
        {
            float check = small ? 14f : 18f;
            var box = new Rect(right - check, card.y + (card.height - check) / 2f, check, check);
            GUI.color = accent;
            Widgets.DrawTextureFitted(box, CoreWidgets.CheckTex, 1f);
            GUI.color = Color.white;
            right = box.x - 6f;
        }
        float width = right - textX;
        var shown = TextFor(finished, total);
        string count = shown.count;
        // Near white with a hint of the accent: the era's own text colour was too faint on the lighter eras' fills.
        var countColor = Color.Lerp(Color.white, accent, 0.3f);
        if (width > 0f)
        {
            if (small)
                CoreWidgets.Line(new Rect(textX, card.y, width, card.height - 2f), nameOf(section), Color.white, GameFont.Small, TextAnchor.MiddleLeft);
            else
            {
                CoreWidgets.Line(new Rect(textX, card.y + 3f, width, 22f), nameOf(section), Color.white, GameFont.Small, TextAnchor.MiddleLeft);
                CoreWidgets.Line(new Rect(textX, card.y + 23f, width, 16f), count, countColor, GameFont.Tiny, TextAnchor.MiddleLeft);
            }
        }
        CoreWidgets.Tip(card, nameOf(section), shown.tip);
        return false;
    }

    // The era texture over the whole card: full strength under the icon, fading to faint behind the text over half the card's
    // remaining width. The fade lays the card's background back over the texture along Core's smooth ramp texture; fading the
    // pattern itself (stacked layers, or Core's GradientPattern with its 6px strips) shows visible steps on a strong texture.
    private static void DrawTexture(Rect card, float strongTo, Color accent, Color back)
    {
        var inner = card.ContractedBy(1f);
        Theme.Pattern(inner, accent, false);
        var cover = Faces.Fade(back, 1f - TextPattern);
        var ramp = new Rect(strongTo, inner.y, (card.xMax - strongTo) * 0.5f, inner.height);
        GUI.color = Theme.Faded(cover);
        GUI.DrawTextureWithTexCoords(ramp, Theme.HGradientTex, Faces.RampCoords);
        GUI.color = Color.white;
        Rounded.Fill(new Rect(ramp.xMax, card.y, card.xMax - ramp.xMax, card.height), cover, Corners.TopRight | Corners.BottomRight);
    }
}
