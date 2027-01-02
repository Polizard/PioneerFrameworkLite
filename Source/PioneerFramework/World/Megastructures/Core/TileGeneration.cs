// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：5ac77ef
using System;
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 节点声明"我要生成瓦片"时使用的方式。瓦片 = 能承载一张具体地图的表面。
    ///
    /// 说明：这里只做**声明与桥接**，不复制生成逻辑。
    /// - PlanetSurface：走原版/PFL 现存链路（WorldGenStep_Terrain.GenerateFresh / CelestialWorldGenStep.GenerateFresh），零改造；
    /// - RingSurface（2）：**W5 起退役**。旧星环专属层随旧 RingWorld 归档；去层星环由 RMS 的 rms.tilegen.ring 生成器直接写宿主层，
    ///   不再经过 PFL 的 TileGenKind 桥接表。保留枚举值只为兼容旧二进制/旧数值，桥接表里没有它（Validate 会报 MissingBridge）。
    /// 来源：2026-11-26 收回主线（PFL 即本仓库）。
    /// </summary>
    public enum TileGenKind
    {
        None = 0,
        PlanetSurface = 1,
        /// <summary>W5 退役：旧星环专属层已归档，无内置桥。</summary>
        RingSurface = 2
    }

    /// <summary>某一种瓦片生成方式的桥接目标：给适配层用的稳定 id + 现有入口 + 前置条件。</summary>
    public sealed class TileGenTarget
    {
        /// <summary>稳定 id，供适配层注册/解析（不是本地化文本）。</summary>
        public string Id { get; set; } = "";
        /// <summary>PFL 里真实的入口（文件/类型/方法名，供核对用，不参与运行）。</summary>
        public string EntryPoint { get; set; } = "";
        /// <summary>是否需要 Odyssey（true 时调用方必须先检查 ModsConfig.OdysseyActive）。</summary>
        public bool RequiresOdyssey { get; set; }
    }

    /// <summary>
    /// 瓦片生成声明的纯规则与桥接表。
    /// 设计约束：**每一种非 None 的 TileGenKind 都必须在桥接表里出现**，
    /// 这样"节点声明了要造瓦片却没接上生成代码"在测试阶段就会被挡住，而不是运行时静默失败。
    /// </summary>
    public static class TileGenRules
    {
        public const string TileGenOnOrbital = "TileGenOnOrbital";
        public const string TileGenWithoutHost = "TileGenWithoutHost";
        public const string UnknownTileGenKind = "UnknownTileGenKind";
        public const string MissingBridge = "MissingBridge";

        private static readonly Dictionary<TileGenKind, TileGenTarget> bridges = new()
        {
            [TileGenKind.PlanetSurface] = new TileGenTarget
            {
                Id = "pfl.tilegen.planet",
                EntryPoint = "WorldGenStep_Terrain.GenerateFresh / CelestialWorldGenStep.GenerateFresh",
                RequiresOdyssey = false
            },
        };

        /// <summary>节点声明是否自洽：轨道节点不得造瓦片；造瓦片必须是地面节点且已声明瓦片宿主。</summary>
        public static bool Validate(StructureKind kind, TileHostKind host, TileGenKind gen, out string error)
        {
            error = "";
            if (gen != TileGenKind.None && !Enum.IsDefined(typeof(TileGenKind), gen))
            {
                error = UnknownTileGenKind;
                return false;
            }
            if (gen == TileGenKind.None)
            {
                return true;
            }
            if (kind != StructureKind.Ground)
            {
                error = TileGenOnOrbital;
                return false;
            }
            if (host == TileHostKind.None)
            {
                error = TileGenWithoutHost;
                return false;
            }
            if (!bridges.ContainsKey(gen))
            {
                error = MissingBridge;
                return false;
            }
            return true;
        }

        /// <summary>把声明桥接到现有生成代码；返回 false = 没有实现（应当被测试挡住）。</summary>
        public static bool TryResolve(TileGenKind gen, out TileGenTarget target)
        {
            return bridges.TryGetValue(gen, out target!);
        }

        /// <summary>本轮是否需要先检查 Odyssey 才能走这条路。</summary>
        public static bool RequiresOdyssey(TileGenKind gen)
        {
            return bridges.TryGetValue(gen, out TileGenTarget target) && target.RequiresOdyssey;
        }

        /// <summary>桥接表里登记的全部方式（供测试做"声明↔实现"完整性检查）。</summary>
        public static IEnumerable<TileGenKind> BridgedKinds => bridges.Keys;
    }
}
