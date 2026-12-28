using System;
using System.Linq;
using System.Reflection;
using Xunit;

namespace NFexp.Tests
{
    /// <summary>
    /// T0 框架契约：把 NFexp 依赖的 PFL 公开入口与 NFexp 自身扩展点都钉成失败即具体诊断的断言。
    /// 只反射元数据（不进入游戏），用于在 PFL 分支变动时第一时间指出缺哪个类型/成员。
    /// </summary>
    public sealed class FrameworkContractTests
    {
        private static readonly Assembly Pfl = Assembly.Load("PioneerFrameworkLite");
        private static readonly Assembly GameAsm = Assembly.Load("Assembly-CSharp");

        private static Type RequireType(string fullName)
        {
            Type t = Pfl.GetType(fullName, throwOnError: false) ?? GameAsm.GetType(fullName, throwOnError: false);
            Assert.True(t != null, "缺少公开类型：" + fullName + "（NFexp 依赖它；PFL 侧请核对 1.7/Assemblies/PioneerFrameworkLite.dll 与分支）");
            return t!;
        }

        private static void RequireMethods(string typeName, params (string name, int? paramCount, bool isStatic)[] members)
        {
            Type t = RequireType(typeName);
            foreach (var m in members)
            {
                MethodInfo[] found = t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.FlattenHierarchy)
                    .Where(x => x.Name == m.name).ToArray();
                if (m.paramCount.HasValue) found = found.Where(x => x.GetParameters().Length == m.paramCount.Value).ToArray();
                if (!m.isStatic) found = found.Where(x => !x.IsStatic).ToArray();
                if (m.isStatic) found = found.Where(x => x.IsStatic).ToArray();
                Assert.True(found.Length > 0,
                    $"PFL 类型 {typeName} 缺少 {(m.isStatic ? "static " : "")}{m.name}({m.paramCount?.ToString() ?? "*"} 参数)（NFexp 公开契约依赖）");
            }
        }

