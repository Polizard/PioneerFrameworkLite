using System;
using System.Collections.Generic;
using System.Numerics;
using PioneerFramework.GroundAssembly;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>一艘站/船/载荷的持久身份记录。CraftId 随船走；地图内紧凑索引由 MapComponent_CraftOwnership 派生。</summary>
    public sealed class CraftRecord : IExposable
    {
        public int craftId = -1;
        public int factionId = -1;
        public string name = "";
        public CraftKind kind = CraftKind.Ship;
        public CraftState state = CraftState.Designing;
        public int mapId = -1;

        /// <summary>对应太空实体/编组（离坞/地面发射后链接；仅地图阶段可 -1）。</summary>
        public int entityId = -1;
        public int groupId = -1;

        /// <summary>本船局部原点 (0,0) 在当前地图上的格坐标；地图平移/换图只改这里与 yawSteps，不改零件相对变换。</summary>
        public int originX;
        public int originZ;

        /// <summary>本船相对于地图格网的 90° 整数倍旋转（0..3）。</summary>
        public int yawSteps;

        public string designId = "";
        public int shipyardId = -1;
        public bool isBaseCraft;

        /// <summary>已实际安装的外部 Part（与设计草稿分离；施工完成才写入）。</summary>
        public List<PartPlacement> installedParts = new();

        public int dockedWithCraftId = -1;
        public DockMode dockMode = DockMode.Mechanical;

        /// <summary>本船船体局部包围（供对接/外部渲染兜底；带设计时以设计 hull.bounds 为准）。</summary>
        public Vector3 hullBounds = new(10f, 4f, 10f);

        /// <summary>本船自带/设施登记的对接接口（局部坐标）；带设计时还会合并设计接口/Part 接口。</summary>
        public List<CraftPartInterfaceDef> dockingInterfaces = new();

        // ── 阶段二：统一能力与并入/分离身份（2026-12-27）────────────────────
        /// <summary>显式能力集合；None = 旧存档，按船种/基准船回退（保留旧主图保护）。</summary>
        public CraftCapabilities capabilities = CraftCapabilities.None;

        /// <summary>能力标签（子模组可写，如 "Mobility, Construction"）；未知标签不授予能力。</summary>
        public List<string> capabilityTags = new();

        /// <summary>永久并入的目标船籍（&lt;0 = 未并入）；船籍保留供历史/追溯，但不再独立存在。</summary>
        public int mergedIntoCraftId = -1;

        /// <summary>由主动工程分离产生时的原船籍（&lt;0 = 非分离产物）。</summary>
        public int separatedFromCraftId = -1;

        /// <summary>
        /// 地面整机装配的真实设计快照（外部件几何/部件/油量口径的唯一来源）。
        /// 独立成品完工时写入；BindPayload 改写 kind/hullBounds 不得丢失这份真实设计。
        /// </summary>
        public RocketDesignSpec? assemblyDesign;

        public void ExposeData()
        {
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref factionId, "factionId", -1);
            Scribe_Values.Look(ref name, "name", "");
            Scribe_Values.Look(ref kind, "kind", CraftKind.Ship);
            Scribe_Values.Look(ref state, "state", CraftState.Designing);
            Scribe_Values.Look(ref mapId, "mapId", -1);
            Scribe_Values.Look(ref entityId, "entityId", -1);
            Scribe_Values.Look(ref groupId, "groupId", -1);
            Scribe_Values.Look(ref originX, "originX", 0);
            Scribe_Values.Look(ref originZ, "originZ", 0);
            Scribe_Values.Look(ref yawSteps, "yawSteps", 0);
            Scribe_Values.Look(ref designId, "designId", "");
            Scribe_Values.Look(ref shipyardId, "shipyardId", -1);
            Scribe_Values.Look(ref isBaseCraft, "isBaseCraft", false);
            Scribe_Collections.Look(ref installedParts, "installedParts", LookMode.Deep);
            if (installedParts == null) installedParts = new List<PartPlacement>();
            Scribe_Values.Look(ref dockedWithCraftId, "dockedWithCraftId", -1);
            Scribe_Values.Look(ref dockMode, "dockMode", DockMode.Mechanical);
            ShipScribe.Vec3("hullBounds", ref hullBounds);
            Scribe_Collections.Look(ref dockingInterfaces, "dockingInterfaces", LookMode.Deep);
            if (dockingInterfaces == null) dockingInterfaces = new List<CraftPartInterfaceDef>();
            Scribe_Values.Look(ref capabilities, "capabilities", CraftCapabilities.None);
            Scribe_Collections.Look(ref capabilityTags, "capabilityTags", LookMode.Value);
            if (capabilityTags == null) capabilityTags = new List<string>();
            Scribe_Values.Look(ref mergedIntoCraftId, "mergedIntoCraftId", -1);
            Scribe_Values.Look(ref separatedFromCraftId, "separatedFromCraftId", -1);
            Scribe_Deep.Look(ref assemblyDesign, "assemblyDesign");
        }

        public PartPlacement? FindInstalledPart(string instanceId)
        {
            for (int i = 0; i < installedParts.Count; i++)
                if (installedParts[i] != null && installedParts[i].instanceId == instanceId) return installedParts[i];
            return null;
        }

        public void InstallPart(PartPlacement placement)
        {
            if (placement == null || string.IsNullOrEmpty(placement.instanceId)) return;
            int index = installedParts.FindIndex(p => p != null && p.instanceId == placement.instanceId);
            if (index >= 0) installedParts[index] = placement.Clone();
            else installedParts.Add(placement.Clone());
        }

        public bool UninstallPart(string instanceId)
        {
            int index = installedParts.FindIndex(p => p != null && p.instanceId == instanceId);
            if (index < 0) return false;
            installedParts.RemoveAt(index);
            return true;
        }

        public CraftRecord Clone()
        {
            var copy = new CraftRecord
            {
                craftId = craftId, factionId = factionId, name = name, kind = kind, state = state,
                mapId = mapId, originX = originX, originZ = originZ, yawSteps = yawSteps,
                entityId = entityId, groupId = groupId,
                designId = designId, shipyardId = shipyardId, isBaseCraft = isBaseCraft,
                dockedWithCraftId = dockedWithCraftId, dockMode = dockMode,
                capabilities = capabilities, mergedIntoCraftId = mergedIntoCraftId,
                separatedFromCraftId = separatedFromCraftId
            };
            copy.assemblyDesign = assemblyDesign?.Clone();
            copy.hullBounds = hullBounds;
            foreach (CraftPartInterfaceDef iface in dockingInterfaces)
                if (iface != null) copy.dockingInterfaces.Add(iface);
            foreach (PartPlacement p in installedParts)
                if (p != null) copy.installedParts.Add(p.Clone());
            foreach (string tag in capabilityTags)
                if (!string.IsNullOrEmpty(tag)) copy.capabilityTags.Add(tag);
            return copy;
        }
    }

    /// <summary>地图格 ↔ 船体局部格/米的唯一换算口。与 MapCoordMapper 对齐：local 米 x/z 对应 map 格索引偏移。</summary>
    public static class CraftMapMath
    {
        public static (int x, int z) RotateCell(int x, int z, int yawSteps)
        {
            int steps = ((yawSteps % 4) + 4) % 4;
            return steps switch
            {
                1 => (z, -x),
                2 => (-x, -z),
                3 => (-z, x),
                _ => (x, z)
            };
        }

        public static (int x, int z) InverseRotateCell(int x, int z, int yawSteps)
        {
            int steps = ((yawSteps % 4) + 4) % 4;
            return steps switch
            {
                1 => (-z, x),
                2 => (-x, -z),
                3 => (z, -x),
                _ => (x, z)
            };
        }

        /// <summary>船体局部格（相对本船原点）→ 当前地图格。</summary>
        public static IntVec3 LocalCellToMap(CraftRecord record, int localX, int localZ)
        {
            var r = RotateCell(localX, localZ, record?.yawSteps ?? 0);
            return new IntVec3((record?.originX ?? 0) + r.x, 0, (record?.originZ ?? 0) + r.z);
        }

        /// <summary>当前地图格 → 船体局部格（相对本船原点）。</summary>
        public static (int x, int z) MapCellToLocal(CraftRecord record, IntVec3 cell)
        {
            int dx = cell.x - (record?.originX ?? 0);
            int dz = cell.z - (record?.originZ ?? 0);
            return InverseRotateCell(dx, dz, record?.yawSteps ?? 0);
        }

        /// <summary>局部米 → 地图场景坐标（Unity 米；1 格 = 1 米）。y 为高度。</summary>
        public static Vector3 LocalMetersToMapUnity(CraftRecord record, Vector3 localMeters, float elevation = 0f)
        {
            (int x, int z) = RotateCell((int)MathF.Round(localMeters.X), (int)MathF.Round(localMeters.Z), record?.yawSteps ?? 0);
            return new Vector3((record?.originX ?? 0) + x, elevation + localMeters.Y, (record?.originZ ?? 0) + z);
        }

        /// <summary>局部朝向 → 地图朝向（叠加船体 yaw）。</summary>
        public static Quaternion LocalRotationToMap(CraftRecord record, Quaternion localRotation)
        {
            int steps = record?.yawSteps ?? 0;
            if (steps == 0) return localRotation;
            Quaternion yaw = Quaternion.CreateFromAxisAngle(Vector3.UnitY, steps * MathF.PI * 0.5f);
            return ShipMath.SafeNormalize(yaw * localRotation);
        }
    }

    /// <summary>
    /// 全局船籍表（GameComponent）。稳定 CraftId、船名、种类、当前地图、设计/船坞关联、已装外部 Part。
    /// 格子事实源在每图 MapComponent_CraftOwnership；本组件只存身份与跨图归属。
    /// </summary>
    public sealed class CraftRegistry : GameComponent
    {
        private List<CraftRecord> crafts = new();
        private int nextCraftId = 1;

        public CraftRegistry(Game game) { }

        public static CraftRegistry? Instance => Current.Game?.GetComponent<CraftRegistry>();

        public static CraftRegistry Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("CraftRegistry requires Current.Game.");
            CraftRegistry? registry = game.GetComponent<CraftRegistry>();
            if (registry == null)
            {
                registry = new CraftRegistry(game);
                game.components.Add(registry);
            }
            return registry;
        }

        public IReadOnlyList<CraftRecord> Crafts => crafts;

        public CraftRecord? Get(int craftId)
        {
            for (int i = 0; i < crafts.Count; i++)
                if (crafts[i] != null && crafts[i].craftId == craftId) return crafts[i];
            return null;
        }

        public List<CraftRecord> GetOnMap(int mapId)
        {
            var result = new List<CraftRecord>();
            for (int i = 0; i < crafts.Count; i++)
                if (crafts[i] != null && crafts[i].mapId == mapId) result.Add(crafts[i]);
            return result;
        }

        public List<CraftRecord> GetOnMap(Map map)
            => map == null ? new List<CraftRecord>() : GetOnMap(map.uniqueID);

        public CraftRecord? GetBaseCraft(Map map)
        {
            if (map == null) return null;
            for (int i = 0; i < crafts.Count; i++)
                if (crafts[i] != null && crafts[i].mapId == map.uniqueID && crafts[i].isBaseCraft) return crafts[i];
            return null;
        }

        public CraftRecord? GetStationOnMap(Map map)
        {
            if (map == null) return null;
            for (int i = 0; i < crafts.Count; i++)
                if (crafts[i] != null && crafts[i].mapId == map.uniqueID && crafts[i].kind == CraftKind.Station) return crafts[i];
            return null;
        }

        /// <summary>按实际能力查找该图的主图保护航天器/空间站（阶段二；旧版站经回退仍可查到）。</summary>
        public CraftRecord? GetPrimaryMapKeeperOnMap(Map map)
        {
            if (map == null) return null;
            for (int i = 0; i < crafts.Count; i++)
            {
                CraftRecord? c = crafts[i];
                if (c != null && c.mapId == map.uniqueID && CraftCapabilityService.Has(c, CraftCapabilities.PrimaryMapKeeper))
                    return c;
            }
            return null;
        }

        public CraftRecord? GetShipAt(Map map, IntVec3 cell)
        {
            if (map == null) return null;
            int craftId = CraftOwnershipService.GetOwnerCraftId(map, cell);
            return craftId > 0 ? Get(craftId) : null;
        }

        /// <summary>创建一条船籍（未分配甲板）。不给 map 时可先创建设计船，后续再入图。</summary>
        public CraftRecord CreateCraft(Map? map, CraftKind kind, string name, int factionId = -1, bool isBaseCraft = false)
        {
            var record = new CraftRecord
            {
                craftId = nextCraftId++,
                factionId = factionId >= 0 ? factionId : (Faction.OfPlayer?.loadID ?? -1),
                name = string.IsNullOrEmpty(name) ? DefaultName(kind) : name,
                kind = kind,
                state = kind == CraftKind.Station ? CraftState.Ready : CraftState.Designing,
                mapId = map?.uniqueID ?? -1,
                originX = map?.Center.x ?? 0,
                originZ = map?.Center.z ?? 0,
                yawSteps = 0,
                isBaseCraft = isBaseCraft,
                // 新船籍写入当前规则下的显式能力；旧存档字段为 None 时走旧版回退。
                capabilities = CraftCapabilityRules.LegacyDefaults(kind, isBaseCraft)
            };
            crafts.Add(record);
            return record;
        }

        private static string DefaultName(CraftKind kind) => kind switch
        {
            CraftKind.Station => "空间站",
            CraftKind.LaunchVehicle => "运载器",
            CraftKind.Payload => "载荷",
            CraftKind.RocketStack => "整箭",
            _ => "飞船"
        };

        /// <summary>取或建地图的基准船籍（站图 = 空间站；独立航天器图 = 船）。不扫描格子。</summary>
        public CraftRecord EnsureBaseCraft(Map map)
        {
            if (map == null) throw new ArgumentNullException(nameof(map));
            CraftRecord? existing = GetBaseCraft(map);
            if (existing != null) return existing;
            CraftKind kind = map.Parent is SpacecraftMapParent ? CraftKind.Ship : CraftKind.Station;
            string name = kind == CraftKind.Station ? "空间站" : "航天器";
            CraftRecord? sameKind = kind == CraftKind.Station ? GetStationOnMap(map) : null;
            if (sameKind != null)
            {
                sameKind.isBaseCraft = true;
                return sameKind;
            }
            CraftRecord created = CreateCraft(map, kind, name, Faction.OfPlayer?.loadID ?? -1, isBaseCraft: true);
            created.state = CraftState.Ready;
            if (map != null)
            {
                created.originX = map.Center.x;
                created.originZ = map.Center.z;
                created.hullBounds = new Vector3(map.Size.x, 4f, map.Size.z);
            }
            return created;
        }

        /// <summary>把船绑定到船坞/设计；不改变已分配甲板。</summary>
        public bool BindToShipyard(int craftId, int shipyardId, string designId = "")
        {
            CraftRecord? record = Get(craftId);
            if (record == null) return false;
            if (shipyardId >= 0) record.shipyardId = shipyardId;
            if (!string.IsNullOrEmpty(designId)) record.designId = designId;
            return true;
        }

        public bool SetState(int craftId, CraftState state)
        {
            CraftRecord? record = Get(craftId);
            if (record == null) return false;
            record.state = state;
            return true;
        }

        /// <summary>移出船籍表（地图格由调用方另行清理；正常离坞/降落实走迁移，不删除身份）。</summary>
        public bool RemoveCraft(int craftId)
        {
            CraftRecord? record = Get(craftId);
            if (record == null) return false;
            Map? map = FindMap(record.mapId);
            if (map != null) CraftOwnershipService.RemoveCraftCells(map, craftId);
            crafts.Remove(record);
            return true;
        }

        public static Map? FindMap(int mapId)
        {
            if (mapId < 0 || Find.Maps == null) return null;
            for (int i = 0; i < Find.Maps.Count; i++)
                if (Find.Maps[i].uniqueID == mapId) return Find.Maps[i];
            return null;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref crafts, "crafts", LookMode.Deep);
            Scribe_Values.Look(ref nextCraftId, "nextCraftId", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                crafts ??= new List<CraftRecord>();
                crafts.RemoveAll(c => c == null);
                int max = 0;
                for (int i = 0; i < crafts.Count; i++)
                    if (crafts[i].craftId > max) max = crafts[i].craftId;
                nextCraftId = Math.Max(nextCraftId, max + 1);
            }
        }

        public override void StartedNewGame()
        {
            crafts.Clear();
            nextCraftId = 1;
        }

        public override void FinalizeInit()
        {
            CraftOwnershipService.ReconcileLoadedMaps();
        }
    }
}
