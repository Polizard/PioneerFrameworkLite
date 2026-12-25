// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：8eed918
using System;
using RimWorld;
using Verse;

namespace PioneerFramework.Megastructures
{
    /// <summary>通用瓦片装配/载入对账（partial）。W5：旧星环专用生成器与旧层迁移已归档，这里只保留与具体领域无关的引擎；装配对象由各生成器注册表驱动。</summary>
    public sealed partial class MegastructureManager
    {
        /// <summary>数据体自检：从快照（= 存档里的数据体）读回声明与装配记录并打印。</summary>
        private void DumpTileData(string instanceId, string nodeId)
        {
            StructureState? state = GetSnapshot(instanceId);
            NodeState? node = state?.Nodes?.Find(n => n.Id == nodeId);
            if (node?.Tiles == null)
            {
                Log.Message("[PFL Tiles/Data] " + instanceId + "/" + nodeId + " → 数据体里没有瓦片声明");
                return;
            }
            foreach (NodeTileDeclaration tile in node.Tiles)
            {
                if (tile == null)
                {
                    continue;
                }
                Log.Message("[PFL Tiles/Data] " + instanceId + "/" + nodeId + "/" + tile.Id
                            + " 生成器=" + tile.GeneratorId
                            + " 实例=" + (string.IsNullOrEmpty(tile.InstanceId) ? "(未装配)" : tile.InstanceId)
                            + " 装配tick=" + tile.AssembledAtTick
                            + " 解析参数=" + (string.IsNullOrEmpty(tile.ResolvedPayload) ? "-" : tile.ResolvedPayload));
            }
        }

        private static int assembleSeq;
        private static int declaration_Seq() => ++assembleSeq;


        /// <summary>W5：旧环生成器已归档；只保留与领域无关的剥离实验生成器注册。</summary>
        partial void RegisterBuiltinTileGenerators()
        {
            NodeTileCore.RegisterBuiltinGenerators?.Invoke(tileGenerators!);
        }
        /// <summary>
        /// 装配（后处理）：**结构被调用时**把该实例声明的瓦片变成真实实例。
        /// 幂等——已存在再调一遍是无害的（用户定调：重复创建同样的实例是允许的）。
        /// </summary>
        internal partial NodeTileReconcileReport AssembleTiles(string instanceId)
        {
            StructureState? snapshot = GetSnapshot(instanceId);
            if (snapshot == null)
            {
                return new NodeTileReconcileReport(0, 0, 0, 0, 0, 0);
            }
            bool hasTiles = false;
            if (snapshot.Nodes != null)
            {
                for (int n = 0; n < snapshot.Nodes.Count; n++)
                {
                    NodeState node = snapshot.Nodes[n];
                    if (node != null && node.Tiles != null && node.Tiles.Count > 0)
                    {
                        hasTiles = true;
                        break;
                    }
                }
            }
            if (!hasTiles)
            {
                return new NodeTileReconcileReport(0, 0, 0, 0, 0, 0);
            }
            // 装配收据：生成器回传"解析后的绝对参数"，装配记录写回**数据体**（唯一真相）。
            // 不能只把声明的模板 payload 拷过去——模板里是表达式，解析后的才是真相。
            var receipts = new System.Collections.Generic.Dictionary<NodeTileDeclaration, TileGeneratorReceipt>();
            NodeTileReconcileReport report = NodeTileCore.Reconcile(Tiles, new[] { snapshot },
                Faction.OfPlayer != null ? Faction.OfPlayer.loadID : -1,
                message => Log.Warning("[PFL Megastructures/Tiles] " + message),
                (declaration, receipt) => receipts[declaration] = receipt);
            if (report.Declarations > 0 && report.Anything)
            {
                Log.Message("[PFL Megastructures/Tiles] 装配：" + instanceId + " → " + report);
            }
            // 装配记录写回**数据体**（唯一真相）：解析后的参数/实例引用不能只活在存档头里
            if (receipts.Count > 0)
            {
                foreach (NodeState node in snapshot.Nodes)
                {
                    if (node.Tiles == null) continue;
                    bool changed = false;
                    foreach (NodeTileDeclaration declaration in node.Tiles)
                    {
                        if (declaration == null) continue;
                        if (receipts.TryGetValue(declaration, out TileGeneratorReceipt receipt))
                        {
                            declaration.InstanceId = string.IsNullOrEmpty(receipt.InstanceId)
                                ? NodeTileCore.InstanceIdFor(instanceId, node.Id, declaration.Id)
                                : receipt.InstanceId;
                            declaration.ResolvedPayload = string.IsNullOrEmpty(receipt.ResolvedPayload)
                                ? declaration.Payload
                                : receipt.ResolvedPayload!;
                            declaration.AssembledAtTick = Find.TickManager != null ? Find.TickManager.TicksGame : 0;
                            if (receipt.HostLayerId >= 0)
                            {
                                declaration.HostLayerId = receipt.HostLayerId;
                                declaration.HostLayerDefName = receipt.HostLayerDefName ?? "";
                            }
                            if (receipt.TileIds != null)
                            {
                                declaration.TileIds = new System.Collections.Generic.List<int>(receipt.TileIds);
                            }
                            if (receipt.Tag != null)
                            {
                                declaration.Tag = receipt.Tag;
                            }
                            if (!string.IsNullOrEmpty(receipt.Materialization))
                            {
                                declaration.Materialization = receipt.Materialization!;
                            }
                            changed = true;
                            continue;
                        }
                        // 老存档迁移（2026-11-27）：数据体里还留着过期的 LayerView=true（旧生成器已不实现图层缩放链）。
                        // 声明必须跟着框架走：这里把过期的开关清掉并写回数据体，只做一次。
                        if (declaration.LayerView)
                        {
                            declaration.LayerView = false;
                            changed = true;
                            Log.Message("[PFL Tiles/Data] 迁移：" + instanceId + "/" + node.Id + "/" + declaration.Id
                                        + " 清掉过期的 LayerView");
                        }
                    }
                    if (!changed) continue;
                    FrameworkResult wrote = Execute(new StructureCommand
                    {
                        Kind = StructureCommandKind.SetNodeTiles,
                        InstanceId = instanceId,
                        NodeId = node.Id,
                        OperationId = "assemble-tiles/" + instanceId + "/" + node.Id + "/" + declaration_Seq(),
                        ActorFactionId = Faction.OfPlayer != null ? Faction.OfPlayer.loadID : -1,
                        Tiles = node.Tiles
                    });
                    if (!wrote.Success) Log.Warning("[PFL Megastructures/Tiles] 装配记录写回失败：" + wrote.Code);
                    else DumpTileData(instanceId, node.Id);
                }
            }
            return report;
        }

