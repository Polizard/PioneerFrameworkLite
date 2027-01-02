using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using HarmonyLib;
using PioneerFramework.Ships;
using RimWorld;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// 阶段二 S02 运行时测试：用 FakeGame + 可注入 world 覆盖永久并入/主动分离的服务流程
    /// （预检拒绝、甲板归属转移、Part/接口/能力合并、停靠关系与 pending 订单、幂等、失败回滚、分离新身份/新图/Thing 迁移）。
    /// 真实 Map 生成/寻路/合并后的物理与读档为游戏内人工验收项（UNCHECKED）。
    /// </summary>
    public sealed class CompositionRuntimeTests
    {
        // ── FakeGame ────────────────────────────────────────────────────────

        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            private readonly ICraftCompositionWorld? previousCompositionWorld;
            private readonly ICraftSeparationWorld? previousSeparationWorld;
            public readonly Game Game;
            public readonly CraftRegistry Registry;
            public readonly CraftDockingLedger Docking;
            public readonly CraftCompositionLedger Composition;
            public readonly FakeWorld World;

            public FakeGame()
            {
                previous = Current.Game;
                previousCompositionWorld = CraftCompositionService.WorldOverride;
                previousSeparationWorld = CraftSeparationService.WorldOverride;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Registry = new CraftRegistry(Game);
                Docking = new CraftDockingLedger(Game);
                Composition = new CraftCompositionLedger(Game);
                Game.components = new List<GameComponent> { Registry, Docking, Composition };
                AccessTools.Field(typeof(Game), "maps").SetValue(Game, new List<Map>());
                World = new FakeWorld();
                Current.Game = Game;
                CraftCompositionService.WorldOverride = World;
                CraftSeparationService.WorldOverride = World;
            }

            public void Dispose()
            {
                CraftCompositionService.WorldOverride = previousCompositionWorld;
                CraftSeparationService.WorldOverride = previousSeparationWorld;
                Current.Game = previous;
            }
        }

        // ── FakeWorld（合并 + 分离）─────────────────────────────────────────

        private sealed class FakeWorld : ICraftCompositionWorld, ICraftSeparationWorld
        {
            public sealed class FakeMap
            {
                public int mapId;
                public int width = 40;
                public int height = 40;
                public bool tracked = true;
                public int baseCraftId = -1;
                public readonly Dictionary<int, HashSet<DockCell>> owned = new();
                public readonly List<CraftPendingDeckOrderInfo> pending = new();
            }

            public sealed class FakeThing
            {
                public string thingId = "";
                public string label = "";
                public string category = "item";
                public bool isPawn, isBuilding, isAnimal;
                public int mapId = -1;
                public DockCell position;
                public int rotation;
                public List<DockCell> footprint = new();
                public bool migratable = true;
                public string rejectReason = "";
            }

            public sealed class SepRollback
            {
                public int sourceMapId, newMapId, sourceCraftId, newCraftId, oldBaseCraftId;
                public Dictionary<int, HashSet<DockCell>> sourceOwned = new();
                public List<(FakeThing thing, int mapId, DockCell position, int rotation)> things = new();
            }

            public readonly Dictionary<int, FakeMap> Maps = new();
            public readonly List<FakeThing> Things = new();
            public int NextMapId = 100;
            public bool FailNextSetPending;
            public bool FailSeparationApply;
            public bool SeparationThrowAfterApply;
            public int RollbackCalls;
            public readonly List<CraftMigrationFailure> PreflightFailures = new();
            public readonly List<string> Notes = new();

            public FakeMap AddMap(int mapId, int width = 40, int height = 40, int baseCraftId = -1)
            {
                var map = new FakeMap { mapId = mapId, width = width, height = height, baseCraftId = baseCraftId };
                Maps[mapId] = map;
                return map;
            }

            public void SetOwned(int mapId, int craftId, params DockCell[] cells)
            {
                FakeMap map = Maps[mapId];
                foreach (DockCell c in cells)
                {
                    foreach (HashSet<DockCell> set in map.owned.Values) set.Remove(c);
                    if (!map.owned.TryGetValue(craftId, out HashSet<DockCell>? own))
                        map.owned[craftId] = own = new HashSet<DockCell>();
                    own.Add(c);
                }
            }

            public void AddPending(int mapId, int craftId, DockCell cell, int blueprintThingId)
                => Maps[mapId].pending.Add(new CraftPendingDeckOrderInfo { cellX = cell.x, cellZ = cell.z, craftId = craftId, blueprintThingId = blueprintThingId });

            public FakeThing AddThing(int mapId, string id, string label, string category, DockCell pos, int rotation, params DockCell[] footprint)
            {
                var t = new FakeThing
                {
                    thingId = id, label = label, category = category, mapId = mapId, position = pos, rotation = rotation,
                    isPawn = category == "pawn", isBuilding = category == "building", isAnimal = category == "animal"
                };
                if (footprint.Length == 0) t.footprint.Add(pos);
                else t.footprint.AddRange(footprint);
                if (category == "animal") { t.category = "pawn"; t.isPawn = true; }
                Things.Add(t);
                return t;
            }

            private int OwnerOf(FakeMap map, DockCell cell)
            {
                foreach (KeyValuePair<int, HashSet<DockCell>> kv in map.owned)
                    if (kv.Value.Contains(cell)) return kv.Key;
                return -1;
            }

            // ── 合并接口 ──
            public bool TryGetMapInfo(int mapId, out CraftCompositionMapInfo info)
            {
                info = new CraftCompositionMapInfo { mapId = mapId };
                if (!Maps.TryGetValue(mapId, out FakeMap? map)) return false;
                info.width = map.width;
                info.height = map.height;
                info.tracked = map.tracked;
                info.baseCraftId = map.baseCraftId;
                return true;
            }

            public List<DockCell> GetOwnedCells(int mapId, int craftId)
            {
                var list = new List<DockCell>();
                if (Maps.TryGetValue(mapId, out FakeMap? map) && map.owned.TryGetValue(craftId, out HashSet<DockCell>? set))
                    list.AddRange(set);
                list.Sort((a, b) => a.z != b.z ? a.z.CompareTo(b.z) : a.x.CompareTo(b.x));
                return list;
            }

            public bool TryReassignCells(int mapId, int fromCraftId, int toCraftId, IReadOnlyList<DockCell> cells, out string error)
            {
                error = "";
                if (!Maps.TryGetValue(mapId, out FakeMap? map)) { error = "地图未加载。"; return false; }
                foreach (DockCell c in cells)
                {
                    if (OwnerOf(map, c) != fromCraftId)
                    {
                        error = $"格 ({c.x},{c.z}) 不归来源 #{fromCraftId}。";
                        return false;
                    }
                }
                foreach (DockCell c in cells) SetOwned(mapId, toCraftId, c);
                return true;
            }

            public List<CraftPendingDeckOrderInfo> GetPendingOrders(int mapId)
            {
                if (!Maps.TryGetValue(mapId, out FakeMap? map)) return new List<CraftPendingDeckOrderInfo>();
                return map.pending.Select(p => new CraftPendingDeckOrderInfo
                {
                    cellX = p.cellX, cellZ = p.cellZ, blueprintThingId = p.blueprintThingId, craftId = p.craftId, shipyardId = p.shipyardId
                }).ToList();
            }

            public bool TrySetPendingOrderCraft(int mapId, CraftPendingDeckOrderInfo order, int craftId, out string error)
            {
                error = "";
                if (FailNextSetPending)
                {
                    FailNextSetPending = false;
                    error = "模拟待完工订单转移失败";
                    return false;
                }
                if (!Maps.TryGetValue(mapId, out FakeMap? map)) { error = "地图未加载。"; return false; }
                CraftPendingDeckOrderInfo? pending = map.pending.FirstOrDefault(p => p.cellX == order.cellX && p.cellZ == order.cellZ &&
                                                                                    p.blueprintThingId == order.blueprintThingId);
                if (pending == null) { error = "订单不存在。"; return false; }
                pending.craftId = craftId;
                return true;
            }

            public void AfterMergeEntityRebind(int mapId, CraftRecord target, CraftRecord source, bool adoptedSourceEntity, List<string> notes)
                => Notes.Add($"entity-rebind map={mapId} target=#{target.craftId} source=#{source.craftId} adopted={adoptedSourceEntity}");

            // ── 分离接口 ──
            public List<CraftSeparationThingInfo> CollectThings(int mapId, IReadOnlyCollection<DockCell> ownedCells)
            {
                var owned = new HashSet<DockCell>(ownedCells);
                var result = new List<CraftSeparationThingInfo>();
                foreach (FakeThing t in Things)
                {
                    if (t.mapId != mapId) continue;
                    bool intersects = false;
                    foreach (DockCell c in t.footprint)
                        if (owned.Contains(c)) { intersects = true; break; }
                    if (!intersects) continue;
                    result.Add(new CraftSeparationThingInfo
                    {
                        thingId = t.thingId, label = t.label, defName = t.category, category = t.category,
                        isPawn = t.isPawn, isBuilding = t.isBuilding, isAnimal = t.isAnimal,
                        position = t.position, rotation = t.rotation, footprint = new List<DockCell>(t.footprint),
                        migratable = t.migratable, rejectReason = t.rejectReason
                    });
                }
                return result;
            }

            public List<CraftMigrationFailure> CheckScopePreflight(int mapId, IReadOnlyCollection<DockCell> scopeCells)
                => PreflightFailures.Select(f => new CraftMigrationFailure { code = f.code, message = f.message }).ToList();

            public bool TryCreateIndependentMap(int width, int height, string tag, out int mapId, out string error)
            {
                error = "";
                mapId = NextMapId++;
                AddMap(mapId, width, height);
                return true;
            }

            public bool TryApplySeparation(CraftSeparationPlan plan, IReadOnlyList<CraftSeparationThingInfo> scopeThings,
                CraftRecord source, CraftRecord newCraft, int newMapId,
                out CraftSeparationApplyOutcome outcome, out string error)
            {
                outcome = new CraftSeparationApplyOutcome();
                error = "模拟分离迁移失败";
                if (FailSeparationApply) return false;
                FakeMap sourceMap = Maps[plan.mapId];
                FakeMap newMap = Maps[newMapId];
                List<string> thingIds = plan.things.Select(t => t.thingId).ToList();
                var rollback = new SepRollback
                {
                    sourceMapId = plan.mapId,
                    newMapId = newMapId,
                    sourceCraftId = source.craftId,
                    newCraftId = newCraft.craftId,
                    oldBaseCraftId = newMap.baseCraftId,
                    sourceOwned = sourceMap.owned.ToDictionary(kv => kv.Key, kv => new HashSet<DockCell>(kv.Value))
                };
                foreach (string id in thingIds)
                {
                    FakeThing? thing = Things.FirstOrDefault(t => t.thingId == id);
                    if (thing != null) rollback.things.Add((thing, thing.mapId, thing.position, thing.rotation));
                }
                // 校验范围格仍归来源。
                foreach (DockCell c in plan.scopeCells)
                    if (OwnerOf(sourceMap, c) != source.craftId) { error = "范围格归属已变化。"; return false; }
                // 迁移：范围格归属 → 新船新图；Thing 移到目标格/朝向（同一对象）。
                foreach (CraftMigrationCell cell in plan.cells)
                {
                    var src = new DockCell(cell.source.x, cell.source.z);
                    var dst = new DockCell(cell.target.x, cell.target.z);
                    if (sourceMap.owned.TryGetValue(source.craftId, out HashSet<DockCell>? set)) set.Remove(src);
                    if (!newMap.owned.TryGetValue(newCraft.craftId, out HashSet<DockCell>? newSet))
                        newMap.owned[newCraft.craftId] = newSet = new HashSet<DockCell>();
                    newSet.Add(dst);
                }
                newMap.baseCraftId = newCraft.craftId;
                foreach (CraftMigrationThing tm in plan.things)
                {
                    FakeThing? thing = Things.FirstOrDefault(t => t.thingId == tm.thingId);
                    if (thing == null) continue;
                    thing.mapId = newMapId;
                    thing.position = new DockCell(tm.targetPosition.x, tm.targetPosition.z);
                    thing.rotation = tm.targetRotation;
                }
                outcome.applied = true;
                outcome.rollbackState = rollback;
                outcome.movedCells = plan.cells.Count;
                outcome.movedThings = plan.things.Count;
                foreach (string id in thingIds)
                {
                    FakeThing? t = Things.FirstOrDefault(x => x.thingId == id);
                    if (t == null) continue;
                    if (t.isBuilding) outcome.movedBuildings++;
                    if (t.isPawn) outcome.movedPawns++;
                    if (t.isAnimal) outcome.movedAnimals++;
                    if (!t.isBuilding && !t.isPawn) outcome.movedItems++;
                }
                if (SeparationThrowAfterApply)
                {
                    SeparationThrowAfterApply = false;
                    throw new InvalidOperationException("模拟分离后异常");
                }
                return true;
            }

            public bool TryRollbackSeparation(CraftSeparationPlan plan, IReadOnlyList<CraftSeparationThingInfo> scopeThings,
                CraftRecord source, CraftRecord newCraft, int newMapId, CraftSeparationApplyOutcome? outcome, List<string> notes)
            {
                RollbackCalls++;
                if (outcome?.rollbackState is not SepRollback rb) return true;
                if (!Maps.TryGetValue(rb.sourceMapId, out FakeMap? sourceMap) || !Maps.TryGetValue(rb.newMapId, out FakeMap? newMap))
                    return false;
                sourceMap.owned.Clear();
                foreach (KeyValuePair<int, HashSet<DockCell>> kv in rb.sourceOwned)
                    sourceMap.owned[kv.Key] = new HashSet<DockCell>(kv.Value);
                newMap.owned.Clear();
                newMap.baseCraftId = rb.oldBaseCraftId;
                foreach ((FakeThing thing, int mapId, DockCell position, int rotation) in rb.things)
                {
                    thing.mapId = mapId;
                    thing.position = position;
                    thing.rotation = rotation;
                }
                return true;
            }

            public void DestroyIndependentMap(int mapId)
            {
                Maps.Remove(mapId);
            }
        }

        // ── 夹具 ────────────────────────────────────────────────────────────

        private static CraftRecord MakeCraft(FakeGame game, int mapId, CraftKind kind, string name, DockCell origin, params DockCell[] cells)
        {
            CraftRecord craft = game.Registry.CreateCraft(null, kind, name, factionId: 0);
            craft.mapId = mapId;
            craft.state = CraftState.Ready;
            craft.originX = origin.x;
            craft.originZ = origin.z;
            craft.yawSteps = 0;
            craft.hullBounds = new Vector3(4f, 4f, 4f);
            // 便捷约定：origin 格也算本船甲板（本测试夹具中 origin 总落在本船甲板上），再追加额外 cells。
            var owned = new List<DockCell> { origin };
            owned.AddRange(cells);
            game.World.SetOwned(mapId, craft.craftId, owned.ToArray());
            return craft;
        }

        private static CraftDockRelation Relation(string op, int host, int visitor, int keeper, int mapId)
            => new()
            {
                operationId = op, hostCraftId = host, visitorCraftId = visitor, keeperCraftId = keeper,
                mode = DockMode.Traversable, mapMode = DockingMapMode.ReuseExistingMap, mapId = mapId,
                channelTerrainDefName = "Concrete"
            };

        // ── 永久并入 ────────────────────────────────────────────────────────

        [Fact]
        public void Merge_SameMap_TransfersOwnershipPartsCapabilitiesRelationsAndHistory()
        {
            using var game = new FakeGame();
            game.World.AddMap(1, 40, 40, baseCraftId: 2);
            CraftRecord target = MakeCraft(game, 1, CraftKind.Ship, "目标船", new DockCell(5, 5), new DockCell(6, 5));
            target.isBaseCraft = false;
            target.capabilities = CraftCapabilities.Cargo;
            target.capabilityTags.Add("TagA");
            target.hullBounds = new Vector3(10f, 4f, 10f);
            target.InstallPart(new PartPlacement { instanceId = "t1", defName = "T" });
            CraftRecord source = MakeCraft(game, 1, CraftKind.Station, "来源舱段", new DockCell(12, 5), new DockCell(13, 5));
            source.isBaseCraft = true;
            source.capabilities = CraftCapabilities.Crew | CraftCapabilities.DockHost;
            source.capabilityTags.Add("TagB");
            source.hullBounds = new Vector3(6f, 4f, 6f);
            source.InstallPart(new PartPlacement { instanceId = "p1", defName = "P", localPosition = new Vector3(1f, 0f, 0f) });
            source.dockingInterfaces.Add(new CraftPartInterfaceDef { id = "port", x = 1f, y = 0f, z = 0f, normalX = 1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f });
            game.World.Maps[1].baseCraftId = source.craftId;
            CraftRecord third = MakeCraft(game, 1, CraftKind.Ship, "第三方", new DockCell(20, 5), new DockCell(21, 5));

            target.dockedWithCraftId = source.craftId;
            target.dockMode = DockMode.Traversable;
            source.dockedWithCraftId = third.craftId;
            source.dockMode = DockMode.Traversable;
            third.dockedWithCraftId = source.craftId;
            third.dockMode = DockMode.Traversable;
            third.state = CraftState.Docked;
            // 关系1：target ↔ source（并入后清理）；关系2：source(host/keeper) ↔ third（转移给 target）。
            game.Docking.AddOrReplace(Relation("rel-ts", target.craftId, source.craftId, source.craftId, 1));
            game.Docking.AddOrReplace(Relation("rel-st", source.craftId, third.craftId, source.craftId, 1));
            // 来源在待完工格上有一条甲板订单（归来源）→ 并入后转给目标。
            game.World.AddPending(1, source.craftId, new DockCell(15, 5), 9001);
            game.World.AddPending(1, third.craftId, new DockCell(22, 5), 9002);

            int targetPartsBefore = target.installedParts.Count;
            int sourcePartsBefore = source.installedParts.Count;
            Vector3 sourceHullBefore = source.hullBounds;

            CraftMergePreview preview = CraftCompositionService.PreviewMerge(target.craftId, source.craftId);
            Assert.True(preview.available, preview.message);
            Assert.Single(preview.pendingOrdersToTransfer);
            Assert.Contains(preview.finalRelations, r => r.hostCraftId == target.craftId && r.visitorCraftId == third.craftId && r.keeperCraftId == target.craftId);
            // 预览不写世界。
            Assert.Equal(2, game.World.GetOwnedCells(1, source.craftId).Count);
            Assert.False(source.state == CraftState.Merged);

            CraftMergeResult result = CraftCompositionService.PermanentMerge(target.craftId, source.craftId, "merge-1");

            Assert.True(result.success, result.message);
            Assert.Equal(CraftCompositionStatus.Completed, result.status);
            Assert.Equal("ok", result.reason);
            Assert.Equal(2, result.transferredCells);
            Assert.Equal(1, result.addedParts);
            Assert.Equal(1, result.addedInterfaces);
            Assert.Equal(CraftCapabilities.Cargo | CraftCapabilities.Crew | CraftCapabilities.DockHost, result.mergedCapabilities);
            Assert.True(result.targetBecomesBaseCraft);

            // 归属：来源两格转给目标，目标原格保持。
            Assert.Empty(game.World.GetOwnedCells(1, source.craftId));
            Assert.Equal(new[] { new DockCell(5, 5), new DockCell(6, 5), new DockCell(12, 5), new DockCell(13, 5) },
                game.World.GetOwnedCells(1, target.craftId).OrderBy(c => c.z).ThenBy(c => c.x).ToArray());
            // 目标记录：Part/接口/能力/标签/hull/基准；来源记录 Merged 保留追溯、不占图、不再独立。
            Assert.Equal(targetPartsBefore + sourcePartsBefore, target.installedParts.Count);
            Assert.Contains(target.installedParts, p => p.instanceId == "p1");
            Assert.Single(target.dockingInterfaces, i => i.id == "port");
            Assert.Equal(CraftCapabilities.Cargo | CraftCapabilities.Crew | CraftCapabilities.DockHost, target.capabilities);
            Assert.Equal(new[] { "TagA", "TagB" }, target.capabilityTags.ToArray());
            Assert.True(target.hullBounds.X > 10f);
            Assert.True(target.isBaseCraft);
            Assert.Equal(CraftState.Merged, source.state);
            Assert.Equal(target.craftId, source.mergedIntoCraftId);
            Assert.Equal(-1, source.mapId);
            Assert.False(source.isBaseCraft);
            Assert.Empty(source.installedParts);
            Assert.Empty(source.dockingInterfaces);
            Assert.Equal(sourceHullBefore, source.hullBounds);
            // 停靠关系：双方关系移除；来源↔第三方转给目标；dockedWith 同步。
            Assert.DoesNotContain(game.Docking.Relations, r => r.Involves(target.craftId) && r.Involves(source.craftId));
            CraftDockRelation moved = Assert.Single(game.Docking.Relations);
            Assert.Equal("rel-st", moved.operationId);
            Assert.Equal(target.craftId, moved.hostCraftId);
            Assert.Equal(third.craftId, moved.visitorCraftId);
            Assert.Equal(target.craftId, moved.keeperCraftId);
            Assert.Equal(target.craftId, third.dockedWithCraftId);
            Assert.Equal(CraftState.Docked, third.state);
            Assert.Equal(third.craftId, target.dockedWithCraftId);
            Assert.Equal(-1, source.dockedWithCraftId);
            // pending 订单：来源的转给目标；第三方的保持。
            List<CraftPendingDeckOrderInfo> pending = game.World.GetPendingOrders(1);
            Assert.Equal(target.craftId, pending.Single(p => p.blueprintThingId == 9001).craftId);
            Assert.Equal(third.craftId, pending.Single(p => p.blueprintThingId == 9002).craftId);
            // 审计与幂等。
            CraftCompositionRecord record = game.Composition.History.Single(r => r.success && r.baseKey == "merge:merge-1");
            Assert.Equal(target.craftId, record.targetCraftId);
            Assert.Equal(source.craftId, record.sourceCraftId);
            Assert.Equal(2, record.transferredCells);
            CraftMergeResult again = CraftCompositionService.PermanentMerge(target.craftId, source.craftId, "merge-1");
            Assert.True(again.success);
            Assert.Equal(CraftCompositionStatus.AlreadyCompleted, again.status);
            Assert.Equal(2, game.World.GetOwnedCells(1, target.craftId).Count(c => c.x == 12 || c.x == 13));
            // 同一 operationId 换参数被拒绝。
            CraftMergeResult conflict = CraftCompositionService.PermanentMerge(third.craftId, target.craftId, "merge-1");
            Assert.False(conflict.success);
            Assert.Equal("operation-id-conflict", conflict.reason);
        }

        [Fact]
        public void Merge_RejectsCrossMapEntityConflictAndInvalidStates()
        {
            using var game = new FakeGame();
            game.World.AddMap(1);
            game.World.AddMap(2);
            CraftRecord a = MakeCraft(game, 1, CraftKind.Ship, "A", new DockCell(1, 1), new DockCell(2, 1));
            CraftRecord b = MakeCraft(game, 2, CraftKind.Ship, "B", new DockCell(1, 1), new DockCell(2, 1));

            CraftMergeResult cross = CraftCompositionService.PermanentMerge(a.craftId, b.craftId, "cross-1");
            Assert.False(cross.success);
            Assert.Equal("cross-map", cross.reason);
            Assert.Contains("同图", cross.message);
            Assert.Contains("不迁移", cross.message);
            Assert.Equal(new[] { new DockCell(1, 1), new DockCell(2, 1) }, game.World.GetOwnedCells(2, b.craftId).ToArray()); // 跨图拒绝：未改动

            // 实体/编组冲突：不同编组且都有实体 → 拒绝。
            CraftRecord c = MakeCraft(game, 1, CraftKind.Ship, "C", new DockCell(5, 1), new DockCell(6, 1));
            CraftRecord d = MakeCraft(game, 1, CraftKind.Ship, "D", new DockCell(8, 1), new DockCell(9, 1));
            c.entityId = 1; c.groupId = 10;
            d.entityId = 2; d.groupId = 20;
            CraftMergeResult conflict = CraftCompositionService.PermanentMerge(c.craftId, d.craftId, "conflict-1");
            Assert.False(conflict.success);
            Assert.StartsWith("merge-precheck:", conflict.reason);
            Assert.Contains("编组", conflict.message);
            Assert.Equal(2, game.World.GetOwnedCells(1, d.craftId).Count);

            // 同船 / 不存在 / 已并入。
            CraftMergeResult same = CraftCompositionService.PermanentMerge(c.craftId, c.craftId, "same-1");
            Assert.Equal("same-craft", same.reason);
            CraftMergeResult missing = CraftCompositionService.PermanentMerge(c.craftId, 9999, "missing-1");
            Assert.Equal("source-missing", missing.reason);
            d.state = CraftState.Merged;
            CraftMergeResult merged = CraftCompositionService.PermanentMerge(c.craftId, d.craftId, "merged-1");
            Assert.Equal("source-merged", merged.reason);
            // 缺少 operationId 明确拒绝。
            CraftMergeResult noOp = CraftCompositionService.PermanentMerge(a.craftId, c.craftId, "");
            Assert.Equal("missing-operation-id", noOp.reason);
            // 重试同一失败 operationId 不被阻塞（只有回滚不完整才 Block）。
            d.state = CraftState.Ready;
            CraftMergeResult retry = CraftCompositionService.PermanentMerge(c.craftId, d.craftId, "conflict-1");
            Assert.False(retry.success);
            Assert.NotEqual("operation-blocked", retry.reason);
        }

        [Fact]
        public void Merge_FailureOnPendingTransfer_RollsBackEverythingAndAllowsRetry()
        {
            using var game = new FakeGame();
            game.World.AddMap(1, 40, 40);
            CraftRecord target = MakeCraft(game, 1, CraftKind.Ship, "目标", new DockCell(5, 5), new DockCell(6, 5));
            target.capabilities = CraftCapabilities.Cargo;
            target.capabilityTags.Add("T");
            target.InstallPart(new PartPlacement { instanceId = "t1", defName = "T" });
            target.hullBounds = new Vector3(10f, 4f, 10f);
            CraftRecord source = MakeCraft(game, 1, CraftKind.Ship, "来源", new DockCell(9, 5), new DockCell(10, 5));
            source.capabilities = CraftCapabilities.Crew;
            source.InstallPart(new PartPlacement { instanceId = "s1", defName = "S" });
            source.hullBounds = new Vector3(6f, 4f, 6f);
            source.dockingInterfaces.Add(new CraftPartInterfaceDef { id = "p", x = 1f });
            game.World.AddPending(1, source.craftId, new DockCell(11, 5), 777);
            game.Docking.AddOrReplace(Relation("rel", target.craftId, source.craftId, target.craftId, 1));
            target.dockedWithCraftId = source.craftId;
            source.dockedWithCraftId = target.craftId;
            source.state = CraftState.Docked;
            game.World.FailNextSetPending = true;
            Vector3 targetHullBefore = target.hullBounds;

            CraftMergeResult result = CraftCompositionService.PermanentMerge(target.craftId, source.craftId, "rollback-1");

            Assert.False(result.success);
            Assert.Equal(CraftCompositionStatus.FailedRecovered, result.status);
            Assert.Equal("failed-recovered", result.reason);
            Assert.Contains("整体恢复原状", result.message);
            // 归属恢复。
            Assert.Equal(new[] { new DockCell(5, 5), new DockCell(6, 5) }, game.World.GetOwnedCells(1, target.craftId).ToArray());
            Assert.Equal(new[] { new DockCell(9, 5), new DockCell(10, 5) }, game.World.GetOwnedCells(1, source.craftId).ToArray());
            // 记录恢复。
            Assert.Equal(CraftState.Docked, source.state);
            Assert.NotEqual(CraftState.Merged, source.state);
            Assert.Equal(1, source.mapId);
            Assert.Equal(-1, source.mergedIntoCraftId);
            Assert.Single(source.installedParts);
            Assert.Single(source.dockingInterfaces);
            Assert.Single(target.installedParts);
            Assert.Equal(CraftCapabilities.Cargo, target.capabilities);
            Assert.Equal(new[] { "T" }, target.capabilityTags.ToArray());
            Assert.Equal(targetHullBefore, target.hullBounds);
            // 关系与 dockedWith 恢复。
            CraftDockRelation rel = Assert.Single(game.Docking.Relations);
            Assert.Equal("rel", rel.operationId);
            Assert.Equal(source.craftId, target.dockedWithCraftId);
            Assert.Equal(target.craftId, source.dockedWithCraftId);
            // 订单未转移。
            Assert.Equal(source.craftId, game.World.GetPendingOrders(1).Single().craftId);
            // 失败记录 + 未阻塞：同 operationId 重试成功。
            Assert.Contains(game.Composition.History, r => !r.success && r.baseKey == "merge:rollback-1" && r.code == "failed-recovered");
            CraftMergeResult retry = CraftCompositionService.PermanentMerge(target.craftId, source.craftId, "rollback-1");
            Assert.True(retry.success, retry.message);
            Assert.Equal(CraftCompositionStatus.Completed, retry.status);
            Assert.Equal(CraftState.Merged, source.state);
            Assert.Equal(target.craftId, game.World.GetPendingOrders(1).Single().craftId);
        }

        [Fact]
        public void Merge_DuplicateRelationAfterTransfer_IsRejectedInPrecheck()
        {
            using var game = new FakeGame();
            game.World.AddMap(1, 40, 40, baseCraftId: 1);
            CraftRecord host = MakeCraft(game, 1, CraftKind.Ship, "宿主", new DockCell(2, 2), new DockCell(3, 2));
            host.isBaseCraft = true;
            CraftRecord a = MakeCraft(game, 1, CraftKind.Ship, "来船A", new DockCell(8, 2), new DockCell(9, 2));
            CraftRecord b = MakeCraft(game, 1, CraftKind.Ship, "来船B", new DockCell(12, 2), new DockCell(13, 2));
            game.Docking.AddOrReplace(Relation("rel-ha", host.craftId, a.craftId, host.craftId, 1));
            game.Docking.AddOrReplace(Relation("rel-hb", host.craftId, b.craftId, host.craftId, 1));
            host.dockedWithCraftId = a.craftId;
            a.dockedWithCraftId = host.craftId;
            b.dockedWithCraftId = host.craftId;
            a.state = CraftState.Docked;
            b.state = CraftState.Docked;
            // 把 A 并入 B：A 与 host 的关系会变成 B↔host，与 B 现有关系重复 → 预检拒绝。
            CraftMergeResult result = CraftCompositionService.PermanentMerge(b.craftId, a.craftId, "dup-rel-1");
            Assert.False(result.success);
            Assert.Equal("docking-relation-conflict", result.reason);
            Assert.Contains("重复", result.message);
            Assert.Equal(CraftState.Docked, a.state);
            Assert.Equal(2, game.World.GetOwnedCells(1, a.craftId).Count);
            Assert.Equal(2, game.Docking.Relations.Count);
        }

        // ── 主动工程分离 ────────────────────────────────────────────────────

        private static (CraftRecord craft, FakeWorld.FakeThing pawn, FakeWorld.FakeThing item, FakeWorld.FakeThing wall) SetupSeparable(FakeGame game)
        {
            game.World.AddMap(1, 40, 40, baseCraftId: 1);
            // A 组件：{(2,2),(3,2),(2,3)}；B 组件（留在原船）：{(10,10),(11,10)}。
            CraftRecord craft = MakeCraft(game, 1, CraftKind.Ship, "工程船", new DockCell(2, 2),
                new DockCell(2, 2), new DockCell(3, 2), new DockCell(2, 3), new DockCell(10, 10), new DockCell(11, 10));
            craft.isBaseCraft = true;
            craft.capabilities = CraftCapabilities.Cargo | CraftCapabilities.Construction;
            craft.capabilityTags.Add("ShipTag");
            // 根锚点落在 A 内的 Part（局部 (0,0) → 地图 (2,2)）与落在 B 外的 Part（局部 (8,8) → 地图 (10,10)）。
            craft.InstallPart(new PartPlacement { instanceId = "inA", defName = "A", localPosition = new Vector3(0f, 0f, 0f) });
            craft.InstallPart(new PartPlacement { instanceId = "inA-child", defName = "AC", parentPartId = "inA", localPosition = new Vector3(0f, 0f, 0.5f) });
            craft.InstallPart(new PartPlacement { instanceId = "inB", defName = "B", localPosition = new Vector3(8f, 0f, 8f) });
            craft.InstallPart(new PartPlacement { instanceId = "far", defName = "F", localPosition = new Vector3(30f, 0f, 30f) });
            craft.dockingInterfaces.Add(new CraftPartInterfaceDef { id = "portA", x = 0f, y = 0f, z = 0f, normalX = 1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f });
            craft.dockingInterfaces.Add(new CraftPartInterfaceDef { id = "portB", x = 8f, y = 0f, z = 8f, normalX = 1f, normalY = 0f, normalZ = 0f, upX = 0f, upY = 0f, upZ = 1f });
            craft.hullBounds = new Vector3(8f, 4f, 8f);
            FakeWorld.FakeThing wall = game.World.AddThing(1, "wall-1", "墙壁", "building", new DockCell(2, 2), 1, new DockCell(2, 2));
            FakeWorld.FakeThing pawn = game.World.AddThing(1, "pawn-1", "殖民者甲", "pawn", new DockCell(3, 2), 2, new DockCell(3, 2));
            FakeWorld.FakeThing item = game.World.AddThing(1, "item-1", "钢铁", "item", new DockCell(2, 3), 0, new DockCell(2, 3));
            // 范围外（B 组件）的物体必须留在原船。
            game.World.AddThing(1, "outside-1", "箱外物品", "item", new DockCell(10, 10), 0, new DockCell(10, 10));
            return (craft, pawn, item, wall);
        }

        [Fact]
        public void Separation_SameMap_SeparatesScopeIntoNewCraftAndMap_PreservesOutside()
        {
            using var game = new FakeGame();
            (CraftRecord craft, _, _, _) = SetupSeparable(game);
            var seed = new[] { new DockCell(2, 2) };

            CraftSeparationPreview preview = CraftSeparationService.Preview(craft.craftId, seed);
            Assert.True(preview.available, preview.message);
            Assert.Equal(3, preview.scopeCount);
            Assert.Equal(5, preview.ownedCount);
            Assert.Equal(2, preview.scopeMinX);
            Assert.Equal(2, preview.scopeMinZ);
            Assert.Equal(3, preview.scopeMaxX);
            Assert.Equal(3, preview.scopeMaxZ);
            // 内容 2x2 → 12x12 新图，原点 (6,6)、yaw 0。
            Assert.Equal(12, preview.newMapWidth);
            Assert.Equal(12, preview.newMapHeight);
            Assert.Equal(6, preview.newCraftOriginX);
            Assert.Equal(6, preview.newCraftOriginZ);
            Assert.Equal(0, preview.newCraftYawSteps);
            Assert.Equal(3, preview.thingCount);
            Assert.Equal(1, preview.buildingCount);
            Assert.Equal(1, preview.pawnCount);
            Assert.Equal(1, preview.itemCount);
            // Part 根锚点：inA 根在范围内（inA-child 随行）；inB 在 B；far 无法归属留给原船并说明。
            Assert.Equal(new[] { "inA", "inA-child" }, preview.parts!.movedParts.Select(p => p.instanceId).ToArray());
            Assert.Equal(new[] { "inA" }, preview.movedRootPartIds.ToArray());
            Assert.Equal(1, preview.movedRootCount);
            Assert.Equal(2, preview.movedPartCount);
            Assert.Equal(new[] { "inB", "far" }, preview.parts.stayingParts.Select(p => p.instanceId).ToArray());
            Assert.Contains("far", preview.unattributedParts);
            Assert.Contains(preview.notes, n => n.Contains("far") && n.Contains("随原船保留"));
            Assert.Equal(new[] { "portA" }, preview.movedInterfaceIds.ToArray());
            // 预览不写世界。
            Assert.Equal(5, game.World.GetOwnedCells(1, craft.craftId).Count);
            Assert.Single(game.World.Maps);

            CraftSeparationResult result = CraftSeparationService.Separate(craft.craftId, seed, "sep-1");

            Assert.True(result.success, result.message);
            Assert.Equal(CraftSeparationStatus.Completed, result.status);
            Assert.Equal("ok", result.reason);
            Assert.Equal(craft.craftId, result.sourceCraftId);
            Assert.Equal(1, result.sourceMapId);
            Assert.True(result.newCraftId > 0);
            Assert.Equal(100, result.newMapId);
            Assert.Equal(3, result.movedCells);
            Assert.Equal(3, result.movedThings);
            Assert.Equal(1, result.movedPawns);
            Assert.Equal(1, result.movedItems);
            Assert.Equal(1, result.movedBuildings);
            Assert.Equal(2, result.movedParts);
            Assert.Equal(1, result.movedInterfaces);

            // 原船留在原图，只剩 B 组件；原船 Part/接口只保留范围外者；显式能力/标签不变。
            Assert.Equal(1, craft.mapId);
            Assert.Equal(new[] { new DockCell(10, 10), new DockCell(11, 10) }, game.World.GetOwnedCells(1, craft.craftId).ToArray());
            Assert.Equal(new[] { "inB", "far" }, craft.installedParts.Select(p => p.instanceId).ToArray());
            Assert.Equal(new[] { "portB" }, craft.dockingInterfaces.Select(i => i.id).ToArray());
            Assert.Equal(CraftCapabilities.Cargo | CraftCapabilities.Construction, craft.capabilities);
            Assert.Equal(new[] { "ShipTag" }, craft.capabilityTags.ToArray());

            // 新船籍：独立身份/新图/新基准/来源追溯；Part/接口随行；不继承原船显式/标签能力。
            CraftRecord newCraft = game.Registry.Get(result.newCraftId)!;
            Assert.NotNull(newCraft);
            Assert.Equal(100, newCraft.mapId);
            Assert.Equal(CraftKind.Ship, newCraft.kind);
            Assert.Equal(CraftState.Ready, newCraft.state);
            Assert.Equal(craft.craftId, newCraft.separatedFromCraftId);
            Assert.True(newCraft.isBaseCraft);
            Assert.Equal(6, newCraft.originX);
            Assert.Equal(6, newCraft.originZ);
            Assert.Equal(0, newCraft.yawSteps);
            Assert.Equal(new Vector3(2f, 4f, 2f), newCraft.hullBounds);
            Assert.Equal(CraftCapabilities.None, newCraft.capabilities);
            Assert.Empty(newCraft.capabilityTags);
            Assert.Equal(new[] { "inA", "inA-child" }, newCraft.installedParts.Select(p => p.instanceId).ToArray());
            Assert.Equal("inA", newCraft.installedParts.Single(p => p.instanceId == "inA-child").parentPartId);
            Assert.Equal(new[] { "portA" }, newCraft.dockingInterfaces.Select(i => i.id).ToArray());
            Assert.Contains("分离体", newCraft.name);

            // 新图归属：A 的 3 格平移映射（min (2,2) → offset 5 → 新图 (5,5) 等）；原图 A 格已清空；B 格不动。
            Assert.Equal(new[] { new DockCell(5, 5), new DockCell(6, 5), new DockCell(5, 6) },
                game.World.GetOwnedCells(100, newCraft.craftId).OrderBy(c => c.z).ThenBy(c => c.x).ToArray());
            Assert.Equal(new[] { new DockCell(10, 10), new DockCell(11, 10) }, game.World.GetOwnedCells(1, craft.craftId).ToArray());
            Assert.Equal(newCraft.craftId, game.World.Maps[100].baseCraftId);

            // Thing 实例（同一对象）迁到新图目标格：墙壁 (2,2)→(5,5) 朝向不变；Pawn (3,2)→(6,5)；物品 (2,3)→(5,6)；范围外物品留在原图。
            FakeWorld.FakeThing wall = game.World.Things.Single(t => t.thingId == "wall-1");
            Assert.Equal(100, wall.mapId);
            Assert.Equal(new DockCell(5, 5), wall.position);
            Assert.Equal(1, wall.rotation);
            FakeWorld.FakeThing pawn = game.World.Things.Single(t => t.thingId == "pawn-1");
            Assert.Equal(100, pawn.mapId);
            Assert.Equal(new DockCell(6, 5), pawn.position);
            Assert.Equal(2, pawn.rotation);
            FakeWorld.FakeThing item = game.World.Things.Single(t => t.thingId == "item-1");
            Assert.Equal(100, item.mapId);
            Assert.Equal(new DockCell(5, 6), item.position);
            FakeWorld.FakeThing outside = game.World.Things.Single(t => t.thingId == "outside-1");
            Assert.Equal(1, outside.mapId);
            Assert.Equal(new DockCell(10, 10), outside.position);

            // 审计与幂等。
            CraftCompositionRecord rec = game.Composition.History.Single(r => r.success && r.baseKey == "sep:sep-1");
            Assert.Equal(craft.craftId, rec.sourceCraftId);
            Assert.Equal(newCraft.craftId, rec.newCraftId);
            Assert.Equal(100, rec.newMapId);
            Assert.Equal(3, rec.transferredCells);
            CraftSeparationResult again = CraftSeparationService.Separate(craft.craftId, seed, "sep-1");
            Assert.True(again.success);
            Assert.Equal(CraftSeparationStatus.AlreadyCompleted, again.status);
            Assert.Equal(newCraft.craftId, again.newCraftId);
            Assert.Equal(2, game.Registry.Crafts.Count); // 不重复建船
            Assert.Equal(2, game.World.Maps.Count);
            // 同 operationId 换种子被拒绝。
            CraftSeparationResult conflict = CraftSeparationService.Separate(craft.craftId, new[] { new DockCell(10, 10) }, "sep-1");
            Assert.False(conflict.success);
            Assert.Equal("operation-id-conflict", conflict.reason);
        }

        [Fact]
        public void Separation_PreviewRejectsWholeShipNonOwnedEmptyAndPendingOrder()
        {
            using var game = new FakeGame();
            game.World.AddMap(1);
            CraftRecord craft = MakeCraft(game, 1, CraftKind.Ship, "整船", new DockCell(2, 2), new DockCell(3, 2));

            // 连通整船 → 拒绝并给“先断开连接甲板”的原因。
            CraftSeparationPreview whole = CraftSeparationService.Preview(craft.craftId, new[] { new DockCell(2, 2) });
            Assert.False(whole.available);
            Assert.Contains("分离范围覆盖整船", whole.message);
            Assert.Contains("请先断开连接甲板或选择已断开结构", whole.message);
            CraftSeparationResult wholeResult = CraftSeparationService.Separate(craft.craftId, new[] { new DockCell(2, 2) }, "whole-1");
            Assert.False(wholeResult.success);
            Assert.Equal(CraftSeparationStatus.Rejected, wholeResult.status);
            Assert.Equal(1, game.Registry.Crafts.Count);
            Assert.Single(game.World.Maps);

            // 空种子 / 非本船种子。
            CraftSeparationPreview empty = CraftSeparationService.Preview(craft.craftId, Array.Empty<DockCell>());
            Assert.False(empty.available);
            Assert.Contains("未选择目标结构", empty.message);
            CraftSeparationPreview foreign = CraftSeparationService.Preview(craft.craftId, new[] { new DockCell(9, 9) });
            Assert.False(foreign.available);
            Assert.Contains("不是本船的归属甲板格", foreign.message);

            // 待完工甲板订单 → 明确拒绝。
            game.World.AddPending(1, craft.craftId, new DockCell(5, 5), 1234);
            CraftSeparationPreview pending = CraftSeparationService.Preview(craft.craftId, new[] { new DockCell(2, 2) });
            Assert.False(pending.available);
            Assert.Equal("pending-deck-order", pending.reason);
            Assert.Contains("待完工的甲板订单", pending.message);

            // 分离体不存在/已并入。
            CraftRecord merged = MakeCraft(game, 1, CraftKind.Ship, "已并入", new DockCell(6, 6), new DockCell(7, 7));
            merged.state = CraftState.Merged;
            CraftSeparationResult missing = CraftSeparationService.Separate(9999, new[] { new DockCell(0, 0) }, "missing-1");
            Assert.False(missing.success);
            Assert.Equal("craft-missing", missing.reason);
            CraftSeparationResult mergedResult = CraftSeparationService.Separate(merged.craftId, new[] { new DockCell(6, 6) }, "merged-1");
            Assert.False(mergedResult.success);
            Assert.Equal("craft-merged", mergedResult.reason);
        }

        [Fact]
        public void Separation_WorldFailure_RollsBackAndCleansNewCraftAndMap_ThenRetrySucceeds()
        {
            using var game = new FakeGame();
            (CraftRecord craft, _, _, _) = SetupSeparable(game);
            var seed = new[] { new DockCell(2, 2) };
            game.World.FailSeparationApply = true;

            CraftSeparationResult failed = CraftSeparationService.Separate(craft.craftId, seed, "sep-fail-1");

            Assert.False(failed.success);
            Assert.Equal(CraftSeparationStatus.FailedRecovered, failed.status);
            Assert.Equal("apply-failed", failed.reason);
            // 世界与原船未被破坏；新船/新图已清理。
            Assert.Equal(5, game.World.GetOwnedCells(1, craft.craftId).Count);
            Assert.Single(game.World.Maps); // 新图已销毁
            Assert.Single(game.Registry.Crafts); // 新船已移除
            Assert.Equal(4, craft.installedParts.Count);
            Assert.Equal(2, craft.dockingInterfaces.Count);
            Assert.Contains(game.Composition.History, r => !r.success && r.baseKey == "sep:sep-fail-1");
            // 未阻塞：同一 operationId 重试成功。
            game.World.FailSeparationApply = false;
            CraftSeparationResult retry = CraftSeparationService.Separate(craft.craftId, seed, "sep-fail-1");
            Assert.True(retry.success, retry.message);
            Assert.Equal(3, retry.movedCells);
            Assert.Equal(2, game.World.Maps.Count);
        }

        [Fact]
        public void Separation_ExceptionAfterWorldApply_RollsBackWorldAndRecords_ThenRetrySucceeds()
        {
            using var game = new FakeGame();
            (CraftRecord craft, _, _, _) = SetupSeparable(game);
            var seed = new[] { new DockCell(2, 2) };
            game.World.SeparationThrowAfterApply = true;

            CraftSeparationResult failed = CraftSeparationService.Separate(craft.craftId, seed, "sep-throw-1");

            Assert.False(failed.success);
            Assert.Equal(CraftSeparationStatus.FailedRecovered, failed.status);
            Assert.Contains("模拟分离后异常", failed.message);
            Assert.True(game.World.RollbackCalls >= 1);
            // 世界已恢复：原图 5 格、物体都在原图、新图/新船已清理。
            Assert.Equal(5, game.World.GetOwnedCells(1, craft.craftId).Count);
            Assert.Single(game.World.Maps);
            Assert.Single(game.Registry.Crafts);
            Assert.All(game.World.Things, t => Assert.Equal(1, t.mapId));
            Assert.Equal(4, craft.installedParts.Count);
            Assert.Equal(2, craft.dockingInterfaces.Count);
            // 重试成功。
            CraftSeparationResult retry = CraftSeparationService.Separate(craft.craftId, seed, "sep-throw-1");
            Assert.True(retry.success, retry.message);
            Assert.Equal(2, game.Registry.Crafts.Count);
            Assert.Equal(2, game.World.Maps.Count);
        }

        [Fact]
        public void Separation_ByPartResolvesRootAnchor_AndDoesNotLoseUnattributed()
        {
            using var game = new FakeGame();
            (CraftRecord craft, _, _, _) = SetupSeparable(game);

            CraftSeparationPreview preview = CraftSeparationService.PreviewForPart(craft.craftId, "inA-child");
            Assert.True(preview.available, preview.message);
            Assert.Contains("inA", preview.message);
            Assert.Equal(3, preview.scopeCount);
            CraftSeparationPreview missing = CraftSeparationService.PreviewForPart(craft.craftId, "nope");
            Assert.False(missing.available);
            Assert.Contains("不在当前航天器", missing.message);

            CraftSeparationResult result = CraftSeparationService.SeparateFromPart(craft.craftId, "inA", "sep-part-1");
            Assert.True(result.success, result.message);
            CraftRecord newCraft = game.Registry.Get(result.newCraftId)!;
            Assert.Contains(newCraft.installedParts, p => p.instanceId == "inA");
            Assert.Contains(newCraft.installedParts, p => p.instanceId == "inA-child");
            // 无法归属的 far 仍在原船（不悄悄丢），并在 notes 说明。
            Assert.Contains(craft.installedParts, p => p.instanceId == "far");
            Assert.Contains(result.notes, n => n.Contains("far") && n.Contains("随原船保留"));
        }

        [Fact]
        public void Separation_MultiSeedSeparatesMultipleStructures()
        {
            using var game = new FakeGame();
            game.World.AddMap(1);
            CraftRecord craft = MakeCraft(game, 1, CraftKind.Ship, "多结构", new DockCell(0, 0),
                new DockCell(0, 0), new DockCell(1, 0), new DockCell(5, 5), new DockCell(6, 5), new DockCell(20, 20));
            var seeds = new[] { new DockCell(0, 0), new DockCell(5, 5) };
            CraftSeparationPreview preview = CraftSeparationService.Preview(craft.craftId, seeds);
            Assert.True(preview.available, preview.message);
            Assert.Equal(4, preview.scopeCount);

            CraftSeparationResult result = CraftSeparationService.Separate(craft.craftId, seeds, "sep-multi-1");
            Assert.True(result.success, result.message);
            Assert.Equal(4, result.movedCells);
            Assert.Equal(new[] { new DockCell(20, 20) }, game.World.GetOwnedCells(1, craft.craftId).ToArray());
            CraftRecord newCraft = game.Registry.Get(result.newCraftId)!;
            // 两结构并集包围盒 x 0..6 (7)、z 0..5 (6) → 新图 15x14，offset 4，(0,0)→(4,4)、(5,5)→(9,9)。
            Assert.Equal(new Vector3(7f, 4f, 6f), newCraft.hullBounds);
            Assert.Equal(15, game.World.Maps[result.newMapId].width);
            Assert.Equal(14, game.World.Maps[result.newMapId].height);
            Assert.Equal(new[] { new DockCell(4, 4), new DockCell(5, 4), new DockCell(9, 9), new DockCell(10, 9) },
                game.World.GetOwnedCells(result.newMapId, newCraft.craftId).OrderBy(c => c.z).ThenBy(c => c.x).ToArray());
        }
    }
}
