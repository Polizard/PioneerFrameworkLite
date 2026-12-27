// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：8a28c7f
using UnityEngine;
using Verse;

namespace PioneerFramework
{
    /// <summary>
    /// **先驱框架Lite 的模组设置**（2026-10-11 用户口径：「搞一个开关，让玩家自己决定要不要替换星空和太阳（默认开启）」）。
    ///
    /// **一个开关管两头，缺一不可**：
    /// · **开（默认）**：世界视图（含含图编队地图的背景）里的太阳/星空用本模组补画的那套（`WorldSunBillboard` / `WorldStarfield`，
    ///   材质/朝向/视大小照原版）；原版 `GlobalDrawLayer_Sun` / `GlobalDrawLayer_Stars` **停用**（见 `VanillaSkySuppression`）。
    /// · **关**：一切照原版（原版那两层照画；我们补画的太阳/星空不画）。
    ///
    /// 为什么必须成对：原版那两套画在**球心外 20 单位**、平时靠**行星壳**挡，而行星表面 shader 全是**单面**（`cull=Back`）
    /// ⇒ **镜头一进壳（船落地/低空时背景相机在舱底外侧）就整片露出** ⇒ 只"补画"不"停用"会出现**两个太阳**（2026-10-11 用户实测报回）；
    /// 只"停用"不"补画"则天上什么都没有。⇒ 两条腿只有一个开关。
    /// </summary>
    public partial class PioneerFrameworkLiteSettings : ModSettings
    {
        /// <summary>是否用本模组的太阳/星空**替换**原版（**默认开**）。</summary>
        public bool replaceWorldSky = true;
        public bool spaceAiRandomEncounters;

        /// <summary>**坎星（Kerbin）魔法动量轮**（2026-10-27 用户裁定）：开 ⇒ 动量轮**不累积角动量**
        /// （引擎偏心力矩不进轮子），别的行为一概不变（已有 L 仍按原规则被 RCS 卸掉）。默认关。</summary>
        public bool kerbinMagicWheel;

        /// <summary>世界地图上所有编队的雷达扫描特效显示开关；跨局保留，默认显示。</summary>
        public bool showWorldRadarScanEffect = true;

        /// <summary>
        /// **巨构靠近虚化的两个距离**（世界单位）。用户 2026-11-28 定：这类参数**统一在这里调**，
        /// 不允许某个巨构/某个绘制层自己声明。
        /// 语义：相机到材质的距离 ≤ <see cref="fadeNear"/> ⇒ 完全消失；≥ <see cref="fadeFar"/> ⇒ 完全不透明；
        /// 中间按 stipple 渐隐（见 <see cref="Megastructures.ProximityFade"/>）。
        /// 默认 25 / 75，与 2026-11 之前写死在世界层里的值一致（改参数前画面不变）。
        /// </summary>
        public float fadeNear = 25f;
        public float fadeFar = 75f;

        /// <summary>
        /// **报错敏感度**（用户 2026-11-28 定，见 `文档\巨构_格数据体_声明schema草案.txt` §10）：
        /// 0 = 宽松（只报契约违反 ERROR/FATAL）/ 1 = 严格（连"本该被兜底"的提示也报，默认）。
        /// **它只决定报不报，不改变问题的严重性**——严重性由报错方按事实判定（Warn/Error/Fatal）。
        /// 存 int 而不是 enum：`Scribe_Values` 对 enum 的支持依赖版本，int 最稳。
        /// </summary>
        public int diagStrictness = 1;

        /// <summary>报错时是否暂停游戏（开发期开、发布默认关）。</summary>
        public bool pauseOnDataError;
        internal bool lockWorldPlanetView;

        /// <summary>
        /// 双击/聚焦编队时的**默认镜头模式**（跨局保存在 Mod 配置中）：
        /// `Free` / `ThirdPersonHull`（船体正向）/ `ThirdPersonVelocity`（速度正向）。
        /// </summary>
        internal PFViewGroupCameraMode pfviewFocusCameraMode = PFViewGroupCameraMode.ThirdPersonHull;

        /// <summary>
        /// **旧版键**（1.7 及以前）：true = 聚焦时默认第三人称（那时只有"船体正向"一种），false = 自由视角。
        /// 现在只用于迁移 —— 新键 `pfviewFocusCameraMode` 缺席时按它推断；保存时仍写回，方便降级。
        /// </summary>
        private bool legacyThirdPersonOnFocus = true;

        /// <summary>把虚化距离夹到合法区间（near ≥ 1、far 至少比 near 大 1；两个都读档/滑条后都要过一遍）。</summary>
        public void ClampFade()
        {
            if (fadeNear < 1f)
            {
                fadeNear = 1f;
            }
            if (fadeFar < fadeNear + 1f)
            {
                fadeFar = fadeNear + 1f;
            }
        }

