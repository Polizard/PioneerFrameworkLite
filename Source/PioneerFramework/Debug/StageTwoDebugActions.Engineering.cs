using System;
using System.Collections.Generic;
using System.Linq;
using PioneerFramework.Ships;
using RimWorld;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// S09 调试夹具：模拟一个作业子模组注册测试工程操作，并可撤销/恢复执行条件。
    /// 仅由开发者调试菜单显式注册；默认生产注册表为空，未安装作业子模组时不会凭空出现工程能力。
    /// 这里不实现捕获/拖带/牵引/无人机/拆解，只验证接口的发现/拒绝/执行/结果回报。
    /// </summary>
    public static class StageTwoDebugActionsEngineering
    {
        private static DemoEngineeringOperation? demo;
        private static int grantedCraftId = -1;

        public sealed class DemoEngineeringOperation : IInOrbitEngineeringOperation
        {
            public static bool ConditionMet = true;
            public int executions;
            public string Id => "debug.test-engineering";
            public string Label => "调试测试工程操作";
            public string Description => "仅验证接口；撤销条件后应拒绝并说明原因。";
            public CraftCapabilities RequiredExecutorCapabilities => CraftCapabilities.OrbitalEngineering;
            public bool AppliesTo(InOrbitEngineeringRequest request) => request.targetExists && request.targetOperational;
            public EngineeringAvailability CheckAvailability(InOrbitEngineeringRequest request)
                => ConditionMet ? EngineeringAvailability.Ok("测试条件满足（调试夹具）。")
                    : EngineeringAvailability.No("测试条件已撤销（目标锁定）；请先恢复测试条件再执行。");
            public InOrbitEngineeringOperationResult Execute(InOrbitEngineeringRequest request)
            {
                if (!ConditionMet)
                    return InOrbitEngineeringOperationResult.Fail("condition-revoked", "执行时测试条件已撤销。");
                executions++;
                return InOrbitEngineeringOperationResult.Ok(
                    $"测试工程操作执行成功 # {executions}：执行者 #{request.executorCraftId} → 目标 #{request.target.craftId} {request.targetName}",
                    "未执行任何捕获/拖带/牵引/拆解效果（仅调试接口验证）。");
            }
        }

        private static (CraftRecord executor, CraftRecord target)? ResolvePair()
        {
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null)
            {
                Messages.Message("当前不在游戏内或缺少船籍表。", MessageTypeDefOf.RejectInput, false);
                return null;
            }
            List<CraftRecord> list = registry.Crafts
                .Where(c => c != null && c.state != CraftState.Destroyed && c.state != CraftState.Merged)
                .OrderBy(c => c.craftId).ToList();
            if (list.Count == 0)
            {
                Messages.Message("当前没有可用航天器；先创建测试站/船。", MessageTypeDefOf.RejectInput, false);
                return null;
            }
            CraftRecord executor = list[0];
            CraftRecord target = list.Count > 1 ? list[1] : list[0];
            return (executor, target);
        }

        public static void RegisterDemoOperation()
        {
            (CraftRecord executor, CraftRecord target)? pair = ResolvePair();
            if (pair == null) return;
            CraftRecord executor = pair.Value.executor;
            demo ??= new DemoEngineeringOperation();
            if (!InOrbitEngineeringRegistry.Register(demo, out string error) && !string.IsNullOrEmpty(error))
            {
                Messages.Message("测试工程操作注册失败：" + error, MessageTypeDefOf.RejectInput, false);
                return;
            }
            // 调试夹具模拟“子模组安装的工程设备”：仅给执行者追加能力，并保留其旧版回退得到的现有能力；
            // 实际子模组应由真实设备/建筑授予，不要照抄这里的调试做法。
            CraftCapabilities effective = CraftCapabilityService.Get(executor);
            CraftCapabilityService.SetCapabilities(executor, effective | CraftCapabilities.OrbitalEngineering);
            grantedCraftId = executor.craftId;
            Messages.Message($"已注册测试工程操作 `{demo.Id}`（模拟作业子模组）；执行者 #{executor.craftId} {executor.name} 获得调试用 OrbitalEngineering 能力。", MessageTypeDefOf.TaskCompletion, false);
        }

        public static void ToggleCondition()
        {
            DemoEngineeringOperation.ConditionMet = !DemoEngineeringOperation.ConditionMet;
            string state = DemoEngineeringOperation.ConditionMet ? "恢复" : "撤销";
            Messages.Message($"测试工程条件已{state}。", MessageTypeDefOf.TaskCompletion, false);
        }

        public static void QueryCurrent()
        {
            (CraftRecord executor, CraftRecord target)? pair = ResolvePair();
            if (pair == null) return;
            InOrbitEngineeringService service = InOrbitEngineeringService.Require();
            var targetRef = new InOrbitEngineeringTargetRef(pair.Value.target.craftId);
            List<InOrbitEngineeringOption> options = service.Discover(pair.Value.executor.craftId, targetRef);
            if (options.Count == 0)
            {
                Messages.Message("当前没有子模组注册的工程操作（未注册则没有工程能力）。", MessageTypeDefOf.RejectInput, false);
                return;
            }
            var sb = new System.Text.StringBuilder();
            foreach (InOrbitEngineeringOption option in options)
            {
                sb.Append($"\n[{option.operationId}] {option.label}：");
                sb.Append(option.availability.available ? "可执行" : "不可执行 — " + option.availability.summary);
            }
            Messages.Message($"发现 {options.Count} 个工程操作，执行者 #{pair.Value.executor.craftId} → 目标 #{pair.Value.target.craftId}：{sb}", MessageTypeDefOf.TaskCompletion, false);
        }

        public static void ExecuteCurrent()
        {
            (CraftRecord executor, CraftRecord target)? pair = ResolvePair();
            if (pair == null) return;
            InOrbitEngineeringService service = InOrbitEngineeringService.Require();
            InOrbitEngineeringOperationResult result = service.Execute(pair.Value.executor.craftId,
                new InOrbitEngineeringTargetRef(pair.Value.target.craftId), "debug.test-engineering");
            Messages.Message((result.success ? "工程操作成功：" : "工程操作被拒绝/失败：") + result.message
                + (result.evidence.Count > 0 ? " ｜ " + string.Join("；", result.evidence) : ""),
                result.success ? MessageTypeDefOf.TaskCompletion : MessageTypeDefOf.RejectInput, false);
        }

        public static void UnregisterDemoOperation()
        {
            InOrbitEngineeringRegistry.Unregister("debug.test-engineering");
            demo = null;
            Messages.Message("已注销调试测试工程操作。", MessageTypeDefOf.TaskCompletion, false);
        }

        public static string DebugSummary()
        {
            int count = InOrbitEngineeringRegistry.Operations.Count;
            return $"在轨工程操作：{count} 个；调试条件={(DemoEngineeringOperation.ConditionMet ? "满足" : "撤销")}；调试授予执行者=#{grantedCraftId}";
        }
    }
}