        /// <summary>
        /// 载入后对账（"数据体是真相"）：逐个实例把声明的瓦片按数据体走一遍装配。
        ///
        /// 为什么这里敢做、tick 里不敢做：
        ///   - 挂点是 `LoadedGame()`（`Game.LoadGame` 最后一步）——世界与环层都已登记完，
        ///     `FindById` 的结果可信，不存在"环还没载入 → 误判缺失 → 造第二条"；
        ///   - 只补缺、只报不一致，**永不销毁**，所以不会连坐环上的殖民地；
        ///   - 幂等：重复载入只是再核对一遍。
        /// </summary>
        partial void ReconcileTilesOnLoad()
        {
            if (!string.IsNullOrEmpty(LoadError) || Current.Game == null)
            {
                return;
            }
            System.Collections.Generic.IReadOnlyList<StructureState> snapshots = Snapshots;
            if (snapshots == null || snapshots.Count == 0)
            {
                return;
            }
            int audited = 0;
            for (int i = 0; i < snapshots.Count; i++)
            {
                StructureState snapshot = snapshots[i];
                if (snapshot == null || snapshot.Lifecycle == StructureLifecycle.Retired)
                {
                    continue;
                }
                audited++;
                NodeTileReconcileReport perInstance = AssembleTiles(snapshot.Id);
                // 逐个实例打明细：只有总数的话，"环怎么没了"永远要靠猜（实机踩过）
                Log.Message("[PFL Tiles/Load] 实例=" + snapshot.Id + " → " + perInstance);
            }
            Log.Message("[PFL Tiles/Load] 载入对账：实例=" + audited + "（只补缺/只报不一致，不销毁）");
        }

