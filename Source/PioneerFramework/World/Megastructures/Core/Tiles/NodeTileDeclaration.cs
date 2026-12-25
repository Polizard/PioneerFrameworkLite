// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：3e50449
using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 节点声明的一块"瓦片组"（纯数据，逻辑交给专业逻辑块）。
    ///
    /// 设计（2026-11-26 用户定调）：
    /// - 一个节点可以声明**多组**瓦片；每组自己有位姿（相对本节点的距离与旋转）；
    /// - 声明只说"长在哪儿、由谁生成、带什么参数"，**不含生成逻辑**；
    /// - 一组瓦片的数据形态与网格系统同类（格子、邻接、顶点…可能极大），
    ///   所以这里只放 <see cref="Payload"/> 这一个**编码后的数据块**（由生成器自己解释），
    ///   不把庞大数据塞进节点状态，避免存档膨胀与框架耦合；
    /// - 生成由 <see cref="ITileGenerator"/> 完成，靠 <see cref="GeneratorId"/> 对上。
    ///
    /// 现状提醒：我们的 32 面壳**没有瓦片**；目前有瓦片的只有行星表面与 PFL 自带的 ringworld。
    /// 这个类型是给"将来要造地的巨构"用的通用能力，壳不声明任何瓦片。
    /// </summary>
    public sealed class NodeTileDeclaration
    {
        /// <summary>节点内唯一 id（同一节点多组时用它区分）。</summary>
        public string Id { get; set; } = "";

        /// <summary>专业逻辑块的稳定 id（例如 pfl.tilegen.planet / rms.tilegen.ring）。</summary>
        public string GeneratorId { get; set; } = "";

        /// <summary>瓦片相对本节点的距离（米，沿节点局部 +Z / 法向；正 = 远离节点）。</summary>
        public double Distance { get; set; }

        /// <summary>
        /// 瓦片相对本节点的旋转（四元数，逐分量给）。
        ///
        /// 为什么拆成 4 个标量而不是 `RotationData`：RimWorld 的 XML 加载器对 record struct 不可靠，
        /// 拆成标量后 `<rotationX>0</rotationX>` 这种写法一定能加载，且 JSON 也直白。
        /// 默认 (0,0,0,1) = 单位朝向。
        /// </summary>
        public double RotationX { get; set; }
        public double RotationY { get; set; }
        public double RotationZ { get; set; }
        public double RotationW { get; set; } = 1;

        /// <summary>拼成运行期四元数。</summary>
        public RotationData ToRotation() => new RotationData(RotationX, RotationY, RotationZ, RotationW);

        /// <summary>从四元数写回四个分量。</summary>
        public void SetRotation(RotationData rotation)
        {
            RotationX = rotation.X; RotationY = rotation.Y; RotationZ = rotation.Z; RotationW = rotation.W;
        }

        /// <summary>附加数据：生成器自己解释（JSON）。格子系统那种庞大数据放这里。</summary>
        public string Payload { get; set; } = "{}";

        /// <summary>false = 声明保留但不生成（例如被玩家关掉）。</summary>
        public bool Enabled { get; set; } = true;

        /// <summary>
        /// 多层级展示：这组瓦片的实例是不是**一层**，要不要接进世界图层图（可缩进/缩出）。
        ///
        /// 数据开关语义（"要有都有、要没都没"）：true = 生成器必须实现 `ILayerTileGenerator`
        /// 并把这一层接进图层图；false = 完全不碰图层图（连尝试都不做）。
        /// 为什么放在声明而不是框架里写死某一类巨构：多层级是**瓦片的通用能力**，
        /// 环世界、环壳、将来的轨道环/甲板都该能声明，框架不认识"环"这个东西。
        /// </summary>
        public bool LayerView { get; set; }

        // ── 装配记录（写在数据体里，不靠外部层存档头）──
        /// <summary>已装配的实例引用（空 = 未装配）。装配成功由命令写回。</summary>
        public string InstanceId { get; set; } = "";

        /// <summary>装配时实际使用的参数快照（表达式已求值），重载后以它为准重建。</summary>
        public string ResolvedPayload { get; set; } = "";

        /// <summary>装配发生的 tick（0 = 未装配）。</summary>
        public int AssembledAtTick { get; set; }

        // ── 物化记录（追加字段；旧档缺省 = HostLayerId -1 / 空表 = 未记录）──
        // 数据体是唯一真相：生成器物化后的逻辑结果（宿主层、最终 tileId、tag、生成器指纹）写回这里，
        // RMS 登记表/宿主层数组与 pflLayerTiles 只是可从这些字段重建的物化缓存。
        /// <summary>宿主层 PlanetLayer.LayerID（-1 = 未记录/非宿主层产物）。</summary>
        public int HostLayerId { get; set; } = -1;

        /// <summary>宿主层 Def defName（读档诊断/核对用）。</summary>
        public string HostLayerDefName { get; set; } = "";

        /// <summary>本组瓦片在宿主层的最终 tileId（按登记顺序；空表 = 未物化）。</summary>
        public List<int> TileIds { get; set; } = new List<int>();

        /// <summary>本组瓦片在宿主层的度量 tag（空串 = 默认/不适用）。</summary>
        public string Tag { get; set; } = "";

        /// <summary>生成器自解释的物化指纹/版本（如布局版本 + 内容摘要）；空串 = 生成器未提供。</summary>
        public string Materialization { get; set; } = "";

        public bool Assembled => !string.IsNullOrEmpty(InstanceId);

        /// <summary>把朝向归一化（外部数据可能给非单位四元数；零向量退回单位朝向）。</summary>
        public NodeTileDeclaration Normalized()
        {
            double n = Math.Sqrt(RotationX * RotationX + RotationY * RotationY
                                 + RotationZ * RotationZ + RotationW * RotationW);
            if (n > 1e-9 && Math.Abs(n - 1) > 1e-9)
            {
                RotationX /= n; RotationY /= n; RotationZ /= n; RotationW /= n;
            }
            else if (n <= 1e-9)
            {
                RotationX = 0; RotationY = 0; RotationZ = 0; RotationW = 1;
            }
            return this;
        }
    }

    /// <summary>
    /// 声明列表的规范化拷贝：Def → 模板、存档 → 运行时都走这里。
    /// 放在 Core（不引用 Verse），所以能被 Pure.Tests 直接测。
    /// </summary>
    public static class NodeTileDeclarations
    {
        /// <summary>复制并归一化朝向；null / 空项被跳过（老存档没有这一项时得到空表）。</summary>
        public static List<NodeTileDeclaration> Copy(IEnumerable<NodeTileDeclaration>? source)
        {
            var list = new List<NodeTileDeclaration>();
            if (source == null)
            {
                return list;
            }
            foreach (NodeTileDeclaration tile in source)
            {
                if (tile == null)
                {
                    continue;
                }
                list.Add(new NodeTileDeclaration
                {
                    Id = tile.Id ?? "",
                    GeneratorId = tile.GeneratorId ?? "",
                    Distance = tile.Distance,
                    RotationX = tile.RotationX,
                    RotationY = tile.RotationY,
                    RotationZ = tile.RotationZ,
                    RotationW = tile.RotationW,
                    Payload = tile.Payload ?? "{}",
                    Enabled = tile.Enabled,
                    LayerView = tile.LayerView,
                    InstanceId = tile.InstanceId ?? "",
                    ResolvedPayload = tile.ResolvedPayload ?? "",
                    AssembledAtTick = tile.AssembledAtTick,
                    HostLayerId = tile.HostLayerId,
                    HostLayerDefName = tile.HostLayerDefName ?? "",
                    TileIds = tile.TileIds != null ? new List<int>(tile.TileIds) : new List<int>(),
                    Tag = tile.Tag ?? "",
                    Materialization = tile.Materialization ?? ""
                }.Normalized());
            }
            return list;
        }
    }

    /// <summary>
    /// 生成一块瓦片时需要的节点上下文（由对账方提供，生成器只读）。
    ///
    /// 为什么要带 <see cref="ParentBodyId"/>：环/地表这类瓦片挂在**节点所在的天体**上，
    /// 而声明写在 Def XML 里不可能知道运行时是哪颗天体。对账方从节点的空间绑定
    /// （BodyAnchored → BodyId；FrameFixed → 参考帧体）解析后填进来，声明保持纯数据。
    /// </summary>
    public readonly record struct NodeTileContext(NodeAddress Address, string TileInstanceId,
                                                  int ActorFactionId, int ParentBodyId);

    /// <summary>
    /// 专业逻辑块：把节点上的瓦片声明变成真实瓦片实例。
    ///
    /// 为什么单独一层：声明是数据（框架），造地是逻辑（域）；两者靠 GeneratorId 对上，
    /// 这样"行星表面 / 环带 / 将来的外壳甲板"都只是不同生成器 + 不同 Payload，框架不用改。
    /// </summary>
    public interface ITileGenerator
    {
        /// <summary>与声明里的 GeneratorId 对齐。</summary>
        string Id { get; }

        /// <summary>纯校验：声明自洽吗（不建任何东西）。失败给稳定错误码。</summary>
        FrameworkResult Validate(NodeTileDeclaration declaration);

        /// <summary>把声明变成实例；<paramref name="context"/> 给节点地址/父天体/操作者。</summary>
        FrameworkResult Create(NodeTileDeclaration declaration, NodeTileContext context,
                               out TileGeneratorReceipt receipt);

        /// <summary>销毁该声明造出的实例（幂等）。</summary>
        FrameworkResult Destroy(string instanceId, string operationId);

        /// <summary>实例是否还在（供 UI/对账；不建不删）。</summary>
        bool IsAvailable(string instanceId);
    }

    /// <summary>
    /// **可选**扩展口：本生成器产出的实例是"一层"，需要接进世界图层图（多层级展示）。
    ///
    /// 通用的"一节点多层级"能力（用户 2026-11-26）：环世界要能滚轮缩进去/缩出来，
    /// 将来的轨道环、甲板、壳层同样需要。做法是在**框架**里定这个契约，
    /// 具体"哪一层是我的宿主、怎么插"由生成器（域）实现，由声明的 `LayerView` 数据开关。
    ///
    /// 接法由实现方决定，但语义固定（**幂等**，重复调用无害）：
    /// - `LinkLayer`：把实例层插到宿主层外侧 / 建立缩放链接；
    /// - `UnlinkLayer`：撤销链接，恢复到没接过的样子（销毁实例、关掉瓦片时调）。
    /// 宿主层由 `<see cref="NodeTileContext"/>.ParentBodyId` 解析，实现方自己查。
    /// </summary>
    public interface ILayerTileGenerator
    {
        FrameworkResult LinkLayer(NodeTileContext context);
        FrameworkResult UnlinkLayer(string instanceId, string operationId);
    }

    /// <summary>
    /// 生成结果的收据：稳定引用 + 实际产出的瓦片数 + **解析后的参数**（供日志/对账/写回数据体）。
    ///
    /// <see cref="ResolvedPayload"/> 是"数据体是唯一真相"的关键一环：
    /// 声明里的 payload 是**模板**（可能含表达式、可能不指定父天体），
    /// 生成器在造实例时才知道真实值（绝对半径米、解析出的种子、实际父天体），
    /// 这些真实值必须随收据回传给调用方，写进数据体的装配记录里。
    /// 只把参数留在实例自己的存档头（如 `pfRingWorld`）= 违反四分区铁律 5。
    /// 空 = 生成器没有"解析"这一步（直接照声明造），调用方可退化为拷贝 Payload。
    /// </summary>
    public readonly record struct TileGeneratorReceipt(
        string InstanceId,
        int TileCount,
        string? ResolvedPayload = null,
        int HostLayerId = -1,
        string? HostLayerDefName = null,
        IReadOnlyList<int>? TileIds = null,
        string? Tag = null,
        string? Materialization = null);

    /// <summary>
    /// **可选**扩展口：让生成器自己判断"已经存在的实例是否仍然等于声明（数据体）"。
    ///
    /// 为什么是可选接口而不是往 <see cref="ITileGenerator"/> 加成员：
    /// "哪些参数必须一致"是域知识（环看半径/拓扑/种子，地表看别的），框架不许猜。
    /// 不实现 = 只要实例在就算一致（当前默认行为，绝不改变已工作的生成器）。
    ///
    /// 实现约束：<see cref="Compare"/> **必须无副作用**（不建不删不改实例），
    /// 只读实例并算出差异；重建由对账/调用方显式发起。
    /// </summary>
    public interface ITileInstanceComparer
    {
        /// <summary>一致 → Ok；不一致 → Reject(<see cref="NodeTileReconcileCodes.InstanceMismatch"/>, 差异描述)。</summary>
        FrameworkResult Compare(NodeTileDeclaration declaration, NodeTileContext context);
    }

    /// <summary>一致性比较结果（供日志/UI 打印，不用解析字符串）。</summary>
    public readonly record struct TileInstanceComparison(bool Consistent, string Code, string Detail)
    {
        public static TileInstanceComparison Same => new TileInstanceComparison(true, "", "");

        public static TileInstanceComparison Different(string detail)
            => new TileInstanceComparison(false, NodeTileReconcileCodes.InstanceMismatch, detail);

        public static TileInstanceComparison Unavailable(string detail)
            => new TileInstanceComparison(false, NodeTileReconcileCodes.InstanceMissing, detail);
    }
}
