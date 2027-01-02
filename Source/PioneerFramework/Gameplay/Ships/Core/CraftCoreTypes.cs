using System;
using System.Collections.Generic;
using System.Numerics;

namespace PioneerFramework.Ships
{
    /// <summary>航天器/设施种类。空域地图里的站、船、运载器和纯 Part 载荷共用同一套设计数据。</summary>
    public enum CraftKind
    {
        Station = 0,
        Ship = 1,
        LaunchVehicle = 2,
        Payload = 3,
        RocketStack = 4
    }

    /// <summary>船籍生命周期。身份本身不随状态改变。</summary>
    public enum CraftState
    {
        Designing = 0,
        UnderConstruction = 1,
        Ready = 2,
        Docked = 3,
        InTransit = 4,
        Landed = 5,
        Destroyed = 6,
        /// <summary>已永久并入其他航天器（身份保留供追溯；甲板/Part 已归入目标，不再独立存在）。</summary>
        Merged = 7
    }

    /// <summary>挂接接口类型。Surface = 动态表面安装面，Socket = 实体安装座，Docking = 对接接口。</summary>
    public enum CraftMountKind
    {
        Surface = 0,
        Socket = 1,
        Docking = 2
    }

    public enum CraftFoldState
    {
        Folded = 0,
        Deployed = 1
    }

    /// <summary>设计校验/放置失败原因。必须能定位到具体 Part 和接口。</summary>
    public enum CraftValidationCode
    {
        Ok = 0,
        MissingPartDef = 1,
        MissingParent = 2,
        ParentCycle = 3,
        MissingInterface = 4,
        InterfaceKindMismatch = 5,
        InterfaceTooSmall = 6,
        RotationNotAllowed = 7,
        FineOffsetOutOfRange = 8,
        FineRotationOutOfRange = 9,
        Collision = 10,
        FoldedCollision = 11,
        DeployedCollision = 12,
        FoldedNotSupported = 13,
        InvalidTransform = 14,
        OutsideHullRegion = 15,
        DeployedClearanceBlocked = 16,
        DuplicateInstanceId = 17
    }

    /// <summary>
    /// <see cref="ShipPartDef"/> 上声明的挂接接口。位置/法线是零件局部坐标（米）：
    /// 局部 +Y = 零件朝外方向，与既有 ShipPartDef 的 boundsY 语义一致。
    /// 子模组可用它声明实体安装座、子接口、接口宽度、允许转角及可微调范围。
    /// </summary>
    public partial class CraftPartInterfaceDef
    {
        public string id = "socket";
        public CraftMountKind kind = CraftMountKind.Surface;

        /// <summary>接口中心（零件局部米）。</summary>
        public float x;
        public float y;
        public float z;

        /// <summary>接口朝外法线（零件局部）；零向量时按 +Y。</summary>
        public float normalX;
        public float normalY = 1f;
        public float normalZ;

        /// <summary>接口面内“上”方向提示（用于确定滚转角零点）；零向量时按法线选一个垂直轴。</summary>
        public float upX;
        public float upY;
        public float upZ;

        /// <summary>接口面宽/高（米），用于校验子件接触面是否装得下。</summary>
        public float width = 2f;
        public float height = 2f;

        /// <summary>是否允许零件在该接口上绕法线滚转（默认 true）。</summary>
        public bool allowRotation = true;

        /// <summary>允许的滚转角（度，相对接口零位）。空 = 由 allowContinuousRotation 决定。</summary>
        public float[] allowedRollDegrees = Array.Empty<float>();

        /// <summary>true = 任意连续滚转角；false 且 allowedRollDegrees 为空 ⇒ 只允许 0°。</summary>
        public bool allowContinuousRotation = true;

        /// <summary>最大微调平移（米）；≤0 用零件/框架默认值。</summary>
        public float fineOffsetMeters;

        /// <summary>最大微调旋转（度）；≤0 用零件/框架默认值。</summary>
        public float fineRotationDegrees;

        /// <summary>折叠状态的零件是否允许挂在此接口。</summary>
        public bool allowFolded = true;

        // ── 对接接口专用（kind == Docking）──
        /// <summary>可伸缩通道最小/最大长度（米）；固定通道填相同值。</summary>
        public float channelMinLength = 0.5f;
        public float channelMaxLength = 8f;

        /// <summary>是否支持可通行对接（共享地图、可原版寻路）；需同时满足甲板共面/格网对齐。</summary>
        public bool supportsTraversable = true;

        /// <summary>是否支持机械对接（各自保留地图、不开放跨图步行）。</summary>
        public bool supportsMechanical = true;

        public bool sharePower;
        public bool shareFuel;
        public bool shareCargo;

        public Vector3 LocalPosition => new(x, y, z);

        public Vector3 Normal
        {
            get
            {
                Vector3 n = new(normalX, normalY, normalZ);
                return n.LengthSquared() > 1e-12f ? Vector3.Normalize(n) : Vector3.UnitY;
            }
        }

