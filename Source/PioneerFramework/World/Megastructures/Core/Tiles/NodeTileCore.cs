using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// PFL 侧保留的节点瓦片核心接口：具体对账/重建算法在 RMS 的 NodeTileReconciler 中，
    /// 由 RMS 在启动时注册实现；PFL 只保留生命周期适配与数据契约。
    /// </summary>
    public interface INodeTileCore
    {
        string InstanceIdFor(string instanceId, string nodeId, string declarationId);
        FrameworkResult Compare(StructureTileGeneratorRegistry registry, StructureState instance,
                                NodeState node, NodeTileDeclaration declaration, int actorFactionId);
        NodeTileReconcileReport Reconcile(StructureTileGeneratorRegistry registry,
                                          IReadOnlyList<StructureState>? instances,
                                          int actorFactionId,
                                          Action<string>? warn = null,
                                          Action<NodeTileDeclaration, TileGeneratorReceipt>? onCreated = null);
        FrameworkResult Rebuild(StructureTileGeneratorRegistry registry, StructureState instance,
                                NodeState node, NodeTileDeclaration declaration, int actorFactionId,
                                out TileGeneratorReceipt receipt);
        NodeTileReconcileReport AssembleTiles(MegastructureManager manager, string instanceId);
        void ReconcileTilesOnLoad(MegastructureManager manager);
    }

    public static class NodeTileCore
    {
        public const string DeclarationsMissing = NodeTileReconcileCodes.DeclarationsMissing;
        public const string InstanceMismatch = NodeTileReconcileCodes.InstanceMismatch;
        public const string InstanceMissing = NodeTileReconcileCodes.InstanceMissing;

        public static INodeTileCore? Impl;
        /// <summary>PFL 管理器初始化内置生成器时调用；RMS 可在此注册测试域生成器。</summary>
        public static Action<StructureTileGeneratorRegistry>? RegisterBuiltinGenerators;

        private static INodeTileCore Require()
            => Impl ?? throw new InvalidOperationException("[lmilk] RMS 瓦片核心未注册：NodeTileCore.Impl 为空");

        public static string InstanceIdFor(string instanceId, string nodeId, string declarationId)
            => Require().InstanceIdFor(instanceId, nodeId, declarationId);

        public static FrameworkResult Compare(StructureTileGeneratorRegistry registry, StructureState instance,
                                              NodeState node, NodeTileDeclaration declaration, int actorFactionId)
            => Require().Compare(registry, instance, node, declaration, actorFactionId);

        public static NodeTileReconcileReport Reconcile(StructureTileGeneratorRegistry registry,
                                                        IReadOnlyList<StructureState>? instances,
                                                        int actorFactionId,
                                                        Action<string>? warn = null,
                                                        Action<NodeTileDeclaration, TileGeneratorReceipt>? onCreated = null)
            => Require().Reconcile(registry, instances, actorFactionId, warn, onCreated);

        public static FrameworkResult Rebuild(StructureTileGeneratorRegistry registry, StructureState instance,
                                              NodeState node, NodeTileDeclaration declaration, int actorFactionId,
                                              out TileGeneratorReceipt receipt)
            => Require().Rebuild(registry, instance, node, declaration, actorFactionId, out receipt);

        public static NodeTileReconcileReport AssembleTiles(MegastructureManager manager, string instanceId)
            => Require().AssembleTiles(manager, instanceId);

        public static void ReconcileTilesOnLoad(MegastructureManager manager)
            => Require().ReconcileTilesOnLoad(manager);
    }
}
