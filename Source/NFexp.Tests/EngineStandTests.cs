using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using NFexp.Content;
using NFexp.Research;
using NFexp.Testing;
using RimWorld;
using Verse;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// 发动机试车台（A1/A7）验收：
    /// · 纯核 EngineStandCore：配料不足拒绝、倍率消耗/奖励、点火即扣料与批次号、点火前取消退料/点火后不退已耗、
    ///   中断再恢复不重复扣料、事故无数据不占次数、成功计数与 0.65 衰减、强制结果一次性、残骸拆解守恒、研究开始/完成双核对；
    /// · 假 Game + DefDatabase 注入：AerospaceProgram.Submit / IsActivityOpen / 去重 / 记录 / 衰减的真实集成；
    /// · ThingDef / JobDef / WorkGiverDef XML 内容与交接稿一致。
    /// 无法在托管测试构造的部分（Thing/JobDriver/ThingOwner/地图特效/PostExposeData 真实读档）在完成报告中列为未覆盖。
    /// </summary>
    public sealed class EngineStandTests
    {
        private const string R1 = AerospaceConstants.ResearchRocketPropulsion;
        private const string R6 = AerospaceConstants.ResearchCommsNavigation;

        // ── 测试替身 ─────────────────────────────────────────────────

        private sealed class MemoryInventory : IEngineStandInventory
        {
            private readonly Dictionary<EngineTestMaterialKind, int> counts = new();

            public int this[EngineTestMaterialKind kind]
            {
                get => Count(kind);
                set => counts[kind] = Math.Max(0, value);
            }

            public int Count(EngineTestMaterialKind kind)
                => counts.TryGetValue(kind, out int value) ? value : 0;

            public int Total => counts.Values.Sum();

            public bool TryConsume(IReadOnlyList<EngineStandMaterialAmount> amounts)
            {
                if (amounts == null) throw new ArgumentNullException(nameof(amounts));
                var need = new Dictionary<EngineTestMaterialKind, int>();
                for (int i = 0; i < amounts.Count; i++)
                {
                    EngineStandMaterialAmount a = amounts[i];
                    if (a.amount < 0) throw new ArgumentOutOfRangeException(nameof(amounts));
                    need[a.kind] = need.TryGetValue(a.kind, out int n) ? n + a.amount : a.amount;
                }
                foreach (KeyValuePair<EngineTestMaterialKind, int> pair in need)
                    if (Count(pair.Key) < pair.Value) return false;
                foreach (KeyValuePair<EngineTestMaterialKind, int> pair in need)
                    counts[pair.Key] = Count(pair.Key) - pair.Value;
                return true;
            }

            public void FillCost(EngineTestProjectKind kind, double multiplier)
            {
                EngineStandCost cost = EngineStandRules.Cost(kind, multiplier);
                counts[EngineTestMaterialKind.Chemfuel] = cost.fuelUnits;
                counts[EngineTestMaterialKind.Steel] = cost.steel;
                counts[EngineTestMaterialKind.Components] = cost.components;
            }
        }

        private sealed class DefScope : IDisposable
        {
            private readonly AerospaceActivityDef[] previous;

            public DefScope()
            {
                previous = DefDatabase<AerospaceActivityDef>.AllDefsListForReading.ToArray();
                DefDatabase<AerospaceActivityDef>.Clear();
                foreach (TestDefs.ActivityInfo a in TestDefs.Activities())
                {
                    DefDatabase<AerospaceActivityDef>.Add(new AerospaceActivityDef
                    {
                        defName = a.DefName,
                        label = a.DefName,
                        description = "",
                        eventId = a.EventId,
                        missionKind = a.MissionKind,
                        testKind = a.TestKind,
                        requiresSciencePayload = a.RequiresScience,
                        baseData = (float)a.BaseData,
                        grantsRecord = a.GrantsRecord,
                        opensResearch = a.OpensResearch,
                        order = a.Order
                    });
                }
            }

            public void Dispose()
            {
                DefDatabase<AerospaceActivityDef>.Clear();
                DefDatabase<AerospaceActivityDef>.Add(previous);
            }
        }

        private sealed class FakeGameScope : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;

            public FakeGameScope()
            {
                previous = Current.Game;
                Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Game.components = new List<GameComponent>();
                Current.Game = Game;
            }

            public void Dispose() => Current.Game = previous!;
        }

        private sealed class World : IDisposable
        {
            public readonly DefScope Defs;
            public readonly FakeGameScope GameScope;
            public readonly AerospaceProgram Program;
            public readonly HashSet<string> Open = new(StringComparer.Ordinal);

            public World(params string[] openResearch)
            {
                Defs = new DefScope();
                GameScope = new FakeGameScope();
                // 运行时 Game.FillComponents 会自动实例化 GameComponent；测试里手工注册（Require 不再静默补建）。
                Program = new AerospaceProgram(GameScope.Game);
                GameScope.Game.components.Add(Program);
                foreach (string r in openResearch) Open.Add(r);
                Program.researchOpenOverride = r => Open.Contains(r);
            }

            public void Dispose()
            {
                GameScope.Dispose();
                Defs.Dispose();
            }
        }

        [Fact]
        public void OneShot_StopsAfterFirstBatch_EvenWhenMoreFuelIsAvailable()
        {
            var core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
            core.oneShot = true;
            inv.FillCost(core.projectKind, 1);
            int serial = 0;
            Assert.Equal(EngineStandWorkStatus.Success, IgniteAndRun(core, inv, ref serial).status);
            inv.FillCost(core.projectKind, 1);
            Assert.Equal(EngineStandPhase.Idle, core.phase);
            Assert.Equal(EngineStandWorkStatus.Blocked, IgniteAndRun(core, inv, ref serial).status);
            Assert.Equal(1, serial);
            Assert.True(EngineStandCore.TotalStock(inv) > 0);
        }

        // ── 纯核辅助 ─────────────────────────────────────────────────

        private static EngineStandCore NewSelected(EngineTestProjectKind kind, out MemoryInventory inv, double multiplier = 1.0)
        {
            inv = new MemoryInventory();
            var core = new EngineStandCore(EngineStandConfig.Default());
            Assert.True(core.SetMultiplier(multiplier, out EngineStandBlocker mb), "设置倍率失败：" + mb);
            Assert.True(core.SelectProject(kind, inv, out EngineStandBlocker sb), "选择项目失败：" + sb);
            return core;
        }

        private static EngineStandWorkUpdate IgniteAndRun(EngineStandCore core, MemoryInventory inv, ref int serial,
            double roll = 0.999, bool activityOpen = true, double workStep = 1_000_000.0)
        {
            int local = serial;
            EngineStandWorkUpdate update = core.ApplyWork(inv, activityOpen, () => ++local, workStep, roll);
            serial = local;
            return update;
        }

        private static ActivitySettlement SettleSuccess(LedgerState ledger, EngineStandWorkUpdate update, int relatedThingId = 4242)
        {
            Assert.Equal(EngineStandWorkStatus.Success, update.status);
            AerospaceEvent evt = EngineStandRules.BuildSuccessEvent(update.projectKind, update.batchSerial, update.multiplier, relatedThingId);
            return ActivityLedgerCore.Settle(ledger, TestDefs.Rules(), _ => true, evt);
        }

        // ── 1. 配方 / 倍率消耗 / 奖励公式 ─────────────────────────────

        [Fact]
        public void Rules_Costs_MatchHandoff_AndMultiplierScalesFuelAndDataOnly()
        {
            EngineTestRecipe a1 = EngineStandRules.Recipe(EngineTestProjectKind.Chemical);
            Assert.Equal(AerospaceConstants.TestKindChemical, a1.testKind);
            Assert.Equal(AerospaceConstants.ActivityChemicalEngineTest, a1.activityDefName);
            Assert.Equal(R1, a1.opensResearch);
            Assert.Equal(200, a1.baseFuelUnits);
            Assert.Equal(7500f, a1.workRequired);
            Assert.Equal(20, a1.steelRequired);
            Assert.Equal(1, a1.componentsRequired);

            EngineTestRecipe a7 = EngineStandRules.Recipe(EngineTestProjectKind.Electric);
            Assert.Equal(AerospaceConstants.TestKindElectric, a7.testKind);
            Assert.Equal(AerospaceConstants.ActivityElectricPropulsionTest, a7.activityDefName);
            Assert.Equal(R6, a7.opensResearch);
            Assert.Equal(200, a7.baseFuelUnits);
            Assert.Equal(10000f, a7.workRequired);
            Assert.Equal(25, a7.steelRequired);
            Assert.Equal(1, a7.componentsRequired);

            EngineStandCost c1 = EngineStandRules.Cost(EngineTestProjectKind.Chemical, 1.0);
            Assert.Equal(200, c1.fuelUnits);
            Assert.Equal(20, c1.steel);
            Assert.Equal(1, c1.components);
            Assert.Equal(7500f, c1.work);

            // 倍率只线性影响化合燃料与数据奖励；钢铁/零部件/工作量不变。
            EngineStandCost c2 = EngineStandRules.Cost(EngineTestProjectKind.Chemical, 2.0);
            Assert.Equal(400, c2.fuelUnits);
            Assert.Equal(20, c2.steel);
            Assert.Equal(1, c2.components);
            Assert.Equal(7500f, c2.work);

            EngineStandCost cHalf = EngineStandRules.Cost(EngineTestProjectKind.Chemical, 0.5);
            Assert.Equal(100, cHalf.fuelUnits);
            Assert.Equal(20, cHalf.steel);
            Assert.Equal(7500f, cHalf.work);

            EngineStandCost cA7 = EngineStandRules.Cost(EngineTestProjectKind.Electric, 1.5);
            Assert.Equal(300, cA7.fuelUnits);
            Assert.Equal(25, cA7.steel);
            Assert.Equal(1, cA7.components);
            Assert.Equal(10000f, cA7.work);

            // 燃料按整单位向上取整（不因浮点误差少收）。
            Assert.Equal(250, EngineStandRules.Cost(EngineTestProjectKind.Chemical, 1.25).fuelUnits);
            Assert.Equal(1, EngineStandRules.Cost(EngineTestProjectKind.Chemical, 0.001).fuelUnits);

            Assert.Throws<ArgumentOutOfRangeException>(() => EngineStandRules.Cost(EngineTestProjectKind.Chemical, 0.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => EngineStandRules.Cost(EngineTestProjectKind.Chemical, -1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => EngineStandRules.Cost(EngineTestProjectKind.Chemical, double.NaN));
            Assert.Throws<ArgumentOutOfRangeException>(() => EngineStandRules.Cost(EngineTestProjectKind.Chemical, double.PositiveInfinity));

            // 预计数据 = base × 0.65^prior × 倍率（无下限、不取整）。
            Assert.Equal(60.0, EngineStandRules.ExpectedData(60, 0, 1.0), 12);
            Assert.Equal(120.0, EngineStandRules.ExpectedData(60, 0, 2.0), 12);
            Assert.Equal(78.0, EngineStandRules.ExpectedData(60, 1, 2.0), 12);
            Assert.Equal(180.0, EngineStandRules.ExpectedData(180, 0, 1.0), 12);
            Assert.Equal(60.0 * 0.65 * 0.65, EngineStandRules.ExpectedData(60, 2, 1.0), 12);
            Assert.Equal(30.0, EngineStandRules.ExpectedData(60, 0, 0.5), 12);
            Assert.True(EngineStandRules.ExpectedData(60, 20, 1.0) > 0.0); // 不设最低 1 点、不截断
            Assert.Equal(60.0 * Math.Pow(0.65, 20), EngineStandRules.ExpectedData(60, 20, 1.0), 12);
        }

        [Fact]
        public void Config_Validation_ExplicitlyRejectsBadValues()
        {
            EngineStandConfig c = EngineStandConfig.Default();
            Assert.Equal("", EngineStandRules.ConfigError(c));

            c.allowedMultipliers = new List<float>();
            Assert.Contains("allowedMultipliers", EngineStandRules.ConfigError(c));

            c = EngineStandConfig.Default();
            c.allowedMultipliers = new List<float> { 1f, float.NaN };
            Assert.NotEqual("", EngineStandRules.ConfigError(c));

            c = EngineStandConfig.Default();
            c.fireChance = 1.5f;
            Assert.NotEqual("", EngineStandRules.ConfigError(c));

            c = EngineStandConfig.Default();
            c.maxAccidentChance = 0f;
            Assert.NotEqual("", EngineStandRules.ConfigError(c));

            c = EngineStandConfig.Default();
            c.workPerSecond = 0f;
            Assert.NotEqual("", EngineStandRules.ConfigError(c));

            c = EngineStandConfig.Default();
            c.wreckSteelChemical = -1;
            Assert.NotEqual("", EngineStandRules.ConfigError(c));

            EngineStandConfig bad = EngineStandConfig.Default();
            bad.allowedMultipliers = new List<float>();
            Assert.Throws<ArgumentException>(() => EngineStandRules.Risk(bad, 1.0));
        }

        // ── 2. 风险 / 强制结果 ────────────────────────────────────────

        [Fact]
        public void Risk_RisesWithMultiplier_AndRollMapsToOutcome()
        {
            EngineStandConfig c = EngineStandConfig.Default();
            EngineStandRisk r1 = EngineStandRules.Risk(c, 1.0);
            Assert.Equal(0.05, r1.fireChance, 6);
            Assert.Equal(0.02, r1.explosionChance, 6);
            Assert.Equal(0.01, r1.detachChance, 6);
            Assert.Equal(0.08, r1.totalChance, 6);

            EngineStandRisk r2 = EngineStandRules.Risk(c, 2.0);
            Assert.True(r2.fireChance > r1.fireChance);
            Assert.True(r2.explosionChance > r1.explosionChance);
            Assert.True(r2.detachChance > r1.detachChance);
            Assert.True(r2.totalChance > r1.totalChance);
            Assert.Equal(0.10, r2.fireChance, 6);
            Assert.Equal(0.16, r2.totalChance, 6);

            EngineStandRisk rHalf = EngineStandRules.Risk(c, 0.5);
            Assert.True(rHalf.totalChance < r1.totalChance);
            Assert.Equal(0.04, rHalf.totalChance, 6);

            // roll < 累计概率依次为火灾/爆炸/脱落，否则成功。
            Assert.Equal(EngineTestOutcome.Fire, EngineStandRules.RollOutcome(r1, 0.0));
            Assert.Equal(EngineTestOutcome.Fire, EngineStandRules.RollOutcome(r1, 0.0499));
            Assert.Equal(EngineTestOutcome.Explosion, EngineStandRules.RollOutcome(r1, 0.06));
            Assert.Equal(EngineTestOutcome.Explosion, EngineStandRules.RollOutcome(r1, 0.0699));
            Assert.Equal(EngineTestOutcome.Detach, EngineStandRules.RollOutcome(r1, 0.075));
            Assert.Equal(EngineTestOutcome.Detach, EngineStandRules.RollOutcome(r1, 0.0799));
            Assert.Equal(EngineTestOutcome.Success, EngineStandRules.RollOutcome(r1, 0.09));
            Assert.Equal(EngineTestOutcome.Success, EngineStandRules.RollOutcome(r1, 0.999));
            Assert.Throws<ArgumentOutOfRangeException>(() => EngineStandRules.RollOutcome(r1, 1.0));
            Assert.Throws<ArgumentOutOfRangeException>(() => EngineStandRules.RollOutcome(r1, -0.1));
            Assert.Throws<ArgumentOutOfRangeException>(() => EngineStandRules.RollOutcome(r1, double.NaN));

            // 极端配置：总事故率被 maxAccidentChance 截断（不超过上限）。
            EngineStandConfig c2 = EngineStandConfig.Default();
            c2.fireChance = 1f;
            c2.explosionChance = 1f;
            c2.detachChance = 1f;
            c2.maxAccidentChance = 0.9f;
            EngineStandRisk capped = EngineStandRules.Risk(c2, 2.0);
            Assert.Equal(0.9, capped.totalChance, 6);
            Assert.True(capped.fireChance > 0 && capped.explosionChance > 0 && capped.detachChance > 0);
        }

        // ── 3. 配料不足 → 拒绝开始（不扣料、不分配批次号）──────────────

        [Fact]
        public void InsufficientMaterials_BlockStart_NoSerialNoConsumption()
        {
            EngineStandCore core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
            int serialCalls = 0;
            int Serial() { serialCalls++; return serialCalls; }

            // 燃料少 1
            inv[EngineTestMaterialKind.Chemfuel] = 199;
            inv[EngineTestMaterialKind.Steel] = 20;
            inv[EngineTestMaterialKind.Components] = 1;
            EngineStandCheck check = core.Check(inv, activityOpen: true);
            Assert.Equal(EngineStandBlocker.MissingFuel, check.blocker);
            Assert.Equal(200, check.required);
            Assert.Equal(199, check.have);
            EngineStandWorkUpdate blocked = core.ApplyWork(inv, true, Serial, 5000, 0.999);
            Assert.Equal(EngineStandWorkStatus.Blocked, blocked.status);
            Assert.Equal(EngineStandBlocker.MissingFuel, blocked.blocker);
            Assert.False(blocked.ignitedNow);
            Assert.Equal(0, blocked.batchSerial);
            Assert.Equal(0, serialCalls);
            Assert.Equal(0, core.batchSerial);
            Assert.Equal(EngineStandPhase.Preparing, core.phase);
            Assert.Equal(0.0, core.workDone);
            Assert.Equal(199, inv[EngineTestMaterialKind.Chemfuel]);
            Assert.Equal(20, inv[EngineTestMaterialKind.Steel]);
            Assert.Equal(1, inv[EngineTestMaterialKind.Components]);

            // 钢铁少 1
            inv[EngineTestMaterialKind.Chemfuel] = 200;
            inv[EngineTestMaterialKind.Steel] = 19;
            check = core.Check(inv, true);
            Assert.Equal(EngineStandBlocker.MissingSteel, check.blocker);
            Assert.Equal(20, check.required);
            Assert.Equal(19, check.have);

            // 工业零部件少 1
            inv[EngineTestMaterialKind.Steel] = 20;
            inv[EngineTestMaterialKind.Components] = 0;
            check = core.Check(inv, true);
            Assert.Equal(EngineStandBlocker.MissingComponents, check.blocker);
            Assert.Equal(1, check.required);
            Assert.Equal(0, check.have);
            Assert.Equal(EngineStandWorkStatus.Blocked, core.ApplyWork(inv, true, Serial, 5000, 0.999).status);
            Assert.Equal(0, serialCalls);
            Assert.Equal(200, inv[EngineTestMaterialKind.Chemfuel]);

            // 恰好齐备 → 可开始
            inv[EngineTestMaterialKind.Components] = 1;
            Assert.True(core.Check(inv, true).Ok);

            // 研究未开放（活动未开放）→ 明确拒绝；同样不扣料不分配
            EngineStandCore closed = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv2);
            inv2.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandCheck research = closed.Check(inv2, activityOpen: false);
            Assert.Equal(EngineStandBlocker.ResearchLocked, research.blocker);
            Assert.Equal(R1, research.detail);
            int calls2 = 0;
            EngineStandWorkUpdate locked = closed.ApplyWork(inv2, false, () => { calls2++; return 7; }, 5000, 0.999);
            Assert.Equal(EngineStandWorkStatus.Blocked, locked.status);
            Assert.Equal(EngineStandBlocker.ResearchLocked, locked.blocker);
            Assert.Equal(0, calls2);
            Assert.Equal(200, inv2[EngineTestMaterialKind.Chemfuel]);
            Assert.Equal(0, closed.batchSerial);

            // 未选项目 → NoProject
            var fresh = new EngineStandCore(EngineStandConfig.Default());
            var freshInv = new MemoryInventory();
            Assert.Equal(EngineStandBlocker.NoProject, fresh.Check(freshInv, true).blocker);
            Assert.Equal(EngineStandWorkStatus.Blocked, fresh.ApplyWork(freshInv, true, Serial, 5000, 0.999).status);
            Assert.Equal(0, serialCalls);
        }

        // ── 4. 点火即扣料 + 批次号 + 中断再恢复不重复扣料 ───────────────

        [Fact]
        public void Ignition_ConsumesExactlyOnce_AllocatesBatch_AndResumesWithoutDoubleCharge()
        {
            EngineStandCore core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            inv[EngineTestMaterialKind.Chemfuel] = 250; // 多送 50 燃料：点火只扣实耗 200，余 50 留作未用余料
            int serial = 0;
            int allocCalls = 0;
            Func<int> alloc = () => { allocCalls++; return ++serial; };

            EngineStandWorkUpdate first = core.ApplyWork(inv, true, alloc, 100.0, 0.999);
            Assert.Equal(EngineStandWorkStatus.InProgress, first.status);
            Assert.True(first.ignitedNow);
            Assert.Equal(1, first.batchSerial);
            Assert.Equal(1, allocCalls);
            Assert.Equal(EngineStandPhase.Burning, core.phase);
            Assert.Equal(1, core.batchSerial);
            Assert.Equal(100.0, core.workDone, 9);
            Assert.Equal(7500f, core.workRequired);
            Assert.Equal(200, core.lastConsumedFuel);
            Assert.Equal(20, core.lastConsumedSteel);
            Assert.Equal(1, core.lastConsumedComponents);
            Assert.Equal(50, inv[EngineTestMaterialKind.Chemfuel]);
            Assert.Equal(0, inv[EngineTestMaterialKind.Steel]);
            Assert.Equal(0, inv[EngineTestMaterialKind.Components]);
            Assert.True(core.IsOpenOrder(core.orderVersion)); // 点火不改变 orderVersion（可被同一作业继续）

            // 作业中断后恢复：还剩 7400 工时；不再扣料、不再分配批次号。
            EngineStandWorkUpdate resumed = core.ApplyWork(inv, true, alloc, 200.0, 0.999);
            Assert.Equal(EngineStandWorkStatus.InProgress, resumed.status);
            Assert.False(resumed.ignitedNow);
            Assert.Equal(1, allocCalls);
            Assert.Equal(300.0, core.workDone, 9);
            Assert.Equal(50, inv[EngineTestMaterialKind.Chemfuel]);
            Assert.Equal(1, core.batchSerial);

            // 完成：批次仍为 1，成功；项目/倍率保留并回到 Preparing，等待下一次装料。
            EngineStandWorkUpdate done = core.ApplyWork(inv, true, alloc, 10_000.0, 0.999);
            Assert.Equal(EngineStandWorkStatus.Success, done.status);
            Assert.Equal(EngineTestOutcome.Success, done.outcome);
            Assert.Equal(1, done.batchSerial);
            Assert.Equal(1.0, done.multiplier, 9);
            Assert.Equal(1, allocCalls);
            Assert.Equal(EngineStandPhase.Preparing, core.phase);
            Assert.Equal(EngineTestProjectKind.Chemical, core.projectKind);
            Assert.Equal(0, core.batchSerial);
            Assert.Equal(0.0, core.workDone);
            Assert.Equal(7500f, core.workRequired);
            Assert.Equal(1, core.lastBatchSerial);
            Assert.Equal(EngineTestOutcome.Success, core.lastOutcome);
            Assert.Equal(50, inv[EngineTestMaterialKind.Chemfuel]); // 余料仍在容器里（运行时用于取回）
            Assert.True(core.IsOpenOrder(core.orderVersion));
        }

        // ── 5. 取消：点火前全部保留；点火后不退已耗；强制开关清除 ───────

        [Fact]
        public void Cancel_BeforeIgnition_KeepsStock_AfterIgnition_OnlyUnusedRemains()
        {
            // 点火前取消：材料未扣（运行时把容器里的全部材料放回地面），不分配批次号，强制结果清除。
            EngineStandCore core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv, multiplier: 2.0);
            inv[EngineTestMaterialKind.Chemfuel] = 250;
            inv[EngineTestMaterialKind.Steel] = 20;
            inv[EngineTestMaterialKind.Components] = 1;
            Assert.True(core.ForceOutcome(EngineTestOutcome.Fire));
            int serialCalls = 0;
            EngineStandWorkUpdate blocked = core.ApplyWork(inv, true, () => { serialCalls++; return 1; }, 100.0, 0.999);
            Assert.Equal(EngineStandWorkStatus.Blocked, blocked.status);
            Assert.Equal(EngineStandBlocker.MissingFuel, blocked.blocker); // 2x 需要 400 燃料
            Assert.Equal(0, serialCalls);
            int beforeCancel = core.orderVersion;
            EngineStandCancelInfo before = core.Cancel(inv);
            Assert.False(before.wasBurning);
            Assert.Equal(EngineStandPhase.Idle, core.phase);
            Assert.Equal(0, core.batchSerial);
            Assert.Equal(EngineTestOutcome.None, core.forcedOutcome);
            Assert.Equal(250, inv[EngineTestMaterialKind.Chemfuel]); // 点火前全部未用
            Assert.Equal(20, inv[EngineTestMaterialKind.Steel]);
            Assert.Equal(1, inv[EngineTestMaterialKind.Components]);
            Assert.Equal(beforeCancel + 1, core.orderVersion);
            Assert.False(core.IsOpenOrder(beforeCancel)); // 取消失效旧作业
            Assert.Equal(EngineStandBlocker.NoProject, core.Check(inv, true).blocker);

            // 点火后取消：已耗不退，只保留未用余料（燃料多送的 50）。
            EngineStandCore core2 = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv2);
            inv2[EngineTestMaterialKind.Chemfuel] = 250;
            inv2[EngineTestMaterialKind.Steel] = 20;
            inv2[EngineTestMaterialKind.Components] = 1;
            int serial = 0;
            EngineStandWorkUpdate first = core2.ApplyWork(inv2, true, () => ++serial, 100.0, 0.999);
            Assert.Equal(EngineStandWorkStatus.InProgress, first.status);
            Assert.Equal(50, inv2[EngineTestMaterialKind.Chemfuel]);
            Assert.Equal(0, inv2[EngineTestMaterialKind.Steel]);
            Assert.Equal(0, inv2[EngineTestMaterialKind.Components]);
            Assert.True(core2.ForceOutcome(EngineTestOutcome.Explosion));
            EngineStandCancelInfo after = core2.Cancel(inv2);
            Assert.True(after.wasBurning);
            Assert.Equal(1, after.previousBatchSerial);
            Assert.Equal(EngineTestOutcome.Success, after.previousPlannedOutcome); // 强制结果只在完工时覆盖预定结果
            Assert.Equal(EngineStandPhase.Idle, core2.phase);
            Assert.Equal(EngineTestOutcome.None, core2.forcedOutcome);
            Assert.Equal(50, inv2[EngineTestMaterialKind.Chemfuel]); // 已耗 200/20/1 不退回
            Assert.Equal(0, inv2[EngineTestMaterialKind.Steel]);
            Assert.Equal(0, inv2[EngineTestMaterialKind.Components]);
            Assert.Equal(0, core2.lastConsumedFuel - 200);
            Assert.Equal(0, core2.lastConsumedSteel - 20);
            Assert.Equal(0, core2.lastConsumedComponents - 1);
        }

        // ── 6. 事故不结算 / 不占次数 / 残骸守恒 ────────────────────────

        [Fact]
        public void Accident_NeverSettles_DoesNotConsumeCounts_AndWreckIsSmallerThanInput()
        {
            var ledger = new LedgerState();
            IReadOnlyList<ActivityRule> rules = TestDefs.Rules();

            // 三种事故各跑一次：强制结果，点火扣料，完成 → Accident；不 Submit，账本不变。
            EngineTestOutcome[] accidents = { EngineTestOutcome.Fire, EngineTestOutcome.Explosion, EngineTestOutcome.Detach };
            int serial = 0;
            foreach (EngineTestOutcome forced in accidents)
            {
                EngineStandCore core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
                inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
                Assert.True(core.ForceOutcome(forced));
                EngineStandWorkUpdate update = IgniteAndRun(core, inv, ref serial);
                Assert.Equal(EngineStandWorkStatus.Accident, update.status);
                Assert.Equal(forced, update.outcome);
                Assert.Equal(EngineStandPhase.Preparing, core.phase); // 可重新装料再来
                Assert.Equal(0, inv.Total);
                Assert.Equal(EngineTestOutcome.None, core.forcedOutcome); // 一次性，用完清除
                if (forced == EngineTestOutcome.Detach)
                {
                    Assert.Equal(6, update.wreckSteel);
                    Assert.True(update.wreckSteel > 0 && update.wreckSteel < EngineStandRules.Cost(EngineTestProjectKind.Chemical, 1.0).steel);
                }
                else
                {
                    Assert.Equal(0, update.wreckSteel);
                }
                // 事故不产生事件：不调用 BuildSuccessEvent / Settle。账本保持 0。
                Assert.Equal(0.0, ledger.data, 12);
                Assert.Equal(0, ledger.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
                Assert.Empty(ledger.records);
                Assert.Empty(ledger.consumedKeys);
                Assert.Empty(ledger.receipts);
            }
            Assert.Equal(3, serial); // 每次都分配了不同批次号（事故也消耗了批次号，但不占成功次数/不写账）

            // 事故之后首次成功仍按首次收益（事故不增加衰减次数）。
            EngineStandCore ok = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory invOk);
            invOk.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate success = IgniteAndRun(ok, invOk, ref serial);
            ActivitySettlement first = SettleSuccess(ledger, success);
            Assert.True(first.accepted);
            Assert.Equal(60.0, ledger.data, 9);
            Assert.Equal(1, ledger.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));

            // 一次事故夹在成功之间：不增加次数 → 下一次成功只按 1 次衰减（60 × 0.65），不是 0.65²。
            EngineStandCore fail = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory invFail);
            invFail.FillCost(EngineTestProjectKind.Chemical, 1.0);
            Assert.True(fail.ForceOutcome(EngineTestOutcome.Fire));
            EngineStandWorkUpdate fire = IgniteAndRun(fail, invFail, ref serial);
            Assert.Equal(EngineStandWorkStatus.Accident, fire.status);

            EngineStandCore ok2 = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory invOk2);
            invOk2.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate success2 = IgniteAndRun(ok2, invOk2, ref serial);
            ActivitySettlement second = SettleSuccess(ledger, success2);
            Assert.True(second.accepted);
            Assert.Equal(60.0 * 0.65, second.TotalGain, 9);
            Assert.Equal(2, ledger.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(1, ledger.records.Count);

            // A7 残骸：8 钢铁（< 25 投入）。
            EngineStandCore a7 = NewSelected(EngineTestProjectKind.Electric, out MemoryInventory invA7);
            invA7.FillCost(EngineTestProjectKind.Electric, 1.0);
            Assert.True(a7.ForceOutcome(EngineTestOutcome.Detach));
            EngineStandWorkUpdate detach = IgniteAndRun(a7, invA7, ref serial);
            Assert.Equal(EngineStandWorkStatus.Accident, detach.status);
            Assert.Equal(8, detach.wreckSteel);
            Assert.True(detach.wreckSteel < EngineStandRules.Cost(EngineTestProjectKind.Electric, 1.0).steel);
            Assert.Equal(0, invA7.Total);
        }

        // ── 7. 强制结果一次性 / 强制成功覆盖坏掷骰 / 无效值拒绝 ─────────

        [Fact]
        public void ForcedOutcome_IsOneShot_OverridesRoll_AndRejectsInvalid()
        {
            EngineStandCore core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            int serial = 0;

            Assert.False(core.ForceOutcome((EngineTestOutcome)99));
            Assert.Equal(EngineTestOutcome.None, core.forcedOutcome);

            // 强制成功，即使 roll=0（本应火灾）也成功。
            Assert.True(core.ForceOutcome(EngineTestOutcome.Success));
            EngineStandWorkUpdate forcedSuccess = IgniteAndRun(core, inv, ref serial, roll: 0.0);
            Assert.Equal(EngineStandWorkStatus.Success, forcedSuccess.status);
            Assert.Equal(EngineTestOutcome.Success, forcedSuccess.outcome);
            Assert.Equal(EngineTestOutcome.None, core.forcedOutcome);

            // 下一次没有强制：roll=0 就是火灾（一次性已消耗）。
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate rolled = IgniteAndRun(core, inv, ref serial, roll: 0.0);
            Assert.Equal(EngineStandWorkStatus.Accident, rolled.status);
            Assert.Equal(EngineTestOutcome.Fire, rolled.outcome);

            // 强制火灾：即使 roll=0.999 也是火灾。
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            Assert.True(core.ForceOutcome(EngineTestOutcome.Fire));
            EngineStandWorkUpdate forcedFire = IgniteAndRun(core, inv, ref serial, roll: 0.999);
            Assert.Equal(EngineStandWorkStatus.Accident, forcedFire.status);
            Assert.Equal(EngineTestOutcome.Fire, forcedFire.outcome);

            // 强制后果在“最后一拍”仍生效：先点火推进到未完成，再强制爆炸并完成。
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate partial = core.ApplyWork(inv, true, () => ++serial, 100.0, 0.999);
            Assert.Equal(EngineStandWorkStatus.InProgress, partial.status);
            Assert.True(core.ForceOutcome(EngineTestOutcome.Explosion));
            EngineStandWorkUpdate last = core.ApplyWork(inv, true, () => ++serial, 100_000.0, 0.999);
            Assert.Equal(EngineStandWorkStatus.Accident, last.status);
            Assert.Equal(EngineTestOutcome.Explosion, last.outcome);
            Assert.Equal(EngineTestOutcome.None, core.forcedOutcome);

            // 取消清除未使用强制。
            Assert.True(core.ForceOutcome(EngineTestOutcome.Detach));
            core.Cancel(inv);
            Assert.Equal(EngineTestOutcome.None, core.forcedOutcome);
        }

        // ── 8. 成功计数 / 衰减 / 记录 / 多活动独立 ────────────────────

        [Fact]
        public void Successes_CountAndDecay_RecordsOnce_ActivitiesIndependent()
        {
            var ledger = new LedgerState();
            int serial = 0;

            // A1 连续 3 次 1 倍：60、39、25.35；记录只首次生成。
            double[] expected = { 60.0, 60.0 * 0.65, 60.0 * 0.65 * 0.65 };
            for (int i = 0; i < expected.Length; i++)
            {
                EngineStandCore core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
                inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
                EngineStandWorkUpdate update = IgniteAndRun(core, inv, ref serial);
                Assert.Equal(i + 1, update.batchSerial);
                ActivitySettlement s = SettleSuccess(ledger, update);
                Assert.True(s.accepted);
                Assert.Single(s.grants);
                ActivityGrant grant = s.grants[0];
                Assert.Equal(expected[i], grant.dataGain, 9);
                Assert.Equal(i == 0, grant.recordCreated);
                Assert.Equal(i, grant.priorCount);
                Assert.Equal(expected[i], EngineStandRules.ExpectedData(60.0, i, 1.0), 9);
                Assert.Equal(i + 1, ledger.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            }
            Assert.Equal(expected.Sum(), ledger.data, 9);
            Assert.Equal(expected.Sum(), ledger.ActivityData(AerospaceConstants.ActivityChemicalEngineTest), 9);
            Assert.Equal(1, ledger.records.Count);
            Assert.True(ledger.HasRecord(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(3, ledger.consumedKeys.Count);

            // A1 的记录不影响 A7 的首次收益：A7 第一次仍 180（独立计数、独立记录）。
            EngineStandCore a7 = NewSelected(EngineTestProjectKind.Electric, out MemoryInventory inv7);
            inv7.FillCost(EngineTestProjectKind.Electric, 1.0);
            EngineStandWorkUpdate u7 = IgniteAndRun(a7, inv7, ref serial);
            ActivitySettlement s7 = SettleSuccess(ledger, u7);
            Assert.True(s7.accepted);
            Assert.Equal(180.0, s7.grants[0].dataGain, 9);
            Assert.True(s7.grants[0].recordCreated);
            Assert.Equal(1, ledger.SuccessCount(AerospaceConstants.ActivityElectricPropulsionTest));
            Assert.Equal(2, ledger.records.Count);
            Assert.Equal(expected.Sum() + 180.0, ledger.data, 9);

            // A7 第二次 1.5 倍：180 × 0.65 × 1.5。
            EngineStandCore a7b = NewSelected(EngineTestProjectKind.Electric, out MemoryInventory inv7b, multiplier: 1.5);
            inv7b.FillCost(EngineTestProjectKind.Electric, 1.5);
            EngineStandWorkUpdate u7b = IgniteAndRun(a7b, inv7b, ref serial);
            ActivitySettlement s7b = SettleSuccess(ledger, u7b);
            Assert.Equal(180.0 * 0.65 * 1.5, s7b.grants[0].dataGain, 9);
            Assert.Equal(180.0 * 0.65 * 1.5, EngineStandRules.ExpectedData(180.0, 1, 1.5), 9);

            // 2 倍首测：60 × 2 = 120；再次 2 倍：120 × 0.65 = 78；0.5 倍首测：30。
            var ledger2 = new LedgerState();
            int serial2 = 0;
            EngineStandCore m2 = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory invM2, multiplier: 2.0);
            invM2.FillCost(EngineTestProjectKind.Chemical, 2.0);
            EngineStandWorkUpdate um2 = IgniteAndRun(m2, invM2, ref serial2);
            Assert.Equal(120.0, SettleSuccess(ledger2, um2).TotalGain, 9);

            EngineStandCore m2b = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory invM2b, multiplier: 2.0);
            invM2b.FillCost(EngineTestProjectKind.Chemical, 2.0);
            EngineStandWorkUpdate um2b = IgniteAndRun(m2b, invM2b, ref serial2);
            ActivitySettlement s2b = SettleSuccess(ledger2, um2b);
            Assert.Equal(120.0 * 0.65, s2b.TotalGain, 9);
            Assert.Equal(120.0 + 120.0 * 0.65, ledger2.data, 9);

            EngineStandCore half = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory invHalf, multiplier: 0.5);
            invHalf.FillCost(EngineTestProjectKind.Chemical, 0.5);
            EngineStandWorkUpdate uh = IgniteAndRun(half, invHalf, ref serial2);
            ActivitySettlement sh = SettleSuccess(ledger2, uh);
            Assert.Equal(60.0 * 0.65 * 0.65 * 0.5, sh.TotalGain, 9);

            // 同一倍率下总收益收敛到首次的 1/0.35 倍以内（不设最低 1 点）。
            var ledger3 = new LedgerState();
            int serial3 = 0;
            for (int i = 0; i < 40; i++)
            {
                EngineStandCore c = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
                inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
                EngineStandWorkUpdate u = IgniteAndRun(c, inv, ref serial3);
                Assert.True(SettleSuccess(ledger3, u).accepted);
            }
            Assert.True(ledger3.data > 170.0 && ledger3.data < 60.0 / 0.35);
            Assert.Equal(40, ledger3.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(1, ledger3.records.Count);
            Assert.Equal(40, ledger3.consumedKeys.Count);
        }

        // ── 9. 重复事件 / 读档重建后重放 ──────────────────────────────

        [Fact]
        public void DuplicateEvent_Replay_AndReloadRebuild_DoNotDoubleCount()
        {
            var ledger = new LedgerState();
            IReadOnlyList<ActivityRule> rules = TestDefs.Rules();
            int serial = 0;
            EngineStandCore core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate update = IgniteAndRun(core, inv, ref serial);
            AerospaceEvent evt = EngineStandRules.BuildSuccessEvent(update.projectKind, update.batchSerial, update.multiplier, 4242);

            ActivitySettlement first = ActivityLedgerCore.Settle(ledger, rules, _ => true, evt);
            Assert.True(first.accepted);
            Assert.Equal(60.0, ledger.data, 9);

            // 同事件重放：duplicate，不变更数据/次数/记录/收据。
            int receiptsBefore = ledger.receipts.Count;
            ActivitySettlement replay = ActivityLedgerCore.Settle(ledger, rules, _ => true, evt);
            Assert.False(replay.accepted);
            Assert.True(replay.duplicate);
            Assert.Equal(60.0, ledger.data, 9);
            Assert.Equal(1, ledger.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(receiptsBefore, ledger.receipts.Count);

            // 模拟读档：只保留收据，Rebuild 重建索引；再重放同一事件仍 duplicate。
            var reloaded = new LedgerState { receipts = ledger.receipts.ToList() };
            ActivityLedgerCore.Rebuild(reloaded);
            Assert.Equal(60.0, reloaded.data, 9);
            Assert.Equal(1, reloaded.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.True(reloaded.HasRecord(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(1, reloaded.consumedKeys.Count);
            ActivitySettlement afterReload = ActivityLedgerCore.Settle(reloaded, rules, _ => true, evt);
            Assert.False(afterReload.accepted);
            Assert.True(afterReload.duplicate);
            Assert.Equal(60.0, reloaded.data, 9);
            Assert.Equal(1, reloaded.receipts.Count);

            // 新批次（新稳定来源 ID）才是新成功：按 0.65 衰减。
            EngineStandCore core2 = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv2);
            inv2.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate update2 = IgniteAndRun(core2, inv2, ref serial);
            Assert.NotEqual(update.batchSerial, update2.batchSerial);
            ActivitySettlement second = ActivityLedgerCore.Settle(reloaded, rules, _ => true,
                EngineStandRules.BuildSuccessEvent(update2.projectKind, update2.batchSerial, update2.multiplier, 4242));
            Assert.True(second.accepted);
            Assert.Equal(60.0 * 0.65, second.TotalGain, 9);
            Assert.Equal(60.0 + 60.0 * 0.65, reloaded.data, 9);

            // 事件形状：来源/发生项/类型/任务/子类/倍率/成功/非调试/无载荷/相关 ID。
            Assert.Equal("engine-test", evt.sourceKind);
            Assert.Equal("stand:1", evt.sourceInstanceId);
            Assert.Equal("engine-test", evt.occurrenceId);
            Assert.Equal(AerospaceConstants.EventEngineTestComplete, evt.eventType);
            Assert.Equal(AerospaceConstants.MissionEngineTest, evt.missionKind);
            Assert.Equal(AerospaceConstants.TestKindChemical, evt.testKind);
            Assert.True(evt.success);
            Assert.False(evt.debug);
            Assert.Equal(1.0, evt.multiplier, 9);
            Assert.Empty(evt.payloadDefNames);
            Assert.Equal("4242", evt.relatedId);

            // 缺稳定来源/发生项 ID → 拒绝（无 tick 兜底）。
            var bad = new AerospaceEvent
            {
                sourceKind = "engine-test", sourceInstanceId = "", occurrenceId = "engine-test",
                eventType = AerospaceConstants.EventEngineTestComplete, missionKind = AerospaceConstants.MissionEngineTest,
                testKind = AerospaceConstants.TestKindChemical, success = true, multiplier = 1.0
            };
            ActivitySettlement rejected = ActivityLedgerCore.Settle(new LedgerState(), rules, _ => true, bad);
            Assert.False(rejected.accepted);
            Assert.Contains(rejected.rejections, r => r.code == "missing-source-id");
            Assert.Throws<ArgumentOutOfRangeException>(() => EngineStandRules.BuildSuccessEvent(EngineTestProjectKind.Chemical, 0, 1.0, 1));
        }

        // ── 10. 研究开始/完成双核对 ──────────────────────────────────

        [Fact]
        public void ResearchCheckedAtStartAndCompletion_LockedCompletionGivesNoData()
        {
            var ledger = new LedgerState();
            int serial = 0;

            // 开始时未开放：拒绝；不扣料、不分配、不结算。
            EngineStandCore core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate lockedStart = core.ApplyWork(inv, activityOpen: false, () => ++serial, 1000, 0.999);
            Assert.Equal(EngineStandWorkStatus.Blocked, lockedStart.status);
            Assert.Equal(EngineStandBlocker.ResearchLocked, lockedStart.blocker);
            Assert.Equal(0, serial);
            Assert.Equal(200, inv[EngineTestMaterialKind.Chemfuel]);
            Assert.Equal(EngineStandPhase.Preparing, core.phase);

            // 开始时开放：点火并推进到未完成。
            EngineStandWorkUpdate partial = core.ApplyWork(inv, true, () => ++serial, 1000, 0.999);
            Assert.Equal(EngineStandWorkStatus.InProgress, partial.status);
            Assert.Equal(1, partial.batchSerial);
            Assert.Equal(0, inv.Total);
            Assert.True(core.ForceOutcome(EngineTestOutcome.Success));

            // 完成时活动已不开放：CompletionRejected；不产生成功事件、不给数据、不占次数；材料已耗不退；强制清除。
            EngineStandWorkUpdate rejected = core.ApplyWork(inv, activityOpen: false, () => ++serial, 100_000, 0.999);
            Assert.Equal(EngineStandWorkStatus.CompletionRejected, rejected.status);
            Assert.Equal(EngineStandBlocker.ResearchLocked, rejected.blocker);
            Assert.Equal(EngineTestOutcome.None, rejected.outcome);
            Assert.Equal(1, rejected.batchSerial);
            Assert.Equal(EngineStandPhase.Preparing, core.phase);
            Assert.Equal(EngineTestOutcome.None, core.lastOutcome);
            Assert.Equal(EngineStandBlocker.ResearchLocked, core.lastBlocker);
            Assert.Equal(EngineTestOutcome.None, core.forcedOutcome);
            Assert.Equal(0, inv.Total);
            Assert.Equal(0.0, ledger.data, 12);
            Assert.Equal(0, ledger.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Empty(ledger.records);

            // 重新开放后新一次成功：仍是首次收益 60（被拒绝的完成不占次数）。
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate ok = IgniteAndRun(core, inv, ref serial, activityOpen: true);
            ActivitySettlement s = SettleSuccess(ledger, ok);
            Assert.True(s.accepted);
            Assert.Equal(60.0, s.TotalGain, 9);
        }

        // ── 11. 项目/倍率/状态约束 ───────────────────────────────────

        [Fact]
        public void ProjectAndMultiplier_StateRules()
        {
            EngineStandCore core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
            Assert.Equal(1.0, core.multiplier, 9);
            int v = core.orderVersion;
            Assert.True(core.IsOpenOrder(v));

            // 已装料时不能换项目；取消后可以。
            inv[EngineTestMaterialKind.Chemfuel] = 10;
            Assert.False(core.SelectProject(EngineTestProjectKind.Electric, inv, out EngineStandBlocker b1));
            Assert.Equal(EngineStandBlocker.StockNotEmpty, b1);
            Assert.Equal(EngineTestProjectKind.Chemical, core.projectKind);
            core.Cancel(inv);
            Assert.Equal(EngineTestOutcome.None, core.forcedOutcome);
            Assert.True(core.SelectProject(EngineTestProjectKind.Electric, inv, out EngineStandBlocker b2), "取消后切换失败：" + b2);
            Assert.Equal(EngineTestProjectKind.Electric, core.projectKind);
            Assert.Equal(10000f, core.workRequired);
            Assert.Equal(1.0, core.multiplier, 9);

            // 倍率不在允许档位 → 拒绝；切换成功后 orderVersion 变化，旧作业失效。
            int before = core.orderVersion;
            Assert.False(core.SetMultiplier(3.0, out EngineStandBlocker b3));
            Assert.Equal(EngineStandBlocker.InvalidMultiplier, b3);
            Assert.True(core.SetMultiplier(2.0, out EngineStandBlocker b4), "设置 2x 失败：" + b4);
            Assert.Equal(2.0, core.multiplier, 9);
            Assert.True(core.orderVersion > before);
            Assert.False(core.IsOpenOrder(before));
            Assert.Equal(EngineTestProjectKind.Electric, core.projectKind); // 切倍率不改项目
            Assert.Equal(10000f, core.workRequired); // 工作量不随倍率变

            // 点火后不能改倍率/换项目；点火时不改变 orderVersion，作业可继续。
            inv.FillCost(EngineTestProjectKind.Electric, 2.0);
            int burningOrder = core.orderVersion;
            int serial = 0;
            EngineStandWorkUpdate u = core.ApplyWork(inv, true, () => ++serial, 100.0, 0.999);
            Assert.Equal(EngineStandWorkStatus.InProgress, u.status);
            Assert.Equal(EngineStandPhase.Burning, core.phase);
            Assert.Equal(burningOrder, core.orderVersion);
            Assert.True(core.IsOpenOrder(burningOrder));
            Assert.False(core.SetMultiplier(1.0, out EngineStandBlocker b5));
            Assert.Equal(EngineStandBlocker.InvalidState, b5);
            Assert.False(core.SelectProject(EngineTestProjectKind.Chemical, inv, out EngineStandBlocker b6));
            Assert.Equal(EngineStandBlocker.InvalidState, b6);

            // 强制结果在未选项目时也可设置；选择项目不清除（下一次结果生效），取消清除。
            var idle = new EngineStandCore(EngineStandConfig.Default());
            Assert.True(idle.ForceOutcome(EngineTestOutcome.Fire));
            Assert.True(idle.SelectProject(EngineTestProjectKind.Chemical, new MemoryInventory(), out _));
            Assert.Equal(EngineTestOutcome.Fire, idle.forcedOutcome);
            idle.ClearForcedOutcome();
            Assert.Equal(EngineTestOutcome.None, idle.forcedOutcome);

            // 无效倍率/项目枚举显式失败。
            Assert.False(core.SelectProject((EngineTestProjectKind)99, inv, out EngineStandBlocker b7));
            Assert.Equal(EngineStandBlocker.InvalidState, b7);
            Assert.Throws<ArgumentOutOfRangeException>(() => EngineStandRules.Recipe((EngineTestProjectKind)99));
        }

        // ── 12. 假 Game + AerospaceProgram 真实集成 ───────────────────

        [Fact]
        public void FakeGame_AerospaceProgram_Submit_ResearchGate_Duplicate_And_Accidents()
        {
            using var world = new World(R1);
            AerospaceProgram program = world.Program;
            Assert.True(program.IsActivityOpen(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.False(program.IsActivityOpen(AerospaceConstants.ActivityElectricPropulsionTest));
            Assert.Equal(0.0, program.Data, 12);

            int serial = 0;
            int relatedThingId = 4242;

            // A1 首次：开始与成功时都核对活动开放，再 Submit。
            EngineStandCore core = NewSelected(EngineTestProjectKind.Chemical, out MemoryInventory inv);
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate u1 = IgniteAndRun(core, inv, ref serial,
                activityOpen: program.IsActivityOpen(EngineStandRules.ActivityDefName(EngineTestProjectKind.Chemical)));
            Assert.Equal(EngineStandWorkStatus.Success, u1.status);
            AerospaceEvent evt = EngineStandRules.BuildSuccessEvent(u1.projectKind, u1.batchSerial, u1.multiplier, relatedThingId);
            Assert.True(program.IsActivityOpen(EngineStandRules.ActivityDefName(u1.projectKind)));
            ActivitySettlement s1 = program.Submit(evt);
            Assert.True(s1.accepted);
            Assert.Equal(60.0, s1.TotalGain, 9);
            Assert.True(s1.RecordCount == 1);
            Assert.Equal(60.0, program.Data, 9);
            Assert.Equal(1, program.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.True(program.HasRecord(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(1, program.RecordCount);
            Assert.Equal(1, program.ReceiptCount);
            ActivityReceipt receipt = program.AllFormalReceipts[0];
            Assert.Equal("engine-test", receipt.sourceKind);
            Assert.Equal("stand:1", receipt.sourceInstanceId);
            Assert.Equal("engine-test", receipt.occurrenceId);
            Assert.Equal(AerospaceConstants.EventEngineTestComplete, receipt.eventType);
            Assert.Equal(AerospaceConstants.MissionEngineTest, receipt.missionKind);
            Assert.Equal("4242", receipt.relatedId);
            Assert.Equal(1.0, receipt.multiplier, 9);
            Assert.Equal(0, receipt.priorCount);
            Assert.False(receipt.debug);

            // 重放同一事件：duplicate，不重复计数/给数据。
            ActivitySettlement dup = program.Submit(evt);
            Assert.False(dup.accepted);
            Assert.True(dup.duplicate);
            Assert.Equal(60.0, program.Data, 9);
            Assert.Equal(1, program.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(1, program.ReceiptCount);

            // 第二次成功：60 × 0.65 = 39。
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate u2 = IgniteAndRun(core, inv, ref serial,
                activityOpen: program.IsActivityOpen(AerospaceConstants.ActivityChemicalEngineTest));
            ActivitySettlement s2 = program.Submit(EngineStandRules.BuildSuccessEvent(u2.projectKind, u2.batchSerial, u2.multiplier, relatedThingId));
            Assert.True(s2.accepted);
            Assert.Equal(39.0, s2.TotalGain, 9);
            Assert.Equal(99.0, program.Data, 9);
            Assert.Equal(2, program.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(2, program.ReceiptCount);

            // A7 未开放（R6 未完成）：开始时拒绝，不扣料、不分配批次号。
            EngineStandCore a7 = NewSelected(EngineTestProjectKind.Electric, out MemoryInventory inv7);
            inv7.FillCost(EngineTestProjectKind.Electric, 1.0);
            bool a7Open = program.IsActivityOpen(AerospaceConstants.ActivityElectricPropulsionTest);
            Assert.False(a7Open);
            int beforeSerial = serial;
            EngineStandWorkUpdate a7Blocked = a7.ApplyWork(inv7, a7Open, () => ++serial, 1000, 0.999);
            Assert.Equal(EngineStandWorkStatus.Blocked, a7Blocked.status);
            Assert.Equal(EngineStandBlocker.ResearchLocked, a7Blocked.blocker);
            Assert.Equal(beforeSerial, serial);
            Assert.Equal(200, inv7[EngineTestMaterialKind.Chemfuel]);

            // 开放 R6 后 A7 首测：180。
            world.Open.Add(R6);
            Assert.True(program.IsActivityOpen(AerospaceConstants.ActivityElectricPropulsionTest));
            EngineStandWorkUpdate u7 = IgniteAndRun(a7, inv7, ref serial,
                activityOpen: program.IsActivityOpen(AerospaceConstants.ActivityElectricPropulsionTest));
            ActivitySettlement s7 = program.Submit(EngineStandRules.BuildSuccessEvent(u7.projectKind, u7.batchSerial, u7.multiplier, relatedThingId));
            Assert.True(s7.accepted);
            Assert.Equal(180.0, s7.TotalGain, 9);
            Assert.Equal(279.0, program.Data, 9);
            Assert.Equal(1, program.SuccessCount(AerospaceConstants.ActivityElectricPropulsionTest));
            Assert.Equal(2, program.RecordCount);
            Assert.Equal(2, program.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));

            // 事故（强制火灾）：不 Submit，数据/次数/收据都不变。
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            Assert.True(core.ForceOutcome(EngineTestOutcome.Fire));
            EngineStandWorkUpdate fire = IgniteAndRun(core, inv, ref serial,
                activityOpen: program.IsActivityOpen(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(EngineStandWorkStatus.Accident, fire.status);
            Assert.Equal(279.0, program.Data, 9);
            Assert.Equal(2, program.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(3, program.ReceiptCount);

            // 完成时研究关闭：即使强制成功也不 Submit（CompletionRejected），材料已耗，次数/数据不变。
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            Assert.True(core.ForceOutcome(EngineTestOutcome.Success));
            EngineStandWorkUpdate partial = core.ApplyWork(inv, true, () => ++serial, 1000, 0.999);
            Assert.Equal(EngineStandWorkStatus.InProgress, partial.status);
            world.Open.Remove(R1);
            Assert.False(program.IsActivityOpen(AerospaceConstants.ActivityChemicalEngineTest));
            EngineStandWorkUpdate cutoff = core.ApplyWork(inv, program.IsActivityOpen(AerospaceConstants.ActivityChemicalEngineTest), () => ++serial, 100_000, 0.999);
            Assert.Equal(EngineStandWorkStatus.CompletionRejected, cutoff.status);
            Assert.Equal(EngineStandBlocker.ResearchLocked, cutoff.blocker);
            Assert.Equal(0, inv.Total);
            Assert.Equal(279.0, program.Data, 9);
            Assert.Equal(2, program.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(3, program.ReceiptCount);

            // 重新开放 R1 后的下一次成功：仍按此前 2 次成功衰减（60 × 0.65² = 25.35），被拒绝的完成不占次数。
            world.Open.Add(R1);
            inv.FillCost(EngineTestProjectKind.Chemical, 1.0);
            EngineStandWorkUpdate u3 = IgniteAndRun(core, inv, ref serial,
                activityOpen: program.IsActivityOpen(AerospaceConstants.ActivityChemicalEngineTest));
            ActivitySettlement s3 = program.Submit(EngineStandRules.BuildSuccessEvent(u3.projectKind, u3.batchSerial, u3.multiplier, relatedThingId));
            Assert.True(s3.accepted);
            Assert.Equal(60.0 * 0.65 * 0.65, s3.TotalGain, 9);
            Assert.Equal(3, program.SuccessCount(AerospaceConstants.ActivityChemicalEngineTest));
            Assert.Equal(279.0 + 60.0 * 0.65 * 0.65, program.Data, 9);
            Assert.Equal(4, program.ReceiptCount);
            Assert.False(program.HasRecord("不存在的活动"));
        }

        // ── 13. XML 内容 / 本地化文件 ────────────────────────────────

        [Fact]
        public void Xml_ThingDefs_JobDefs_WorkGiverDefs_MatchDesign()
        {
            string thingPath = TestDefs.DefPath("ThingDefs", "EngineTest.xml");
            XDocument thingDoc = XDocument.Load(thingPath);
            List<XElement> things = thingDoc.Root!.Elements("ThingDef").ToList();
            Assert.Equal(2, things.Count);

            XElement stand = things.Single(e => (string?)e.Element("defName") == "DMSNF_EngineTestStand");
            Assert.Equal("Building", (string?)stand.Element("thingClass"));
            Assert.Equal("NFexp/Aerospace/EngineTestStand", ((string?)stand.Element("graphicData")?.Element("texPath"))?.Trim());
            Assert.Equal("Graphic_Single", (string?)stand.Element("graphicData")?.Element("graphicClass"));
            Assert.Contains("DMSNF_ASP_RocketPropulsion", stand.Element("researchPrerequisites")!.Elements("li").Select(x => x.Value.Trim()));
            Assert.Equal("DMSNF_Spaceflight", (string?)stand.Element("designationCategory"));
            Assert.Contains("NFexp.UI.PlaceWorker_Flight", stand.Element("placeWorkers")!.Elements("li").Select(x => x.Value.Trim()));
            Assert.Contains("PlaceWorker_NotUnderRoof", stand.Element("placeWorkers")!.Elements("li").Select(x => x.Value.Trim()));
            XElement standComp = stand.Element("comps")!.Elements("li").Single(e => (string?)e.Attribute("Class") == "NFexp.Testing.CompProperties_EngineStand");
            List<string> multipliers = standComp.Element("allowedMultipliers")!.Elements("li").Select(x => x.Value.Trim()).ToList();
            Assert.Equal(new[] { "0.5", "1", "1.5", "2" }, multipliers);
            Assert.Equal("1", (string?)standComp.Element("defaultMultiplier"));
            Assert.True(double.Parse((string)standComp.Element("fireChance")!, System.Globalization.CultureInfo.InvariantCulture) > 0);
            Assert.True(double.Parse((string)standComp.Element("explosionChance")!, System.Globalization.CultureInfo.InvariantCulture) > 0);
            Assert.True(double.Parse((string)standComp.Element("detachChance")!, System.Globalization.CultureInfo.InvariantCulture) > 0);
            Assert.Equal("6", (string?)standComp.Element("wreckSteelChemical"));
            Assert.Equal("8", (string?)standComp.Element("wreckSteelElectric"));

            XElement console = things.Single(e => (string?)e.Element("defName") == "DMSNF_EngineTestConsole");
            Assert.Equal("NFexp/Aerospace/EngineTestConsole", ((string?)console.Element("graphicData")?.Element("texPath"))?.Trim());
            Assert.Equal("Graphic_Single", (string?)console.Element("graphicData")?.Element("graphicClass"));
            Assert.Equal("true", (string?)console.Element("graphicData")?.Element("drawRotated"));
            Assert.Equal("true", (string?)console.Element("hasInteractionCell"));
            Assert.Equal("(0,0,2)", (string?)console.Element("interactionCellOffset"));
            Assert.Contains("DMSNF_ASP_RocketPropulsion", console.Element("researchPrerequisites")!.Elements("li").Select(x => x.Value.Trim()));
            Assert.Equal("DMSNF_Spaceflight", (string?)console.Element("designationCategory"));
            Assert.Contains("NFexp.UI.PlaceWorker_Flight", console.Element("placeWorkers")!.Elements("li").Select(x => x.Value.Trim()));
            XElement consoleComp = console.Element("comps")!.Elements("li").Single(e => (string?)e.Attribute("Class") == "NFexp.Testing.CompProperties_EngineTestConsole");
            Assert.Equal("30", (string?)consoleComp.Element("standSearchRadius"));
            Assert.Contains(console.Element("comps")!.Elements("li"), e => (string?)e.Attribute("Class") == "CompProperties_Power");

            XDocument jobDoc = XDocument.Load(TestDefs.DefPath("JobDefs", "Aerospace.xml"));
            Dictionary<string, string> jobs = jobDoc.Root!.Elements("JobDef").ToDictionary(e => (string)e.Element("defName")!, e => (string)e.Element("driverClass")!);
            Assert.Equal("NFexp.Testing.JobDriver_EngineTest", jobs["NFexp_EngineTest"]);
            Assert.Equal("NFexp.Testing.JobDriver_DeliverEngineTestMaterials", jobs["NFexp_DeliverEngineTestMaterials"]);

            XDocument wgDoc = XDocument.Load(TestDefs.DefPath("WorkGiverDefs", "Aerospace.xml"));
            Dictionary<string, WorkGiverXml> wgs = wgDoc.Root!.Elements("WorkGiverDef").ToDictionary(
                e => (string)e.Element("defName")!,
                e => new WorkGiverXml((string)e.Element("giverClass")!, (string)e.Element("workType")!));
            Assert.Equal("NFexp.Testing.WorkGiver_EngineTest", wgs["NFexp_EngineTest"].giverClass);
            Assert.Equal("Research", wgs["NFexp_EngineTest"].workType);
            Assert.Equal("NFexp.Testing.WorkGiver_DeliverEngineTestMaterials", wgs["NFexp_DeliverEngineTestMaterials"].giverClass);
            Assert.Equal("Hauling", wgs["NFexp_DeliverEngineTestMaterials"].workType);
        }

        private sealed record WorkGiverXml(string giverClass, string workType);

        [Fact]
        public void Localisation_Files_ExistAndCoverEngineTestDefs()
        {
            string dir = TestDefs.Root;
            foreach (string lang in new[] { "ChineseSimplified", "English" })
            {
                string keyed = Path.Combine(dir, "Languages", lang, "Keyed", "NFexp_EngineTest.xml");
                Assert.True(File.Exists(keyed), "缺少 Keyed：" + keyed);
                XDocument kd = XDocument.Load(keyed);
                HashSet<string> keys = kd.Root!.Elements().Select(e => e.Name.LocalName).ToHashSet();
                Assert.Contains("NFexp_EngineTest_Block_MissingFuel", keys);
                Assert.Contains("NFexp_EngineTest_Preview_Reward", keys);
                Assert.Contains("NFexp_EngineTest_Msg_Success", keys);

                string thingInj = Path.Combine(dir, "Languages", lang, "DefInjected", "ThingDef", "NFexp_EngineTest.xml");
                Assert.True(File.Exists(thingInj), "缺少 ThingDef DefInjected：" + thingInj);
                HashSet<string> tk = XDocument.Load(thingInj).Root!.Elements().Select(e => e.Name.LocalName).ToHashSet();
                Assert.Contains("DMSNF_EngineTestStand.label", tk);
                Assert.Contains("DMSNF_EngineTestStand.description", tk);
                Assert.Contains("DMSNF_EngineTestConsole.label", tk);
                Assert.Contains("DMSNF_EngineTestConsole.description", tk);

                string jobInj = Path.Combine(dir, "Languages", lang, "DefInjected", "JobDef", "NFexp_EngineTest.xml");
                Assert.True(File.Exists(jobInj), "缺少 JobDef DefInjected：" + jobInj);
                HashSet<string> jk = XDocument.Load(jobInj).Root!.Elements().Select(e => e.Name.LocalName).ToHashSet();
                Assert.Contains("NFexp_EngineTest.reportString", jk);
                Assert.Contains("NFexp_DeliverEngineTestMaterials.reportString", jk);

                string wgInj = Path.Combine(dir, "Languages", lang, "DefInjected", "WorkGiverDef", "NFexp_EngineTest.xml");
                Assert.True(File.Exists(wgInj), "缺少 WorkGiverDef DefInjected：" + wgInj);
                HashSet<string> wk = XDocument.Load(wgInj).Root!.Elements().Select(e => e.Name.LocalName).ToHashSet();
                foreach (string def in new[] { "NFexp_EngineTest", "NFexp_DeliverEngineTestMaterials" })
                {
                    Assert.Contains(def + ".label", wk);
                    Assert.Contains(def + ".verb", wk);
                    Assert.Contains(def + ".gerund", wk);
                }
            }

            // 中英 Keyed 键集合一致。
            HashSet<string> zh = XDocument.Load(Path.Combine(dir, "Languages", "ChineseSimplified", "Keyed", "NFexp_EngineTest.xml")).Root!.Elements().Select(e => e.Name.LocalName).ToHashSet();
            HashSet<string> en = XDocument.Load(Path.Combine(dir, "Languages", "English", "Keyed", "NFexp_EngineTest.xml")).Root!.Elements().Select(e => e.Name.LocalName).ToHashSet();
            Assert.Empty(zh.Except(en));
            Assert.Empty(en.Except(zh));

            // CompProperties XML 字段在 C# public 字段里真实存在（防静默默认值）。
            System.Reflection.Assembly nf = System.Reflection.Assembly.Load("NFexp");
            Type standProps = nf.GetType("NFexp.Testing.CompProperties_EngineStand", throwOnError: true)!;
            Assert.NotNull(standProps.GetField("allowedMultipliers"));
            Assert.NotNull(standProps.GetField("fireChance"));
            Assert.NotNull(standProps.GetField("explosionChance"));
            Assert.NotNull(standProps.GetField("detachChance"));
            Type consoleProps = nf.GetType("NFexp.Testing.CompProperties_EngineTestConsole", throwOnError: true)!;
            Assert.NotNull(consoleProps.GetField("standSearchRadius"));

            // public 调试入口存在（菜单 20 接入契约）。
            Type dbg = nf.GetType("NFexp.Testing.EngineStandDebug", throwOnError: true)!;
            foreach (string name in new[]
                     {
                         "TryGetStand", "FindStandNear", "SelectProject", "SetMultiplier", "ForceNextOutcome",
                         "ClearForcedOutcome", "AddMissingMaterials", "RemoveOneUnitOfEach", "AddMaterial",
                         "RemoveMaterial", "CancelTest", "Preview", "PreviewText", "Snapshot", "DescribeBlocker"
                     })
                Assert.True(dbg.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static).Any(m => m.Name == name),
                    "EngineStandDebug 缺少 public static 方法：" + name);
        }
    }
}
