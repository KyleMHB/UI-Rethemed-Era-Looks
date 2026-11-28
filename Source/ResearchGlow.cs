using RimWorld;
using UIRethemed.Core;
using UnityEngine;
using Verse;

namespace EraLooks;

// The colony's current era glows in UI Rethemed - Research's window: its ring and its era card. The era is the one Era Looks
// uses for the rest of the UI (CoreBridge.ColonyEra), and it is read on every draw, so the glow follows an era change on its own.
// The glow breathes slowly while Core's animations are on and stays still while they are off (Core's ThemeMotion.On).
// ResearchRings and ResearchCards draw it; this holds what they share.
internal static class ResearchGlow
{
    // Seconds for one full breath.
    private const float Period = 4f;

    // The glow's strength at rest, and how far it swings either side while animations are on.
    private const float Rest = 0.7f;
    private const float Swing = 0.3f;

    // How far the glow reaches past the ring's edge or the card's, in UI pixels, and its strongest alpha.
    // Kept small so the glow marks the era without washing over the ring's texture and nodes.
    internal const float Reach = 12f;
    internal const float MaxAlpha = 0.3f;

    // Whether this level is the colony's era and the setting is on.
    internal static bool IsCurrent(TechLevel level) =>
        EraLooksMod.Settings is { researchEras: true } && CoreBridge.ColonyEra() == level;

    // How far the pulse swings: none with Core's animations off.
    internal static float Amplitude => ThemeMotion.On ? Swing : 0f;

    // The glow's strength, 0 to 1, at a moment in seconds.
    internal static float Strength(float time) => Rest + Amplitude * Mathf.Sin(time * Mathf.PI * 2f / Period);

    internal static float Alpha => MaxAlpha * Strength(ThemeMotion.Now);

    // The glow outside a card, in the accent. Drawn before the card's own fill, which covers the part of it behind the card.
    internal static void Card(Rect card, Color accent) => Rounded.Glow(card, Faces.Fade(accent, Alpha * 0.6f), Reach);

    // The glow around a ring band, drawn as faded strokes inward from the band's outer edge and outward from its inner one, so it
    // stays inside the band and doesn't tint the neighbouring rings. It reaches no further than half the band's width. Call
    // inside a Rounded batch.
    internal static void Ring(Vector2 centre, float inner, float outer, Color accent)
    {
        const int steps = 10;
        float reach = Mathf.Min(Reach, (outer - Mathf.Max(inner, 0f)) / 2f);
        if (reach <= 0f) return;
        float width = reach / steps, alpha = Alpha;
        for (int i = 0; i < steps; i++)
        {
            float fall = 1f - (float)i / steps;
            var color = Faces.Fade(accent, alpha * fall * fall);
            Rounded.Circle(centre, outer - i * width, color, width);
            // The innermost ring is a solid disc: it has no inner edge.
            if (inner > 0.5f) Rounded.Circle(centre, inner + (i + 1) * width, color, width);
        }
    }
}
