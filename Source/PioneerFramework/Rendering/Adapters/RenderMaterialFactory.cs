// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：786f799
using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace PioneerFramework.Rendering
{
    /// <summary>
    /// 独占材质缓存。**禁止 <c>MaterialPool.MatFrom</c>**（E3：共享材质被调试件改花）。
    ///
    /// 规则：
    /// - 一份 <see cref="MaterialKey"/> 一份材质实例，绝不与外层共享；
    /// - 材质的队列由 <see cref="RenderBands.BaseQueue"/> 决定（带表唯一真值），
    ///   绘制时基类还会再显式传一次队列（双保险，也允许同带内按槽位微调）；
    /// - 键里带了颜色/参数哈希 ⇒ 颜色不同的两份材质不会互相污染。
    ///
    /// 生命周期：跟随绘制层实例（原版基类的 Dispose 非虚方法，材质随层对象一起被丢弃；
    /// 世界重载会重建层，旧的几份材质由引擎回收）。数量上限 = 每层每带每变体一份。
    /// </summary>
    public sealed class RenderMaterialFactory
    {
        private readonly Dictionary<MaterialKey, Material> cache = new();
        private readonly string owner;
        private int created;

        public RenderMaterialFactory(string owner)
        {
            this.owner = string.IsNullOrEmpty(owner) ? "RenderMaterialFactory" : owner;
        }

        /// <summary>已缓存的材质份数（自检/日志用）。</summary>
        public int Count => cache.Count;

        /// <summary>
        /// 取（或建）该键独占的材质。同一个键永远返回同一个实例；
        /// <paramref name="configure"/> 只在该材质第一次创建时调用（用来写 uniform/贴图）。
        /// </summary>
        public Material Get(in MaterialKey key, Shader shader, Action<Material>? configure = null, string? debugName = null)
        {
            ArgumentNullException.ThrowIfNull(shader);
            if (cache.TryGetValue(key, out Material? existing))
            {
                return existing;
            }

            // 自建独占材质：不经过任何共享材质池，写什么都只落在这份材质上。
            Material material = new Material(shader)
            {
                name = $"{owner}_{debugName ?? key.Variant}",
            };
            material.renderQueue = RenderBands.BaseQueue(key.Band);

            if (key.Tint != 0)
            {
                MaterialKey.UnpackTint(key.Tint, out float r, out float g, out float b, out float a);
                material.color = new Color(r, g, b, a);
            }

            configure?.Invoke(material);

            cache[key] = material;
            created++;

            if (created == 1 || created % 32 == 0)
            {
                Log.Message($"[PioneerFramework/Render] 材质工厂 {owner}：已建 {created} 份独占材质（缓存 {cache.Count}）");
            }

            return material;
        }

        /// <summary>该带下现成的材质（没有就是 null；用于调试面板统计）。</summary>
        public Material? TryGet(in MaterialKey key) => cache.TryGetValue(key, out Material? material) ? material : null;
    }
}
