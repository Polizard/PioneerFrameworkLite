using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using Xunit;

namespace PioneerFramework.Pure.Tests
{
    /// <summary>阶段二 S05 飞行程序纯核测试：分级导出、默认编排、触发条件、手动接管/交还、分项独立、分离体子程序选择、可行性原因。</summary>
    public sealed class FlightProgramCoreTests
    {
        // ── 测试替身 ──
        private sealed class TestAction : IFlightProgramAction
        {
            private readonly Func<FlightProgramExecutionContext, FlightProgramAction, FlightActionExecutionResult>? handler;
            public int calls;
            public TestAction(string id, Func<FlightProgramExecutionContext, FlightProgramAction, FlightActionExecutionResult>? handler = null)
            {
                ActionId = id;
                this.handler = handler;
            }
            public string ActionId { get; }
            public string DisplayName => "测试动作 " + ActionId;
            public FlightActionExecutionResult Execute(FlightProgramExecutionContext context, FlightProgramAction action)
            {
                calls++;
                return handler != null ? handler(context, action) : FlightActionExecutionResult.Ok("测试动作完成");
            }
        }

        private sealed class TestCondition : IFlightTriggerCondition
        {
            public bool value = true;
            public int evaluations;
            public string ConditionId { get; }
            public string DisplayName => "测试条件 " + ConditionId;
            public TestCondition(string id) { ConditionId = id; }
            public bool Evaluate(FlightProgramContext context, FlightTriggerCondition condition, out string reason)
            {
                evaluations++;
                reason = value ? "" : "测试条件未满足";
                return value;
            }
        }

        private sealed class AutoRecoveryProgram : SeparatedBodyProgramBase
        {
            private readonly string actionId;
            public override string ProgramId => "test.auto-recovery";
            public override string DisplayName => "自主回收（测试）";
            public override int Priority => 10;
            public override CraftCapabilities RequiredCapabilities => CraftCapabilities.Autonomous;
            public AutoRecoveryProgram(string actionId) { this.actionId = actionId; }
            public override FlightProgram? ComposeProgram(FlightSeparatedBodyState body)
            {
                var program = new FlightProgram { programId = ProgramId, name = DisplayName };
                program.actions.Add(new FlightProgramAction
                {
                    id = ProgramId + ".recover", actionId = actionId, label = "自主回收",
                    outcomeKind = FlightOutcomeKind.Recovery
                });
                return program;
            }
        }

        private sealed class RemoteRecoveryProgram : SeparatedBodyProgramBase
        {
            public override string ProgramId => "test.remote-recovery";
            public override string DisplayName => "遥控回收（测试）";
            public override int Priority => 5;
            public override CraftCapabilities AnyOfCapabilities => CraftCapabilities.RemoteControl | CraftCapabilities.Communication;
            public override FlightProgram? ComposeProgram(FlightSeparatedBodyState body)
            {
                return new FlightProgram
                {
                    programId = ProgramId, name = DisplayName,
                    actions = new List<FlightProgramAction> { new() { id = "remote-1", actionId = "test.remote-action", label = "遥控回收" } }
                };
            }
        }

        private static void Register(params TestAction[] actions)
        {
            foreach (TestAction a in actions)
                Assert.True(FlightProgramActionRegistry.Register(a, out string error), error);
        }

        private static void Unregister(params TestAction[] actions)
        {
            foreach (TestAction a in actions) FlightProgramActionRegistry.Unregister(a.ActionId);
        }

        private static CraftDesign TwoStageDesign()
        {
            var design = new CraftDesign { designId = "design-two-stage", name = "两级演示火箭", revision = 3 };
            design.parts.Add(new PartPlacement { instanceId = "upper", defName = "part", stageId = 0, blockId = 0 });
            design.parts.Add(new PartPlacement { instanceId = "tank-1", defName = "part", stageId = 1, blockId = 0 });
            design.parts.Add(new PartPlacement { instanceId = "thruster-1", defName = "part", stageId = 1, blockId = 0 });
            return design;
        }

