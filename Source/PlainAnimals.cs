using System;
using System.Linq;
using HarmonyLib;
using UIRethemed.Core;
using Verse;

namespace EraLooks;

// Animals have no era, so an era pattern behind an animal's icon or details header reads as if they did. UI Rethemed -
// Animals draws through Core, so the methods that draw an animal's row, name, card, group name or details header run inside
// Core's plain pattern scope. Their icon boxes then show no pattern. The band behind the details header opens its own scope
// with Animals' details-header pattern, which Patches/Animals.xml makes plain by default; a player's own pick still wins.
internal static class PlainAnimals
{
    // Found by name and by taking an animal (or its group, species or pawn), so a renamed helper still matches.
    private static readonly string[] AnimalDraws = { "NameCell", "AnimalRow", "GroupName", "Card", "Header" };
    private static readonly string[] AnimalTypes = { "Animal", "AnimalGroup", "Species", "Pawn" };
    // The rename window's band shows the animal's portrait but takes only its rect.
    private const string RenameBand = "UIRethemed.Animals.RenameWindow:Band";

    private static PatternDef plain;

    // From the mod constructor, so the def is looked up at the first draw.
    internal static void Patch(Harmony harmony)
    {
        var anchor = AccessTools.TypeByName("UIRethemed.Animals.AnimalTable");
        if (anchor == null) return; // Animals isn't loaded
        var prefix = new HarmonyMethod(typeof(PlainAnimals), nameof(Prefix));
        var finalizer = new HarmonyMethod(typeof(PlainAnimals), nameof(Finalizer));
        int patched = 0;
        foreach (var method in ModMethods.Of(anchor.Assembly))
        {
            bool draw = AnimalDraws.Contains(method.Name) && method.GetParameters().Any(p => AnimalTypes.Contains(p.ParameterType.Name));
            if (!draw && method != AccessTools.Method(RenameBand)) continue;
            harmony.Patch(method, prefix: prefix, finalizer: finalizer);
            patched++;
        }
        if (patched == 0)
            // not translated
            Log.Warning("[EraLooks] UI Rethemed - Animals changed how it draws animals, so their icons may show the era's pattern.");
    }

    private static void Prefix(out PatternScopeToken __state)
    {
        plain ??= DefDatabase<PatternDef>.GetNamedSilentFail("UIRethemedCore_Plain");
        __state = Theme.PatternScope(plain);
    }

    private static Exception Finalizer(Exception __exception, PatternScopeToken __state)
    {
        __state.Dispose();
        return __exception;
    }
}
