// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：3056e7f
using System;
using System.Collections.Generic;
using System.Globalization;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 一批操作后的 id 去向（计划 §四/§八，**交换删除**语义：删 id k 时把当前最后一个活格搬到 k，再缩一格）：
    /// <list type="bullet">
    /// <item><see cref="MapOld"/>(旧 id) → 新 id；该旧格被删则返回 -1（<see cref="IsDeleted"/> 为真）；</item>
    /// <item><see cref="TryMapAdded"/>(新句柄) → 本批新增格最终分到的 id；</item>
    /// <item>调用方与参与者只看这份映射，不假设"后面的格整体前移"。</item>
    /// </list>
    /// 由 <see cref="PlanetTileDraft.Apply"/> 在成功结果里给出；失败结果没有 remap。
    /// </summary>
    public sealed class TileIdRemap
    {
        private readonly int[] oldToNew;
        private readonly Dictionary<int, int> addedBySequence;

        internal TileIdRemap(int oldCount, int newCount, int[] oldToNew, Dictionary<int, int> addedBySequence)
        {
            if (oldToNew.Length != oldCount)
            {
                throw new ArgumentException("oldToNew 长度必须等于旧格数", nameof(oldToNew));
            }
            this.oldToNew = oldToNew;
            this.addedBySequence = addedBySequence;
            NewCount = newCount;
        }

        /// <summary>操作前的格数（旧 id 范围 [0, OldCount)）。</summary>
        public int OldCount => oldToNew.Length;

        /// <summary>操作后的格数（新 id 范围 [0, NewCount)）。</summary>
        public int NewCount { get; }

        /// <summary>旧 id → 新 id；-1 = 该格已被删除。越界抛 <see cref="ArgumentOutOfRangeException"/>。</summary>
        public int MapOld(int oldId)
        {
            if (oldId < 0 || oldId >= oldToNew.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(oldId), "旧 id 越界：" + oldId.ToString(CultureInfo.InvariantCulture));
            }
            return oldToNew[oldId];
        }

        /// <summary>旧 id 是否已被删除（旧 id 越界抛）。</summary>
        public bool IsDeleted(int oldId) => MapOld(oldId) < 0;

        /// <summary>旧 id → 新 id；越界或已删除返回 false（newId = -1）。</summary>
        public bool TryMapOld(int oldId, out int newId)
        {
            if (oldId < 0 || oldId >= oldToNew.Length)
            {
                newId = -1;
                return false;
            }
            newId = oldToNew[oldId];
            return newId >= 0;
        }

        /// <summary>本批新增句柄 → 最终 id；不是本批新增（或是已有格句柄）返回 false。</summary>
        public bool TryMapAdded(TileHandle handle, out int newId)
        {
            if (handle.IsExisting || !addedBySequence.TryGetValue(handle.AddedSequence, out newId))
            {
                newId = -1;
                return false;
            }
            return true;
        }

        /// <summary>旧 id 的去向表只读视图（下标 = 旧 id；-1 = 已删除）。</summary>
        public IReadOnlyList<int> OldToNew => oldToNew;
    }
}
