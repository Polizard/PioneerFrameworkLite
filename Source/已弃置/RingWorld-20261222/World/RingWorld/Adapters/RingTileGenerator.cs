using System;
using PioneerFramework.Megastructures;
using RimWorld;
using RimWorld.Planet;
using Verse;

namespace PioneerFramework.RingWorld
{
    /// <summary>
    /// 环面瓦片的"专业逻辑块"（T4b）：把节点声明变成一条真实的环面层。
    ///
    /// 一条都不重写：创建/回滚/随机数包裹/层注册全部复用 `RingWorldNativeBackend.TryCreate`，
    /// 删除复用 `RingWorldService.TryRemove`；本类只负责
    /// "声明 → RingParameters（含六项原硬编码）→ 调用上述入口 → 收据"。
    ///
    /// RingId 约定：由调用方给的 `instanceId` 直接当 RingId（它同时是 backend 的 StableId），
    /// 调用方应当用"实例/节点/声明 id"合成，保证稳定且唯一。
    /// </summary>
    // 2026-11-27：**不再声明 `ILayerTileGenerator`**（下面的 LinkLayer/UnlinkLayer 保留但不再被对账调用）。
    // 曾把环接进缩放链（行星.zoomOutToLayer → 环），后果：①缩出进不了星系视图；
    // ②地球层被写入 zoomOutToLayer ⇒ 相机上限抬到 50000 ⇒ 地球走烘焙缩略球路径 = 行星贴图变粗。
    // 环的可见性由绘制层 Ambient 语义保证，不需要占缩放链；要重接必须先解决上面两条。
    public sealed class RingTileGenerator : ITileGenerator, ITileInstanceComparer
    {
        /// <summary>与 `TileGenRules` 桥接表里的 id 对齐。</summary>
        public const string GeneratorId = "pfl.tilegen.ring";

        public const string InvalidDeclaration = "InvalidRingDeclaration";
        public const string BackendConflict = "RingBackendConflict";
        public const string Creating = "RingCreating";
        public const string Missing = "RingMissing";

        public string Id
        {
            get { return GeneratorId; }
        }

        public FrameworkResult Validate(NodeTileDeclaration declaration)
        {
            if (declaration == null || string.IsNullOrWhiteSpace(declaration.GeneratorId))
            {
                return FrameworkResult.Reject(InvalidDeclaration, "declaration");
            }
            RingTileDeclarationPayload payload = RingTileDeclarationPayload.Decode(declaration.Payload);
            if (!payload.Validate(declaration.Distance, out string error))
            {
                return FrameworkResult.Reject(InvalidDeclaration, error);
            }
            // 与 ringworld 原判据一致：环半径必须大于父天体半径（父天体查不到时交给 Create 报 BodyMissing）
            CelestialBodyInfo? body = Current.Game?.GetComponent<CelestialBodyManager>()?.GetBodyById(payload.ParentBodyId);
            if (body != null)
            {
                double radius = declaration.Distance > 0
                        ? declaration.Distance
                        : body.radius * payload.RadiusMultiplier;
                if (!RingWorldService.ValidateParent(payload.ToParameters(declaration.Id, radius, payload.ParentBodyId), body.radius, out string reason))
                {
                    return FrameworkResult.Reject("InvalidRingRadius", reason);
                }
            }
            return FrameworkResult.Ok();
        }

        public FrameworkResult Create(NodeTileDeclaration declaration, NodeTileContext context,
                                      out TileGeneratorReceipt receipt)
        {
            receipt = default;
            string instanceId = context.TileInstanceId;
            if (declaration == null || string.IsNullOrWhiteSpace(instanceId))
            {
                return FrameworkResult.Reject(InvalidDeclaration, "id");
            }
            if (!TryResolveParameters(declaration.Payload, declaration, context, instanceId,
                                      out RingParameters parameters, out FrameworkResult failure))
            {
                return failure;
            }

            RingSurfaceLayer? existing = RingWorldService.FindById(parameters.RingId);
            if (existing != null)
            {
                if (existing.Parameters != parameters)
                {
                    return FrameworkResult.Reject(BackendConflict, parameters.RingId);
                }
                if (existing.Tiles.Count != existing.Topology.TileCount)
                {
                    return FrameworkResult.Reject(Creating, parameters.RingId);
                }
                receipt = new TileGeneratorReceipt(parameters.RingId, existing.Topology.TileCount,
                    ResolvedPayloadOf(parameters, RingTileDeclarationPayload.Decode(declaration.Payload)));
                return FrameworkResult.Ok(parameters.RingId);
            }

            if (!RingWorldNativeBackend.TryCreate(parameters, out RingSurfaceLayer? ring, out string reason) || ring == null)
            {
                // TryCreate 内部已做失败回收，这里只把原因透出（不含半条环）
                return FrameworkResult.Reject("RingCreateFailed", reason);
            }
            int tiles = ring.Topology.TileCount;
            if (ring.Tiles.Count != tiles)
            {
                return FrameworkResult.Reject(Creating, parameters.RingId);
            }
            receipt = new TileGeneratorReceipt(parameters.RingId, tiles,
                ResolvedPayloadOf(parameters, RingTileDeclarationPayload.Decode(declaration.Payload)));
            Log.Message("[PFL RingWorld] 节点瓦片生成：" + parameters.RingId
                        + " 父天体=" + parameters.ParentBodyId
                        + " 列=" + parameters.Columns + " 行=" + parameters.Rows
                        + " 种子=" + parameters.Seed
                        + " 半径=" + (parameters.RadiusMeters / 1000.0).ToString("F1") + "km"
                        + " 瓦片=" + tiles);
            return FrameworkResult.Ok(parameters.RingId);
        }

