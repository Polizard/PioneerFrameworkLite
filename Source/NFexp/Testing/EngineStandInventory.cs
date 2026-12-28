using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace NFexp.Testing
{
    /// <summary>试车台一类材料的到料行（当前项目/倍率所需、已送到容器、还缺多少）。</summary>
    public readonly record struct EngineStandMaterialRow(EngineTestMaterialKind kind, string defName, ThingDef? def,
        int required, int delivered)
    {
        public int Missing => Math.Max(0, required - delivered);
        public string Label => def?.LabelCap.ToString() ?? defName;
    }

    /// <summary>试车材料物品 defName → ThingDef（显式失败：缺定义记红并返回 null，由调用方拒绝扣/送料）。</summary>
    public static class EngineStandMaterialDefs
    {
        public static ThingDef? Find(EngineTestMaterialKind kind)
        {
            string defName = EngineStandRules.MaterialDefName(kind);
            ThingDef? def = DefDatabase<ThingDef>.GetNamedSilentFail(defName);
            if (def == null)
                Log.ErrorOnce("[NFexp] 找不到试车材料物品定义：" + defName + "（无法核料/扣料）。", 0x4E465401 + (int)kind);
            return def;
        }
    }

    /// <summary>以试车台 ThingOwner 容器为权威库存的适配器（纯核 IEngineStandInventory 的运行期实现）。</summary>
    public sealed class ThingOwnerEngineStandInventory : IEngineStandInventory
    {
        private readonly CompEngineStand stand;

        public ThingOwnerEngineStandInventory(CompEngineStand stand)
        {
            this.stand = stand ?? throw new ArgumentNullException(nameof(stand));
        }

        public int Count(EngineTestMaterialKind kind)
        {
            ThingDef? def = EngineStandMaterialDefs.Find(kind);
            if (def == null) return 0;
            return stand.GetDirectlyHeldThings().TotalStackCountOfDef(def);
        }

        public bool TryConsume(IReadOnlyList<EngineStandMaterialAmount> amounts)
        {
            if (amounts == null) throw new ArgumentNullException(nameof(amounts));
            ThingOwner owner = stand.GetDirectlyHeldThings();

            // 全成或全不成：先核对全部数量，再实际移除；核不过就不动任何物品。
            for (int i = 0; i < amounts.Count; i++)
            {
                EngineStandMaterialAmount a = amounts[i];
                if (a.amount < 0) throw new ArgumentOutOfRangeException(nameof(amounts), "扣除数量不能为负。");
                if (a.amount == 0) continue;
                ThingDef? def = EngineStandMaterialDefs.Find(a.kind);
                if (def == null) return false;
                int have = owner.TotalStackCountOfDef(def);
                if (have < a.amount)
                {
                    Log.ErrorOnce("[NFexp] 试车台扣料核对失败（" + def.defName + " 需要 " + a.amount + "，库存 " + have + "）。", 0x4E465402);
                    return false;
                }
            }

            for (int i = 0; i < amounts.Count; i++)
            {
                EngineStandMaterialAmount a = amounts[i];
                if (a.amount <= 0) continue;
                ThingDef? def = EngineStandMaterialDefs.Find(a.kind);
                if (def == null) return false;
                int remaining = a.amount;
                while (remaining > 0)
                {
                    Thing? stack = null;
                    for (int j = 0; j < owner.Count; j++)
                    {
                        Thing candidate = owner[j];
                        if (candidate != null && candidate.def == def && candidate.stackCount > 0)
                        {
                            stack = candidate;
                            break;
                        }
                    }
                    if (stack == null)
                    {
                        Log.ErrorOnce("[NFexp] 试车台扣料失败：容器内找不到 " + def.defName + "。", 0x4E465403);
                        return false;
                    }
                    int take = Math.Min(remaining, stack.stackCount);
                    Thing? removed = owner.Take(stack, take);
                    if (removed == null)
                    {
                        Log.ErrorOnce("[NFexp] 试车台扣料失败：ThingOwner.Take 返回空（" + def.defName + "）。", 0x4E465404);
                        return false;
                    }
                    removed.Destroy(DestroyMode.Vanish);
                    remaining -= take;
                }
            }
            return true;
        }
    }
}
