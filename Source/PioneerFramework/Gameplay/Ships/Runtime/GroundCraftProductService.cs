using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using PioneerFramework.GroundAssembly;
using RimWorld;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>独立成品操作的稳定结果码（子模组据此给出可执行提示）。</summary>
    public static class GroundCraftProductCodes
    {
        public const string Ok = "ok";
        public const string InvalidRequest = "invalid-request";
        public const string MissingModule = "missing-module";
        public const string MissingPart = "missing-part";
        public const string WorldUnavailable = "world-unavailable";
        public const string BindFailed = "bind-failed";
        public const string NoParking = "no-parking";
        public const string NotReady = "not-ready";
        public const string Reserved = "reserved";
        public const string NotReserved = "not-reserved";
        public const string Failed = "failed";
    }

    public enum GroundCraftProductState
    {
        /// <summary>已登记成品但尚未放到合法待装位（此时工位不应释放）。</summary>
        AwaitingPlacement = 0,
        /// <summary>已放到合法待装位，可被任务选择。</summary>
        Parked = 1,
        /// <summary>已被运载任务占用/装配进母船（保留历史记录）。</summary>
        Consumed = 2,
        /// <summary>成品实物丢失/损坏；不再可选。</summary>
        Lost = 3
    }

    /// <summary>
    /// 独立成品制造请求（由 NFexp 装配中心在开单时交给 PFL，随 CompRocketAssembler 持久化）。
    /// 只在真正完工时创建船籍与模块载荷，不提前占用 craftId。
    /// </summary>
    public sealed class GroundCraftProductRequest : IExposable
    {
        public string moduleDefName = "";
        public string name = "";
        public string designId = "";
        public string designName = "";
        public CraftModuleCategory category = CraftModuleCategory.Core;
        public CraftKind resultKind = CraftKind.Payload;
        public int factionId = -1;
        public int layoutVersion = 1;
        /// <summary>true = 走 BindPayload 绑定预制布局；false = 仅外部件整机（如运载器）。</summary>
        public bool bindModule = true;
        /// <summary>保留按真实设计算出的 hullBounds（BindPayload 不改写外包尺寸）。</summary>
        public bool preserveCraftBounds = true;

        public GroundCraftProductRequest Clone() => new()
        {
            moduleDefName = moduleDefName ?? "", name = name ?? "", designId = designId ?? "", designName = designName ?? "",
            category = category, resultKind = resultKind, factionId = factionId, layoutVersion = layoutVersion,
            bindModule = bindModule, preserveCraftBounds = preserveCraftBounds
        };

        public void ExposeData()
        {
            Scribe_Values.Look(ref moduleDefName, "productModuleDef", "");
            Scribe_Values.Look(ref name, "productName", "");
            Scribe_Values.Look(ref designId, "productDesignId", "");
            Scribe_Values.Look(ref designName, "productDesignName", "");
            Scribe_Values.Look(ref category, "productCategory", CraftModuleCategory.Core);
            Scribe_Values.Look(ref resultKind, "productResultKind", CraftKind.Payload);
            Scribe_Values.Look(ref factionId, "productFactionId", -1);
            Scribe_Values.Look(ref layoutVersion, "productLayoutVersion", 1);
            Scribe_Values.Look(ref bindModule, "productBindModule", true);
            Scribe_Values.Look(ref preserveCraftBounds, "productPreserveBounds", true);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                moduleDefName ??= ""; name ??= ""; designId ??= ""; designName ??= "";
                layoutVersion = Math.Max(0, layoutVersion);
            }
        }
    }

    /// <summary>一件已成型的独立航天器（真实船籍 + 可见待装物 + 任务预留）。</summary>
    public sealed class GroundCraftProductRecord : IExposable
    {
        public int productId = -1;
        public int craftId = -1;
        public string buildKey = "";
        public int mapId = -1;
        public int cellX;
        public int cellZ;
        public int transportThingId = -1;
        public string name = "";
        public string moduleDefName = "";
        public string designId = "";
        public GroundCraftProductState state = GroundCraftProductState.AwaitingPlacement;
        public string reservedBy = "";
        public int producedTick = -1;
        public int sourcePadThingId = -1;

        public bool IsReserved => !string.IsNullOrEmpty(reservedBy);
        public bool IsConsumed => state == GroundCraftProductState.Consumed || state == GroundCraftProductState.Lost;

        public string DescribeState() => state switch
        {
            GroundCraftProductState.AwaitingPlacement => "等待放置",
            GroundCraftProductState.Parked => IsReserved ? $"已预留（{reservedBy}）" : "在待装位",
            GroundCraftProductState.Consumed => "已装配/已发射",
            GroundCraftProductState.Lost => "已丢失",
            _ => "未知"
        };

        public void ExposeData()
        {
            Scribe_Values.Look(ref productId, "productId", -1);
            Scribe_Values.Look(ref craftId, "productCraftId", -1);
            Scribe_Values.Look(ref buildKey, "productBuildKey", "");
            Scribe_Values.Look(ref mapId, "productMapId", -1);
            Scribe_Values.Look(ref cellX, "productCellX", 0);
            Scribe_Values.Look(ref cellZ, "productCellZ", 0);
            Scribe_Values.Look(ref transportThingId, "productThingId", -1);
            Scribe_Values.Look(ref name, "productLabel", "");
            Scribe_Values.Look(ref moduleDefName, "productModuleDef", "");
            Scribe_Values.Look(ref designId, "productDesignId", "");
            Scribe_Values.Look(ref state, "productState", GroundCraftProductState.AwaitingPlacement);
            Scribe_Values.Look(ref reservedBy, "productReservedBy", "");
            Scribe_Values.Look(ref producedTick, "productProducedTick", -1);
            Scribe_Values.Look(ref sourcePadThingId, "productSourcePad", -1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                buildKey ??= ""; name ??= ""; moduleDefName ??= ""; designId ??= ""; reservedBy ??= "";
            }
        }
    }

    public sealed class CraftProductResult
    {
        public bool success;
        public bool created;
        public string code = "";
        public string message = "";
        public int productId = -1;
        public int craftId = -1;
        public GroundCraftProductRecord? product;

        public static CraftProductResult Fail(string code, string message) => new()
        {
            success = false, code = string.IsNullOrEmpty(code) ? GroundCraftProductCodes.Failed : code,
            message = message ?? ""
        };
    }

    /// <summary>
    /// 地面独立成品服务：把“实际完工”的一次工位回调变成唯一 CraftRecord + 可选模块载荷 + 可见待装物。
    /// · 以 buildKey 幂等：同一完工回调重放返回同一 productId/craftId，不新造第二艘；
    /// · 真实设计/部件/油量写入 CraftRecord.assemblyDesign + installedParts + CraftFuelingService；
    /// · 预留/释放只改成品记录，不改船籍、不销毁原物；取消运输任务后可再次选择。
    /// </summary>
    public sealed class GroundCraftProductService : GameComponent
    {
        private List<GroundCraftProductRecord> products = new();
        private int nextProductId = 1;

        public GroundCraftProductService(Game game) { }

        public static GroundCraftProductService? Instance => Current.Game?.GetComponent<GroundCraftProductService>();

        public static GroundCraftProductService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("GroundCraftProductService requires Current.Game.");
            GroundCraftProductService? service = game.GetComponent<GroundCraftProductService>();
            if (service == null)
            {
                service = new GroundCraftProductService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<GroundCraftProductRecord> Products => products;

        public GroundCraftProductRecord? Get(int productId)
        {
            for (int i = 0; i < products.Count; i++)
                if (products[i] != null && products[i].productId == productId) return products[i];
            return null;
        }

        public GroundCraftProductRecord? FindByCraftId(int craftId)
        {
            for (int i = 0; i < products.Count; i++)
                if (products[i] != null && products[i].craftId == craftId) return products[i];
            return null;
        }

        public GroundCraftProductRecord? FindByBuildKey(string buildKey)
        {
            if (string.IsNullOrEmpty(buildKey)) return null;
            for (int i = 0; i < products.Count; i++)
                if (products[i] != null && string.Equals(products[i].buildKey, buildKey, StringComparison.Ordinal)) return products[i];
            return null;
        }

        /// <summary>可选成品列表（未消耗/未丢失；含已预留项，由 UI 显示占用原因）。</summary>
        public List<GroundCraftProductRecord> GetAvailableProducts()
        {
            var list = new List<GroundCraftProductRecord>();
            for (int i = 0; i < products.Count; i++)
                if (products[i] != null && !products[i].IsConsumed) list.Add(products[i]);
            list.Sort((a, b) => a.productId.CompareTo(b.productId));
            return list;
        }

        /// <summary>
        /// 实际完工入口。同一 buildKey 重放只返回已有成品（不新建船籍/不重复绑定）。
        /// 不在此时做地面摆位；工位在 TryDeliverProduct 成功后才释放。
        /// </summary>
        public CraftProductResult CompleteBuild(GroundCraftProductRequest? request, RocketDesignSpec? design, string buildKey)
        {
            if (request == null) return CraftProductResult.Fail(GroundCraftProductCodes.InvalidRequest, "缺少独立成品请求。");
            if (design?.parts == null || design.parts.Count == 0)
                return CraftProductResult.Fail(GroundCraftProductCodes.InvalidRequest, "缺少外部件设计，无法登记独立成品。");
            if (string.IsNullOrWhiteSpace(buildKey))
                return CraftProductResult.Fail(GroundCraftProductCodes.InvalidRequest, "缺少工位完工键（buildKey），无法防止重复登记。");
            if (Current.Game == null) return CraftProductResult.Fail(GroundCraftProductCodes.WorldUnavailable, "不在游戏内，无法登记独立成品。");
            GroundCraftProductRecord? existing = FindByBuildKey(buildKey);
            if (existing != null)
            {
                CraftRecord? known = CraftRegistry.Instance?.Get(existing.craftId);
                if (known == null)
                    return CraftProductResult.Fail(GroundCraftProductCodes.Failed, $"成品记录 #{existing.productId} 指向的船籍 #{existing.craftId} 不存在。");
                return new CraftProductResult
                {
                    success = true, created = false, code = GroundCraftProductCodes.Ok,
                    message = $"成品「{existing.name}」#{existing.craftId} 已登记（重放，不新建）。",
                    productId = existing.productId, craftId = existing.craftId, product = existing
                };
            }
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null) return CraftProductResult.Fail(GroundCraftProductCodes.WorldUnavailable, "缺少船籍表。");
            CraftDeploymentService? deployment = CraftDeploymentService.Instance;
            if (request.bindModule && (deployment == null || string.IsNullOrWhiteSpace(request.moduleDefName)))
                return CraftProductResult.Fail(GroundCraftProductCodes.MissingModule, "缺少模块载荷服务或模块 DefName，无法绑定预制布局。");
            CraftModuleDef? moduleDef = null;
            if (request.bindModule)
            {
                moduleDef = DefDatabase<CraftModuleDef>.GetNamedSilentFail(request.moduleDefName);
                if (moduleDef == null)
                    return CraftProductResult.Fail(GroundCraftProductCodes.MissingModule, $"找不到模块 Def `{request.moduleDefName}`。");
                ModuleDeploymentDecision layoutDecision = ModuleDeploymentRules.ValidateLayout(moduleDef.ToSpec().layout);
                if (!layoutDecision.allowed)
                    return CraftProductResult.Fail(GroundCraftProductCodes.MissingModule, "模块布局无效：" + layoutDecision.message);
            }
            // 先解析所有外部件，缺件绝不先造一条空船籍。
            for (int i = 0; i < design.parts.Count; i++)
            {
                DesignPartSpec? entry = design.parts[i];
                if (entry == null) continue;
                if (string.IsNullOrWhiteSpace(entry.defName) || DefDatabase<ShipPartDef>.GetNamedSilentFail(entry.defName) == null)
                    return CraftProductResult.Fail(GroundCraftProductCodes.MissingPart, $"设计第 {i + 1} 行缺少部件定义：{entry.defName ?? "(空)"}。");
            }
            string name = !string.IsNullOrWhiteSpace(request.name) ? request.name.Trim()
                : !string.IsNullOrWhiteSpace(request.designName) ? request.designName.Trim()
                : !string.IsNullOrWhiteSpace(moduleDef?.label) ? moduleDef!.label : "独立航天器";
            RocketDesignSpec snapshot = design.Clone();
            CraftRecord? craft = null;
            GroundCraftProductRecord? product = null;
            try
            {
                craft = registry.CreateCraft(null, request.resultKind, name, request.factionId);
                craft.designId = request.designId ?? "";
                craft.state = CraftState.Ready;
                craft.assemblyDesign = snapshot;
                PopulateInstalledParts(craft, snapshot, out Vector3 hullBounds);
                craft.hullBounds = hullBounds;
                RegisterPartInterfaces(craft, snapshot);
                if (request.bindModule)
                {
                    CraftModulePayloadRequest payloadRequest = new()
                    {
                        moduleDefName = request.moduleDefName ?? "",
                        name = name,
                        factionId = request.factionId,
                        designId = request.designId ?? "",
                        category = request.category,
                        layoutVersion = request.layoutVersion,
                        preserveCraftBounds = request.preserveCraftBounds
                    };
                    CraftPayloadResult bind = deployment!.BindPayload(craft.craftId, payloadRequest);
                    if (!bind.success)
                        throw new InvalidOperationException("绑定模块载荷失败：" + bind.message);
                }
                FuelingResult fuel = CraftFuelingService.Require().RefreshTanks(craft.craftId);
                if (!fuel.success)
                    throw new InvalidOperationException("登记成品油量失败：" + fuel.message);
                product = new GroundCraftProductRecord
                {
                    productId = nextProductId++,
                    craftId = craft.craftId,
                    buildKey = buildKey,
                    name = name,
                    moduleDefName = request.moduleDefName ?? "",
                    designId = request.designId ?? "",
                    state = GroundCraftProductState.AwaitingPlacement,
                    producedTick = Find.TickManager?.TicksGame ?? -1
                };
                products.Add(product);
                return new CraftProductResult
                {
                    success = true, created = true, code = GroundCraftProductCodes.Ok,
                    message = $"已登记独立成品「{name}」#{craft.craftId}（待装位）；等待摆到合法待装位。",
                    productId = product.productId, craftId = craft.craftId, product = product
                };
            }
            catch (Exception e)
            {
                if (product != null) products.Remove(product);
                if (craft != null)
                {
                    try { CraftFuelingService.Instance?.RemoveRecord(craft.craftId); } catch { }
                    try { registry.RemoveCraft(craft.craftId); } catch { }
                }
                return CraftProductResult.Fail(GroundCraftProductCodes.Failed, "登记独立成品失败，已回滚：" + e.Message);
            }
        }

        /// <summary>把已登记的成品放到工位附近的合法待装位；成功后写回位置与可见物 ID。</summary>
        public bool TryDeliverProduct(int productId, Map? map, IntVec3 origin, out string reason)
        {
            reason = "";
            GroundCraftProductRecord? product = Get(productId);
            if (product == null) { reason = $"找不到成品记录 #{productId}。"; return false; }
            if (product.state == GroundCraftProductState.Parked) return true;
            if (product.IsConsumed) { reason = "该成品已装配/发射或已丢失，不能再放置。"; return false; }
            if (map == null) { reason = "地面地图未加载，无法寻找待装位。"; return false; }
            if (!TryFindParkingCell(map, origin, out IntVec3 cell))
            {
                reason = "没有合法待装位：请清理工位附近的空地/障碍，腾出一个可站立的待装位后重试。";
                return false;
            }
            ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail("PF_GroundTransportUnit");
            if (def == null) { reason = "缺少 ThingDef PF_GroundTransportUnit，无法生成可见成品。"; return false; }
            Thing? thing = null;
            try
            {
                thing = ThingMaker.MakeThing(def);
                if (thing == null) { reason = "无法创建可见成品物。"; return false; }
                GenSpawn.Spawn(thing, cell, map, WipeMode.Vanish);
                if (!thing.Spawned || thing.Map != map)
                {
                    reason = $"可见成品未能放置到 ({cell.x},{cell.z})。";
                    if (thing.Spawned) thing.Destroy(DestroyMode.Vanish);
                    return false;
                }
                CompCraftTransportUnit? comp = thing.TryGetComp<CompCraftTransportUnit>();
                if (comp == null)
                {
                    thing.Destroy(DestroyMode.Vanish);
                    reason = "PF_GroundTransportUnit 缺少 CompCraftTransportUnit，无法绑定成品。";
                    return false;
                }
                comp.BindProduct(product.craftId, product.productId, product.name);
                product.mapId = map.uniqueID;
                product.cellX = cell.x;
                product.cellZ = cell.z;
                product.transportThingId = thing.thingIDNumber;
                product.state = GroundCraftProductState.Parked;
                return true;
            }
            catch (Exception e)
            {
                if (thing is { Spawned: true }) thing.Destroy(DestroyMode.Vanish);
                reason = "生成可见成品失败：" + e.Message;
                return false;
            }
        }

        public bool MarkParked(int productId, int mapId, int cellX, int cellZ)
        {
            GroundCraftProductRecord? product = Get(productId);
            if (product == null || product.IsConsumed) return false;
            if (product.state == GroundCraftProductState.Parked && product.mapId == mapId && product.cellX == cellX && product.cellZ == cellZ) return true;
            if (product.state != GroundCraftProductState.AwaitingPlacement) return false;
            product.mapId = mapId;
            product.cellX = cellX;
            product.cellZ = cellZ;
            product.state = GroundCraftProductState.Parked;
            return true;
        }

        /// <summary>占用一件已放到待装位的成品；同一 holder 幂等，其他任务/另一艘船被拒绝。</summary>
        public bool TryReserve(int craftId, string holder, out string reason)
        {
            reason = "";
            if (string.IsNullOrWhiteSpace(holder)) { reason = "预留方标识为空。"; return false; }
            GroundCraftProductRecord? product = FindByCraftId(craftId);
            if (product == null) { reason = $"成品船籍 #{craftId} 尚未登记或已不存在。"; return false; }
            if (product.IsConsumed) { reason = "该成品已装配/发射或已丢失。"; return false; }
            if (product.state != GroundCraftProductState.Parked)
            {
                reason = "该成品尚未放到合法待装位（先腾出工位附近空地并等待摆位）。";
                return false;
            }
            if (product.IsReserved)
            {
                if (string.Equals(product.reservedBy, holder, StringComparison.Ordinal)) return true;
                reason = $"该成品已预留（{product.reservedBy}），不能同时安排给两个运载任务。";
                return false;
            }
            product.reservedBy = holder;
            return true;
        }

        /// <summary>释放预留（取消运输任务/换箭）；不清除成品、不动船籍。非预留方不能释放。</summary>
        public bool Release(int craftId, string holder, out string reason)
        {
            reason = "";
            if (string.IsNullOrWhiteSpace(holder)) { reason = "预留方标识为空。"; return false; }
            GroundCraftProductRecord? product = FindByCraftId(craftId);
            if (product == null) { reason = $"成品船籍 #{craftId} 尚未登记或已不存在。"; return false; }
            if (!product.IsReserved) return true;
            if (!string.Equals(product.reservedBy, holder, StringComparison.Ordinal))
            {
                reason = $"该成品由 {product.reservedBy} 预留，不能由 {holder} 释放。";
                return false;
            }
            product.reservedBy = "";
            return true;
        }

        public bool IsReservedBy(int craftId, string holder)
        {
            GroundCraftProductRecord? product = FindByCraftId(craftId);
            return product != null && !string.IsNullOrEmpty(holder) && string.Equals(product.reservedBy, holder, StringComparison.Ordinal);
        }

        /// <summary>标记成品已消费（装配/发射成功后）；保留记录供追溯。</summary>
        public bool TryMarkConsumed(int craftId, string holder, out string reason)
        {
            reason = "";
            GroundCraftProductRecord? product = FindByCraftId(craftId);
            if (product == null) { reason = $"找不到成品 #{craftId}。"; return false; }
            if (!product.IsReserved || !string.Equals(product.reservedBy, holder, StringComparison.Ordinal))
            {
                reason = $"成品 #{craftId} 未由 {holder} 预留。";
                return false;
            }
            product.state = GroundCraftProductState.Consumed;
            product.reservedBy = "";
            return true;
        }

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref products, "groundCraftProducts", LookMode.Deep);
            Scribe_Values.Look(ref nextProductId, "groundCraftNextProductId", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                products ??= new List<GroundCraftProductRecord>();
                products.RemoveAll(p => p == null);
                // 读档修复：同 buildKey / 同 craftId 的重复成品只保留最早一条，避免旧档/重放生成第二艘。
                var seenProducts = new HashSet<int>();
                var seenCrafts = new HashSet<int>();
                var seenBuilds = new HashSet<string>(StringComparer.Ordinal);
                var kept = new List<GroundCraftProductRecord>();
                for (int i = 0; i < products.Count; i++)
                {
                    GroundCraftProductRecord p = products[i];
                    if (p == null) continue;
                    if (!seenProducts.Add(p.productId)) continue;
                    if (p.craftId >= 0 && !seenCrafts.Add(p.craftId)) continue;
                    if (!string.IsNullOrEmpty(p.buildKey) && !seenBuilds.Add(p.buildKey)) continue;
                    kept.Add(p);
                }
                products = kept;
                int maxProduct = 0;
                for (int i = 0; i < products.Count; i++) if (products[i].productId > maxProduct) maxProduct = products[i].productId;
                nextProductId = Math.Max(nextProductId, maxProduct + 1);
            }
        }

        public override void StartedNewGame()
        {
            base.StartedNewGame();
            products = new List<GroundCraftProductRecord>();
            nextProductId = 1;
        }

        // ── 设计快照 → 真实已装件/接口/外包尺寸 ──────────────────────────

        private static void PopulateInstalledParts(CraftRecord craft, RocketDesignSpec design, out Vector3 hullBounds)
        {
            RocketSchematic schematic = RocketSchematicBuilder.Build(design, null, RocketDesignRules.StageGapMeters);
            var installed = new List<PartPlacement>();
            int station = 0;
            for (int p = 0; p < schematic.pieces.Count; p++)
            {
                SchematicPiece piece = schematic.pieces[p];
                int parallel = Math.Max(1, piece.count);
                for (int c = 0; c < parallel; c++)
                {
                    float ox = piece.offsetX != null && c < piece.offsetX.Length ? piece.offsetX[c] : 0f;
                    float oy = piece.offsetY != null && c < piece.offsetY.Length ? piece.offsetY[c] : 0f;
                    DesignPartSpec? row = piece.designRow >= 0 && piece.designRow < design.parts.Count ? design.parts[piece.designRow] : null;
                    var placement = new PartPlacement
                    {
                        instanceId = $"design:{piece.designRow}:{station}:{c}",
                        defName = piece.defName ?? "",
                        parentPartId = "",
                        parentInterfaceId = "",
                        localPosition = new Vector3(piece.centerXM + ox, piece.centerYM + oy, piece.centerZM),
                        localRotation = row is { useExplicitPose: true } ? ToNumerics(row.localRotation) : Quaternion.Identity,
                        stageId = piece.stageId,
                        blockId = row?.blockId ?? -1
                    };
                    installed.Add(placement);
                }
                station++;
            }
            if (installed.Count == 0)
            {
                int rowIndex = 0;
                foreach (DesignPartSpec row in design.parts)
                {
                    if (row == null) { rowIndex++; continue; }
                    int count = Math.Max(1, RocketDesignRules.PartCountOf(row));
                    for (int c = 0; c < count; c++)
                    {
                        installed.Add(new PartPlacement
                        {
                            instanceId = $"design:{rowIndex}:0:{c}", defName = row.defName ?? "", stageId = row.stageId, blockId = row.blockId,
                            localPosition = row.useExplicitPose ? new Vector3((float)row.localPosition.x, (float)row.localPosition.y, (float)row.localPosition.z) : Vector3.Zero
                        });
                    }
                    rowIndex++;
                }
            }
            for (int i = 0; i < installed.Count; i++) craft.InstallPart(installed[i]);
            float width = Math.Max(1f, schematic.maxWidthM);
            float length = Math.Max(1f, schematic.totalHeightM);
            hullBounds = new Vector3(width, 4f, length);
        }

        private static Quaternion ToNumerics(DQuaternion q)
            => new((float)q.x, (float)q.y, (float)q.z, (float)q.w);

        private static void RegisterPartInterfaces(CraftRecord craft, RocketDesignSpec design)
        {
            if (craft.installedParts == null || craft.installedParts.Count == 0) return;
            for (int i = 0; i < craft.installedParts.Count; i++)
            {
                PartPlacement part = craft.installedParts[i];
                if (part == null || string.IsNullOrEmpty(part.defName)) continue;
                ShipPartDef? def = DefDatabase<ShipPartDef>.GetNamedSilentFail(part.defName);
                if (def?.interfaces == null || def.interfaces.Count == 0) continue;
                for (int j = 0; j < def.interfaces.Count; j++)
                {
                    CraftPartInterfaceDef src = def.interfaces[j];
                    if (src == null) continue;
                    CraftPartInterfaceDef copy = CraftCompositionCore.CloneInterface(src);
                    copy.id = $"{part.instanceId}:{src.id}";
                    copy.x = src.x + part.localPosition.X;
                    copy.y = src.y + part.localPosition.Y;
                    copy.z = src.z + part.localPosition.Z;
                    if (craft.dockingInterfaces == null) craft.dockingInterfaces = new List<CraftPartInterfaceDef>();
                    craft.dockingInterfaces.RemoveAll(x => x == null || x.id == copy.id);
                    craft.dockingInterfaces.Add(copy);
                }
            }
        }

        private static bool TryFindParkingCell(Map map, IntVec3 origin, out IntVec3 cell)
        {
            const int maxRadius = 18;
            for (int radius = 2; radius <= maxRadius; radius++)
            {
                for (int dz = -radius; dz <= radius; dz++)
                {
                    for (int dx = -radius; dx <= radius; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dz)) != radius) continue;
                        IntVec3 candidate = new(origin.x + dx, 0, origin.z + dz);
                        if (!candidate.InBounds(map)) continue;
                        if (!candidate.Walkable(map)) continue;
                        if (!IsFreeParkingCell(map, candidate)) continue;
                        cell = candidate;
                        return true;
                    }
                }
            }
            cell = IntVec3.Invalid;
            return false;
        }

        private static bool IsFreeParkingCell(Map map, IntVec3 cell)
        {
            List<Thing> things = cell.GetThingList(map);
            for (int i = 0; i < things.Count; i++)
            {
                Thing thing = things[i];
                if (thing == null || thing.Destroyed) continue;
                if (thing is Building || thing is Blueprint || thing is Frame || thing is Pawn) return false;
                if (thing.def != null && thing.def.category == ThingCategory.Item) return false;
            }
            return true;
        }
    }
}
