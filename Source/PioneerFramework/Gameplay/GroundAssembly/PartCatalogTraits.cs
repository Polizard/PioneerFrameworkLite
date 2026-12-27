using System.Globalization;
using System.Collections.Generic;

namespace PioneerFramework.GroundAssembly
{
    /// <summary>
    /// **目录件的实际装配能力**（2026-12-21，批 B9）：与 `DesignPartAssembler.BuildParts` 的建件规则同口径。
    ///
    /// 火箭设计校验原先把"角色"当作 design row 的 `category` 唯一判定（tank 行才有罐、control 行才有
    /// 控制核心）；但普适目录允许**单 part 多角色**：生产小飞机是 category=thruster + `tankCapacityKg`
    /// + `presets` 里的 `PropellantTankComponentData`/`ControlCoreComponentData`。
    /// 这里只回答"这个目录件装出来会不会带罐 / 控制核心"，不改变任何已有 category 口径。
    /// </summary>
    public static class PartCatalogTraits
    {
        /// <summary>目录件自带储罐能力：category=tank/rcs-tank，或 presets 里有容量 &gt; 0 的罐。</summary>
        public static bool ProvidesTank(ShipPartDef? def)
        {
            if (def == null) return false;
            if (def.category == "tank" || def.category == "rcs-tank") return true;
            return PresetTankCapacityKg(def) > 0f;
        }

        /// <summary>目录件自带控制核心：category=control，或 presets 里有 ControlCoreComponentData。</summary>
        public static bool ProvidesControlCore(ShipPartDef? def)
        {
            if (def == null) return false;
            if (def.category == "control") return true;
            if (def.presets == null) return false;
            for (int i = 0; i < def.presets.Count; i++)
            {
                var preset = def.presets[i];
                if (preset != null && preset.typeId == "ControlCoreComponentData") return true;
            }
            return false;
        }

        /// <summary>presets 中 PropellantTankComponentData 的 capacityKg 之和（无/非法/≤0 跳过）。</summary>
        public static float PresetTankCapacityKg(ShipPartDef? def)
        {
            if (def?.presets == null) return 0f;
            float sum = 0f;
            for (int i = 0; i < def.presets.Count; i++)
            {
                var preset = def.presets[i];
                if (preset == null || preset.typeId != "PropellantTankComponentData" || preset.parameters == null)
                    continue;
                for (int p = 0; p < preset.parameters.Count; p++)
                {
                    var param = preset.parameters[p];
                    if (param != null && param.key == "capacityKg"
                        && float.TryParse(param.value, NumberStyles.Float, CultureInfo.InvariantCulture, out float cap)
                        && cap > 0f)
                    {
                        sum += cap;
                        break;
                    }
                }
            }
            return sum;
        }
    }
}
