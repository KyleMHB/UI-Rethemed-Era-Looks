using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;

namespace EraLooks;

// For the patches that find their targets by scanning another mod's assembly rather than naming each method.
internal static class ModMethods
{
    internal static IEnumerable<MethodBase> Of(Assembly assembly) =>
        AccessTools.GetTypesFromAssembly(assembly)
            .SelectMany(type => AccessTools.GetDeclaredMethods(type).Cast<MethodBase>()
                .Concat(AccessTools.GetDeclaredConstructors(type).Where(c => !c.IsStatic)))
            .Where(method => !method.IsAbstract && !method.ContainsGenericParameters);

    internal static List<(OpCode opcode, object operand)> Body(MethodBase method)
    {
        try
        {
            return PatchProcessor.ReadMethodBody(method).Select(code => (code.Key, code.Value)).ToList();
        }
        catch (Exception)
        {
            return new List<(OpCode, object)>(); // extern or bodiless
        }
    }
}
