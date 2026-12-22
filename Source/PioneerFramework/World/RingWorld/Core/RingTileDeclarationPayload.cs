using System;

namespace PioneerFramework.RingWorld
{
    /// <summary>
    /// 环面瓦片声明的 Payload（T4）。
    ///
    /// 存在理由：ringworld 的六项关键参数原先**硬编码在旧环专属层（已归档）的 Configure() 里**，
    /// 改造成"声明驱动"时如果漏掉任何一项，行为就会变。这里把它们变成显式数据，
    /// 默认值与改造前的硬编码**逐项一致**（有测试守住）。
    ///
    /// 单位：`RadiusMeters`（来自声明的 Distance）是米；生成器内部再乘
    /// `SpaceConstants.UnitsPerMeter` 交给 PlanetLayer，这一点不要混。
    /// </summary>
    public sealed class RingTileDeclarationPayload
    {
        /// <summary>改造前 `Configure()` 里的常量：殖民地命名键（直接引用 RingParameters，避免两处漂移）。</summary>
        public const string DefaultColonyNameKey = RingParameters.DefaultColonyNameKey;

        /// <summary>改造前 `Configure()` 里的常量：自转轴 (0,-1,0)。</summary>
        public const double DefaultMotionAxisX = 0;
        public const double DefaultMotionAxisY = -1;
        public const double DefaultMotionAxisZ = 0;

        /// <summary>改造前 `Configure()` 里的常量：自转周期 60000 tick。</summary>
        public const int DefaultMotionPeriodTicks = RingParameters.DefaultMotionPeriodTicks;

        /// <summary>改造前 `RegisterPlanetLayer` 的入参。</summary>
        public const int DefaultSubdivisions = RingParameters.DefaultSubdivisions;
        public const float DefaultViewAngle = RingParameters.DefaultViewAngle;

        /// <summary>改造前 `RingCreationDefaults.RadiusMultiplier` 的默认值（两处必须一致）。</summary>
        public const double DefaultRadiusMultiplier = 3.2;

        /// <summary>父天体 id（>=0 指定；-1 = 用节点所在天体，由对账上下文补）。</summary>
        public int ParentBodyId { get; set; } = -1;

        /// <summary>
        /// 环半径倍率（相对父天体半径）：声明里给不出绝对半径（XML 不知道运行时是哪颗天体），
        /// 所以默认按 ringworld 原来的 3.2 倍算；声明的 Distance &gt; 0 时以 Distance 为准（米）。
        /// </summary>
        public double RadiusMultiplier { get; set; } = DefaultRadiusMultiplier;

        /// <summary>世界生成种子。</summary>
        public int Seed { get; set; }

        /// <summary>环向列数（4..4096，由 RingTopology 校验）。</summary>
        public int Columns { get; set; } = 256;

        /// <summary>轴向行数（2..512，由 RingTopology 校验）。</summary>
        public int Rows { get; set; } = 3;

        /// <summary>殖民地命名键。</summary>
        public string ColonyNameKey { get; set; } = DefaultColonyNameKey;

        /// <summary>自转轴（默认 (0,-1,0)，与改造前一致）。</summary>
        public double MotionAxisX { get; set; } = DefaultMotionAxisX;
        public double MotionAxisY { get; set; } = DefaultMotionAxisY;
        public double MotionAxisZ { get; set; } = DefaultMotionAxisZ;

        /// <summary>自转周期（tick）。</summary>
        public int MotionPeriodTicks { get; set; } = DefaultMotionPeriodTicks;

        /// <summary>铺瓦片时是否用父天体轴向姿态（改造前硬编码 true）。</summary>
        public bool ParentAxialPose { get; set; } = true;

        /// <summary>层生成的分细分（改造前 0）。</summary>
        public int Subdivisions { get; set; } = DefaultSubdivisions;

        /// <summary>层视野角（改造前 180）。</summary>
        public float ViewAngle { get; set; } = DefaultViewAngle;

        /// <summary>
        /// 环半径表达式（可选，米）：给了就以它为准（可引用 parent.radius / node.distance 等），
        /// 否则按 RadiusMultiplier × 父天体半径 或声明的 Distance 算。
        /// </summary>
        public Megastructures.TileValue? Radius { get; set; }

        /// <summary>种子表达式（可选）：给了就以它为准，否则用 Seed。</summary>
        public Megastructures.TileValue? SeedExpression { get; set; }

        /// <summary>编码成声明里的 Payload 字符串（JSON）。</summary>
        public string Encode() => Megastructures.MegastructureCodec.Encode(this);

