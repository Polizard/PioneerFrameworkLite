using Verse;

namespace NFexp.Content
{
    /// <summary>
    /// 航天活动定义（NFexp 归一化事件 → 结算规则，A1–A9）。
    /// 一个活动 = 一种可结算的成功事件；同一事件可同时命中多条活动（如 A3/A4 共用 OrbitInsertion）。
    /// 数据/记录/研究开放的判据都从这份 Def 读，不在代码里另写一份数值。
    /// </summary>
    public class AerospaceActivityDef : Def
    {
        /// <summary>归一化事件名（NF 事件）：EngineTestComplete / LaunchSuccess / OrbitInsertion / ReentrySuccess / RendezvousDockingComplete / RoutineSpaceOperation / ShuttleFlight / OrbitalExperiment。</summary>
        public string eventId = "";

        /// <summary>任务种类：EngineTest / Sounding / Orbital / Reentry / Docking / Routine / Shuttle / OrbitalExperiment。留空 = 不按任务种类匹配。</summary>
        public string missionKind = "";

        /// <summary>试车子类：Chemical / Electric；非试车活动留空。</summary>
        public string testKind = "";

        /// <summary>是否要求本次事件携带 DMSNF_ScienceExperimentPayload 实物（A2–A5）。</summary>
        public bool requiresSciencePayload;

        /// <summary>首次成功基础数据。</summary>
        public float baseData;

        /// <summary>首次成功是否生成专项记录（A1–A7 为 true；A8/A9 与 T9 轨道实验仅给数据）。</summary>
        public bool grantsRecord = true;

        /// <summary>开放该活动的研究 defName；结算前必须已完成（任务开始与成功时各核对一次）。</summary>
        public string opensResearch = "";

        // 可选的玩家入口。活动结算不依赖这两项。
        public string facilityDefName = "";
        public string guidanceKey = "";

        /// <summary>显示/排序用序号。</summary>
        public int order;
    }

    /// <summary>
    /// 研究节点的 NF 专属门槛（数据累计值 + 专项记录）。原版前置与研究台走 ResearchProjectDef 自身字段。
    /// </summary>
    public class AerospaceNodeDef : Def
    {
        /// <summary>对应的原版 ResearchProjectDef defName。</summary>
        public string research = "";

        /// <summary>要求的全局累计航天数据（不扣除）。</summary>
        public float requiredData;

        /// <summary>要求的专项记录（活动 defName；空 = 不要求）。</summary>
        public string requiredRecord = "";

        /// <summary>显示排序。</summary>
        public int order;
    }
}