        /// <summary>
        /// 声明 → `RingParameters`（纯计算，不建不删）：Create 与 Compare 共用同一份解析，
        /// 否则"预期是什么"和"造出来是什么"会各算一套，对账永远对不上。
        /// </summary>
        private static bool TryResolveParameters(string? payloadText, NodeTileDeclaration declaration,
                                                 NodeTileContext context, string ringId,
                                                 out RingParameters parameters, out FrameworkResult failure)
        {
            parameters = null!;
            failure = FrameworkResult.Ok();
            RingTileDeclarationPayload payload = RingTileDeclarationPayload.Decode(payloadText);
            if (!payload.Validate(declaration.Distance, out string error))
            {
                failure = FrameworkResult.Reject(InvalidDeclaration, error);
                return false;
            }
            // 父天体：声明里给了用声明的，否则用节点所在天体（声明是纯数据，XML 不知道运行时天体）
            int parentBodyId = payload.ParentBodyId >= 0 ? payload.ParentBodyId : context.ParentBodyId;
            if (parentBodyId < 0)
            {
                failure = FrameworkResult.Reject("ParentBodyMissing", "node/declaration has no parent body");
                return false;
            }
            CelestialBodyInfo? body = Current.Game?.GetComponent<CelestialBodyManager>()?.GetBodyById(parentBodyId);
            bool hasBody = body != null && body.hasSurface;
            // 数据体里已经存了**绝对**半径（装配时解析写回）时，不依赖运行时天体：
            // 实例是派生缓存，数据体才是真相（世界重生成/天体缺失也不该让数据体失效）。
            bool absoluteRadius = payload.Radius?.Number is double literal && literal > 0;
            if (!hasBody && !absoluteRadius)
            {
                failure = FrameworkResult.Reject("BodyMissing", "body=" + parentBodyId);
                return false;
            }
            double bodyRadius = hasBody ? body!.radius : 0.0;
            double bodyOrbitRadius = hasBody ? body!.orbitRadius : 0.0;
            // 环半径：表达式 > 声明的 Distance > 倍率×父天体半径（ringworld 原口径 3.2）
            double radiusMeters;
            var eval = new TileEvalContext()
                .Set("parent.radius", bodyRadius)
                .Set("parent.orbitRadius", bodyOrbitRadius)
                .Set("node.distance", declaration.Distance)
                .Set("radiusMultiplier", payload.RadiusMultiplier)
                .Set("declaration.seed", payload.Seed);
            if (payload.Radius != null)
            {
                if (!TileValues.TryEvaluateNumber(payload.Radius, eval, out radiusMeters, out string radiusError))
                {
                    failure = FrameworkResult.Reject("RingRadiusExpression", radiusError);
                    return false;
                }
            }
            else
            {
                radiusMeters = declaration.Distance > 0
                    ? declaration.Distance
                    : body.radius * payload.RadiusMultiplier;
            }
            if (payload.SeedExpression != null)
            {
                if (!TileValues.TryEvaluateNumber(payload.SeedExpression, eval, out double seedValue, out string seedError))
                {
                    failure = FrameworkResult.Reject("RingSeedExpression", seedError);
                    return false;
                }
                payload.Seed = (int)System.Math.Round(seedValue);
            }
            try
            {
                parameters = payload.ToParameters(ringId, radiusMeters, parentBodyId);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException)
            {
                failure = FrameworkResult.Reject(InvalidDeclaration, exception.Message);
                return false;
            }
            if (hasBody && !RingWorldService.ValidateParent(parameters, body!.radius, out string parentReason))
            {
                failure = FrameworkResult.Reject("InvalidRingRadius", parentReason);
                return false;
            }
            return true;
        }