        // ── 结构分级导出/恢复 ──
        [Fact]
        public void StagePlanExportsBlocksAndRestoresDesignBoundaries()
        {
            var design = new CraftDesign { designId = "d-stage", name = "三级火箭", revision = 7 };
            design.parts.Add(new PartPlacement { instanceId = "core", defName = "p", stageId = 0, blockId = 0 });
            design.parts.Add(new PartPlacement { instanceId = "b1", defName = "p", stageId = 1, blockId = 0 });
            design.parts.Add(new PartPlacement { instanceId = "b2", defName = "p", stageId = 1, blockId = 1 });
            design.parts.Add(new PartPlacement { instanceId = "b3", defName = "p", stageId = 1, blockId = 2 });
            design.parts.Add(new PartPlacement { instanceId = "cancelled", defName = "p", stageId = 2, blockId = 0, cancelled = true });

            FlightStagePlan plan = FlightStagePlanRules.FromDesign(design);
            Assert.Equal("d-stage", plan.designId);
            Assert.Equal(7, plan.designRevision);
            Assert.Equal(1, plan.maxStageId);
            Assert.Equal(2, plan.stages.Count);
            Assert.Equal(1, plan.stages[0].stageId);            // 发射先抛大号级
            Assert.Equal(3, plan.stages[0].blocks.Count);
            Assert.Equal(new[] { "b1", "b2", "b3" }, plan.stages[0].blocks.SelectMany(b => b.partIds));
            Assert.Equal(0, plan.stages[1].stageId);
            Assert.Equal(new[] { "core" }, plan.stages[1].partIds);
            Assert.Empty(FlightStagePlanRules.Validate(plan));

            List<CraftStructureStage> shared = FlightStagePlanRules.ToStructureStages(plan);
            Assert.Equal(2, shared.Count);
            Assert.Equal(1, shared[0].stageId);
            Assert.Equal(3, shared[0].partIds.Count);

            var reset = new CraftDesign { designId = "copy" };
            foreach (PartPlacement p in design.parts)
                reset.parts.Add(new PartPlacement { instanceId = p.instanceId, defName = p.defName, stageId = 9, blockId = 9 });
            Assert.Equal(4, FlightStagePlanRules.ApplyToDesign(reset, plan)); // 取消件不在计划里，保持原样
            Assert.Equal(1, reset.FindPart("b2")!.stageId);
            Assert.Equal(1, reset.FindPart("b2")!.blockId);
            Assert.Equal(0, reset.FindPart("core")!.stageId);
            Assert.Equal(9, reset.FindPart("cancelled")!.stageId);

            var layout = new CraftLayoutSnapshot { sourceDesignId = "d-stage", sourceName = "三级火箭", sourceRevision = 7, parts = design.parts };
            FlightStagePlan fromLayout = FlightStagePlanRules.FromLayout(layout);
            Assert.Equal(plan.stages.Count, fromLayout.stages.Count);
            Assert.Equal(3, fromLayout.stages[0].blocks.Count);

            var labeled = FlightStagePlanRules.FromParts(design.parts, "d-stage", "三级火箭", 7,
                new[] { new CraftStructureStage { stageId = 1, label = "助推器" }, new CraftStructureStage { stageId = 0, label = "上面级" } });
            Assert.Equal("助推器", labeled.FindStage(1)!.label);
            Assert.Equal("上面级", labeled.FindStage(0)!.label);
            Assert.Contains("级 1(助推器)", FlightStagePlanRules.Describe(labeled));
        }

