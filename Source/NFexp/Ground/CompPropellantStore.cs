using static NFexp.UI.FlightDesk;
using System.Collections.Generic;
using NFexp.Launch;
using RimWorld;
using UnityEngine;
using Verse;

namespace NFexp.Ground
{
    /// <summary>推进剂储罐配置（交接稿 §2.2：1 单位化合燃料 = 100 kg 推进剂；满罐 100 t 扣 1000 单位）。</summary>
    public class CompProperties_PropellantStore : CompProperties
    {
        /// <summary>库容（化合燃料单位；1000 单位 = 100,000 kg 推进剂）。</summary>
        public bool startCollecting = true;
        public float maxUnits = 1000f;
        /// <summary>有效半径（格）：覆盖发射工位/试车台；边界含等号。</summary>
        public float serviceRadius = 30f;
        /// <summary>工人在罐边灌装每批燃料的速率（kg/秒）。</summary>
        public float intakeKgPerSecond = 5000f;

        public CompProperties_PropellantStore()
        {
            compClass = typeof(CompPropellantStore);
        }
    }

    /// <summary>
    /// 推进剂储罐（地面临时储罐）：以 kg 记账，接收半径内的化合燃料物品（每单位 +100 kg）与箭内回输；
    /// 只向范围内的发射工位供料；不四舍五入、不创建物品。存档持久化 storedKg。
    /// </summary>
    public class CompPropellantStore : ThingComp
    {
        private float storedKg;

        public CompProperties_PropellantStore Props => (CompProperties_PropellantStore)props;

        public bool intakeEnabled = true;
        public int intakeVersion;

        public void SetIntake(bool enabled)
        {
            if (intakeEnabled == enabled) return;
            intakeEnabled = enabled;
            intakeVersion++;
        }

        public override void Initialize(CompProperties properties)
        {
            base.Initialize(properties);
            intakeEnabled = Props.startCollecting;
        }

        public bool CanCollect(bool forbidden) => intakeEnabled && !forbidden;
        public float StoredKg => storedKg;
        public float CapacityKg => Props.maxUnits * (float)NfFuelingCore.ChemfuelKgPerUnit;
        public float FreeKg => Mathf.Max(0f, CapacityKg - storedKg);
        public float Units => storedKg / (float)NfFuelingCore.ChemfuelKgPerUnit;

        /// <summary>边界含等号：设施中心到工位中心距离 ≤ serviceRadius。</summary>
        public bool InRange(IntVec3 cell)
        {
            if (parent == null || !parent.Spawned) return false;
            float dx = parent.Position.x - cell.x;
            float dz = parent.Position.z - cell.z;
            float dist = Mathf.Sqrt(dx * dx + dz * dz);
            return dist <= Props.serviceRadius + 0.001f;
        }

        public float DistanceTo(IntVec3 cell)
        {
            if (parent == null) return float.MaxValue;
            float dx = parent.Position.x - cell.x;
            float dz = parent.Position.z - cell.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        /// <summary>加入 [0, FreeKg] 内的量；返回实际接收量。</summary>
        public float AddKg(float kg)
        {
            if (!(kg > 0f) || float.IsNaN(kg) || float.IsInfinity(kg)) return 0f;
            float accepted = Mathf.Min(kg, FreeKg);
            if (accepted <= 0f) return 0f;
            storedKg = Mathf.Clamp(storedKg + accepted, 0f, CapacityKg);
            return accepted;
        }

        /// <summary>取出 [0, StoredKg] 内的量；返回实际取出量。</summary>
        public float TakeKg(float kg)
        {
            if (!(kg > 0f) || float.IsNaN(kg) || float.IsInfinity(kg)) return 0f;
            float taken = Mathf.Min(kg, storedKg);
            if (taken <= 0f) return 0f;
            storedKg = Mathf.Clamp(storedKg - taken, 0f, CapacityKg);
            return taken;
        }

        /// <summary>调试/读档校验用：直接设值（仍受容量约束；传 0 表示清空）。</summary>
        public void DebugSetStoredKg(float kg)
        {
            if (parent?.Spawned == true && !Prefs.DevMode) return;
            if (float.IsNaN(kg) || float.IsInfinity(kg)) return;
            storedKg = Mathf.Clamp(kg, 0f, CapacityKg);
        }

        public override string CompInspectStringExtra() => Fuel(StoredKg) + " / " + Fuel(CapacityKg) + " · " + T(intakeEnabled ? "IntakeOn" : "IntakeOff");

        public override IEnumerable<Gizmo> CompGetGizmosExtra() => Commands(parent, "Supply");

        public override void PostDraw()
        {
            base.PostDraw();
            GroundCrewDrawing.Draw(parent, null);
        }

        public override void PostDrawExtraSelectionOverlays()
        {
            base.PostDrawExtraSelectionOverlays();
            Ring(parent, Props.serviceRadius);
        }

        public override void PostExposeData()
        {
            base.PostExposeData();
            Scribe_Values.Look(ref intakeVersion, "nfIntakeVersion", 0);
            Scribe_Values.Look(ref intakeEnabled, "nfCollectChemfuel", true);
            Scribe_Values.Look(ref storedKg, "nfStoreStoredKg", 0f);
            storedKg = Mathf.Clamp(storedKg, 0f, CapacityKg);
        }
    }

    /// <summary>同图设施查找（避免各组件重复遍历逻辑）。</summary>
    public static class MapCompCache
    {
        public static List<CompLaunchPad> PadsOnMap(Map? map)
        {
            var list = new List<CompLaunchPad>();
            if (map?.listerBuildings?.allBuildingsColonist == null) return list;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                if (b == null || b.Destroyed) continue;
                CompLaunchPad? pad = b.TryGetComp<CompLaunchPad>();
                if (pad != null) list.Add(pad);
            }
            list.Sort((a, b) => a.parent.thingIDNumber.CompareTo(b.parent.thingIDNumber));
            return list;
        }

        public static List<CompPropellantStore> StoresOnMap(Map? map)
        {
            var list = new List<CompPropellantStore>();
            if (map?.listerBuildings?.allBuildingsColonist == null) return list;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                if (b == null || b.Destroyed) continue;
                CompPropellantStore? store = b.TryGetComp<CompPropellantStore>();
                if (store != null) list.Add(store);
            }
            list.Sort((a, b) => a.parent.thingIDNumber.CompareTo(b.parent.thingIDNumber));
            return list;
        }

        public static List<CompLaunchConsole> ConsolesOnMap(Map? map)
        {
            var list = new List<CompLaunchConsole>();
            if (map?.listerBuildings?.allBuildingsColonist == null) return list;
            foreach (Building b in map.listerBuildings.allBuildingsColonist)
            {
                if (b == null || b.Destroyed) continue;
                CompLaunchConsole? console = b.TryGetComp<CompLaunchConsole>();
                if (console != null) list.Add(console);
            }
            list.Sort((a, b) => a.parent.thingIDNumber.CompareTo(b.parent.thingIDNumber));
            return list;
        }

        public static Thing? FindThingById(Map? map, int thingId)
        {
            if (map?.listerThings?.AllThings == null || thingId < 0) return null;
            if (map.mapPawns != null)
                foreach (Pawn pawn in map.mapPawns.AllPawnsSpawned)
                    if (pawn.thingIDNumber == thingId) return pawn;
            if (map.listerBuildings != null)
                foreach (Building building in map.listerBuildings.allBuildingsColonist)
                    if (building.thingIDNumber == thingId) return building;
            foreach (Thing t in map.listerThings.AllThings)
                if (t != null && t.thingIDNumber == thingId) return t;
            return null;
        }
    }
}
