using System.Collections.Generic;
using System.Linq;
using Verse;

namespace PioneerFramework.Landing
{
    public sealed class LandingCellTerrainSnapshot : IExposable
    {
        public IntVec3 Cell;
        public string FoundationDefName = "";
        public string TerrainDefName = "";
        public string RoofDefName = "";
        public void ExposeData()
        {
            Scribe_Values.Look(ref Cell, "cell");
            Scribe_Values.Look(ref FoundationDefName, "foundation");
            Scribe_Values.Look(ref TerrainDefName, "terrain");
            Scribe_Values.Look(ref RoofDefName, "roof");
        }
    }

    public sealed class LandingVesselRecord : IExposable
    {
        public string TaskId = "", OperationId = "", SourceKey = "";
        public IntVec3 Origin;
        /// <summary>P3a：落到地表后对应的 ShipRecord.CraftId；起飞前置按它找船。</summary>
        public int CraftId = -1;
        /// <summary>P3a：落位时从源口袋图 StructureMassKg 取的船体质量（kg）；地表图不追质量。</summary>
        public double HullMassKg;
        /// <summary>P3b-3b：落地前目标格的三层地形快照（foundation/terrain/roof），起飞恢复用。</summary>
        public List<LandingCellTerrainSnapshot> OriginalTerrain = new List<LandingCellTerrainSnapshot>();
        public List<int> EntityIds = new List<int>();
        public List<string> ThingIds = new List<string>();
        public LandingVirtualPropulsionData VirtualPropulsion = new LandingVirtualPropulsionData();
        public void ExposeData()
        {
            Scribe_Values.Look(ref TaskId, "task"); Scribe_Values.Look(ref OperationId, "operation"); Scribe_Values.Look(ref SourceKey, "source");
            Scribe_Values.Look(ref Origin, "origin"); Scribe_Values.Look(ref CraftId, "craftId", -1);
            Scribe_Values.Look(ref HullMassKg, "hullMassKg");
            Scribe_Collections.Look(ref OriginalTerrain, "originalTerrain", LookMode.Deep);
            Scribe_Collections.Look(ref EntityIds, "entities", LookMode.Value);
            Scribe_Collections.Look(ref ThingIds, "things", LookMode.Value); Scribe_Deep.Look(ref VirtualPropulsion, "virtualPropulsion");
        }
    }
    public sealed class LandingMapRecords : MapComponent
    {
        public List<LandingVesselRecord> Records = new List<LandingVesselRecord>();
        public LandingMapRecords(Map map) : base(map) { }
        public bool TryGet(string id, out LandingVesselRecord? record) { record = Records.FirstOrDefault(r => r.OperationId == id); return record != null; }
        public void Record(LandingVesselRecord record) { if (!TryGet(record.OperationId, out _)) Records.Add(record); }
        public override void ExposeData() { base.ExposeData(); Scribe_Collections.Look(ref Records, "pflLandedVessels", LookMode.Deep); }
    }
}
