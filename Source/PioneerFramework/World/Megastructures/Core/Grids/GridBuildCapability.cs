using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace PioneerFramework.Megastructures
{
    /// <summary>一个建造任务的存档形态：位置 + 建筑类型 + 已完成工时 / 总工时。</summary>
    public sealed class GridBuildTask
    {
        [JsonPropertyName("x")] public int X { get; set; }
        [JsonPropertyName("y")] public int Y { get; set; }
        [JsonPropertyName("t")] public string Type { get; set; } = "";
        [JsonPropertyName("w")] public double Work { get; set; }
        [JsonPropertyName("n")] public double Total { get; set; }
    }

    /// <summary>
    /// 建造进度 payload（独立于拓扑 payload）。
    ///
    /// 为什么单独一个：
    /// - 拓扑变化少、体积大；建造进度变化频繁、体积小；
    /// - 两者各自 1 MiB 上限、各自版本号，互不影响；
    /// - 建造是“按 tick 结算”的动态数据，和静态拓扑分开更符合 PFL 的 capability 划分。
    /// </summary>
    public sealed class GridBuildPayload
    {
        public const int CurrentVersion = 1;

        [JsonPropertyName("v")] public int Version { get; set; } = CurrentVersion;

        /// <summary>每 tick 推进的工时（必须 &gt; 0）。</summary>
        [JsonPropertyName("s")] public double Speed { get; set; } = 1.0;

        /// <summary>进行中的任务；顺序稳定，先来先做。</summary>
        [JsonPropertyName("q")] public List<GridBuildTask> Tasks { get; set; } = new List<GridBuildTask>();

        /// <summary>已完成的任务（保留位置与类型，供 UI 显示/拆除）。</summary>
        [JsonPropertyName("d")] public List<GridBuildTask> Done { get; set; } = new List<GridBuildTask>();
    }

    /// <summary>
    /// 建造进度的 capability 实现。
    ///
    /// 确定性约束（PFL 的硬性要求）：
    /// - 只依赖 <paramref name="elapsedTicks"/> 与 payload，不读真实时间；
    /// - 给定同样的输入序列，输出 payload 字符串逐字节相同（便于对拍）；
    /// - 查询（Validate / TryDecode）不修改任何状态。
    ///
    /// 结算规则：
    /// - 每个 tick 产出 Speed 点工时；
    /// - 优先完成队首任务，完成后剩余工时继续投入下一个任务（结转，不浪费）；
    /// - 任务完成即从队列移除、进入 Done。
    ///
    /// 错误码：EmptyPayload / MalformedPayload / UnsupportedPayloadVersion:N /
    /// NegativeSpeed / NegativeWork / InvalidTotal
    /// </summary>
    public sealed class GridBuildCapability : IStructureCapability
    {
        /// <summary>capability id；写进存档，发布后不要改。</summary>
        public const string HandlerId = "pioneer.gridbuild";

        public FrameworkResult Validate(string payload)
        {
            if (!TryDecode(payload, out GridBuildPayload? data, out string? error))
            {
                return FrameworkResult.Reject(error ?? "InvalidPayload");
            }
            return FrameworkResult.Ok();
        }

        public string Advance(CapabilityContext context, string payload, long elapsedTicks)
        {
            if (!TryDecode(payload, out GridBuildPayload? data, out string? _) || data == null)
            {
                // 不可解析时原样返回：由调度器根据 Validate 的结果负责标记阻塞，不在此处改状态
                return payload;
            }
            if (elapsedTicks <= 0 || data.Speed <= 0 || data.Tasks.Count == 0)
            {
                return payload;
            }

            double budget = data.Speed * elapsedTicks;
            while (budget > 0 && data.Tasks.Count > 0)
            {
                GridBuildTask task = data.Tasks[0];
                double remaining = task.Total - task.Work;
                if (remaining <= 0)
                {
                    data.Tasks.RemoveAt(0);
                    data.Done.Add(task);
                    continue;
                }
                double step = Math.Min(remaining, budget);
                task.Work += step;
                budget -= step;
                if (task.Work >= task.Total - 1e-9)
                {
                    task.Work = task.Total;
                    data.Tasks.RemoveAt(0);
                    data.Done.Add(task);
                }
            }
            return MegastructureCodec.Encode(data);
        }

        /// <summary>解码并校验；失败时返回稳定错误码（调用方负责记录日志）。</summary>
        public static bool TryDecode(string payload, out GridBuildPayload? data, out string? error)
        {
            data = null;
            error = null;
            if (string.IsNullOrWhiteSpace(payload))
            {
                error = "EmptyPayload";
                return false;
            }
            GridBuildPayload? decoded;
            try
            {
                decoded = MegastructureCodec.Read<GridBuildPayload>(payload);
            }
            catch (Exception)
            {
                error = "MalformedPayload";
                return false;
            }
            if (decoded == null)
            {
                error = "MalformedPayload";
                return false;
            }
            if (decoded.Version != GridBuildPayload.CurrentVersion)
            {
                error = "UnsupportedPayloadVersion:" + decoded.Version;
                return false;
            }
            if (decoded.Speed <= 0)
            {
                error = "NegativeSpeed";
                return false;
            }
            foreach (GridBuildTask t in decoded.Tasks)
            {
                if (t.Work < 0)
                {
                    error = "NegativeWork";
                    return false;
                }
                if (t.Total <= 0)
                {
                    error = "InvalidTotal";
                    return false;
                }
                if (t.Work > t.Total)
                {
                    error = "WorkExceedsTotal";
                    return false;
                }
            }
            data = decoded;
            return true;
        }
    }
}
