using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using HarmonyLib;
using PioneerFramework.Landing;
using RimWorld;
using UnityEngine;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// P2-1：Area_Ship + GameComponent_ShipRegistry + 派生 cellShip。
    /// 判据：同图两船不串格、D14 抢占结果、D15 地板、16 软上限、存档往返。
    /// </summary>
    public class ShipRegistryTests
    {
        [Fact]
        public void ShipGrid_IndexesAndRejectsOutOfBounds()
        {
            var grid = new ShipGrid(8, 8);
            var cell = new IntVec3(1, 0, 1);
            grid.Set(cell, 2);
            Assert.Equal(2, grid.Get(cell));
            Assert.Equal(CellIndicesUtility.CellToIndex(cell, 8), grid.Index(cell));
            Assert.Throws<ArgumentOutOfRangeException>(() => grid.Get(new IntVec3(8, 0, 1)));
            Assert.Throws<ArgumentOutOfRangeException>(() => grid.Get(new IntVec3(1, 0, -1)));
        }

        [Fact]
        public void ShipFloorRule_OnlyAcceptsPflShipFloor()
        {
            Assert.True(ShipFloorRule.IsShipFloor(Floor()));
            // P3b-3a：普通人工地板不再自动算船格，必须专用 PFL_ShipFloor。
            Assert.False(ShipFloorRule.IsShipFloor(new TerrainDef
            {
                defName = "PFL_RegularFloor",
                isFoundation = false,
                natural = false,
                tags = new List<string> { "Floor" },
                affordances = Affordances()
            }));
            Assert.False(ShipFloorRule.IsShipFloor(null));
            Assert.False(ShipFloorRule.IsShipFloor(new TerrainDef { defName = "PFL_Other", isFoundation = true, natural = false, tags = new List<string> { "Floor" }, affordances = Affordances() }));
        }

        [Fact]
        public void TwoShipsOnSameMap_DoNotShareCells()
        {
            using var f = new Fixture();
            (ShipRecord _, Area_Ship areaA) = f.NewShip(1, "A");
            (ShipRecord _, Area_Ship areaB) = f.NewShip(1, "B");
            TerrainDef floor = Floor();
            var cell = new IntVec3(1, 0, 1);

            Assert.Equal(ShipCellResult.Assigned, f.Registry.CanAssignCell(areaA, cell, true, floor, out _));
            areaA.InnerGrid[cell] = true;
            f.Registry.MarkDirty(f.Map);
            Assert.Equal((ushort)1, f.Registry.GetCellShip(f.Map, cell));
            Assert.Same(areaA, f.Registry.GetShipAt(f.Map, cell));

            Assert.Equal(ShipCellResult.NeedsConfirmation, f.Registry.CanAssignCell(areaB, cell, true, floor, out string reason));
            Assert.Contains("confirmation", reason);
            Assert.Equal((ushort)1, f.Registry.GetCellShip(f.Map, cell));
            Assert.Same(areaA, f.Registry.GetShipAt(f.Map, cell));
            Assert.False(areaB.InnerGrid[cell]);

            areaA.InnerGrid[cell] = false;
            f.Registry.MarkDirty(f.Map);
            Assert.Equal(ShipCellResult.NoChange, f.Registry.CanAssignCell(areaA, cell, false, null, out _));
            Assert.Equal((ushort)0, f.Registry.GetCellShip(f.Map, cell));
            Assert.Null(f.Registry.GetShipAt(f.Map, cell));

            Assert.Equal(ShipCellResult.Assigned, f.Registry.CanAssignCell(areaB, cell, true, floor, out _));
            areaB.InnerGrid[cell] = true;
            f.Registry.MarkDirty(f.Map);
            Assert.Equal((ushort)2, f.Registry.GetCellShip(f.Map, cell));
            Assert.Same(areaB, f.Registry.GetShipAt(f.Map, cell));
            Assert.True(areaB.InnerGrid[cell]);
            Assert.False(areaA.InnerGrid[cell]);
        }

        [Fact]
        public void NonPlayerShipCell_IsRejected()
        {
            using var f = new Fixture();
            (ShipRecord _, Area_Ship playerShip) = f.NewShip(1, "Player");
            (ShipRecord _, Area_Ship aiShip) = f.NewShip(2, "AI");
            TerrainDef floor = Floor();
            var cell = new IntVec3(2, 0, 2);

            Assert.Equal(ShipCellResult.Assigned, f.Registry.CanAssignCell(playerShip, cell, true, floor, out _));
            playerShip.InnerGrid[cell] = true;
            f.Registry.MarkDirty(f.Map);
            Assert.Equal(ShipCellResult.RejectedNonPlayer, f.Registry.CanAssignCell(aiShip, cell, true, floor, out _));
            Assert.Same(playerShip, f.Registry.GetShipAt(f.Map, cell));

            var other = new IntVec3(3, 0, 3);
            Assert.Equal(ShipCellResult.Assigned, f.Registry.CanAssignCell(aiShip, other, true, floor, out _));
            aiShip.InnerGrid[other] = true;
            f.Registry.MarkDirty(f.Map);
            Assert.Equal(ShipCellResult.RejectedNonPlayer, f.Registry.CanAssignCell(playerShip, other, true, floor, out _));
            Assert.Same(aiShip, f.Registry.GetShipAt(f.Map, other));
        }

        [Fact]
        public void FloorAndBounds_AreRejectedWithoutMutation()
        {
            using var f = new Fixture();
            (ShipRecord _, Area_Ship ship) = f.NewShip(1, "A");
            TerrainDef floor = Floor();
            var cell = new IntVec3(4, 0, 4);

            Assert.Equal(ShipCellResult.RejectedFloor, f.Registry.CanAssignCell(ship, cell, true, null, out _));
            Assert.Equal(ShipCellResult.RejectedFloor, f.Registry.CanAssignCell(ship, cell, true,
                new TerrainDef { isFoundation = true, natural = true, affordances = Affordances() }, out _));
            Assert.Equal(ShipCellResult.RejectedOutOfBounds, f.Registry.CanAssignCell(ship, new IntVec3(99, 0, 99), true, floor, out _));
            Assert.Equal(ShipCellResult.NoChange, f.Registry.CanAssignCell(ship, cell, false, null, out _));
            Assert.Equal((ushort)0, f.Registry.GetCellShip(f.Map, cell));
            Assert.False(ship.InnerGrid[cell]);
        }

        [Fact]
        public void TransferPolicy_RequiresConfirmationBetweenPlayerShips()
        {
            using var f = new Fixture();
            (ShipRecord _, Area_Ship playerA) = f.NewShip(1, "A");
            (ShipRecord _, Area_Ship playerB) = f.NewShip(1, "B");
            (ShipRecord _, Area_Ship ai) = f.NewShip(2, "AI");
            TerrainDef floor = Floor();
            var playerCell = new IntVec3(6, 0, 6);
            var aiCell = new IntVec3(7, 0, 7);
            playerA.InnerGrid[playerCell] = true;
            ai.InnerGrid[aiCell] = true;
            f.Registry.MarkDirty(f.Map);

            Assert.Equal(ShipCellResult.NeedsConfirmation, f.Registry.CanTransferCell(playerB, playerCell, floor, out _));
            Assert.Equal(ShipCellResult.NoChange, f.Registry.CanTransferCell(playerA, playerCell, floor, out _));
            Assert.Equal(ShipCellResult.Assigned, f.Registry.CanTransferCell(playerB, new IntVec3(5, 0, 5), floor, out _));
            Assert.Equal(ShipCellResult.RejectedNonPlayer, f.Registry.CanTransferCell(playerA, aiCell, floor, out _));
            Assert.Equal(ShipCellResult.RejectedFloor, f.Registry.CanTransferCell(playerB, new IntVec3(4, 0, 4), null, out _));
        }

        [Fact]
        public void AnchorPlacement_RejectsAnotherShipArea()
        {
            using var f = new Fixture();
            (ShipRecord a, Area_Ship areaA) = f.NewShip(1, "A");
            (ShipRecord b, _) = f.NewShip(1, "B");
            var occupied = new IntVec3(2, 0, 2);
            areaA.InnerGrid[occupied] = true;
            f.Registry.MarkDirty(f.Map);

            Assert.True(f.Registry.CanPlaceAnchor(f.Map, occupied, a.CraftId, out _));
            Assert.False(f.Registry.CanPlaceAnchor(f.Map, occupied, b.CraftId, out _));
            Assert.False(f.Registry.CanPlaceAnchor(f.Map, occupied, -1, out _));
            Assert.True(f.Registry.CanPlaceAnchor(f.Map, new IntVec3(3, 0, 3), b.CraftId, out _));
            Assert.False(f.Registry.CanPlaceAnchor(f.Map, new IntVec3(99, 0, 99), b.CraftId, out _));
        }

        [Fact]
        public void LandingPlacement_RejectsAnotherShipArea()
        {
            using var f = new Fixture();
            (ShipRecord record, Area_Ship area) = f.NewShip(1, "A");
            var cell = new IntVec3(2, 0, 2);
            area.InnerGrid[cell] = true;
            f.Registry.MarkDirty(f.Map);
            var footprint = new LandingFootprint(new[] { new IntVec3(0, 0, 0) });
            var task = new LandingTaskData { ShipCraftId = -1 };

            Assert.False(LandingShipAreaService.ValidatePlacement(task, f.Map, cell, footprint, out LandingReport rejected));
            Assert.False(rejected.Success);

            task.ShipCraftId = record.CraftId;
            Assert.True(LandingShipAreaService.ValidatePlacement(task, f.Map, cell, footprint, out LandingReport accepted));
            Assert.True(accepted.Success);
        }

        [Fact]
        public void PerMapSoftCap_AllowsSeventeenthShipWithWarning()
        {
            using var f = new Fixture();
            for (int i = 0; i < GameComponent_ShipRegistry.MaxShipsPerMap + 1; i++)
                f.NewShip(1, "S" + i);
            Assert.Equal(GameComponent_ShipRegistry.MaxShipsPerMap + 1, f.Registry.Ships.Count);
        }

        [Fact]
        public void AreaShipScribe_RetainsIdentityAndCells()
        {
            using var f = new Fixture();
            (ShipRecord _, Area_Ship area) = f.NewShip(1, "Alpha");
            area.SetLabel("Alpha renamed");
            area.SetColor(Color.red);
            var cell = new IntVec3(5, 0, 5);
            area.InnerGrid[cell] = true;

            Area_Ship restored = RoundTrip(area);

            Assert.Equal(area.ID, restored.ID);
            Assert.Equal(area.CraftId, restored.CraftId);
            Assert.Equal("Alpha renamed", restored.RenamableLabel);
            Assert.Equal(Color.red, restored.Color);
            Assert.True(restored.InnerGrid[cell]);
            Assert.Equal(1, restored.InnerGrid.TrueCount);
            Assert.Equal(area.GetUniqueLoadID(), restored.GetUniqueLoadID());
        }

        [Fact]
        public void RegistryScribe_RetainsShipsAndNextCraftId()
        {
            using var f = new Fixture();
            f.NewShip(1, "A");
            f.NewShip(2, "B");

            GameComponent_ShipRegistry restored = RoundTrip(f.Registry, f.Game);

            Assert.Equal(2, restored.Ships.Count);
            Assert.Equal(1, restored.Ships[0].CraftId);
            Assert.Equal(2, restored.Ships[1].CraftId);
            Assert.Equal(1, restored.Ships[0].FactionId);
            Assert.Equal(2, restored.Ships[1].FactionId);
            Assert.Equal(f.Map.uniqueID, restored.Ships[0].MapId);

            ShipRecord third = restored.CreateShip(f.Map, 1, "C", Color.white);
            Assert.Equal(3, third.CraftId);
        }

        private static TerrainDef Floor()
        {
            return new TerrainDef
            {
                defName = "PFL_ShipFloor",
                isFoundation = true,
                natural = false,
                tags = new List<string> { "Floor" },
                affordances = Affordances()
            };
        }

        private static List<TerrainAffordanceDef> Affordances()
        {
            return new List<TerrainAffordanceDef>
            {
                new TerrainAffordanceDef { defName = "Walkable" },
                new TerrainAffordanceDef { defName = "Heavy" }
            };
        }

        private static T RoundTrip<T>(T data, params object[] ctorArgs) where T : IExposable
        {
            string path = Path.Combine(Path.GetTempPath(), "pfl-ship-" + Guid.NewGuid() + ".xml");
            var prefs = AccessTools.Field(typeof(Prefs), "data");
            object? previous = prefs.GetValue(null);
            prefs.SetValue(null, RuntimeHelpers.GetUninitializedObject(prefs.FieldType));
            var bootstrap = new Harmony("PFL.ShipRegistry.Scribe");
            bootstrap.Patch(AccessTools.Method(typeof(Log), nameof(Log.Error), new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(ShipRegistryTests), nameof(ThrowScribeError)));
            bootstrap.Patch(AccessTools.Method(typeof(GenTypes), nameof(GenTypes.GetTypeInAnyAssembly), new[] { typeof(string), typeof(string) }),
                prefix: new HarmonyMethod(typeof(ShipRegistryTests), nameof(ResolveModType)));
            try
            {
                Scribe.saver.InitSaving(path, "ship-test");
                Scribe_Deep.Look(ref data, "data", ctorArgs);
                Scribe.saver.FinalizeSaving();
                T restored = default!;
                Scribe.loader.InitLoading(path);
                Scribe_Deep.Look(ref restored, "data", ctorArgs);
                Scribe.loader.FinalizeLoading();
                return restored;
            }
            finally
            {
                bootstrap.UnpatchAll(bootstrap.Id);
                Scribe.ForceStop();
                prefs.SetValue(null, previous);
                if (File.Exists(path)) File.Delete(path);
            }
        }

        private static bool ThrowScribeError(string text) => throw new InvalidOperationException(text);

        private static bool ResolveModType(string typeName, ref Type __result)
        {
            Type? found = typeof(ShipRecord).Assembly.GetType(typeName);
            if (found == null) return true;
            __result = found;
            return false;
        }

        private sealed class Fixture : IDisposable
        {
            private static Faction? player;
            private readonly Game? previous;
            private readonly Harmony harmony = new Harmony("PFL.ShipRegistry.Host");

            internal readonly Game Game;
            internal readonly Map Map;
            internal readonly GameComponent_ShipRegistry Registry;

            public Fixture()
            {
                previous = Current.Game;
                player = (Faction)RuntimeHelpers.GetUninitializedObject(typeof(Faction));
                player.loadID = 1;
                harmony.Patch(AccessTools.PropertyGetter(typeof(Faction), nameof(Faction.OfPlayer)),
                    prefix: new HarmonyMethod(typeof(Fixture), nameof(SupplyPlayer)));

                Game = (Game)RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Game.uniqueIDsManager = new UniqueIDsManager();
                Game.components = new List<GameComponent>();
                Current.Game = Game;

                Map = new Map
                {
                    info = new MapInfo { Size = new IntVec3(8, 1, 8) },
                    uniqueID = 1
                };
                Map.areaManager = new AreaManager(Map);

                Registry = new GameComponent_ShipRegistry(Game);
                Game.components.Add(Registry);
            }

            internal (ShipRecord record, Area_Ship area) NewShip(int factionId, string name)
            {
                ShipRecord record = Registry.CreateShip(Map, factionId, name, Color.white);
                Area_Ship area = Map.areaManager.AllAreas.OfType<Area_Ship>().Single(a => a.ID == record.AreaId);
                return (record, area);
            }

            public void Dispose()
            {
                Current.Game = previous;
                player = null;
                harmony.UnpatchAll(harmony.Id);
            }

            private static bool SupplyPlayer(ref Faction __result)
            {
                __result = player!;
                return false;
            }
        }
    }
}
