using System;
using System.Collections.Generic;
using System.Linq;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>主动扩图的评估结果（默认不可用；不伪装成可无损扩图）。</summary>
    public sealed class StationExpansionPreview
    {
        public bool available;
        public string status = "Unavailable";
        public string reason = "";
        public int craftId = -1;
        public int mapId = -1;
        public int currentWidth;
        public int currentHeight;
        public int requestedWidth;
        public int requestedHeight;
        /// <summary>可用之前必须先完成的评估项（跨模组兼容/失败恢复等），供后续专题逐项销账。</summary>
        public List<string> requiredAssessments = new();
    }

    /// <summary>
    /// 空间站主动扩图入口（交接稿 §5.4；验收 T12 后半）。
    /// 裁决：扩图时机、档位、代价和安全迁移方案未定；本阶段只保留独立操作入口/数据边界，
    /// PreviewExpansion/TryExpand **明确返回不可用并登记原因**，绝不自动扩站、绝不原地改 Map 尺寸。
    /// 后续实现扩图时必须先完成 requiredAssessments 中的安全迁移评估（跨模组兼容、第三方组件引用、失败恢复）。
    /// </summary>
    public static class StationExpansionService
    {
        public const string UnsupportedReason =
            "主动扩图尚未实现：需要先完成安全迁移评估（跨模组兼容、第三方 ThingComp/地图引用、区划/区域/订单、实体绑定、失败整体恢复），" +
            "当前版本不提供原地无损扩图，也不会自动扩站。日常建设、对接、分离沿用原图；如站图不足请新建更大尺寸空间站或改用机械对接。";

        private static readonly List<string> requiredAssessments = new()
        {
            "跨模组兼容：第三方建筑/ThingComp 指向旧 Map/旧格引用的迁移规则",
            "第三方特殊状态：任务、地图事件、区域/区划/订单在扩图后的保留或安全中止",
            "实体/地图绑定：SpaceEntity·SpacePart linkedMapId、SpaceMapComp 单宿主、SpacecraftMapParent 的更新",
            "失败恢复：扩图失败时的整体回滚（不丢建筑/物品/Pawn、不半扩）与存读档一致性",
            "性能：大面积地图重生成/复制在批量铺板与对接瞬间的耗时/内存预算",
            "设计裁定：扩图时机、尺寸档位、代价、是否分阶段扩展（尚未定，不自行补成玩法）"
        };

        private static readonly List<StationExpansionPreview> evaluationLog = new();
        public const int MaxEvaluationLog = 32;

        /// <summary>最近一次评估（登记不可用原因/评估结果）。</summary>
        public static StationExpansionPreview? LastEvaluation { get; private set; }

        public static IReadOnlyList<StationExpansionPreview> EvaluationLog => evaluationLog;

        public static IReadOnlyList<string> RequiredAssessments => requiredAssessments;

        /// <summary>只读预览：默认不可用并给出原因；不修改任何地图/船籍/实体。</summary>
        public static StationExpansionPreview PreviewExpansion(int craftId, int requestedWidth, int requestedHeight)
        {
            var preview = new StationExpansionPreview
            {
                available = false,
                status = "Unavailable",
                reason = UnsupportedReason,
                craftId = craftId,
                requestedWidth = requestedWidth,
                requestedHeight = requestedHeight,
                requiredAssessments = new List<string>(requiredAssessments)
            };
            CraftRecord? craft = CraftRegistry.Instance?.Get(craftId);
            if (craft != null)
            {
                preview.mapId = craft.mapId;
                Map? map = CraftRegistry.FindMap(craft.mapId);
                if (map != null) { preview.currentWidth = map.Size.x; preview.currentHeight = map.Size.z; }
                if (!CraftCapabilityService.Has(craft, CraftCapabilities.Expansion))
                    preview.reason = "该船籍不具备扩展能力；主动扩图入口只接受实际具备扩展能力的航天器。" + " " + UnsupportedReason;
            }
            else
            {
                preview.reason = "船籍不存在。" + " " + UnsupportedReason;
            }
            if (requestedWidth <= preview.currentWidth && requestedHeight <= preview.currentHeight && preview.currentWidth > 0)
                preview.reason = $"请求尺寸 {requestedWidth}×{requestedHeight} 不大于当前 {preview.currentWidth}×{preview.currentHeight}，无需扩图；且 " + UnsupportedReason;
            return preview;
        }

        /// <summary>尝试扩图：恒返回 false（当前版本不支持），并把原因登记到 LastEvaluation/EvaluationLog。</summary>
        public static bool TryExpand(int craftId, int requestedWidth, int requestedHeight, out StationExpansionPreview preview)
        {
            preview = PreviewExpansion(craftId, requestedWidth, requestedHeight);
            RegisterEvaluation(preview);
            return false;
        }

        /// <summary>登记评估结果（供 UI/后续专题读取；只记原因，不执行任何扩图）。</summary>
        public static void RegisterEvaluation(StationExpansionPreview preview)
        {
            if (preview == null) return;
            LastEvaluation = preview;
            evaluationLog.Add(preview);
            if (evaluationLog.Count > MaxEvaluationLog) evaluationLog.RemoveRange(0, evaluationLog.Count - MaxEvaluationLog);
        }
    }
}