        public override void ExposeData()
        {
            Scribe_Values.Look(ref replaceWorldSky, "replaceWorldSky", true);
            Scribe_Values.Look(ref spaceAiRandomEncounters, "spaceAiRandomEncounters");
            Scribe_Values.Look(ref kerbinMagicWheel, "kerbinMagicWheel", false);
            Scribe_Values.Look(ref showWorldRadarScanEffect, "showWorldRadarScanEffect", true);
            Scribe_Values.Look(ref fadeNear, "pfFadeNear", 25f);
            Scribe_Values.Look(ref fadeFar, "pfFadeFar", 75f);
            Scribe_Values.Look(ref diagStrictness, "diagStrictness", 1);
            Scribe_Values.Look(ref pauseOnDataError, "pauseOnDataError", false);
            if (diagStrictness < 0)
            {
                diagStrictness = 0;
            }
            if (diagStrictness > 1)
            {
                diagStrictness = 1;
            }
            ClampFade();
            Scribe_Values.Look(ref lockWorldPlanetView, "lockWorldPlanetView");

            // 降级兼容：旧键只表达「是否仍默认第三人称」（船体/速度正向都算 true）。
            if (Scribe.mode == LoadSaveMode.Saving)
                legacyThirdPersonOnFocus = pfviewFocusCameraMode != PFViewGroupCameraMode.Free;
            Scribe_Values.Look(ref legacyThirdPersonOnFocus, "pfviewThirdPersonOnFocus", true);

            // 旧键先读（缺省 true = 旧默认）；新键缺席（默认 -1）时按旧键迁移。
            int storedMode = Scribe.mode == LoadSaveMode.LoadingVars ? -1 : (int)pfviewFocusCameraMode;
            Scribe_Values.Look(ref storedMode, "pfviewFocusCameraMode", -1);
            pfviewFocusCameraMode = PFViewGroupCameraCore.MigrateMode(storedMode, legacyThirdPersonOnFocus);
            ExposePilotSettings();
            ExposeStellarSettings();   // P2 恒星画质档位（默认 VisualFirst = 现状观感）
        }
    }

    /// <summary>
    /// 模组入口（RimWorld 按"程序集里唯一的 `Mod` 子类"自动认领）。本模组此前没有 `Mod` 类；
    /// 2026-10-11 为"要不要替换世界视图的太阳与星空"这个玩家开关而加。
    /// 设置读写走标准通道：`GetSettings&lt;T&gt;()` / `WriteSettings()` ⇒ 存在 RimWorld 的配置里（跨局保留）。
    /// </summary>
    public partial class PioneerFrameworkLiteMod : Mod
    {
        /// <summary>设置实例（`Mod` 构造时建立）。headless/未构造时为 null ⇒ 各处一律按"默认开"处理
        /// （见 `VanillaSkySuppression.ReplaceEnabled`：`?? true`）。</summary>
        public static PioneerFrameworkLiteSettings? Settings;

        public PioneerFrameworkLiteMod(ModContentPack content) : base(content)
        {
            Settings = GetSettings<PioneerFrameworkLiteSettings>();

            // 2026-11-28 S3：环境量注册表 = 自由接口（变量名由表达式数据体自己声明，框架无白名单）。
            // 内置真实来源只有两个（world.seed/world.tick、def.<name>.<field>）；几何 face.* 等由 RMS 用时注册。
            Megastructures.EnvProviderWiring.EnsureRegistered();
            Megastructures.EnvironmentValues.ReportOnce();

            Celestial.CelestialFrameworkStartup.Initialize();

            // 2026-10-22 部件功能化 §7：**启动期自检**。
            // ① 内置组件全量触达（注册点在各自静态构造器里，只被目录预置 typeId 引用的组件不会自己注册）；
            // ② 角色失效表缺行 / 注册组件没声明 Role ⇒ 当场抛（"缺行 = 启动期报错，不是运行时静默"）。
            // 放在天文框架初始化之后：自检要看的是"全部注册都做完"之后的状态。
            Components.ComponentRegistry.RegisterBuiltIns();
            Components.PartRoleTable.Validate();
        }

        public override string SettingsCategory() => "先驱框架Lite";

