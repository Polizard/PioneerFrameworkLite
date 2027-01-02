// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：7b5b974
using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>一条资源需求（插桩：只描述"要什么、多少"，扣不扣由域决定）。</summary>
    public sealed class ResourceAmount
    {
        /// <summary>资源 Def 名（不解析成 Def，保持纯数据）。</summary>
        public string DefName { get; set; } = "";

        public int Count { get; set; }
    }

    /// <summary>
    /// 节点的基础玩法数据（插桩，2026-11-26 用户要求）。
    ///
    /// 为什么先插桩：工程量/血量/资源这些字段最终由别的成员的桥接实现，
    /// 现阶段只把**数据形态与读取路径**立起来，逻辑留空（不接就不会有假的游戏体验）。
    ///
    /// 约定：
    /// - 纯数据，不引用引擎；只能通过命令写（模板只读）；
    /// - <see cref="Extensions"/> 是扩展接口的落点：第三方把"自己那套玩法参数"塞进来，
    ///   框架不解释键值；
    /// - 数值语义：<see cref="WorkAmount"/> 是总工程量（工作单位），
    ///   <see cref="MaxHp"/> 是耐久上限，都允许 0（= 不参与该系统）。
    /// </summary>
    public sealed class NodeBasicData
    {
        /// <summary>巨构/节点标识（对外展示与存档引用都用它，不是 defName）。</summary>
        public string MegaId { get; set; } = "";

        /// <summary>总工程量（工作单位；0 = 不需要施工）。</summary>
        public decimal WorkAmount { get; set; }

        /// <summary>耐久上限（0 = 不参与耐久系统）。</summary>
        public float MaxHp { get; set; }

        /// <summary>所需资源列表（可为空）。</summary>
        public List<ResourceAmount> Resources { get; set; } = new List<ResourceAmount>();

        /// <summary>扩展接口：键值对，框架不解释；给别的成员挂自己的玩法参数。</summary>
        public Dictionary<string, string> Extensions { get; set; } = new Dictionary<string, string>();
    }

    /// <summary>
    /// 基础数据的专业逻辑块（插桩契约）：
    /// 别的成员实现它就能接管"工程量怎么涨、血量怎么扣、资源怎么收"，
    /// 框架只负责把 <see cref="NodeBasicData"/> 交给它。
    /// </summary>
    public interface INodeBasicProvider
    {
        /// <summary>稳定 id，与 Extensions 里的键对应。</summary>
        string Id { get; }

        /// <summary>纯校验（不产生副作用）。</summary>
        FrameworkResult Validate(NodeBasicData data);

        /// <summary>实现方自述是否已就绪；未就绪时框架只读数据、不调用后续逻辑。</summary>
        bool IsAvailable(NodeBasicData data);
    }

    /// <summary>基础数据逻辑块的注册表（插桩：先能注册，还没有内置实现）。</summary>
    public sealed class NodeBasicProviderRegistry
    {
        public const string Duplicate = "DuplicateNodeBasicProvider";
        public const string Invalid = "InvalidNodeBasicProvider";

        private readonly Dictionary<string, INodeBasicProvider> providers =
            new Dictionary<string, INodeBasicProvider>(StringComparer.Ordinal);

        public IReadOnlyList<string> KnownIds => new List<string>(providers.Keys);

        public FrameworkResult Register(INodeBasicProvider? provider)
        {
            if (provider == null || string.IsNullOrWhiteSpace(provider.Id))
            {
                return FrameworkResult.Reject(Invalid);
            }
            if (providers.ContainsKey(provider.Id))
            {
                return FrameworkResult.Reject(Duplicate, provider.Id);
            }
            providers[provider.Id] = provider;
            return FrameworkResult.Ok(provider.Id);
        }

        public INodeBasicProvider? Find(string? id)
            => string.IsNullOrEmpty(id) ? null : providers.GetValueOrDefault(id!);
    }
}