        /// <summary>从声明的 Payload 读；空/坏数据退到默认值（不给"半个环"）。</summary>
        public static RingTileDeclarationPayload Decode(string? payload)
        {
            if (string.IsNullOrWhiteSpace(payload) || payload!.Trim() == "{}")
            {
                return new RingTileDeclarationPayload();
            }
            try
            {
                return Megastructures.MegastructureCodec.Read<RingTileDeclarationPayload>(payload)
                       ?? new RingTileDeclarationPayload();
            }
            catch (Exception)
            {
                return new RingTileDeclarationPayload();
            }
        }

        /// <summary>
        /// 声明 → `RingParameters`：`ringId` 由调用方给（节点/声明合成），
        /// `radiusMeters` 来自声明的 Distance 或半径表达式（米）。
        /// `parentBodyId` 给了就用它（声明里 -1 时由节点上下文解析出的天体），否则用声明自己的。
        ///
        /// 2026-11-26 修：这六项（命名键/自转轴/自转周期/父天体轴向/细分/视野角）原先在 payload 里
        /// 定义、校验、存档，却**没传进 RingParameters**，所以声明写什么都没用（静默等于旧硬编码）。
        /// 现在逐项下传；默认值仍等于改造前的硬编码，所以老数据行为不变。
        /// </summary>
        public RingParameters ToParameters(string ringId, double radiusMeters, int? parentBodyId = null)
            => new RingParameters(ringId, parentBodyId ?? ParentBodyId, Seed, Columns, Rows, radiusMeters,
                RingParameters.CurrentFormat, ColonyNameKey,
                new DVector3(MotionAxisX, MotionAxisY, MotionAxisZ),
                MotionPeriodTicks, ParentAxialPose, Subdivisions, ViewAngle);

        /// <summary>
        /// **解析后参数的逆向**：从已经算好的 `RingParameters` 造一份"没有表达式、全是绝对值"的 payload。
        ///
        /// 用途：装配时写回数据体的 `ResolvedPayload`（"数据体是唯一真相"）。
        /// 声明（模板）里可以是 `{"op":"mul","args":[{"ref":"parent.radius"},3.2]}` 这种随环境变的东西，
        /// 那不是真相；解析后的这份（半径=米、种子=数、父天体=id）才是，重现实例只靠它。
        /// </summary>
        public static RingTileDeclarationPayload FromParameters(RingParameters parameters,
                                                                double radiusMultiplier = DefaultRadiusMultiplier)
        {
            if (parameters == null) throw new ArgumentNullException(nameof(parameters));
            return new RingTileDeclarationPayload
            {
                ParentBodyId = parameters.ParentBodyId,
                Radius = Megastructures.TileValue.FromNumber(parameters.RadiusMeters),
                RadiusMultiplier = radiusMultiplier,
                Seed = parameters.Seed,
                SeedExpression = null,
                Columns = parameters.Columns,
                Rows = parameters.Rows,
                ColonyNameKey = parameters.ColonyNameKey,
                MotionAxisX = parameters.MotionAxis.x,
                MotionAxisY = parameters.MotionAxis.y,
                MotionAxisZ = parameters.MotionAxis.z,
                MotionPeriodTicks = parameters.MotionPeriodTicks,
                ParentAxialPose = parameters.ParentAxialPose,
                Subdivisions = parameters.Subdivisions,
                ViewAngle = parameters.ViewAngle
            };
        }

        /// <summary>声明自洽性：父天体可为 -1（由节点补），环半径必须有限且为正。</summary>
        public bool Validate(double radiusMeters, out string error)
        {
            error = "";
            if (ParentBodyId < -1) { error = "ParentBodyId"; return false; }
            if (!double.IsFinite(RadiusMultiplier) || RadiusMultiplier <= 0)
            {
                error = "RadiusMultiplier";
                return false;
            }
            if (!double.IsFinite(radiusMeters) || radiusMeters < 0 || radiusMeters > 1e12)
            {
                // 0 = "按倍率×父天体半径算"，所以 0 合法；负数/NaN/超大值才非法
                error = "RadiusMeters";
                return false;
            }
            try { _ = new RingTopology(Columns, Rows); }
            catch (ArgumentOutOfRangeException) { error = "Topology"; return false; }
            if (!double.IsFinite(MotionAxisX) || !double.IsFinite(MotionAxisY) || !double.IsFinite(MotionAxisZ))
            {
                error = "MotionAxis";
                return false;
            }
            if (MotionPeriodTicks <= 0) { error = "MotionPeriod"; return false; }
            if (Subdivisions < 0 || !float.IsFinite(ViewAngle) || ViewAngle <= 0f)
            {
                error = "LayerShape";
                return false;
            }
            return true;
        }
    }
}
