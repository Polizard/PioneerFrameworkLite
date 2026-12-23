// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：9aae4e3
using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>一次节点瓦片对账的结果（供日志与测试断言）。</summary>
    public readonly record struct NodeTileReconcileReport(int Declarations, int Present, int Created, int Skipped,
                                                         int MissingGenerator, int Failed,
                                                         int Mismatched = 0)
    {
        public bool Anything => Created > 0 || MissingGenerator > 0 || Failed > 0 || Mismatched > 0;

        public override string ToString()
            => "声明=" + Declarations + " 已有=" + Present + " 新建=" + Created
               + " 跳过=" + Skipped + " 缺生成器=" + MissingGenerator + " 失败=" + Failed
               + (Mismatched > 0 ? " 与数据体不一致=" + Mismatched : "");
    }

    /// <summary>
    /// 节点瓦片对账：把"节点上的瓦片声明"变成"真实瓦片实例"（幂等）。
    ///
    /// 为什么是纯静态、不碰 Verse：这样能用假生成器在 Pure.Tests 里把
    /// "声明 → 查表 → 生成 → 幂等 → 数据体核对"整条链跑一遍，不必进游戏。
    /// 真正的造地逻辑在 `ITileGenerator` 实现里（域），这里只管调度。
    /// 实例 id 约定：`tiles:&lt;实例&gt;/&lt;节点&gt;/&lt;声明&gt;` —— 稳定、可重建、不依赖顺序。
    /// </summary>
    public static class NodeTileReconciler
    {
        public const string DeclarationsMissing = "TilesDeclarationMissing";

        /// <summary>实例还在，但与声明（数据体）算出来的不是同一份东西。</summary>
        public const string InstanceMismatch = "TileInstanceMismatch";

        /// <summary>实例不在（声明有、实物没有）。</summary>
        public const string InstanceMissing = "TileInstanceMissing";

        public static string InstanceIdFor(string instanceId, string nodeId, string declarationId)
            => "tiles:" + instanceId + "/" + nodeId + "/" + declarationId;

        /// <summary>
        /// "要有都有、要没都没"（用户 2026-11-26）：声明了 `LayerView` 就必须处于已接图层图的状态，
        /// 因此**每次对账都确保一次**（`LinkLayer` 约定幂等）——否则老存档里层早就存在、
        /// 只是没接上，那条缩放链就永远补不回来。不声明则一次都不碰。
        /// </summary>
        private static void EnsureLayerLink(NodeTileDeclaration declaration, ITileGenerator generator,
                                            NodeTileContext context, Action<string>? warn)
        {
            if (!declaration.LayerView)
            {
                return;
            }
            if (generator is not ILayerTileGenerator layerGenerator)
            {
                warn?.Invoke("声明要求多层级（LayerView=true），但生成器 " + declaration.GeneratorId
                             + " 没有实现 ILayerTileGenerator");
                return;
            }
            FrameworkResult linked = layerGenerator.LinkLayer(context);
            if (!linked.Success)
            {
                warn?.Invoke("层图链接失败：" + context.TileInstanceId + " → " + linked.Code
                             + (string.IsNullOrEmpty(linked.Detail) ? "" : ":" + linked.Detail));
            }
        }

        /// <summary>
        /// 从节点的空间绑定解析"瓦片挂在哪颗天体上"：BodyAnchored → BodyId；FrameFixed → 参考帧 id。
        /// 解析不出返回 -1（声明里自带 ParentBodyId 时以声明为准）。
        /// </summary>
        public static int ResolveParentBodyId(NodeState? node)
        {
            if (node?.Spatial == null)
            {
                return -1;
            }
            if (node.Spatial.Mode == SpatialMode.BodyAnchored)
            {
                return node.Spatial.BodyId >= 0 ? node.Spatial.BodyId : -1;
            }
            return node.Spatial.FrameId >= 0 ? node.Spatial.FrameId : -1;
        }

        public static NodeTileContext ContextFor(StructureState instance, NodeState node, NodeTileDeclaration declaration,
                                                 int actorFactionId)
            => new NodeTileContext(new NodeAddress(instance.Id, node.Id),
                                   InstanceIdFor(instance.Id, node.Id, declaration.Id),
                                   actorFactionId, ResolveParentBodyId(node));

        /// <summary>
        /// **只查不建**：实例是否仍等于声明（数据体）。
        ///
        /// 用途：载入核对、UI 提示、以及"按数据体重建"动作的前置判据。
        /// 生成器没实现 <see cref="ITileInstanceComparer"/> 时退化成"在就算一致"。
        /// </summary>
        public static FrameworkResult Compare(StructureTileGeneratorRegistry registry, StructureState instance,
                                              NodeState node, NodeTileDeclaration declaration, int actorFactionId)
        {
            ITileGenerator? generator = registry.Find(declaration.GeneratorId);
            if (generator == null)
            {
                return FrameworkResult.Reject(StructureTileGeneratorRegistry.GeneratorMissing, declaration.GeneratorId);
            }
            NodeTileContext context = ContextFor(instance, node, declaration, actorFactionId);
            if (!generator.IsAvailable(context.TileInstanceId))
            {
                return FrameworkResult.Reject(InstanceMissing, context.TileInstanceId);
            }
            return generator is ITileInstanceComparer comparer
                ? comparer.Compare(declaration, context)
                : FrameworkResult.Ok();
        }

        public static NodeTileReconcileReport Reconcile(StructureTileGeneratorRegistry registry,
                                                        IReadOnlyList<StructureState>? instances,
                                                        int actorFactionId,
                                                        Action<string>? warn = null,
                                                        Action<NodeTileDeclaration, TileGeneratorReceipt>? onCreated = null)
        {
            int declarations = 0, present = 0, created = 0, skipped = 0, missing = 0, failed = 0, mismatched = 0;
            if (registry == null || instances == null)
            {
                return new NodeTileReconcileReport(0, 0, 0, 0, 0, 0);
            }
            for (int i = 0; i < instances.Count; i++)
            {
                StructureState instance = instances[i];
                if (instance == null || instance.Lifecycle == StructureLifecycle.Retired || instance.Nodes == null)
                {
                    continue;
                }
                for (int n = 0; n < instance.Nodes.Count; n++)
                {
                    NodeState node = instance.Nodes[n];
                    if (node == null || node.Tiles == null || node.Tiles.Count == 0)
                    {
                        continue;
                    }
                    for (int t = 0; t < node.Tiles.Count; t++)
                    {
                        NodeTileDeclaration declaration = node.Tiles[t];
                        if (declaration == null)
                        {
                            continue;
                        }
                        declarations++;
                        if (!declaration.Enabled)
                        {
                            skipped++;
                            continue;
                        }
                        ITileGenerator? generator = registry.Find(declaration.GeneratorId);
                        if (generator == null)
                        {
                            missing++;
                            warn?.Invoke(StructureTileGeneratorRegistry.GeneratorMissing + "：" + instance.Id + "/"
                                         + node.Id + "/" + declaration.Id + " → " + declaration.GeneratorId);
                            continue;
                        }
                        NodeTileContext context = ContextFor(instance, node, declaration, actorFactionId);
                        if (generator.IsAvailable(context.TileInstanceId))
                        {
                            // 数据体为准：实物在，但**不等于**数据体时要让人看见。
                            // 这里不自动销毁——销毁一条环会连坐环上的殖民地/居民（域知识），
                            // 所以只报；重建走显式的"按数据体重建"入口。
                            if (generator is ITileInstanceComparer comparer)
                            {
                                FrameworkResult comparison = comparer.Compare(declaration, context);
                                if (comparison.Success)
                                {
                                    present++;
                                    EnsureLayerLink(declaration, generator, context, warn);
                                    continue;
                                }
                                if (comparison.Code == InstanceMismatch)
                                {
                                    mismatched++;
                                    warn?.Invoke("数据体与实例不一致（数据体为准，未自动销毁）："
                                                 + context.TileInstanceId + " → " + comparison.Detail);
                                    continue;
                                }
                                failed++;
                                warn?.Invoke("瓦片一致性检查失败：" + context.TileInstanceId + " → "
                                             + comparison.Code + ":" + comparison.Detail);
                                continue;
                            }
                            present++;
                            EnsureLayerLink(declaration, generator, context, warn);
                            continue;
                        }
                        FrameworkResult result = registry.Validate(declaration);
                        if (!result.Success)
                        {
                            failed++;
                            warn?.Invoke("瓦片校验失败：" + context.TileInstanceId + " → " + result.Code
                                         + (string.IsNullOrEmpty(result.Detail) ? "" : ":" + result.Detail));
                            continue;
                        }
                        FrameworkResult createResult = generator.Create(declaration, context,
                            out TileGeneratorReceipt receipt);
                        if (!createResult.Success)
                        {
                            failed++;
                            warn?.Invoke("瓦片生成失败：" + context.TileInstanceId + " → " + createResult.Code
                                         + (string.IsNullOrEmpty(createResult.Detail) ? "" : ":" + createResult.Detail));
                            continue;
                        }
                        created++;
                        onCreated?.Invoke(declaration, receipt);
                        // 多层级展示（通用能力，数据开关）：声明要一层就必须接上图，
                        // 接不上就报——"要有都有、要没都没"，不许半吊子。
                        EnsureLayerLink(declaration, generator, context, warn);
                    }
                }
            }
            return new NodeTileReconcileReport(declarations, present, created, skipped, missing, failed, mismatched);
        }

        /// <summary>
        /// **按数据体重建**一件瓦片：销毁实例 → 按声明重造（显式入口，不自动跑）。
        ///
        /// 为什么单独一个方法而不是塞进 Reconcile：销毁可能有不可恢复后果
        /// （环上已经有殖民地），必须由调用方决定，且只在"数据体确实变了"时调用。
        /// </summary>
        public static FrameworkResult Rebuild(StructureTileGeneratorRegistry registry, StructureState instance,
                                              NodeState node, NodeTileDeclaration declaration, int actorFactionId,
                                              out TileGeneratorReceipt receipt)
        {
            receipt = default;
            ITileGenerator? generator = registry.Find(declaration.GeneratorId);
            if (generator == null)
            {
                return FrameworkResult.Reject(StructureTileGeneratorRegistry.GeneratorMissing, declaration.GeneratorId);
            }
            NodeTileContext context = ContextFor(instance, node, declaration, actorFactionId);
            if (generator.IsAvailable(context.TileInstanceId))
            {
                // 先撤链图（幂等），再销毁：不然宿主层会留下指向已销毁层的缩放链接
                if (declaration.LayerView && generator is ILayerTileGenerator layerGenerator)
                {
                    layerGenerator.UnlinkLayer(context.TileInstanceId, "rebuild/unlink/" + context.TileInstanceId);
                }
                FrameworkResult removed = generator.Destroy(context.TileInstanceId, "rebuild/" + context.TileInstanceId);
                if (!removed.Success && generator.IsAvailable(context.TileInstanceId))
                {
                    return FrameworkResult.Reject("TileRebuildDestroyFailed", removed.Code);
                }
            }
            FrameworkResult valid = registry.Validate(declaration);
            if (!valid.Success)
            {
                return valid;
            }
            return generator.Create(declaration, context, out receipt);
        }
    }
}