        public Vector3 UpHint
        {
            get
            {
                Vector3 u = new(upX, upY, upZ);
                return u.LengthSquared() > 1e-12f ? Vector3.Normalize(u) : Vector3.UnitZ;
            }
        }
    }

    /// <summary>
    /// 自由船体的根 Part 描述。船体本身可以携带一张 Map（mapWidth/mapHeight &gt; 0 且 hasMap），
    /// 也可以是无 Map 的纯 Part 卫星/运载器。外部 Part 通过 hull 接口或其它 Part 子接口挂接。
    /// </summary>
    public sealed partial class CraftHullSpec
    {
        public string instanceId = "hull";
        public string defName = "";
        public Vector3 bounds = new(10f, 4f, 10f);

        /// <summary>内部甲板 Map 尺寸（格，1 格 = 1 米）；0 = 无内部 Map。</summary>
        public int mapWidth;
        public int mapHeight;

        /// <summary>true = 该船体携带可进入的内部 Map；false = 纯 Part 载荷/运载器。</summary>
        public bool hasMap;

        /// <summary>可选显式接口（例如对接端口、安装座）。为空时由表面动态生成安装面。</summary>
        public List<CraftPartInterfaceDef> interfaces = new();

        public bool surfaceMountable = true;
    }

    /// <summary>
    /// 一个零件的挂接实例。位置/旋转相对父 Part 保存，父件或船体包围盒中心变化不会让已装件漂移。
    /// 根件（parentPartId 为空）= 相对船体原点。
    /// </summary>
    public sealed partial class PartPlacement
    {
        public string instanceId = "";
        public string defName = "";

        /// <summary>父 Part 实例 ID；空 = 直接装在船体/设计原点。</summary>
        public string parentPartId = "";

        /// <summary>所选接口 ID；空 = 根件/自由件（仅当 parentPartId 为空）。</summary>
        public string parentInterfaceId = "";

        /// <summary>实际相对位置（父 Part 局部坐标，米）。由挂接姿态 + 微调生成后保持精确。</summary>
        public Vector3 localPosition;

        /// <summary>实际相对旋转（父 Part 局部坐标）。</summary>
        public Quaternion localRotation = Quaternion.Identity;

        /// <summary>相对接口零位的微调平移（父接口/子件局部轴向，米）。</summary>
        public Vector3 fineOffset;

        /// <summary>绕接口法线的选定滚转角（度，接口允许角）。</summary>
        public float rollDegrees;

        /// <summary>在允许角基础上的微调旋转（度）。</summary>
        public float fineRotationDegrees;

        /// <summary>零件当前安装/工作状态；折叠件安装与展开净空分别校验。</summary>
        public CraftFoldState foldState = CraftFoldState.Deployed;

        /// <summary>true = 设计已取消/移除的计划项（预计完工不计入，但历史记录可保留）。</summary>
        public bool cancelled;

        /// <summary>地表整箭/火箭组装沿用的分级元数据（自由船设计可留 0/-1）。</summary>
        public int stageId;
        public int blockId = -1;
        /// <summary>实物结构 HP（0..100；设计草稿默认 100；独立成品/分离后按真实部件回写）。</summary>
        public float hp = 100f;
        /// <summary>维护值（0..1，与 SpacePart.condition 同口径）。</summary>
        public float condition = 1f;
        /// <summary>是否已损毁（终态；分离/战斗后按真实部件回写）。</summary>
        public bool isDestroyed;

        public bool IsRoot => string.IsNullOrEmpty(parentPartId);
    }

    /// <summary>自由船体甲板轮廓（本地格坐标），只用于预览/定位；真实甲板归属以地图 CraftRegistry 为准。</summary>
    public sealed partial class CraftHullCell
    {
        public int x;
        public int z;

        public CraftHullCell() { }
        public CraftHullCell(int x, int z) { this.x = x; this.z = z; }
    }

    /// <summary>
    /// 装配设计文档：可独立保存草稿、可校验、可提交为施工/制造订单。
    /// 不直接包含地图坐标（设计器/施工/完工/太空实体共用相对变换，具体地图由订单和船籍决定）。
    /// </summary>
    public sealed partial class CraftDesign
    {
        public string designId = "";
        public string name = "";
        public CraftKind kind = CraftKind.Ship;
        public CraftHullSpec hull = new();
        public List<PartPlacement> parts = new();
        public List<CraftHullCell> hullCells = new();

        /// <summary>草稿修订号；提交订单时记录，用于判断设计是否在施工中被改动。</summary>
        public int revision;
        public bool isCommitted;

        public IEnumerable<PartPlacement> ActiveParts
        {
            get
            {
                for (int i = 0; i < parts.Count; i++)
                    if (parts[i] != null && !parts[i].cancelled) yield return parts[i];
            }
        }

