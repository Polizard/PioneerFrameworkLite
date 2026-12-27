// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：351bd82
using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 通用数据插槽（2026-11-26 用户定调）：**前提**与**功能**都长这样。
    ///
    /// 为什么不做成"枚举几种条件/几种效果"：条件与效果是高度客制化的内容，
    /// 框架只提供"槽位 + 键 + 附加数据 + 开关"，具体含义由注册进来的专业逻辑块解释。
    /// 这样"研究解锁 / 资源够 / 人口达标 / 广播事件 / 加 buff"全都是数据，
    /// 加新种类不需要改框架。
    /// </summary>
    public class NodeDataSlot
    {
        /// <summary>稳定键（同一节点内唯一，便于日志与定位）。</summary>
        public string Id { get; set; } = "";

        /// <summary>专业逻辑块的 id（决定这条槽由谁解释）。</summary>
        public string Kind { get; set; } = "";

        /// <summary>附加数据（JSON 文本；框架不解析）。</summary>
        public string Payload { get; set; } = "{}";

        /// <summary>false = 保留但不生效（玩家/配置可关）。</summary>
        public bool Enabled { get; set; } = true;
    }

    /// <summary>节点上的"前提"槽：评估结果决定能不能建造/解锁/启用。</summary>
    public sealed class NodeRequirement : NodeDataSlot
    {
    }

    /// <summary>节点上的"功能"槽：被触发时执行（广播事件、开地图、改资源…）。</summary>
    public sealed class NodeFunction : NodeDataSlot
    {
    }

    /// <summary>评估前提时给的上下文（纯数据，不放引擎对象）。</summary>
    public readonly record struct NodeRequirementContext(NodeAddress Address, int ActorFactionId, long Tick,
                                                       string Payload);

    /// <summary>前提逻辑块：只想"能不能"这件事，不做副作用。</summary>
    public interface INodeRequirementProvider
    {
        string Id { get; }

        /// <summary>纯校验槽位数据本身是否自洽。</summary>
        FrameworkResult Validate(string payload);

        /// <summary>评估是否满足；不满足时给稳定原因码（用于 UI 提示）。</summary>
        FrameworkResult Evaluate(in NodeRequirementContext context);
    }

    /// <summary>触发功能时给的上下文。</summary>
    public readonly record struct NodeFunctionContext(NodeAddress Address, int ActorFactionId, long Tick,
                                                     string Trigger, string Payload);

    /// <summary>功能逻辑块：执行副作用（广播事件、开图、改数据…）。</summary>
    public interface INodeFunctionProvider
    {
        string Id { get; }

        FrameworkResult Validate(string payload);

        FrameworkResult Invoke(in NodeFunctionContext context);
    }

    /// <summary>框架事件（功能广播出来的东西；订阅方自行解释 Type）。</summary>
    public readonly record struct FrameworkEvent(string Type, NodeAddress Source, string Payload, long Tick);

    /// <summary>事件接收方（插桩：先有契约，谁订阅谁实现）。</summary>
    public interface IFrameworkEventSink
    {
        /// <summary>关心的事件类型；空 = 全部。</summary>
        string Type { get; }

        void Receive(in FrameworkEvent frameworkEvent);
    }

    /// <summary>
    /// 前提/功能/事件三张注册表（插桩：先能注册，内置实现留空）。
    /// 与 tile / basic 一样：Core 只做表，具体逻辑由域注册。
    /// </summary>
    public sealed class NodeSlotRegistry
    {
        public const string Duplicate = "DuplicateNodeSlotProvider";
        public const string Invalid = "InvalidNodeSlotProvider";

        private readonly Dictionary<string, INodeRequirementProvider> requirements =
            new Dictionary<string, INodeRequirementProvider>(StringComparer.Ordinal);
        private readonly Dictionary<string, INodeFunctionProvider> functions =
            new Dictionary<string, INodeFunctionProvider>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<IFrameworkEventSink>> sinks =
            new Dictionary<string, List<IFrameworkEventSink>>(StringComparer.Ordinal);

        public IReadOnlyList<string> RequirementIds => new List<string>(requirements.Keys);
        public IReadOnlyList<string> FunctionIds => new List<string>(functions.Keys);

        public FrameworkResult RegisterRequirement(INodeRequirementProvider? provider)
        {
            if (provider == null || string.IsNullOrWhiteSpace(provider.Id))
            {
                return FrameworkResult.Reject(Invalid);
            }
            if (requirements.ContainsKey(provider.Id))
            {
                return FrameworkResult.Reject(Duplicate, provider.Id);
            }
            requirements[provider.Id] = provider;
            return FrameworkResult.Ok(provider.Id);
        }

        public FrameworkResult RegisterFunction(INodeFunctionProvider? provider)
        {
            if (provider == null || string.IsNullOrWhiteSpace(provider.Id))
            {
                return FrameworkResult.Reject(Invalid);
            }
            if (functions.ContainsKey(provider.Id))
            {
                return FrameworkResult.Reject(Duplicate, provider.Id);
            }
            functions[provider.Id] = provider;
            return FrameworkResult.Ok(provider.Id);
        }

        /// <summary>订阅事件；Type 传空 = 订阅全部。</summary>
        public void Subscribe(IFrameworkEventSink sink)
        {
            if (sink == null)
            {
                return;
            }
            string type = sink.Type ?? "";
            if (!sinks.TryGetValue(type, out List<IFrameworkEventSink>? list))
            {
                list = new List<IFrameworkEventSink>();
                sinks[type] = list;
            }
            list.Add(sink);
        }

        public INodeRequirementProvider? FindRequirement(string? id)
            => string.IsNullOrEmpty(id) ? null : requirements.GetValueOrDefault(id!);

        public INodeFunctionProvider? FindFunction(string? id)
            => string.IsNullOrEmpty(id) ? null : functions.GetValueOrDefault(id!);

        /// <summary>广播事件（由功能调用；没有订阅者时静默）。</summary>
        public void Publish(in FrameworkEvent frameworkEvent)
        {
            Dispatch(frameworkEvent.Type, frameworkEvent);
            if (!string.Equals(frameworkEvent.Type, "", StringComparison.Ordinal))
            {
                Dispatch("", frameworkEvent);
            }
        }

        private void Dispatch(string type, in FrameworkEvent frameworkEvent)
        {
            if (!sinks.TryGetValue(type, out List<IFrameworkEventSink>? list))
            {
                return;
            }
            for (int i = 0; i < list.Count; i++)
            {
                list[i].Receive(frameworkEvent);
            }
        }
    }
}
