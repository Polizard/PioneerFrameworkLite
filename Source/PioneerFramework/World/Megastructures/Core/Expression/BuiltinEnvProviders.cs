// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：8a28c7f
using System;
using System.Collections.Concurrent;
using System.Reflection;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 内置 provider ①：世界量，前缀 `world.`。
    ///
    /// 这一层**只知道语义、不碰引擎**（`Megastructures/Core` 是 DATA 分区，见
    /// `tools/check-stage-deps.ps1`）：真正的 `Find.World` / `Find.TickManager` 读取由
    /// `EnvProviderWiring`（Adapters）在 Mod 构造时以委托注入。
    ///
    /// 能读的量（本轮只有这两个，不做白名单）：
    /// · `world.seed`  —— 世界种子（1.7 的 `WorldInfo` 没有 int seed，由 seedString 稳定哈希得到，
    ///                    与 `CelestialWorldBootstrapHooks` 同一条推导）；世界不在 ⇒ false。
    /// · `world.tick`  —— 当前 tick；没有 TickManager ⇒ false。
    /// </summary>
    public sealed class WorldEnvProvider : IEnvironmentProvider
    {
        public const string PrefixValue = "world.";

        private readonly Func<double?> seed;
        private readonly Func<double?> tick;

        public WorldEnvProvider(Func<double?> seedSource, Func<double?> tickSource)
        {
            seed = seedSource ?? throw new ArgumentNullException(nameof(seedSource));
            tick = tickSource ?? throw new ArgumentNullException(nameof(tickSource));
        }

        public string Prefix => PrefixValue;

        public bool TryGet(string key, out double value)
        {
            value = 0;
            double? read = key switch
            {
                "seed" => seed(),
                "tick" => tick(),
                _ => null,
            };
            if (!read.HasValue)
            {
                return false;
            }
            value = read.Value;
            return true;
        }
    }

    /// <summary>
    /// 内置 provider ②：Def 字段，前缀 `def.`。
    ///
    /// key = `&lt;defName&gt;.&lt;field&gt;`（defName 里允许带 '.'，所以按**最后一个** '.' 切字段名；
    /// 字段名本身不会带 '.'）。只读 **public 实例数值字段**，反射取不到/类型非数值 ⇒ false，不抛。
    ///
    /// 与 ① 同理：这一层只认"按名字拿一个对象"的委托，`DefDatabase` 的查找放在
    /// `EnvProviderWiring`，保持 Core 分区 engine-free。
    /// </summary>
    public sealed class DefEnvProvider : IEnvironmentProvider
    {
        public const string PrefixValue = "def.";

        private static readonly ConcurrentDictionary<(Type Type, string Field), FieldInfo?> fieldCache =
            new ConcurrentDictionary<(Type, string), FieldInfo?>();

        private readonly Func<string, object?> findDef;

        /// <param name="findDef">按 defName 取 Def 对象；取不到返回 null。</param>
        public DefEnvProvider(Func<string, object?> findDef)
        {
            this.findDef = findDef ?? throw new ArgumentNullException(nameof(findDef));
        }

        public string Prefix => PrefixValue;

        public bool TryGet(string key, out double value)
        {
            value = 0;
            if (string.IsNullOrEmpty(key))
            {
                return false;
            }
            int split = key.LastIndexOf('.');
            if (split <= 0 || split >= key.Length - 1)
            {
                return false;
            }
            string defName = key.Substring(0, split);
            string fieldName = key.Substring(split + 1);
            try
            {
                object? target = findDef(defName);
                if (target == null)
                {
                    return false;
                }
                FieldInfo? field = FieldOf(target.GetType(), fieldName);
                if (field == null)
                {
                    return false;
                }
                object? raw = field.GetValue(target);
                if (raw == null)
                {
                    return false;
                }
                return TryToDouble(raw, out value);
            }
            catch (Exception)
            {
                // 探测语义：反射失败不抛（用户定稿："取不到返回 false；反射失败不抛"）
                value = 0;
                return false;
            }
        }

        private static FieldInfo? FieldOf(Type type, string fieldName)
        {
            return fieldCache.GetOrAdd((type, fieldName), static pair =>
            {
                try
                {
                    return pair.Type.GetField(pair.Field, BindingFlags.Public | BindingFlags.Instance);
                }
                catch (Exception)
                {
                    return null;
                }
            });
        }

        private static bool TryToDouble(object raw, out double value)
        {
            switch (raw)
            {
                case double d: value = d; return true;
                case float f: value = f; return true;
                case int i: value = i; return true;
                case long l: value = l; return true;
                case short s: value = s; return true;
                case sbyte sb: value = sb; return true;
                case byte b: value = b; return true;
                case ushort us: value = us; return true;
                case uint ui: value = ui; return true;
                case ulong ul: value = ul; return true;
                case decimal m: value = (double)m; return true;
                default: value = 0; return false;
            }
        }
    }
}
