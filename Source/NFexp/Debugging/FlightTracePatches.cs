using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using NFexp.Ground;
using NFexp.Launch;
using NFexp.Research;
using Verse;

namespace NFexp.Debugging
{
    /// <summary>追踪链自动 hook（只 patch NFexp 自己的类型，不侵入 lead 文件；不改变任何结算语义）。</summary>
    [HarmonyPatch(typeof(AerospaceProgram), nameof(AerospaceProgram.Submit))]
    public static class FlightTraceSubmitPatch
    {
        public static void Postfix(AerospaceEvent evt, ActivitySettlement __result)
        {
            try
            {
                if (evt == null || __result == null) return;
                var sb = new StringBuilder();
                if (__result.grants != null)
                    for (int i = 0; i < __result.grants.Count; i++)
                    {
                        if (i > 0) sb.Append('+');
                        sb.Append(__result.grants[i].activityDefName);
                    }
                string outcome = __result.accepted ? "accepted" : (__result.duplicate ? "duplicate" : "rejected");
                FlightTrace.Record(new FlightTraceEntry
                {
                    source = evt.debug ? "debug-submit" : "event-submit",
                    occurrence = "event-submit",
                    activity = sb.Length > 0 ? sb.ToString() : evt.eventType,
                    before = "data=" + __result.dataBefore.ToString("0.###"),
                    after = outcome + ";data=" + __result.dataAfter.ToString("0.###") + ";gain=" + __result.TotalGain.ToString("0.###"),
                    firstFailure = !__result.accepted && !__result.duplicate ? __result.rejectReason : (__result.duplicate ? "duplicate:" + __result.summary : ""),
                    debug = evt.debug,
                    note = "source=" + evt.sourceKind + ":" + evt.sourceInstanceId + ";occurrence=" + evt.occurrenceId + ";" + __result.summary
                });
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(LaunchCoordinator), nameof(LaunchCoordinator.TryBeginCountdown))]
    public static class FlightTraceBeginCountdownPatch
    {
        public static void Postfix(int orderId, bool __result)
        {
            try
            {
                FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "begin-countdown", orderId = orderId, after = __result ? "Countdown" : "rejected" });
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(AerospaceGroundService), nameof(AerospaceGroundService.AddLaunch))]
    public static class FlightTraceAddLaunchPatch
    {
        public static void Postfix(LaunchRecord record)
        {
            try
            {
                if (record == null) return;
                FlightTrace.Record(new FlightTraceEntry
                {
                    source = "launch", occurrence = "launch-record", orderId = record.orderId, craftId = record.craftId,
                    missionId = record.missionId, launchId = record.launchId, groupId = record.groupId, entityId = record.entityId,
                    payload = record.payloadDefNames != null ? string.Join(",", record.payloadDefNames) : "",
                    after = "L" + record.launchId + " " + record.status, note = "LaunchCoordinator 登记发射记录（真实起飞）"
                });
            }
            catch { }
        }
    }

    [HarmonyPatch(typeof(LaunchCoordinator), nameof(LaunchCoordinator.CancelCountdown))]
    public static class FlightTraceCancelCountdownPatch
    {
        public static void Postfix(int orderId, string reason)
        {
            try { FlightTrace.Record(new FlightTraceEntry { source = "launch", occurrence = "cancel-countdown", orderId = orderId, after = "Built", note = reason ?? "" }); }
            catch { }
        }
    }
}
