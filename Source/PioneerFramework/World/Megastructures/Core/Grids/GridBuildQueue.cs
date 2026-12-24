using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 建造队列的纯操作：入队、取消、查询占用。
    ///
    /// 为什么单独一层：
    /// - 队列语义（同位置只能有一个任务、取消不改已完成列表）与 UI、渲染无关；
    /// - 放在 Core 里可以被 Pure.Tests 直接覆盖，不必进游戏试；
    /// - 上层（建设窗口 / capability）只做“调用 + 记日志”。
    ///
    /// 错误码：InvalidTotal / DuplicatePosition / EmptyType
    /// </summary>
    public static class GridBuildQueue
    {
        /// <summary>
        /// 在 (x,y) 入队一个建造任务。同位置已有任务时拒绝（不允许并行建造同一格）。
        /// </summary>
        public static bool TryAdd(GridBuildPayload payload, int x, int y, string type, double total,
                                  out GridBuildTask? task, out string? error)
        {
            task = null;
            error = null;
            if (payload == null)
            {
                error = "NullPayload";
                return false;
            }
            if (string.IsNullOrEmpty(type))
            {
                error = "EmptyType";
                return false;
            }
            if (total <= 0)
            {
                error = "InvalidTotal";
                return false;
            }
            if (Find(payload, x, y) != null)
            {
                error = "DuplicatePosition:" + x + "," + y;
                return false;
            }
            task = new GridBuildTask { X = x, Y = y, Type = type, Total = total, Work = 0 };
            payload.Tasks.Add(task);
            return true;
        }

        /// <summary>取消某个位置的“进行中”任务；已完成的不受影响。返回是否真的移除了。</summary>
        public static bool TryCancel(GridBuildPayload payload, int x, int y)
        {
            if (payload == null)
            {
                return false;
            }
            for (int i = 0; i < payload.Tasks.Count; i++)
            {
                if (payload.Tasks[i].X == x && payload.Tasks[i].Y == y)
                {
                    payload.Tasks.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }

        /// <summary>该位置是否被占用（进行中或已完成）。</summary>
        public static bool IsOccupied(GridBuildPayload payload, int x, int y)
        {
            return Find(payload, x, y) != null;
        }

        /// <summary>查找该位置的任务（先查进行中，再查已完成）。</summary>
        public static GridBuildTask? Find(GridBuildPayload payload, int x, int y)
        {
            if (payload == null)
            {
                return null;
            }
            for (int i = 0; i < payload.Tasks.Count; i++)
            {
                if (payload.Tasks[i].X == x && payload.Tasks[i].Y == y)
                {
                    return payload.Tasks[i];
                }
            }
            for (int i = 0; i < payload.Done.Count; i++)
            {
                if (payload.Done[i].X == x && payload.Done[i].Y == y)
                {
                    return payload.Done[i];
                }
            }
            return null;
        }
    }
}