        private static void RequireProperty(string typeName, string name)
        {
            Type t = RequireType(typeName);
            PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static);
            Assert.True(p != null, $"PFL 类型 {typeName} 缺少公开属性 {name}");
        }

        private static void RequireField(string typeName, string name)
        {
            Type t = RequireType(typeName);
            FieldInfo f = t.GetField(name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static);
            Assert.True(f != null, $"类型 {typeName} 缺少字段 {name}（反射/补丁目标）");
        }

        [Fact]
        public void GroundAssembly_Contract()
        {
            RequireType("PioneerFramework.GroundAssembly.CompRocketAssembler");
            RequireProperty("PioneerFramework.GroundAssembly.CompRocketAssembler", "Design");
            RequireProperty("PioneerFramework.GroundAssembly.CompRocketAssembler", "State");
            RequireProperty("PioneerFramework.GroundAssembly.CompRocketAssembler", "ConstructionSite");
            RequireProperty("PioneerFramework.GroundAssembly.CompRocketAssembler", "UsesNativeConstruction");
            RequireMethods("PioneerFramework.GroundAssembly.CompRocketAssembler",
                ("StartBuild", 1, false), ("StartBuild", 2, false), ("CancelBuild", 0, false),
                ("BeginLaunch", 2, false), ("CancelLaunch", 0, false), ("ReopenDesign", 0, false),
                ("StartNewRocket", 0, false), ("ForConstructionSite", 1, true), ("TryQuoteAssemblyMaterials", null, false));
            RequireMethods("PioneerFramework.GroundAssembly.DesignPartAssembler", ("BuildParts", null, true));
            RequireType("PioneerFramework.GroundAssembly.RocketDesignSpec");
            RequireType("PioneerFramework.GroundAssembly.DesignPartSpec");
            RequireField("PioneerFramework.GroundAssembly.DesignPartSpec", "quantity");
            RequireField("PioneerFramework.GroundAssembly.DesignPartSpec", "parallelCount");
            RequireField("PioneerFramework.GroundAssembly.DesignPartSpec", "stageId");
            RequireField("PioneerFramework.GroundAssembly.DesignPartSpec", "blockId");
            RequireField("PioneerFramework.GroundAssembly.DesignPartSpec", "useExplicitPose");
        }

        [Fact]
        public void LaunchAndMission_Contract()
        {
            RequireMethods("PioneerFramework.Launch.LaunchService", ("LaunchFromGround", 4, true));
            RequireMethods("PioneerFramework.RocketLaunchController", ("RegisterLaunch", 3, false));
            RequireProperty("PioneerFramework.RocketLaunchController", "RecentLog");
            RequireProperty("PioneerFramework.RocketLaunchController", "ActiveLaunches");
            RequireMethods("PioneerFramework.Ships.LaunchMissionService",
                ("CreateMission", 1, false), ("StartMission", 3, false), ("StartMissionAt", 4, false),
                ("AttachMission", 5, false), ("GetMission", 1, false), ("RecordOutcome", null, false),
                ("PlanMission", 2, false), ("TakeOver", 2, false), ("ReturnControl", 2, false), ("CancelMission", null, false));
            RequireField("PioneerFramework.Ships.LaunchMissionStartRequest", "debug");
            RequireField("PioneerFramework.Ships.LaunchMissionStartRequest", "rocketSpec");
            RequireField("PioneerFramework.Ships.LaunchMissionStartRequest", "groundMap");
            RequireField("PioneerFramework.Ships.LaunchMissionStartRequest", "launchCell");
            RequireField("PioneerFramework.Ships.LaunchMissionSpec", "craftId");
            RequireField("PioneerFramework.Ships.LaunchMissionSpec", "program");
            RequireField("PioneerFramework.Ships.LaunchMissionSpec", "target");
            RequireType("PioneerFramework.Ships.FlightOutcomeKind");
            RequireType("PioneerFramework.Ships.FlightOutcomeStatus");
            RequireMethods("PioneerFramework.Ships.FlightProgramService",
                ("EnsureBuiltIns", 0, true), ("ComposeDefaultProgram", 6, true), ("PlanMission", 2, true));
            RequireField("PioneerFramework.Ships.FlightProgramCompositionOptions", "includeIgnition");
            RequireField("PioneerFramework.Ships.FlightProgramCompositionOptions", "includeStageSeparation");
            RequireField("PioneerFramework.Ships.FlightProgramCompositionOptions", "includePayloadDeployment");
            RequireMethods("PioneerFramework.Ships.LaunchViewingService",
                ("StartViewing", 3, false), ("ExitViewing", 2, false), ("IsViewing", 1, false));
        }

        [Fact]
        public void CraftAndFueling_Contract()
        {
            RequireMethods("PioneerFramework.Ships.CraftRegistry",
                ("CreateCraft", 5, false), ("SetState", 2, false), ("BindToShipyard", 3, false), ("Get", 1, false));
            RequireType("PioneerFramework.Ships.CraftRecord");
            RequireType("PioneerFramework.Ships.CraftState");
            RequireType("PioneerFramework.Ships.CraftKind");
            RequireType("PioneerFramework.Ships.CraftCapabilities");
            RequireField("PioneerFramework.Ships.CraftRecord", "craftId");
            RequireField("PioneerFramework.Ships.CraftRecord", "state");
            RequireField("PioneerFramework.Ships.CraftRecord", "capabilities");
            RequireField("PioneerFramework.Ships.CraftRecord", "entityId");
            RequireField("PioneerFramework.Ships.CraftRecord", "groupId");
            RequireMethods("PioneerFramework.Ships.CraftFuelingService",
                ("TryApplyToRocketDesignSpec", 3, false), ("GetActualFuel", 1, false), ("GetActualFuel", 2, false),
                ("AddFuel", 5, false), ("DrainFuel", 4, false), ("RegisterTank", 3, false), ("RefreshTanks", 1, false),
                ("SetTarget", 5, false), ("ResetTargetsToFull", 1, false));
            RequireMethods("PioneerFramework.Ships.CraftDockingService",
                ("Dock", null, true), ("Undock", null, true), ("Search", null, true), ("PlanDock", null, true));
            RequireType("PioneerFramework.Ships.CraftDockingLedger");
        }

        [Fact]
        public void ResearchPatchTargets_Exist()
        {
            Type rpd = RequireType("Verse.ResearchProjectDef");
            foreach (string prop in new[] { "CanStartNow", "PrerequisitesCompleted", "PlayerHasAnyAppropriateResearchBench", "IsFinished", "RequiredResearchBuilding", "RequiredResearchBuilding" })
            {
                if (prop == "RequiredResearchBuilding") continue;
                Assert.True(rpd.GetProperty(prop, BindingFlags.Public | BindingFlags.Instance) != null, "Verse.ResearchProjectDef 缺少属性 " + prop);
            }
            RequireField("Verse.ResearchProjectDef", "baseCost");
            RequireField("Verse.ResearchProjectDef", "requiredResearchBuilding");
            RequireField("Verse.ResearchProjectDef", "prerequisites");
            RequireField("Verse.ResearchProjectDef", "hiddenPrerequisites");
            RequireField("Verse.ResearchProjectDef", "tab");
            RequireType("RimWorld.ResearchTabDef");
            RequireMethods("RimWorld.ResearchManager", ("SetCurrentProject", 1, false));
            Type win = RequireType("RimWorld.MainTabWindow_Research");
            Assert.True(win.GetMethod("DrawStartButton", BindingFlags.NonPublic | BindingFlags.Instance) != null, "MainTabWindow_Research.DrawStartButton 不存在（NFexp 研究锁定原因补丁目标）");
            Assert.True(win.GetMethod("DrawProjectPrimaryInfo", BindingFlags.NonPublic | BindingFlags.Instance) != null, "MainTabWindow_Research.DrawProjectPrimaryInfo 不存在（NFexp 研究详情补丁目标）");
            RequireField("RimWorld.MainTabWindow_Research", "selectedProject");
        }

        [Fact]
        public void GroundLaunchPayload_Contract()
        {
            RequireType("PioneerFramework.Components.PayloadBayComponentData");
            RequireType("PioneerFramework.Launch.CompProperties_RocketConsole");
            RequireMethods("PioneerFramework.GroundAssembly.CompRocketAssembler", ("CancelBuild", 0, false), ("ReopenDesign", 0, false), ("StartNewRocket", 0, false));
            RequireMethods("PioneerFramework.PhysicsQueries", ("TryGetRendezvousProbe", 5, true));
            RequireType("PioneerFramework.Ships.CraftDockingLedger");
            RequireType("PioneerFramework.Ships.CraftDockRelation");
            RequireProperty("PioneerFramework.Ships.CraftDockingLedger", "Relations");
            RequireField("PioneerFramework.Ships.CraftDockRelation", "hostCraftId");
            RequireField("PioneerFramework.Ships.CraftDockRelation", "visitorCraftId");
            RequireField("PioneerFramework.Ships.CraftDockRelation", "operationId");
            RequireType("PioneerFramework.Ships.FlightProgramActionIds");
            RequireType("PioneerFramework.Ships.FlightProgramAction");
            RequireType("PioneerFramework.Ships.FlightTriggerCondition");
            RequireType("PioneerFramework.Ships.FlightProgram");
            RequireMethods("PioneerFramework.Ships.FlightProgramService", ("EnsureBuiltIns", 0, true));
            RequireProperty("RimWorld.CompPowerTrader", "PowerOn");
            RequireProperty("Verse.Thing", "InteractionCell");
            RequireType("Verse.ThingCompUtility");
            RequireType("Verse.ReachabilityUtility");
            RequireMethods("Verse.JobMaker", ("MakeJob", null, true));
            RequireMethods("Verse.ThingOwner`1", ("TryAdd", 2, false), ("Remove", 1, false));
            RequireType("PioneerFramework.Components.PropellantTankComponentData");
        }

        [Fact]
        public void NfexpOwnTypes_Exist_InAssembly()
        {
            Assembly nf = Assembly.Load("NFexp");
            string[] required =
            {
                "NFexp.Content.AerospaceActivityDef", "NFexp.Content.AerospaceNodeDef",
                "NFexp.Research.ActivityLedgerCore", "NFexp.Research.AerospaceProgram",
                "NFexp.Research.ResearchGateCore", "NFexp.Research.ResearchGate",
                "NFexp.Ground.AerospaceGroundService", "NFexp.Ground.CompLaunchPad", "NFexp.Ground.CompAssemblyCenter",
                "NFexp.Ground.CompPropellantStore", "NFexp.Ground.FirstFlightPreset", "NFexp.Ground.FuelingBridge",
                "NFexp.Launch.LaunchCoordinator", "NFexp.Launch.FlightObserver", "NFexp.Launch.FollowUpMissions",
                "NFexp.Launch.CompLaunchConsole", "NFexp.Payload.CompPayloadManifest", "NFexp.Payload.PayloadRules",
                "NFexp.HarmonyPatches.NfGroundPatches", "NFexp.UI.Window_NFexpLaunch", "NFexp.Debugging.DebugTabMenu_NFexp"
            };
            foreach (string name in required)
                Assert.True(nf.GetType(name, throwOnError: false) != null, "NFexp 缺少类型：" + name);
        }

        [Fact]
        public void PflDeliveryAssembly_IsReferencedByName_AndNfexpNeverBuildsPfl()
        {
            Assert.Equal("PioneerFrameworkLite", Pfl.GetName().Name);
            Assert.Null(typeof(NFexp.Research.AerospaceProgram).Assembly.GetReferencedAssemblies()
                .FirstOrDefault(a => a.Name == "PioneerFramework"));
            // NFexp.csproj 只通过 HintPath 引用交付 DLL；不得出现对 PFL 的 ProjectReference（否则 Release 会重建 PFL 交付件）。
            string csproj = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..", "Source", "NFexp", "NFexp.csproj"));
            if (System.IO.File.Exists(csproj))
            {
                string text = System.IO.File.ReadAllText(csproj);
                Assert.DoesNotContain("<ProjectReference", text);
                Assert.Contains("1.7\\Assemblies\\PioneerFrameworkLite.dll", text);
            }
        }
    }
}