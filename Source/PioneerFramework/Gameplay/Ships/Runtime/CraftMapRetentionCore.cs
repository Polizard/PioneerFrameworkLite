using System;
using System.Collections.Generic;

namespace PioneerFramework
{
    public enum CraftMapRetentionDecision
    {
        Default = 0,
        Retain = 1
    }

    /// <summary>子模组保图策略：已部署站的挂图结构件损毁/拆换时，先询问是否保图、换挂或挂起待修。
    /// 位于 Runtime（引用 SpaceEntity/SpacePart，非纯核）；Pure.Tests 不链接本文件。</summary>
    public interface ICraftMapRetentionPolicy
    {
        string Id { get; }
        CraftMapRetentionDecision Evaluate(SpaceEntity entity, SpacePart part, int mapId, out string note);
    }

    public static class CraftMapRetentionRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, ICraftMapRetentionPolicy> rules = new(StringComparer.Ordinal);

        public static bool Register(ICraftMapRetentionPolicy rule, out string error)
        {
            error = "";
            if (rule == null || string.IsNullOrWhiteSpace(rule.Id)) { error = "保图策略必须提供稳定 Id。"; return false; }
            lock (sync)
            {
                if (rules.ContainsKey(rule.Id)) { error = $"保图策略 `{rule.Id}` 已注册。"; return false; }
                rules[rule.Id] = rule;
            }
            return true;
        }

        public static bool Unregister(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return rules.Remove(id!);
        }

        public static void Clear()
        {
            lock (sync) rules.Clear();
        }

        public static bool ShouldRetain(SpaceEntity entity, SpacePart part, int mapId, out string note)
        {
            note = "";
            if (entity == null || part == null || mapId < 0) return false;
            List<ICraftMapRetentionPolicy> snapshot;
            lock (sync) snapshot = new List<ICraftMapRetentionPolicy>(rules.Values);
            snapshot.Sort((a, b) => string.CompareOrdinal(a.Id, b.Id));
            bool retain = false;
            for (int i = 0; i < snapshot.Count; i++)
            {
                try
                {
                    CraftMapRetentionDecision decision = snapshot[i].Evaluate(entity, part, mapId, out string ruleNote);
                    if (!string.IsNullOrWhiteSpace(ruleNote)) note = string.IsNullOrWhiteSpace(note) ? ruleNote : note + "；" + ruleNote;
                    if (decision == CraftMapRetentionDecision.Retain) retain = true;
                }
                catch (Exception e)
                {
                    note = string.IsNullOrWhiteSpace(note) ? $"保图策略 {snapshot[i].Id} 异常：{e.Message}" : note + $"；保图策略 {snapshot[i].Id} 异常：{e.Message}";
                }
            }
            return retain;
        }
    }
}
