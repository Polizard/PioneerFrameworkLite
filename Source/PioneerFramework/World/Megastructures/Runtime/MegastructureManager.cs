// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：a96812f
using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace PioneerFramework.Megastructures
{
    public sealed partial class MegastructureManager:GameComponent,IServiceProvider,IMegastructureService
    {
        private MegastructureRuntime runtime=new();
        private string payload="";
        private bool initialized;
        private long lastTick=-1;
        private CapabilityScheduler? scheduler;
        private StructureResourceService? resources;
        private StructureSpatialService? spatial;
        private StructureEndpointService? endpoints;
        private StructureMapService? maps;
        private StructureSurfaceService? surfaces;
        private StructureMapSiteService? mapSites;
        private StructureActionService? actions;
        private StructureTileGeneratorRegistry? tileGenerators;
        public StructureActionService Actions {get{EnsureInitialized();return actions!;}}
        /// <summary>节点瓦片生成器注册表（"专业逻辑块"的登记处；外部 mod 可注册）。</summary>
        public StructureTileGeneratorRegistry Tiles {get{EnsureInitialized();return tileGenerators!;}}
        public StructureMapSiteService MapSites {get{EnsureInitialized();return mapSites!;}}
        public StructureSurfaceService Surfaces {get{EnsureInitialized();return surfaces!;}}
        public string SelectedInstanceId { get; set; }="";
        public string LoadError { get; private set; }="";
        public MegastructureRuntime Runtime { get {EnsureInitialized();return runtime;} }
        public StructureResourceService Resources { get {EnsureInitialized();return resources!;} }
        public StructureSpatialService Spatial { get {EnsureInitialized();return spatial!;} }
        public StructureEndpointService Endpoints { get {EnsureInitialized();return endpoints!;} }
        public StructureMapService Maps { get {EnsureInitialized();return maps!;} }
        public IReadOnlyList<StructureState> Snapshots=>Runtime.Snapshots;
        public StructureState? GetSnapshot(string instanceId)=>Runtime.GetSnapshot(instanceId);
        /// <summary>
        /// **实例归属的只读查询**（W17 / schema 十四）：返回实例数据里的 `OwnerFactionId`；`-1` = 无主，
        /// 实例不存在时也返回 `-1`（要区分"无主"与"不存在"用 <see cref="TryGetOwnerFactionId"/>）。
        /// 框架行为**不得**读它做分支：呈现/网格/建造/消散/数据体路径零 owner 分支（§14.6）；
        /// owner 只允许出现在实例字段、命令 actorId、查询/显示、调用方的权限判定。
        /// </summary>
        public int GetOwnerFactionId(string instanceId)=>GetSnapshot(instanceId)?.OwnerFactionId??-1;
        /// <summary>只读查询：实例存在 ⇒ true 并给出 owner（`-1` = 无主）；实例不存在 ⇒ false。</summary>
        public bool TryGetOwnerFactionId(string instanceId,out int ownerFactionId)
        {var snapshot=GetSnapshot(instanceId);if(snapshot==null){ownerFactionId=-1;return false;}ownerFactionId=snapshot.OwnerFactionId;return true;}
        public FrameworkResult Create(CreateStructureRequest request)
        {EnsureInitialized();if(!string.IsNullOrEmpty(LoadError))return FrameworkResult.Reject(LoadError);if(Scribe.mode!=LoadSaveMode.Inactive)return FrameworkResult.Reject("SaveInProgress");if(!string.IsNullOrEmpty(runtime.Definition(request.DefinitionId)?.BackendProviderId))
            {
                if(Backends.FindProvider(runtime.Definition(request.DefinitionId)!.BackendProviderId) is not IBackendRequestFactory factory)return FrameworkResult.Reject("BackendConfigurationRequired");
                var built=factory.CreateDefault(request,out var configured);return built.Success?Create(configured):built;
            }runtime.CurrentTick=Find.TickManager?.TicksGame??0;FrameworkResult created=runtime.Create(request);if(created.Success)AssembleTiles(created.InstanceId);return created;}
        public FrameworkResult Execute(StructureCommand command)
        {EnsureInitialized();if(!string.IsNullOrEmpty(LoadError))return FrameworkResult.Reject(LoadError);if(Scribe.mode!=LoadSaveMode.Inactive)return FrameworkResult.Reject("SaveInProgress");runtime.CurrentTick=Find.TickManager?.TicksGame??0;return runtime.Execute(command);}
        public MegastructureManager(Game game) { }
        public override void StartedNewGame(){ResetEnvironment();EnsureInitialized();}
        public override void LoadedGame(){ResetEnvironment();EnsureInitialized();ReconcileTilesOnLoad();}
        /// <summary>换世界/读档：环境注册表清空（常量 + 世界期前缀），再把内置 provider 挂回。</summary>
        private static void ResetEnvironment(){EnvironmentValues.Reset();EnvProviderWiring.EnsureRegistered();}
        private void EnsureInitialized()
        {
            if(initialized)return;initialized=true;
            foreach(var def in DefDatabase<MegastructureDef>.AllDefsListForReading)
            {var result=runtime.RegisterDefinition(def.ToDefinition());if(!result.Success)Log.Error("[PFL Megastructures] "+def.defName+": "+result.Code);}
            RegisterCompatibilityDefinitions();
            if(!string.IsNullOrEmpty(payload))
            {
                try{var result=runtime.Restore(MegastructureCodec.Decode(payload));if(!result.Success)LoadError=result.Code;}
                catch(Exception e){LoadError="InvalidFrameworkSave";Log.Error("[PFL Megastructures] "+e);}
            }
            resources=new StructureResourceService(runtime.ResourceState);
            foreach(var store in thingStores){store.Clock=()=>resources.Tick;resources.RegisterProvider(store);}
            spatial=new StructureSpatialService(runtime,new GameStructureSpatialHost(),TimeScaleManager.GetPhysicsTickSafe);
            foreach(var factory in MegastructureRegistry.SpatialFactories)
                try {spatial.RegisterProvider(factory());}catch(Exception e){Log.Error("[PFL Megastructures] Spatial provider: "+e);}
            endpoints=new StructureEndpointService(runtime,spatial,resources,runtime.TransportState);
            maps=new StructureMapService(this);
            maps.RegisterProvider(SurfaceModules.Map,new SurfaceMapSlotProvider(this));
            surfaces=new StructureSurfaceService(this);
            mapSites=new StructureMapSiteService(this);
            actions=new StructureActionService(this);
            backends=new StructureBackendService(runtime);
            RegisterBuiltinBackends();
            foreach(var factory in MegastructureRegistry.BackendFactories)backends.Register(factory());
            // 节点瓦片生成器：Core 只提供注册表，具体生成器由各域 partial 注册（框架不认识"环/地表"）
            tileGenerators=new StructureTileGeneratorRegistry();
            RegisterBuiltinTileGenerators();
            MigrateBackendAssociations();
            runtime.Changed+=_=>surfaces.Reconcile();
            runtime.ActivationGuard=backends.ActivationGuard;
            runtime.DocumentGuard=spatial.Validate;
            runtime.RetirementGuard=CheckRetirement;
            runtime.CommandExecutor=ExecuteHostCommand;
            runtime.MutationGuard=HostMutationGuard;
            runtime.CapabilityGuard=MegastructureRegistry.Capabilities.Admit;
            // 网格 payload 守卫：坏数据在写入时就拒绝，不等到推进阶段才标记阻塞
            GridCapabilityRegistration.InstallGuards(runtime);
            runtime.CallbackError=e=>Log.Error("[PFL Megastructures] Callback: "+e);
            scheduler=new CapabilityScheduler(runtime,MegastructureRegistry.Capabilities){Services=this,Error=(id,e)=>Log.Error("[PFL Megastructures] "+id+": "+e)};
            MegastructureRegistry.Capabilities.Seal();
            if(string.IsNullOrEmpty(LoadError))LoadError=spatial.Validate(runtime.Export())??"";
            AttachHostEvents();
            AssembleOnce();
        }

        private bool assembled;

        /// <summary>
        /// **装配分区（后处理）的唯一入口**：把"数据/服务"变成"可用实例"的一次性动作。
        /// 目前包含：网格展示 provider 的挂载、表面模块状态的对齐。
        /// 约定：幂等（重复调用无害）、可重入安全、之后静默（不必每帧再跑）。
        /// 以后新增装配动作都加在这里，不要再塞进 EnsureInitialized。
        /// </summary>
        public void AssembleOnce()
        {
            if (assembled)
            {
                return;
            }
            assembled=true;
            // 网格展示 provider：挂上即可（未注册网格时 Query 直接返回空）
            GridPresentationBootstrap.Ensure(this);
            // 表面模块：按节点 capability 对齐一次（之后由 runtime.Changed 增量维护）
            surfaces!.Reconcile();
        }
        public object? GetService(Type type)=>type==typeof(StructureResourceService)?Resources:type==typeof(StructureSpatialService)?Spatial:type==typeof(StructureEndpointService)?Endpoints:type==typeof(IResourceStoreFactory)?this:type==typeof(MegastructureManager)?this:null;
        private FrameworkResult ExecuteHostCommand(StructureState instance,StructureCommand command)
        {
            if(command.Kind==StructureCommandKind.Maneuver)
            {
                var node=instance.Nodes.FirstOrDefault(n=>n.Id==command.NodeId);var group=node==null?null:subscribed?.GetGroupById(node.Spatial.GroupId);
                if(group==null||group.FactionId!=instance.OwnerFactionId)return FrameworkResult.Reject("PermissionDenied");
                return Spatial.Maneuver(instance,command.NodeId,command.DeltaV);
            }
            if(command.Kind==StructureCommandKind.SetCombatEnabled)return SetHostCombat(instance,command);
            if(command.Kind==StructureCommandKind.FinishRetirement)return FinishHostRetirement(instance);
            if(command.Kind==StructureCommandKind.ChangeOwner)
                foreach(var node in instance.Nodes.Where(n=>n.Spatial.Mode==SpatialMode.PhysicalGroup&&n.Spatial.Ownership==BindingOwnership.Owned))
                {
                    var group=subscribed?.GetGroupById(node.Spatial.GroupId);if(group!=null){group.FactionId=instance.OwnerFactionId;foreach(int id in group.GetEntityIds()){var entity=subscribed!.GetEntityById(id);if(entity!=null)entity.FactionId=instance.OwnerFactionId;}}
                }
            return FrameworkResult.Ok();
        }
        public override void GameComponentTick()
        {
            EnsureInitialized();if(!string.IsNullOrEmpty(LoadError))return;
            long now=Find.TickManager.TicksGame;runtime.CurrentTick=now;
            if(lastTick==now||now%250!=0)return;lastTick=now;ReconcileHostBindings();scheduler!.Tick(now);
        }
        public override void ExposeData()
        {
            // 实例归属（`StructureState.OwnerFactionId`，int，默认 -1）随 `payload` 持久化：
            // 数据体是单个 JSON 文档（FrameworkDocument），归属 = `Instances[].OwnerFactionId` 键；
            // JSON 缺该键 ⇒ 属性初始值 -1（旧档/旧实例 = 无主，天然向后兼容）。
            // 不另开 Scribe 键：同一事实只留一个写入点（双源会漂移）。
            if(Scribe.mode==LoadSaveMode.Saving&&string.IsNullOrEmpty(LoadError))payload=MegastructureCodec.Encode(Runtime.Export());
            Scribe_Values.Look(ref payload,"pfMegastructures","");
            Scribe_Collections.Look(ref thingStores,"pfMegastructureThingStores",LookMode.Deep);
            thingStores??=new();
            if(Scribe.mode==LoadSaveMode.LoadingVars){initialized=false;runtime=new();}
        }
        partial void AttachHostEvents();
        partial void RegisterBuiltinBackends();
        partial void RegisterBuiltinTileGenerators();
        /// <summary>
        /// 装配（后处理）入口：把某个实例上声明的瓦片变成真实实例。
        /// **由结构被调用时触发**（创建后、服务被请求时），不再做全局周期扫描；
        /// 幂等：已存在再调一遍是无害的（用户明确"重复创建同样的实例是允许的"）。
        /// </summary>
        internal partial NodeTileReconcileReport AssembleTiles(string instanceId);

        /// <summary>
        /// 载入后的一次性对账（"数据体是唯一真相"的落地）：把每个实例声明的瓦片按数据体重算一遍。
        /// **只补/只报，不删**：缺的实例造出来，参数不一致的进 WARN（销毁会连坐环上殖民地，
        /// 所以重建永远走显式入口）。幂等，重复调用无害。
        /// 挂载点：`LoadedGame()`（`Game.LoadGame` 的最后一步，此时世界与环层都已载入完成）。
        /// </summary>
        partial void ReconcileTilesOnLoad();
        partial void RegisterCompatibilityDefinitions();
        partial void MigrateBackendAssociations();
        partial void ReconcileHostBindings();
        private string? CheckRetirement(StructureState instance)=>HostRetirementGuard(instance);
        private partial string? HostRetirementGuard(StructureState instance);
    }
}
