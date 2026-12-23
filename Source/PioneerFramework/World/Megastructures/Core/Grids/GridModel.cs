// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：d10d4c5
using System;
using System.Collections.Generic;
using System.Globalization;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 邻接规则的**种类**（S7，口径见 schema §三）：邻接的**起因**是数据，框架只做解释器。
    /// 新增规则 = 这里加一条分支 + 数据引用它，域代码里不许写"某巨构的邻接"。
    /// </summary>
    public enum GridAdjacencyKind
    {
        /// <summary>同一组 且 manhattan 距离 ≤ <see cref="GridAdjacencyRule.Distance"/>（Distance=1 即正交四邻接）。</summary>
        SameGroupManhattan = 0,

        /// <summary>同一组 且两格之间的边在显式边表里（其余一律不邻接，对角/四邻接都不自动成立）。</summary>
        Explicit = 1
    }

    /// <summary>
    /// **邻接规则**（S7）：rule + params（+ 可选显式边表）。
    ///
    /// 文本口径（纯数据，见 <see cref="TryParse"/>）：
    /// - `same-group-manhattan-1`：同组且四邻接（= 旧行为，缺省）；
    /// - `same-group-manhattan-N`：同组且 manhattan 距离 ≤ N；
    /// - `explicit:a,b;a,b`：同组且边在表里（a/b 是格下标，无向）。
    ///
    /// 纪律：纯数据 + 纯函数，不读拓扑、不打日志；<see cref="Default"/> 每次返回新实例，
    /// 避免调用方改到共享对象。
    /// </summary>
    public sealed class GridAdjacencyRule
    {
        /// <summary>规则种类。缺省 = 旧行为（同组四邻接）。</summary>
        public GridAdjacencyKind Kind = GridAdjacencyKind.SameGroupManhattan;

        /// <summary>manhattan 距离上限（仅 <see cref="GridAdjacencyKind.SameGroupManhattan"/> 用；1 = 四邻接）。</summary>
        public int Distance = 1;

        /// <summary>
        /// 显式边表（仅 <see cref="GridAdjacencyKind.Explicit"/> 用），每条打包成 `a | b&lt;&lt;32`
        /// （a/b = 格下标）。边是**无向**的：判定时两个方向都查。null 等价于空表。
        /// </summary>
        public HashSet<long> ExplicitEdges;

        /// <summary>缺省规则：SameGroupManhattan, Distance=1（等价于 S7 之前的硬编码行为）。</summary>
        public static GridAdjacencyRule Default => new GridAdjacencyRule();

        /// <summary>
        /// 解析文本口径。非法文本返回 false + 稳定错误码 <c>BadAdjacencyRule</c>
        /// （错误只报码，不抛异常，便于数据侧直接写日志）。
        /// </summary>
        public static bool TryParse(string text, out GridAdjacencyRule rule, out string error)
        {
            rule = null;
            error = null;
            string value = text == null ? "" : text.Trim();
            if (value.Length == 0)
            {
                error = "BadAdjacencyRule";
                return false;
            }

            const string manhattanPrefix = "same-group-manhattan-";
            if (value.StartsWith(manhattanPrefix, StringComparison.OrdinalIgnoreCase))
            {
                string tail = value.Substring(manhattanPrefix.Length).Trim();
                int distance;
                if (!int.TryParse(tail, NumberStyles.Integer, CultureInfo.InvariantCulture, out distance)
                    || distance < 1)
                {
                    error = "BadAdjacencyRule";
                    return false;
                }
                rule = new GridAdjacencyRule
                {
                    Kind = GridAdjacencyKind.SameGroupManhattan,
                    Distance = distance
                };
                return true;
            }

            const string explicitPrefix = "explicit:";
            if (value.StartsWith(explicitPrefix, StringComparison.OrdinalIgnoreCase))
            {
                var edges = new HashSet<long>();
                string body = value.Substring(explicitPrefix.Length).Trim();
                if (body.Length > 0)
                {
                    string[] pairs = body.Split(';');
                    for (int i = 0; i < pairs.Length; i++)
                    {
                        string pair = pairs[i].Trim();
                        if (pair.Length == 0)
                        {
                            continue;
                        }
                        string[] parts = pair.Split(',');
                        int a;
                        int b;
                        if (parts.Length != 2
                            || !int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out a)
                            || !int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out b)
                            || a < 0 || b < 0 || a == b)
                        {
                            error = "BadAdjacencyRule";
                            return false;
                        }
                        edges.Add(Pack(a, b));
                    }
                }
                rule = new GridAdjacencyRule
                {
                    Kind = GridAdjacencyKind.Explicit,
                    Distance = 1,
                    ExplicitEdges = edges
                };
                return true;
            }

            error = "BadAdjacencyRule";
            return false;
        }

        /// <summary>规范化文本（与 <see cref="TryParse"/> 互逆；供日志与数据侧回显用）。</summary>
        public string ToText()
        {
            if (Kind != GridAdjacencyKind.Explicit)
            {
                return "same-group-manhattan-" + Distance;
            }
            var parts = new List<string>();
            if (ExplicitEdges != null)
            {
                var keys = new List<long>(ExplicitEdges);
                keys.Sort();
                for (int i = 0; i < keys.Count; i++)
                {
                    long edge = keys[i];
                    parts.Add(((int)(edge & 0xFFFFFFFF)) + "," + ((int)(edge >> 32)));
                }
            }
            return "explicit:" + string.Join(";", parts.ToArray());
        }

        /// <summary>把一条无向边打包成 long：低 32 位 a、高 32 位 b。</summary>
        internal static long Pack(int a, int b)
        {
            return ((long)b << 32) | (uint)a;
        }
    }

    /// <summary>
    /// 巨构表面网格的一格。
    ///
    /// 设计约束：格子只保存“整数格点 + 所属组”这类离散信息，
    /// 不保存旋转/缩放/真实坐标。世界位置与朝向一律由「组变换 + 格点」推出，
    /// 这样同一份拓扑可以同时供 3D（星球视图）与 2D（建设窗口）使用，
    /// 且不会出现“保存过的位置”与“算出来的位置”不一致。
    /// </summary>
    public sealed class GridCell
    {
        /// <summary>格点在拓扑里的横坐标。邻接判定只看它，与真实长度无关。</summary>
        public int X { get; set; }

        /// <summary>格点在拓扑里的纵坐标。是否相邻由 <see cref="GridTopology.Rule"/> 决定
        /// （缺省规则下 |dx|+|dy|==1，即正交四邻接）。</summary>
        public int Y { get; set; }

        /// <summary>
        /// 所属组。-1 表示“尚未分组”，<see cref="GridTopology.RebuildGroups"/> 会自动分配。
        /// 相邻的两格必须落在同一组，否则 <see cref="GridTopology.Validate"/> 会拒绝。
        /// </summary>
        public int Group { get; set; } = -1;

        /// <summary>
        /// 沿圆周的弧线位置（度）。曲面巨构（如环带）用它表达“第几列、朝哪个方向”；
        /// 平面巨构（如球壳面板）恒为 0。该值不参与邻接判定。
        /// </summary>
        public double ArcDeg { get; set; }

        /// <summary>
        /// 所在半径（米）。曲面巨构求世界位置时使用；平面巨构恒为 0。
        /// 该值不参与邻接判定。
        /// </summary>
        public double Radius { get; set; }
    }

    /// <summary>
    /// 组 = “可以一起变换的格子集合”。
    ///
    /// 语义要点：
    /// 1. 组内允许不连通（例如上带 10 个互不接触的格子放同一组，整体旋转）；
    /// 2. 但相邻的两格不能分属两组，否则邻接关系会被切断——由校验拒绝；
    /// 3. 组内格子之间的相对位置由格点决定；组整体可以平移/旋转/缩放；
    /// 4. 只有大小为 1 的组（孤立格）才等价于“自由摆放”，因为它没有邻接需要维护。
    /// </summary>
    public sealed class GridGroup
    {
        /// <summary>组号。与 <see cref="GridCell.Group"/> 对应，结构内唯一。</summary>
        public int Id { get; set; }

        /// <summary>组内格子下标（指向 <see cref="GridTopology.Cells"/>）。由建组过程维护。</summary>
        public List<int> Cells { get; set; } = new List<int>();

        /// <summary>3D（星球视图）偏移：相对所在节点的位置，米。</summary>
        public DVector3 Offset { get; set; }

        /// <summary>3D 朝向：曲面巨构里每列/每格不同，用于贴合曲率。</summary>
        public RotationData Rotation { get; set; } = RotationData.Identity;

        /// <summary>3D 缩放：整组统一，组内不允许各自缩放。</summary>
        public double Scale { get; set; } = 1.0;

        /// <summary>2D（建设窗口）排版横坐标，单位与窗口格距一致。</summary>
        public double UiX { get; set; }

        /// <summary>2D（建设窗口）排版纵坐标。</summary>
        public double UiY { get; set; }

        /// <summary>2D 旋转角（度）。与 3D 朝向互相独立，只影响画布呈现。</summary>
        public double UiRotationDeg { get; set; }

        /// <summary>2D 缩放：整组统一。</summary>
        public double UiScale { get; set; } = 1.0;
    }

    /// <summary>
    /// 表面网格的邻接拓扑。
    ///
    /// 唯一真相是格点的整数坐标；组是对“哪些格子刚性绑定在一起”的显式声明：
    /// - 调用方可以预先指定 Group（用于表达“列”“带”这类语义，允许组内不连通）；
    /// - 未指定的格子按正交四邻接自动洪水填充（建组本身与邻接规则无关）；
    /// - 邻接由 <see cref="Rule"/> 决定：缺省 = 同一组 且 |dx|+|dy|==1（不含对角），
    ///   即 S7 之前的行为；换数据声明（如 manhattan-2 / explicit）时邻接随之变化，代码零改动。
    ///
    /// 复杂度：建组与校验均为 O(n)（n = 格数），只在建拓扑时执行一次；
    /// 单次邻接判定 O(1)（Explicit 用惰性下标表，首次 O(n)、之后 O(1)）。
    /// 不跨结构比较（不同节点之间根本不提供邻接接口）。
    /// </summary>
    public sealed class GridTopology
    {
        /// <summary>全部格子。下标即格子 id，<see cref="GridGroup.Cells"/> 存的就是它。</summary>
        public List<GridCell> Cells { get; set; } = new List<GridCell>();

        /// <summary>全部组。由 <see cref="RebuildGroups"/> 维护，调用方可以预置组对象以携带变换。</summary>
        public List<GridGroup> Groups { get; set; } = new List<GridGroup>();

        /// <summary>
        /// 邻接规则（S7）：缺省 = 旧行为（同组 且四邻接）。调用方不传时行为与 S7 之前完全一致。
        /// null 是非法数据，<see cref="Validate"/> 会报 <c>UnknownAdjacencyRule</c>。
        /// </summary>
        public GridAdjacencyRule Rule { get; set; } = GridAdjacencyRule.Default;

        /// <summary>按下标取格；越界返回 null（不抛异常，便于只读查询）。</summary>
        public GridCell? Cell(int id) => id >= 0 && id < Cells.Count ? Cells[id] : null;

        /// <summary>按组号取组；不存在返回 null。</summary>
        public GridGroup? Group(int id)
        {
            for (int i = 0; i < Groups.Count; i++)
            {
                if (Groups[i].Id == id)
                {
                    return Groups[i];
                }
            }
            return null;
        }

        /// <summary>
        /// 拓扑邻接：同一组 且 满足 <see cref="Rule"/>。
        /// 未分组的格子（Group &lt; 0）一律视为不邻接，避免“还没建组就误判”。
        /// Explicit 规则仍然要求同组（组内邻接语义不变），只把“哪两格算邻接”交给边表。
        /// </summary>
        public bool Adjacent(GridCell a, GridCell b)
        {
            if (a == null || b == null || a.Group != b.Group || a.Group < 0)
            {
                return false;
            }
            GridAdjacencyRule rule = Rule;
            if (rule == null)
            {
                return false;
            }
            switch (rule.Kind)
            {
                case GridAdjacencyKind.SameGroupManhattan:
                    return Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) <= rule.Distance;
                case GridAdjacencyKind.Explicit:
                    if (rule.ExplicitEdges == null)
                    {
                        return false;
                    }
                    int ia = IndexOfCell(a);
                    int ib = IndexOfCell(b);
                    // 边是无向的：数据里写 a,b 还是 b,a 都算同一条边。
                    return ia >= 0 && ib >= 0
                           && (rule.ExplicitEdges.Contains(GridAdjacencyRule.Pack(ia, ib))
                               || rule.ExplicitEdges.Contains(GridAdjacencyRule.Pack(ib, ia)));
                default:
                    return false;
            }
        }

        /// <summary>
        /// 格子对象 → 下标（Explicit 边表用）。惰性建表：Cells 被替换或长度变化时重建；
        /// 约定调用方只追加/替换格子，不原地换序（换序请走 <see cref="RebuildGroups"/> 后重建拓扑）。
        /// </summary>
        private int IndexOfCell(GridCell cell)
        {
            List<GridCell> cells = Cells;
            if (cellIndex == null || !ReferenceEquals(cellIndexSource, cells) || cellIndexCount != cells.Count)
            {
                var map = new Dictionary<GridCell, int>(cells.Count);
                for (int i = 0; i < cells.Count; i++)
                {
                    if (cells[i] != null)
                    {
                        map[cells[i]] = i;
                    }
                }
                cellIndex = map;
                cellIndexSource = cells;
                cellIndexCount = cells.Count;
            }
            int index;
            return cellIndex.TryGetValue(cell, out index) ? index : -1;
        }

        private Dictionary<GridCell, int>? cellIndex;
        private List<GridCell>? cellIndexSource;
        private int cellIndexCount = -1;

        /// <summary>
        /// 重建组与成员关系。
        ///
        /// 规则：
        /// 1. 保留调用方已有的组对象（连同 3D/2D 变换），只清空成员列表后重填；
        /// 2. 已指定 Group 的格子直接归位，允许一个组内出现多个互不连通的部分；
        /// 3. 未指定的格子按四邻接洪水填充；若相邻格已在某组，则并入该组，否则新建组。
        ///
        /// 复杂度 O(n)：用 Dictionary 做格点索引，避免逐对比较。
        /// </summary>
        public void RebuildGroups()
        {
            // 格点 → 下标 / 格子，两张表各一份，避免洪水填充时做线性查找
            var byLattice = new Dictionary<long, int>(Cells.Count);
            var cellAt = new Dictionary<long, GridCell>(Cells.Count);
            int maxGroup = -1;
            for (int i = 0; i < Cells.Count; i++)
            {
                GridCell c = Cells[i];
                long k = Key(c.X, c.Y);
                byLattice[k] = i;
                cellAt[k] = c;
                if (c.Group > maxGroup)
                {
                    maxGroup = c.Group;
                }
            }

            // 保留调用方已有的组对象（连同视图变换），只重建成员关系
            var byId = new Dictionary<int, GridGroup>();
            foreach (GridGroup existing in Groups)
            {
                byId[existing.Id] = existing;
                existing.Cells.Clear();
            }
            // 补齐“格子已引用但组对象还没建”的情况，保证组号连续
            for (int g = 0; g <= maxGroup; g++)
            {
                if (!byId.ContainsKey(g))
                {
                    var created = new GridGroup { Id = g };
                    byId[g] = created;
                    Groups.Add(created);
                }
            }
            // 先把显式指定的格子归位
            for (int i = 0; i < Cells.Count; i++)
            {
                GridCell c = Cells[i];
                if (c.Group >= 0 && byId.TryGetValue(c.Group, out GridGroup? preset))
                {
                    preset.Cells.Add(i);
                }
            }

            int next = maxGroup + 1;
            var queue = new List<long>();
            for (int i = 0; i < Cells.Count; i++)
            {
                GridCell start = Cells[i];
                if (start.Group >= 0)
                {
                    continue;
                }
                // 若邻居已经属于某组，就并进去（保证“相邻必同组”）
                int neighbour = NeighbourGroup(cellAt, start);
                GridGroup group;
                if (neighbour >= 0)
                {
                    group = byId[neighbour];
                }
                else
                {
                    group = new GridGroup { Id = next++ };
                    Groups.Add(group);
                    byId[group.Id] = group;
                }
                start.Group = group.Id;
                group.Cells.Add(i);
                queue.Clear();
                queue.Add(Key(start.X, start.Y));
                while (queue.Count > 0)
                {
                    long k = queue[0];
                    queue.RemoveAt(0);
                    int gx = (int)(k >> 32);
                    int gy = (int)(k & 0xFFFFFFFFu);
                    Pull(cellAt, byLattice, group, gx + 1, gy, queue);
                    Pull(cellAt, byLattice, group, gx - 1, gy, queue);
                    Pull(cellAt, byLattice, group, gx, gy + 1, queue);
                    Pull(cellAt, byLattice, group, gx, gy - 1, queue);
                }
            }
        }

        /// <summary>洪水填充的“拉入邻居”步骤：未分组的邻居归到当前组，并入队继续扩散。</summary>
        private static void Pull(Dictionary<long, GridCell> cellAt, Dictionary<long, int> byLattice,
                                 GridGroup group, int gx, int gy, List<long> queue)
        {
            long key = Key(gx, gy);
            if (!cellAt.TryGetValue(key, out GridCell? c) || c.Group >= 0)
            {
                return;
            }
            c.Group = group.Id;
            group.Cells.Add(byLattice[key]);
            queue.Add(key);
        }

        /// <summary>查四个正交邻居里是否已有分组；返回组号，找不到返回 -1。</summary>
        private static int NeighbourGroup(Dictionary<long, GridCell> byLattice, GridCell c)
        {
            if (byLattice.TryGetValue(Key(c.X + 1, c.Y), out GridCell? n) && n.Group >= 0) return n.Group;
            if (byLattice.TryGetValue(Key(c.X - 1, c.Y), out n) && n.Group >= 0) return n.Group;
            if (byLattice.TryGetValue(Key(c.X, c.Y + 1), out n) && n.Group >= 0) return n.Group;
            if (byLattice.TryGetValue(Key(c.X, c.Y - 1), out n) && n.Group >= 0) return n.Group;
            return -1;
        }

        /// <summary>
        /// 校验拓扑是否自洽。失败时返回稳定的错误码（供日志与测试断言使用）：
        /// - EmptyTopology：没有格子
        /// - UnknownAdjacencyRule：<see cref="Rule"/> 为 null 或种类未知（S7）
        /// - BadAdjacencyDistance：规则的 manhattan 距离 &lt; 1（S7）
        /// - BadAdjacencyEdge:a,b：显式边表引用了不存在的格下标（S7）
        /// - DuplicateCell:x,y：同一格点被两个格子占用
        /// - UngroupedCell:x,y：格子没有组（正常建组后不应出现）
        /// - AdjacentSplit:x,y/x2,y2：四邻接的两格被分到不同组
        /// - InvalidScale:组号：组缩放小于等于 0
        ///
        /// 该方法会先调用 <see cref="RebuildGroups"/>，因此具备副作用（会补齐分组）；
        /// 不做跨结构校验——不同节点的拓扑互不比较（结构上也不提供跨节点邻接接口）。
        /// </summary>
        public bool Validate(out string? reason)
        {
            reason = null;
            if (Cells.Count == 0)
            {
                reason = "EmptyTopology";
                return false;
            }

            // S7：邻接规则本身的自洽（与格子/分组无关，放在最前面，坏数据不往下推导）。
            GridAdjacencyRule rule = Rule;
            if (rule == null
                || (rule.Kind != GridAdjacencyKind.SameGroupManhattan && rule.Kind != GridAdjacencyKind.Explicit))
            {
                reason = "UnknownAdjacencyRule";
                return false;
            }
            if (rule.Distance < 1)
            {
                reason = "BadAdjacencyDistance";
                return false;
            }
            if (rule.Kind == GridAdjacencyKind.Explicit && rule.ExplicitEdges != null)
            {
                foreach (long edge in rule.ExplicitEdges)
                {
                    int ea = (int)(edge & 0xFFFFFFFF);
                    int eb = (int)(edge >> 32);
                    if (ea < 0 || eb < 0 || ea >= Cells.Count || eb >= Cells.Count)
                    {
                        reason = "BadAdjacencyEdge:" + ea + "," + eb;
                        return false;
                    }
                }
            }

            RebuildGroups();

            var seen = new Dictionary<long, GridCell>(Cells.Count);
            foreach (GridCell c in Cells)
            {
                if (c.Group < 0 || Group(c.Group) == null)
                {
                    reason = "UngroupedCell:" + c.X + "," + c.Y;
                    return false;
                }
                long key = Key(c.X, c.Y);
                if (seen.ContainsKey(key))
                {
                    reason = "DuplicateCell:" + c.X + "," + c.Y;
                    return false;
                }
                seen[key] = c;
            }

            // 相邻格必须同组：把每个格子的四个正交邻居查一遍（O(n)）
            foreach (GridCell c in Cells)
            {
                for (int d = 0; d < 4; d++)
                {
                    int nx = c.X + (d == 0 ? 1 : d == 1 ? -1 : 0);
                    int ny = c.Y + (d == 2 ? 1 : d == 3 ? -1 : 0);
                    if (seen.TryGetValue(Key(nx, ny), out GridCell? other) && other.Group != c.Group)
                    {
                        reason = "AdjacentSplit:" + c.X + "," + c.Y + "/" + other.X + "," + other.Y;
                        return false;
                    }
                }
            }

            foreach (GridGroup g in Groups)
            {
                if (g.Scale <= 0 || g.UiScale <= 0)
                {
                    reason = "InvalidScale:" + g.Id;
                    return false;
                }
            }
            return true;
        }

        /// <summary>把二维整数格点打包成一个 long 作字典键：高 32 位 X、低 32 位 Y。</summary>
        private static long Key(int x, int y) => ((long)x << 32) | (uint)y;
    }
}
