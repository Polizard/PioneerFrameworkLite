using System;
using System.Collections.Generic;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 阶段二 S07/S08/统一管理的调试夹具（由 lead 接入「PFL 测试」菜单）：
    /// · DemoCraftControl：S07 载人船 + 无人卫星同时失联、子模组限制遥控 ⇒ 本地可操作/操船、远程按策略；
    /// · DemoCraftPresence：S08 示例策略保留废弃卫星、简化/清理整流罩；关管理不自毁；失联不触发清理；
    /// · DemoProgramManagement：统一管理快照/指标/追溯/指令；
    /// · OpenProgramManagement：打开统一管理窗口。
    /// 仅创建演示用船籍（可直接删除或保留）；不修改任何共享文件/菜单。
    /// </summary>
    public static class StageTwoDebugActionsControlPresence
    {
        /// <summary>子模组“限制遥控”演示策略：只限制远程指令（本地操作与自主执行不限制）。</summary>
        private sealed class RestrictRemoteDemoPolicy : ICraftControlPolicy
        {
            public string Id => "demo.restrict-remote";
            public string Label => "演示：子模组限制远程遥控";
            public CraftControlPolicyDecision Evaluate(CraftControlRequest request)
            {
                if (request != null && request.aspect == CraftControlAspects.RemoteCommand)
                    return CraftControlPolicyDecision.Deny("demo-restricted", "演示子模组限制远程遥控（本地船员活动与本地操船不受影响）。");
                return CraftControlPolicyDecision.Allow();
            }
        }

        /// <summary>S07 演示：载人船 + 无人卫星同时失联 + 子模组限制遥控；恢复联系后按策略恢复远程能力。</summary>
        public static void DemoCraftControl()
        {
            if (Current.Game == null) { Log.Message("[S07] 无当前游戏。"); return; }
            try
            {
                CraftRegistry registry = CraftRegistry.Require();
                CraftControlService control = CraftControlService.Require();
                CraftRecord ship = FindOrCreateCraft(registry, "S07 演示载人船", CraftKind.Ship,
                    CraftCapabilities.Mobility | CraftCapabilities.Crew | CraftCapabilities.Communication | CraftCapabilities.RemoteControl,
                    Find.CurrentMap != null ? Find.CurrentMap.uniqueID : 7);
                CraftRecord satellite = FindOrCreateCraft(registry, "S07 演示无人卫星", CraftKind.Ship,
                    CraftCapabilities.Communication | CraftCapabilities.RemoteControl | CraftCapabilities.Autonomous, -1);

                var restrict = new RestrictRemoteDemoPolicy();
                CraftControlPolicyRegistry.Register(restrict);
                try
                {
                    control.SetContactState(ship.craftId, CraftContactState.Lost, "S07 演示：失联");
                    control.SetContactState(satellite.craftId, CraftContactState.Lost, "S07 演示：失联");

                    CraftControlAuthority shipAuth = control.GetAuthority(ship.craftId);
                    Log.Message("[S07] 载人船（失联 + 子模组限制遥控）：\n" + shipAuth.Describe());
                    Log.Message($"[S07] 本地校验：CanAccessLocalMap={shipAuth.CanAccessLocalMap} CommandLocal={shipAuth.CanCommandLocal} SteerLocal={shipAuth.CanSteerLocal} CanIssueRemote={shipAuth.CanIssueRemote}；船籍仍存在={registry.Get(ship.craftId) != null}");

                    CraftControlAuthority satAuth = control.GetAuthority(satellite.craftId);
                    Log.Message("[S07] 无人卫星（失联 + 子模组限制遥控）：\n" + satAuth.Describe());
                    Log.Message($"[S07] 卫星：CanAccessLocalMap={satAuth.CanAccessLocalMap} CanIssueRemote={satAuth.CanIssueRemote} CanTrack={satAuth.CanTrack} CanExecuteAutonomous={satAuth.CanExecuteAutonomous}；仍存在={registry.Get(satellite.craftId) != null}");

                    // 恢复联系：策略解除 → 远程重新可用；策略仍在 → 远程仍按策略拒绝。
                    control.SetContactState(satellite.craftId, CraftContactState.InContact, "S07 演示：恢复联系");
                    Log.Message("[S07] 卫星恢复联系（限制策略仍在）：" + control.GetAuthority(satellite.craftId).remoteCommand.summary);
                    CraftControlPolicyRegistry.Unregister(restrict);
                    Log.Message("[S07] 卫星恢复联系（限制策略已解除）：" + control.GetAuthority(satellite.craftId).remoteCommand.summary);
                    control.SetContactState(ship.craftId, CraftContactState.InContact, "S07 演示：恢复联系");
                    Log.Message("[S07] 演示结束：联系状态已恢复在联；两船均未删除。");
                }
                finally
                {
                    CraftControlPolicyRegistry.Unregister(restrict);
                }
            }
            catch (Exception e)
            {
                Log.Message("[S07] 演示异常（已隔离）：" + e.Message);
            }
        }

        /// <summary>S08 演示：示例策略保留废弃卫星并可追踪；整流罩先简化、明确 eligible 后清理；关管理不自毁；失联不触发清理。</summary>
        public static void DemoCraftPresence()
        {
            if (Current.Game == null) { Log.Message("[S08] 无当前游戏。"); return; }
            try
            {
                CraftRegistry registry = CraftRegistry.Require();
                CraftPresenceService presence = CraftPresenceService.Require();
                CraftControlService control = CraftControlService.Require();
                CraftRecord satellite = FindOrCreateCraft(registry, "S08 演示废弃卫星", CraftKind.Ship, CraftCapabilities.Communication, -1);
                presence.SetCategory(satellite.craftId, CraftPresenceCategories.AbandonedSatellite, new[] { "demo-satellite" });
                presence.SetRecoverable(satellite.craftId, true, "演示：废弃卫星有回收价值");

                CraftRecord fairing = FindOrCreateCraft(registry, "S08 演示整流罩", CraftKind.Payload, CraftCapabilities.None, -1);
                presence.SetCategory(fairing.craftId, CraftPresenceCategories.Fairing, new[] { "low-value" });
                presence.SetCleanupEligible(fairing.craftId, true, "演示：低价值整流罩");

                CraftRecord ordinary = FindOrCreateCraft(registry, "S08 演示普通船", CraftKind.Ship, CraftCapabilities.Communication, -1);
                presence.SetManaged(ordinary.craftId, false);

                CraftPresenceCategoryPolicy satellitePolicy = CraftPresenceSamplePolicies.AbandonedSatellite();
                CraftPresenceCategoryPolicy fairingPolicy = CraftPresenceSamplePolicies.Fairing();
                CraftPresencePolicyRegistry.Register(satellitePolicy);
                CraftPresencePolicyRegistry.Register(fairingPolicy);
                try
                {
                    control.SetContactState(satellite.craftId, CraftContactState.Lost, "S08 演示：失联");
                    Log.Message("[S08] 失联 + 仅建议：" + presence.ApplyPolicies(CraftPresenceApplyOptions.None, "S08 演示").Describe());
                    Log.Message($"[S08] 失联后废弃卫星：仍在船籍={registry.Get(satellite.craftId) != null} 可追踪={presence.IsTrackable(satellite.craftId)} 状态={presence.GetRecord(satellite.craftId)?.state}");

                    CraftPresenceApplyReport simplified = presence.ApplyPolicies(CraftPresenceApplyOptions.Simplify, "S08 演示");
                    Log.Message("[S08] 仅简化：" + simplified.Describe());
                    Log.Message($"[S08] 整流罩简化后：仍在船籍={registry.Get(fairing.craftId) != null} 状态={presence.GetRecord(fairing.craftId)?.state}");
                    Log.Message($"[S08] 关闭管理的普通船：管理={presence.GetRecord(ordinary.craftId)?.managed} 仍在船籍={registry.Get(ordinary.craftId) != null} 状态={presence.GetRecord(ordinary.craftId)?.state}");

                    CraftPresenceApplyReport cleaned = presence.ApplyPolicies(CraftPresenceApplyOptions.Cleanup, "S08 演示");
                    Log.Message("[S08] 仅清理：" + cleaned.Describe());
                    Log.Message($"[S08] 整流罩清理后：仍在船籍={registry.Get(fairing.craftId) != null} 记录状态={presence.GetRecord(fairing.craftId)?.state} 可追踪={presence.IsTrackable(fairing.craftId)}");
                    Log.Message($"[S08] 废弃卫星保留后：仍在船籍={registry.Get(satellite.craftId) != null} 可追踪={presence.IsTrackable(satellite.craftId)} 状态={presence.GetRecord(satellite.craftId)?.state}");
                }
                finally
                {
                    CraftPresencePolicyRegistry.Unregister(satellitePolicy);
                    CraftPresencePolicyRegistry.Unregister(fairingPolicy);
                    control.SetContactState(satellite.craftId, CraftContactState.InContact, "S08 演示结束");
                    presence.SetManaged(ordinary.craftId, true);
                }
            }
            catch (Exception e)
            {
                Log.Message("[S08] 演示异常（已隔离）：" + e.Message);
            }
        }

        /// <summary>统一管理演示：打印快照概览、指标、章节与航天器追溯；演示内置指令的可用性与执行。</summary>
        public static void DemoProgramManagement()
        {
            if (Current.Game == null) { Log.Message("[管理] 无当前游戏。"); return; }
            try
            {
                ProgramManagementService service = ProgramManagementService.Require();
                ProgramManagementSnapshot snapshot = service.BuildSnapshot();
                Log.Message("[管理] " + snapshot.Describe());
                var metrics = new List<string>();
                for (int i = 0; i < snapshot.metrics.Count; i++)
                    if (snapshot.metrics[i] != null) metrics.Add(snapshot.metrics[i].Describe());
                Log.Message("[管理] 指标：" + string.Join("｜", metrics));
                for (int s = 0; s < snapshot.sections.Count; s++)
                {
                    ProgramManagementSection section = snapshot.sections[s];
                    if (section == null) continue;
                    int count = section.items?.Count ?? 0;
                    Log.Message($"[管理] 章节 {section.id}（{section.title}）：{count} 条");
                    for (int i = 0; i < count && i < 4; i++)
                    {
                        ProgramManagementItem item = section.items[i];
                        if (item == null) continue;
                        Log.Message($"    - {item.id}｜{item.label}｜{item.status}" + (item.blocked ? "｜受阻：" + item.blockedReason : ""));
                    }
                }
                CraftRecord? first = null;
                if (CraftRegistry.Instance != null)
                {
                    IReadOnlyList<CraftRecord> crafts = CraftRegistry.Instance.Crafts;
                    for (int i = 0; i < crafts.Count; i++)
                        if (crafts[i] != null) { first = crafts[i]; break; }
                }
                if (first != null)
                {
                    ProgramManagementTrace trace = snapshot.Trace(first.craftId);
                    Log.Message("[管理] " + trace.Describe());
                    for (int i = 0; i < trace.relatedItems.Count && i < 8; i++)
                    {
                        ProgramManagementItem item = trace.relatedItems[i];
                        Log.Message($"    关联：{item.id}｜{item.label}" + (item.blocked ? "｜受阻：" + item.blockedReason : ""));
                    }
                    ProgramManagementCommand? checkRemote = null;
                    for (int i = 0; i < snapshot.commands.Count; i++)
                    {
                        ProgramManagementCommand c = snapshot.commands[i];
                        if (c != null && c.id == ProgramManagementCommands.CheckRemote && c.craftId == first.craftId) { checkRemote = c; break; }
                    }
                    if (checkRemote != null)
                    {
                        Log.Message($"[管理] 远程指令权限指令可用={checkRemote.available}；原因：{(checkRemote.available ? checkRemote.description : checkRemote.reason)}");
                        if (checkRemote.available)
                        {
                            ProgramManagementCommandResult r = service.ExecuteCommand(checkRemote.id, checkRemote.targetId, checkRemote.craftId);
                            Log.Message($"[管理] 执行检查指令：success={r.success} code={r.code} msg={r.message}");
                        }
                    }
                }
                if (snapshot.notes.Count > 0) Log.Message("[管理] 说明：" + string.Join("；", snapshot.notes));
            }
            catch (Exception e)
            {
                Log.Message("[管理] 演示异常（已隔离）：" + e.Message);
            }
        }

        /// <summary>打开统一管理窗口（快照/异常/历史/能力/追溯/指令入口）。</summary>
        public static void OpenProgramManagement()
        {
            if (Current.Game == null) return;
            ProgramManagementWindowLauncher.Show();
        }

        /// <summary>一键演示：S07 → S08 → 统一管理查询。</summary>
        public static void DemoControlPresenceManagement()
        {
            DemoCraftControl();
            DemoCraftPresence();
            DemoProgramManagement();
            Log.Message("[S07/S08/管理] 演示完成：结果见上；本地 Map/PFView/存读档真实行为需游戏内人工验收。");
        }

        private static CraftRecord FindOrCreateCraft(CraftRegistry registry, string name, CraftKind kind,
            CraftCapabilities capabilities, int mapId)
        {
            CraftRecord? existing = null;
            IReadOnlyList<CraftRecord> crafts = registry.Crafts;
            for (int i = 0; i < crafts.Count; i++)
                if (crafts[i] != null && crafts[i].name == name) { existing = crafts[i]; break; }
            if (existing == null)
            {
                int factionId = 0;
                try { factionId = Faction.OfPlayer?.loadID ?? 0; } catch { factionId = 0; }
                existing = registry.CreateCraft(null, kind, name, factionId);
            }
            existing.capabilities = capabilities;
            existing.state = CraftState.Ready;
            existing.mapId = mapId;
            return existing;
        }
    }
}