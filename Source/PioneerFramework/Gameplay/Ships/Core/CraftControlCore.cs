using System;
using System.Collections.Generic;
using System.Text;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 通信联系状态（阶段二 S07「通信、控制与废弃物」）。
    /// · Unknown = 尚未评估/无记录（默认；不等于失联）；
    /// · InContact = 当前有可用联系；
    /// · Lost = 已失联（外部信号不可用）。
    /// 失联只影响“远程指令”判权：不删除航天器、不停用其存在、不锁本地 Map/原版活动、不自动触发清理。
    /// </summary>
    public enum CraftContactState
    {
        Unknown = 0,
        InContact = 1,
        Lost = 2
    }

    /// <summary>控制通道。本地直接操纵、远程指令、自主执行分别判权；本地不依赖外部信号。</summary>
    public enum CraftControlChannel
    {
        Local = 0,
        Remote = 1,
        Autonomous = 2
    }

    /// <summary>
    /// 四个可分别判定的控制/信息面（“信息/追踪、远程指令、直接操纵、自主执行”）。
    /// 一个航天器可以同时具备其中若干项，也可以全部不允许；彼此不自动连带。
    /// </summary>
    [Flags]
    public enum CraftControlAspects
    {
        None = 0,
        /// <summary>信息/追踪：需要 Communication 能力与策略允许；失联不自动移除追踪（仍可按最后已知/记录追踪）。</summary>
        Tracking = 1 << 0,
        /// <summary>远程指令：需要 RemoteControl + Communication 能力、联系状态 InContact、策略允许。</summary>
        RemoteCommand = 1 << 1,
        /// <summary>直接操纵：本地 Map 内活动/指挥/船载设备操船；不读联系状态、不受远程/自主策略限制。</summary>
        LocalManipulation = 1 << 2,
        /// <summary>自主执行：需要 Autonomous 能力与策略允许；失联时船载自主程序仍可继续。</summary>
        AutonomousExecution = 1 << 3
    }

    /// <summary>控制/通信阶段。子模组可按阶段给不同的远程/自主/追踪要求（例：对接阶段禁止远程指令）。</summary>
    public enum CraftControlPhase
    {
        General = 0,
        PreLaunch = 1,
        Launch = 2,
        InFlight = 3,
        Rendezvous = 4,
        Docking = 5,
        Landing = 6,
        Recovery = 7,
        OrbitOperations = 8,
        OrbitalEngineering = 9,
        Autonomous = 10
    }

    /// <summary>单个控制面的判权结果：是否允许 + 可读原因 + 缺失能力 + 上下文（联系状态/阶段）。</summary>
    public sealed class CraftControlDecision
    {
        public bool allowed;
        public string code = "";
        public string summary = "";
        public List<string> reasons = new();
        public CraftCapabilities missingCapabilities;
        public CraftContactState contact = CraftContactState.Unknown;
        public CraftControlPhase phase = CraftControlPhase.General;

        public bool Denied => !allowed;

        public static CraftControlDecision Allow(string code, string summary)
            => new() { allowed = true, code = string.IsNullOrEmpty(code) ? "allowed" : code, summary = summary ?? "" };

        public static CraftControlDecision Deny(string code, string summary, params string[] reasons)
        {
            var decision = new CraftControlDecision
            {
                allowed = false,
                code = string.IsNullOrEmpty(code) ? "denied" : code,
                summary = summary ?? ""
            };
            if (reasons != null)
            {
                for (int i = 0; i < reasons.Length; i++)
                    if (!string.IsNullOrWhiteSpace(reasons[i])) decision.reasons.Add(reasons[i]);
            }
            if (decision.reasons.Count > 0 && string.IsNullOrEmpty(decision.summary))
                decision.summary = string.Join("；", decision.reasons);
            if (string.IsNullOrEmpty(decision.summary)) decision.summary = "不允许。";
            return decision;
        }

        public override string ToString() => (allowed ? "允许：" : "拒绝：") + summary;
    }

    /// <summary>
    /// 一次判权的纯核输入（不引用 Verse/Unity；运行时由 CraftControlService 从 CraftRecord、
    /// CraftCapabilityService、持久联系状态、本地地图/设备与已注册策略汇总）。
    /// 本地判权（localMapAccess/localCommand/localSteering）只读本地存在与本地设备，绝不读联系状态与策略字段。
    /// </summary>
    public sealed class CraftControlFacts
    {
        public int craftId = -1;
        public bool exists = true;
        public CraftKind kind = CraftKind.Ship;
        public CraftState state = CraftState.Ready;
        public bool playerOwned = true;

        /// <summary>船籍绑定独立 Map（mapId ≥ 0）→ 本地存在。</summary>
        public bool hasLocalMap;
        /// <summary>本地 Map 入口是否开放（默认 true；不得因失联/远程策略关闭）。</summary>
        public bool localMapAccessible = true;
        /// <summary>本地是否有实际乘员/殖民者（仅用于说明；本地活动判权不依赖此标志）。</summary>
        public bool hasCrew;
        /// <summary>是否存在可用船载操船手段（完好操舵台/子模组声明/实际机动能力 Mobility）。</summary>
        public bool hasLocalSteering;

        public CraftCapabilities capabilities = CraftCapabilities.None;
        public CraftContactState contact = CraftContactState.Unknown;
        public CraftControlPhase phase = CraftControlPhase.General;

        // 策略聚合（运行时合并所有已注册策略；只收紧远程/自主/追踪；本地判权绝不读取这些字段）
        public bool trackingPolicyAllowed = true;
        public bool remotePolicyAllowed = true;
        public bool autonomousPolicyAllowed = true;
        public List<string> trackingPolicyReasons = new();
        public List<string> remotePolicyReasons = new();
        public List<string> autonomousPolicyReasons = new();

        public List<string> notes = new();
    }

    /// <summary>一次完整判权报告：四个面 + 本地细分（Map 访问/本地指挥/本地操船）+ 联系与能力快照。</summary>
    public sealed class CraftControlAuthority
    {
        public int craftId = -1;
        public CraftContactState contact = CraftContactState.Unknown;
        public CraftCapabilities capabilities = CraftCapabilities.None;
        public CraftControlPhase phase = CraftControlPhase.General;
        public bool playerOwned;
        public bool hasLocalMap;
        public bool hasCrew;
        public bool hasLocalSteering;

        /// <summary>信息/追踪（Communication）。</summary>
        public CraftControlDecision tracking = new();
        /// <summary>远程指令（RemoteControl + Communication + 在联 + 策略）。</summary>
        public CraftControlDecision remoteCommand = new();
        /// <summary>自主执行（Autonomous + 策略；失联不阻止）。</summary>
        public CraftControlDecision autonomousExecution = new();
        /// <summary>本地操纵总览（本地 Map 内的活动/指挥；不依赖外部信号）。</summary>
        public CraftControlDecision localManipulation = new();
        /// <summary>本地 Map 是否可进入（CanAccessLocalMap）。</summary>
        public CraftControlDecision localMapAccess = new();
        /// <summary>本地指挥（CommandLocal：船员活动/指挥殖民者）。</summary>
        public CraftControlDecision localCommand = new();
        /// <summary>本地操船（SteerLocal：通过可用船载设备）。</summary>
        public CraftControlDecision localSteering = new();

        public List<string> notes = new();

        public bool CanTrack => tracking.allowed;
        public bool CanIssueRemote => remoteCommand.allowed;
        public bool CanExecuteAutonomous => autonomousExecution.allowed;
        public bool CanAccessLocalMap => localMapAccess.allowed;
        public bool CanCommandLocal => localCommand.allowed;
        public bool CanSteerLocal => localSteering.allowed;

        public CraftControlAspects AllowedAspects
        {
            get
            {
                CraftControlAspects aspects = CraftControlAspects.None;
                if (tracking.allowed) aspects |= CraftControlAspects.Tracking;
                if (remoteCommand.allowed) aspects |= CraftControlAspects.RemoteCommand;
                if (localManipulation.allowed) aspects |= CraftControlAspects.LocalManipulation;
                if (autonomousExecution.allowed) aspects |= CraftControlAspects.AutonomousExecution;
                return aspects;
            }
        }

        public string Describe()
        {
            var sb = new StringBuilder();
            sb.Append($"航天器 #{craftId}｜联系：{CraftControlRules.DescribeContact(contact)}｜能力：{CraftCapabilityRules.Describe(capabilities)}｜阶段：{phase}\n");
            sb.Append("  · 信息/追踪：" + tracking.summary + "\n");
            sb.Append("  · 远程指令：" + remoteCommand.summary + "\n");
            sb.Append("  · 直接操纵：" + localManipulation.summary + "\n");
            sb.Append("    - 本地 Map 访问：" + localMapAccess.summary + "\n");
            sb.Append("    - 本地指挥（船员/殖民者）：" + localCommand.summary + "\n");
            sb.Append("    - 本地操船（船载设备）：" + localSteering.summary + "\n");
            sb.Append("  · 自主执行：" + autonomousExecution.summary);
            if (notes.Count > 0) sb.Append("\n  说明：" + string.Join("；", notes));
            return sb.ToString();
        }
    }

    /// <summary>状态变更类操作的结果（设置联系状态/子模组策略登记等）：成功与可读原因，不向玩家抛异常。</summary>
    public sealed class CraftControlResult
    {
        public bool success;
        public string code = "";
        public string message = "";

        public static CraftControlResult Ok(string message, string code = "ok")
            => new() { success = true, code = code ?? "ok", message = message ?? "" };

        public static CraftControlResult Fail(string code, string message)
            => new() { success = false, code = string.IsNullOrEmpty(code) ? "failed" : code, message = message ?? "" };
    }

    /// <summary>
    /// 控制/通信判权纯规则（阶段二 S07）。四类判定严格分开：
    /// · 信息/追踪：Communication 能力 + 策略；联系状态 Lost 不自动取消追踪；
    /// · 远程指令：玩家所属 + RemoteControl + Communication + InContact + 策略；
    /// · 自主执行：玩家所属 + Autonomous + 策略；失联不阻止船载自主程序；
    /// · 直接操纵：本地 Map 存在且可进入（+ 操船需本地设备）；绝不读联系状态与远程/自主策略。
    /// 这里不做任何销毁/停用，也不修改原版 Pawn/地图权限。
    /// </summary>
    public static class CraftControlRules
    {
        /// <summary>综合评估四个面与本地细分。</summary>
        public static CraftControlAuthority Evaluate(CraftControlFacts? facts)
        {
            var authority = new CraftControlAuthority();
            if (facts == null)
            {
                CraftControlDecision none = CraftControlDecision.Deny("no-facts", "缺少判权输入。", "没有可用的控制判权输入。");
                authority.tracking = none;
                authority.remoteCommand = none;
                authority.autonomousExecution = none;
                authority.localManipulation = none;
                authority.localMapAccess = none;
                authority.localCommand = none;
                authority.localSteering = none;
                return authority;
            }

            authority.craftId = facts.craftId;
            authority.contact = facts.contact;
            authority.capabilities = facts.capabilities;
            authority.phase = facts.phase;
            authority.playerOwned = facts.playerOwned;
            authority.hasLocalMap = facts.hasLocalMap;
            authority.hasCrew = facts.hasCrew;
            authority.hasLocalSteering = facts.hasLocalSteering;
            if (facts.notes != null) authority.notes.AddRange(facts.notes);

            authority.tracking = EvaluateTracking(facts);
            authority.remoteCommand = EvaluateRemote(facts);
            authority.autonomousExecution = EvaluateAutonomous(facts);
            authority.localMapAccess = EvaluateLocalMap(facts);
            authority.localCommand = EvaluateLocalCommand(facts);
            authority.localSteering = EvaluateLocalSteering(facts);

            if (authority.localMapAccess.allowed)
            {
                authority.localManipulation = CraftControlDecision.Allow("local-manipulation",
                    "本地操纵可用：可进入本船 Map、指挥船员/殖民者、开展原版活动（不依赖外部通信与远程/自主策略）；" +
                    "本地操船：" + authority.localSteering.summary);
            }
            else
            {
                authority.localManipulation = CraftControlDecision.Deny("local-manipulation-denied", "",
                    authority.localMapAccess.reasons.ToArray());
            }
            authority.localManipulation.contact = facts.contact;
            authority.localManipulation.phase = facts.phase;
            return authority;
        }

        /// <summary>信息/追踪：Communication 能力 + 策略；失联不自动取消追踪。</summary>
        public static CraftControlDecision EvaluateTracking(CraftControlFacts facts)
        {
            var reasons = new List<string>();
            CraftCapabilities missing = CraftCapabilities.None;
            if (!AppendEntityReasons(facts, reasons))
                return Build(reasons, missing, facts, "tracking-denied", "");
            if (facts.state == CraftState.Designing) reasons.Add("尚未形成实体（Designing），无法追踪。");
            if (!facts.trackingPolicyAllowed)
                AppendPolicyReasons(facts.trackingPolicyReasons, reasons, "通信/追踪策略禁止当前阶段追踪。");
            if (!Has(facts.capabilities, CraftCapabilities.Communication))
            {
                reasons.Add("缺少能力：通信（信息/追踪需要 Communication 能力）。");
                missing |= CraftCapabilities.Communication;
            }
            return reasons.Count == 0
                ? Build(reasons, missing, facts, "tracking-allowed",
                    $"可追踪（通信能力可用；联系状态：{DescribeContact(facts.contact)}；失联不自动移除追踪记录，也不删除航天器）。")
                : Build(reasons, missing, facts, "tracking-denied", "");
        }

        /// <summary>远程指令：玩家所属 + RemoteControl + Communication + InContact + 策略。</summary>
        public static CraftControlDecision EvaluateRemote(CraftControlFacts facts)
        {
            var reasons = new List<string>();
            CraftCapabilities missing = CraftCapabilities.None;
            if (!AppendEntityReasons(facts, reasons))
                return Build(reasons, missing, facts, "remote-denied", "");
            if (facts.state == CraftState.Designing) reasons.Add("尚未完工/尚未形成实体（Designing），不能接受远程指令。");
            if (!facts.playerOwned) reasons.Add("非玩家所属航天器，玩家无权下达远程指令。");
            if (!facts.remotePolicyAllowed)
                AppendPolicyReasons(facts.remotePolicyReasons, reasons, "控制/通信策略限制了当前阶段的远程指令。");
            CraftCapabilities required = CraftCapabilities.RemoteControl | CraftCapabilities.Communication;
            missing = CraftCapabilityRules.Missing(facts.capabilities, required);
            if (missing != CraftCapabilities.None)
                reasons.Add("缺少能力：" + CraftCapabilityRules.Describe(missing) + "（远程指令需要 RemoteControl 与 Communication）。");
            switch (facts.contact)
            {
                case CraftContactState.Lost:
                    reasons.Add("已失联（Lost）：无法下达远程指令（失联不删除/不停用航天器，本地操作不受影响）。");
                    break;
                case CraftContactState.Unknown:
                    reasons.Add("联系状态未知（Unknown）：未确认在联，不能下达远程指令。");
                    break;
            }
            return reasons.Count == 0
                ? Build(reasons, missing, facts, "remote-allowed",
                    $"可下达远程指令（在联；阶段：{facts.phase}；能力与策略满足）。")
                : Build(reasons, missing, facts, "remote-denied", "");
        }

        /// <summary>自主执行：玩家所属 + Autonomous + 策略；联系状态不参与（失联不阻止船载自主程序）。</summary>
        public static CraftControlDecision EvaluateAutonomous(CraftControlFacts facts)
        {
            var reasons = new List<string>();
            CraftCapabilities missing = CraftCapabilities.None;
            if (!AppendEntityReasons(facts, reasons))
                return Build(reasons, missing, facts, "autonomous-denied", "");
            if (facts.state == CraftState.Designing) reasons.Add("尚未完工/尚未形成实体（Designing），不能执行自主程序。");
            if (!facts.playerOwned) reasons.Add("非玩家所属航天器，玩家不能以其名义启用自主执行。");
            if (!facts.autonomousPolicyAllowed)
                AppendPolicyReasons(facts.autonomousPolicyReasons, reasons, "策略不允许当前阶段自主执行。");
            missing = CraftCapabilityRules.Missing(facts.capabilities, CraftCapabilities.Autonomous);
            if (missing != CraftCapabilities.None)
                reasons.Add("缺少能力：" + CraftCapabilityRules.Describe(missing) + "（自主执行需要 Autonomous）。");
            return reasons.Count == 0
                ? Build(reasons, missing, facts, "autonomous-allowed",
                    $"可自主执行（联系状态：{DescribeContact(facts.contact)}；失联不影响船载自主程序）。")
                : Build(reasons, missing, facts, "autonomous-denied", "");
        }

        /// <summary>本地 Map 访问：只读本地存在与归属；不读联系状态、不读任何远程/自主/追踪策略。</summary>
        public static CraftControlDecision EvaluateLocalMap(CraftControlFacts facts)
        {
            var reasons = new List<string>();
            if (!facts.exists)
            {
                reasons.Add($"航天器 #{facts.craftId} 不存在。");
                return Build(reasons, CraftCapabilities.None, facts, "local-map-denied", "");
            }
            if (facts.state == CraftState.Destroyed)
            {
                reasons.Add($"航天器 #{facts.craftId} 已销毁，本地 Map 不再可用。");
                return Build(reasons, CraftCapabilities.None, facts, "local-map-denied", "");
            }
            if (facts.state == CraftState.Merged)
            {
                reasons.Add($"航天器 #{facts.craftId} 已永久并入其他航天器，不再拥有独立本地 Map。");
                return Build(reasons, CraftCapabilities.None, facts, "local-map-denied", "");
            }
            if (!facts.playerOwned) reasons.Add("非玩家所属航天器，玩家不能进入其本地 Map。");
            if (!facts.hasLocalMap) reasons.Add("该航天器没有独立 Map（无图载荷/无图编队），本地不存在。");
            if (!facts.localMapAccessible) reasons.Add("本船本地 Map 当前不可进入。");
            return reasons.Count == 0
                ? Build(reasons, CraftCapabilities.None, facts, "local-map-allowed",
                    $"本地 Map 可进入（不依赖外部通信/远程/自主策略；联系状态：{DescribeContact(facts.contact)}，失联不锁本地 Map）。")
                : Build(reasons, CraftCapabilities.None, facts, "local-map-denied", "");
        }

        /// <summary>本地指挥（CommandLocal）：本地船员活动、指挥殖民者；仅取决于本地 Map，不依赖外部信号。</summary>
        public static CraftControlDecision EvaluateLocalCommand(CraftControlFacts facts)
        {
            CraftControlDecision map = EvaluateLocalMap(facts);
            if (!map.allowed)
            {
                var denied = CraftControlDecision.Deny("local-command-denied", "", map.reasons.ToArray());
                denied.contact = facts.contact;
                denied.phase = facts.phase;
                return denied;
            }
            return Build(new List<string>(), CraftCapabilities.None, facts, "local-command-allowed",
                "可在本地 Map 内指挥船员/殖民者正常活动与工作（不依赖外部信号；不改原版 Pawn/地图权限）。");
        }

        /// <summary>本地操船（SteerLocal）：本地 Map 可进入 + 存在可用船载操船设备；不依赖外部通信与远程策略。</summary>
        public static CraftControlDecision EvaluateLocalSteering(CraftControlFacts facts)
        {
            CraftControlDecision map = EvaluateLocalMap(facts);
            if (!map.allowed)
            {
                var denied = CraftControlDecision.Deny("local-steering-denied", "", map.reasons.ToArray());
                denied.contact = facts.contact;
                denied.phase = facts.phase;
                return denied;
            }
            var reasons = new List<string>();
            if (!facts.hasLocalSteering)
                reasons.Add("船上没有可用的本地操船设备（完好操舵台、子模组声明或实际机动能力 Mobility 均不可用）。");
            return reasons.Count == 0
                ? Build(reasons, CraftCapabilities.None, facts, "local-steering-allowed",
                    $"可通过船载设备本地操船（不依赖外部通信/远程策略；联系状态：{DescribeContact(facts.contact)}）。")
                : Build(reasons, CraftCapabilities.None, facts, "local-steering-denied", "");
        }

        private static bool Has(CraftCapabilities have, CraftCapabilities required)
            => (have & required) == required;

        /// <summary>存在性门槛：不存在/已销毁/已并入时所有面都拒绝；返回 false 时 reasons 已填。</summary>
        private static bool AppendEntityReasons(CraftControlFacts facts, List<string> reasons)
        {
            if (!facts.exists)
            {
                reasons.Add($"航天器 #{facts.craftId} 不存在。");
                return false;
            }
            if (facts.state == CraftState.Destroyed)
            {
                reasons.Add($"航天器 #{facts.craftId} 已销毁。");
                return false;
            }
            if (facts.state == CraftState.Merged)
            {
                reasons.Add($"航天器 #{facts.craftId} 已永久并入其他航天器，不再独立存在。");
                return false;
            }
            return true;
        }

        private static void AppendPolicyReasons(List<string>? policyReasons, List<string> reasons, string fallback)
        {
            if (policyReasons != null && policyReasons.Count > 0)
            {
                for (int i = 0; i < policyReasons.Count; i++)
                    if (!string.IsNullOrWhiteSpace(policyReasons[i])) reasons.Add(policyReasons[i]);
                return;
            }
            reasons.Add(fallback);
        }

        private static CraftControlDecision Build(List<string> reasons, CraftCapabilities missing, CraftControlFacts facts,
            string code, string allowSummary)
        {
            CraftControlDecision decision = reasons.Count == 0
                ? CraftControlDecision.Allow(code, allowSummary)
                : CraftControlDecision.Deny(code, "", reasons.ToArray());
            decision.missingCapabilities = missing;
            decision.contact = facts.contact;
            decision.phase = facts.phase;
            return decision;
        }

        public static string DescribeContact(CraftContactState state) => state switch
        {
            CraftContactState.InContact => "在联（InContact）",
            CraftContactState.Lost => "已失联（Lost）",
            _ => "未知（Unknown，未确认）"
        };

        public static CraftControlAspects AspectOf(CraftControlChannel channel) => channel switch
        {
            CraftControlChannel.Local => CraftControlAspects.LocalManipulation,
            CraftControlChannel.Remote => CraftControlAspects.RemoteCommand,
            CraftControlChannel.Autonomous => CraftControlAspects.AutonomousExecution,
            _ => CraftControlAspects.None
        };

        public static string DescribeAspects(CraftControlAspects aspects)
        {
            var names = new List<string>();
            if ((aspects & CraftControlAspects.Tracking) != 0) names.Add("信息/追踪");
            if ((aspects & CraftControlAspects.RemoteCommand) != 0) names.Add("远程指令");
            if ((aspects & CraftControlAspects.LocalManipulation) != 0) names.Add("直接操纵");
            if ((aspects & CraftControlAspects.AutonomousExecution) != 0) names.Add("自主执行");
            return names.Count == 0 ? "无" : string.Join("、", names);
        }
    }
}
