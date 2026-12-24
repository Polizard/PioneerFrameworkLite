using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 模板里的一个“状态”。状态完全自定义，代码里不写死 built/ruined 这类枚举。
    ///
    /// 设计要点：
    /// 1. 每个状态自带一整套数据（aspect），不是“一套数据 + 覆盖”，
    ///    因为损毁后换模型、换数据这种差异太大；
    /// 2. <see cref="AssetPath"/> 可以为空：表示该状态不显示模型（或沿用基础模型，由表现层决定）；
    /// 3. <see cref="ActiveChildren"/> 决定该状态下哪些子节点被激活：
    ///    null = 全部子节点；空列表 = 全部关闭；否则只激活列出的子节点。
    /// </summary>
    public sealed class StateDef
    {
        /// <summary>状态 id（区分大小写，模板内唯一）。</summary>
        public string Id { get; set; } = "";

        /// <summary>该状态使用的美术资源；null 或空表示不指定。</summary>
        public string? AssetPath { get; set; }

        /// <summary>该状态自己的数据块（整块替换，不与其它状态合并）。</summary>
        public List<MegaAspect> Aspects { get; set; } = new List<MegaAspect>();

        /// <summary>该状态激活的子节点 id 列表；null = 全部激活。</summary>
        public List<string>? ActiveChildren { get; set; }

        /// <summary>按名字取本状态的 aspect；没有返回 null。</summary>
        public MegaAspect? Aspect(string name)
        {
            if (name == null)
            {
                return null;
            }
            for (int i = 0; i < Aspects.Count; i++)
            {
                if (string.Equals(Aspects[i].Name, name, StringComparison.Ordinal))
                {
                    return Aspects[i];
                }
            }
            return null;
        }
    }

    /// <summary>
    /// 模板节点的状态机定义：一组状态 + 初始状态。
    ///
    /// 防御约定：
    /// - 没有声明任何状态时，节点仍可存在，但不能切换状态（见 TrySetState 的 NoStates）；
    /// - 初始状态必须存在于状态表里，否则校验失败（避免“建好就处于未定义状态”）。
    /// </summary>
    public sealed class StateMachineDef
    {
        public List<StateDef> States { get; set; } = new List<StateDef>();

        /// <summary>初始状态 id；节点首次进入“存在”时使用。</summary>
        public string InitialState { get; set; } = "";

        public StateDef? Find(string id)
        {
            if (id == null)
            {
                return null;
            }
            for (int i = 0; i < States.Count; i++)
            {
                if (string.Equals(States[i].Id, id, StringComparison.Ordinal))
                {
                    return States[i];
                }
            }
            return null;
        }

        /// <summary>
        /// 校验：状态非空、id 唯一且非空、初始状态存在。
        /// 错误码：NoStates / EmptyStateId / DuplicateState:id / UnknownInitialState:id
        /// </summary>
        public bool Validate(out string? reason)
        {
            reason = null;
            if (States.Count == 0)
            {
                reason = "NoStates";
                return false;
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (StateDef s in States)
            {
                if (string.IsNullOrEmpty(s.Id))
                {
                    reason = "EmptyStateId";
                    return false;
                }
                if (!seen.Add(s.Id))
                {
                    reason = "DuplicateState:" + s.Id;
                    return false;
                }
            }
            if (string.IsNullOrEmpty(InitialState) || Find(InitialState) == null)
            {
                reason = "UnknownInitialState:" + (InitialState ?? "");
                return false;
            }
            return true;
        }
    }

    /// <summary>
    /// 实例侧的状态：节点只有“存在 / 不存在”，加上一个当前状态与每状态各自的数据。
    ///
    /// 注意：建造进度 <see cref="BuildProgress"/> 不是状态，它与状态机无关，
    /// 因为“正在建”是一种过程数值，不是一种形态。
    /// </summary>
    public sealed class NodeStateInstance
    {
        /// <summary>节点是否存在。不存在 = 不参与渲染、推进与聚合。</summary>
        public bool Exists { get; set; }

        /// <summary>建造进度 0~1。与状态无关；由施工流程维护。</summary>
        public double BuildProgress { get; set; }

        /// <summary>当前状态 id；不存在或未初始化时为 null。</summary>
        public string? CurrentState { get; set; }

        /// <summary>进入当前状态之前的状态；用于“切回去时恢复原样”。</summary>
        public string? FromState { get; set; }

        /// <summary>每个状态各自的数据（首次进入时从模板播种，之后切换保留）。</summary>
        public Dictionary<string, List<MegaAspect>> DataByState { get; set; } =
            new Dictionary<string, List<MegaAspect>>(StringComparer.Ordinal);
    }

    /// <summary>
    /// 状态切换的纯逻辑。所有变更都通过 TrySetState / TryMarkBuilt 完成，
    /// 调用方不得直接改 CurrentState，否则数据与子节点激活会脱节。
    ///
    /// 错误码：
    /// - UnknownNodeState:节点：模板里没有这个状态
    /// - NoStates：模板没有声明状态，无法切换
    /// - UnknownFromState:xxx：存档里的 fromState 已不存在（仅提示，不阻止切换）
    /// </summary>
    public static class NodeStateLogic
    {
        /// <summary>
        /// 建造完成：节点变为存在，进度归 1，并进入初始状态。
        /// 若模板没有状态，则只置 Exists/进度，不设 CurrentState。
        /// </summary>
        public static bool TryMarkBuilt(StateMachineDef def, NodeStateInstance inst)
        {
            if (def == null || inst == null)
            {
                return false;
            }
            inst.Exists = true;
            inst.BuildProgress = 1.0;
            if (def.States.Count > 0 && def.Find(def.InitialState) != null)
            {
                ApplyState(def, inst, def.InitialState);
            }
            return true;
        }

        /// <summary>
        /// 切换状态。规则：
        /// 1. 目标状态必须存在于模板，否则拒绝且实例不变；
        /// 2. 目标与当前相同 → 视为成功、不做任何改动；
        /// 3. 切换时记录 FromState（来源状态）；
        /// 4. 目标状态的数据若还没有，从模板播种一份；已有则保留（切换不丢数据）；
        /// 5. 建造进度不受影响。
        /// </summary>
        public static bool TrySetState(StateMachineDef def, NodeStateInstance inst, string target, out string? error)
        {
            error = null;
            if (def == null || inst == null)
            {
                error = "InvalidArgument";
                return false;
            }
            if (def.States.Count == 0)
            {
                error = "NoStates";
                return false;
            }
            if (string.IsNullOrEmpty(target) || def.Find(target) == null)
            {
                error = "UnknownNodeState:" + (target ?? "");
                return false;
            }
            if (string.Equals(inst.CurrentState, target, StringComparison.Ordinal))
            {
                return true;
            }
            ApplyState(def, inst, target);
            return true;
        }

        /// <summary>
        /// 该状态下激活的子节点：
        /// - null → 返回 null，表示“全部子节点”（调用方自行展开）；
        /// - 否则返回状态里列出的子节点 id（大小写敏感）。
        /// </summary>
        public static List<string>? ActiveChildren(StateMachineDef def, NodeStateInstance inst)
        {
            if (def == null || inst == null || inst.CurrentState == null)
            {
                return null;
            }
            StateDef? s = def.Find(inst.CurrentState);
            return s?.ActiveChildren;
        }

        /// <summary>内部：记录来源、设定当前状态、播种该状态的数据。</summary>
        private static void ApplyState(StateMachineDef def, NodeStateInstance inst, string target)
        {
            StateDef? next = def.Find(target);
            if (next == null)
            {
                return;
            }
            string? previous = inst.CurrentState;
            if (previous != null && !string.Equals(previous, target, StringComparison.Ordinal))
            {
                inst.FromState = previous;
            }
            inst.CurrentState = target;
            if (!inst.DataByState.ContainsKey(target))
            {
                inst.DataByState[target] = CloneAspects(next.Aspects);
            }
        }

        /// <summary>深拷贝一组 aspect，避免实例数据与模板共享引用。</summary>
        private static List<MegaAspect> CloneAspects(List<MegaAspect> source)
        {
            var copy = new List<MegaAspect>(source.Count);
            foreach (MegaAspect a in source)
            {
                var cloned = new MegaAspect { Name = a.Name, OverrideParent = a.OverrideParent };
                foreach (KeyValuePair<string, string> kv in a.Values)
                {
                    cloned.Values[kv.Key] = kv.Value;
                }
                copy.Add(cloned);
            }
            return copy;
        }
    }
}
