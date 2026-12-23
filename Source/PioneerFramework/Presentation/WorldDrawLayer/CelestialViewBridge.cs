// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：98aa6ee
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// 视图信号（只读）：给域侧（各绘制层）回答"现在是不是**天体视图**"。
    ///
    /// 为什么需要它：`WorldCelestialHost` 与 `WorldCelestialNavigation` 都是 PFL 内部类型
    /// （`WorldCelestialHost.cs:19`），域侧的绘制层不该去认识天体系统，只该认识"一个视图布尔量"。
    /// 而"巨构在天体视图里没有正确位姿"（`WorldDrawLayerBase.Position` 默认零，见
    /// `WorldDrawLayerBase.cs:48-57`）只能用"不显示"来收口。
    ///
    /// 口径（用户 2026-11-27 定）：**W12 不再追求"按天体定位"，改为"进入天体视图就不显示"**。
    /// "天体视图"= 恒星系视图 **和** 地月系/单天体视图两种，判据统一为**天体导航是否开着**
    /// （`WorldCelestialHost.Active`）；原生行星视图里导航是关掉的（`Navigation == null`），
    /// 所以这一条同时覆盖两种天体视图，不需要再分辨 `ShowsStar`。
    /// </summary>
    public static class CelestialViewBridge
    {
        private static bool lastLogged;
        private static bool loggedOnce;

        /// <summary>true = 当前处在天体视图（恒星系或地月系），巨构没有正确位姿。</summary>
        public static bool IsCelestialView
        {
            get
            {
                bool value = Compute();
                if (!loggedOnce || value != lastLogged)
                {
                    loggedOnce = true;
                    lastLogged = value;
                    LogState(value);
                }
                return value;
            }
        }

        private static bool Compute()
        {
            try
            {
                return WorldCelestialHost.Active;
            }
            catch (System.Exception)
            {
                // 世界未就绪 / 正在关闭：当作"不是天体视图"，绝不因此打断绘制
                return false;
            }
        }

        /// <summary>每次切换打一条（不是每帧）：这是"巨构什么时候消失"的唯一可核对记录。</summary>
        private static void LogState(bool celestialView)
        {
            try
            {
                string detail = "";
                try
                {
                    WorldCelestialNavigation? navigation = WorldCelestialHost.Navigation;
                    detail = "（恒星系=" + (navigation != null && navigation.ShowsStar)
                             + " 导航=" + (navigation != null) + "）";
                }
                catch (System.Exception)
                {
                    // 明细失败不影响结论
                }
                Log.Message(celestialView
                    ? "[巨构] 进入天体视图" + detail + "：巨构层停止绘制"
                    : "[巨构] 回到行星视图：巨构层恢复绘制");
            }
            catch (System.Exception)
            {
                // 日志不参与逻辑
            }
        }
    }
}
