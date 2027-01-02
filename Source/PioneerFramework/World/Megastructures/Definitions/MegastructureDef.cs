// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：b2cc308
using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace PioneerFramework.Megastructures
{
    public sealed class MegastructureDef:Def
    {
        public List<MegastructureNodeConfig> nodes=new();
        public bool referenceOnly;
        public string backendProviderId="";
        public MegastructureBackendProperties? backendProperties;
        public List<MegastructureCapabilityConfig> capabilities=new();
        public AccessPolicyConfig access=new();
        public List<NodeConnectionConfig> connections=new();
        public StructureDefinition ToDefinition()=>new() {Id=defName,BackendProviderId=backendProviderId,Access=access.ToPolicy(),Nodes=nodes.Select(n=>n.ToTemplate()).ToList(),Connections=connections.Select(c=>c.ToConnection()).ToList(),Capabilities=capabilities.Select(c=>c.ToState()).ToList()};
        public override IEnumerable<string> ConfigErrors()
        {
            foreach(string error in base.ConfigErrors())yield return error;
            if(nodes.Count==0)yield return "A megastructure requires at least one node.";
            if(nodes.Any(n=>string.IsNullOrWhiteSpace(n.key))||nodes.Select(n=>n.key).Distinct().Count()!=nodes.Count)yield return "Node keys must be nonempty and unique.";
            // 实例级与节点级同一套规则：key/handlerId 都不能空（原来只查节点级，实例级漏了）
            foreach(var capability in capabilities.Concat(nodes.SelectMany(n=>n.capabilities)))
                if(string.IsNullOrWhiteSpace(capability.key)||string.IsNullOrWhiteSpace(capability.handlerId))yield return "Capabilities require stable keys and handler IDs.";
            // 行为体 Id 与 AddNode 的规则一致：非空、不含 '/'（'/' 是路径分隔符，含了会伪造路径）
            foreach(var node in nodes)
                foreach(string handlerId in node.handlers)
                    if(string.IsNullOrWhiteSpace(handlerId)||handlerId.IndexOf('/')>=0)
                        yield return "Node " + node.key + " has an invalid handler id: \"" + handlerId + "\" (must be non-empty and must not contain '/').";
            // 结构种类校验：地面巨构必须声明瓦片宿主；轨道巨构不得声明
            foreach(var node in nodes)
            {
                string kindError;
                if(!StructureKindRules.Validate(node.structureKind,node.hostKind,out kindError))
                    yield return "Node " + node.key + " has invalid structure kind: " + kindError;
                string genError;
                if(!TileGenRules.Validate(node.structureKind,node.hostKind,node.tileGenKind,out genError))
                    yield return "Node " + node.key + " has invalid tile generation: " + genError;
                // 瓦片锚自洽（2026-11-29 用户定：地面巨构=父级是瓦片，且只有根节点能这么声明）
                string anchorError;
                if(!TileAnchorRules.ValidateDeclaration(node.structureKind,node.spatialMode,node.parentNode,out anchorError))
                    yield return "Node " + node.key + " has invalid tile anchor declaration: " + anchorError;
                // 瓦片声明（0..N）：id 非空且节点内唯一、生成器 id 非空。生成器是否存在要到运行时查注册表。
                if(node.tiles!=null)
                {
                    if(node.tiles.Any(t=>t==null||string.IsNullOrWhiteSpace(t.id)||string.IsNullOrWhiteSpace(t.generatorId)))
                        yield return "Node " + node.key + " has tile declarations without id or generator id.";
                    var ids=node.tiles.Where(t=>t!=null).Select(t=>t.id).ToList();
                    if(ids.Distinct().Count()!=ids.Count)
                        yield return "Node " + node.key + " has duplicate tile declaration ids.";
                }
            }
        }
    }
    public abstract class MegastructureBackendProperties
    {
        public abstract string Encode();
    }

    /// <summary>
    /// Def 里的瓦片声明（**配置类**，全部用 public 字段）。
    ///
    /// 为什么不能直接用运行期类型 `NodeTileDeclaration`：RimWorld 的 XML 加载器按**字段**匹配，
    /// 不认 `{ get; set; }` 属性——直接放属性类会报
    /// "&lt;li&gt; doesn't correspond to any field in type ..."（2026-11-26 实机踩到）。
    /// 这与 `MegastructureCapabilityConfig → CapabilityState` 是同一套做法。
    /// </summary>
    /// <summary>Def 里的基础玩法数据（public 字段，XML 可加载；插桩）。</summary>
    public sealed class NodeBasicConfig
    {
        public string megaId = "";
        public decimal workAmount;
        public float maxHp;
        public List<ResourceAmount> resources = new List<ResourceAmount>();

        public NodeBasicData ToData() => new NodeBasicData
        {
            MegaId = megaId ?? "",
            WorkAmount = workAmount,
            MaxHp = maxHp,
            Resources = resources == null ? new List<ResourceAmount>() : new List<ResourceAmount>(resources)
        };
    }

    /// <summary>Def 里的槽配置（public 字段，XML 可加载）：前提与功能用同一形状。</summary>
    public sealed class NodeSlotConfig
    {
        public string id = "";
        public string kind = "";
        public string payload = "{}";
        public bool enabled = true;

        public NodeRequirement ToRequirement() => new NodeRequirement
        {
            Id = id ?? "", Kind = kind ?? "", Payload = payload ?? "{}", Enabled = enabled
        };

        public NodeFunction ToFunction() => new NodeFunction
        {
            Id = id ?? "", Kind = kind ?? "", Payload = payload ?? "{}", Enabled = enabled
        };
    }

    public sealed class NodeTileConfig
    {
        public string id = "";
        public string generatorId = "";
        public double distance;
        public double rotationX;
        public double rotationY;
        public double rotationZ;
        public double rotationW = 1;
        public string payload = "{}";
        public bool enabled = true;
        /// <summary>多层级展示：这组瓦片是不是"一层"，要不要接进世界图层图（见 NodeTileDeclaration.LayerView）。</summary>
        public bool layerView;

        public NodeTileDeclaration ToDeclaration() => new NodeTileDeclaration
        {
            Id = id ?? "",
            GeneratorId = generatorId ?? "",
            Distance = distance,
            RotationX = rotationX,
            RotationY = rotationY,
            RotationZ = rotationZ,
            RotationW = rotationW,
            Payload = payload ?? "{}",
            Enabled = enabled,
            LayerView = layerView
        }.Normalized();
    }
    public sealed class MegastructureNodeConfig
    {
        public string key="node";
        public SpatialMode spatialMode;
        // 2026-11 收回主线：结构种类 + 瓦片宿主（地面巨构用；轨道巨构保持 None）
        public StructureKind structureKind=StructureKind.Orbital;
        public TileHostKind hostKind=TileHostKind.None;
        // 2026-11-26：节点声明"我负责生成瓦片"；None = 不生成（绝大多数节点）
        public TileGenKind tileGenKind=TileGenKind.None;
        public int bodyId=-1;
        public int frameId=-1;
        public string parentNode="";
        public Vector3Data offset=new();
        /// <summary>
        /// 这个节点挂了哪些**行为体**（`IMegaHandler` 的 Id，如 "modid.用途"）。
        ///
        /// 与 <see cref="capabilities"/> 的分工（用户 2026-11-24 口述）：节点 = XML 数据
        /// + 复杂数据体（capability / aspect）+ **可选的 C# 复杂行为体**。
        /// 纯数据能表达的（产能/库存/配方）走 capability；确实需要代码的（造船/投射/供料）走行为体。
        /// 空 = 纯数据节点（合法，绝大多数节点都空）。
        /// </summary>
        public List<string> handlers=new();
        public List<MegastructureCapabilityConfig> capabilities=new();
        /// <summary>
        /// 节点声明的瓦片组（0..N）：只描述"瓦片相对本节点的距离与旋转 + 生成器 id + 附加数据"，
        /// 生成交给 <see cref="ITileGenerator"/>。我们的 32 面壳没有瓦片，故为空。
        /// </summary>
        /// <summary>
        /// 节点声明的瓦片组（0..N，**配置类**：public 字段才能被 XML 加载）。
        /// 只描述"瓦片相对本节点的距离与旋转 + 生成器 id + 附加数据"，生成交给 <see cref="ITileGenerator"/>。
        /// 我们的 32 面壳没有瓦片，故为空。
        /// </summary>
        public List<NodeTileConfig> tiles=new();
        /// <summary>基础玩法数据（XML 侧；插桩，模板只读）。</summary>
        public NodeBasicConfig basic=new();
        /// <summary>前提槽（XML 侧；模板默认，实例可覆盖）。</summary>
        public List<NodeSlotConfig> requirements=new();
        /// <summary>功能槽（XML 侧）。</summary>
        public List<NodeSlotConfig> functions=new();
        public AccessPolicyConfig access=new();
        public NodeTemplate ToTemplate()=>new() {Id=key,Access=access.ToPolicy(),Spatial=new SpatialBinding {Mode=spatialMode,BodyId=bodyId,FrameId=frameId,Parent=new("",parentNode),Offset=offset.ToVector()},Capabilities=capabilities.Select(c=>c.ToState()).ToList(),Tiles=tiles==null?new List<NodeTileDeclaration>():tiles.Where(t=>t!=null).Select(t=>t.ToDeclaration()).ToList(),Basic=basic==null?new NodeBasicData():basic.ToData(),Requirements=requirements==null?new List<NodeRequirement>():requirements.Where(s=>s!=null).Select(s=>s.ToRequirement()).ToList(),Functions=functions==null?new List<NodeFunction>():functions.Where(s=>s!=null).Select(s=>s.ToFunction()).ToList()};
    }
    public sealed class AccessPolicyConfig
    {
        public bool inherit=true;public List<PermissionGrantConfig> grants=new();
        public StructureAccessPolicy ToPolicy()=>new() {Inherit=inherit,Grants=grants.Select(g=>new PermissionGrant {FactionId=g.factionId,Permissions=g.permissions.ToList()}).ToList()};
    }
    public sealed class PermissionGrantConfig {public int factionId=-1;public List<StructurePermission> permissions=new();}
    public sealed class NodeConnectionConfig
    {
        public string key="";public string sourceNode="";public string targetNode="";public string resourceId="";public double capacityPerStep=1;
        public NodeConnection ToConnection()=>new() {Id=key,SourceNode=sourceNode,TargetNode=targetNode,ResourceId=resourceId,CapacityPerStep=capacityPerStep};
    }
    public sealed class Vector3Data
    {public double x;public double y;public double z;public DVector3 ToVector()=>new(x,y,z);}
    public sealed class MegastructureCapabilityConfig
    {
        public string key="";
        public string handlerId="";
        public int version=1;
        public string payload="{}";
        public MegastructureCapabilityProperties? properties;
        public CapabilityState ToState()=>new() {Id=key,HandlerId=handlerId,Version=version,Payload=properties?.Encode()??payload};
    }
    public abstract class MegastructureCapabilityProperties {public abstract string Encode();}
    public sealed class StorageCapabilityProperties:MegastructureCapabilityProperties
    {
        public List<ResourceSpecificationConfig> resources=new();
        public override string Encode()=>MegastructureCodec.Encode(new StorageCapabilityData {Resources=resources.Select(r=>new ResourceSpecification {Id=r.resourceId,Unit=r.unit,IsItem=r.isItem,Capacity=r.capacity,Initial=r.initial}).ToList()});
    }
    public sealed class ResourceSpecificationConfig
    {public string resourceId="";public string unit="";public bool isItem;public int capacity;public int initial;}
    /// <summary>配方单边（一进或一出）。XML 里写 int，落到 payload 时按 decimal。</summary>
    public sealed class RecipeAmountConfig
    {public string resourceId="";public int amount;}
    /// <summary>
    /// 生产/维护能力（handlerId = pfl.production / pfl.upkeep）的 XML 声明。
    /// 与 `StorageCapabilityProperties` 同一套做法：值全在数据里，代码只认 handlerId。
    /// StoreCapabilityId 是**同一个节点上**的仓储能力 key（默认 storage）。
    /// </summary>
    public sealed class ProductionCapabilityProperties:MegastructureCapabilityProperties
    {
        public string storeCapabilityId="storage";
        public int periodTicks=60000;
        public List<RecipeAmountConfig> inputs=new();
        public List<RecipeAmountConfig> outputs=new();
        public override string Encode()=>MegastructureCodec.Encode(new ProductionCapabilityData
        {
            StoreCapabilityId=storeCapabilityId,
            PeriodTicks=periodTicks,
            Inputs=inputs.Select(r=>new RecipeAmount {ResourceId=r.resourceId,Amount=r.amount}).ToList(),
            Outputs=outputs.Select(r=>new RecipeAmount {ResourceId=r.resourceId,Amount=r.amount}).ToList()
        });
    }
    public static class MegastructureRegistry
    {
        public static MegastructureCapabilityRegistry Capabilities { get; }=Create();
        private static readonly Dictionary<string,Func<ISpatialBindingProvider>> spatialFactories=new(StringComparer.Ordinal);
        private static readonly Dictionary<string,Func<IStructureBackendProvider>> backendFactories=new(StringComparer.Ordinal);
        internal static IEnumerable<Func<IStructureBackendProvider>> BackendFactories=>backendFactories.Values;
        public static FrameworkResult RegisterBackendProvider(string id,Func<IStructureBackendProvider> factory)
        {
            if(Capabilities.IsSealed)return FrameworkResult.Reject("RegistrySealed");
            if(string.IsNullOrWhiteSpace(id)||factory==null)return FrameworkResult.Reject("InvalidBackendProvider");
            return backendFactories.TryAdd(id,factory)?FrameworkResult.Ok():FrameworkResult.Reject("DuplicateBackendProvider");
        }
        internal static IEnumerable<Func<ISpatialBindingProvider>> SpatialFactories=>spatialFactories.Values;
        private static MegastructureCapabilityRegistry Create(){var result=new MegastructureCapabilityRegistry();StandardCapabilities.Register(result);SurfaceModules.Register(result);return result;}
        public static FrameworkResult RegisterCapability(CapabilityDescriptor descriptor)=>Capabilities.Register(descriptor);
        public static FrameworkResult RegisterSpatialProvider(string id,Func<ISpatialBindingProvider> factory)
        {
            if(Capabilities.IsSealed)return FrameworkResult.Reject("RegistrySealed");
            if(string.IsNullOrWhiteSpace(id)||factory==null)return FrameworkResult.Reject("InvalidSpatialProvider");
            return spatialFactories.TryAdd(id,factory)?FrameworkResult.Ok():FrameworkResult.Reject("DuplicateSpatialProvider");
        }
    }
}
