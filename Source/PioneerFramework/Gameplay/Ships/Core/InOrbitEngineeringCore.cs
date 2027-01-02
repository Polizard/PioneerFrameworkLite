using System;
using System.Collections.Generic;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 在轨工程目标/执行者引用（阶段二 §在轨工程接口最小范围）：复用航天器、Part 与设备标识。
    /// 只描述“谁对谁”，不包含捕获/拖带等具体作业语义；子模组操作自行解释自己的目标。
    /// </summary>
    public struct InOrbitEngineeringTargetRef
    {
        public int craftId;
        /// <summary>可选：已安装 Part 的 instanceId；空 = 以整艘航天器为目标。</summary>
        public string partInstanceId;
        /// <summary>可选：设备/建筑的子模组标识或 Thing ID 字符串（由操作自行解释）。</summary>
        public string deviceId;

        public InOrbitEngineeringTargetRef(int craftId, string partInstanceId = "", string deviceId = "")
        {
            this.craftId = craftId;
            this.partInstanceId = partInstanceId ?? "";
            this.deviceId = deviceId ?? "";
        }

        public bool IsPartTarget => !string.IsNullOrEmpty(partInstanceId);
    }

    /// <summary>执行前可用性：available + 逐项可读原因（不可执行时 reasons 非空）。</summary>
    public sealed class EngineeringAvailability
    {
        public bool available;
        public List<string> reasons = new();
        public string summary = "";

        public static EngineeringAvailability Ok(string summary = "")
            => new() { available = true, summary = summary ?? "" };

        public static EngineeringAvailability No(params string[] reasons)
        {
            var a = new EngineeringAvailability { available = false };
            if (reasons != null) foreach (string r in reasons) if (!string.IsNullOrWhiteSpace(r)) a.reasons.Add(r);
            a.summary = a.reasons.Count > 0 ? string.Join("；", a.reasons) : "当前不可执行。";
            return a;
        }

        public EngineeringAvailability AddReason(string reason)
        {
            if (string.IsNullOrWhiteSpace(reason)) return this;
            reasons.Add(reason);
            available = false;
            summary = string.Join("；", reasons);
            return this;
        }
    }

    /// <summary>执行结果：成功/失败原因 + 证据 + 可追踪的长时任务句柄（若有）。</summary>
    public sealed class InOrbitEngineeringOperationResult
    {
        public bool success;
        public string code = "";
        public string message = "";
        public List<string> evidence = new();
        /// <summary>true = 操作已受理但尚未完成，由任务/子模组按 trackingId 继续跟踪。</summary>
        public bool longRunning;
        public string trackingId = "";
        public string operationId = "";

        public static InOrbitEngineeringOperationResult Ok(string message, params string[] evidence)
        {
            var r = new InOrbitEngineeringOperationResult { success = true, message = message ?? "" };
            if (evidence != null) foreach (string e in evidence) if (!string.IsNullOrWhiteSpace(e)) r.evidence.Add(e);
            return r;
        }

        public static InOrbitEngineeringOperationResult Fail(string code, string message, params string[] evidence)
        {
            var r = new InOrbitEngineeringOperationResult { success = false, code = code ?? "failed", message = message ?? "" };
            if (evidence != null) foreach (string e in evidence) if (!string.IsNullOrWhiteSpace(e)) r.evidence.Add(e);
            return r;
        }
    }

    /// <summary>执行前解析出的纯快照：真实存在性、能力、名称与缺失原因；供子模组查询/操作判断，不替代运行时复核。</summary>
    public sealed class InOrbitEngineeringRequest
    {
        public int executorCraftId = -1;
        public bool executorExists;
        public bool executorOperational;
        public string executorName = "";
        public CraftCapabilities executorCapabilities;
        public int executorMapId = -1;

        public InOrbitEngineeringTargetRef target;
        public bool targetExists;
        public bool targetOperational;
        public string targetName = "";
        public int targetMapId = -1;
        public bool targetPartResolved;
        public string targetPartDefName = "";
        public string targetPartInstanceId = "";
        public string targetDeviceId = "";

        public List<string> notes = new();
    }

    /// <summary>
    /// 在轨工程操作扩展点（阶段二）：子模组注册操作及其适用目标，提供条件查询与执行。
    /// 框架只做发现/可用性汇总/执行前复核/结果回报；不提供捕获、拖带、牵引、施工无人机或拆解工序，
    /// 也不因正常对接自动授予任何工程操作。长时作业可在 Execute 中返回 longRunning + trackingId 交给任务系统。
    /// </summary>
    public interface IInOrbitEngineeringOperation
    {
        string Id { get; }
        string Label { get; }
        string Description { get; }
        /// <summary>执行者必须具备的能力（例如 OrbitalEngineering；None = 不额外要求，仍须子模组自己的设备判断）。</summary>
        CraftCapabilities RequiredExecutorCapabilities { get; }
        /// <summary>该操作是否适用于此目标（框架先判定；不适用会在 Query 中说明）。</summary>
        bool AppliesTo(InOrbitEngineeringRequest request);
        /// <summary>动态条件（目标状态、设备、消耗品、条件开关等）；不可用必须给出具体原因。</summary>
        EngineeringAvailability CheckAvailability(InOrbitEngineeringRequest request);
        /// <summary>执行操作。实现内应再次校验条件；失败返回失败结果，不抛异常。框架在调用前后都会复核目标存在性。</summary>
        InOrbitEngineeringOperationResult Execute(InOrbitEngineeringRequest request);
    }

    /// <summary>在轨工程操作注册表（纯核，默认空）。没有作业子模组注册时不存在任何工程能力。</summary>
    public static class InOrbitEngineeringRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, IInOrbitEngineeringOperation> operations = new(StringComparer.Ordinal);

        public static IReadOnlyList<IInOrbitEngineeringOperation> Operations
        {
            get
            {
                lock (sync)
                {
                    var list = new List<IInOrbitEngineeringOperation>(operations.Values);
                    list.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
                    return list;
                }
            }
        }

        public static bool Register(IInOrbitEngineeringOperation operation, out string error)
        {
            error = "";
            if (operation == null) { error = "操作不能为空。"; return false; }
            string id = operation.Id ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "操作必须提供稳定 Id。"; return false; }
            lock (sync)
            {
                if (operations.ContainsKey(id)) { error = $"操作 Id `{id}` 已注册。"; return false; }
                operations[id] = operation;
            }
            return true;
        }

        public static bool Unregister(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return operations.Remove(id);
        }

        public static void Clear()
        {
            lock (sync) operations.Clear();
        }

        public static IInOrbitEngineeringOperation? Find(string? id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            lock (sync) return operations.TryGetValue(id!, out IInOrbitEngineeringOperation? op) ? op : null;
        }

        public static bool Contains(string? id) => Find(id) != null;
    }
}
