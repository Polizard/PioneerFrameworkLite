using System;
using System.Collections.Generic;
using System.Globalization;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 一个命名数据块（aspect），例如 shipyard / storage / power。
    ///
    /// 语义：
    /// 1. 值统一是字符串，由消费方解释（数值消费方用不变量区域解析，避免本地化差异）；
    /// 2. <see cref="OverrideParent"/> = true 表示“不从父节点继承任何字段”，
    ///    用于表达“这里完全换一套配置”；
    /// 3. 未知 aspect 不报错，查不到就是 null。
    /// </summary>
    public sealed class MegaAspect
    {
        /// <summary>aspect 名，全局按名字匹配（区分大小写）。</summary>
        public string Name { get; set; } = "";

        /// <summary>true = 子节点这一块不与父节点合并；false = 子覆盖同名字段、保留父的其它字段。</summary>
        public bool OverrideParent { get; set; }

        /// <summary>字段表。键区分大小写；消费方按需解释。</summary>
        public Dictionary<string, string> Values { get; set; } = new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>取一个字段；不存在返回 null。</summary>
        public string? Value(string key)
        {
            if (key == null)
            {
                return null;
            }
            return Values.TryGetValue(key, out string? v) ? v : null;
        }
    }

    /// <summary>
    /// 参与 aspect 解析的节点。只保留解析需要的三样：id、父 id、自己声明的 aspect。
    /// 与 PFL 的节点模型解耦，便于纯测试与后续挂载。
    /// </summary>
    public sealed class AspectNode
    {
        public string Id { get; set; } = "";

        /// <summary>父节点 id；null = 根。</summary>
        public string? ParentId { get; set; }

        /// <summary>本节点自己声明的 aspect（不一定包含父节点有的那些）。</summary>
        public List<MegaAspect> Aspects { get; set; } = new List<MegaAspect>();

        /// <summary>按名字取自己声明的 aspect；没有返回 null。</summary>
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
    /// aspect 的解析器：自用 → 继承（父链）→ 聚合（子树）。
    ///
    /// 三个概念不要混：
    /// - 自用：节点自己声明的值，优先级最高；
    /// - 继承：自己没写，就沿父链向上找最近的声明（父 → 祖父 → 根）；
    /// - 聚合：选中整体时向下统计，**不参与取值**，只用于“整体视角”。
    ///
    /// 防御：父链出现环、父 id 不存在、值不是数字——都不抛异常，按“查不到/跳过”处理。
    /// </summary>
    public sealed class AspectTree
    {
        /// <summary>父链最大深度，超过视为环或损坏，停止向上查找。</summary>
        public const int MaxDepth = 64;

        private readonly Dictionary<string, AspectNode> byId = new Dictionary<string, AspectNode>(StringComparer.Ordinal);

        /// <summary>已登记的节点（按登记顺序）。</summary>
        public List<AspectNode> Nodes { get; } = new List<AspectNode>();

        /// <summary>登记一个节点；id 重复或为空时返回 false（调用方负责记录日志）。</summary>
        public bool Add(AspectNode node)
        {
            if (node == null || string.IsNullOrEmpty(node.Id))
            {
                return false;
            }
            if (byId.ContainsKey(node.Id))
            {
                return false;
            }
            byId[node.Id] = node;
            Nodes.Add(node);
            return true;
        }

        public AspectNode? Node(string id)
        {
            if (id == null)
            {
                return null;
            }
            return byId.TryGetValue(id, out AspectNode? n) ? n : null;
        }

        /// <summary>直接子节点（一次线性扫描；节点数很少，不做索引）。</summary>
        public List<AspectNode> Children(string id)
        {
            var list = new List<AspectNode>();
            foreach (AspectNode n in Nodes)
            {
                if (string.Equals(n.ParentId, id, StringComparison.Ordinal))
                {
                    list.Add(n);
                }
            }
            return list;
        }

        /// <summary>
        /// 解析某节点上某个 aspect 的“有效值”：自用 → 父链继承。
        /// 没有任何节点声明过该 aspect 时返回 null。
        /// 若某一层 aspect 的 OverrideParent = true，则丢弃更上层的继承结果。
        /// </summary>
        public MegaAspect? Resolve(string nodeId, string aspectName)
        {
            List<AspectNode>? chain = Chain(nodeId);
            if (chain == null)
            {
                return null;
            }
            var merged = new Dictionary<string, string>(StringComparer.Ordinal);
            bool any = false;
            foreach (AspectNode n in chain)
            {
                MegaAspect? declared = n.Aspect(aspectName);
                if (declared == null)
                {
                    continue;
                }
                any = true;
                if (declared.OverrideParent)
                {
                    merged.Clear();
                }
                foreach (KeyValuePair<string, string> kv in declared.Values)
                {
                    merged[kv.Key] = kv.Value;
                }
            }
            if (!any)
            {
                return null;
            }
            var result = new MegaAspect { Name = aspectName };
            foreach (KeyValuePair<string, string> kv in merged)
            {
                result.Values[kv.Key] = kv.Value;
            }
            return result;
        }

        /// <summary>解析单个字段；不存在返回 null。</summary>
        public string? Value(string nodeId, string aspectName, string key)
        {
            MegaAspect? aspect = Resolve(nodeId, aspectName);
            return aspect?.Value(key);
        }

        /// <summary>
        /// 聚合：把子树里“自己声明了该 aspect”的节点的某个数值字段加起来。
        ///
        /// 规则：
        /// 1. 只统计自己声明该 aspect 的节点，避免父节点声明、子节点继承导致的重复计数；
        /// 2. 每个节点取值时，自己的字段优先，没有才向上继承（与 <see cref="Resolve"/> 一致）；
        /// 3. 不是数字的字段跳过；节点缺失/父链成环不影响其它节点。
        /// </summary>
        public double AggregateSum(string nodeId, string aspectName, string key)
        {
            List<AspectNode> subtree = Subtree(nodeId);
            double sum = 0;
            foreach (AspectNode n in subtree)
            {
                if (n.Aspect(aspectName) == null)
                {
                    continue;
                }
                string? raw = Value(n.Id, aspectName, key);
                if (raw == null)
                {
                    continue;
                }
                if (double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                {
                    sum += v;
                }
            }
            return sum;
        }

        /// <summary>聚合：子树里自己声明了该 aspect 的节点列表（用于“整体有几处”）。</summary>
        public List<AspectNode> FindInSubtree(string nodeId, string aspectName)
        {
            var list = new List<AspectNode>();
            foreach (AspectNode n in Subtree(nodeId))
            {
                if (n.Aspect(aspectName) != null)
                {
                    list.Add(n);
                }
            }
            return list;
        }

        /// <summary>子树（含自己），按父链反查；父 id 断链的节点不会被纳入。</summary>
        public List<AspectNode> Subtree(string nodeId)
        {
            var result = new List<AspectNode>();
            AspectNode? root = Node(nodeId);
            if (root == null)
            {
                return result;
            }
            result.Add(root);
            for (int i = 0; i < result.Count; i++)
            {
                string id = result[i].Id;
                foreach (AspectNode n in Nodes)
                {
                    if (string.Equals(n.ParentId, id, StringComparison.Ordinal) && !result.Contains(n))
                    {
                        result.Add(n);
                    }
                }
                if (result.Count > 100000)
                {
                    break;   // 防御：损坏数据不应拖垮调用方
                }
            }
            return result;
        }

        /// <summary>从节点到根的链（根在前）；父 id 不存在或成环时提前停止并返回 null（视为不可解析）。</summary>
        private List<AspectNode>? Chain(string nodeId)
        {
            var chain = new List<AspectNode>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            AspectNode? cur = Node(nodeId);
            if (cur == null)
            {
                return null;
            }
            while (cur != null)
            {
                if (!seen.Add(cur.Id) || chain.Count > MaxDepth)
                {
                    return null;    // 成环或过深：按“不可解析”处理，不抛异常
                }
                chain.Add(cur);
                if (cur.ParentId == null)
                {
                    break;
                }
                cur = Node(cur.ParentId);
            }
            chain.Reverse();
            return chain;
        }
    }
}