        /// <summary>
        /// 调试动作：**核对**数据体与真实实例（只查，不建不删）。
        /// 判据：全部"一致"= 数据体与实例没跑偏；出现"不一致"= 实例是旧参数（数据体已改）。
        /// </summary>
        [LudeonTK.DebugAction("PFL", "瓦片·核对数据体", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DebugCheckTileInstances()
        {
            if (!Prefs.DevMode || Current.Game == null)
            {
                return;
            }
            var manager = Current.Game.GetComponent<MegastructureManager>();
            if (manager == null)
            {
                return;
            }
            int actor = Faction.OfPlayer != null ? Faction.OfPlayer.loadID : -1;
            int total = 0, same = 0, different = 0, absent = 0, broken = 0;
            foreach (StructureState snapshot in manager.Snapshots)
            {
                if (snapshot?.Nodes == null)
                {
                    continue;
                }
                foreach (NodeState node in snapshot.Nodes)
                {
                    if (node?.Tiles == null)
                    {
                        continue;
                    }
                    foreach (NodeTileDeclaration declaration in node.Tiles)
                    {
                        if (declaration == null || !declaration.Enabled)
                        {
                            continue;
                        }
                        total++;
                        string tileId = NodeTileCore.InstanceIdFor(snapshot.Id, node.Id, declaration.Id);
                        FrameworkResult check = NodeTileCore.Compare(manager.Tiles, snapshot, node,
                                                                          declaration, actor);
                        if (check.Success)
                        {
                            same++;
                        }
                        else if (check.Code == NodeTileCore.InstanceMismatch)
                        {
                            different++;
                            Log.Warning("[PFL Tiles/Data] 不一致（数据体为准）：" + tileId + " → " + check.Detail);
                        }
                        else if (check.Code == NodeTileCore.InstanceMissing)
                        {
                            absent++;
                            Log.Message("[PFL Tiles/Data] 未装配：" + tileId);
                        }
                        else
                        {
                            broken++;
                            Log.Warning("[PFL Tiles/Data] 核对失败：" + tileId + " → " + check.Code + ":"
                                        + check.Detail);
                        }
                    }
                }
            }
            Log.Message("[PFL Tiles/Data] 核对完成：声明=" + total + " 一致=" + same + " 不一致=" + different
                        + " 未装配=" + absent + " 失败=" + broken);
        }

        /// <summary>
        /// 调试动作：**按数据体重建**所有对不上的瓦片（销毁 → 按声明重造）。
        ///
        /// 与核对分开的原因：销毁有不可恢复后果（环上已有殖民地/居民），
        /// 所以不放进 tick 对账自动跑，由人点一下才动。
        /// </summary>
        [LudeonTK.DebugAction("PFL", "瓦片·按数据体重建", allowedGameStates = LudeonTK.AllowedGameStates.Playing)]
        private static void DebugRebuildTileInstances()
        {
            if (!Prefs.DevMode || Current.Game == null)
            {
                return;
            }
            var manager = Current.Game.GetComponent<MegastructureManager>();
            if (manager == null)
            {
                return;
            }
            int actor = Faction.OfPlayer != null ? Faction.OfPlayer.loadID : -1;
            int rebuilt = 0, same = 0, failed = 0;
            foreach (StructureState snapshot in manager.Snapshots)
            {
                if (snapshot?.Nodes == null)
                {
                    continue;
                }
                foreach (NodeState node in snapshot.Nodes)
                {
                    if (node?.Tiles == null)
                    {
                        continue;
                    }
                    foreach (NodeTileDeclaration declaration in node.Tiles)
                    {
                        if (declaration == null || !declaration.Enabled)
                        {
                            continue;
                        }
                        string tileId = NodeTileCore.InstanceIdFor(snapshot.Id, node.Id, declaration.Id);
                        FrameworkResult check = NodeTileCore.Compare(manager.Tiles, snapshot, node,
                                                                          declaration, actor);
                        if (check.Success)
                        {
                            same++;
                            continue;
                        }
                        if (check.Code != NodeTileCore.InstanceMismatch
                            && check.Code != NodeTileCore.InstanceMissing)
                        {
                            failed++;
                            Log.Warning("[PFL Tiles/Data] 重建前核对失败：" + tileId + " → " + check.Code + ":"
                                        + check.Detail);
                            continue;
                        }
                        FrameworkResult result = NodeTileCore.Rebuild(manager.Tiles, snapshot, node,
                                                                           declaration, actor,
                                                                           out TileGeneratorReceipt receipt);
                        if (result.Success)
                        {
                            rebuilt++;
                            Log.Message("[PFL Tiles/Data] 已按数据体重建：" + tileId + " 原因=" + check.Code
                                        + " 差异=" + (check.Detail ?? "") + " 瓦片=" + receipt.TileCount);
                        }
                        else
                        {
                            failed++;
                            Log.Warning("[PFL Tiles/Data] 重建失败：" + tileId + " → " + result.Code + ":"
                                        + result.Detail);
                        }
                    }
                }
            }
            Log.Message("[PFL Tiles/Data] 重建完成：重建=" + rebuilt + " 本来就一致=" + same + " 失败=" + failed);
        }
    }
}
