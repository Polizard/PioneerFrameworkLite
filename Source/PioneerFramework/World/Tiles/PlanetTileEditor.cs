// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：dddf8d1
using System;
using RimWorld.Planet;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 同层瓦片编辑器（P3 定稿的对外入口）。高泛用：只认 <see cref="SurfaceLayer"/> 子类
    /// 且 <c>tileType</c> 为 <see cref="SurfaceTile"/> 子类的层；不认任何星球/内容/巨构名。
    /// 三个方法：
    /// <list type="bullet">
    /// <item><see cref="Capture"/>：全面层拷贝（纯数据 + 扣住旧对象 + 外部影子 + H0 自检；只读）；</item>
    /// <item><see cref="Preview"/>：干跑（纯逻辑草稿：新状态 + remap 或错误全集；零写入）；</item>
    /// <item><see cref="Apply"/>：原子提交（S0–S5 检查点 + 引用预检/迁移 + 失败回滚 R1–R3；见 <see cref="PlanetLayerEditService"/>）。</item>
    /// </list>
    /// </summary>
    public interface IPlanetTileEditor
    {
        /// <summary>全面层拷贝（只读；失败抛 <see cref="InvalidOperationException"/>）。</summary>
        PlanetLayerSnapshot Capture(PlanetLayer layer);

        /// <summary>干跑：只跑纯逻辑草稿，不碰层、不碰世界。</summary>
        PlanetTileDraftResult Preview(PlanetTileBatch batch);

        /// <summary>原子提交批操作到 <paramref name="layer"/>（全部成功或回滚/零改动）。</summary>
        PlanetTileEditResult Apply(PlanetLayer layer, PlanetTileBatch batch);
    }

    /// <summary>
    /// <see cref="IPlanetTileEditor"/> 的默认实现（无状态；委托给 <see cref="PlanetLayerEditService"/> 静态门面）。
    /// 取用 <see cref="Default"/> 即可；也可自行 new（无实例状态，等价）。
    /// </summary>
    public sealed class PlanetTileEditor : IPlanetTileEditor
    {
        /// <summary>进程内共享的默认编辑器（无状态，可安全复用）。</summary>
        public static readonly PlanetTileEditor Default = new PlanetTileEditor();

        public PlanetTileEditor()
        {
        }

        public PlanetLayerSnapshot Capture(PlanetLayer layer) => PlanetLayerEditService.Capture(layer);

        public PlanetTileDraftResult Preview(PlanetTileBatch batch) => PlanetLayerEditService.Preview(batch);

        public PlanetTileEditResult Apply(PlanetLayer layer, PlanetTileBatch batch) => PlanetLayerEditService.Apply(layer, batch);
    }
}
