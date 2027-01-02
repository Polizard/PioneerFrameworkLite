using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using HarmonyLib;
using PioneerFramework.Components;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>
    /// G-01：MapComp 的 owner 绑定字段过 Scribe 往返，读档 FinalizeInit 用 ownerEntityId 重解析并写回结构质量。
    /// </summary>
    public class SpaceMapCompPersistenceTests
    {
        [Fact]
        public void OwnerBinding_ScribeRoundTrip_ThenFinalizeInit_ResolvesOwner()
        {
            using var host = new SpaceAiRuntimeTestHost();
            var group = new SpaceEntityGroup(10, 9) { CelestialBodyId = -1 };
            host.Space.RegisterGroup(group);
            const int mapId = 77;
            var map = new Map
            {
                info = new MapInfo { Size = new IntVec3(8, 1, 8), isPocketMap = true },
                uniqueID = mapId
            };
            map.cellIndices = new CellIndices(map);
            map.roofGrid = new RoofGrid(map);
            map.listerThings = new ListerThings(ListerThingsUse.Global);

            var entity = new SpaceEntity(42, 9) { GroupId = group.GroupId, MapId = mapId, HasMap = true };
            var part = new SpacePart
            {
                partId = 7,
                defName = "PF_ShipPart_Cube",
                boundsSizeShip = new DVector3(4, 4, 4),
                hp = 100f,
                linkedMapId = mapId,
            };
            part.AddComponent(new HullMassComponent { mass = 1000f });
            entity.SetParts(new List<SpacePart> { part });
            host.Space.RegisterEntity(entity);

            var original = new SpaceMapComp(map) { ownerEntityId = entity.EntityId, ownerPartId = part.partId };
            SpaceMapComp restored = RoundTrip(original, map);
            Assert.Equal(entity.EntityId, restored.ownerEntityId);
            Assert.Equal(part.partId, restored.ownerPartId);

            map.components = new List<MapComponent> { restored };
            restored.FinalizeInit();
            Assert.Equal(entity.EntityId, restored.ownerEntityId);
            Assert.Equal(part.partId, restored.ownerPartId);
            Assert.Same(part, restored.OwnerPart);
            Assert.Equal(1.0, part.GetComponent<HullMassComponent>().mass, 3);
        }

        private static T RoundTrip<T>(T data, params object[] ctorArgs) where T : IExposable
        {
            string path = Path.Combine(Path.GetTempPath(), "pfl-mapcomp-" + Guid.NewGuid() + ".xml");
            var prefs = AccessTools.Field(typeof(Prefs), "data");
            object? previous = prefs.GetValue(null);
            prefs.SetValue(null, RuntimeHelpers.GetUninitializedObject(prefs.FieldType));
            var bootstrap = new Harmony("PFL.SpaceMapComp.Scribe");
            bootstrap.Patch(AccessTools.Method(typeof(Log), nameof(Log.Error), new[] { typeof(string) }),
                prefix: new HarmonyMethod(typeof(SpaceMapCompPersistenceTests), nameof(ThrowScribeError)));
            bootstrap.Patch(AccessTools.Method(typeof(GenTypes), nameof(GenTypes.GetTypeInAnyAssembly), new[] { typeof(string), typeof(string) }),
                prefix: new HarmonyMethod(typeof(SpaceMapCompPersistenceTests), nameof(ResolveModType)));
            try
            {
                Scribe.saver.InitSaving(path, "mapcomp-test");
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
            Type? found = typeof(SpaceMapComp).Assembly.GetType(typeName);
            if (found == null) return true;
            __result = found;
            return false;
        }
    }
}
