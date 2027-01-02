namespace NFexp.Research
{
    /// <summary>NFexp 航天原型的稳定标识与可调原型参数（唯一出处；对应交接稿 §2.2 / §3.2）。</summary>
    public static class AerospaceConstants
    {
        // ── 研究节点 defName（R1–R12）──
        public const string ResearchRocketPropulsion = "DMSNF_ASP_RocketPropulsion";          // R1 发射工位与发射复合系统
        public const string ResearchSuborbitalSounding = "DMSNF_ASP_SuborbitalSounding";      // R2 亚轨道飞行系统
        public const string ResearchOrbitalLaunch = "DMSNF_ASP_OrbitalLaunch";                // R3 轨道运载
        public const string ResearchReentryThermal = "DMSNF_ASP_ReentryThermalProtection";    // R4 再入气动控制与热防护
        public const string ResearchSatellitePlatform = "DMSNF_ASP_SatellitePlatform";        // R5 通用卫星平台
        public const string ResearchCommsNavigation = "DMSNF_ASP_OrbitalCommsNavigation";     // R6 通导一体化星座
        public const string ResearchSensingScience = "DMSNF_ASP_OrbitalSensingScience";       // R7 遥感卫星星座
        public const string ResearchLogisticsHabitation = "DMSNF_ASP_OrbitalLogisticsHabitation"; // R8 近地轨道人居基础设施
        public const string ResearchElectricPropulsion = "DMSNF_ASP_ElectricPropulsion";      // R9 离子电推进系统
        public const string ResearchKineticWeapons = "DMSNF_ASP_KineticWeapons";              // R10 动能射弹武器技术
        public const string ResearchOrbitalMissile = "DMSNF_ASP_OrbitalMissile";              // R11 导弹武器技术
        public const string ResearchDirectedEnergy = "DMSNF_ASP_DirectedEnergy";              // R12 定向能武器技术

        public const string TabAerospaceProgram = "DMSNF_AerospaceProgramTab";

        // ── 活动 defName（A1–A9）──
        public const string ActivityChemicalEngineTest = "DMSNF_Activity_ChemicalEngineTest";
        public const string ActivitySoundingRocketLaunch = "DMSNF_Activity_SoundingRocketLaunch";
        public const string ActivityOrbitalInsertionDeployment = "DMSNF_Activity_OrbitalInsertionDeployment";
        public const string ActivityOrbitalPayloadCalibration = "DMSNF_Activity_OrbitalPayloadCalibration";
        public const string ActivityReentryThermalProtectionTest = "DMSNF_Activity_ReentryThermalProtectionTest";
        public const string ActivityRendezvousDocking = "DMSNF_Activity_RendezvousDocking";
        public const string ActivityElectricPropulsionTest = "DMSNF_Activity_ElectricPropulsionTest";
        public const string ActivityRoutineSpaceOperation = "DMSNF_Activity_RoutineSpaceOperation";
        public const string ActivityShuttleFlight = "DMSNF_Activity_ShuttleFlight";
        /// <summary>T9 轨道科研 A：站上基础实验设备完成一次普通工作（不要求科学载荷、不生成专项记录）。</summary>
        public const string ActivityOrbitalExperiment = "DMSNF_Activity_OrbitalExperiment";

        // ── 归一化事件名 ──
        public const string EventEngineTestComplete = "EngineTestComplete";
        public const string EventLaunchSuccess = "LaunchSuccess";
        public const string EventOrbitInsertion = "OrbitInsertion";
        public const string EventReentrySuccess = "ReentrySuccess";
        public const string EventRendezvousDockingComplete = "RendezvousDockingComplete";
        public const string EventRoutineSpaceOperation = "RoutineSpaceOperation";
        public const string EventShuttleFlight = "ShuttleFlight";
        /// <summary>T9 轨道科研事件：站上实验设备在真实在轨、通电条件下完成一次工作。</summary>
        public const string EventOrbitalExperiment = "OrbitalExperiment";

        // ── 任务种类 ──
        public const string MissionEngineTest = "EngineTest";
        public const string MissionSounding = "Sounding";
        public const string MissionOrbital = "Orbital";
        public const string MissionReentry = "Reentry";
        public const string MissionDocking = "Docking";
        public const string MissionRoutine = "Routine";
        public const string MissionShuttle = "Shuttle";
        /// <summary>T9 轨道科研任务种类（与试验/穿梭任务分离，不改旧活动匹配）。</summary>
        public const string MissionOrbitalExperiment = "OrbitalExperiment";

        // ── 试车子类 ──
        public const string TestKindChemical = "Chemical";
        public const string TestKindElectric = "Electric";

        // ── 载荷实物 defName ──
        public const string SciencePayloadDefName = "DMSNF_ScienceExperimentPayload";
        public const string CommsNavPayloadDefName = "DMSNF_CommsNavPayload";
        public const string RemoteSensingPayloadDefName = "DMSNF_RemoteSensingPayload";

        // ── 原型平衡参数（§2.2 / §3.2；待试玩确认）──
        /// <summary>重复成功收益衰减底数：第 n 次基础收益 = base × 0.65^(n−1)。</summary>
        public const double DecayFactor = 0.65;
        /// <summary>1 单位化合燃料折算推进剂质量（kg）。</summary>
        public const double ChemfuelUnitsPerKg = 100.0;
        /// <summary>100 kg 科学实验载荷质量（kg）。</summary>
        public const float SciencePayloadMassKg = 100f;
        /// <summary>科学实验载荷配方：钢铁 50 / 工业零部件 5 / 工作量 3000。</summary>
        public const int SciencePayloadSteel = 50;
        public const int SciencePayloadComponents = 5;
        public const float SciencePayloadWork = 3000f;
        /// <summary>首飞火箭干质量（kg，不含载荷）：4 件 5 件 6,700 kg。</summary>
        public const double FirstFlightDryMassKg = 6700.0;
        /// <summary>首飞火箭材料：钢铁 630 / 工业零部件 18（不含载荷）。</summary>
        public const int FirstFlightSteel = 630;
        public const int FirstFlightComponents = 18;
        /// <summary>首飞满罐推进剂 100,000 kg；加一件 100 kg 载荷后总质量 106,800 kg。</summary>
        public const double FirstFlightPropellantKg = 100000.0;
        public const double FirstFlightWetMassKg = 106800.0;
        /// <summary>首飞目标：地球（homeworld）低轨；PFL LaunchTargeting 决定实际目标高度。</summary>
        public const double FirstFlightTargetAltitudeMeters = 200000.0;
    }
}
