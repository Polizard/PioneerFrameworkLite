// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：a96812f
using System;
using System.Linq;
using LudeonTK;
using RimWorld;
using Verse;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 网格演示：把“创建实例 → 写入拓扑/队列 → 读回”跑一遍，用于验证存档往返。
    ///
    /// 只走正式通道：
    /// - 创建用 MegastructureManager.Create；
    /// - 写入用 GridCommands.UpdateTopology / UpdateBuildQueue；
    /// - 读取用 GetSnapshot。
    /// 没有任何“直接改字段”的后门。
    /// </summary>
    public static class GridDemoActions
    {
        /// <summary>演示实例 id：固定前缀 + 当前 tick，避免重复创建冲突。</summary>
        private const string InstancePrefix = "griddemo-";

        [DebugAction("PFL", "网格演示：创建并写数据", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void CreateDemo()
        {
            MegastructureManager? manager = Current.Game?.GetComponent<MegastructureManager>();
            if (manager == null)
            {
                GridLog.Warn("网格演示：找不到 MegastructureManager");
                return;
            }
            int tick = Find.TickManager?.TicksGame ?? 0;
            string instanceId = InstancePrefix + tick;
            // 调试演示：刻意建一条**无主**实例（schema §14.6 第 4 条：调试/直插数据不走玩家路径）。
            // 无主实例的权限是 Inherit（§Permissions），所以命令 actor 也传 -1；这里不读玩家阵营。
            int owner = -1;

            FrameworkResult created = manager.Create(new CreateStructureRequest
            {
                OperationId = "griddemo-create-" + instanceId,
                InstanceId = instanceId,
                DefinitionId = "PF_GridDemo",
                OwnerFactionId = owner
            });
            if (!created.Success)
            {
                GridLog.Failure("网格演示：创建失败", created.Code);
                return;
            }
            GridLog.Info("网格演示：已创建 " + instanceId);

            // 3×2 的演示拓扑：一份统一组，后续替换为真实面板数据
            var topology = new GridTopology();
            topology.Groups.Add(new GridGroup { Id = 0 });
            for (int x = 0; x < 3; x++)
            {
                for (int y = 0; y < 2; y++)
                {
                    topology.Cells.Add(new GridCell { X = x, Y = y, Group = 0 });
                }
            }
            if (!topology.Validate(out string? reason))
            {
                GridLog.Failure("网格演示：拓扑非法", reason);
                return;
            }
            string topologyPayload = GridPayloadCodec.Encode(topology);

            FrameworkResult gridWritten = manager.Execute(GridCommands.UpdateTopology(
                instanceId, "hull", "grid", topologyPayload,
                "griddemo-topology-" + instanceId, owner));
            GridLogWrite("拓扑", gridWritten);

            var build = new GridBuildPayload { Speed = 1.0 };
            if (GridBuildQueue.TryAdd(build, 1, 1, "store", 120, out _, out string? queueError))
            {
                FrameworkResult buildWritten = manager.Execute(GridCommands.UpdateBuildQueue(
                    instanceId, "hull", "build", MegastructureCodec.Encode(build),
                    "griddemo-build-" + instanceId, owner));
                GridLogWrite("建造队列", buildWritten);
            }
            else
            {
                GridLog.Failure("网格演示：入队失败", queueError);
            }

            Report(manager, instanceId, "写入后");
        }

        [DebugAction("PFL", "网格演示：读取并报告", allowedGameStates = AllowedGameStates.PlayingOnMap)]
        public static void InspectDemo()
        {
            MegastructureManager? manager = Current.Game?.GetComponent<MegastructureManager>();
            if (manager == null)
            {
                GridLog.Warn("网格演示：找不到 MegastructureManager");
                return;
            }
            StructureState? latest = manager.Snapshots
                .Where(s => s.Id.StartsWith(InstancePrefix, StringComparison.Ordinal))
                .OrderByDescending(s => s.Id, StringComparer.Ordinal)
                .FirstOrDefault();
            if (latest == null)
            {
                GridLog.Warn("网格演示：没有找到演示实例（先创建一次）");
                return;
            }
            Report(manager, latest.Id, "读取时");
        }

        private static void Report(MegastructureManager manager, string instanceId, string when)
        {
            StructureState? snapshot = manager.GetSnapshot(instanceId);
            if (snapshot == null)
            {
                GridLog.Warn("网格演示：" + instanceId + " 快照缺失");
                return;
            }
            CapabilityState? grid = snapshot.Nodes.SelectMany(n => n.Capabilities).FirstOrDefault(c => c.HandlerId == GridTopologyCapability.HandlerId);
            CapabilityState? build = snapshot.Nodes.SelectMany(n => n.Capabilities).FirstOrDefault(c => c.HandlerId == GridBuildCapability.HandlerId);

            int cells = -1;
            string? decodeError = null;
            if (grid != null)
            {
                if (GridPayloadCodec.TryDecode(grid.Payload, out GridTopology? topology, out string? err) && topology != null)
                {
                    cells = topology.Cells.Count;
                }
                else
                {
                    decodeError = err ?? "null";
                }
            }
            if (decodeError != null)
            {
                GridLog.Warn("网格演示：拓扑解码失败（" + decodeError + "）");
            }

            int tasks = -1;
            int done = -1;
            if (build != null && GridBuildCapability.TryDecode(build.Payload, out GridBuildPayload? parsed, out _) && parsed != null)
            {
                tasks = parsed.Tasks.Count;
                done = parsed.Done.Count;
            }

            GridLog.Info("网格演示（" + when + "）：" + instanceId
                         + " 生命周期=" + snapshot.Lifecycle
                         + " 格数=" + cells + " 队列=" + tasks + " 完成=" + done
                         + " 拓扑payload长度=" + (grid?.Payload.Length ?? 0));
        }

        private static void GridLogWrite(string what, FrameworkResult result)
        {
            if (result.Success)
            {
                GridLog.Info("网格演示：" + what + "写入成功");
            }
            else
            {
                GridLog.Failure("网格演示：" + what + "写入失败", result.Code);
            }
        }
    }
}
