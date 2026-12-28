using System;
using System.Collections.Generic;

namespace NFexp.Payload
{
    /// <summary>载荷清单状态（单一归属）：空 → 已装载 → 飞行中 → 已回收 / 已丢失。</summary>
    public enum PayloadManifestStatus
    {
        Empty = 0,
        Loaded = 1,
        InFlight = 2,
        Recovered = 3,
        Lost = 4
    }

    /// <summary>三类任务载荷的固定标识与试测参数（交接稿 §2.2 / §3.2）。</summary>
    public static class PayloadCatalog
    {
        public const string ScienceDefName = "DMSNF_ScienceExperimentPayload";
        public const string CommsNavDefName = "DMSNF_CommsNavPayload";
        public const string RemoteSensingDefName = "DMSNF_RemoteSensingPayload";
        public const float TrialMassKg = 100f;

        public static readonly IReadOnlyList<string> AllDefNames = new[]
        {
            ScienceDefName, CommsNavDefName, RemoteSensingDefName
        };

        public static bool IsAllowed(string? defName)
        {
            if (string.IsNullOrEmpty(defName)) return false;
            for (int i = 0; i < AllDefNames.Count; i++)
                if (AllDefNames[i] == defName) return true;
            return false;
        }

        public static string DisplayName(string? defName) => defName switch
        {
            ScienceDefName => "科学实验载荷",
            CommsNavDefName => "通导一体化载荷",
            RemoteSensingDefName => "遥感载荷",
            _ => defName ?? ""
        };
    }

    /// <summary>
    /// 清单状态迁移纯规则（无 Verse/Unity）：装入/拒绝/重复、卸下、起飞、丢失、回收的合法性与原因。
    /// 真实对象转移与存档在 CompPayloadManifest；这里钉住“唯一归属、不复制、不双装”。
    /// </summary>
    public static class PayloadRules
    {
        public static bool CanLoad(PayloadManifestStatus status, int currentCount, int maxItems, string? defName,
            IReadOnlyCollection<string>? allowed, out string reason)
        {
            reason = "";
            if (status == PayloadManifestStatus.InFlight) { reason = "载荷正在飞行中（InFlight），不能再装入。"; return false; }
            if (status == PayloadManifestStatus.Lost) { reason = "载荷清单已标记丢失（Lost），不能装入。"; return false; }
            if (status == PayloadManifestStatus.Recovered) { reason = "载荷已回收（Recovered）；如需再次任务请使用新的一件/新清单。"; return false; }
            if (string.IsNullOrEmpty(defName)) { reason = "缺少载荷定义名。"; return false; }
            bool allowedOk = false;
            if (allowed != null && allowed.Count > 0)
            {
                foreach (string a in allowed) if (a == defName) { allowedOk = true; break; }
            }
            else allowedOk = PayloadCatalog.IsAllowed(defName);
            if (!allowedOk) { reason = $"载荷类型不在允许清单内：{defName}（允许：{string.Join("、", allowed != null && allowed.Count > 0 ? allowed : PayloadCatalog.AllDefNames)}）。"; return false; }
            if (maxItems <= 0) { reason = "载荷清单容量配置无效（maxItems≤0）。"; return false; }
            if (currentCount >= maxItems) { reason = $"载荷清单已满（{currentCount}/{maxItems}）；首测一舱一件。"; return false; }
            return true;
        }

        public static bool CanUnload(PayloadManifestStatus status, int currentCount, out string reason)
        {
            reason = "";
            if (status == PayloadManifestStatus.InFlight) { reason = "载荷已随箭起飞（InFlight），不能在地面卸下。"; return false; }
            if (status == PayloadManifestStatus.Lost) { reason = "载荷已丢失（Lost），无可卸下对象。"; return false; }
            if (status == PayloadManifestStatus.Recovered) { reason = "载荷已回收（Recovered），不能重复卸下。"; return false; }
            if (currentCount <= 0) { reason = "清单为空，没有可卸下的载荷。"; return false; }
            return true;
        }

