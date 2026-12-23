// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：884d04e
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>画布上某一格的状态（供建造窗口着色）。</summary>
    public enum GridBuildCellState
    {
        /// <summary>空地：可建造。</summary>
        Empty,

        /// <summary>进行中：窗口按 progress 画进度条。</summary>
        Building,

        /// <summary>已建成：点击只提示。</summary>
        Done
    }

    /// <summary>
    /// 画布格 → 网格格 的映射项，同时可选携带"真实位姿"。
    ///
    /// 为什么要带位姿（<see cref="HasPose"/>）：球壳面板 / 环带的格子是随手轮的三角扇与弧形带，
    /// 不是矩形网格；只用整数画布格会把它画成一排竖条（实机被否）。
    /// 宿主本来就算得出每格的位移与朝向（例如 RimMegaStructure 的 FacePlan.Cell.center / angleDeg），
    /// 把它们按"归一化画布坐标"交出去，窗口照"中心 ± 半格、按角度旋转"画四边形即可——
    /// 这样外观与宿主自己的窗口一致，而框架依旧不认识任何球面概念。
    /// </summary>
    public sealed class GridBuildCanvasCell
    {
        /// <summary>画布列（0 起）。仅在 <see cref="HasPose"/> = false 时用于排版。</summary>
        public int X { get; set; }

        /// <summary>画布行（0 起）。仅在 <see cref="HasPose"/> = false 时用于排版。</summary>
        public int Y { get; set; }

        /// <summary>拓扑里的格坐标 X（写 payload / 查占用用）。</summary>
        public int GridX { get; set; }

        /// <summary>拓扑里的格坐标 Y。</summary>
        public int GridY { get; set; }

        /// <summary>true = 用下面的位姿画四边形；false = 按整数格画画布方块。</summary>
        public bool HasPose { get; set; }

        /// <summary>格子中心（归一化画布坐标，-0.5..0.5，y 向上）。</summary>
        public float CenterX { get; set; }
        public float CenterY { get; set; }

        /// <summary>格子朝向（度，与宿主窗口同一含义）。</summary>
        public float AngleDeg { get; set; }

        /// <summary>格子宽/高（归一化画布单位）。</summary>
        public float Width { get; set; }
        public float Height { get; set; }
    }

    /// <summary>
    /// 建造窗口左侧"组/面"列表的一项。
    ///
    /// 为什么由宿主给：一个巨构节点里可以有多个组（32 壳面 + 96 环带面这种），
    /// 它们的命名与分组规则属于域（RimMegaStructure 的 PlanSurfaces），框架不该自己编名字。
    /// </summary>
    public sealed class GridBuildGroup
    {
        /// <summary>组 id（宿主自己定义含义；窗口只回传）。</summary>
        public int Id { get; set; }

        /// <summary>稳定 key（展开/收起用；标题行也必须有）。</summary>
        public string Key { get; set; } = "";

        /// <summary>显示名。</summary>
        public string Label { get; set; } = "";

        /// <summary>缩进层级（0 = 顶层分组标题，1 = 组项）。</summary>
        public int Level { get; set; }

        /// <summary>true = 只是分组标题，不可点选。</summary>
        public bool IsHeader { get; set; }

        /// <summary>
        /// 该标题当前是否展开（只对 <see cref="IsHeader"/> 有意义）。
        /// 折叠规则是"按 Level 收子树"：标题收起后，紧随其后所有 Level 更深的行都不画。
        /// </summary>
        public bool Expanded { get; set; } = true;
    }

    /// <summary>
    /// 建筑目录树的一项（按宿主的展开状态扁平化后的可见列表）。
    ///
    /// 为什么树也在宿主侧：建筑分类是 Def 数据（RimMegaStructure 是 PlanBuildCategoryDef → ThingDef），
    /// 展开/收起状态属于域的习惯；框架只负责按 Level 缩进画出来、把点击回传。
    /// </summary>
    public sealed class GridBuildCatalogNode
    {
        /// <summary>稳定 key（展开/收起用；叶子也要有，便于日志与定位）。</summary>
        public string Key { get; set; } = "";

        /// <summary>显示名。</summary>
        public string Label { get; set; } = "";

        /// <summary>缩进层级（0 = 顶层）。</summary>
        public int Level { get; set; }

        /// <summary>true = 分类节点（点击展开/收起），false = 建筑（点击选中）。</summary>
        public bool IsHeader { get; set; }

        /// <summary>分类节点当前是否展开（决定画 ▾ 还是 ▸）。</summary>
        public bool Expanded { get; set; }

        /// <summary>叶子对应的建筑；分类节点为 null。</summary>
        public GridBuildProject? Project { get; set; }
    }

    /// <summary>
    /// 建造窗口的宿主契约（W5-2）。
    ///
    /// 窗口负责：画布绘制、悬停、按钮、点击回调。
    /// 宿主负责：有哪些组/面、画布有多大、有哪些格、建筑目录、格子状态、真正落地/取消、施工推进。
    ///
    /// 为什么把推进也交给宿主（<see cref="ExternalAdvance"/> = true）：
    /// 域里本来就有权威的推进器（例如 RimMegaStructure 的 FacePlan.TickBuild），
    /// 窗口再推一遍就是双倍施工速度。窗口只做"选组/选建筑/放置/取消"的 UI。
    /// </summary>
    public interface IGridBuildHost
    {
        /// <summary>窗口标题（窗口不自己编标题）。</summary>
        string Title { get; }

        /// <summary>副标题：当前实例/节点/组之类的人类可读说明。</summary>
        string Subtitle { get; }

        /// <summary>可选的组/面列表（含分组标题）；只有一项时窗口不显示这一栏。</summary>
        IReadOnlyList<GridBuildGroup> Groups { get; }

        /// <summary>当前选中的组 id。</summary>
        int SelectedGroupId { get; }

        /// <summary>切换组；窗口点列表时调用。</summary>
        void SelectGroup(int groupId);

        /// <summary>展开/收起一个组标题（窗口不维护组的展开状态，与 <see cref="ToggleCatalog"/> 同一口径）。</summary>
        void ToggleGroup(string key);

        /// <summary>画布列数（&gt;0）。</summary>
        int Columns { get; }

        /// <summary>画布行数（&gt;0）。</summary>
        int Rows { get; }

        /// <summary>要画的格（只画这些，没给的格不画也不响应点击）。</summary>
        IReadOnlyList<GridBuildCanvasCell> Cells { get; }

        /// <summary>当前可见的建筑目录树（已按宿主的展开状态扁平化；分类节点 Project = null）。</summary>
        IReadOnlyList<GridBuildCatalogNode> CatalogItems { get; }

        /// <summary>点击分类节点：展开/收起（窗口不维护树的展开状态）。</summary>
        void ToggleCatalog(string key);

        /// <summary>建筑放置的当前旋转（宿主定义含义，通常是 0 / 90°）。</summary>
        int Rotation { get; }

        /// <summary>旋转建筑（R 键）；占地方向随之下一次预览/落地生效。</summary>
        void Rotate();

        /// <summary>true = 施工由宿主推进，窗口不自己 Advance（避免双倍进度）。</summary>
        bool ExternalAdvance { get; }

        /// <summary>取某画布格的状态；progress 只在 Building 时有意义（0..1）。</summary>
        GridBuildCellState StateOf(int x, int y, out float progress);

        /// <summary>
        /// 预览：把 <paramref name="project"/> 落在 handle 格上时，会占用哪些格（返回格句柄）。
        /// reason 非空表示这次放置不允许（窗口把预览画成红色并显示原因）。
        /// 多格建筑的虚影必须由宿主算——占地规则属于域（例如面规划的 w×h + 带符号列 + 扇区约束）。
        /// </summary>
        IReadOnlyList<int> PreviewFootprint(int handle, GridBuildProject project, out string? reason);

        /// <summary>在画布格落地一个建筑；失败给出稳定原因（显示在窗口里）。</summary>
        bool TryPlace(int x, int y, GridBuildProject project, out string? error);

        /// <summary>取消某画布格上未完成的工程；失败给出稳定原因。</summary>
        bool TryCancel(int x, int y, out string? error);

        /// <summary>
        /// 右键已建成的格：由宿主弹自己的菜单（拆除 / 修理 / 耐久 …）。
        /// 菜单内容是域的事（造价、返还、维修规则），窗口不掺和。
        /// </summary>
        void OpenCellMenu(int handle);
    }
}