        // ── 默认程序自动编排 ──
        [Fact]
        public void DefaultComposerBuildsIgnitionSeparationAndPayloadActions()
        {
            CraftDesign design = TwoStageDesign();
            var payload = new FlightPayloadSpec { payloadId = "payload-1", payloadBayPartId = 7, description = "试验卫星" };
            var spec = new LaunchMissionSpec
            {
                missionName = "默认编排", designId = design.designId,
                target = new LaunchMissionTarget { kind = FlightMissionTargetKind.Orbit, bodyId = 1, altitudeMeters = 200000.0 },
                payloads = new List<FlightPayloadSpec> { payload }
            };
            var context = new FlightProgramCompositionContext
            {
                spec = spec, design = design, stagePlan = FlightStagePlanRules.FromDesign(design),
                hasPayload = true, payloads = spec.payloads, craftCapabilities = CraftCapabilities.Launch
            };
            FlightProgram program = FlightProgramDefaults.Compose(context, out string reason);
            Assert.Contains("分级", reason);
            Assert.Equal(3, program.actions.Count); // 点火 + 1 级分离（级 0 不分离）+ 载荷
            Assert.Equal(FlightProgramActionIds.Ignition, program.actions[0].actionId);
            Assert.Equal(FlightProgramActionIds.StageSeparation, program.actions[1].actionId);
            Assert.Equal(1, program.actions[1].stageId);
            Assert.Equal(FlightProgramActionIds.PayloadDeploy, program.actions[2].actionId);
            Assert.Equal("7", program.actions[2].target);
            Assert.Equal(FlightOutcomeKind.PayloadDeployment, program.actions[2].outcomeKind);
            Assert.Contains(program.actions[1].triggers, t => t.conditionId == FlightTriggerConditionIds.Fuel && t.compare == FlightComparison.LessOrEqual && Math.Abs(t.value - 0.02) < 1e-9);
            Assert.Contains(program.actions[1].triggers, t => t.conditionId == FlightTriggerConditionIds.Stage && t.stageId == 1);
            Assert.Contains(program.actions[2].triggers, t => t.conditionId == FlightTriggerConditionIds.Orbit);
            Assert.Contains(program.actions[2].triggers, t => t.conditionId == FlightTriggerConditionIds.Stage && t.stageId == 0);
            Assert.All(program.actions, a => Assert.False(string.IsNullOrEmpty(a.id)));
            Assert.Equal(program.actions.Select(a => a.id).Distinct().Count(), program.actions.Count);

            // 无载荷时只编排点火 + 分级
            context.hasPayload = false; context.payloads = new List<FlightPayloadSpec>();
            FlightProgram noPayload = FlightProgramDefaults.Compose(context, out _);
            Assert.Equal(2, noPayload.actions.Count);
            Assert.DoesNotContain(noPayload.actions, a => a.actionId == FlightProgramActionIds.PayloadDeploy);

            // 单级设计：点火 + 载荷（只按入轨触发，不带级号条件）
            var single = new CraftDesign { designId = "single", name = "单级" };
            single.parts.Add(new PartPlacement { instanceId = "s0", defName = "p", stageId = 0 });
            context.design = single; context.stagePlan = FlightStagePlanRules.FromDesign(single); context.hasPayload = true; context.payloads = new List<FlightPayloadSpec> { payload };
            FlightProgram singleProgram = FlightProgramDefaults.Compose(context, out _);
            Assert.Equal(2, singleProgram.actions.Count);
            var deploy = singleProgram.actions.Single(a => a.actionId == FlightProgramActionIds.PayloadDeploy);
            Assert.Single(deploy.triggers);
            Assert.Equal(FlightTriggerConditionIds.Orbit, deploy.triggers[0].conditionId);
        }