        public static bool CanTakeForLaunch(PayloadManifestStatus status, int currentCount, out string reason)
        {
            reason = "";
            if (status == PayloadManifestStatus.InFlight) { reason = "载荷已处于飞行中（InFlight），不能重复起飞转移。"; return false; }
            if (status != PayloadManifestStatus.Loaded || currentCount <= 0)
            {
                reason = "清单未装载载荷（状态=" + status + "，件数=" + currentCount + "）；无载荷不能执行科学任务。";
                return false;
            }
            return true;
        }

        public static bool CanMarkLost(PayloadManifestStatus status, int currentCount, out string reason)
        {
            reason = "";
            if (status != PayloadManifestStatus.InFlight || currentCount <= 0)
            {
                reason = "只有飞行中的载荷（InFlight 且有件）才能标记丢失；当前状态=" + status + "，件数=" + currentCount + "。";
                return false;
            }
            return true;
        }

        public static bool CanRecover(PayloadManifestStatus status, int currentCount, out string reason)
        {
            reason = "";
            if (status != PayloadManifestStatus.InFlight || currentCount <= 0)
            {
                reason = "只有飞行中的载荷（InFlight 且有件）才能回收；当前状态=" + status + "，件数=" + currentCount + "。";
                return false;
            }
            return true;
        }

        /// <summary>
        /// 下一次飞行前的复位判定（不销毁实物）：
        /// · Empty：已是空清单，无需复位（幂等成功）；
        /// · Recovered / Lost：飞行已结束，可清空残留引用并置 Empty；
        /// · Loaded：已装载荷，拒绝复位（防止误删玩家已装好的载荷）；
        /// · InFlight：飞行中，必须由调用方明确确认“本次飞行已终结”后走 ArchiveAfterFlightSettled。
        /// </summary>
        public static bool CanResetForNextFlight(PayloadManifestStatus status, out string reason)
        {
            reason = "";
            if (status == PayloadManifestStatus.Empty) { reason = "清单已为空（Empty），无需复位。"; return true; }
            if (status == PayloadManifestStatus.Recovered) { reason = "清单已回收（Recovered）：可复位为 Empty 供下一次飞行使用。"; return true; }
            if (status == PayloadManifestStatus.Lost) { reason = "清单已丢失（Lost）：可复位为 Empty 供下一次飞行使用。"; return true; }
            if (status == PayloadManifestStatus.Loaded)
            {
                reason = "清单已装载载荷（Loaded），不得复位/清除已装载荷；请先卸下或执行本次任务。";
                return false;
            }
            if (status == PayloadManifestStatus.InFlight)
            {
                reason = "清单处于飞行中（InFlight），不能直接复位；需先由调用方确认本次飞行已终结，再调用 ArchiveAfterFlightSettled。";
                return false;
            }
            reason = "未知清单状态：" + status + "，不能复位。";
            return false;
        }

        /// <summary>
        /// 飞行终结后的归档复位判定（调用方明确表示“本次飞行已终结”）：
        /// · InFlight：允许归档为 Empty（实物不销毁，任务/掉落记录由 LaunchRecord 保留）；
        /// · Empty：已为空，幂等成功；
        /// · Loaded：拒绝（已装载荷不得归档清除）；
        /// · Recovered / Lost：已由 TryResetForNextFlight 负责，归档方法拒绝并指路。
        /// </summary>
        public static bool CanArchiveAfterFlightSettled(PayloadManifestStatus status, out string reason)
        {
            reason = "";
            if (status == PayloadManifestStatus.InFlight) { reason = "飞行中（InFlight）：调用方已确认本次飞行终结，可归档复位为 Empty。"; return true; }
            if (status == PayloadManifestStatus.Empty) { reason = "清单已为空（Empty），无需归档。"; return true; }
            if (status == PayloadManifestStatus.Loaded)
            {
                reason = "清单仍装载载荷（Loaded），不能按飞行终结归档；不得清除已装载荷。";
                return false;
            }
            if (status == PayloadManifestStatus.Recovered || status == PayloadManifestStatus.Lost)
            {
                reason = $"清单状态为 {status}，请调用 TryResetForNextFlight 复位（不是飞行终结归档）。";
                return false;
            }
            reason = "未知清单状态：" + status + "，不能归档。";
            return false;
        }
    }
}
