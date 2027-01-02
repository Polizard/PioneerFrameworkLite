using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>部署创建的预制模块载荷记录（无 Map 载荷身份；随存档持久化布局快照与模块信息）。</summary>
    public sealed class CraftModulePayload : IExposable
    {
        public int craftId = -1;
        public string moduleDefName = "";
        public CraftModuleCategory category = CraftModuleCategory.Core;
        public string moduleInstanceId = "";
        public string layoutJson = "";
        public float crewCapacity;
        public float fuelCapacityKg;
        public string propellantDefName = "";
        public bool deployed;
        public int deployedMapId = -1;
        public int hostCraftId = -1;
        public int deployedTick = -1;
        public List<string> notes = new();
        /// <summary>绑定/部署时的模块布局版本（0 = 旧存档/未声明）。</summary>
        public int layoutVersion;
        /// <summary>已部署站图的结构挂图件失效、尚未换挂/修复（保图策略登记；不删除原图）。</summary>
        public bool mapPartFailurePending;
        public int failedMapPartId = -1;

        private CraftLayoutSnapshot? layoutCache;

        /// <summary>布局快照（反序列化缓存；只含甲板/屋顶/建筑/Part，不含乘员/库存/实际燃料/损伤/施工进度）。</summary>
        public CraftLayoutSnapshot Layout
        {
            get
            {
                if (layoutCache == null) layoutCache = ModuleDeploymentCodec.ParseLayout(layoutJson);
                return layoutCache;
            }
        }

        public void SetLayout(CraftLayoutSnapshot? layout)
        {
            layoutCache = ModuleDeploymentCodec.CloneLayout(layout);
            layoutJson = ModuleDeploymentCodec.SerializeLayout(layoutCache);
        }

        public CraftModulePayload CloneShallow() => new()
        {
            craftId = craftId, moduleDefName = moduleDefName, category = category, moduleInstanceId = moduleInstanceId,
            layoutJson = layoutJson, crewCapacity = crewCapacity, fuelCapacityKg = fuelCapacityKg,
            propellantDefName = propellantDefName, deployed = deployed, deployedMapId = deployedMapId,
            layoutVersion = layoutVersion, hostCraftId = hostCraftId, deployedTick = deployedTick, notes = new List<string>(notes)
        };

        public void ExposeData()
        {
            if (Scribe.mode == LoadSaveMode.Saving && layoutCache != null)
                layoutJson = ModuleDeploymentCodec.SerializeLayout(layoutCache);
            Scribe_Values.Look(ref craftId, "craftId", -1);
            Scribe_Values.Look(ref moduleDefName, "moduleDefName", "");
            Scribe_Values.Look(ref category, "category", CraftModuleCategory.Core);
            Scribe_Values.Look(ref moduleInstanceId, "moduleInstanceId", "");
            Scribe_Values.Look(ref layoutJson, "layoutJson", "");
            Scribe_Values.Look(ref crewCapacity, "crewCapacity", 0f);
            Scribe_Values.Look(ref fuelCapacityKg, "fuelCapacityKg", 0f);
            Scribe_Values.Look(ref propellantDefName, "propellantDefName", "");
            Scribe_Values.Look(ref layoutVersion, "layoutVersion", 0);
            Scribe_Values.Look(ref mapPartFailurePending, "mapPartFailurePending", false);
            Scribe_Values.Look(ref failedMapPartId, "failedMapPartId", -1);
            Scribe_Values.Look(ref deployed, "deployed", false);
            Scribe_Values.Look(ref deployedMapId, "deployedMapId", -1);
            Scribe_Values.Look(ref hostCraftId, "hostCraftId", -1);
            Scribe_Values.Look(ref deployedTick, "deployedTick", -1);
            Scribe_Collections.Look(ref notes, "notes", LookMode.Value);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                notes ??= new List<string>();
                moduleDefName ??= "";
                moduleInstanceId ??= "";
                layoutJson ??= "";
                propellantDefName ??= "";
                layoutCache = null;
            }
        }
    }

    /// <summary>创建/绑定无 Map 模块载荷的请求（布局可来自模块 Def，也可由设计图/蓝图快照传入）。</summary>
    public sealed class CraftModulePayloadRequest
    {
        public string moduleDefName = "";
        public string name = "";
        public int factionId = -1;
        public string designId = "";
        public CraftModuleCategory? category;
        /// <summary>可选布局覆盖（调用方传入的布局快照会被深拷贝，后续改动不影响载荷记录）。</summary>
        public CraftLayoutSnapshot? layout;
        public float? crewCapacity;
        public float? fuelCapacityKg;
        public string propellantDefName = "";
        /// <summary>可选：预绑定扩建宿主（也可在 DeployExpansion 时再指定）。</summary>
        public int hostCraftId = -1;
        /// <summary>模块布局快照版本（制造/绑定/部署对账用；0 = 旧存档/未声明）。</summary>
        public int layoutVersion;
        /// <summary>true = 保留既有 craft.hullBounds（独立成品完工时已有真实外包尺寸）；false = 按布局尺寸写。</summary>
        public bool preserveCraftBounds;
    }

    /// <summary>创建/绑定载荷的结果。</summary>
    public sealed class CraftPayloadResult
    {
        public bool success;
        public string code = "";
        public string message = "";
        public int craftId = -1;
        public string moduleDefName = "";
        public CraftModuleCategory category;
        public bool boundExisting;
        public bool deployed;
        public int mapId = -1;
        public float crewCapacity;
        public float fuelCapacityKg;
        public List<string> reasons = new();
        public List<string> notes = new();

        public static CraftPayloadResult Fail(string code, string message)
            => new() { success = false, code = string.IsNullOrEmpty(code) ? ModuleDeploymentCodes.Failed : code, message = message ?? "", reasons = { message ?? "" } };
    }

    /// <summary>一次模块部署请求（DeployCore/DeployExpansion 共用；可覆盖布局快照与核心地图尺寸）。</summary>
    public sealed class ModuleDeploymentRequest
    {
        public int craftId = -1;
        /// <summary>期望类别；null = 由载荷记录/模块 Def 推断。与载荷/Def 类别不一致时拒绝。</summary>
        public CraftModuleCategory? category;
        public int hostCraftId = -1;
        /// <summary>可选：覆盖/补充模块 Def（未绑定载荷时可用它隐式创建载荷记录）。</summary>
        public string moduleDefName = "";
        /// <summary>可选：本次部署使用的布局快照（不传则用载荷记录/模块 Def 的布局）。</summary>
        public CraftLayoutSnapshot? layout;
        /// <summary>核心地图尺寸（0 = 自动 = 布局 + 两侧 margin，夹取到技术范围）。</summary>
        public int mapWidth;
        public int mapHeight;
        public int margin = ModuleDeploymentRules.DefaultMargin;
        public int expansionMargin = ModuleDeploymentRules.DefaultExpansionMargin;
        /// <summary>是否尝试把已有太空实体绑定到新地图（实体缺失只记说明，不使部署失败）。</summary>
        public bool bindEntity = true;
        public float? crewCapacity;
        public float? fuelCapacityKg;
    }

    /// <summary>
    /// 预制模块部署运行时服务（阶段二 §1 / S01）。
    /// · 部署前：CreatePayload/BindPayload 只建无 Map 载荷（kind=Payload、mapId=-1、无居住图），能力/模块记录保存在本组件；
    /// · 部署：由实际布局生成独立地图（CreateIndependentMap）或在宿主图上在轨组装，布置真实甲板/屋顶/建筑/Part，
    ///   保持同一 craftId、更新 mapId/origin/归属；核心地图保护来自显式 PrimaryMapKeeper|DockHost，
    ///   居住/船坞/扩展等能力由实际建筑/设备（CompCraftCapabilitySource）与已装 Part 提供，不写死在船籍；
    /// · 失败回滚：新地图销毁、扩建改动逐格还原、船籍字段/载荷记录恢复，不留半成品。
    /// 边界：真实地图生成/建筑落位/Thing 生成需游戏内人工验收；托管测试覆盖纯规则与无图载荷/状态部分。
    /// 与制造/转运的关系：普通制造/转运只需持有同一 CraftRecord（无 Map 载荷）；完成后由本服务绑定模块或直接部署。
    /// </summary>
    public sealed class CraftDeploymentService : GameComponent
    {
        private List<CraftModulePayload> payloads = new();
        private int nextPayloadId = 1;

        public CraftDeploymentService(Game game) { }

        public static CraftDeploymentService? Instance => Current.Game?.GetComponent<CraftDeploymentService>();

        public static CraftDeploymentService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("CraftDeploymentService requires Current.Game.");
            CraftDeploymentService? service = game.GetComponent<CraftDeploymentService>();
            if (service == null)
            {
                service = new CraftDeploymentService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<CraftModulePayload> Payloads => payloads;

        public CraftModulePayload? FindPayload(int craftId)
        {
            for (int i = 0; i < payloads.Count; i++)
            {
                CraftModulePayload p = payloads[i];
                if (p != null && p.craftId == craftId) return p;
            }
            return null;
        }

        /// <summary>某宿主上已部署的扩建载荷（按 craftId 升序）。</summary>

        /// <summary>
        /// T3 保图：把被策略保留的已部署站图重绑到替换结构件（replacementPartId &lt; 0 时自动挑：优先同型，其次任一完好未挂图件），
        /// 清掉失效件的图引用并交给 <see cref="SpaceMapGenerator.LinkEntityToMap"/> 重算结构质量。
        /// 地图当前未加载/已封存时明确失败，要求先取出地图；不伪造绑定。
        /// </summary>
        public bool TryRebindRetainedMap(int craftId, int replacementPartId, out string message)
        {
            message = "";
            CraftModulePayload? payload = FindPayload(craftId);
            if (payload == null || !payload.deployed || payload.deployedMapId < 0)
            {
                message = $"船籍 #{craftId} 没有已部署的站图记录。";
                return false;
            }
            if (!payload.mapPartFailurePending)
            {
                message = $"船籍 #{craftId} 的站图没有待修复的挂图结构件。";
                return false;
            }
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            if (craft == null || craft.entityId < 0)
            {
                message = $"找不到核心舱船籍 #{craftId} 或其真实实体；不能重绑。";
                return false;
            }
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            SpaceEntity? entity = sg?.GetEntityById(craft.entityId);
            if (entity == null)
            {
                message = $"船籍 #{craftId} 的真实实体 E{craft.entityId} 不存在；不能重绑。";
                return false;
            }
            if (entity.GroupId != craft.groupId)
            {
                message = $"实体 E{entity.EntityId} 与船籍 #{craftId} 的编队不一致；不能重绑。";
                return false;
            }
            Map? map = CraftRegistry.FindMap(payload.deployedMapId);
            if (map == null)
            {
                message = $"站图 #{payload.deployedMapId} 当前未加载（可能已封存）；请先取出地图再重绑。";
                return false;
            }
            SpacePart? failed = payload.failedMapPartId >= 0 ? entity.GetPartById(payload.failedMapPartId) : null;
            if (replacementPartId < 0)
            {
                SpacePart? candidate = null;
                foreach (SpacePart p in entity.Parts)
                {
                    if (p == null || p.isDestroyed || p.linkedMapId >= 0) continue;
                    if (failed != null && string.Equals(p.defName, failed.defName, StringComparison.Ordinal)) { candidate = p; break; }
                    if (candidate == null) candidate = p;
                }
                if (candidate == null)
                {
                    message = "船上没有完好且未挂图的替代结构件；请先装一个可挂图的结构件。";
                    return false;
                }
                replacementPartId = candidate.partId;
            }
            SpacePart? replacement = entity.GetPartById(replacementPartId);
            if (replacement == null || replacement.isDestroyed)
            {
                message = $"替换结构件 P{replacementPartId} 不存在或已损毁。";
                return false;
            }
            if (failed != null && replacement.partId == failed.partId)
            {
                message = "替换结构件不能是失效件本身。";
                return false;
            }
            if (replacement.linkedMapId >= 0 && replacement.linkedMapId != payload.deployedMapId)
            {
                message = $"替换结构件 P{replacement.partId} 已挂到其他地图 #{replacement.linkedMapId}。";
                return false;
            }
            if (failed != null) failed.linkedMapId = -1;
            SpaceMapGenerator.LinkEntityToMap(entity, map, replacement.partId);
            payload.mapPartFailurePending = false;
            payload.failedMapPartId = -1;
            payload.notes.Add($"站图 #{payload.deployedMapId} 已重绑到结构件 P{replacement.partId} 并重算结构质量。");
            message = $"站图 #{payload.deployedMapId} 已重绑到结构件 P{replacement.partId}，结构质量已重算。";
            return true;
        }

        /// <summary>T3 保图：站图待修复时自动挑一个可用的替换结构件并重绑（无合适件时明确失败）。</summary>
        public bool TryRebindRetainedMap(int craftId, out string message) => TryRebindRetainedMap(craftId, -1, out message);

        public List<CraftModulePayload> DeployedExpansionsOnHost(int hostCraftId)
        {
            var list = new List<CraftModulePayload>();
            if (hostCraftId <= 0) return list;
            for (int i = 0; i < payloads.Count; i++)
            {
                CraftModulePayload p = payloads[i];
                if (p != null && p.deployed && p.category == CraftModuleCategory.Expansion && p.hostCraftId == hostCraftId) list.Add(p);
            }
            list.Sort((a, b) => a.craftId.CompareTo(b.craftId));
            return list;
        }

        /// <summary>UI 选择目标用：列出未部署载荷（可按类别过滤；按 craftId 升序）。</summary>
        public List<CraftModulePayload> GetUndeployedPayloads(CraftModuleCategory? category = null)
        {
            var list = new List<CraftModulePayload>();
            for (int i = 0; i < payloads.Count; i++)
            {
                CraftModulePayload p = payloads[i];
                if (p == null || p.deployed) continue;
                if (category.HasValue && p.category != category.Value) continue;
                list.Add(p);
            }
            list.Sort((a, b) => a.craftId.CompareTo(b.craftId));
            return list;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref payloads, "craftModulePayloads", LookMode.Deep);
            Scribe_Values.Look(ref nextPayloadId, "craftModuleNextPayloadId", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                payloads ??= new List<CraftModulePayload>();
                payloads.RemoveAll(p => p == null);
                int max = 0;
                for (int i = 0; i < payloads.Count; i++)
                {
                    string id = payloads[i].moduleInstanceId ?? "";
                    if (id.StartsWith("mod-", StringComparison.Ordinal) && int.TryParse(id.AsSpan(4), out int n) && n > max) max = n;
                }
                nextPayloadId = Math.Max(nextPayloadId, max + 1);
            }
        }

        public override void StartedNewGame()
        {
            payloads.Clear();
            nextPayloadId = 1;
        }

        // ── 无图载荷：创建 / 绑定 ──────────────────────────────────────────

        /// <summary>创建一条 kind=Payload 的无 Map 载荷 CraftRecord，并写入模块载荷记录（不生成地图）。</summary>
        public CraftPayloadResult CreatePayload(CraftModulePayloadRequest request)
            => BuildPayload(null, request);

        /// <summary>把已有无 Map CraftRecord（例如普通制造/转运完成的成品）绑定为模块载荷（不生成地图）。</summary>
        public CraftPayloadResult BindPayload(int craftId, CraftModulePayloadRequest request)
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            CraftRecord? craft = registry?.Get(craftId);
            if (Current.Game == null || registry == null) return CraftPayloadResult.Fail(ModuleDeploymentCodes.WorldUnavailable, "不在游戏内或缺少船籍表。");
            if (craft == null) return CraftPayloadResult.Fail(ModuleDeploymentCodes.CraftMissing, $"找不到待绑定载荷的航天器 #{craftId}。");
            return BuildPayload(craft, request ?? new CraftModulePayloadRequest());
        }

        private CraftPayloadResult BuildPayload(CraftRecord? existingCraft, CraftModulePayloadRequest request)
        {
            var result = new CraftPayloadResult();
            if (request == null) return CraftPayloadResult.Fail(ModuleDeploymentCodes.InvalidRequest, "缺少载荷请求。");
            if (Current.Game == null) return CraftPayloadResult.Fail(ModuleDeploymentCodes.WorldUnavailable, "不在游戏内，无法创建/绑定模块载荷。");
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return CraftPayloadResult.Fail(ModuleDeploymentCodes.WorldUnavailable, "缺少船籍表。");

            CraftModuleSpec? spec = null;
            string defName = (request.moduleDefName ?? "").Trim();
            if (!string.IsNullOrEmpty(defName))
            {
                CraftModuleDef? def = DefDatabase<CraftModuleDef>.GetNamedSilentFail(defName);
                if (def == null) return CraftPayloadResult.Fail(ModuleDeploymentCodes.ModuleDefMissing, $"找不到模块 Def `{defName}`。");
                spec = def.ToSpec();
            }

            CraftLayoutSnapshot? layoutSource = request.layout ?? spec?.layout;
            CraftLayoutSnapshot? layout = layoutSource != null ? ModuleDeploymentCodec.CloneLayout(layoutSource) : null;
            CraftModuleCategory category = request.category ?? spec?.category ?? CraftModuleCategory.Core;
            if (spec != null && spec.category != category)
                return CraftPayloadResult.Fail(ModuleDeploymentCodes.CategoryMismatch, $"模块 `{spec.defName}` 类别为 {spec.category}，与请求类别 {category} 不一致。");
            ModuleDeploymentDecision layoutDecision = ModuleDeploymentRules.ValidateLayout(layout);
            if (!layoutDecision.allowed) return CraftPayloadResult.Fail(ModuleDeploymentCodes.LayoutInvalid, layoutDecision.message);

            string name = !string.IsNullOrWhiteSpace(request.name) ? request.name.Trim() : (spec != null && !string.IsNullOrWhiteSpace(spec.label) ? spec.label : "预制模块载荷");
            float crew = Math.Max(0f, request.crewCapacity ?? spec?.crewCapacity ?? 0f);
            float fuel = Math.Max(0f, request.fuelCapacityKg ?? spec?.fuelCapacityKg ?? 0f);
            string propellant = !string.IsNullOrWhiteSpace(request.propellantDefName) ? request.propellantDefName.Trim() : (spec?.propellantDefName ?? "");

            CraftRecord? craft = existingCraft;
            bool created = false;
            try
            {
                if (craft == null)
                {
                    craft = registry.CreateCraft(null, CraftKind.Payload, name, request.factionId);
                    created = true;
                }
                else
                {
                    if (craft.mapId >= 0)
                        return CraftPayloadResult.Fail(ModuleDeploymentCodes.CraftHasMap, $"航天器 #{craft.craftId} 已有地图，不能绑定为未部署模块载荷（部署前必须无 Map）。");
                    if (craft.state == CraftState.Destroyed || craft.state == CraftState.Merged)
                        return CraftPayloadResult.Fail(ModuleDeploymentCodes.CraftNotOperational, $"航天器 #{craft.craftId} 当前不可绑定（已销毁/已并入）。");
                    CraftModulePayload? old = FindPayload(craft.craftId);
                    if (old != null && old.deployed)
                        return CraftPayloadResult.Fail(ModuleDeploymentCodes.AlreadyDeployed, $"航天器 #{craft.craftId} 的模块载荷已经部署过，不能重新绑定为未部署载荷。");
                }

                // 载荷是无 Map 身份：不创建地图、不预生成居住图；能力仍由能力服务按真实设备/Part/记录判定。
                CraftModulePayload payload = FindPayload(craft.craftId) ?? new CraftModulePayload { craftId = craft.craftId };
                payload.moduleDefName = defName;
                payload.category = category;
                if (string.IsNullOrEmpty(payload.moduleInstanceId)) payload.moduleInstanceId = "mod-" + nextPayloadId++;
                payload.crewCapacity = crew;
                payload.fuelCapacityKg = fuel;
                payload.propellantDefName = propellant;
                payload.layoutVersion = Math.Max(0, request.layoutVersion);
                payload.hostCraftId = request.hostCraftId >= 0 ? request.hostCraftId : payload.hostCraftId;
                payload.SetLayout(layout);
                payload.notes.Clear();
                if (spec != null) payload.notes.AddRange(spec.notes);
                if (FindPayload(craft.craftId) == null) payloads.Add(payload);

                craft.kind = CraftKind.Payload;
                craft.state = CraftState.Ready;
                craft.mapId = -1;
                craft.isBaseCraft = false;
                if (!request.preserveCraftBounds || craft.hullBounds.LengthSquared() < 1e-8f)
                    craft.hullBounds = new Vector3(Math.Max(1f, layout!.EffectiveWidth), 4f, Math.Max(1f, layout.EffectiveHeight));
                if (!string.IsNullOrWhiteSpace(request.designId)) craft.designId = request.designId;
                if (craft.name != name && (!created && string.IsNullOrWhiteSpace(craft.name))) craft.name = name;
                if (created && !string.IsNullOrWhiteSpace(name)) craft.name = name;

                result.success = true;
                result.code = ModuleDeploymentCodes.Ok;
                result.craftId = craft.craftId;
                result.moduleDefName = defName;
                result.category = category;
                result.boundExisting = !created;
                result.deployed = false;
                result.mapId = -1;
                result.crewCapacity = crew;
                result.fuelCapacityKg = fuel;
                result.message = created
                    ? $"已创建无 Map 模块载荷「{name}」#{craft.craftId}（{category}，{layout.EffectiveWidth}×{layout.EffectiveHeight}，未生成地图）。"
                    : $"已把航天器 #{craft.craftId}「{craft.name}」绑定为模块载荷（{category}，未生成地图）。";
                if (spec == null && string.IsNullOrEmpty(defName)) result.notes.Add("未指定模块 Def：仅按布局快照与请求字段创建载荷。");
                return result;
            }
            catch (Exception e)
            {
                if (created && craft != null)
                {
                    try { payloads.RemoveAll(p => p.craftId == craft.craftId); } catch { }
                    try { registry.RemoveCraft(craft.craftId); } catch { }
                }
                return CraftPayloadResult.Fail(ModuleDeploymentCodes.Failed, "创建/绑定模块载荷失败，已回滚：" + e.Message);
            }
        }

        // ── 部署入口 ────────────────────────────────────────────────────────

        /// <summary>部署核心舱：新建独立地图并布置真实布局（保持同一 craftId；更新 mapId/origin）。</summary>
        public ModuleDeploymentResult DeployCore(int craftId, ModuleDeploymentRequest? request = null)
        {
            ModuleDeploymentRequest req = request ?? new ModuleDeploymentRequest();
            req.craftId = craftId;
            req.category = CraftModuleCategory.Core;
            req.hostCraftId = -1;
            return DeployModule(req);
        }

        /// <summary>在宿主图上在轨部署扩建舱段（保持同一 craftId；成为宿主图上的独立舱段，可再走并入/对接流程）。</summary>
        public ModuleDeploymentResult DeployExpansion(int craftId, int hostCraftId, ModuleDeploymentRequest? request = null)
        {
            ModuleDeploymentRequest req = request ?? new ModuleDeploymentRequest();
            req.craftId = craftId;
            req.category = CraftModuleCategory.Expansion;
            req.hostCraftId = hostCraftId;
            return DeployModule(req);
        }

        /// <summary>通用部署入口（类别由请求/载荷/Def 决定；核心与扩建共用同一套回滚与规则链）。</summary>
        public ModuleDeploymentResult DeployModule(ModuleDeploymentRequest request)
        {
            if (request == null) return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.InvalidRequest, "缺少模块部署请求。");
            if (Current.Game == null) return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.WorldUnavailable, "不在游戏内，无法部署预制模块。");
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.WorldUnavailable, "缺少船籍表。");
            CraftRecord? craft = registry.Get(request.craftId);
            if (craft == null) return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.CraftMissing, $"找不到待部署的航天器 #{request.craftId}。");

            var result = new ModuleDeploymentResult { craftId = craft.craftId };
            CraftModulePayload? existingPayload = FindPayload(craft.craftId);

            // 1) 解析模块 Def（请求显式给出时必须存在；载荷记录里的 Def 缺失时允许按快照继续）。
            string defName = !string.IsNullOrWhiteSpace(request.moduleDefName)
                ? request.moduleDefName.Trim()
                : (existingPayload?.moduleDefName ?? "");
            CraftModuleSpec? spec = null;
            if (!string.IsNullOrEmpty(defName))
            {
                CraftModuleDef? def = DefDatabase<CraftModuleDef>.GetNamedSilentFail(defName);
                if (def != null) spec = def.ToSpec();
                else if (!string.IsNullOrWhiteSpace(request.moduleDefName))
                    return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.ModuleDefMissing, $"找不到模块 Def `{defName}`。");
                else result.notes.Add($"模块 Def `{defName}` 已缺失：按载荷保存的布局快照继续部署（模块 Def 声明的默认条件无法评估）。");
            }

            // 2) 有效布局/类别。
            CraftLayoutSnapshot? layoutSource = request.layout ?? existingPayload?.Layout ?? spec?.layout;
            CraftLayoutSnapshot? layout = layoutSource != null ? ModuleDeploymentCodec.CloneLayout(layoutSource) : null;
            CraftModuleCategory category = request.category ?? existingPayload?.category ?? spec?.category ?? CraftModuleCategory.Core;
            result.category = category;
            result.moduleDefName = defName;
            if (existingPayload != null && existingPayload.category != category)
                return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.CategoryMismatch,
                    $"载荷 #{craft.craftId} 的模块类别是 {existingPayload.category}，与本次按 {category} 部署不一致（核心/扩建不能混用）。");
            if (spec != null && spec.category != category)
                return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.CategoryMismatch, $"模块 `{spec.defName}` 类别为 {spec.category}，与本次按 {category} 部署不一致。");

            // 3) 宿主（扩建）：解析并扫描实际设施/能力，交给纯规则评估。
            CraftRecord? host = null;
            Map? hostMap = null;
            int hostId = category == CraftModuleCategory.Expansion
                ? (request.hostCraftId >= 0 ? request.hostCraftId : (existingPayload?.hostCraftId ?? -1))
                : -1;
            if (category == CraftModuleCategory.Expansion)
            {
                host = registry.Get(hostId);
                if (host != null && host.mapId >= 0) hostMap = CraftRegistry.FindMap(host.mapId);
            }

            int occupantCount = 0;
            try { occupantCount = CraftCrewContainmentService.Instance?.CountHeldObjects(craft.craftId) ?? 0; } catch { occupantCount = 0; }

            var context = new ModuleDeploymentContext
            {
                category = category,
                moduleDefName = defName,
                spec = spec,
                layout = layout,
                craftId = craft.craftId,
                craftExists = true,
                craftOperational = IsDeployableState(craft.state),
                craftHasMap = craft.mapId >= 0,
                craftState = craft.state,
                craftCapabilities = CraftCapabilityService.Get(craft),
                craftPayloadBound = existingPayload != null,
                craftAlreadyDeployed = existingPayload?.deployed ?? false,
                craftFactionId = craft.factionId,
                playerFactionId = Find.World != null ? (Faction.OfPlayer?.loadID ?? -1) : -1,
                payloadCrewCapacity = existingPayload?.crewCapacity ?? spec?.crewCapacity ?? request.crewCapacity ?? 0f,
                payloadOccupantCount = occupantCount,
                hostCraftId = hostId
            };
            if (category == CraftModuleCategory.Expansion)
            {
                context.hostExists = host != null;
                if (host != null)
                {
                    context.hostOperational = IsDeployableState(host.state);
                    context.hostHasMap = hostMap != null;
                    context.hostMapId = host.mapId;
                    context.hostCapabilities = CraftCapabilityService.Get(host);
                    context.hostHasDeployedCore = IsDeployedCoreHost(host) || CraftCapabilityService.Has(host, CraftCapabilities.IndependentMapHabitat);
                    if (hostMap != null)
                    {
                        context.hostMapWidth = hostMap.Size.x;
                        context.hostMapHeight = hostMap.Size.z;
                        context.hostFacilityDefNames = ScanFacilityDefNames(host, hostMap);
                    }
                }
            }

            ModuleDeploymentDecision decision = ModuleDeploymentRules.Evaluate(context, spec);
            if (!decision.allowed) return ModuleDeploymentResult.Fail(decision);

            // 4) 计算地图尺寸与布局原点（纯规则）。
            int mapWidth, mapHeight, originX, originZ;
            if (category == CraftModuleCategory.Core)
            {
                if (!ModuleDeploymentRules.TryComputeCoreMapSize(layout!.EffectiveWidth, layout.EffectiveHeight,
                        request.mapWidth, request.mapHeight, request.margin, out mapWidth, out mapHeight, out string sizeMessage))
                    return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.MapSizeInvalid, sizeMessage);
                if (!string.IsNullOrEmpty(sizeMessage)) result.notes.Add(sizeMessage);
                (int ox, int oz) = ModuleDeploymentRules.CenterOrigin(layout.EffectiveWidth, layout.EffectiveHeight, mapWidth, mapHeight);
                originX = ox;
                originZ = oz;
            }
            else
            {
                if (host == null || hostMap == null)
                    return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.ConditionNotMet, $"宿主航天器 #{hostId} 不存在或没有已加载地图，无法在轨组装扩建舱段。");
                MapComponent_CraftOwnership? hostComp = hostMap.GetComponent<MapComponent_CraftOwnership>();
                if (hostComp == null)
                    return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.ConditionNotMet, $"宿主地图 #{hostMap.uniqueID} 没有甲板归属组件，无法定位空位。");
                mapWidth = hostMap.Size.x;
                mapHeight = hostMap.Size.z;
                HashSet<(int x, int z)> blocked = CollectBlockedCells(hostMap, registry, hostComp);
                var hostCells = new List<(int x, int z)>();
                foreach (IntVec3 c in hostComp.GetCells(host.craftId)) hostCells.Add((c.x, c.z));
                (int x, int z)? found = ModuleDeploymentRules.FindExpansionOrigin(layout!.EffectiveWidth, layout.EffectiveHeight,
                    mapWidth, mapHeight, hostCells, blocked, request.expansionMargin);
                if (!found.HasValue)
                    return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.NoSpace,
                        $"宿主地图 {hostMap.Size.x}×{hostMap.Size.z} 没有足够空位放下扩建舱段（布局 {layout.EffectiveWidth}×{layout.EffectiveHeight}；需要未归属、无建筑/物品/屋顶的空域）。");
                originX = found.Value.x;
                originZ = found.Value.z;
            }
            result.mapWidth = mapWidth;
            result.mapHeight = mapHeight;
            result.originX = originX;
            result.originZ = originZ;
            result.hostCraftId = hostId;

            // 5) 事务：地图/归属/布局/船籍字段；任一失败整体回滚。
            CraftStateSnapshot craftSnapshot = CraftStateSnapshot.Capture(craft);
            CraftModulePayload? payloadSnapshot = existingPayload?.CloneShallow();
            CraftModulePayload candidate = existingPayload ?? new CraftModulePayload
            {
                craftId = craft.craftId,
                moduleInstanceId = "mod-" + nextPayloadId++,
                crewCapacity = Math.Max(0f, existingPayload?.crewCapacity ?? request.crewCapacity ?? spec?.crewCapacity ?? 0f),
                fuelCapacityKg = Math.Max(0f, existingPayload?.fuelCapacityKg ?? request.fuelCapacityKg ?? spec?.fuelCapacityKg ?? 0f),
                propellantDefName = existingPayload?.propellantDefName ?? spec?.propellantDefName ?? ""
            };
            candidate.moduleDefName = defName;
            candidate.category = category;
            candidate.SetLayout(layout);

            Map? map = null;
            bool createdMap = false;
            LayoutTransaction? transaction = null;
            bool candidateAdded = false;
            try
            {
                MapComponent_CraftOwnership? comp;
                if (category == CraftModuleCategory.Core)
                {
                    if (DefDatabase<TerrainDef>.GetNamedSilentFail("Space") == null)
                        return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.WorldUnavailable, "缺少 Space 地形 Def；不能生成真空站图。");
                    if (DefDatabase<BiomeDef>.GetNamedSilentFail("Orbit") == null)
                        return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.WorldUnavailable, "缺少 Orbit 生物群系 Def；不能生成真空站图。");
                    // 标签使用 CraftMapMigration 的独立图前缀，便于地图识别/清理/对接逻辑把这张图当作独立航天器图。
                    map = CraftMapMigration.CreateIndependentMap(mapWidth, mapHeight,
                        CraftMapMigration.IndependentMapTagPrefix + craft.craftId + "-module", "PFL_EmptyVacuumPocket");
                    if (map == null)
                        return ModuleDeploymentResult.Fail(ModuleDeploymentCodes.WorldUnavailable,
                            "独立地图生成失败：缺少锚点地图，或 PFL_EmptyVacuumPocket 生成器/口袋地图属性不可用。");
                    createdMap = true;
                    craft.mapId = map.uniqueID;
                    craft.originX = originX;
                    craft.originZ = originZ;
                    craft.yawSteps = 0;
                    craft.isBaseCraft = true;
                    craft.kind = spec?.resultKind ?? CraftKind.Station;
                    craft.state = CraftState.Ready;
                    // 仅保留主图保护/停靠宿主这两项“站体身份”；居住/船坞/扩展等必须由实际建筑/设备提供。
                    craft.capabilities = CraftCapabilities.PrimaryMapKeeper | CraftCapabilities.DockHost;
                    craft.hullBounds = new Vector3(Math.Max(1f, layout!.EffectiveWidth), 4f, Math.Max(1f, layout.EffectiveHeight));
                    comp = CraftOwnershipService.GetOrAdd(map);
                    if (comp == null) throw new InvalidOperationException("新地图没有甲板归属组件（不是受管太空地图）。");
                    comp.EnsureInitialized();
                }
                else
                {
                    map = hostMap!;
                    comp = map.GetComponent<MapComponent_CraftOwnership>();
                    if (comp == null) throw new InvalidOperationException("宿主地图没有甲板归属组件。");
                    comp.EnsureInitialized();
                    craft.mapId = map.uniqueID;
                    craft.originX = originX;
                    craft.originZ = originZ;
                    craft.yawSteps = 0;
                    craft.isBaseCraft = false;
                    craft.kind = CraftKind.Ship;
                    craft.state = CraftState.Ready;
                    // 扩建舱段不继承主图保护/停靠宿主；能力只来自真实建筑/设备/已装 Part。
                    craft.capabilities = CraftCapabilities.None;
                    craft.hullBounds = new Vector3(Math.Max(1f, layout!.EffectiveWidth), 4f, Math.Max(1f, layout.EffectiveHeight));
                }

                bool isCore = category == CraftModuleCategory.Core;
                PreparedLayout? prepared = PreflightLayout(layout!, map, originX, originZ, comp, craft.craftId, isCore, out string preflightError);
                if (prepared == null)
                    throw new LayoutRejectedException(preflightError);

                transaction = new LayoutTransaction { trackCellRevert = !isCore };
                if (!ApplyLayout(prepared, transaction, craft, map, comp, isCore, out string applyError))
                    throw new LayoutRejectedException(applyError);
                // 布局落位后的地图收尾：结构质量重算 + 清雾（失败只记说明，不回滚已落位的真实布局）。
                try { map.GetComponent<SpaceMapComp>()?.RecomputeStructureMass(); } catch (Exception e) { result.notes.Add("结构质量重算失败（不影响布局/归属）：" + e.Message); }
                try { map.fogGrid?.ClearAllFog(); } catch { }

                // 实体绑定：核心舱正式路径必须严格绑定到既有独立实体；失败回滚（不留无实体/幽灵挂图）。
                // 扩建仍走既有 best-effort 路径。
                if (request.bindEntity)
                {
                    if (isCore)
                    {
                        if (!TryBindCoreEntityStrict(craft, map, result.notes, out string bindError))
                            throw new LayoutRejectedException("核心舱挂图失败：" + bindError);
                    }
                    else BindEntityBestEffort(craft, host, map, false, result.notes);
                }

                // 6) 载荷记录持久化 + 标记已部署。
                candidate.deployed = true;
                candidate.deployedMapId = map.uniqueID;
                candidate.hostCraftId = category == CraftModuleCategory.Expansion ? host!.craftId : -1;
                candidate.deployedTick = Find.TickManager?.TicksGame ?? -1;
                candidate.SetLayout(layout!);
                if (existingPayload == null)
                {
                    candidate.notes.Clear();
                    if (spec != null) candidate.notes.AddRange(spec.notes);
                    payloads.Add(candidate);
                    candidateAdded = true;
                }
                else
                {
                    existingPayload.moduleDefName = defName;
                    existingPayload.deployed = true;
                    existingPayload.deployedMapId = map.uniqueID;
                    existingPayload.hostCraftId = candidate.hostCraftId;
                    existingPayload.deployedTick = candidate.deployedTick;
                    existingPayload.SetLayout(layout!);
                }

                result.success = true;
                result.code = ModuleDeploymentCodes.Ok;
                result.mapId = map.uniqueID;
                result.placedCells = transaction.deckCellsPlaced;
                result.spawnedBuildings = transaction.spawned.Count;
                result.installedParts = transaction.partsInstalled;
                result.message = category == CraftModuleCategory.Core
                    ? $"核心舱已部署：航天器 #{craft.craftId}「{craft.name}」→ 独立地图 #{map.uniqueID}（{mapWidth}×{mapHeight}），原点 ({originX},{originZ})，甲板 {result.placedCells} 格、建筑 {result.spawnedBuildings} 座、Part {result.installedParts} 个；craftId 保持不变。"
                    : $"扩建舱段已部署到宿主 #{host!.craftId} 的地图 #{map.uniqueID}：航天器 #{craft.craftId}「{craft.name}」，原点 ({originX},{originZ})，甲板 {result.placedCells} 格、建筑 {result.spawnedBuildings} 座、Part {result.installedParts} 个；craftId 保持不变。";
                return result;
            }
            catch (Exception e)
            {
                // 失败回滚：还原地图改动/销毁新图、还原船籍字段与载荷记录、清理新建实体。
                var rollbackNotes = new List<string>();
                try { transaction?.Rollback(map, createdMap ? null : map?.GetComponent<MapComponent_CraftOwnership>(), craft, createdMap); }
                catch (Exception re) { rollbackNotes.Add("布局回滚异常：" + re.Message); }
                if (createdMap && map != null)
                {
                    try { if (!CraftMapMigration.DestroyTrackedMap(map)) rollbackNotes.Add("销毁新地图失败：" + map.uniqueID); }
                    catch (Exception re) { rollbackNotes.Add("销毁新地图异常：" + re.Message); }
                }
                try { craftSnapshot.Restore(craft, rollbackNotes); } catch (Exception re) { rollbackNotes.Add("船籍字段回滚异常：" + re.Message); }
                try
                {
                    if (payloadSnapshot != null && existingPayload != null)
                    {
                        existingPayload.moduleDefName = payloadSnapshot.moduleDefName;
                        existingPayload.category = payloadSnapshot.category;
                        existingPayload.crewCapacity = payloadSnapshot.crewCapacity;
                        existingPayload.fuelCapacityKg = payloadSnapshot.fuelCapacityKg;
                        existingPayload.propellantDefName = payloadSnapshot.propellantDefName;
                        existingPayload.deployed = payloadSnapshot.deployed;
                        existingPayload.deployedMapId = payloadSnapshot.deployedMapId;
                        existingPayload.hostCraftId = payloadSnapshot.hostCraftId;
                        existingPayload.deployedTick = payloadSnapshot.deployedTick;
                        existingPayload.notes = payloadSnapshot.notes;
                        existingPayload.SetLayout(ModuleDeploymentCodec.ParseLayout(payloadSnapshot.layoutJson));
                    }
                }
                catch (Exception re) { rollbackNotes.Add("载荷记录回滚异常：" + re.Message); }
                if (candidateAdded) payloads.Remove(candidate);
                result.success = false;
                result.code = e is LayoutRejectedException ? ModuleDeploymentCodes.LayoutInvalid : ModuleDeploymentCodes.Failed;
                result.message = "部署失败，已回滚：" + e.Message;
                result.reasons.Add(result.message);
                foreach (string note in rollbackNotes) result.notes.Add(note);
                return result;
            }
        }

        // ── 内部辅助 ────────────────────────────────────────────────────────

        private sealed class LayoutRejectedException : Exception
        {
            public LayoutRejectedException(string message) : base(string.IsNullOrWhiteSpace(message) ? "布局无法落位。" : message) { }
        }

        private static bool IsDeployableState(CraftState state)
            => state != CraftState.Destroyed && state != CraftState.Merged && state != CraftState.Designing && state != CraftState.UnderConstruction;

        private static bool IsDeployedCoreHost(CraftRecord host)
        {
            CraftDeploymentService? service = Instance;
            if (service == null || host == null) return false;
            for (int i = 0; i < service.payloads.Count; i++)
            {
                CraftModulePayload p = service.payloads[i];
                if (p != null && p.deployed && p.category == CraftModuleCategory.Core && p.craftId == host.craftId) return true;
            }
            return false;
        }

        private static List<string> ScanFacilityDefNames(CraftRecord craft, Map? map)
        {
            var result = new List<string>();
            if (craft == null || map == null) return result;
            MapComponent_CraftOwnership? comp = map.GetComponent<MapComponent_CraftOwnership>();
            if (comp == null || map.thingGrid == null) return result;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            try
            {
                foreach (IntVec3 cell in comp.GetCells(craft.craftId))
                {
                    List<Thing> things = map.thingGrid.ThingsListAt(cell);
                    for (int i = 0; i < things.Count; i++)
                    {
                        Thing t = things[i];
                        if (t == null || t.Destroyed) continue;
                        string name = t.def?.defName ?? "";
                        if (!string.IsNullOrEmpty(name)) seen.Add(name);
                    }
                }
            }
            catch { return result; }
            result.AddRange(seen);
            result.Sort(StringComparer.Ordinal);
            return result;
        }

        private static HashSet<(int x, int z)> CollectBlockedCells(Map map, CraftRegistry registry, MapComponent_CraftOwnership comp)
        {
            var blocked = new HashSet<(int x, int z)>();
            if (map == null || registry == null || comp == null) return blocked;
            foreach (CraftRecord c in registry.Crafts)
            {
                if (c == null || c.mapId != map.uniqueID) continue;
                foreach (IntVec3 cell in comp.GetCells(c.craftId)) blocked.Add((cell.x, cell.z));
            }
            try
            {
                foreach (Thing t in map.listerThings.AllThings)
                {
                    if (t == null || t.Destroyed) continue;
                    if (t.def != null && (t.def.category == ThingCategory.Mote || t.def.category == ThingCategory.Projectile)) continue;
                    foreach (IntVec3 cell in t.OccupiedRect().Cells)
                        if (cell.InBounds(map)) blocked.Add((cell.x, cell.z));
                }
            }
            catch { /* 扫描失败时保持已收集的归属格，宁可少放也不重叠 */ }
            for (int z = 0; z < map.Size.z; z++)
            for (int x = 0; x < map.Size.x; x++)
            {
                if (map.roofGrid.RoofAt(new IntVec3(x, 0, z)) != null) blocked.Add((x, z));
            }
            return blocked;
        }

        private sealed class PreparedLayout
        {
            public readonly List<(CraftLayoutCell cell, IntVec3 mapCell, TerrainDef terrain, RoofDef? roof)> cells = new();
            public readonly List<(CraftLayoutBuilding b, IntVec3 mapCell, ThingDef def, ThingDef? stuff, Rot4 rot)> buildings = new();
            public readonly List<PartPlacement> parts = new();
            public readonly HashSet<IntVec3> deckCells = new();
        }

        /// <summary>预检：解析全部 Def、计算真实占地、确认布局格/建筑/Part 可落位；不做任何修改。</summary>
        private static PreparedLayout? PreflightLayout(CraftLayoutSnapshot layout, Map map, int originX, int originZ,
            MapComponent_CraftOwnership comp, int craftId, bool isCore, out string error)
        {
            error = "";
            var prepared = new PreparedLayout();
            TerrainDef? fallbackTerrain = DefDatabase<TerrainDef>.GetNamedSilentFail("Concrete") ?? map.generatorDef?.defaultUnderGridTerrain;
            if (fallbackTerrain == null) { error = "找不到默认甲板地形 Def（Concrete）。"; return null; }

            foreach (CraftLayoutCell? cell in layout.cells)
            {
                if (cell == null) { error = "布局甲板格存在空项。"; return null; }
                IntVec3 mapCell = new IntVec3(originX + cell.x, 0, originZ + cell.z);
                if (!mapCell.InBounds(map)) { error = $"布局甲板格 ({cell.x},{cell.z}) 映射到地图 ({mapCell.x},{mapCell.z}) 越界（地图 {map.Size.x}×{map.Size.z}）。"; return null; }
                TerrainDef terrain = fallbackTerrain;
                if (!string.IsNullOrWhiteSpace(cell.terrainDefName))
                {
                    TerrainDef? named = DefDatabase<TerrainDef>.GetNamedSilentFail(cell.terrainDefName);
                    if (named == null) { error = $"布局甲板格 ({cell.x},{cell.z}) 的地形 Def `{cell.terrainDefName}` 不存在。"; return null; }
                    terrain = named;
                }
                RoofDef? roof = null;
                if (!string.IsNullOrWhiteSpace(cell.roofDefName))
                {
                    roof = DefDatabase<RoofDef>.GetNamedSilentFail(cell.roofDefName);
                    if (roof == null) { error = $"布局甲板格 ({cell.x},{cell.z}) 的屋顶 Def `{cell.roofDefName}` 不存在。"; return null; }
                }
                if (!prepared.deckCells.Add(mapCell)) { error = $"布局甲板格 ({cell.x},{cell.z}) 与已处理的格重复（Def 内重复格）。"; return null; }
                int owner = comp != null ? comp.GetOwnerCraftId(mapCell) : -1;
                if (owner > 0 && owner != craftId)
                {
                    error = $"目标甲板格 ({mapCell.x},{mapCell.z}) 已属于其他航天器 #{owner}，不能覆盖。";
                    return null;
                }
                if (map.roofGrid.RoofAt(mapCell) != null && !isCore)
                {
                    error = $"目标甲板格 ({mapCell.x},{mapCell.z}) 已有屋顶/建筑占位，不能覆盖。";
                    return null;
                }
                List<Thing> existing = mapCell.GetThingList(map);
                for (int i = 0; i < existing.Count; i++)
                {
                    Thing t = existing[i];
                    if (t == null || t.Destroyed) continue;
                    if (t.def != null && (t.def.category == ThingCategory.Mote || t.def.category == ThingCategory.Projectile)) continue;
                    error = $"目标甲板格 ({mapCell.x},{mapCell.z}) 已有物件 {t.LabelShort}（{t.def?.defName}），不能覆盖。";
                    return null;
                }
                prepared.cells.Add((cell, mapCell, terrain, roof));
            }

            var occupied = new HashSet<IntVec3>();
            foreach (CraftLayoutBuilding? b in layout.buildings)
            {
                if (b == null) { error = "布局建筑存在空项。"; return null; }
                ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(b.defName);
                if (def == null || def.category != ThingCategory.Building) { error = $"布局建筑 Def `{b.defName}` 不存在或不是建筑。"; return null; }
                ThingDef? stuff = null;
                if (!string.IsNullOrWhiteSpace(b.stuffDefName))
                {
                    stuff = DefDatabase<ThingDef>.GetNamedSilentFail(b.stuffDefName);
                    if (stuff == null) { error = $"布局建筑 `{b.defName}` 的材料 Def `{b.stuffDefName}` 不存在。"; return null; }
                }
                if (def.MadeFromStuff && stuff == null) stuff = ThingDefOf.Steel;
                if (!def.MadeFromStuff) stuff = null;
                int rotInt = ((b.rotation % 4) + 4) % 4;
                Rot4 rot = new Rot4(rotInt);
                IntVec3 mapCell = new IntVec3(originX + b.x, 0, originZ + b.z);
                if (b.x < 0 || b.z < 0 || !mapCell.InBounds(map)) { error = $"布局建筑 `{b.defName}` 坐标 ({b.x},{b.z}) 越界。"; return null; }
                CellRect rect = GenAdj.OccupiedRect(mapCell, rot, def.size);
                foreach (IntVec3 c in rect.Cells)
                {
                    if (!prepared.deckCells.Contains(c))
                    {
                        error = $"建筑 `{b.defName}` 实际占地（Def.size {def.size.x}×{def.size.z}，旋转 {rotInt}）覆盖到布局甲板格之外的 ({c.x},{c.z})（布局声明的 {b.width}×{b.height} 与 Def.size 不一致？）。";
                        return null;
                    }
                    if (!occupied.Add(c)) { error = $"建筑 `{b.defName}` 实际占地与另一座布局建筑在 ({c.x},{c.z}) 重叠。"; return null; }
                }
                prepared.buildings.Add((b, mapCell, def, stuff, rot));
            }

            if (layout.parts != null)
            {
                foreach (PartPlacement? part in layout.parts)
                {
                    if (part == null) continue;
                    ShipPartDef? partDef = DefDatabase<ShipPartDef>.GetNamedSilentFail(part.defName);
                    if (partDef == null) { error = $"布局 Part `{part.defName}`（instanceId={part.instanceId}）的 ShipPartDef 不存在。"; return null; }
                    prepared.parts.Add(part.Clone());
                }
            }
            return prepared;
        }

        private sealed class CellChange
        {
            public IntVec3 cell;
            public TerrainDef? terrain;
            public RoofDef? roof;
            public int owner;
        }

        private sealed class LayoutTransaction
        {
            public bool trackCellRevert;
            public readonly List<Thing> spawned = new();
            public readonly List<CellChange> cellChanges = new();
            private readonly HashSet<IntVec3> trackedCells = new();
            public List<PartPlacement>? oldInstalledParts;
            public int deckCellsPlaced;
            public int partsInstalled;

            public void RecordCell(Map map, MapComponent_CraftOwnership comp, IntVec3 cell)
            {
                if (!trackCellRevert || !trackedCells.Add(cell)) return;
                cellChanges.Add(new CellChange
                {
                    cell = cell,
                    terrain = map.terrainGrid.TerrainAt(cell),
                    roof = map.roofGrid.RoofAt(cell),
                    owner = comp.GetOwnerCraftId(cell)
                });
            }

            public void Rollback(Map? map, MapComponent_CraftOwnership? comp, CraftRecord craft, bool mapWillBeDestroyed)
            {
                for (int i = spawned.Count - 1; i >= 0; i--)
                {
                    try { if (spawned[i] != null && !spawned[i].Destroyed) spawned[i].Destroy(DestroyMode.Vanish); } catch { }
                }
                if (oldInstalledParts != null && craft != null)
                {
                    craft.installedParts = oldInstalledParts;
                }
                if (!mapWillBeDestroyed && map != null && comp != null)
                {
                    for (int i = cellChanges.Count - 1; i >= 0; i--)
                    {
                        CellChange change = cellChanges[i];
                        try
                        {
                            if (map.terrainGrid.TerrainAt(change.cell) != change.terrain && change.terrain != null)
                                map.terrainGrid.SetTerrain(change.cell, change.terrain);
                            if (map.roofGrid.RoofAt(change.cell) != change.roof)
                                map.roofGrid.SetRoof(change.cell, change.roof);
                            if (change.owner <= 0) comp.RemoveCell(change.cell);
                            else comp.AssignCell(change.owner, change.cell);
                        }
                        catch { }
                    }
                }
            }
        }

        private static bool ApplyLayout(PreparedLayout prepared, LayoutTransaction txn, CraftRecord craft, Map map,
            MapComponent_CraftOwnership comp, bool isCore, out string error)
        {
            error = "";
            try
            {
                txn.oldInstalledParts = new List<PartPlacement>();
                if (craft.installedParts != null)
                    foreach (PartPlacement p in craft.installedParts) if (p != null) txn.oldInstalledParts.Add(p.Clone());

                foreach (var entry in prepared.cells)
                {
                    txn.RecordCell(map, comp, entry.mapCell);
                    if (map.terrainGrid.TerrainAt(entry.mapCell) != entry.terrain)
                        map.terrainGrid.SetTerrain(entry.mapCell, entry.terrain);
                    if (map.roofGrid.RoofAt(entry.mapCell) != entry.roof)
                        map.roofGrid.SetRoof(entry.mapCell, entry.roof);
                    comp.AssignCell(craft.craftId, entry.mapCell);
                    txn.deckCellsPlaced++;
                }

                if (isCore)
                {
                    // 新图默认整张铺满 Concrete：布局以外的格清为空域（有 Space 地形时），并撤销自动归站，
                    // 让扩建舱段以后有真实空位；这不是硬编码核心，只是地图初始化。
                    TerrainDef? space = DefDatabase<TerrainDef>.GetNamedSilentFail("Space");
                    foreach (IntVec3 cell in map.AllCells)
                    {
                        if (prepared.deckCells.Contains(cell)) continue;
                        if (comp.GetOwnerCraftId(cell) == craft.craftId) comp.RemoveCell(cell);
                        if (space != null && map.terrainGrid.TerrainAt(cell) != space) map.terrainGrid.SetTerrain(cell, space);
                        if (map.roofGrid.RoofAt(cell) != null) map.roofGrid.SetRoof(cell, null);
                    }
                }

                Faction? faction = Faction.OfPlayer;
                foreach (var entry in prepared.buildings)
                {
                    Thing thing = ThingMaker.MakeThing(entry.def, entry.def.MadeFromStuff ? entry.stuff : null);
                    if (faction != null && entry.def.CanHaveFaction) thing.SetFaction(faction);
                    GenSpawn.Spawn(thing, entry.mapCell, map, entry.rot);
                    if (thing == null || thing.Destroyed || !thing.Spawned || thing.Map != map)
                        throw new InvalidOperationException($"建筑 `{entry.def.defName}` 未能放置到地图 ({entry.mapCell.x},{entry.mapCell.z})。");
                    txn.spawned.Add(thing);
                }

                foreach (PartPlacement part in prepared.parts)
                {
                    craft.InstallPart(part);
                    txn.partsInstalled++;
                }
                return true;
            }
            catch (Exception e)
            {
                error = e.Message;
                return false;
            }
        }

        /// <summary>
        /// T3 核心舱严格挂图：必须已有真实独立实体/编队（T2 分离产物），用真实未挂图 part 绑定新图，
        /// 验证实体/船籍/地图/owner 双向一致并把 SpacecraftMapParent 标为已入轨；任一不符即回滚失败。
        /// </summary>
        private static bool TryBindCoreEntityStrict(CraftRecord craft, Map map, List<string> notes, out string error)
        {
            error = "";
            if (craft == null || map == null) { error = "缺少船籍或地图。"; return false; }
            SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
            if (sg == null) { error = "缺少 SpaceGameComp，无法验证真实独立实体。"; return false; }
            if (craft.entityId < 0 || craft.groupId < 0) { error = "核心舱没有独立的真实实体/编队；请先完成发射分离，不能从地面/无实体对象直接部署。"; return false; }
            SpaceEntity? entity = sg.GetEntityById(craft.entityId);
            if (entity == null) { error = $"核心舱船籍 #{craft.craftId} 指向的实体 E{craft.entityId} 不存在。"; return false; }
            SpaceEntityGroup? group = sg.GetGroupById(craft.groupId);
            if (group == null || !group.IsActive) { error = $"核心舱编队 G{craft.groupId} 不存在或已失活。"; return false; }
            if (entity.GroupId != group.GroupId) { error = $"实体 E{entity.EntityId} 不属于编队 G{group.GroupId}。"; return false; }
            if (entity.HasMap || entity.MapId >= 0) { error = "实体已挂载其他地图；不能重复部署。"; return false; }
            if (craft.mapId != map.uniqueID) { error = "船籍地图指针与本次新图不一致。"; return false; }
            if (map.Parent is not SpacecraftMapParent parent) { error = "新图缺少 SpacecraftMapParent（不是独立航天器图）。"; return false; }
            SpaceMapComp? mapComp = map.GetComponent<SpaceMapComp>();
            if (mapComp == null) { error = "新图缺少 SpaceMapComp。"; return false; }
            if (mapComp.ownerEntityId >= 0 && mapComp.ownerEntityId != entity.EntityId)
            {
                error = $"新图已绑定其他实体 E{mapComp.ownerEntityId}。";
                return false;
            }
            SpacePart? part = null;
            IReadOnlyList<SpacePart> parts = entity.PartsList;
            for (int i = 0; i < parts.Count; i++)
            {
                SpacePart p = parts[i];
                if (p != null && !p.isDestroyed && p.linkedMapId < 0) { part = p; break; }
            }
            if (part == null) { error = "实体没有可挂图的存活 part。"; return false; }
            int partId = part.partId;
            SpaceMapGenerator.LinkEntityToMap(entity, map, partId);
            bool ok = part.linkedMapId == map.uniqueID
                && entity.MapId == map.uniqueID
                && entity.HasMap
                && mapComp.ownerEntityId == entity.EntityId
                && mapComp.ownerPartId == partId
                && craft.mapId == map.uniqueID
                && craft.isBaseCraft
                && craft.entityId == entity.EntityId
                && craft.groupId == group.GroupId;
            if (!ok)
            {
                // 撤销本次挂图指针（新图随后由外层事务销毁）。
                part.linkedMapId = -1;
                if (entity.MapId == map.uniqueID) entity.MapId = -1;
                entity.HasMap = entity.PartsList.Any(p => p != null && p.linkedMapId >= 0);
                entity.NotifyMapLinksChanged();
                mapComp.ownerEntityId = -1;
                mapComp.ownerPartId = -1;
                error = "挂图后双向校验失败（part/entity/map/owner/craft 任一项不一致）。";
                return false;
            }
            parent.MarkLaunched();
            if (parent.state != SpacecraftState.InSpace)
            {
                error = "SpacecraftMapParent 未进入在轨状态。";
                return false;
            }
            notes.Add($"核心舱已绑定真实实体 E{entity.EntityId}/G{group.GroupId} → 地图 #{map.uniqueID}（part {partId}，已标记在轨）。");
            return true;
        }

        private static void BindEntityBestEffort(CraftRecord craft, CraftRecord? host, Map map, bool isCore, List<string> notes)
        {
            if (craft == null || map == null || Current.Game == null) return;
            SpaceGameComp? sg = Current.Game.GetComponent<SpaceGameComp>();
            if (sg == null) return;
            int oldEntityId = craft.entityId;
            int oldGroupId = craft.groupId;
            try
            {
                SpaceEntity? entity = CraftSpaceIdentity.EnsureEntity(craft, isCore ? null : host, map, out string createNote);
                if (!string.IsNullOrWhiteSpace(createNote)) notes.Add(createNote);
                if (entity == null) return;
                if (isCore)
                {
                    SpaceMapGenerator.LinkEntityToMap(entity, map);
                }
                else
                {
                    CraftSpaceIdentity.RebindForMapMove(craft, -1, map, claimMapOwner: false, allowCreateEntity: false,
                        anchorCraft: host, anchorMap: map, out string rebindNote);
                    if (!string.IsNullOrWhiteSpace(rebindNote)) notes.Add(rebindNote);
                }
            }
            catch (Exception e)
            {
                notes.Add("太空实体绑定失败（地图/归属已生成，实体可由入轨流程补绑）：" + e.Message);
                try
                {
                    if (craft.entityId != oldEntityId)
                    {
                        SpaceEntity? created = craft.entityId >= 0 ? sg.GetEntityById(craft.entityId) : null;
                        if (created != null) sg.UnregisterEntity(created);
                    }
                    if (craft.groupId != oldGroupId)
                    {
                        SpaceEntityGroup? group = craft.groupId >= 0 ? sg.GetGroupById(craft.groupId) : null;
                        if (group != null) sg.UnregisterGroup(group);
                    }
                }
                catch { }
                craft.entityId = oldEntityId;
                craft.groupId = oldGroupId;
            }
        }

        private sealed class CraftStateSnapshot
        {
            public int mapId, originX, originZ, yawSteps, entityId, groupId;
            public bool isBaseCraft;
            public CraftKind kind;
            public CraftState state;
            public CraftCapabilities capabilities;
            public Vector3 hullBounds;
            public List<PartPlacement> installedParts = new();

            public static CraftStateSnapshot Capture(CraftRecord craft)
            {
                var snap = new CraftStateSnapshot
                {
                    mapId = craft.mapId, originX = craft.originX, originZ = craft.originZ, yawSteps = craft.yawSteps,
                    entityId = craft.entityId, groupId = craft.groupId, isBaseCraft = craft.isBaseCraft,
                    kind = craft.kind, state = craft.state, capabilities = craft.capabilities, hullBounds = craft.hullBounds
                };
                if (craft.installedParts != null)
                    foreach (PartPlacement p in craft.installedParts) if (p != null) snap.installedParts.Add(p.Clone());
                return snap;
            }

            public void Restore(CraftRecord craft, List<string> notes)
            {
                // 若本次尝试创建了实体/编组但部署失败，先撤销它们（保留原有实体/编组）。
                if (craft.entityId != entityId || craft.groupId != groupId)
                {
                    try
                    {
                        SpaceGameComp? sg = Current.Game?.GetComponent<SpaceGameComp>();
                        if (sg != null)
                        {
                            if (craft.entityId != entityId && craft.entityId >= 0)
                            {
                                SpaceEntity? e = sg.GetEntityById(craft.entityId);
                                if (e != null) sg.UnregisterEntity(e);
                            }
                            if (craft.groupId != groupId && craft.groupId >= 0)
                            {
                                SpaceEntityGroup? g = sg.GetGroupById(craft.groupId);
                                if (g != null) sg.UnregisterGroup(g);
                            }
                        }
                    }
                    catch (Exception e) { notes.Add("回滚新建太空实体异常：" + e.Message); }
                }
                craft.mapId = mapId;
                craft.originX = originX;
                craft.originZ = originZ;
                craft.yawSteps = yawSteps;
                craft.entityId = entityId;
                craft.groupId = groupId;
                craft.isBaseCraft = isBaseCraft;
                craft.kind = kind;
                craft.state = state;
                craft.capabilities = capabilities;
                craft.hullBounds = hullBounds;
                craft.installedParts = installedParts;
            }
        }
    }
}
