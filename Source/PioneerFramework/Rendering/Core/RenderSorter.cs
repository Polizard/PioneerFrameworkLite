// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：786f799
using System;
using System.Collections.Generic;

namespace PioneerFramework.Rendering
{
    /// <summary>
    /// 绘制顺序的**纯函数**（无状态、无引擎）：给定一组 <see cref="RenderItem"/>，
    /// 产出"本帧该按什么顺序画"。
    ///
    /// 定序规则（四段，全部可比、可传递，所以排序结果跨帧稳定）：
    /// 1. 带次：<see cref="RenderBand"/> 数值小的先画（背景 → 本体 → 地形 → 覆盖 → 幽灵 → 高亮）；
    /// 2. 带内手序：<see cref="RenderItem.Priority"/> 小的先画；
    /// 3. 距离桶：半透明带**远→近**、不透明带**近→远**；桶号由
    ///    <see cref="RenderHysteresis.Update"/> 带滞回地维护，桶内不比距离（防抖）；
    /// 4. 稳定 id：最后兜底，保证任意两帧、任意机器上的顺序唯一。
    ///
    /// 为什么不像传统渲染器那样"每帧交出排好序的 draw 列表"：1.7 的引擎自己按
    /// <c>DrawSortKey</c> 排序（反编译取证：队列 13 位 + 半透明标志 + pipeline + queueOrder），
    /// 我们**只负责把顺序喂进队列槽位**（见 <see cref="RenderBands.QueueForSlot"/>），
    /// 这样交上去的每条 draw 都落在确定的队列上，引擎的排序结果就等于本函数的结论。
    /// </summary>
    public static class RenderSorter
    {
        /// <summary>全序比较：&lt;0 表示 <paramref name="a"/> 先画。</summary>
        public static int Compare(in RenderItem a, in RenderItem b)
        {
            int byBand = ((int)a.Band).CompareTo((int)b.Band);
            if (byBand != 0)
            {
                return byBand;
            }

            int byPriority = a.Priority.CompareTo(b.Priority);
            if (byPriority != 0)
            {
                return byPriority;
            }

            // 半透明：桶号大的（更远）先画；不透明：桶号小的（更近）先画。
            int byBucket = RenderBands.IsTransparent(a.Band)
                ? b.DistanceBucket.CompareTo(a.DistanceBucket)
                : a.DistanceBucket.CompareTo(b.DistanceBucket);
            if (byBucket != 0)
            {
                return byBucket;
            }

            return a.StableId.CompareTo(b.StableId);
        }

        /// <summary>
        /// 把 <paramref name="items"/> 的**下标**排进 <paramref name="order"/>（不复制条目本身）。
        /// <paramref name="order"/> 会被清空后重填，长度等于条目数。
        /// </summary>
        public static void SortIndices(List<int> order, IReadOnlyList<RenderItem> items)
        {
            ArgumentNullException.ThrowIfNull(order);
            ArgumentNullException.ThrowIfNull(items);

            order.Clear();
            for (int i = 0; i < items.Count; i++)
            {
                order.Add(i);
            }

            order.Sort((left, right) =>
            {
                RenderItem a = items[left];
                RenderItem b = items[right];
                return Compare(in a, in b);
            });
        }

        /// <summary>
        /// 排序后第 n 个画的 draw 用第 n 个队列槽位（越界由 <see cref="RenderBands.QueueForSlot"/> 夹住）。
        /// </summary>
        public static int SlotForRank(int rank) => rank < 0 ? 0 : rank;

        /// <summary>
        /// 同带内的槽位分配（**溢出也不丢顺序**）：draw 数不超过槽位数时一对一；
        /// 超过时把 <paramref name="rank"/> 按比例铺到全部槽位上。
        ///
        /// 为什么不能像以前那样直接夹住：带只有固定槽位（<see cref="RenderBands.SlotCount"/>，
        /// 例如 <see cref="RenderBand.StructureOpaque"/> 只有 100 个），实机壳层有 152 笔 draw，
        /// 夹住会让后 52 笔**全部落在同一个队列**（E4 的"同队列抢先后"）。不透明带现在靠深度测试
        /// 兜住看不出问题，一旦同类几何落到半透明带就会重新长出穿插。
        /// 按比例铺开后，任意两笔的槽位仍然"先画的 rank 不大于后画的"，只是相邻若干笔可能共享一个队列。
        /// </summary>
        public static int SlotForRank(int rank, int count, int slotCount)
        {
            if (slotCount <= 1)
            {
                return 0;
            }
            if (rank < 0)
            {
                rank = 0;
            }
            if (count <= slotCount)
            {
                return rank < slotCount ? rank : slotCount - 1;
            }

            long slot = (long)rank * (slotCount - 1) / (count - 1);
            return (int)slot;
        }
    }
}
