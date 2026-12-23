// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：2a40d04
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>一个可建造项目：稳定 id、显示名、总工时。</summary>
    public sealed class GridBuildProject
    {
        /// <summary>写进 payload 的类型 id（发布后不要改，否则旧存档里的任务解释不了）。</summary>
        public string Type { get; set; } = "";

        /// <summary>界面显示名。</summary>
        public string Label { get; set; } = "";

        /// <summary>总工时（建造 capability 按 tick 推进）。</summary>
        public double TotalWork { get; set; }

        /// <summary>
        /// 占地宽（格）。0/1 = 单格；>1 时由 <see cref="GridFootprint"/> 负责旋转换宽高。
        /// 追加字段（2026-11-28 A2b）：通用规划宿主用它算多格虚影，旧调用方不填即单格。
        /// </summary>
        public int Width { get; set; } = 1;

        /// <summary>占地高（格）；语义同 <see cref="Width"/>。</summary>
        public int Height { get; set; } = 1;
    }

    /// <summary>
    /// 建造项目表（B3 的最小版本）。
    ///
    /// 现在用内置表，等接入 MegastructureDef 的建筑树后改为从 Def 读取；
    /// 因此这里只保证：
    /// - 类型 id 唯一且非空（payload 里靠它区分建筑）；
    /// - 工时为正（否则任务永远完不成）；
    /// - 提供稳定顺序（界面按钮顺序不能每帧乱跳）。
    /// </summary>
    public static class GridBuildCatalog
    {
        /// <summary>默认项目表：先给四类，覆盖"储存/居住/能源/工业"。</summary>
        public static IReadOnlyList<GridBuildProject> Default { get; } = new List<GridBuildProject>
        {
            new GridBuildProject { Type = "store",  Label = "仓储", TotalWork = 100 },
            new GridBuildProject { Type = "hab",    Label = "居住", TotalWork = 160 },
            new GridBuildProject { Type = "power",  Label = "能源", TotalWork = 220 },
            new GridBuildProject { Type = "industry", Label = "工业", TotalWork = 300 }
        };

        /// <summary>按类型 id 查项目；找不到返回 null（未知类型不抛异常）。</summary>
        public static GridBuildProject? Find(string? type)
        {
            if (string.IsNullOrEmpty(type))
            {
                return null;
            }
            foreach (GridBuildProject project in Default)
            {
                if (project.Type == type)
                {
                    return project;
                }
            }
            return null;
        }

        /// <summary>校验项目表：至少一项、id 唯一非空、工时为正。</summary>
        public static bool Validate(IReadOnlyList<GridBuildProject>? projects, out string? error)
        {
            error = null;
            if (projects == null || projects.Count == 0)
            {
                error = "NoProjects";
                return false;
            }
            var seen = new HashSet<string>();
            foreach (GridBuildProject p in projects)
            {
                if (string.IsNullOrEmpty(p.Type))
                {
                    error = "EmptyType";
                    return false;
                }
                if (!seen.Add(p.Type))
                {
                    error = "DuplicateType:" + p.Type;
                    return false;
                }
                if (p.TotalWork <= 0)
                {
                    error = "InvalidWork:" + p.Type;
                    return false;
                }
            }
            return true;
        }
    }
}
