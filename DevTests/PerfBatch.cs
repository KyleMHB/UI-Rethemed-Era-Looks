using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorldDevTests;

namespace EraLooks.DevTests;

// What Era Looks costs on the paths the shared perf batch does not see, as it measures ticks only. Era Looks does its work
// once a frame (CoreBridge.Update). The case states how many calls one realistic situation makes and the budget for that scale.
public class PerfBatch : Batch
{
    // One second of frames at 60 fps.
    private const int FramesPerSecond = 60;
    private const double FrameBudgetMs = 1;

    public override string Id => "eralooks-perf";
    public override int SegmentCount => 1;
    public override TimeSpan WallLimit => TimeSpan.FromMinutes(5);
    public override IReadOnlyList<PlannedCase> Plan { get; } = new[]
    {
        new PlannedCase("perf.frame-update", Levels.Mechanical),
    };

    public override IEnumerable<Wait> Segment(int index, BatchContext ctx)
    {
        var bridge = AccessTools.TypeByName("EraLooks.CoreBridge");
        var update = bridge == null ? null : AccessTools.Method(bridge, "Update");
        var c = ctx.Begin("perf.frame-update").Expect("msAtScale", "< " + FrameBudgetMs);
        if (update == null) c.Error("EraLooks.CoreBridge.Update not found");
        else
        {
            var call = (Action)Delegate.CreateDelegate(typeof(Action), update);
            var ms = PerfTiming.MsPerCall(call, calls: 2000);
            c.Observe("msPerCall", ms).Observe("scale", FramesPerSecond).Observe("msAtScale", ms * FramesPerSecond)
                .Evidence($"CoreBridge.Update: {CaseScope.Format(ms)} ms a frame, median of rounds of 2000 calls")
                .Evidence($"At {FramesPerSecond} frames (one second at 60 fps): {CaseScope.Format(ms * FramesPerSecond)} ms")
                .Check(ms * FramesPerSecond < FrameBudgetMs, $"the frame update takes {CaseScope.Format(ms * FramesPerSecond)} ms a second, over the {FrameBudgetMs} ms budget");
        }
        yield break;
    }
}
