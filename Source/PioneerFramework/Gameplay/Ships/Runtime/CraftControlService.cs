using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>单条子模组策略的判定结果：允许（可带说明）或拒绝（必须带可读原因）。</summary>
    public sealed class CraftControlPolicyDecision
    {
        public bool allowed = true;
        public string code = "";
        public string reason = "";

        public static CraftControlPolicyDecision Allow(string reason = "")
            => new() { allowed = true, code = "allowed", reason = reason ?? "" };

        public static CraftControlPolicyDecision Deny(string code, string reason)
            => new() { allowed = false, code = string.IsNullOrEmpty(code) ? "denied" : code, reason = reason ?? "" };
    }

    /// <summary>
    /// 交给子模组策略的判权请求快照（只读用途）。
    /// facts 已含能力/联系状态/阶段/本地存在；aspect 指明当前被问的面（Tracking/RemoteCommand/AutonomousExecution），
    /// 策略可据此实现“某阶段禁止某类远程指令”“特定通信机制”等规则。策略只收紧，不能放宽基础判权；
    /// 也不能关闭本地 Map 访问或本地人员活动。
    /// </summary>
    public sealed class CraftControlRequest
    {
        public CraftRecord craft = null!;
        public CraftControlFacts facts = new();
        public CraftCapabilityReport capabilityReport = new();
        public CraftCapabilities capabilities;
        public CraftControlAspects aspect;
        public CraftControlPhase phase = CraftControlPhase.General;
    }

    /// <summary>
    /// 通信策略（子模组注册）：决定通信机制、对信息/追踪与远程指令的限制、各阶段额外要求。
    /// 本策略只收紧基础判权（基础判权已要求 Communication/RemoteControl 能力、在联等）；异常会被隔离并按拒绝处理。
    /// </summary>
    public interface ICraftCommunicationPolicy
    {
        string Id { get; }
        string Label { get; }
        /// <summary>对 Tracking / RemoteCommand 的限制；返回 null 视为允许。</summary>
        CraftControlPolicyDecision Evaluate(CraftControlRequest request);
        /// <summary>可选：策略额外要求的能力（缺则拒绝）；默认不额外要求。</summary>
        CraftCapabilities RequiredCapabilities(CraftControlRequest request) => CraftCapabilities.None;
        /// <summary>可选：描述本策略下采用的通信机制（用于管理与说明，不改变判权）。</summary>
        string DescribeMechanism(CraftControlRequest request) => "";
    }

    /// <summary>
    /// 控制策略（子模组注册）：决定远程指令限制、各阶段要求、自主执行许可，并可声明本地操船设备。
    /// 只收紧远程/自主；本地 Map 访问与本地人员活动不受策略影响（本地操船只能补充，不能关闭）。
    /// </summary>
    public interface ICraftControlPolicy
    {
        string Id { get; }
        string Label { get; }
        /// <summary>对 RemoteCommand / AutonomousExecution 的限制；返回 null 视为允许。</summary>
        CraftControlPolicyDecision Evaluate(CraftControlRequest request);
        /// <summary>可选：策略额外要求的能力（缺则拒绝）；默认不额外要求。</summary>
        CraftCapabilities RequiredCapabilities(CraftControlRequest request) => CraftCapabilities.None;
        /// <summary>可选：声明本船存在可用本地操船手段（只增不减；不改变本地 Map 访问）。</summary>
        bool ProvidesLocalSteering(CraftControlRequest request) => false;
    }

    /// <summary>通信/控制策略的静态注册表（子模组/测试用）。统一 Register*/Unregister*/Clear*。</summary>
    public static class CraftControlPolicyRegistry
    {
        private static readonly List<ICraftCommunicationPolicy> communicationPolicies = new();
        private static readonly List<ICraftControlPolicy> controlPolicies = new();

        public static IReadOnlyList<ICraftCommunicationPolicy> CommunicationPolicies => communicationPolicies;
        public static IReadOnlyList<ICraftControlPolicy> ControlPolicies => controlPolicies;

        public static bool Register(ICraftCommunicationPolicy policy)
        {
            if (policy == null || communicationPolicies.Contains(policy)) return false;
            communicationPolicies.Add(policy);
            return true;
        }

        public static bool Register(ICraftControlPolicy policy)
        {
            if (policy == null || controlPolicies.Contains(policy)) return false;
            controlPolicies.Add(policy);
            return true;
        }

        public static bool Unregister(ICraftCommunicationPolicy policy)
            => policy != null && communicationPolicies.Remove(policy);

        public static bool Unregister(ICraftControlPolicy policy)
            => policy != null && controlPolicies.Remove(policy);

        /// <summary>清空全部通信/控制策略（仅测试/重载/子模组卸载用）。</summary>
        public static void Clear()
        {
            communicationPolicies.Clear();
            controlPolicies.Clear();
        }
    }

    /// <summary>一条持久化的联系状态记录（按 craftId 唯一）。</summary>
    public sealed class CraftContactRecord : IExposable
    {
        public int craftId = -1;
        public CraftContactState state = CraftContactState.Unknown;
        public int changedTick = -1;
        public string note = "";
        public string mechanism = "";

        public void ExposeData()
        {
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref state, "state", CraftContactState.Unknown);
            Scribe_Values.Look(ref changedTick, "changedTick", -1);
            Scribe_Values.Look(ref note, "note", "");
            Scribe_Values.Look(ref mechanism, "mechanism", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                note ??= "";
                mechanism ??= "";
            }
        }
    }

    /// <summary>联系状态变更/判权历史（供管理与追溯；有界，随存档持久化）。</summary>
    public sealed class CraftControlEvent : IExposable
    {
        public int sequence;
        public int tick = -1;
        public int craftId = -1;
        public string kind = "";
        public string message = "";

        public void ExposeData()
        {
            Scribe_Values.Look(ref sequence, "sequence", 0);
            Scribe_Values.Look(ref tick, "tick", -1);
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref kind, "kind", "");
            Scribe_Values.Look(ref message, "message", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                kind ??= "";
                message ??= "";
            }
        }
    }

    /// <summary>
    /// 控制/通信运行时入口（阶段二 S07「通信、控制与废弃物」；验收 S07）。
    /// · 四类判权严格分开：信息/追踪、远程指令、直接操纵（本地）、自主执行；能力一律经 CraftCapabilityService 评估。
    /// · 联系状态（InContact/Lost/Unknown）按 craftId 持久化；失联只影响远程指令判权，
    ///   绝不删除/停用航天器，也不锁本地 Map 或原版活动（不改原版 Pawn/地图权限）。
    /// · 子模组通过 CraftControlPolicyRegistry 注册 ICraftCommunicationPolicy / ICraftControlPolicy；
    ///   策略只收紧远程/自主/追踪，异常隔离并按拒绝处理；本地判权不吃策略。
    /// · 本地操船手段 = 实际机动能力（Mobility，来自推进设备）或本船归属格上完好操舵台，或子模组声明；
    ///   本地 Map 访问只看玩家所属 + 有 Map + 未销毁/未并入。
    /// </summary>
    public sealed class CraftControlService : GameComponent
    {
        public const int MaxHistory = 256;

        private List<CraftContactRecord> contacts = new();
        private List<CraftControlEvent> history = new();
        private int nextSequence = 1;

        public CraftControlService(Game game) { }

        public static CraftControlService? Instance => Current.Game?.GetComponent<CraftControlService>();

        public static CraftControlService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("CraftControlService requires Current.Game.");
            CraftControlService? service = game.GetComponent<CraftControlService>();
            if (service == null)
            {
                service = new CraftControlService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<CraftContactRecord> ContactRecords => contacts;
        public IReadOnlyList<CraftControlEvent> History => history;

        // ── 持久化 ───────────────────────────────────────────────────────

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref contacts, "craftContacts", LookMode.Deep);
            Scribe_Collections.Look(ref history, "craftControlHistory", LookMode.Deep);
            Scribe_Values.Look(ref nextSequence, "craftControlNextSequence", 1);
            contacts ??= new List<CraftContactRecord>();
            history ??= new List<CraftControlEvent>();
            contacts.RemoveAll(r => r == null);
            history.RemoveAll(h => h == null);
            nextSequence = Math.Max(1, nextSequence);
        }

        public override void StartedNewGame()
        {
            contacts.Clear();
            history.Clear();
            nextSequence = 1;
        }

        // ── 联系状态（持久化；失联不删船）────────────────────────────────

        public CraftContactState GetContactState(int craftId)
            => FindRecord(craftId)?.state ?? CraftContactState.Unknown;

        public CraftContactRecord? GetContactRecord(int craftId) => FindRecord(craftId);

        public string GetMechanismNote(int craftId) => FindRecord(craftId)?.mechanism ?? "";

        /// <summary>设置联系状态并持久化；只改联系状态，不改变航天器存在/船籍/地图。返回可读结果。</summary>
        public CraftControlResult SetContactState(int craftId, CraftContactState state, string note = "")
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null)
                return CraftControlResult.Fail("registry-unavailable", "CraftRegistry 不可用，无法记录联系状态。");
            CraftRecord? craft = registry.Get(craftId);
            if (craft == null)
                return CraftControlResult.Fail("not-found", $"航天器 #{craftId} 不存在，无法记录联系状态。");

            CraftContactRecord? record = FindRecord(craftId);
            CraftContactState before = record?.state ?? CraftContactState.Unknown;
            if (record == null)
            {
                record = new CraftContactRecord { craftId = craftId };
                contacts.Add(record);
            }
            record.state = state;
            record.note = note ?? "";
            record.changedTick = CurrentTick();
            // 记录通信机制说明（策略只读；若策略异常则留空，不影响状态持久化）。
            record.mechanism = DescribeMechanismFor(craft);
            if (before != state)
            {
                string suffix = string.IsNullOrWhiteSpace(record.note) ? "" : "（" + record.note + "）";
                AddHistory("contact", craftId,
                    $"联系状态：{CraftControlRules.DescribeContact(before)} → {CraftControlRules.DescribeContact(state)}{suffix}");
            }
            // 注意：绝不在这里调用 CraftRegistry.RemoveCraft 或任何清理；失联不是销毁，也不是停用。
            return CraftControlResult.Ok(
                $"航天器 #{craftId}（{craft.name}）联系状态已设为 {CraftControlRules.DescribeContact(state)}；航天器仍保留，本地操作不受影响。",
                "contact-updated");
        }

        public CraftControlResult MarkInContact(int craftId, string note = "")
            => SetContactState(craftId, CraftContactState.InContact, note);

        public CraftControlResult MarkLost(int craftId, string note = "")
            => SetContactState(craftId, CraftContactState.Lost, note);

        // ── 判权 ─────────────────────────────────────────────────────────

        /// <summary>从船籍与运行态构造纯核事实（联系状态、能力、归属、本地 Map/船员/操船设备）。</summary>
        public CraftControlFacts BuildFacts(CraftRecord craft, CraftControlPhase phase = CraftControlPhase.General)
        {
            CraftCapabilityReport report = CraftCapabilityService.Evaluate(craft);
            return BuildFacts(craft, phase, report);
        }

        private CraftControlFacts BuildFacts(CraftRecord craft, CraftControlPhase phase, CraftCapabilityReport report)
        {
            var facts = new CraftControlFacts
            {
                craftId = craft?.craftId ?? -1,
                exists = craft != null,
                phase = phase,
                contact = craft != null ? GetContactState(craft.craftId) : CraftContactState.Unknown
            };
            if (craft == null) return facts;
            facts.kind = craft.kind;
            facts.state = craft.state;
            facts.playerOwned = IsPlayerOwned(craft);
            facts.hasLocalMap = craft.mapId >= 0;
            facts.localMapAccessible = true; // 本地可进入性不因联系状态/远程策略而关闭
            facts.capabilities = report.capabilities;
            facts.hasCrew = HasCrewOnBoard(craft, facts.capabilities, facts.notes);
            facts.hasLocalSteering = (facts.capabilities & CraftCapabilities.Mobility) == CraftCapabilities.Mobility
                || HasSteeringConsoleOnCraft(craft, facts.notes);
            return facts;
        }

        /// <summary>由 craftId 判权；航天器不存在时所有面均拒绝并给出原因。</summary>
        public CraftControlAuthority GetAuthority(int craftId, CraftControlPhase phase = CraftControlPhase.General)
        {
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            if (craft == null)
            {
                var missing = new CraftControlFacts { craftId = craftId, exists = false, phase = phase };
                return CraftControlRules.Evaluate(missing);
            }
            return GetAuthority(craft, phase);
        }

        /// <summary>由船籍判权：能力经 CraftCapabilityService、联系状态取持久记录、再合并已注册策略。</summary>
        public CraftControlAuthority GetAuthority(CraftRecord craft, CraftControlPhase phase = CraftControlPhase.General)
        {
            if (craft == null) return CraftControlRules.Evaluate(null);
            CraftCapabilityReport report = CraftCapabilityService.Evaluate(craft);
            CraftControlFacts facts = BuildFacts(craft, phase, report);
            ApplyPolicies(craft, facts, report, phase);
            return CraftControlRules.Evaluate(facts);
        }

        /// <summary>CanAccessLocalMap：本地 Map 是否可进入；本地判权不依赖任何外部信号或远程/自主策略。</summary>
        public bool CanAccessLocalMap(int craftId) => CanAccessLocalMap(craftId, out _);

        public bool CanAccessLocalMap(int craftId, out string reason)
        {
            CraftControlDecision decision = GetAuthority(craftId).localMapAccess;
            reason = decision.summary;
            return decision.allowed;
        }

        public bool CanAccessLocalMap(CraftRecord? craft) => CanAccessLocalMap(craft, out _);

        public bool CanAccessLocalMap(CraftRecord? craft, out string reason)
        {
            if (craft == null)
            {
                reason = "航天器不存在。";
                return false;
            }
            CraftControlDecision decision = GetAuthority(craft).localMapAccess;
            reason = decision.summary;
            return decision.allowed;
        }

        /// <summary>CanIssueRemote：远程指令是否允许（在联 + 能力 + 策略 + 玩家所属 + 阶段要求）。</summary>
        public bool CanIssueRemote(int craftId, CraftControlPhase phase = CraftControlPhase.General)
            => CanIssueRemote(craftId, phase, out _);

        public bool CanIssueRemote(int craftId, out string reason)
            => CanIssueRemote(craftId, CraftControlPhase.General, out reason);

        public bool CanIssueRemote(int craftId, CraftControlPhase phase, out string reason)
        {
            CraftControlDecision decision = GetAuthority(craftId, phase).remoteCommand;
            reason = decision.summary;
            return decision.allowed;
        }

        public bool CanIssueRemote(CraftRecord? craft, CraftControlPhase phase = CraftControlPhase.General)
            => CanIssueRemote(craft, phase, out _);

        public bool CanIssueRemote(CraftRecord? craft, out string reason)
            => CanIssueRemote(craft, CraftControlPhase.General, out reason);

        public bool CanIssueRemote(CraftRecord? craft, CraftControlPhase phase, out string reason)
        {
            if (craft == null)
            {
                reason = "航天器不存在。";
                return false;
            }
            CraftControlDecision decision = GetAuthority(craft, phase).remoteCommand;
            reason = decision.summary;
            return decision.allowed;
        }

        /// <summary>SteerLocal：本地通过可用船载设备操船；返回完整判权结果与原因（不依赖外部通信）。</summary>
        public CraftControlDecision SteerLocal(int craftId, CraftControlPhase phase = CraftControlPhase.General)
            => GetAuthority(craftId, phase).localSteering;

        public CraftControlDecision SteerLocal(CraftRecord? craft, CraftControlPhase phase = CraftControlPhase.General)
            => craft == null ? CraftControlRules.Evaluate(null).localSteering : GetAuthority(craft, phase).localSteering;

        /// <summary>CommandLocal：本地指挥船员/殖民者正常活动与工作（不依赖外部信号）。</summary>
        public CraftControlDecision CommandLocal(int craftId, CraftControlPhase phase = CraftControlPhase.General)
            => GetAuthority(craftId, phase).localCommand;

        public CraftControlDecision CommandLocal(CraftRecord? craft, CraftControlPhase phase = CraftControlPhase.General)
            => craft == null ? CraftControlRules.Evaluate(null).localCommand : GetAuthority(craft, phase).localCommand;

        /// <summary>沟通策略说明：返回所有已注册通信策略声明的机制（不伪造机制）。</summary>
        public List<string> DescribeCommunicationMechanisms(CraftRecord craft, CraftControlPhase phase = CraftControlPhase.General)
        {
            var list = new List<string>();
            if (craft == null) return list;
            CraftCapabilityReport report = CraftCapabilityService.Evaluate(craft);
            CraftControlFacts facts = BuildFacts(craft, phase, report);
            for (int i = 0; i < CraftControlPolicyRegistry.CommunicationPolicies.Count; i++)
            {
                ICraftCommunicationPolicy policy = CraftControlPolicyRegistry.CommunicationPolicies[i];
                try
                {
                    string mechanism = policy.DescribeMechanism(MakeRequest(craft, facts, report, CraftControlAspects.RemoteCommand, phase));
                    if (!string.IsNullOrWhiteSpace(mechanism)) list.Add($"{PolicyId(policy, "通信策略")}：{mechanism}");
                }
                catch (Exception e)
                {
                    list.Add($"{PolicyId(policy, "通信策略")}：机制说明异常，已隔离（{e.Message}）");
                }
            }
            return list;
        }

        // ── 策略合并（只收紧远程/自主/追踪；本地不受影响）──────────────────

        private static void ApplyPolicies(CraftRecord craft, CraftControlFacts facts, CraftCapabilityReport report,
            CraftControlPhase phase)
        {
            // 1) 控制策略：本地操船补充（只增不减；异常不授予）。
            for (int i = 0; i < CraftControlPolicyRegistry.ControlPolicies.Count; i++)
            {
                ICraftControlPolicy policy = CraftControlPolicyRegistry.ControlPolicies[i];
                string id = PolicyId(policy, "控制策略");
                try
                {
                    if (policy.ProvidesLocalSteering(MakeRequest(craft, facts, report, CraftControlAspects.LocalManipulation, phase)))
                        facts.hasLocalSteering = true;
                }
                catch (Exception e)
                {
                    facts.notes.Add($"控制策略 {id} 的本地操船声明异常，已隔离：{e.Message}");
                }
            }

            // 2) 通信策略：追踪 + 远程 + 机制说明。
            for (int i = 0; i < CraftControlPolicyRegistry.CommunicationPolicies.Count; i++)
            {
                ICraftCommunicationPolicy policy = CraftControlPolicyRegistry.CommunicationPolicies[i];
                string id = PolicyId(policy, "通信策略");
                EvaluatePolicyAspect(craft, facts, report, phase, CraftControlAspects.Tracking, id, policy, null);
                EvaluatePolicyAspect(craft, facts, report, phase, CraftControlAspects.RemoteCommand, id, policy, null);
                try
                {
                    string mechanism = policy.DescribeMechanism(MakeRequest(craft, facts, report, CraftControlAspects.RemoteCommand, phase));
                    if (!string.IsNullOrWhiteSpace(mechanism)) facts.notes.Add($"通信机制（{id}）：{mechanism}");
                }
                catch (Exception e)
                {
                    facts.notes.Add($"通信策略 {id} 的机制说明异常，已隔离：{e.Message}");
                }
            }

            // 3) 控制策略：远程 + 自主。
            for (int i = 0; i < CraftControlPolicyRegistry.ControlPolicies.Count; i++)
            {
                ICraftControlPolicy policy = CraftControlPolicyRegistry.ControlPolicies[i];
                string id = PolicyId(policy, "控制策略");
                EvaluatePolicyAspect(craft, facts, report, phase, CraftControlAspects.RemoteCommand, id, null, policy);
                EvaluatePolicyAspect(craft, facts, report, phase, CraftControlAspects.AutonomousExecution, id, null, policy);
            }
        }

        private static void EvaluatePolicyAspect(CraftRecord craft, CraftControlFacts facts, CraftCapabilityReport report,
            CraftControlPhase phase, CraftControlAspects aspect, string policyId,
            ICraftCommunicationPolicy? communicationPolicy, ICraftControlPolicy? controlPolicy)
        {
            CraftControlRequest request = MakeRequest(craft, facts, report, aspect, phase);
            bool allow = true;
            var reasons = new List<string>();
            try
            {
                CraftControlPolicyDecision? decision = communicationPolicy != null
                    ? communicationPolicy.Evaluate(request)
                    : controlPolicy!.Evaluate(request);
                if (decision != null && !decision.allowed)
                {
                    allow = false;
                    string reason = string.IsNullOrWhiteSpace(decision.reason)
                        ? $"策略 {policyId} 拒绝（{CraftControlRules.DescribeAspects(aspect)}）。"
                        : decision.reason;
                    reasons.Add(reason);
                }
            }
            catch (Exception e)
            {
                allow = false;
                reasons.Add($"策略 {policyId} 判定异常，已隔离（按拒绝处理，不授予更宽权限）：{e.Message}");
            }
            try
            {
                CraftCapabilities extra = communicationPolicy != null
                    ? communicationPolicy.RequiredCapabilities(request)
                    : controlPolicy!.RequiredCapabilities(request);
                CraftCapabilities missing = CraftCapabilityRules.Missing(facts.capabilities, extra);
                if (missing != CraftCapabilities.None)
                {
                    allow = false;
                    reasons.Add($"策略 {policyId} 要求额外能力：{CraftCapabilityRules.Describe(missing)}。");
                }
            }
            catch (Exception e)
            {
                allow = false;
                reasons.Add($"策略 {policyId} 的能力要求异常，已隔离：{e.Message}");
            }
            if (allow) return;
            switch (aspect)
            {
                case CraftControlAspects.Tracking:
                    facts.trackingPolicyAllowed = false;
                    facts.trackingPolicyReasons.AddRange(reasons);
                    break;
                case CraftControlAspects.RemoteCommand:
                    facts.remotePolicyAllowed = false;
                    facts.remotePolicyReasons.AddRange(reasons);
                    break;
                case CraftControlAspects.AutonomousExecution:
                    facts.autonomousPolicyAllowed = false;
                    facts.autonomousPolicyReasons.AddRange(reasons);
                    break;
            }
        }

        private static CraftControlRequest MakeRequest(CraftRecord craft, CraftControlFacts facts,
            CraftCapabilityReport report, CraftControlAspects aspect, CraftControlPhase phase)
            => new()
            {
                craft = craft,
                facts = facts,
                capabilityReport = report,
                capabilities = facts.capabilities,
                aspect = aspect,
                phase = phase
            };

        private static string PolicyId(object policy, string fallback)
        {
            try
            {
                string id = policy switch
                {
                    ICraftCommunicationPolicy comm => comm.Id,
                    ICraftControlPolicy ctrl => ctrl.Id,
                    _ => ""
                };
                if (!string.IsNullOrWhiteSpace(id)) return id!;
            }
            catch { }
            return fallback + ":" + policy.GetType().Name;
        }

        // ── 本地存在/设备/归属（只读；不修改任何船籍或地图）────────────────

        /// <summary>玩家所属判定：factionId &lt; 0（旧记录/默认）或等于玩家阵营；无玩家阵营的托管环境把 0 约定为玩家。</summary>
        public static bool IsPlayerOwned(CraftRecord? craft)
        {
            if (craft == null) return false;
            if (craft.factionId < 0) return true;
            int playerFactionId = -1;
            try { playerFactionId = Faction.OfPlayer?.loadID ?? -1; }
            catch { playerFactionId = -1; }
            if (playerFactionId < 0) return craft.factionId == 0;
            return craft.factionId == playerFactionId;
        }

        private static int CurrentTick()
        {
            try { return Find.TickManager?.TicksGame ?? -1; }
            catch { return -1; }
        }

        private static bool HasCrewOnBoard(CraftRecord craft, CraftCapabilities capabilities, List<string> notes)
        {
            try
            {
                Map? map = craft.mapId >= 0 ? CraftRegistry.FindMap(craft.mapId) : null;
                if (map != null && map.thingGrid != null)
                {
                    MapComponent_CraftOwnership? ownership = map.GetComponent<MapComponent_CraftOwnership>();
                    if (ownership != null)
                    {
                        foreach (IntVec3 cell in ownership.GetCells(craft.craftId))
                        {
                            List<Thing> things = map.thingGrid.ThingsListAt(cell);
                            for (int i = 0; i < things.Count; i++)
                            {
                                if (things[i] is Pawn pawn && pawn.Spawned && !pawn.Dead && IsPlayerPawn(pawn))
                                    return true;
                            }
                        }
                        return false;
                    }
                }
            }
            catch (Exception e)
            {
                notes.Add("扫描本地乘员失败（不影响本地判权）：" + e.Message);
            }
            // 无真实地图（托管测试/未载入）时按实际载人能力说明；本地活动判权不依赖此值。
            return (capabilities & CraftCapabilities.Crew) == CraftCapabilities.Crew;
        }

        private static bool IsPlayerPawn(Pawn pawn)
        {
            try { return pawn.Faction != null && pawn.Faction == Faction.OfPlayer; }
            catch { return pawn.IsColonist; }
        }

        /// <summary>扫描本船归属格上的完好操舵台（真实地图）；无归属组件时退回整图操舵台判定。</summary>
        private static bool HasSteeringConsoleOnCraft(CraftRecord craft, List<string> notes)
        {
            try
            {
                Map? map = craft.mapId >= 0 ? CraftRegistry.FindMap(craft.mapId) : null;
                if (map == null || map.thingGrid == null) return false;
                MapComponent_CraftOwnership? ownership = map.GetComponent<MapComponent_CraftOwnership>();
                if (ownership != null)
                {
                    foreach (IntVec3 cell in ownership.GetCells(craft.craftId))
                    {
                        List<Thing> things = map.thingGrid.ThingsListAt(cell);
                        for (int i = 0; i < things.Count; i++)
                        {
                            Thing thing = things[i];
                            if (thing == null || thing.Destroyed) continue;
                            if (thing.TryGetComp<CompSteeringConsole>() != null) return true;
                        }
                    }
                    return false;
                }
                return CompSteeringConsole.HasConsole(map);
            }
            catch (Exception e)
            {
                notes.Add("扫描本地操船设备失败（不影响本地 Map 访问）：" + e.Message);
                return false;
            }
        }

        // ── 记录/历史 ────────────────────────────────────────────────────

        private CraftContactRecord? FindRecord(int craftId)
        {
            for (int i = 0; i < contacts.Count; i++)
                if (contacts[i] != null && contacts[i].craftId == craftId) return contacts[i];
            return null;
        }

        private void AddHistory(string kind, int craftId, string message)
        {
            history.Add(new CraftControlEvent
            {
                sequence = nextSequence++,
                tick = CurrentTick(),
                craftId = craftId,
                kind = kind ?? "",
                message = message ?? ""
            });
            while (history.Count > MaxHistory) history.RemoveAt(0);
        }

        private string DescribeMechanismFor(CraftRecord craft)
        {
            var list = DescribeCommunicationMechanisms(craft);
            return list.Count == 0 ? "" : string.Join("；", list);
        }
    }
}