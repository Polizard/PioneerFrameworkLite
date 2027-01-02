using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 建站尺寸档位（数据，不是玩法规则）：交接稿 §5.4 裁定“创建时由玩家选择初始 Map 尺寸，提供合理默认值”。
    /// 默认档 60×60；其他档位只是 UI 预设，上限/成本/解锁尚未裁定，子模组可用 RegisterSizeOption 追加/覆盖。
    /// </summary>
    public sealed class StationSizeOption
    {
        public string id = "";
        public string label = "";
        public string description = "";
        public int width = 60;
        public int height = 60;
        public bool isDefault;
    }

    public sealed class StationCreationRequest
    {
        public string name = "空间站";
        public int width = 60;
        public int height = 60;
        public int factionId = -1;
        /// <summary>系统系位置（米）。未给（NaN）时拒绝创建：不凭空把站放到原点。</summary>
        public DVector3 position;
        public bool hasPosition;
        public bool spawnTestRadar = false;
        public bool linkEntity = true;
        public bool initializeOwnership = true;
        /// <summary>调用方选中的尺寸档位（仅作记录/UI 回显；实际尺寸以 width/height 为准）。</summary>
        public StationSizeOption? size;
    }

    public sealed class StationCreationResult
    {
        public bool success;
        public string message = "";
        public int craftId = -1;
        public int entityId = -1;
        public int groupId = -1;
        public int mapId = -1;
        public int width;
        public int height;
        public StationSizeOption? size;
    }

    /// <summary>
    /// 空间站创建服务（工作项 F 的 T12 部分）。
    /// 流程：建 group → 建站实体（SpaceMapGenerator.CreateStationEntity）→ 生成站口袋图（PF_SpacePocket）→
    /// 实体挂图（LinkEntityToMap）→ CraftRegistry 建 Station 记录（基准船籍、原点=map.Center、hullBounds=map 尺寸）→
    /// 初始化归属（既有甲板归站）。
    /// 不调用 SpaceGameComp.CreateStation（它固定 60×60 且会生成测试用传感器/雷达/干扰机建筑）；
    /// 复用同一组底层 API，所以站实体/编组/地图绑定与现有系统一致。
    /// 边界：首座空间站的制造/发射/启用流程未定；本服务是“已在轨/调试/子模组投放”时的创建入口。
    /// </summary>
    public static class StationCreationService
    {
        public const int MinMapSide = 20;
        public const int MaxMapSide = 250; // 技术边界（RimWorld 单图尺寸上限）；玩法上限/成本待定，不作规则。
        public const int DefaultSize = 60;

        private static readonly List<StationSizeOption> sizeOptions = new()
        {
            new StationSizeOption { id = "compact", label = "紧凑站（40×40）", width = 40, height = 40, description = "哨站/试验站；甲板与建筑空间较小。" },
            new StationSizeOption { id = "standard", label = "标准站（60×60）", width = 60, height = 60, isDefault = true, description = "默认尺寸，沿用现有站图规格。" },
            new StationSizeOption { id = "large", label = "大型站（80×80）", width = 80, height = 80, description = "大船坞/多设施；建站耗时与内存更高。" }
        };

        public static IReadOnlyList<StationSizeOption> SizeOptions => sizeOptions;

        public static StationSizeOption DefaultOption => sizeOptions.FirstOrDefault(o => o.isDefault) ?? sizeOptions[0];

        public static StationSizeOption? FindSize(string? id)
            => string.IsNullOrEmpty(id) ? null : sizeOptions.FirstOrDefault(o => o.id == id);

        /// <summary>子模组/测试可追加尺寸档位（同名 id 覆盖）。</summary>
        public static void RegisterSizeOption(StationSizeOption option)
        {
            if (option == null) return;
            if (string.IsNullOrEmpty(option.id)) option.id = "size-" + option.width + "x" + option.height;
            if (string.IsNullOrEmpty(option.label)) option.label = $"{option.width}×{option.height}";
            sizeOptions.RemoveAll(o => o.id == option.id);
            if (option.isDefault) foreach (StationSizeOption o in sizeOptions) o.isDefault = false;
            sizeOptions.Add(option);
        }

        public static void ResetSizeOptionsToDefault()
        {
            sizeOptions.Clear();
            sizeOptions.Add(new StationSizeOption { id = "compact", label = "紧凑站（40×40）", width = 40, height = 40, description = "哨站/试验站；甲板与建筑空间较小。" });
            sizeOptions.Add(new StationSizeOption { id = "standard", label = "标准站（60×60）", width = 60, height = 60, isDefault = true, description = "默认尺寸，沿用现有站图规格。" });
            sizeOptions.Add(new StationSizeOption { id = "large", label = "大型站（80×80）", width = 80, height = 80, description = "大船坞/多设施；建站耗时与内存更高。" });
        }

        /// <summary>尺寸合法性：只做技术夹取（20..250），不引入玩法上限/成本。</summary>
        public static bool NormalizeSize(int width, int height, out int clampedWidth, out int clampedHeight, out string note)
        {
            note = "";
            clampedWidth = Math.Clamp(width, MinMapSide, MaxMapSide);
            clampedHeight = Math.Clamp(height, MinMapSide, MaxMapSide);
            if (clampedWidth != width || clampedHeight != height)
                note = $"尺寸已夹取到技术范围 {MinMapSide}..{MaxMapSide}：请求 {width}×{height} → {clampedWidth}×{clampedHeight}（玩法上限/成本待定）。";
            return true;
        }

        /// <summary>按尺寸档位创建空间站。</summary>
        public static StationCreationResult CreateStation(string name, StationSizeOption option, DVector3 position, int factionId = -1)
        {
            if (option == null) return new StationCreationResult { success = false, message = "未选择空间站尺寸。" };
            return CreateStation(new StationCreationRequest
            {
                name = string.IsNullOrEmpty(name) ? "空间站" : name,
                width = option.width,
                height = option.height,
                position = position,
                hasPosition = true,
                factionId = factionId,
                size = option
            });
        }

        public static StationCreationResult CreateStation(string name, int width, int height, DVector3 position, int factionId = -1)
            => CreateStation(new StationCreationRequest
            {
                name = string.IsNullOrEmpty(name) ? "空间站" : name,
                width = width, height = height, position = position, hasPosition = true, factionId = factionId
            });

        public static StationCreationResult CreateStation(StationCreationRequest request)
        {
            var result = new StationCreationResult();
            if (request == null) { result.message = "缺少建站请求。"; return result; }
            if (Current.Game == null) { result.message = "不在游戏内，无法创建空间站。"; return result; }
            if (!request.hasPosition) { result.message = "缺少空间站位置（不凭空把站放在原点）。"; return result; }
            var sg = Current.Game.GetComponent<SpaceGameComp>();
            var registry = CraftRegistry.Instance;
            if (sg == null || registry == null) { result.message = "SpaceGameComp/CraftRegistry 不可用。"; return result; }

            NormalizeSize(request.width, request.height, out int width, out int height, out string sizeNote);
            result.width = width;
            result.height = height;

            int factionId = request.factionId >= 0 ? request.factionId : (Faction.OfPlayer?.loadID ?? 0);
            int groupId = sg.AllocGroupId();
            int entityId = sg.AllocEntityId();
            SpaceEntityGroup? group = null;
            SpaceEntity? entity = null;
            Map? map = null;
            CraftRecord? craft = null;
            try
            {
                group = new SpaceEntityGroup(groupId, factionId)
                {
                    IsMovable = true,
                    IsCollidable = true,
                    CelestialBodyId = 1 // 地球参考系网格；与 SpaceGameComp.CreateStation 一致
                };
                group.CurrentOrbit = new OrbitState
                {
                    positionSystem = (SystemVec3)request.position,
                    velocitySystem = SystemVec3.zero,
                    rotation = DQuaternion.identity
                };
                sg.RegisterGroup(group, GroupBirthKind.Instantiated);
                if (!ReferenceEquals(sg.GetGroupById(groupId), group)) throw new InvalidOperationException("编组注册失败。");

                entity = SpaceMapGenerator.CreateStationEntity(entityId, factionId, request.position, width, height);
                entity.GroupId = groupId;
                entity.SetPositionVelocity(DVector3.zero, DVector3.zero);
                entity.SetRotation(DQuaternion.identity);

                map = SpaceMapGenerator.GeneratePocketMap(width, height, "Station_" + entityId);
                if (map == null) throw new InvalidOperationException("空间站口袋地图生成失败（生成器/锚点地图问题）。");
                result.mapId = map.uniqueID;

                sg.RegisterEntity(entity);
                if (!ReferenceEquals(sg.GetEntityById(entityId), entity)) throw new InvalidOperationException("实体注册失败。");
                group.AddEntity(entityId);

                if (request.linkEntity) SpaceMapGenerator.LinkEntityToMap(entity, map);

                craft = registry.CreateCraft(map, CraftKind.Station, string.IsNullOrEmpty(request.name) ? "空间站" : request.name,
                    factionId, isBaseCraft: true);
                craft.state = CraftState.Ready;
                craft.originX = map.Center.x;
                craft.originZ = map.Center.z;
                craft.yawSteps = 0;
                craft.hullBounds = new Vector3(map.Size.x, 4f, map.Size.z);
                craft.entityId = entityId;
                craft.groupId = groupId;

                if (request.initializeOwnership)
                {
                    MapComponent_CraftOwnership? comp = CraftOwnershipService.GetOrAdd(map);
                    if (comp == null) throw new InvalidOperationException("空间站地图不是受管太空地图，无法初始化归属。");
                    comp.EnsureInitialized();
                    // 读档扫描会按甲板规则归站；这里显式再触达一次，保证基准船籍就是刚建的 Station。
                    var baseCraft = registry.GetBaseCraft(map);
                    if (baseCraft == null || baseCraft.craftId != craft.craftId)
                    {
                        craft.isBaseCraft = true;
                        if (baseCraft != null) baseCraft.isBaseCraft = false;
                    }
                }

                result.success = true;
                result.craftId = craft.craftId;
                result.entityId = entityId;
                result.groupId = groupId;
                result.message = $"已创建空间站 {craft.name}（{width}×{height}，地图 {map.uniqueID}，实体 {entityId}，船籍 #{craft.craftId}）。" +
                                 (string.IsNullOrEmpty(sizeNote) ? "" : " " + sizeNote);
                return result;
            }
            catch (Exception e)
            {
                // 失败清理：不留半成品记录/地图/实体。
                try { if (craft != null) registry.RemoveCraft(craft.craftId); } catch { }
                if (map != null) { try { CraftMapMigration.DestroyTrackedMap(map); } catch { } }
                try { if (entity != null && ReferenceEquals(sg.GetEntityById(entity.EntityId), entity)) sg.UnregisterEntity(entity); } catch { }
                try { if (group != null && ReferenceEquals(sg.GetGroupById(group.GroupId), group)) sg.UnregisterGroup(group); } catch { }
                result.success = false;
                result.message = "创建空间站失败：" + e.Message;
                return result;
            }
        }
    }
}
