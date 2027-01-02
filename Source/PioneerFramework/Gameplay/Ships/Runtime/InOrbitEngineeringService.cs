using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>一次在轨工程发现结果：操作是否适用、当前是否可用与原因。</summary>
    public sealed class InOrbitEngineeringOption
    {
        public string operationId = "";
        public string label = "";
        public string description = "";
        public bool applicable;
        public EngineeringAvailability availability = new();
    }

    /// <summary>在轨工程执行/查询历史条目（供管理、任务追溯；不含具体物理作业实现）。</summary>
    public sealed class InOrbitEngineeringRecord : IExposable
    {
        public int sequence;
        public int tick = -1;
        public string operationId = "";
        public int executorCraftId = -1;
        public int targetCraftId = -1;
        public string targetPartId = "";
        public string targetDeviceId = "";
        public bool available;
        public bool success;
        public string code = "";
        public string message = "";
        public List<string> evidence = new();
        public bool longRunning;
        public string trackingId = "";

        public void ExposeData()
        {
            Scribe_Values.Look(ref sequence, "sequence", 0);
            Scribe_Values.Look(ref tick, "tick", -1);
            Scribe_Values.Look(ref operationId, "operationId", "");
            Scribe_Values.Look(ref executorCraftId, "executorCraftId", -1);
            Scribe_Values.Look(ref targetCraftId, "targetCraftId", -1);
            Scribe_Values.Look(ref targetPartId, "targetPartId", "");
            Scribe_Values.Look(ref targetDeviceId, "targetDeviceId", "");
            Scribe_Values.Look(ref available, "available", false);
            Scribe_Values.Look(ref success, "success", false);
            Scribe_Values.Look(ref code, "code", "");
            Scribe_Values.Look(ref message, "message", "");
            Scribe_Collections.Look(ref evidence, "evidence", LookMode.Value);
            Scribe_Values.Look(ref longRunning, "longRunning", false);
            Scribe_Values.Look(ref trackingId, "trackingId", "");
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                evidence ??= new List<string>();
                operationId ??= "";
                targetPartId ??= "";
                targetDeviceId ??= "";
                code ??= "";
                message ??= "";
                trackingId ??= "";
            }
        }
    }

    /// <summary>
    /// 在轨工程运行时入口（阶段二 §在轨工程接口最小范围；验收 S09）。
    /// · 操作只来自子模组注册的 IInOrbitEngineeringOperation；默认注册表为空，不凭空产生工程能力。
    /// · Query 给出可用性与具体原因；Execute 在调用子模组前重新解析执行者/目标、检查能力与操作条件，
    ///   目标消失或条件改变时安全退出并返回失败结果；执行结果/失败原因写入历史，可交任务系统使用。
    /// · 本服务不实现捕获、拖带、牵引、施工无人机或拆解；正常对接不会注册任何操作。
    /// </summary>
    public sealed class InOrbitEngineeringService : GameComponent
    {
        public const int MaxHistory = 256;
        private List<InOrbitEngineeringRecord> history = new();
        private int nextSequence = 1;

        public InOrbitEngineeringService(Game game) { }

        public static InOrbitEngineeringService? Instance => Current.Game?.GetComponent<InOrbitEngineeringService>();

        public static InOrbitEngineeringService Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("InOrbitEngineeringService requires Current.Game.");
            InOrbitEngineeringService? service = game.GetComponent<InOrbitEngineeringService>();
            if (service == null)
            {
                service = new InOrbitEngineeringService(game);
                game.components.Add(service);
            }
            return service;
        }

        public IReadOnlyList<InOrbitEngineeringRecord> History => history;

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref history, "inOrbitEngineeringHistory", LookMode.Deep);
            Scribe_Values.Look(ref nextSequence, "inOrbitEngineeringNextSequence", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                history ??= new List<InOrbitEngineeringRecord>();
                history.RemoveAll(r => r == null);
                nextSequence = Math.Max(1, nextSequence);
            }
        }

        public override void StartedNewGame()
        {
            history.Clear();
            nextSequence = 1;
        }

        /// <summary>发现全部已注册操作，并给出各自适用性与可用性（无注册时返回空列表）。</summary>
        public List<InOrbitEngineeringOption> Discover(int executorCraftId, InOrbitEngineeringTargetRef target)
        {
            var options = new List<InOrbitEngineeringOption>();
            InOrbitEngineeringRequest request = BuildRequest(executorCraftId, target);
            foreach (IInOrbitEngineeringOperation op in InOrbitEngineeringRegistry.Operations)
            {
                bool applicable = SafeApplies(op, request);
                var option = new InOrbitEngineeringOption
                {
                    operationId = op.Id, label = op.Label, description = op.Description, applicable = applicable
                };
                option.availability = Evaluate(op, request, applicable);
                options.Add(option);
            }
            options.Sort((a, b) => string.CompareOrdinal(a.operationId, b.operationId));
            return options;
        }

        /// <summary>给定执行者/目标/操作，查询是否可执行及具体原因（不执行任何作用）。</summary>
        public EngineeringAvailability Query(int executorCraftId, InOrbitEngineeringTargetRef target, string operationId)
        {
            IInOrbitEngineeringOperation? op = InOrbitEngineeringRegistry.Find(operationId);
            InOrbitEngineeringRequest request = BuildRequest(executorCraftId, target);
            if (op == null)
            {
                EngineeringAvailability missing = EngineeringAvailability.No($"未注册在轨工程操作 `{operationId}`（需要子模组提供）。");
                AppendRequestReasons(missing, request);
                return missing;
            }
            return Evaluate(op, request, SafeApplies(op, request));
        }

        /// <summary>
        /// 执行操作：调用子模组前后都复核；不可执行/目标消失/条件改变时返回失败结果与原因，不抛异常。
        /// 实际效果完全由子模组 Execute 完成；框架只负责复核、调用、记录与回报。
        /// </summary>
        public InOrbitEngineeringOperationResult Execute(int executorCraftId, InOrbitEngineeringTargetRef target,
            string operationId)
        {
            InOrbitEngineeringOperationResult result;
            IInOrbitEngineeringOperation? op = InOrbitEngineeringRegistry.Find(operationId);
            InOrbitEngineeringRequest request = BuildRequest(executorCraftId, target);
            if (op == null)
            {
                result = InOrbitEngineeringOperationResult.Fail("operation-not-registered",
                    $"未注册在轨工程操作 `{operationId}`（需要子模组提供）。");
                AppendRequestNotes(result, request);
                Record(executorCraftId, target, operationId, false, result);
                return result;
            }
            EngineeringAvailability availability = Evaluate(op, request, SafeApplies(op, request));
            if (!availability.available)
            {
                result = InOrbitEngineeringOperationResult.Fail("unavailable",
                    "当前不可执行：" + (string.IsNullOrEmpty(availability.summary) ? "条件不满足。" : availability.summary),
                    availability.reasons.ToArray());
                Record(executorCraftId, target, operationId, false, result);
                return result;
            }

            // 执行前最终复核：目标/执行者在 Query 之后可能消失或状态改变。
            InOrbitEngineeringRequest finalRequest = BuildRequest(executorCraftId, target);
            EngineeringAvailability finalCheck = Evaluate(op, finalRequest, SafeApplies(op, finalRequest));
            if (!finalCheck.available)
            {
                result = InOrbitEngineeringOperationResult.Fail("unavailable",
                    "执行前复核未通过：" + (string.IsNullOrEmpty(finalCheck.summary) ? "条件不满足。" : finalCheck.summary),
                    finalCheck.reasons.ToArray());
                Record(executorCraftId, target, operationId, false, result);
                return result;
            }

            try
            {
                result = op.Execute(finalRequest)
                    ?? InOrbitEngineeringOperationResult.Fail("no-result", "工程操作未返回结果。");
            }
            catch (Exception e)
            {
                result = InOrbitEngineeringOperationResult.Fail("exception", "工程操作执行异常，已安全退出：" + e.Message);
            }
            result.operationId = string.IsNullOrEmpty(result.operationId) ? operationId : result.operationId;
            Record(executorCraftId, target, operationId, true, result);
            return result;
        }

        /// <summary>解析执行者/目标快照；只读，不修改任何船籍/地图。</summary>
        public InOrbitEngineeringRequest BuildRequest(int executorCraftId, InOrbitEngineeringTargetRef target)
        {
            var request = new InOrbitEngineeringRequest
            {
                executorCraftId = executorCraftId,
                target = target
            };
            CraftRegistry? registry = CraftRegistry.Instance;
            if (registry == null)
            {
                request.notes.Add("CraftRegistry 不可用。");
                return request;
            }
            CraftRecord? executor = registry.Get(executorCraftId);
            if (executor != null)
            {
                request.executorExists = true;
                request.executorOperational = IsOperational(executor);
                request.executorName = executor.name ?? "";
                request.executorMapId = executor.mapId;
                request.executorCapabilities = CraftCapabilityService.Get(executor);
            }
            else
            {
                request.notes.Add($"执行者航天器 #{executorCraftId} 不存在。");
            }

            CraftRecord? targetCraft = registry.Get(target.craftId);
            if (targetCraft != null)
            {
                request.targetExists = true;
                request.targetOperational = IsOperational(targetCraft);
                request.targetName = targetCraft.name ?? "";
                request.targetMapId = targetCraft.mapId;
                request.targetDeviceId = target.deviceId ?? "";
                if (!string.IsNullOrEmpty(target.partInstanceId))
                {
                    PartPlacement? part = targetCraft.FindInstalledPart(target.partInstanceId);
                    if (part != null)
                    {
                        request.targetPartResolved = true;
                        request.targetPartDefName = part.defName ?? "";
                        request.targetPartInstanceId = part.instanceId ?? "";
                    }
                    else
                    {
                        request.notes.Add($"目标 Part `{target.partInstanceId}` 不在航天器 #{target.craftId} 的已装件中。");
                    }
                }
            }
            else
            {
                request.notes.Add($"目标航天器 #{target.craftId} 不存在。");
            }
            return request;
        }

        private static bool IsOperational(CraftRecord craft)
            => craft != null && craft.state != CraftState.Destroyed && craft.state != CraftState.Merged && craft.state != CraftState.Designing;

        private static bool SafeApplies(IInOrbitEngineeringOperation op, InOrbitEngineeringRequest request)
        {
            try { return op.AppliesTo(request); }
            catch { return false; }
        }

        private static EngineeringAvailability Evaluate(IInOrbitEngineeringOperation op, InOrbitEngineeringRequest request,
            bool applies)
        {
            var availability = new EngineeringAvailability();
            AppendRequestReasons(availability, request);
            if (request.executorExists && request.executorOperational)
            {
                CraftCapabilities missing = CraftCapabilityRules.Missing(request.executorCapabilities, op.RequiredExecutorCapabilities);
                if (missing != CraftCapabilities.None)
                    availability.reasons.Add($"执行者缺少能力：{CraftCapabilityRules.Describe(missing)}。");
            }
            if (request.targetExists && !applies)
                availability.reasons.Add($"操作 `{op.Id}` 不适用于该目标。");
            if (applies && request.executorExists && request.executorOperational && request.targetExists && request.targetOperational)
            {
                try
                {
                    EngineeringAvailability dynamic = op.CheckAvailability(request);
                    if (dynamic != null)
                    {
                        if (!string.IsNullOrWhiteSpace(dynamic.summary)) availability.summary = dynamic.summary;
                        if (!dynamic.available)
                        {
                            if (dynamic.reasons.Count > 0) availability.reasons.AddRange(dynamic.reasons);
                            else availability.reasons.Add($"操作 `{op.Id}` 条件不满足。");
                        }
                    }
                }
                catch (Exception e)
                {
                    availability.reasons.Add($"操作 `{op.Id}` 可用性查询异常，已隔离：{e.Message}");
                }
            }
            availability.available = availability.reasons.Count == 0;
            if (!availability.available)
                availability.summary = string.Join("；", availability.reasons);
            else if (string.IsNullOrWhiteSpace(availability.summary))
                availability.summary = $"可执行 `{op.Label}`。";
            return availability;
        }

        private static void AppendRequestReasons(EngineeringAvailability availability, InOrbitEngineeringRequest request)
        {
            if (!request.executorExists) availability.reasons.Add($"执行者航天器 #{request.executorCraftId} 不存在。");
            else if (!request.executorOperational) availability.reasons.Add($"执行者航天器 #{request.executorCraftId} 当前不可作业（未完工/已销毁/已并入）。");
            if (!request.targetExists) availability.reasons.Add($"目标航天器 #{request.target.craftId} 不存在。");
            else if (!request.targetOperational) availability.reasons.Add($"目标航天器 #{request.target.craftId} 当前不可作业（未完工/已销毁/已并入）。");
            if (request.targetExists && !string.IsNullOrEmpty(request.target.partInstanceId) && !request.targetPartResolved)
                availability.reasons.Add($"目标 Part `{request.target.partInstanceId}` 不存在于目标航天器。");
        }

        private static void AppendRequestNotes(InOrbitEngineeringOperationResult result, InOrbitEngineeringRequest request)
        {
            foreach (string note in request.notes)
                if (!string.IsNullOrWhiteSpace(note)) result.evidence.Add(note);
        }

        private void Record(int executorCraftId, InOrbitEngineeringTargetRef target, string operationId,
            bool available, InOrbitEngineeringOperationResult result)
        {
            if (history == null) history = new List<InOrbitEngineeringRecord>();
            var record = new InOrbitEngineeringRecord
            {
                sequence = nextSequence++,
                tick = Find.TickManager?.TicksGame ?? -1,
                operationId = operationId ?? "",
                executorCraftId = executorCraftId,
                targetCraftId = target.craftId,
                targetPartId = target.partInstanceId ?? "",
                targetDeviceId = target.deviceId ?? "",
                available = available,
                success = result != null && result.success,
                code = result?.code ?? "",
                message = result?.message ?? "",
                longRunning = result != null && result.longRunning,
                trackingId = result?.trackingId ?? ""
            };
            if (result != null && result.evidence.Count > 0) record.evidence.AddRange(result.evidence);
            history.Add(record);
            while (history.Count > MaxHistory) history.RemoveAt(0);
        }
    }
}