        /// <summary>
        /// 把**解析后**的绝对参数编码回 payload（写进数据体的装配记录）。
        ///
        /// 为什么要写绝对值而不是原样拷贝声明 payload：声明是模板（含表达式、父天体可能是 -1），
        /// 模板里的表达式随运行环境（天体半径/世界种子）变化 ⇒ 不是"真相"。
        /// 解析后的这份才是：半径是米、种子是数、父天体是 id，重现实例只靠它。
        /// </summary>
        private static string ResolvedPayloadOf(RingParameters parameters, RingTileDeclarationPayload template)
            => RingTileDeclarationPayload.FromParameters(parameters, template.RadiusMultiplier).Encode();

        /// <summary>
        /// **只查不建**：现存环层是否仍等于数据体。
        ///
        /// 以**数据体**（声明的 ResolvedPayload，即装配时写回的那份）为准，
        /// 层存档头里的参数只是派生缓存；两者不同就是"数据体与实例不一致"。
        /// 无副作用：这里绝不销毁，重建由 `NodeTileReconciler.Rebuild` 显式发起。
        /// </summary>
        public FrameworkResult Compare(NodeTileDeclaration declaration, NodeTileContext context)
        {
            if (declaration == null || string.IsNullOrWhiteSpace(context.TileInstanceId))
            {
                return FrameworkResult.Reject(InvalidDeclaration, "id");
            }
            RingSurfaceLayer? ring = RingWorldService.FindById(context.TileInstanceId);
            if (ring == null)
            {
                return FrameworkResult.Reject(NodeTileReconciler.InstanceMissing, context.TileInstanceId);
            }
            string payloadText = string.IsNullOrWhiteSpace(declaration.ResolvedPayload)
                ? declaration.Payload
                : declaration.ResolvedPayload;
            if (!TryResolveParameters(payloadText, declaration, context, context.TileInstanceId,
                                      out RingParameters expected, out FrameworkResult failure))
            {
                return failure;
            }
            if (expected == ring.Parameters)
            {
                return FrameworkResult.Ok();
            }
            return FrameworkResult.Reject(NodeTileReconciler.InstanceMismatch,
                                           DescribeDifference(ring.Parameters, expected));
        }

