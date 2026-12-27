using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Components;
using PioneerFramework.GroundAssembly;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 飞行程序运行时服务（阶段二 §3 / S05）：
    /// · 注册框架内建动作执行器（点火 / 分级分离 / 载荷部署 / 后端自动抛级 / 交会 / 回收转交）；
    /// · 默认程序自动编排（经 FlightProgramComposerRegistry，可由子模组更高优先级编排器替换）；
    /// · 计划/可行性查询入口（与执行分开；检查成品航天器、目标、程序注册、制导/推进等并给改进方向）；
    /// · 分离体实际能力评估（按真实零件/子模组提供者，经 CraftCapabilityService）。
    /// 具体回收设备/作业/处置规则由子模组注册；框架不伪造回收或工程能力。
    /// </summary>
    public static class FlightProgramService
    {
        private static readonly object sync = new();
        private static bool builtInsRegistered;

        /// <summary>框架内建动作的 id（已注册执行器）；子模组可用自定义 id 注册自己的 IFlightProgramAction。</summary>
        public static readonly string[] BuiltInActionIds =
        {
            FlightProgramActionIds.Ignition, FlightProgramActionIds.StageSeparation, FlightProgramActionIds.PayloadDeploy,
            FlightProgramActionIds.AutoStage, FlightProgramActionIds.Rendezvous, FlightProgramActionIds.Recovery
        };

        /// <summary>确保框架内建动作执行器已注册（幂等；动作注册表可被测试/子模组扩展）。</summary>
        public static void EnsureBuiltIns()
        {
            lock (sync)
            {
                if (builtInsRegistered) return;
                RegisterBuiltIn(new IgnitionFlightAction());
                RegisterBuiltIn(new StageSeparationFlightAction());
                RegisterBuiltIn(new PayloadDeployFlightAction());
                RegisterBuiltIn(new AutoStageFlightAction());
                RegisterBuiltIn(new RendezvousFlightAction());
                RegisterBuiltIn(new RecoveryFlightAction());
                builtInsRegistered = true;
            }
        }

        private static void RegisterBuiltIn(IFlightProgramAction action)
        {
            if (FlightProgramActionRegistry.Find(action.ActionId) != null) return;
            if (!FlightProgramActionRegistry.Register(action, out string error) && !string.IsNullOrEmpty(error))
                Log.Warning("[PFL·飞行程序] 内建动作注册失败：" + error);
        }

        /// <summary>
        /// 为任务自动编排默认飞行程序（阶段二 §3「默认程序自动编排 + 玩家可自由修改」）。
        /// 若 spec.stagePlan 为空则从 design 导出并回填；载荷条目、分级构成与默认阈值来自 spec/design。
        /// </summary>
        public static FlightProgram ComposeDefaultProgram(LaunchMissionSpec? spec, CraftDesign? design,
            CraftCapabilities craftCapabilities, out string reason, FlightProgramCompositionOptions? options = null,
            FlightStagePlan? stagePlanOverride = null)
        {
            EnsureBuiltIns();
            var context = new FlightProgramCompositionContext
            {
                spec = spec, design = design, craftCapabilities = craftCapabilities,
                options = options?.Clone() ?? new FlightProgramCompositionOptions()
            };
            FlightStagePlan plan = stagePlanOverride ?? spec?.stagePlan ?? new FlightStagePlan();
            if (plan.IsEmpty && design != null) plan = FlightStagePlanRules.FromDesign(design);
            if (spec != null && (spec.stagePlan == null || spec.stagePlan.IsEmpty)) spec.stagePlan = plan.Clone();
            context.stagePlan = plan;
            context.payloads = spec?.payloads != null ? new List<FlightPayloadSpec>(spec.payloads) : new List<FlightPayloadSpec>();
            context.hasPayload = context.payloads.Count > 0 || (design != null && DesignHasPayloadBay(design));
            return FlightProgramDefaults.Compose(context, out reason);
        }

        /// <summary>设计里是否有载荷舱件（按 ShipPartDef.category == payload-bay；缺 Def 不猜）。</summary>
        public static bool DesignHasPayloadBay(CraftDesign? design)
        {
            if (design?.parts == null) return false;
            for (int i = 0; i < design.parts.Count; i++)
            {
                PartPlacement p = design.parts[i];
                if (p == null || p.cancelled || string.IsNullOrEmpty(p.defName)) continue;
                ShipPartDef? def = null;
                try { def = DefDatabase<ShipPartDef>.GetNamedSilentFail(p.defName); }
                catch { def = null; }
                if (def != null && string.Equals(def.category, "payload-bay", StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>
        /// 构建可行性查询输入（运行时真实信息：船籍存在/成品/能力、设计、分级、目标、制导、推进、载荷舱）。
        /// 纯规划逻辑在 FlightProgramPlanner.Evaluate；本方法只做数据采集，不修改世界/任务。
        /// </summary>
        public static FlightPlanInput BuildPlanInput(LaunchMissionSpec? spec, RocketDesignSpec? rocketSpec = null)
        {
            EnsureBuiltIns();
            var input = new FlightPlanInput { spec = spec };
            if (spec == null)
            {
                input.targetValid = false;
                input.targetReason = "缺少任务规格。";
                return input;
            }
            CraftRecord? craft = spec.craftId >= 0 ? CraftRegistry.Instance?.Get(spec.craftId) : null;
            var snap = new MissionCraftSnapshot { craftId = spec.craftId, exists = craft != null };
            if (craft != null)
            {
                snap.name = craft.name ?? "";
                snap.kind = craft.kind;
                snap.state = craft.state;
                snap.mapId = craft.mapId;
                snap.designId = craft.designId ?? "";
                snap.capabilities = CraftCapabilityService.Get(craft);
            }
            input.craft = snap;
            string designId = !string.IsNullOrEmpty(spec.designId) ? spec.designId : (craft?.designId ?? "");
            CraftDesign? design = string.IsNullOrEmpty(designId) ? null : CraftDesignStore.Instance?.Peek(designId);
            input.design = design;
            FlightStagePlan stagePlan = spec.stagePlan ?? new FlightStagePlan();
            if (stagePlan.IsEmpty && design != null) stagePlan = FlightStagePlanRules.FromDesign(design);
            input.stagePlan = stagePlan;
            FlightProgram? program = spec.program;
            if (program == null || program.actions == null || program.actions.Count == 0)
            {
                LaunchMissionSpec clone = spec.Clone();
                clone.stagePlan = stagePlan.Clone();
                program = ComposeDefaultProgram(clone, design, snap.capabilities, out string composeReason, null, stagePlan);
                input.program = program;
                input.notes.Add("程序为空，已按默认编排检查：" + composeReason);
            }
            else
            {
                input.program = program;
            }
            ValidateTarget(spec, design, input);
            RocketLaunchController? ctrl = Current.Game?.GetComponent<RocketLaunchController>();
            input.launchGuidanceAvailable = ctrl != null;
            if (ctrl == null)
                input.launchGuidanceReason = "当前存档缺少 RocketLaunchController（爬升制导未安装），无法从地表发射。";
            if (rocketSpec != null)
            {
                InspectRocketSpec(rocketSpec, out bool propOk, out string propReason);
                input.propulsionAvailable = propOk;
                input.propulsionReason = propReason;
            }
            bool usesPayload = false;
            if (program?.actions != null)
                for (int i = 0; i < program.actions.Count; i++)
                    if (program.actions[i] != null && program.actions[i].enabled && program.actions[i].actionId == FlightProgramActionIds.PayloadDeploy) usesPayload = true;
            if (usesPayload)
            {
                bool declared = spec.payloads != null && spec.payloads.Count > 0;
                bool designBay = design != null && DesignHasPayloadBay(design);
                if (!declared && !designBay)
                {
                    input.payloadBayAvailable = false;
                    input.payloadBayReason = "程序包含载荷部署，但任务未声明载荷条目，且设计/航天器上没有载荷舱件。";
                }
            }
            return input;
        }

        /// <summary>计划/可行性查询（与执行分开；不改变世界、不创建任务）。</summary>
        public static FlightProgramFeasibility PlanMission(LaunchMissionSpec? spec, RocketDesignSpec? rocketSpec = null)
            => FlightProgramPlanner.Evaluate(BuildPlanInput(spec, rocketSpec));

        private static void ValidateTarget(LaunchMissionSpec spec, CraftDesign? design, FlightPlanInput input)
        {
            LaunchMissionTarget t = spec.target ?? new LaunchMissionTarget();
            CelestialBodyManager? mgr = Current.Game?.GetComponent<CelestialBodyManager>();
            if (t.kind == FlightMissionTargetKind.Orbit || t.kind == FlightMissionTargetKind.Point)
            {
                if (t.bodyId < 0)
                {
                    input.targetValid = false;
                    input.targetReason = "任务目标未指定中心天体。";
                    return;
                }
                if (mgr != null)
                {
                    CelestialBodyInfo? body = mgr.GetBodyById(t.bodyId);
                    if (body == null)
                    {
                        input.targetValid = false;
                        input.targetReason = $"目标天体 #{t.bodyId} 不存在于当前星系。";
                        return;
                    }
                    if (t.kind == FlightMissionTargetKind.Orbit)
                    {
                        double r = t.EffectiveRadiusMeters(body.radius);
                        if (r <= body.radius + 1.0)
                        {
                            input.targetValid = false;
                            input.targetReason = $"目标轨道半径 {r / 1000.0:F0} km 不高于天体表面 {body.radius / 1000.0:F0} km。";
                        }
                    }
                }
            }
            else if (t.kind == FlightMissionTargetKind.Spacecraft)
            {
                if (t.targetCraftId < 0)
                {
                    input.targetValid = false;
                    input.targetReason = "任务目标未指定目标航天器。";
                    return;
                }
                CraftRecord? target = CraftRegistry.Instance?.Get(t.targetCraftId);
                if (target == null)
                {
                    input.targetValid = false;
                    input.targetReason = $"目标航天器 #{t.targetCraftId} 不存在。";
                }
                else if (target.state == CraftState.Destroyed || target.state == CraftState.Merged)
                {
                    input.targetValid = false;
                    input.targetReason = $"目标航天器 #{target.craftId} 状态为 {target.state}，不能作为交会/对接目标。";
                }
            }
        }

        /// <summary>从火箭设计规格看推进器/储罐是否齐全（可行性用；不计算 TWR/ΔV）。</summary>
        public static void InspectRocketSpec(RocketDesignSpec? spec, out bool available, out string reason)
        {
            available = true;
            reason = "";
            if (spec?.parts == null) return;
            bool hasThruster = false, hasTank = false;
            for (int i = 0; i < spec.parts.Count; i++)
            {
                DesignPartSpec? p = spec.parts[i];
                if (p == null) continue;
                string cat = p.category ?? "";
                if (cat == "thruster" || cat == "engine" || cat == "rcs") hasThruster = true;
                if (cat == "tank" || cat == "rcs-tank") hasTank = true;
            }
            if (!hasThruster || !hasTank)
            {
                available = false;
                reason = $"发射设计缺少{(hasThruster ? "" : "推进器")}{(hasThruster || hasTank ? "" : "与")}{(hasTank ? "" : "工质罐")}：至少需要 1 个推进器与 1 个储罐。";
            }
        }

        /// <summary>
        /// 评估分离体编队的实际能力：按真实零件构造临时船籍（不入册），交给 CraftCapabilityService
        /// （读取已装 Part 的 capabilityTags 与子模组注册提供者；缺 Def 不授予能力）。
        /// </summary>
        public static CraftCapabilities EvaluateSeparatedBodyCapabilities(SpaceEntityGroup? group, out string note,
            CraftRecord? sourceCraft = null)
        {
            note = "";
            if (group == null) { note = "分离体编队不存在：无能力。"; return CraftCapabilities.None; }
            var record = new CraftRecord
            {
                craftId = -1,
                name = $"分离体 G{group.GroupId}",
                kind = CraftKind.LaunchVehicle,
                state = CraftState.Ready,
                mapId = -1,
                isBaseCraft = false,
                separatedFromCraftId = sourceCraft?.craftId ?? -1
            };
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            int partCount = 0;
            foreach (int eid in group.GetEntityIds())
            {
                SpaceEntity? entity = sg?.GetEntityById(eid);
                if (entity?.PartsList == null) continue;
                for (int i = 0; i < entity.PartsList.Count; i++)
                {
                    SpacePart? part = entity.PartsList[i];
                    if (part == null || part.isDestroyed) continue;
                    partCount++;
                    record.installedParts.Add(new PartPlacement
                    {
                        instanceId = part.partId.ToString(),
                        defName = part.defName ?? "",
                        stageId = part.stageId,
                        blockId = part.blockId
                    });
                }
            }
            try
            {
                CraftCapabilityReport report = CraftCapabilityService.Evaluate(record);
                note = $"按实际零件/子模组能力评估（{partCount} 件）：{report.Describe()}。";
                return report.capabilities;
            }
            catch (Exception e)
            {
                note = "分离体能力评估异常（不授予能力）：" + e.Message;
                return CraftCapabilities.None;
            }
        }

        /// <summary>按编队找船籍（可选；用于把分离体关联回原航天器）。</summary>
        public static CraftRecord? FindCraftByGroup(int groupId)
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null || groupId < 0) return null;
            for (int i = 0; i < registry.Crafts.Count; i++)
            {
                CraftRecord? c = registry.Crafts[i];
                if (c != null && c.groupId == groupId) return c;
            }
            return null;
        }
    }

    // ──────────────────────────────────────────────────────────────────────
    //  内建动作执行器（真实游戏对接；纯测试可注册自己的替身）
    // ──────────────────────────────────────────────────────────────────────

    /// <summary>点火：确认编队存在、有可用推进，且发射/爬升制导已在册（由 LaunchService 或子模组发射流程启动）。</summary>
    public sealed class IgnitionFlightAction : IFlightProgramAction
    {
        public string ActionId => FlightProgramActionIds.Ignition;
        public string DisplayName => "点火";

        public FlightActionExecutionResult Execute(FlightProgramExecutionContext context, FlightProgramAction action)
        {
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) return FlightActionExecutionResult.Fail("no-space-game", "缺少 SpaceGameComp，无法点火。");
            SpaceEntityGroup? group = sg.GetGroupById(context.groupId);
            if (group == null) return FlightActionExecutionResult.Fail("group-not-found", $"目标编队 G{context.groupId} 不存在，无法点火。");
            if (group.IsCircularOrbit) return FlightActionExecutionResult.Ok("目标编队已在轨，无需再次点火。", $"编队 G{group.GroupId}");
            var src = sg.GetGroupPropulsionSource(group);
            int networks = src?.Networks?.Count ?? 0;
            bool ascentGuidance = false;
            RocketLaunchController? ctrl = Current.Game?.GetComponent<RocketLaunchController>();
            if (ctrl != null)
            {
                for (int i = 0; i < ctrl.ActiveLaunches.Count; i++)
                {
                    RocketLaunchState? st = ctrl.ActiveLaunches[i];
                    if (st != null && st.groupId == context.groupId) { ascentGuidance = true; break; }
                }
            }
            string evidence = $"编队 G{group.GroupId}；推进网络={networks}；爬升制导={(ascentGuidance ? "在册" : "未在册")}";
            if (networks <= 0)
                return FlightActionExecutionResult.Fail("no-propulsion", "编队没有可用推进网络（缺引擎/工质罐），无法点火。", evidence);
            if (!ascentGuidance)
                return FlightActionExecutionResult.Fail("no-ascent-guidance",
                    "未检测到发射/爬升制导（RocketLaunchController 无该编队活动条目）。请通过 LaunchService 或子模组发射流程启动点火。", evidence);
            return FlightActionExecutionResult.Ok("点火完成：发射/爬升制导在册。", evidence);
        }
    }

    /// <summary>分级分离：调用 SpaceGameComp.TrySeparateStageMulti 抛最大级；按实际零件评估各分离体能力并产出子程序候选。</summary>
    public sealed class StageSeparationFlightAction : IFlightProgramAction
    {
        public string ActionId => FlightProgramActionIds.StageSeparation;
        public string DisplayName => "分级分离";

        public FlightActionExecutionResult Execute(FlightProgramExecutionContext context, FlightProgramAction action)
        {
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) return FlightActionExecutionResult.Fail("no-space-game", "缺少 SpaceGameComp，无法分级分离。");
            SpaceEntityGroup? group = sg.GetGroupById(context.groupId);
            if (group == null) return FlightActionExecutionResult.Fail("group-not-found", $"目标编队 G{context.groupId} 不存在，无法分级分离。");
            int currentMax = 0;
            foreach (int eid in group.GetEntityIds())
            {
                SpaceEntity? e = sg.GetEntityById(eid);
                if (e?.PartsList == null) continue;
                int m = StagePartition.MaxStage(e.PartsList);
                if (m > currentMax) currentMax = m;
            }
            if (action.stageId >= 0 && currentMax != action.stageId)
                return FlightActionExecutionResult.Fail("stage-mismatch", $"当前活动级为 {currentMax}，动作要求分离 {action.stageId} 级。", $"编队 G{group.GroupId}");
            if (currentMax <= 0)
                return FlightActionExecutionResult.Fail("single-stage", "当前没有可分离的级（活动级 0）：无需抛级。", $"编队 G{group.GroupId}");
            IReadOnlyList<SpaceEntityGroup> created = sg.TrySeparateStageMulti(group, out string reason);
            if (created == null || created.Count == 0)
            {
                string why = string.IsNullOrEmpty(reason) ? "unknown" : reason;
                return FlightActionExecutionResult.Fail(string.IsNullOrEmpty(reason) ? "separation-rejected" : reason,
                    $"抛级被拒绝：{why}（检查当前级号/保留级/子级在场/分离几何条件）。", $"编队 G{group.GroupId} 当前活动级 {currentMax}");
            }
            CraftRecord? sourceCraft = FlightProgramService.FindCraftByGroup(group.GroupId);
            var result = FlightActionExecutionResult.Ok($"已分离 {currentMax} 级 → {created.Count} 个分离体组。",
                $"母编队 G{group.GroupId} 剩余实体 {group.GetEntityIds().Count}");
            for (int i = 0; i < created.Count; i++)
            {
                SpaceEntityGroup g = created[i];
                CraftCapabilities caps = FlightProgramService.EvaluateSeparatedBodyCapabilities(g, out string capNote, sourceCraft);
                result.separatedBodies.Add(new FlightSeparatedBody
                {
                    bodyId = g.GroupId, stageId = currentMax, label = $"分离级 {currentMax} · G{g.GroupId}",
                    capabilities = caps, capabilityNote = capNote
                });
            }
            return result;
        }
    }

    /// <summary>载荷部署：调用 SpaceGameComp.TryDeployPayload；目标载荷舱由 action.target 指定或自动取第一个已绑定设计的载荷舱。</summary>
    public sealed class PayloadDeployFlightAction : IFlightProgramAction
    {
        public string ActionId => FlightProgramActionIds.PayloadDeploy;
        public string DisplayName => "载荷部署";

        public FlightActionExecutionResult Execute(FlightProgramExecutionContext context, FlightProgramAction action)
        {
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) return FlightActionExecutionResult.Fail("no-space-game", "缺少 SpaceGameComp，无法部署载荷。");
            SpaceEntityGroup? group = sg.GetGroupById(context.groupId);
            if (group == null) return FlightActionExecutionResult.Fail("group-not-found", $"目标编队 G{context.groupId} 不存在，无法部署载荷。");
            int wantPartId = -1;
            if (!string.IsNullOrWhiteSpace(action.target)) int.TryParse(action.target.Trim(), out wantPartId);
            SpacePart? bay = null;
            foreach (int eid in group.GetEntityIds())
            {
                SpaceEntity? e = sg.GetEntityById(eid);
                if (e?.PartsList == null) continue;
                for (int i = 0; i < e.PartsList.Count; i++)
                {
                    SpacePart? part = e.PartsList[i];
                    if (part == null || part.isDestroyed) continue;
                    if (wantPartId > 0 && part.partId != wantPartId) continue;
                    PayloadBayComponentData? comp = part.GetComponent<PayloadBayComponentData>();
                    if (comp == null) continue;
                    if (wantPartId <= 0 && comp.payloadDesignId <= 0) continue;
                    bay = part;
                    break;
                }
                if (bay != null) break;
            }
            if (bay == null)
                return FlightActionExecutionResult.Fail("payload-bay-not-found",
                    wantPartId > 0 ? $"未找到可用载荷舱部件 #{wantPartId}（不存在/已损毁/不是载荷舱）。"
                        : "编队上没有绑定载荷设计的载荷舱（检查载荷舱部件是否完好并绑定载荷设计）。", $"编队 G{group.GroupId}");
            SpaceEntityGroup? deployed = sg.TryDeployPayload(group, bay, out string reason);
            if (deployed == null)
                return FlightActionExecutionResult.Fail(string.IsNullOrEmpty(reason) ? "payload-deploy-rejected" : reason,
                    $"载荷部署被拒绝：{reason}（检查载荷舱设计绑定、载荷注册表与部件完好）。", $"载荷舱部件 #{bay.partId}");
            return FlightActionExecutionResult.Ok($"载荷已部署：新编队 G{deployed.GroupId}。",
                $"母编队 G{group.GroupId}；载荷舱部件 #{bay.partId} 已移除", $"新编队 G{deployed.GroupId}");
        }
    }

    /// <summary>后端自动抛级：调用 SpaceGameComp.SetAutoStage（组上油比/最少秒配置 → 后端按油尽抛级）。</summary>
    public sealed class AutoStageFlightAction : IFlightProgramAction
    {
        public string ActionId => FlightProgramActionIds.AutoStage;
        public string DisplayName => "后端自动抛级";

        public FlightActionExecutionResult Execute(FlightProgramExecutionContext context, FlightProgramAction action)
        {
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) return FlightActionExecutionResult.Fail("no-space-game", "缺少 SpaceGameComp，无法启用自动抛级。");
            SpaceEntityGroup? group = sg.GetGroupById(context.groupId);
            if (group == null) return FlightActionExecutionResult.Fail("group-not-found", $"目标编队 G{context.groupId} 不存在，无法启用自动抛级。");
            sg.SetAutoStage(group, true);
            return FlightActionExecutionResult.Ok(
                $"已启用后端自动抛级（油比阈值 {group.autoStageFuelFraction:F3}，最少 {group.autoStageMinSeconds:F1}s）。",
                $"编队 G{group.GroupId}；autoStageEnabled={group.autoStageEnabled}");
        }
    }

    /// <summary>交会：用公开 Guidance API（PhysicsCommands.EngageRendezvous）登记并接合交会引导；目标由 action.target 或任务目标给出。</summary>
    public sealed class RendezvousFlightAction : IFlightProgramAction
    {
        public string ActionId => FlightProgramActionIds.Rendezvous;
        public string DisplayName => "交会";

        public FlightActionExecutionResult Execute(FlightProgramExecutionContext context, FlightProgramAction action)
        {
            int targetGroupId = -1;
            if (!string.IsNullOrWhiteSpace(action.target)) int.TryParse(action.target.Trim(), out targetGroupId);
            LaunchMissionTarget? target = context.mission?.target;
            if (targetGroupId <= 0 && target != null)
            {
                targetGroupId = target.targetGroupId;
                if (targetGroupId <= 0 && target.targetCraftId >= 0)
                {
                    CraftRecord? tc = CraftRegistry.Instance?.Get(target.targetCraftId);
                    targetGroupId = tc?.groupId ?? -1;
                }
            }
            if (targetGroupId <= 0)
                return FlightActionExecutionResult.Fail("rendezvous-target-missing", "未指定交会目标编队（动作 target 或任务目标航天器）。");
            if (targetGroupId == context.groupId)
                return FlightActionExecutionResult.Fail("rendezvous-self", "交会目标不能是自身编队。");
            int tick = (int)Math.Round(context.physicsTick);
            bool ok = PhysicsCommands.EngageRendezvous(context.groupId, targetGroupId, tick);
            if (!ok)
                return FlightActionExecutionResult.Fail("rendezvous-rejected", $"交会引导登记失败（自身 G{context.groupId} 或目标 G{targetGroupId} 不存在）。");
            return FlightActionExecutionResult.Ok($"已登记并接合交会引导：G{context.groupId} → G{targetGroupId}。",
                $"物理 tick={tick}");
        }
    }

    /// <summary>回收：框架不提供回收设备/程序；转交子模组注册的 IFlightRecoveryHandler，无处理器时明确拒绝并说明方向。</summary>
    public sealed class RecoveryFlightAction : IFlightProgramAction
    {
        public string ActionId => FlightProgramActionIds.Recovery;
        public string DisplayName => "回收处置";

        public FlightActionExecutionResult Execute(FlightProgramExecutionContext context, FlightProgramAction action)
        {
            IReadOnlyList<IFlightRecoveryHandler> handlers = FlightRecoveryHandlerRegistry.Handlers;
            if (handlers.Count == 0)
                return FlightActionExecutionResult.Fail("recovery-unavailable",
                    "未注册回收处置程序/设备：框架不提供回收能力，需由子模组注册 IFlightRecoveryHandler 或定义自己的分离体回收程序。",
                    $"目标编队 G{context.groupId}");
            var reasons = new List<string>();
            for (int i = 0; i < handlers.Count; i++)
            {
                IFlightRecoveryHandler h = handlers[i];
                if (h == null) continue;
                try
                {
                    if (!h.CanHandle(context, action, out string why))
                    {
                        if (!string.IsNullOrWhiteSpace(why)) reasons.Add($"{h.Id}：{why}");
                        continue;
                    }
                    FlightActionExecutionResult result = h.Execute(context, action);
                    return result ?? FlightActionExecutionResult.Fail("null-result", $"回收处理器 `{h.Id}` 返回空结果。");
                }
                catch (Exception e)
                {
                    reasons.Add($"{h.Id} 异常：{e.Message}");
                }
            }
            return FlightActionExecutionResult.Fail("no-recovery-handler",
                "没有可处置该目标的回收程序：" + (reasons.Count > 0 ? string.Join("；", reasons) : "没有任何处理器适用") + "。",
                $"目标编队 G{context.groupId}");
        }
    }
}

