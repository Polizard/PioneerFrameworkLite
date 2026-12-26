// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：f4cc081
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PioneerFramework.Megastructures
{
    public enum StructureLifecycle { Created, Active, Suspended, Decommissioning, Retired }
    public enum StructureCommandKind { Activate, Suspend, BeginRetirement, FinishRetirement, ChangeOwner, BindNode, SetNodeEnabled, AddCapability, Connect, Disconnect, Maneuver, AddNode, RemoveNode, AttachBackend, SupplyWork, SetCapabilityEnabled, UpdateCapability, SetCombatEnabled, SetAccessPolicy, SetNodeTiles, SetNodeBasic, SetNodeRequirements, SetNodeFunctions }
    public enum SpatialMode { FrameFixed, BodyAnchored, PhysicalGroup, NodeRelative, Custom, TileAnchored }
    public enum BindingOwnership { Borrowed, Owned, Projection }
    public readonly record struct NodeAddress(string InstanceId, string NodeId);
    public sealed record FrameworkResult(bool Success, string Code, string Detail="", string InstanceId="", long Revision=0)
    {
        public static FrameworkResult Ok(string id="",long revision=0)=>new(true,"Ok","",id,revision);
        public static FrameworkResult Reject(string code,string detail="")=>new(false,code,detail);
    }
    public sealed class StructureDefinition
    {
        public string BackendProviderId { get; set; }="";
        public StructureAccessPolicy Access { get; set; }=new();
        public string Id { get; set; }="";
        public List<NodeTemplate> Nodes { get; set; }=new();
        public List<NodeConnection> Connections { get; set; }=new();
        public List<CapabilityState> Capabilities { get; set; }=new();
    }
public sealed class NodeTemplate
{
        public StructureAccessPolicy Access { get; set; }=new();
        public string Id { get; set; }="";
        public SpatialBinding Spatial { get; set; }=new();
        public List<CapabilityState> Capabilities { get; set; }=new();
        /// <summary>节点声明的瓦片组（Def → 模板 → 运行状态）。</summary>
        public List<NodeTileDeclaration> Tiles { get; set; }=new();
        /// <summary>基础玩法数据（模板默认值；模板只读，实例可覆盖）。</summary>
        public NodeBasicData Basic { get; set; }=new();
        /// <summary>前提槽（通用接口；模板默认，实例可覆盖）。</summary>
        public List<NodeRequirement> Requirements { get; set; }=new();
        /// <summary>功能槽（通用接口；实例触发时执行）。</summary>
public List<NodeFunction> Functions { get; set; }=new();
/// <summary>节点物理体定义（RMS 2026-12-26）：缺省 IsPhysicsBody=false = 旧硬定位兼容路径。</summary>
public PhysicsBodyData Physics { get; set; }=new();
}
    public sealed class SpatialBinding
    {
        public SpatialMode Mode { get; set; }
        public int FrameId { get; set; }=-1;
        public int BodyId { get; set; }=-1;
        public int GroupId { get; set; }=-1;
        public NodeAddress Parent { get; set; }
        public DVector3 Offset { get; set; }
        public DVector3 Velocity { get; set; }
        public DVector3 AngularVelocity { get; set; }
        public RotationData Rotation { get; set; }=RotationData.Identity;
        public BindingOwnership Ownership { get; set; }=BindingOwnership.Borrowed;
        public double Epoch { get; set; }
        public string ProviderId { get; set; }="";
        public string ProviderPayload { get; set; }="{}";
        /// <summary>
        /// 瓦片锚（2026-11-29 用户定：父级可以是一块瓦片）：模式为 <see cref="SpatialMode.TileAnchored"/> 时，
        /// 这两个字段就是那块瓦片 —— `LayerId` 是哪一层（行星层 / 人工表面层，任何层都行），
        /// `TileId` 是该层里的格号。缺省 -1 = 没有锚（旧档/旧实例天然 -1，读作"未声明"）。
        /// </summary>
        public int LayerId { get; set; }=-1;
        public int TileId { get; set; }=-1;
    }
    public sealed class BackendBinding
    {
        public int LinkedEntityId { get; set; }=-1;
        public string Kind { get; set; }="";
        public string Id { get; set; }="";
        public BindingOwnership Ownership { get; set; }
    }
    public sealed class CapabilityState
    {
        public string Id { get; set; }="";
        public string HandlerId { get; set; }="";
        public int Version { get; set; }=1;
        public string Payload { get; set; }="{}";
        public long LastTick { get; set; }
        public bool Enabled { get; set; }=true;
        public string BlockedReason { get; set; }="";
    }
public sealed class NodeState
{
        public StructureAccessPolicy Access { get; set; }=new();
        public string Id { get; set; }="";
        public bool Enabled { get; set; }=true;
        public string BlockedReason { get; set; }="";
        public SpatialBinding Spatial { get; set; }=new();
        public List<BackendBinding> Bindings { get; set; }=new();
        public List<CapabilityState> Capabilities { get; set; }=new();
        /// <summary>节点声明的瓦片组（纯数据，逻辑在 ITileGenerator）。老存档缺这一项 = 空表。</summary>
        public List<NodeTileDeclaration> Tiles { get; set; }=new();
        /// <summary>基础玩法数据（插桩；老存档缺 = 空对象）。</summary>
        public NodeBasicData Basic { get; set; }=new();
        /// <summary>前提槽（实例侧数据体）。</summary>
        public List<NodeRequirement> Requirements { get; set; }=new();
        /// <summary>功能槽（实例侧数据体）。</summary>
public List<NodeFunction> Functions { get; set; }=new();
/// <summary>节点物理体运行/定义数据（老存档缺项 = 默认 IsPhysicsBody=false）。</summary>
public PhysicsBodyData Physics { get; set; }=new();
}
    public sealed class StructureState
    {
        public StructureAccessPolicy Access { get; set; }=new();
        public string Id { get; set; }="";
        public string DefinitionId { get; set; }="";
        public int OwnerFactionId { get; set; }=-1;
        public long Revision { get; set; }
        public StructureLifecycle Lifecycle { get; set; }
        public string BlockedReason { get; set; }="";
        public List<NodeState> Nodes { get; set; }=new();
        public List<CapabilityState> Capabilities { get; set; }=new();
        public List<NodeConnection> Connections { get; set; }=new();
        /// <summary>
        /// 实例进度数据体（schema §15，2026-11-28 用户定）：`prog`。
        /// **进度只有这一份真相**——建筑/节点的 done/total/stage 都在这里，UI 只读，
        /// Fulfillment 来源通过 <see cref="StructureProgress"/> 写。JSON 末尾追加，缺键 = 空对象。
        /// </summary>
        [JsonPropertyName("prog")] public StructureProgressData Progress { get; set; }=new();
    }
    /// <summary>
    /// 实例进度数据体（schema §15.2）：`prog`。缺键 = 空（旧档/旧实例天然空，不需要迁移代码里的副本）。
    /// 该类型是纯数据，不含任何完成判定/玩家分支（§15.5：归属是标签、进度是数据、完成判定是策略）。
    /// </summary>
    public sealed class StructureProgressData
    {
        /// <summary>节点级（巨构级）进度：key = 节点 key（例：`panel12`）。</summary>
        [JsonPropertyName("nodes")] public Dictionary<string,NodeProgressState> Nodes { get; set; }=new();
        /// <summary>建筑级进度：id 在实例内稳定（由写入方生成），node = 所属节点 key。</summary>
        [JsonPropertyName("blds")] public List<BuildingProgressState> Blds { get; set; }=new();
    }
    /// <summary>节点级进度（schema §15.2）：stage = 0 未建 / 1 在建 / 2 完好 / 3 损毁…（框架不解释阶段语义）。</summary>
    public sealed class NodeProgressState
    {
        [JsonPropertyName("stage")] public int Stage { get; set; }
        [JsonPropertyName("done")] public double Done { get; set; }
        [JsonPropertyName("total")] public double Total { get; set; }
        /// <summary>写入时的游戏 tick（scheduled 来源续算与审计用）。</summary>
        [JsonPropertyName("at")] public int At { get; set; }
    }
    /// <summary>建筑级进度（schema §15.2）：done/total = 工作点数（与旧 FacePlan.workDone/workTotal 同语义）。</summary>
    public sealed class BuildingProgressState
    {
        [JsonPropertyName("id")] public string Id { get; set; }="";
        [JsonPropertyName("node")] public string Node { get; set; }="";
        [JsonPropertyName("def")] public string Def { get; set; }="";
        [JsonPropertyName("done")] public double Done { get; set; }
        [JsonPropertyName("total")] public double Total { get; set; }
        [JsonPropertyName("at")] public int At { get; set; }
    }
    public sealed class NodeConnection
    {
        public string Id { get; set; }="";
        public string SourceNode { get; set; }="";
        public string TargetNode { get; set; }="";
        public string ResourceId { get; set; }="";
        public double CapacityPerStep { get; set; }
        public bool Enabled { get; set; }=true;
    }
    public sealed class CreateStructureRequest
    {
        public string OperationId { get; set; }="";
        public string InstanceId { get; set; }="";
        public string DefinitionId { get; set; }="";
        public int OwnerFactionId { get; set; }=-1;
        public Dictionary<string,SpatialBinding> SpatialOverrides { get; set; }=new();
    }
    public sealed class StructureCommand
    {
        public StructureAccessPolicy? Access { get; set; }
        public string OperationId { get; set; }="";
        public string InstanceId { get; set; }="";
        public string NodeId { get; set; }="";
        public StructureCommandKind Kind { get; set; }
        public int ActorFactionId { get; set; }=-1;
        public long ExpectedRevision { get; set; }=-1;
        public int NewOwnerFactionId { get; set; }=-1;
        public bool Enabled { get; set; }=true;
        public SpatialBinding? Spatial { get; set; }
        public CapabilityState? Capability { get; set; }
        public NodeConnection? Connection { get; set; }
        public string ConnectionId { get; set; }="";
        public DVector3 DeltaV { get; set; }
        public NodeTemplate? NodeTemplate { get; set; }
        public BackendBinding? Backend { get; set; }
        public string CapabilityId { get; set; }="";
        public decimal WorkAmount { get; set; }
        /// <summary>SetNodeTiles：要写回的节点瓦片声明（含装配记录）。</summary>
        public List<NodeTileDeclaration>? Tiles { get; set; }
        public NodeBasicData? Basic { get; set; }
        public List<NodeRequirement>? Requirements { get; set; }
        public List<NodeFunction>? Functions { get; set; }
    }
    public sealed class OperationReceipt
    {
        public string Id { get; set; }="";
        public string Fingerprint { get; set; }="";
        public FrameworkResult? Result { get; set; }
    }
    public sealed class FrameworkDocument
    {
        public BackendDocument Backends { get; set; }=new();
        public List<StructureMapSiteState> MapSites { get; set; }=new();
        public List<SurfaceBindingState> Surfaces { get; set; }=new();
        public int SchemaVersion { get; set; }=1;
        public List<StructureState> Instances { get; set; }=new();
        public List<OperationReceipt> Operations { get; set; }=new();
        public ResourceDocument Resources { get; set; }=new();
        public TransportDocument Transport { get; set; }=new();
    }
    public sealed record StructureEvent(string InstanceId,string Kind,long Revision);
}
