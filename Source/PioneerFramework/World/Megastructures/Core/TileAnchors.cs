// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：f4cc081
using System;

namespace PioneerFramework.Megastructures
{
    /// <summary>
    /// 瓦片锚的纯规则（2026-11-29 用户定"父级可以是一块瓦片，任何瓦片都行"）。
    ///
    /// 三件事，全部可测、无 Verse 依赖：
    ///   1. **声明侧**：`structureKind=Ground` 的节点必须是根节点（没有 parentNode），且必须声明 `TileAnchored`；
    ///      反过来，非 Ground 节点不得声明 `TileAnchored`。
    ///   2. **绑定侧**：`TileAnchored` 的绑定必须带有效 `LayerId` / `TileId`（≥0）。
    ///   3. **实例侧**：模板声明了瓦片锚 ⇒ 实例绑定必须也是瓦片锚；模板没声明 ⇒ 实例不得自己变成瓦片锚。
    ///
    /// 注意：这里**不查层/格是否存在**（那要游戏世界数据）。层/格的存在性由适配层的
    /// <see cref="TileAnchorFrameService"/> 在运行时回答；核心只保证"声明与绑定自洽"。
    /// </summary>
    public static class TileAnchorRules
    {
        public const string GroundNodeNotRoot = "GroundNodeNotRoot";
        public const string TileAnchorOnOrbital = "TileAnchorOnOrbital";
        public const string GroundNeedsTileAnchor = "GroundNeedsTileAnchor";
        public const string InvalidTileAnchor = "InvalidTileAnchor";
        public const string TileAnchorRequired = "TileAnchorRequired";
        public const string TileAnchorUnexpected = "TileAnchorUnexpected";

        /// <summary>声明侧：种类 + 空间模式 + 有没有父节点，三者必须自洽。</summary>
        public static bool ValidateDeclaration(StructureKind kind, SpatialMode mode, string parentNode, out string error)
        {
            error = "";
            bool isGround = kind == StructureKind.Ground;
            if (isGround && !string.IsNullOrEmpty(parentNode))
            {
                error = GroundNodeNotRoot;
                return false;
            }
            if (isGround && mode != SpatialMode.TileAnchored)
            {
                error = GroundNeedsTileAnchor;
                return false;
            }
            if (!isGround && mode == SpatialMode.TileAnchored)
            {
                error = TileAnchorOnOrbital;
                return false;
            }
            return true;
        }

        /// <summary>绑定侧：瓦片锚必须带有效层/格（≥0）。非瓦片锚一律放行（别的模式不看这两个字段）。</summary>
        public static bool ValidateBinding(SpatialBinding binding, out string error)
        {
            error = "";
            if (binding == null || binding.Mode != SpatialMode.TileAnchored)
            {
                return true;
            }
            if (binding.LayerId < 0 || binding.TileId < 0)
            {
                error = InvalidTileAnchor;
                return false;
            }
            return true;
        }

        /// <summary>实例侧：模板里是不是瓦片锚，决定实例里能不能/必须是不是瓦片锚。</summary>
        public static bool ValidateInstanceBinding(SpatialMode templateMode, SpatialBinding binding, out string error)
        {
            error = "";
            if (binding == null)
            {
                error = TileAnchorRequired;
                return false;
            }
            bool templateAnchored = templateMode == SpatialMode.TileAnchored;
            bool bindingAnchored = binding.Mode == SpatialMode.TileAnchored;
            if (templateAnchored && !bindingAnchored)
            {
                error = TileAnchorRequired;
                return false;
            }
            if (!templateAnchored && bindingAnchored)
            {
                error = TileAnchorUnexpected;
                return false;
            }
            return ValidateBinding(binding, out error);
        }

        /// <summary>两个坐标是否指同一块瓦片（层的格身份只有 "层 + 格号"）。</summary>
        public static bool SameTile(SpatialBinding a, SpatialBinding b)
        {
            return a != null && b != null && a.Mode == SpatialMode.TileAnchored && b.Mode == SpatialMode.TileAnchored
                   && a.LayerId == b.LayerId && a.TileId == b.TileId;
        }
    }
}