        public PartPlacement? FindPart(string instanceId)
        {
            if (string.IsNullOrEmpty(instanceId)) return null;
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] != null && parts[i].instanceId == instanceId) return parts[i];
            return null;
        }

        public PartPlacement? FindByDef(string defName)
        {
            for (int i = 0; i < parts.Count; i++)
                if (parts[i] != null && !parts[i].cancelled && parts[i].defName == defName) return parts[i];
            return null;
        }
    }

    /// <summary>校验/放置问题：必须带 partId、接口或碰撞对象，UI 才能在相关对象附近说明原因。</summary>
    public sealed class CraftValidationIssue
    {
        public CraftValidationCode code;
        public string partId = "";
        public string otherPartId = "";
        public string interfaceId = "";
        public string message = "";
        public Vector3 worldPosition;

        /// <summary>true = 仅影响展开净空（收拢仍可安装）；false = 影响安装/挂接本身。</summary>
        public bool deployedOnly;
    }

    public sealed class CraftValidationReport
    {
        public List<CraftValidationIssue> issues = new();

        public bool IsValid => issues.Count == 0;

        public IEnumerable<CraftValidationIssue> IssuesFor(string partId)
        {
            for (int i = 0; i < issues.Count; i++)
                if (issues[i].partId == partId) yield return issues[i];
        }
    }

    /// <summary>单件放置报告：收拢可装、展开可行分别给出结论，UI 据此分别反馈。</summary>
    public sealed class PartPlacementReport
    {
        public bool mountValid;
        public bool foldedValid;
        public bool deployedValid;
        public List<CraftValidationIssue> issues = new();

        public bool CanInstall => mountValid && foldedValid;
        public bool FullyValid => mountValid && foldedValid && deployedValid;
        public bool HasDeployedBlocker => mountValid && foldedValid && !deployedValid;
    }

    /// <summary>自动归属的输入上下文，纯规则用。</summary>
    public enum OwnershipSituation
    {
        BlueprintPlaced = 0,
        TerrainChanged = 1,
        FacilityPlaced = 2,
        BlueprintCancelled = 3,
        FrameCancelled = 4,
        CellRemoved = 5,
        RegionChanged = 6,
        PauseOrResume = 7,
        ConnectivityChanged = 8,
        StationInitialize = 9
    }

    public enum OwnershipTarget
    {
        Station = 0,
        Craft = 1,
        None = 2
    }

    /// <summary>舰船地图共享方案。</summary>
    public enum DockingMapMode
    {
        /// <summary>各保留原地图（机械对接，不共享步行）。</summary>
        SeparateMaps = 0,
        /// <summary>保留空间站/主船原 Map，只把来船迁入（可通行对接优先）。</summary>
        ReuseExistingMap = 1,
        /// <summary>两船现有图都放不下时，生成按实际甲板/通道确定的联合 Map。</summary>
        NewJointMap = 2
    }

    /// <summary>局部坐标辅助：核心几何统一用米、右手系；运行时再转到 Unity/DVector。</summary>
    public static class ShipMath
    {
        public const float Epsilon = 1e-4f;
        public const float DefaultGapMeters = 0.02f;
        public const float DefaultFineOffsetMeters = 0.25f;
        public const float DefaultFineRotationDegrees = 15f;

        public static Vector3 SafeNormalize(Vector3 v, Vector3 fallback)
        {
            float len2 = v.LengthSquared();
            return len2 > 1e-12f ? v / MathF.Sqrt(len2) : fallback;
        }

        public static Quaternion SafeNormalize(Quaternion q)
        {
            float len = MathF.Sqrt(q.X * q.X + q.Y * q.Y + q.Z * q.Z + q.W * q.W);
            return len > 1e-8f ? new Quaternion(q.X / len, q.Y / len, q.Z / len, q.W / len) : Quaternion.Identity;
        }

        public static Vector3 Rotate(Vector3 v, Quaternion q)
        {
            Vector3 u = new(q.X, q.Y, q.Z);
            float s = q.W;
            Vector3 t = 2f * Vector3.Cross(u, v);
            return v + s * t + Vector3.Cross(u, t);
        }

        public static Quaternion FromBasis(Vector3 right, Vector3 up, Vector3 forward)
        {
            // System.Numerics 的四元数从行主序旋转矩阵构造：列 = 局部轴在世界中的方向。
            var m = new Matrix4x4(
                right.X, right.Y, right.Z, 0f,
                up.X, up.Y, up.Z, 0f,
                forward.X, forward.Y, forward.Z, 0f,
                0f, 0f, 0f, 1f);
            return SafeNormalize(Quaternion.CreateFromRotationMatrix(m));
        }

        public static Quaternion RollAroundLocalY(float degrees)
            => Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180f);

        public static void OrthonormalBasis(Vector3 normal, Vector3 upHint, out Vector3 right, out Vector3 up, out Vector3 forward)
        {
            forward = SafeNormalize(normal, Vector3.UnitY);
            Vector3 t = upHint - forward * Vector3.Dot(upHint, forward);
            if (t.LengthSquared() < 1e-8f)
            {
                t = Vector3.Cross(forward, MathF.Abs(forward.Y) < 0.9f ? Vector3.UnitY : Vector3.UnitX);
            }
            t = SafeNormalize(t, Vector3.UnitZ);
            right = SafeNormalize(Vector3.Cross(forward, t), Vector3.UnitX);
            up = SafeNormalize(Vector3.Cross(right, forward), Vector3.UnitY);
        }
    }
}