        public override void DoSettingsWindowContents(Rect inRect)
        {
            if (Settings == null) return;

            var content = new Rect(0, 0, inRect.width - 20f, pilotSettingsHeight);
            Widgets.BeginScrollView(inRect, ref pilotSettingsScroll, content);
            var listing = new Listing_Standard();
            listing.Begin(content);
            // ⚠ 只用最小且确定的 API（`CheckboxLabeled(2 参)` / `Label`）——不确定的签名不猜（仓库纪律）
            listing.CheckboxLabeled("替换世界视图的太阳与星空（默认开）", ref Settings.replaceWorldSky);
            listing.CheckboxLabeled("PF_AI_RandomEncounters".Translate(), ref Settings.spaceAiRandomEncounters);
            listing.CheckboxLabeled("坎星（Kerbin）魔法动量轮（动量轮不累积角动量，默认关）", ref Settings.kerbinMagicWheel);
            listing.Gap(6f);
            listing.Label("开（默认）：世界视图与含图编队地图背景里的太阳/星空用本模组补画的那套；");
            listing.Label("原版那两套画在行星中心附近、只在镜头进入行星壳（船落地/低空）时才会露出来，已停用。");
            listing.Label("关：一切照原版（含「镜头进壳时会看到原版太阳/星空」这条）。");
            listing.Gap(18f);
            listing.Label("PFV_SettingsCamera".Translate());
            string mode = ("PFV_Camera_" + Settings.pfviewFocusCameraMode).Translate();
            if (Widgets.ButtonText(listing.GetRect(30f), "PFV_SettingsFocusMode".Translate(mode)))
            {
                var options = new System.Collections.Generic.List<FloatMenuOption>();
                foreach (PFViewGroupCameraMode value in System.Enum.GetValues<PFViewGroupCameraMode>())
                {
                    PFViewGroupCameraMode captured = value;
                    options.Add(new(("PFV_Camera_" + value).Translate(), () => Settings.pfviewFocusCameraMode = captured));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
            listing.Label("PFV_SettingsFocusModeTip".Translate());
            listing.Gap(18f);
            // 2026-10-28：默认恢复旧版恒星视觉；新版渲染只作为玩家自选项保留。
            listing.Label("PFV_SettingsStellar".Translate());
            listing.CheckboxLabeled("PFV_SettingsStellarFast".Translate(), ref Settings.useFastStellarRenderer);
            listing.Label("PFV_SettingsStellarFastTip".Translate());
            string stellarTier = ("PFV_StellarQuality_" + Settings.stellarQuality).Translate();
            if (Widgets.ButtonText(listing.GetRect(30f), "PFV_SettingsStellarTier".Translate(stellarTier)))
            {
                var options = new System.Collections.Generic.List<FloatMenuOption>();
                foreach (PFViewStellarQuality value in System.Enum.GetValues<PFViewStellarQuality>())
                {
                    PFViewStellarQuality captured = value;
                    options.Add(new(("PFV_StellarQuality_" + value).Translate(), () => Settings.stellarQuality = captured));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
            listing.Label("PFV_SettingsStellarTip".Translate());
            // 2026-11-28：巨构靠近虚化距离（全局唯一来源，巨构自己不许声明）
            listing.Gap(18f);
            listing.Label("巨构靠近虚化");
            Rect nearRect = listing.GetRect(26f);
            nearRect.width -= 60f;
            Settings.fadeNear = Widgets.HorizontalSlider(nearRect, Settings.fadeNear, 1f, 200f, false,
                                                         null, null, null, 1f);
            Widgets.Label(new Rect(nearRect.xMax + 6f, nearRect.y, 56f, 26f), "近 " + Settings.fadeNear.ToString("F0"));
            Rect farRect = listing.GetRect(26f);
            farRect.width -= 60f;
            Settings.fadeFar = Widgets.HorizontalSlider(farRect, Settings.fadeFar, 5f, 400f, false,
                                                        null, null, null, 1f);
            Widgets.Label(new Rect(farRect.xMax + 6f, farRect.y, 56f, 26f), "远 " + Settings.fadeFar.ToString("F0"));
            Settings.ClampFade();

            // 2026-11-28：报错敏感度（只决定报不报）+ 错误时暂停
            listing.Gap(18f);
            listing.Label("报错敏感度");
            string[] strictNames = { "宽松", "严格" };
            int strict = Settings.diagStrictness;
            if (strict < 0 || strict > 1)
            {
                strict = 1;
            }
            if (Widgets.ButtonText(listing.GetRect(30f), "敏感度：" + strictNames[strict]))
            {
                var options = new System.Collections.Generic.List<FloatMenuOption>();
                for (int i = 0; i < strictNames.Length; i++)
                {
                    int captured = i;
                    options.Add(new FloatMenuOption(strictNames[i], () => Settings.diagStrictness = captured));
                }
                Find.WindowStack.Add(new FloatMenu(options));
            }
            listing.CheckboxLabeled("报错时暂停游戏", ref Settings.pauseOnDataError);
            DrawPilotSettings(listing);
            pilotSettingsHeight = listing.CurHeight + 12f;
            listing.End();
            Widgets.EndScrollView();
        }

        public override void WriteSettings()
        {
            base.WriteSettings();
            Settings?.Write();
        }
    }
}
