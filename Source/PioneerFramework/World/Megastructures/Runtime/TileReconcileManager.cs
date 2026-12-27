using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// PFL 侧保留的瓦片生命周期适配层（partial MegastructureManager）。
    /// 核心实现对账/重建/装配写回/调试动作已迁入 RMS 的 RmsTileReconcileService；
    /// 这里只保留 PFL 管理器生命周期挂点与接口转发。
    /// </summary>
    public sealed partial class MegastructureManager
    {
        partial void RegisterBuiltinTileGenerators()
        {
            NodeTileCore.RegisterBuiltinGenerators?.Invoke(tileGenerators!);
        }

        internal partial NodeTileReconcileReport AssembleTiles(string instanceId)
        {
            StructureState snapshot = GetSnapshot(instanceId);
            if (snapshot?.Nodes != null)
            {
                for (int n = 0; n < snapshot.Nodes.Count; n++)
                {
                    NodeState node = snapshot.Nodes[n];
                    if (node?.Tiles != null && node.Tiles.Count > 0)
                    {
                        return NodeTileCore.AssembleTiles(this, instanceId);
                    }
                }
            }
            return new NodeTileReconcileReport(0, 0, 0, 0, 0, 0);
        }

        partial void ReconcileTilesOnLoad()
        {
            IReadOnlyList<StructureState> snapshots = Snapshots;
            if (NodeTileCore.Impl == null)
            {
                if (snapshots != null)
                {
                    for (int i = 0; i < snapshots.Count; i++)
                    {
                        StructureState snapshot = snapshots[i];
                        if (snapshot?.Nodes == null) continue;
                        for (int n = 0; n < snapshot.Nodes.Count; n++)
                        {
                            if (snapshot.Nodes[n]?.Tiles != null && snapshot.Nodes[n].Tiles.Count > 0)
                            {
                                throw new InvalidOperationException("[lmilk] RMS 瓦片核心未注册：NodeTileCore.Impl 为空");
                            }
                        }
                    }
                }
                return;
            }
            NodeTileCore.ReconcileTilesOnLoad(this);
        }
    }
}