        // ── 触发条件 ──
        [Fact]
        public void BuiltInAndCustomTriggersEvaluateWithReasons()
        {
            var ctx = new FlightProgramContext { missionTimeSeconds = 5.0, altitudeMeters = 1000.0, fuelFraction = 0.01, currentStageId = 1, stageSeparationCount = 1 };
            Assert.True(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.TimeAtLeast(5.0), ctx, out _));
            Assert.False(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.TimeAtLeast(5.5), ctx, out string timeReason));
            Assert.Contains("任务时间", timeReason);
            Assert.True(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.AltitudeAtLeast(1000.0), ctx, out _));
            Assert.False(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.AltitudeAtLeast(2000.0), ctx, out _));
            Assert.False(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.OrbitReached(), ctx, out string orbitReason));
            Assert.Contains("入轨", orbitReason);
            ctx.hasOrbit = true;
            Assert.True(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.OrbitReached(), ctx, out _));
            Assert.True(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.StageAtMost(1), ctx, out _));
            Assert.False(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.StageAtMost(0), ctx, out _));
            Assert.True(FlightTriggerEvaluator.Evaluate(new FlightTriggerCondition { conditionId = FlightTriggerConditionIds.Stage, stageId = -1, value = 1 }, ctx, out _));
            Assert.True(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.FuelAtMost(0.02), ctx, out _));
            Assert.False(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.FuelAtMost(0.005), ctx, out _));
            var unknownFuel = new FlightProgramContext { fuelFraction = double.NaN };
            Assert.False(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.FuelAtMost(0.02), unknownFuel, out string nanReason));
            Assert.Contains("未知", nanReason);

            string customId = "test.cond." + Guid.NewGuid().ToString("N");
            var custom = new TestCondition(customId);
            Assert.False(FlightTriggerEvaluator.IsKnown(customId));
            Assert.False(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.Custom(customId), ctx, out string missingReason));
            Assert.Contains("未注册", missingReason);
            Assert.True(FlightProgramTriggerRegistry.Register(custom, out string error), error);
            try
            {
                Assert.True(FlightTriggerEvaluator.IsKnown(customId));
                Assert.True(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.Custom(customId, "key"), ctx, out _));
                Assert.Equal(1, custom.evaluations);
                custom.value = false;
                Assert.False(FlightTriggerEvaluator.Evaluate(FlightTriggerCondition.Custom(customId), ctx, out string customReason));
                Assert.Contains("测试条件未满足", customReason);
            }
            finally { FlightProgramTriggerRegistry.Unregister(customId); }
            Assert.False(FlightTriggerEvaluator.IsKnown(customId));
        }

        // ── 默认程序执行 + 分项独立 ──
        [Fact]
        public void RunnerAutoAdvancesDefaultProgramAndKeepsOutcomesIndependent()
        {
            var body = new FlightSeparatedBody { bodyId = 101, stageId = 1, label = "一级", capabilities = CraftCapabilities.None };
            var ignition = new TestAction(FlightProgramActionIds.Ignition);
            var separation = new TestAction(FlightProgramActionIds.StageSeparation, (_, _) =>
            {
                FlightActionExecutionResult r = FlightActionExecutionResult.Ok("一级分离完成");
                r.separatedBodies.Add(body);
                return r;
            });
            var payload = new TestAction(FlightProgramActionIds.PayloadDeploy);
            Register(ignition, separation, payload);
            try
            {
                CraftDesign design = TwoStageDesign();
                var spec = new LaunchMissionSpec
                {
                    missionName = "runner-default", designId = design.designId,
                    target = new LaunchMissionTarget { kind = FlightMissionTargetKind.Orbit, bodyId = 1, altitudeMeters = 200000.0 },
                    payloads = new List<FlightPayloadSpec> { new() { payloadId = "p1", description = "载荷" } }
                };
                var comp = new FlightProgramCompositionContext
                {
                    spec = spec, design = design, stagePlan = FlightStagePlanRules.FromDesign(design),
                    hasPayload = true, payloads = spec.payloads, craftCapabilities = CraftCapabilities.Launch
                };
                FlightProgram program = FlightProgramDefaults.Compose(comp, out _);
                spec.program = program;
                string ignitionId = program.actions.Single(a => a.actionId == FlightProgramActionIds.Ignition).id;
                string payloadId = program.actions.Single(a => a.actionId == FlightProgramActionIds.PayloadDeploy).id;

                var runner = new FlightProgramRunner();
                runner.Start(1, 100.0);
                var tick = new FlightProgramTickInput
                {
                    physicsTick = 100.0, mission = spec,
                    main = new FlightProgramContext { groupId = 1, altitudeMeters = 0.0, fuelFraction = 1.0, currentStageId = 1 }
                };
                runner.Tick(program, tick);
                Assert.Equal(1, ignition.calls);
                Assert.Equal(FlightActionState.Succeeded, runner.StateOf(ignitionId));
                Assert.Equal(0, separation.calls);
                Assert.Equal(0, payload.calls);
                Assert.Equal(0.0, runner.missionTimeSeconds);

                tick.physicsTick = 110.0;
                tick.main.fuelFraction = 0.01;
                tick.main.currentStageId = 1;
                runner.Tick(program, tick);
                Assert.Equal(1, separation.calls);
                Assert.Equal(1, runner.stageSeparationCount);
                FlightSeparatedBodyState state = Assert.Single(runner.bodies);
                Assert.Equal(101, state.bodyId);
                Assert.Equal(NoOpSeparatedBodyProgram.Id, state.programId);
                Assert.True(state.noOpProgram);
                Assert.True(state.programFinished);
                Assert.Equal(10.0, runner.missionTimeSeconds);

                tick.physicsTick = 120.0;
                tick.main.hasOrbit = true;
                tick.main.currentStageId = 0;
                tick.main.radiusMeters = 6571000.0;
                tick.main.altitudeMeters = 200000.0;
                tick.main.speedMetersPerSecond = 7780.0;
                FlightProgramTickResult result = runner.Tick(program, tick);
                Assert.True(result.orbitRecorded);
                Assert.Equal(1, payload.calls);
                Assert.Equal(FlightActionState.Succeeded, runner.StateOf(payloadId));
                Assert.Equal(FlightOutcomeStatus.Succeeded, runner.results.StatusOf(FlightOutcomeKind.ActualOrbit));
                Assert.Equal(FlightOutcomeStatus.Succeeded, runner.results.StatusOf(FlightOutcomeKind.PayloadDeployment));
                Assert.Contains("入轨", runner.results.LatestOf(FlightOutcomeKind.ActualOrbit)!.message);
                Assert.True(runner.IsTerminal);
                Assert.Equal(FlightMissionControlState.Completed, runner.controlState);

                // 只追加 Recovery 失败：不得抹去入轨/载荷成功。
                runner.results.Record(FlightOutcomeKind.Recovery, FlightOutcomeStatus.Failed, "一级回收失败", 25.0, 125.0, 101, "回收设备失效", "test.recovery");
                Assert.Equal(FlightOutcomeStatus.Failed, runner.results.StatusOf(FlightOutcomeKind.Recovery));
                Assert.Equal(FlightOutcomeStatus.Succeeded, runner.results.StatusOf(FlightOutcomeKind.ActualOrbit));
                Assert.Equal(FlightOutcomeStatus.Succeeded, runner.results.StatusOf(FlightOutcomeKind.PayloadDeployment));
                Assert.Equal(FlightOutcomeStatus.Pending, runner.results.StatusOf(FlightOutcomeKind.Rendezvous));
                Assert.Contains("实际入轨=成功", runner.results.Describe());
                Assert.Contains("回收=失败", runner.results.Describe());
            }
            finally { Unregister(ignition, separation, payload); }
        }

        // ── 手动接管 / 交还 ──
        [Fact]
        public void ManualTakeOverPausesAutoAndReturnControlContinuesFromCurrentState()
        {
            var first = new TestAction("test.first");
            var second = new TestAction("test.second");
            Register(first, second);
            try
            {
                var spec = new LaunchMissionSpec
                {
                    missionName = "takeover",
                    target = new LaunchMissionTarget { kind = FlightMissionTargetKind.Point, bodyId = 1 },
                    program = new FlightProgram
                    {
                        programId = "takeover-program", name = "接管测试",
                        actions = new List<FlightProgramAction>
                        {
                            new() { id = "a1", actionId = first.ActionId, label = "第一步", triggers = new List<FlightTriggerCondition> { FlightTriggerCondition.TimeAtLeast(0.0) } },
                            new() { id = "a2", actionId = second.ActionId, label = "第二步", triggers = new List<FlightTriggerCondition> { FlightTriggerCondition.TimeAtLeast(10.0), FlightTriggerCondition.FuelAtMost(0.02) } }
                        }
                    }
                };
                FlightProgram program = spec.program!;
                var runner = new FlightProgramRunner();
                runner.Start(9, 0.0);
                var tick = new FlightProgramTickInput
                {
                    physicsTick = 0.0, mission = spec,
                    main = new FlightProgramContext { groupId = 9, fuelFraction = 1.0, altitudeMeters = 100.0 }
                };
                runner.Tick(program, tick);
                Assert.Equal(1, first.calls);
                Assert.Equal(FlightActionState.Succeeded, runner.StateOf("a1"));
                Assert.Equal(FlightActionState.Pending, runner.StateOf("a2"));

                tick.physicsTick = 5.0; tick.main.fuelFraction = 0.01;
                runner.Tick(program, tick);
                Assert.Equal(0, second.calls);
                Assert.Equal(5.0, runner.missionTimeSeconds);

                Assert.True(runner.TakeOver(out string takeReason));
                Assert.Contains("手动接管", takeReason);
                Assert.Equal(FlightMissionControlState.Manual, runner.controlState);
                Assert.Equal(1, runner.takeOverCount);

                tick.physicsTick = 20.0; tick.main.fuelFraction = 0.01;
                runner.Tick(program, tick);
                Assert.Equal(0, second.calls);                      // 手动接管时自动动作暂停
                Assert.Equal(FlightMissionControlState.Manual, runner.controlState);
                Assert.Equal(20.0, runner.missionTimeSeconds);       // 任务时间不重置
                Assert.Equal(FlightActionState.Pending, runner.StateOf("a2"));

                Assert.True(runner.ReturnControl(out string returnReason));
                Assert.Contains("交还", returnReason);
                Assert.Equal(FlightMissionControlState.Returned, runner.controlState);
                Assert.Equal(1, runner.returnCount);

                tick.physicsTick = 30.0; tick.main.fuelFraction = 0.01;
                runner.Tick(program, tick);
                Assert.Equal(1, second.calls);                       // 按真实当前状态继续：时间仍从 30s 计，不回到起点
                Assert.Equal(1, first.calls);                        // 已完成动作不重跑
                Assert.Equal(30.0, runner.missionTimeSeconds);
                Assert.Equal(FlightActionState.Succeeded, runner.StateOf("a2"));
                // 目标点无需入轨：两步完成即结束（交还后的自动推进在同一物理步完成）。
                Assert.Equal(FlightMissionControlState.Completed, runner.controlState);
                Assert.False(runner.TakeOver(out string lateReason));
                Assert.Contains("已结束", lateReason);
                Assert.False(runner.ReturnControl(out _));
            }
            finally { Unregister(first, second); }
        }

        // ── 分离体子程序选择（按实际能力）──
        [Fact]
        public void SeparatedBodyProgramSelectionUsesActualCapabilities()
        {
            var auto = new AutoRecoveryProgram("test.auto-action");
            var remote = new RemoteRecoveryProgram();
            Assert.True(SeparatedBodyProgramRegistry.Register(auto, out string e1), e1);
            Assert.True(SeparatedBodyProgramRegistry.Register(remote, out string e2), e2);
            try
            {
                Assert.True(SeparatedBodyProgramRegistry.TrySelect(new FlightSeparatedBodyState { bodyId = 1, capabilities = CraftCapabilities.Autonomous }, out ISeparatedBodyProgram? selected, out string reason));
                Assert.Equal("test.auto-recovery", selected!.ProgramId);
                Assert.Contains("按实际能力", reason);

                Assert.True(SeparatedBodyProgramRegistry.TrySelect(new FlightSeparatedBodyState { bodyId = 2, capabilities = CraftCapabilities.RemoteControl | CraftCapabilities.Communication }, out selected, out _));
                Assert.Equal("test.remote-recovery", selected!.ProgramId);

                Assert.True(SeparatedBodyProgramRegistry.TrySelect(new FlightSeparatedBodyState { bodyId = 3, capabilities = CraftCapabilities.Autonomous | CraftCapabilities.RemoteControl }, out selected, out _));
                Assert.Equal("test.auto-recovery", selected!.ProgramId); // 优先级高者先

                bool handled = SeparatedBodyProgramRegistry.TrySelect(new FlightSeparatedBodyState { bodyId = 4, capabilities = CraftCapabilities.None }, out selected, out string noCapReason);
                Assert.False(handled);
                Assert.Equal(NoOpSeparatedBodyProgram.Id, selected!.ProgramId);
                Assert.Contains("缺少", noCapReason);

                Assert.Contains(SeparatedBodyProgramRegistry.Programs, p => p.ProgramId == NoOpSeparatedBodyProgram.Id);
                Assert.True(SeparatedBodyProgramRegistry.Programs.Count >= 3, "应包含 auto/remote/no-op 三个程序");
            }
            finally
            {
                SeparatedBodyProgramRegistry.Unregister(auto.ProgramId);
                SeparatedBodyProgramRegistry.Unregister(remote.ProgramId);
            }
        }

        [Fact]
        public void RunnerRunsSelectedSeparatedBodyProgramAndKeepsRecoveryIndependent()
        {
            var sep = new TestAction("test.sep", (_, _) =>
            {
                FlightActionExecutionResult r = FlightActionExecutionResult.Ok("分离");
                r.separatedBodies.Add(new FlightSeparatedBody { bodyId = 201, stageId = 1, capabilities = CraftCapabilities.Autonomous });
                r.separatedBodies.Add(new FlightSeparatedBody { bodyId = 202, stageId = 1, capabilities = CraftCapabilities.None });
                return r;
            });
            var bodyRecovery = new TestAction("test.auto-action", (_, _) => FlightActionExecutionResult.Fail("recovery-lost", "回收失败：回收设备损坏"));
            var auto = new AutoRecoveryProgram(bodyRecovery.ActionId);
            Register(sep, bodyRecovery);
            Assert.True(SeparatedBodyProgramRegistry.Register(auto, out string err), err);
            try
            {
                var spec = new LaunchMissionSpec
                {
                    missionName = "body-subprogram",
                    target = new LaunchMissionTarget { kind = FlightMissionTargetKind.Point, bodyId = 1 },
                    program = new FlightProgram
                    {
                        programId = "body-test", name = "分离体测试",
                        actions = new List<FlightProgramAction> { new() { id = "sep-1", actionId = sep.ActionId, label = "分离" } }
                    }
                };
                FlightProgram program = spec.program!;
                var runner = new FlightProgramRunner();
                runner.Start(5, 0.0);
                var tick = new FlightProgramTickInput
                {
                    physicsTick = 0.0, mission = spec,
                    main = new FlightProgramContext { groupId = 5, currentStageId = 1, fuelFraction = 0.01 }
                };
                runner.Tick(program, tick);
                Assert.Equal(2, runner.bodies.Count);
                FlightSeparatedBodyState autoBody = runner.FindBody(201)!;
                FlightSeparatedBodyState noOpBody = runner.FindBody(202)!;
                Assert.Equal("test.auto-recovery", autoBody.programId);
                Assert.False(autoBody.programFinished);

                Assert.Equal(NoOpSeparatedBodyProgram.Id, noOpBody.programId);
                Assert.True(noOpBody.programFinished);
                Assert.Equal(0, bodyRecovery.calls);

                tick.physicsTick = 5.0;
                tick.bodyContexts[201] = new FlightProgramContext { groupId = 201, groupExists = true, groupActive = true };
                runner.Tick(program, tick);
                Assert.Equal(1, bodyRecovery.calls);
                Assert.True(autoBody.programFinished);
                Assert.Equal(FlightActionState.Failed, runner.StateOfBody(201, "test.auto-recovery.recover"));
                Assert.Equal(FlightOutcomeStatus.Failed, runner.results.StatusOf(FlightOutcomeKind.Recovery));
                FlightOutcomeRecord recovery = runner.results.LatestOf(FlightOutcomeKind.Recovery)!;
                Assert.Contains("回收失败", recovery.message);
                Assert.Contains("分离体 G201", string.Join("；", recovery.evidence));
                Assert.Equal(FlightMissionControlState.Completed, runner.controlState); // 分离体回收失败不抹去主任务完成
            }
            finally
            {
                Unregister(sep, bodyRecovery);
                SeparatedBodyProgramRegistry.Unregister(auto.ProgramId);
            }
        }

        // ── 计划/可行性 ──
        [Fact]
        public void PlanReportsInfeasibleReasonsAndImprovementSuggestions()
        {
            var action = new TestAction("test.plan-action");
            Register(action);
            try
            {
                FlightProgram ValidProgram() => new()
                {
                    programId = "plan", name = "规划测试",
                    actions = new List<FlightProgramAction>
                    {
                        new() { id = "p1", actionId = action.ActionId, label = "第一步", triggers = new List<FlightTriggerCondition> { FlightTriggerCondition.TimeAtLeast(0.0) } }
                    }
                };
                LaunchMissionSpec Spec() => new()
                {
                    missionName = "规划", craftId = 3,
                    target = new LaunchMissionTarget { kind = FlightMissionTargetKind.Orbit, bodyId = 1, altitudeMeters = 200000.0 },
                    program = ValidProgram()
                };
                MissionCraftSnapshot ReadyCraft() => new() { craftId = 3, exists = true, name = "成品", state = CraftState.Ready, capabilities = CraftCapabilities.Launch };
                FlightPlanInput FeasibleInput() => new()
                {
                    spec = Spec(), craft = ReadyCraft(), program = ValidProgram(), targetValid = true,
                    launchGuidanceAvailable = true, propulsionAvailable = true, payloadBayAvailable = true
                };

                FlightProgramFeasibility ok = FlightProgramPlanner.Evaluate(FeasibleInput());
                Assert.True(ok.feasible, ok.summary);
                Assert.Equal(FlightOutcomeStatus.Pending, new FlightMissionResults().StatusOf(FlightOutcomeKind.ActualOrbit));

                FlightPlanInput missingCraft = FeasibleInput();
                missingCraft.craft = new MissionCraftSnapshot { craftId = 3, exists = false, state = CraftState.Ready };
                FlightProgramFeasibility missing = FlightProgramPlanner.Evaluate(missingCraft);
                Assert.False(missing.feasible);
                Assert.Contains(missing.blockers, b => b.Contains("不存在"));
                Assert.NotEmpty(missing.suggestions);

                FlightPlanInput unfinished = FeasibleInput();
                unfinished.craft = new MissionCraftSnapshot { craftId = 3, exists = true, state = CraftState.UnderConstruction, name = "在建船" };
                FlightProgramFeasibility under = FlightProgramPlanner.Evaluate(unfinished);
                Assert.False(under.feasible);
                Assert.Contains(under.blockers, b => b.Contains("尚未完工"));
                Assert.Contains(under.suggestions, s => s.Contains("成品航天器"));

                FlightPlanInput noGuidance = FeasibleInput();
                noGuidance.launchGuidanceAvailable = false;
                noGuidance.launchGuidanceReason = "缺少 RocketLaunchController";
                FlightProgramFeasibility guidance = FlightProgramPlanner.Evaluate(noGuidance);
                Assert.Contains(guidance.blockers, b => b.Contains("制导"));
                Assert.Contains(guidance.suggestions, s => s.Contains("制导"));

                FlightPlanInput lowDv = FeasibleInput();
                lowDv.availableDeltaV = 1000.0; lowDv.requiredDeltaV = 2500.0;
                FlightProgramFeasibility dv = FlightProgramPlanner.Evaluate(lowDv);
                Assert.Contains(dv.blockers, b => b.Contains("ΔV 不足"));
                Assert.Contains(dv.suggestions, s => s.Contains("加注"));

                FlightPlanInput lowTwr = FeasibleInput();
                lowTwr.thrustWeightRatio = 0.8;
                Assert.Contains(FlightProgramPlanner.Evaluate(lowTwr).blockers, b => b.Contains("推重比"));

                FlightPlanInput noProp = FeasibleInput();
                noProp.propulsionAvailable = false;
                Assert.Contains(FlightProgramPlanner.Evaluate(noProp).blockers, b => b.Contains("推进"));

                FlightPlanInput badTarget = FeasibleInput();
                badTarget.targetValid = false;
                badTarget.targetReason = "目标天体 #99 不存在";
                Assert.Contains(FlightProgramPlanner.Evaluate(badTarget).blockers, b => b.Contains("目标天体"));

                // 未注册动作
                FlightPlanInput unknownAction = FeasibleInput();
                unknownAction.program = new FlightProgram
                {
                    programId = "bad", name = "未注册动作",
                    actions = new List<FlightProgramAction> { new() { id = "x1", actionId = "test.not-registered", triggers = new List<FlightTriggerCondition> { FlightTriggerCondition.TimeAtLeast(0) } } }
                };
                FlightProgramFeasibility unknown = FlightProgramPlanner.Evaluate(unknownAction);
                Assert.Contains(unknown.blockers, b => b.Contains("未注册执行器") && b.Contains("test.not-registered"));
                Assert.NotEmpty(unknown.suggestions);

                // 未注册条件
                FlightPlanInput unknownCondition = FeasibleInput();
                unknownCondition.program = new FlightProgram
                {
                    programId = "bad2", name = "未注册条件",
                    actions = new List<FlightProgramAction> { new() { id = "y1", actionId = action.ActionId, triggers = new List<FlightTriggerCondition> { FlightTriggerCondition.Custom("test.condition.not-registered") } } }
                };
                Assert.Contains(FlightProgramPlanner.Evaluate(unknownCondition).blockers, b => b.Contains("触发条件") && b.Contains("未注册"));

                // 分级动作目标级不在分级构成
                FlightPlanInput badStage = FeasibleInput();
                badStage.stagePlan = FlightStagePlanRules.FromParts(new[] { new PartPlacement { instanceId = "s0", defName = "p", stageId = 0 } });
                var stageAction = new TestAction(FlightProgramActionIds.StageSeparation);
                Register(stageAction);
                badStage.program = new FlightProgram
                {
                    programId = "bad3", name = "错误分级",
                    actions = new List<FlightProgramAction>
                    {
                        new() { id = "z1", actionId = FlightProgramActionIds.StageSeparation, label = "分离", stageId = 3, triggers = new List<FlightTriggerCondition> { FlightTriggerCondition.FuelAtMost(0.02) } }
                    }
                };
                try
                {
                    FlightProgramFeasibility stage = FlightProgramPlanner.Evaluate(badStage);
                    Assert.False(stage.feasible);
                    Assert.Contains(stage.blockers, b => b.Contains("分级构成"));
                }
                finally { Unregister(stageAction); }

                // 程序为空也会给改进方向
                FlightPlanInput emptyProgram = FeasibleInput();
                emptyProgram.program = new FlightProgram();
                FlightProgramFeasibility empty = FlightProgramPlanner.Evaluate(emptyProgram);
                Assert.False(empty.feasible);
                Assert.Contains(empty.blockers, b => b.Contains("为空"));
                Assert.NotEmpty(empty.suggestions);
            }
            finally { Unregister(action); }
        }
    }
}

