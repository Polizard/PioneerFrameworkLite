using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// T6 真实持有者转运回归（不创建真实 Map）：用 T5 的真实对接关系 + T4 的真实 CraftCrewHold 验证
    /// 预览/执行、逐项预留、部分堆叠精确分割、容量/能力/权限/端口拒绝、对象同一性与数量/质量守恒。
    /// 有图站内接收格、真空/增压/门受阻安全判定与自动卸载的完整链路仍需游戏内验收。
    /// </summary>
    public sealed class CraftTransferRuntimeTests
    {
        private sealed class World : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly CraftDockingLedger Ledger;
            public readonly CraftCrewContainmentService Containment;

            public World()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Game.components = new List<GameComponent>();
                Game.uniqueIDsManager = new UniqueIDsManager();
                typeof(Game).GetField("maps", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.SetValue(Game, new List<Map>());
                Current.Game = Game;
                Registry = CraftRegistry.Require();
                Ledger = new CraftDockingLedger(Game);
                Game.components.Add(Ledger);
                Containment = CraftCrewContainmentService.Require();
            }

            public void Dispose() => Current.Game = previous;
        }

        private sealed class MassStatScope : IDisposable
        {
            private readonly StatDef? previous;
            private readonly StatDef? previousHitPoints;
            public MassStatScope()
            {
                previous = StatDefOf.Mass;
                previousHitPoints = StatDefOf.MaxHitPoints;
                StatDefOf.Mass = new StatDef { defName = "PF_T6TestMass", defaultBaseValue = 0f, immutable = true };
                StatDefOf.Mass.Worker.SetCacheability(true);
                // Thing.SplitOff → ThingMaker.MakeThing → Thing.PostMake 读取 MaxHitPoints；测试夹具必须显式注入该 StatDef（与 T4 对 Mass 的口径一致）。
                StatDefOf.MaxHitPoints = new StatDef { defName = "PF_T6TestMaxHitPoints", defaultBaseValue = 100f, immutable = true };
                StatDefOf.MaxHitPoints.Worker.SetCacheability(true);
            }
            public void Dispose()
            {
                StatDefOf.Mass = previous!;
                StatDefOf.MaxHitPoints = previousHitPoints!;
            }
        }

        private sealed class PartDefsScope : IDisposable
        {
            private readonly ShipPartDef[] previous = DefDatabase<ShipPartDef>.AllDefsListForReading.ToArray();
            public PartDefsScope()
            {
                DefDatabase<ShipPartDef>.Add(CargoBay("T6TestCargoBay", 600f));
                DefDatabase<ShipPartDef>.Add(new ShipPartDef { defName = "T6TestCrewCabin", label = "T6 乘员舱", category = "cabin", massKg = 100f, crewCapacity = 2f });
            }
            private static ShipPartDef CargoBay(string defName, float capacityKg) => new()
            {
                defName = defName, label = defName, category = "cargo", massKg = 100f,
                presets = new List<PartComponentPreset>
                {
                    new PartComponentPreset
                    {
                        typeId = "CargoComponentData",
                        parameters = new List<PartComponentPresetParam>
                        {
                            new PartComponentPresetParam { key = "capacityKg", value = capacityKg.ToString(System.Globalization.CultureInfo.InvariantCulture) }
                        }
                    }
                }
            };
            public void Dispose()
            {
                DefDatabase<ShipPartDef>.Clear();
                DefDatabase<ShipPartDef>.Add(previous);
            }
        }

        private static CraftPartInterfaceDef Port(string id, float x, float z, float nx, float nz, bool cargo = true) => new()
        {
            id = id, kind = CraftMountKind.Docking, x = x, y = 0, z = z, normalX = nx, normalY = 0, normalZ = nz,
            upX = 0, upY = 0, upZ = 1, width = 2f, height = 2f, channelMinLength = 1f, channelMaxLength = 2f,
            supportsTraversable = true, supportsMechanical = true, sharePower = true, shareFuel = true, shareCargo = cargo
        };

        private static CraftRecord MakeCraft(World w, CraftKind kind, string name, bool cargo = true)
        {
            CraftRecord c = w.Registry.CreateCraft(null, kind, name, factionId: 0, isBaseCraft: kind == CraftKind.Station);
            c.hullBounds = new Vector3(6, 4, 6);
            if (kind == CraftKind.Station) c.capabilities = CraftCapabilities.DockHost;
            c.dockingInterfaces.Add(Port("port-a", 3, 0, 1, 0, cargo));
            c.installedParts.Add(new PartPlacement { instanceId = "cab", defName = "T6TestCrewCabin", stageId = 0 });
            c.installedParts.Add(new PartPlacement { instanceId = "bay", defName = "T6TestCargoBay", stageId = 0 });
            return c;
        }

        private static CraftDockRelation Dock(World w, CraftRecord host, CraftRecord visitor)
        {
            CraftDockResult r = CraftDockingService.Dock(host.craftId, visitor.craftId, new DockRequest
            {
                mode = DockMode.Mechanical,
                hostPort = new PortRef(host.craftId, "port-a"),
                visitorPort = new PortRef(visitor.craftId, "port-a")
            });
            Assert.True(r.success, r.message);
            CraftDockRelation rel = w.Ledger.FindAll(host.craftId).Single(x => x.visitorCraftId == visitor.craftId);
            Assert.True(CraftDockingService.ValidateDockedRelation(rel, out string valid), valid);
            return rel;
        }

        private static CraftTransferRequest Request(CraftRecord host, CraftRecord visitor, int sourceCraftId, int targetCraftId)
            => new()
            {
                hostCraftId = host.craftId, visitorCraftId = visitor.craftId,
                hostPortId = "port-a", visitorPortId = "port-a",
                sourceCraftId = sourceCraftId, targetCraftId = targetCraftId, requesterFactionId = 0
            };

        private static Pawn FakePawn(string name, int factionLed = -1)
        {
            var def = new ThingDef { defName = name, label = name, category = ThingCategory.Pawn, stackLimit = 1, thingClass = typeof(Pawn) };
            return new Pawn { def = def, stackCount = 1 };
        }

        private static ThingWithComps FakeCargo(string name, int stackCount, float unitMassKg) => new()
        {
            def = new ThingDef
            {
                defName = name, label = name, category = ThingCategory.Item, stackLimit = 10, thingClass = typeof(ThingWithComps),
                statBases = new List<StatModifier>
                {
                    new StatModifier { stat = StatDefOf.Mass, value = unitMassKg },
                    new StatModifier { stat = StatDefOf.MaxHitPoints, value = 100f }
                }
            },
            stackCount = stackCount
        };

        [Fact]
        public void PreviewAndTransfer_HoldToHold_KeepsRealObjects_PartialStack_AndConservesCountAndMass()
        {
            using var w = new World();
            using var mass = new MassStatScope();
            using var defs = new PartDefsScope();
            CraftRecord station = MakeCraft(w, CraftKind.Station, "首站");
            CraftRecord ship = MakeCraft(w, CraftKind.Ship, "货船");
            CraftDockRelation rel = Dock(w, station, ship);
            Assert.True((rel.capabilities & DockTransferCapabilities.Boarding) != 0);
            Assert.True((rel.capabilities & DockTransferCapabilities.Cargo) != 0);
            Assert.Equal(0, (int)(rel.capabilities & DockTransferCapabilities.Crew));

            CraftCrewHold shipHold = w.Containment.EnsureHold(ship.craftId);
            Pawn pawn = FakePawn("T6殖民者");
            ThingWithComps steel = FakeCargo("T6钢材", 5, 10f);
            Assert.True(w.Containment.TryAdd(ship.craftId, pawn).success);
            Assert.True(w.Containment.TryAdd(ship.craftId, steel).success);
            Assert.Equal(2, shipHold.contents.Count);

            CraftTransferRequest request = Request(station, ship, ship.craftId, station.craftId);
            var lines = new List<CraftTransferLine>
            {
                new() { thing = pawn, count = -1 },
                new() { thing = steel, count = 2 }
            };
            CraftTransferPreview preview = CraftTransferService.PreviewTransfer(request, lines);
            Assert.True(preview.allowed, preview.message);
            Assert.All(preview.lines, l => Assert.True(l.allowed, l.reason));
            Assert.Equal(2, preview.targetSeatCapacity);
            Assert.Equal(0, preview.targetSeatUsed);
            Assert.Equal(2, preview.targetSeatFree);
            Assert.Equal(600f, preview.targetCargoCapacityKg, 3);
            Assert.Equal(0f, preview.targetCargoUsedKg, 3);
            Assert.Equal(20f, preview.targetCargoIncomingKg, 3);
            Assert.Equal(580f, preview.targetCargoFreeKg, 3);
            // 预览必须只读：没有移动任何对象。
            Assert.True(shipHold.contents.Contains(pawn));
            Assert.Equal(5, steel.stackCount);

            CraftTransferResult result = CraftTransferService.TryTransfer(request, lines);
            Assert.True(result.success, result.message);
            Assert.False(result.partial, result.message);
            Assert.Equal(1, result.transferredPawns);
            Assert.Equal(2, result.transferredItems);
            Assert.Equal(20f, result.transferredKg, 3);
            CraftCrewHold stationHold = w.Containment.FindHold(station.craftId)!;
            Assert.Same(pawn, stationHold.contents.OfType<Pawn>().Single());
            Assert.Equal(1, stationHold.contents.OfType<Pawn>().Count());
            Assert.Equal(3, steel.stackCount);
            Assert.True(shipHold.contents.Contains(steel));
            ThingWithComps moved = stationHold.contents.OfType<ThingWithComps>().Single(t => t != steel && t != pawn);
            Assert.Equal(2, moved.stackCount);
            Assert.Equal(5, steel.stackCount + moved.stackCount);
            Assert.True(CraftCrewContainmentService.TrySumCargoMassKg(stationHold.contents, out float usedKg, out string massError), massError);
            Assert.Equal(20f, usedKg, 3);
            Assert.Equal(600f, stationHold.cargoCapacityKg, 3);

            // 第二次只处理余量：同一对象再转 3 个，合堆后总质量 50 kg 守恒。
            CraftTransferResult rest = CraftTransferService.TryTransfer(request, new List<CraftTransferLine> { new() { thing = steel, count = 3 } });
            Assert.True(rest.success, rest.message);
            Assert.Equal(3, rest.transferredItems);
            Assert.Equal(0, shipHold.contents.Count);
            Assert.True(CraftCrewContainmentService.TrySumCargoMassKg(stationHold.contents, out float usedAfter, out string massAfterError), massAfterError);
            Assert.Equal(50f, usedAfter, 3);
            Assert.Equal(5, stationHold.contents.Where(t => !(t is Pawn)).Sum(t => t.stackCount));
        }

        [Fact]
        public void OverCapacity_RejectsExcessLines_TransfersAllowedOnes_AndLeavesRestAtSource()
        {
            using var w = new World();
            using var mass = new MassStatScope();
            using var defs = new PartDefsScope();
            CraftRecord station = MakeCraft(w, CraftKind.Station, "容量站");
            CraftRecord ship = MakeCraft(w, CraftKind.Ship, "满载船");
            Dock(w, station, ship);
            // 来源船用夹具显式容量 5 人，才能装入 3 人制造“目标只有 2 席”的过量场景；目标站仍按真实 2 席。
            CraftCrewHold shipHold = w.Containment.EnsureHold(ship.craftId, 5);
            Pawn p1 = FakePawn("T6甲");
            Pawn p2 = FakePawn("T6乙");
            Pawn p3 = FakePawn("T6丙");
            foreach (Pawn p in new[] { p1, p2, p3 }) Assert.True(w.Containment.TryAdd(ship.craftId, p).success);
            // 来源船加装第二个货舱（总 1200 kg）才能装下 700 kg 重货；目标站仍是 600 kg。
            ship.installedParts.Add(new PartPlacement { instanceId = "bay2", defName = "T6TestCargoBay", stageId = 0 });
            ThingWithComps heavy = FakeCargo("T6重货", 7, 100f);
            Assert.True(w.Containment.TryAdd(ship.craftId, heavy).success);
            CraftTransferRequest request = Request(station, ship, ship.craftId, station.craftId);
            var lines = new List<CraftTransferLine>
            {
                new() { thing = p1, count = -1 },
                new() { thing = p2, count = -1 },
                new() { thing = p3, count = -1 },
                new() { thing = heavy, count = -1 }
            };
            CraftTransferPreview preview = CraftTransferService.PreviewTransfer(request, lines);
            Assert.True(preview.allowed);
            Assert.True(preview.lines[0].allowed, preview.lines[0].reason);
            Assert.True(preview.lines[1].allowed, preview.lines[1].reason);
            Assert.False(preview.lines[2].allowed);
            Assert.Equal(CraftTransferCodes.TargetCapacity, preview.lines[2].code);
            Assert.Contains("容量", preview.lines[2].reason);
            Assert.False(preview.lines[3].allowed);
            Assert.Equal(CraftTransferCodes.TargetCapacity, preview.lines[3].code);
            Assert.Contains("货舱", preview.lines[3].reason);
            Assert.Equal(2, preview.targetSeatFree);

            CraftTransferResult result = CraftTransferService.TryTransfer(request, lines);
            Assert.True(result.success, result.message);
            Assert.True(result.partial);
            Assert.Equal(CraftTransferCodes.Partial, result.code);
            Assert.Equal(2, result.transferredPawns);
            Assert.Equal(0, result.transferredItems);
            Assert.Equal(1, shipHold.contents.OfType<Pawn>().Count());
            Assert.Same(p3, shipHold.contents.OfType<Pawn>().Single());
            Assert.True(shipHold.contents.Contains(heavy));
            Assert.Equal(7, heavy.stackCount);
            CraftCrewHold stationHold = w.Containment.FindHold(station.craftId)!;
            Assert.Equal(2, stationHold.contents.OfType<Pawn>().Count());
            Assert.DoesNotContain(p3, stationHold.contents.OfType<Pawn>());
            // 重试只看余量：先转出 1 个 Pawn 不可能（舱满）；先腾出座位后只转余下的 p3。
            Assert.Equal(2, shipHold.contents.Count);
            bool blockedThird = CraftTransferService.PreviewTransfer(request, new List<CraftTransferLine> { new() { thing = p3, count = -1 } }).allowed;
            Assert.False(blockedThird);
        }

        [Fact]
        public void MissingCargoCapability_RejectsItems_ButBoardingStillTransfersCrew()
        {
            using var w = new World();
            using var mass = new MassStatScope();
            using var defs = new PartDefsScope();
            CraftRecord station = MakeCraft(w, CraftKind.Station, "无货权站");
            CraftRecord ship = MakeCraft(w, CraftKind.Ship, "无货权船", cargo: false);
            CraftDockRelation rel = Dock(w, station, ship);
            Assert.Equal(0, (int)(rel.capabilities & DockTransferCapabilities.Cargo));
            Assert.True((rel.capabilities & DockTransferCapabilities.Boarding) != 0);
            Assert.Equal(0, (int)(rel.capabilities & DockTransferCapabilities.Crew));
            CraftCrewHold shipHold = w.Containment.EnsureHold(ship.craftId);
            Pawn pawn = FakePawn("T6接驳员");
            ThingWithComps item = FakeCargo("T6禁运件", 2, 5f);
            Assert.True(w.Containment.TryAdd(ship.craftId, pawn).success);
            Assert.True(w.Containment.TryAdd(ship.craftId, item).success);
            CraftTransferRequest request = Request(station, ship, ship.craftId, station.craftId);
            CraftTransferPreview preview = CraftTransferService.PreviewTransfer(request, new List<CraftTransferLine>
            {
                new() { thing = pawn, count = -1 },
                new() { thing = item, count = -1 }
            });
            Assert.True(preview.lines[0].allowed, preview.lines[0].reason);
            Assert.False(preview.lines[1].allowed);
            Assert.Equal(CraftTransferCodes.CapabilityMissing, preview.lines[1].code);
            Assert.Contains("Cargo", preview.lines[1].reason);

            CraftTransferResult result = CraftTransferService.TryTransfer(request, new List<CraftTransferLine>
            {
                new() { thing = pawn, count = -1 },
                new() { thing = item, count = -1 }
            });
            Assert.True(result.success, result.message);
            Assert.True(result.partial);
            Assert.Equal(1, result.transferredPawns);
            Assert.Equal(0, result.transferredItems);
            Assert.True(shipHold.contents.Contains(item));
            Assert.False(shipHold.contents.Contains(pawn));
            Assert.Single(w.Containment.FindHold(station.craftId)!.contents.OfType<Pawn>());
        }

        [Fact]
        public void InvalidRelation_Permission_Direction_AndBadQuantity_AreRejectedWithoutMoving()
        {
            using var w = new World();
            using var mass = new MassStatScope();
            using var defs = new PartDefsScope();
            CraftRecord station = MakeCraft(w, CraftKind.Station, "权限站");
            CraftRecord ship = MakeCraft(w, CraftKind.Ship, "权限船");
            CraftRecord outsider = MakeCraft(w, CraftKind.Ship, "第三方船");
            Dock(w, station, ship);
            CraftCrewHold shipHold = w.Containment.EnsureHold(ship.craftId);
            Pawn pawn = FakePawn("T6待转");
            Assert.True(w.Containment.TryAdd(ship.craftId, pawn).success);
            var line = new List<CraftTransferLine> { new() { thing = pawn, count = -1 } };

            CraftTransferRequest badPort = Request(station, ship, ship.craftId, station.craftId);
            badPort.visitorPortId = "port-z";
            CraftTransferResult badPortResult = CraftTransferService.TryTransfer(badPort, line);
            Assert.False(badPortResult.success);
            Assert.Equal(CraftTransferCodes.RelationInvalid, badPortResult.code);
            Assert.Contains("对接关系无效", badPortResult.message);

            CraftTransferRequest badFaction = Request(station, ship, ship.craftId, station.craftId);
            badFaction.requesterFactionId = 7;
            CraftTransferResult badFactionResult = CraftTransferService.TryTransfer(badFaction, line);
            Assert.False(badFactionResult.success);
            Assert.Equal(CraftTransferCodes.PermissionDenied, badFactionResult.code);

            CraftTransferRequest wrongPair = Request(station, ship, ship.craftId, outsider.craftId);
            CraftTransferResult wrongPairResult = CraftTransferService.TryTransfer(wrongPair, line);
            Assert.False(wrongPairResult.success);
            Assert.Equal(CraftTransferCodes.InvalidRequest, wrongPairResult.code);
            Assert.Contains("主船↔来船", wrongPairResult.message);

            CraftTransferRequest good = Request(station, ship, ship.craftId, station.craftId);
            CraftTransferPreview badCount = CraftTransferService.PreviewTransfer(good, new List<CraftTransferLine>
            {
                new() { thing = pawn, count = 2 }
            });
            Assert.False(badCount.lines[0].allowed);
            Assert.Equal(CraftTransferCodes.ObjectInvalid, badCount.lines[0].code);
            Assert.True(shipHold.contents.Contains(pawn));
            Assert.Null(w.Containment.FindHold(station.craftId));

            // 目标位置有图/无图不接受非法对象：不在来源持有者中的对象必须拒绝。
            ThingWithComps stray = FakeCargo("T6游荡件", 1, 3f);
            CraftTransferPreview strayPreview = CraftTransferService.PreviewTransfer(good, new List<CraftTransferLine>
            {
                new() { thing = stray, count = 1 }
            });
            Assert.False(strayPreview.lines[0].allowed);
            Assert.Equal(CraftTransferCodes.SourceNotHeld, strayPreview.lines[0].code);
        }
    }
}