        /// <summary>差异描述：只列**不同**的项，日志里一眼能看出哪一项被数据体改了。</summary>
        private static string DescribeDifference(RingParameters actual, RingParameters expected)
        {
            var parts = new System.Collections.Generic.List<string>();
            void Diff(string name, string a, string e)
            {
                if (a != e)
                {
                    parts.Add(name + " " + a + " → " + e);
                }
            }
            Diff("父天体", actual.ParentBodyId.ToString(), expected.ParentBodyId.ToString());
            Diff("种子", actual.Seed.ToString(), expected.Seed.ToString());
            Diff("列", actual.Columns.ToString(), expected.Columns.ToString());
            Diff("行", actual.Rows.ToString(), expected.Rows.ToString());
            Diff("半径m", actual.RadiusMeters.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
                 expected.RadiusMeters.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            Diff("命名键", actual.ColonyNameKey, expected.ColonyNameKey);
            Diff("自转轴", Axis(actual.MotionAxis), Axis(expected.MotionAxis));
            Diff("自转周期", actual.MotionPeriodTicks.ToString(), expected.MotionPeriodTicks.ToString());
            Diff("父轴向姿态", actual.ParentAxialPose.ToString(), expected.ParentAxialPose.ToString());
            Diff("细分", actual.Subdivisions.ToString(), expected.Subdivisions.ToString());
            Diff("视野角", actual.ViewAngle.ToString(System.Globalization.CultureInfo.InvariantCulture),
                 expected.ViewAngle.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return parts.Count == 0 ? "(仅格式/引用差异)" : string.Join("; ", parts);
        }

        private static string Axis(DVector3 axis)
            => axis.x.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ","
               + axis.y.ToString("R", System.Globalization.CultureInfo.InvariantCulture) + ","
               + axis.z.ToString("R", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// 多层级展示（通用契约 `ILayerTileGenerator` 的环域实现）：
        /// 把环层插到**宿主天体那一层**的外侧，接好缩放链 —— 于是"缩出/缩进"回环变成原版行为，
        /// 不需要任何"进入环"的专用入口（`WorldCameraDriver` 自己沿 `zoomIn/zoomOutToLayer` 换层）。
        /// 幂等：重复装配只是确认一次链接。
        /// </summary>
        public FrameworkResult LinkLayer(NodeTileContext context)
        {
            RingSurfaceLayer? ring = RingWorldService.FindById(context.TileInstanceId);
            if (ring == null)
            {
                return FrameworkResult.Reject(Missing, context.TileInstanceId);
            }
            PlanetLayer? host = HostLayerForBody(context.ParentBodyId);
            if (host == null)
            {
                return FrameworkResult.Reject("HostLayerMissing", "body=" + context.ParentBodyId);
            }
            FrameworkResult linked = LayerGraphLinker.SpliceOutside(host, ring);
            if (linked.Success)
            {
                Log.Message("[PFL LayerView] 层图已接：环=#" + ring.LayerID + "(" + context.TileInstanceId + ")"
                            + " 宿主层=#" + host.LayerID + "(" + (host.Def?.defName ?? "?") + " r="
                            + host.Radius.ToString("F0") + ")"
                            + " 宿主原外层=" + (host.zoomOutToLayer == null ? "无" : "#" + host.zoomOutToLayer.LayerID)
                            + "｜环 zoomIn=" + (ring.zoomInToLayer == null ? "无" : "#" + ring.zoomInToLayer.LayerID)
                            + " zoomOut=" + (ring.zoomOutToLayer == null ? "无" : "#" + ring.zoomOutToLayer.LayerID));
            }
            return linked;
        }

        /// <summary>撤链接（销毁/重建前调；宽容：层已经没了也算成功）。</summary>
        public FrameworkResult UnlinkLayer(string instanceId, string operationId)
        {
            RingSurfaceLayer? ring = RingWorldService.FindById(instanceId);
            if (ring == null)
            {
                return FrameworkResult.Ok(instanceId);
            }
            LayerGraphLinker.Unlink(ring);
            return FrameworkResult.Ok(instanceId);
        }

        /// <summary>
        /// 天体 id → **它自己那一层**（宿主层）= 玩家站的那一层。
        ///
        /// 用 `GetLayerForBody`：存档核对证明它对 body=1 返回 0，而 0 正是 `def=Surface`、
        /// `isRootSurface=True`、半径 100 的地球地表层 —— 不是恒星层（我 23:52 那版误判过，
        /// 改成"取半径最大者"会挑中半径 106 的 `PF_CelestialSurface`，反而错，已撤回）。
        /// 保留诊断：解析失败的层表、以及"反查方向不一致"的告警。
        /// </summary>
        private static PlanetLayer? HostLayerForBody(int bodyId)
        {
            var bodies = Current.Game?.GetComponent<CelestialBodyManager>();
            if (bodies == null || bodyId < 0 || Find.WorldGrid == null)
            {
                return null;
            }
            PlanetLayer? host = Launch.GetSurfaceState.GetLayerForBody(bodies, bodyId);
            if (host is RingSurfaceLayer)
            {
                return null;
            }
            if (host != null)
            {
                int reverse = Launch.GetSurfaceState.GetBodyForLayer(bodies, host);
                if (reverse != bodyId)
                {
                    Log.Warning("[PFL LayerView] 宿主层反查不一致：body=" + bodyId + " → 层=#" + host.LayerID
                                + " 但该层反查得到 body=" + reverse + "（仍按 GetLayerForBody 使用）");
                }
            }
            return host;
        }

        public FrameworkResult Destroy(string instanceId, string operationId)
        {
            RingSurfaceLayer? ring = RingWorldService.FindById(instanceId);
            if (ring == null)
            {
                return FrameworkResult.Reject(Missing, instanceId);
            }
            return RingWorldService.TryRemove(ring, out string reason)
                ? FrameworkResult.Ok(instanceId)
                : FrameworkResult.Reject("RingRemoveFailed", reason);
        }

        public bool IsAvailable(string instanceId)
        {
            RingSurfaceLayer? ring = RingWorldService.FindById(instanceId);
            return ring != null && ring.Tiles.Count == ring.Topology.TileCount;
        }
    }

}

namespace PioneerFramework.Megastructures
{
    /// <summary>把环面生成器接进框架（partial：Core 只留扩展点，域在这里注册）。</summary>
    public sealed partial class MegastructureManager
    {
        /// <summary>数据体自检：从快照（= 存档里的数据体）读回声明与装配记录并打印。</summary>
        private void DumpTileData(string instanceId, string nodeId)
        {
            StructureState? state = GetSnapshot(instanceId);
            NodeState? node = state?.Nodes?.Find(n => n.Id == nodeId);
            if (node?.Tiles == null)
            {
                Log.Message("[PFL Tiles/Data] " + instanceId + "/" + nodeId + " → 数据体里没有瓦片声明");
                return;
            }
            foreach (NodeTileDeclaration tile in node.Tiles)
            {
                if (tile == null)
                {
                    continue;
                }
                Log.Message("[PFL Tiles/Data] " + instanceId + "/" + nodeId + "/" + tile.Id
                            + " 生成器=" + tile.GeneratorId
                            + " 实例=" + (string.IsNullOrEmpty(tile.InstanceId) ? "(未装配)" : tile.InstanceId)
                            + " 装配tick=" + tile.AssembledAtTick
                            + " 解析参数=" + (string.IsNullOrEmpty(tile.ResolvedPayload) ? "-" : tile.ResolvedPayload));
            }
        }

        private static int assembleSeq;
        private static int declaration_Seq() => ++assembleSeq;

        partial void RegisterBuiltinTileGenerators()
        {
            tileGenerators!.Register(new TestTileDomain.TestTileGenerator()); // 剥离实验：删这一行即撤销
            FrameworkResult result = tileGenerators!.Register(new RingWorld.RingTileGenerator());
            if (!result.Success)
            {
                Log.Error("[PFL Megastructures] 环面生成器注册失败：" + result.Code + ":" + result.Detail);
            }
        }

        /// <summary>
        /// 装配（后处理）：**结构被调用时**把该实例声明的瓦片变成真实实例。
        /// 幂等——已存在再调一遍是无害的（用户定调：重复创建同样的实例是允许的）。
        /// </summary>
        internal partial NodeTileReconcileReport AssembleTiles(string instanceId)
        {
            StructureState? snapshot = GetSnapshot(instanceId);
            if (snapshot == null)
            {
                return new NodeTileReconcileReport(0, 0, 0, 0, 0, 0);
            }
            // 装配收据：生成器回传"解析后的绝对参数"，装配记录写回**数据体**（唯一真相）。
            // 不能只把声明的模板 payload 拷过去——模板里是表达式，解析后的才是真相。
            var receipts = new System.Collections.Generic.Dictionary<NodeTileDeclaration, TileGeneratorReceipt>();
            NodeTileReconcileReport report = NodeTileReconciler.Reconcile(Tiles, new[] { snapshot },
                Faction.OfPlayer != null ? Faction.OfPlayer.loadID : -1,
                message => Log.Warning("[PFL Megastructures/Tiles] " + message),
                (declaration, receipt) => receipts[declaration] = receipt);
            if (report.Declarations > 0 && report.Anything)
            {
                Log.Message("[PFL Megastructures/Tiles] 装配：" + instanceId + " → " + report);
            }
            // 装配记录写回**数据体**（唯一真相）：环的参数/实例引用不能只活在层存档头里
            if (receipts.Count > 0)
            {
                foreach (NodeState node in snapshot.Nodes)
                {
                    if (node.Tiles == null) continue;
                    bool changed = false;
                    foreach (NodeTileDeclaration declaration in node.Tiles)
                    {
                        if (declaration == null) continue;
                        if (receipts.TryGetValue(declaration, out TileGeneratorReceipt receipt))
                        {
                            declaration.InstanceId = string.IsNullOrEmpty(receipt.InstanceId)
                                ? NodeTileReconciler.InstanceIdFor(instanceId, node.Id, declaration.Id)
                                : receipt.InstanceId;
                            declaration.ResolvedPayload = string.IsNullOrEmpty(receipt.ResolvedPayload)
                                ? declaration.Payload
                                : receipt.ResolvedPayload!;
                            declaration.AssembledAtTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                            changed = true;
                            continue;
                        }
                        // 老存档升级：已装配但数据体里还是模板（带表达式）→ 补成绝对值，一次接一次幂等
                        if (declaration.Assembled && UpgradeResolvedPayload(declaration)) changed = true;
                        // 老存档迁移（2026-11-27）：数据体里还留着 LayerView=true，但生成器已不实现
                        // ILayerTileGenerator（接缩放链会把相机上限抬到 50000 ⇒ 行星贴图变粗、缩出进不了星系视图）。
                        // 声明必须跟着框架走：这里把过期的开关清掉并写回数据体，只做一次。
                        if (declaration.LayerView)
                        {
                            declaration.LayerView = false;
                            changed = true;
                            Log.Message("[PFL Tiles/Data] 迁移：" + instanceId + "/" + node.Id + "/" + declaration.Id
                                        + " 清掉过期的 LayerView（环不再接世界图层图缩放链）");
                        }
                    }
                    if (!changed) continue;
                    FrameworkResult wrote = Execute(new StructureCommand
                    {
                        Kind = StructureCommandKind.SetNodeTiles,
                        InstanceId = instanceId,
                        NodeId = node.Id,
                        OperationId = "assemble-tiles/" + instanceId + "/" + node.Id + "/" + declaration_Seq(),
                        ActorFactionId = Faction.OfPlayer != null ? Faction.OfPlayer.loadID : -1,
                        Tiles = node.Tiles
                    });
                    if (!wrote.Success) Log.Warning("[PFL Megastructures/Tiles] 装配记录写回失败：" + wrote.Code);
                    else DumpTileData(instanceId, node.Id);
                }
            }
            return report;
        }

        /// <summary>
        /// 载入后对账（"数据体是真相"）：逐个实例把声明的瓦片按数据体走一遍装配。
        ///
        /// 为什么这里敢做、tick 里不敢做：
        ///   - 挂点是 `LoadedGame()`（`Game.LoadGame` 最后一步）——世界与环层都已登记完，
        ///     `FindById` 的结果可信，不存在"环还没载入 → 误判缺失 → 造第二条"；
        ///   - 只补缺、只报不一致，**永不销毁**，所以不会连坐环上的殖民地；
        ///   - 幂等：重复载入只是再核对一遍。
        /// </summary>
        partial void ReconcileTilesOnLoad()
        {
            if (!string.IsNullOrEmpty(LoadError) || Current.Game == null)
            {
                return;
            }
            System.Collections.Generic.IReadOnlyList<StructureState> snapshots = Snapshots;
            if (snapshots == null || snapshots.Count == 0)
            {
                return;
            }
            int audited = 0;
            for (int i = 0; i < snapshots.Count; i++)
            {
                StructureState snapshot = snapshots[i];
                if (snapshot == null || snapshot.Lifecycle == StructureLifecycle.Retired)
                {
                    continue;
                }
                audited++;
                NodeTileReconcileReport perInstance = AssembleTiles(snapshot.Id);
                // 逐个实例打明细：只有总数的话，"环怎么没了"永远要靠猜（实机踩过）
                Log.Message("[PFL Tiles/Load] 实例=" + snapshot.Id + " → " + perInstance);
            }
            Log.Message("[PFL Tiles/Load] 载入对账：实例=" + audited + "（只补缺/只报不一致，不销毁）");
        }

        /// <summary>
        /// 老存档的装配记录升级：数据体里若是**模板**（半径还是表达式/父天体还是 -1），
        /// 就用现存实例的参数把它补成**绝对值**。幂等：已经是绝对值就直接返回 false。
        ///
        /// 为什么可以拿实例的参数当来源：这条实例本来就是由这份模板解析出来的，
        /// 升级只是把"解析结果"从实例存档头搬进数据体（此后数据体才是真相）。
        /// 实例不在（被删了）时不补——等下次装配重建，那时收据会带绝对值回来。
        /// </summary>
        private static bool UpgradeResolvedPayload(NodeTileDeclaration declaration)
        {
            RingWorld.RingTileDeclarationPayload current =
                RingWorld.RingTileDeclarationPayload.Decode(declaration.ResolvedPayload);
            if (current.Radius?.Number != null)
            {
                return false;   // 已经是解析后的绝对值
            }
            if (string.IsNullOrEmpty(declaration.InstanceId))
            {
                return false;
            }
            RingWorld.RingSurfaceLayer? ring = RingWorld.RingWorldService.FindById(declaration.InstanceId);
            if (ring == null)
            {
                return false;
            }
            declaration.ResolvedPayload = RingWorld.RingTileDeclarationPayload
                .FromParameters(ring.Parameters, current.RadiusMultiplier).Encode();
            return true;
        }

        /// <summary>
        /// 调试动作：**核对**数据体与真实实例（只查，不建不删）。
        /// 判据：全部"一致"= 数据体与实例没跑偏；出现"不一致"= 实例是旧参数（数据体已改）。
        /// </summary>
        [LudeonTK.DebugAction("PFL", "瓦片·核对数据体", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DebugCheckTileInstances()
        {
            if (!Prefs.DevMode || Current.Game == null)
            {
                return;
            }
            var manager = Current.Game.GetComponent<MegastructureManager>();
            if (manager == null)
            {
                return;
            }
            int actor = Faction.OfPlayer != null ? Faction.OfPlayer.loadID : -1;
            int total = 0, same = 0, different = 0, absent = 0, broken = 0;
            foreach (StructureState snapshot in manager.Snapshots)
            {
                if (snapshot?.Nodes == null)
                {
                    continue;
                }
                foreach (NodeState node in snapshot.Nodes)
                {
                    if (node?.Tiles == null)
                    {
                        continue;
                    }
                    foreach (NodeTileDeclaration declaration in node.Tiles)
                    {
                        if (declaration == null || !declaration.Enabled)
                        {
                            continue;
                        }
                        total++;
                        string tileId = NodeTileReconciler.InstanceIdFor(snapshot.Id, node.Id, declaration.Id);
                        FrameworkResult check = NodeTileReconciler.Compare(manager.Tiles, snapshot, node,
                                                                          declaration, actor);
                        if (check.Success)
                        {
                            same++;
                        }
                        else if (check.Code == NodeTileReconciler.InstanceMismatch)
                        {
                            different++;
                            Log.Warning("[PFL Tiles/Data] 不一致（数据体为准）：" + tileId + " → " + check.Detail);
                        }
                        else if (check.Code == NodeTileReconciler.InstanceMissing)
                        {
                            absent++;
                            Log.Message("[PFL Tiles/Data] 未装配：" + tileId);
                        }
                        else
                        {
                            broken++;
                            Log.Warning("[PFL Tiles/Data] 核对失败：" + tileId + " → " + check.Code + ":"
                                        + check.Detail);
                        }
                    }
                }
            }
            Log.Message("[PFL Tiles/Data] 核对完成：声明=" + total + " 一致=" + same + " 不一致=" + different
                        + " 未装配=" + absent + " 失败=" + broken);
        }

        /// <summary>
        /// 调试动作：**按数据体重建**所有对不上的瓦片（销毁 → 按声明重造）。
        ///
        /// 与核对分开的原因：销毁有不可恢复后果（环上已有殖民地/居民），
        /// 所以不放进 tick 对账自动跑，由人点一下才动。
        /// </summary>
        [LudeonTK.DebugAction("PFL", "瓦片·按数据体重建", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DebugRebuildTileInstances()
        {
            if (!Prefs.DevMode || Current.Game == null)
            {
                return;
            }
            var manager = Current.Game.GetComponent<MegastructureManager>();
            if (manager == null)
            {
                return;
            }
            int actor = Faction.OfPlayer != null ? Faction.OfPlayer.loadID : -1;
            int rebuilt = 0, same = 0, failed = 0;
            foreach (StructureState snapshot in manager.Snapshots)
            {
                if (snapshot?.Nodes == null)
                {
                    continue;
                }
                foreach (NodeState node in snapshot.Nodes)
                {
                    if (node?.Tiles == null)
                    {
                        continue;
                    }
                    foreach (NodeTileDeclaration declaration in node.Tiles)
                    {
                        if (declaration == null || !declaration.Enabled)
                        {
                            continue;
                        }
                        string tileId = NodeTileReconciler.InstanceIdFor(snapshot.Id, node.Id, declaration.Id);
                        FrameworkResult check = NodeTileReconciler.Compare(manager.Tiles, snapshot, node,
                                                                          declaration, actor);
                        if (check.Success)
                        {
                            same++;
                            continue;
                        }
                        if (check.Code != NodeTileReconciler.InstanceMismatch
                            && check.Code != NodeTileReconciler.InstanceMissing)
                        {
                            failed++;
                            Log.Warning("[PFL Tiles/Data] 重建前核对失败：" + tileId + " → " + check.Code + ":"
                                        + check.Detail);
                            continue;
                        }
                        FrameworkResult result = NodeTileReconciler.Rebuild(manager.Tiles, snapshot, node,
                                                                           declaration, actor,
                                                                           out TileGeneratorReceipt receipt);
                        if (result.Success)
                        {
                            rebuilt++;
                            Log.Message("[PFL Tiles/Data] 已按数据体重建：" + tileId + " 原因=" + check.Code
                                        + " 差异=" + (check.Detail ?? "") + " 瓦片=" + receipt.TileCount);
                        }
                        else
                        {
                            failed++;
                            Log.Warning("[PFL Tiles/Data] 重建失败：" + tileId + " → " + result.Code + ":"
                                        + result.Detail);
                        }
                    }
                }
            }
            Log.Message("[PFL Tiles/Data] 重建完成：重建=" + rebuilt + " 本来就一致=" + same + " 失败=" + failed);
        }

        /// <summary>声明式环世界的定义名（节点上带 tiles 声明，不走 backend provider）。</summary>
        public const string RingByDeclarationDefinition = "PF_RingWorld_Node";

        /// <summary>
        /// 调试动作（开发者模式 → PFL 菜单）：用"节点声明瓦片"的方式给玩家所在行星建一条环。
        /// 只建实例，不建层；层由 250 tick 的瓦片对账经 RingTileGenerator 生成。
        /// </summary>
        [LudeonTK.DebugAction("PFL", "声明式建环（节点瓦片）", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DebugCreateRingByDeclaration()
        {
            if (!Prefs.DevMode || Current.Game == null || Find.WorldGrid == null)
            {
                return;
            }
            var bodies = Current.Game.GetComponent<CelestialBodyManager>();
            var manager = Current.Game.GetComponent<MegastructureManager>();
            if (bodies == null || manager == null)
            {
                return;
            }
            RimWorld.Planet.PlanetLayer? layer = Find.WorldGrid.Surface;
            int parentBodyId = Launch.GetSurfaceState.GetBodyForLayer(bodies, layer!);
            if (parentBodyId < 0)
            {
                Log.Warning("[PFL RingWorld] 声明式建环：找不到玩家所在行星");
                return;
            }
            string instanceId = "ring-decl-" + parentBodyId;
            FrameworkResult result = manager.CreateRingByDeclaration(instanceId, parentBodyId,
                Faction.OfPlayer != null ? Faction.OfPlayer.loadID : -1);
            Log.Message("[PFL RingWorld] 调试动作·声明式建环：实例=" + instanceId + " 父天体=" + parentBodyId
                        + " 结果=" + (result.Success ? "Ok" : result.Code + ":" + result.Detail));
            // 已生成过就直接跳过去看（层在 250 tick 后由对账生成，第一次点只建实例）
            ViewDeclarationRing(parentBodyId);
        }

        /// <summary>
        /// 调试动作：**进入**声明式环（相机接管，拉近会贴到环面）。
        /// </summary>
        [LudeonTK.DebugAction("PFL", "进入声明式环（相机接管）", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DebugEnterDeclarationRing()
        {
            ShowDeclarationRing(false);
        }

        /// <summary>
        /// 调试动作：**预览**声明式环（自由相机：层照常可见，但镜头不被锁定）。
        /// </summary>
        [LudeonTK.DebugAction("PFL", "预览声明式环（自由相机）", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DebugPreviewDeclarationRing()
        {
            ShowDeclarationRing(true);
        }

        private static void ShowDeclarationRing(bool freeCamera)
        {
            if (!Prefs.DevMode || Current.Game == null || Find.WorldGrid == null)
            {
                return;
            }
            var bodies = Current.Game.GetComponent<CelestialBodyManager>();
            if (bodies == null)
            {
                return;
            }
            RimWorld.Planet.PlanetLayer? layer = Find.WorldGrid.Surface;
            int parentBodyId = Launch.GetSurfaceState.GetBodyForLayer(bodies, layer!);
            SurfaceViewMode.FreeCamera = freeCamera;
            ViewDeclarationRing(parentBodyId);
            Log.Message("[PFL RingWorld] 视觉模式=" + SurfaceViewMode.Name);
        }

        private static void ViewDeclarationRing(int parentBodyId)
        {
            if (parentBodyId < 0)
            {
                return;
            }
            string ringId = NodeTileReconciler.InstanceIdFor("ring-decl-" + parentBodyId, "facility", "ring");
            // "结构被调用时"装配：查看/请求这条环之前先确保它的瓦片已装配（幂等，重复调用无害）
            var manager = Current.Game.GetComponent<MegastructureManager>();
            if (manager != null)
            {
                manager.AssembleTiles("ring-decl-" + parentBodyId);
            }
            RingWorld.RingSurfaceLayer? ring = RingWorld.RingWorldService.FindById(ringId);
            if (ring == null)
            {
                Log.Message("[PFL RingWorld] 声明式环还没生成（" + ringId + "，等瓦片对账跑完 250 tick）");
                return;
            }
            RingWorld.RingWorldColonyService.View(ring);
            Log.Message("[PFL RingWorld] 已切换到声明式环：" + ringId + " 瓦片=" + ring.Tiles.Count);
        }

        /// <summary>
        /// 用"节点声明瓦片"的方式建一条环（T4 改写路径）。
        /// 与旧 `CreateRing` 的区别：这里**不建层**，只建实例；层由 250 tick 的瓦片对账
        /// 经 `RingTileGenerator` 生成 —— 数据与逻辑分开，创建时机可重放。
        /// </summary>
        public FrameworkResult CreateRingByDeclaration(string instanceId, int parentBodyId, int actorFactionId)
        {
            if (string.IsNullOrWhiteSpace(instanceId))
            {
                return FrameworkResult.Reject("InvalidInstanceId");
            }
            var request = new CreateStructureRequest
            {
                OperationId = "ring-declaration/" + instanceId,
                InstanceId = instanceId,
                DefinitionId = RingByDeclarationDefinition,
                OwnerFactionId = actorFactionId
            };
            request.SpatialOverrides["facility"] = new SpatialBinding
            {
                Mode = SpatialMode.BodyAnchored,
                BodyId = parentBodyId
            };
            FrameworkResult created = Create(request);
            Log.Message("[PFL RingWorld] 声明式建环：实例=" + instanceId + " 父天体=" + parentBodyId
                        + " 结果=" + (created.Success ? "Ok" : created.Code)
                        + "（层由瓦片对账生成，等 250 tick）");
            return created;
        }
    }
}
