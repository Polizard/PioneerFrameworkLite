using System;
using System.Collections.Generic;

namespace PioneerFramework.Ships
{
    /// <summary>世界地图编队面板附加动作的只读上下文（纯数据；不直接包含 Verse 对象）。</summary>
    public sealed class SpaceGroupPanelActionContext
    {
        public int groupId = -1;
        public int[] entityIds = Array.Empty<int>();
        /// <summary>该编组当前真实存在、已加载或已封存的地图 ID（去重）。</summary>
        public int[] mapIds = Array.Empty<int>();

        public bool HasActiveMap => mapIds != null && mapIds.Length > 0;
    }

    public sealed class SpaceGroupPanelActionResult
    {
        public bool success;
        public string message = "";

        public static SpaceGroupPanelActionResult Ok(string message = "")
            => new() { success = true, message = message ?? "" };

        public static SpaceGroupPanelActionResult Fail(string message)
            => new() { success = false, message = message ?? "" };
    }

    /// <summary>
    /// 世界地图普通编队面板的动作扩展点（子模组注册）。主面板每帧读取当前可显示动作；
    /// Execute 内必须自行重新校验真实状态并返回明确结果文案，不得依赖面板缓存的旧状态。
    /// </summary>
    public interface ISpaceGroupPanelAction
    {
        /// <summary>稳定 Id（注册表去重/测试清理用）。</summary>
        string Id { get; }

        /// <summary>显示排序（小在前；同序按 Id 稳定排序）。</summary>
        int Order { get; }

        /// <summary>当前编组是否显示按钮；显示时给出按钮文字与可选提示。</summary>
        bool TryGetButton(SpaceGroupPanelActionContext context, out string label, out string tooltip);

        /// <summary>点击后执行；必须重新校验条件，失败给出原因。</summary>
        SpaceGroupPanelActionResult Execute(SpaceGroupPanelActionContext context);
    }

    /// <summary>编队面板动作注册表（按 Id 去重；Order/Id 稳定排序）。</summary>
    public static class SpaceGroupPanelActionRegistry
    {
        private static readonly object sync = new();
        private static readonly Dictionary<string, ISpaceGroupPanelAction> actions = new(StringComparer.Ordinal);

        public static IReadOnlyList<ISpaceGroupPanelAction> Actions
        {
            get
            {
                lock (sync)
                {
                    var list = new List<ISpaceGroupPanelAction>(actions.Values);
                    list.Sort((a, b) =>
                    {
                        int byOrder = a.Order.CompareTo(b.Order);
                        return byOrder != 0 ? byOrder : string.CompareOrdinal(a.Id, b.Id);
                    });
                    return list;
                }
            }
        }

        public static bool Register(ISpaceGroupPanelAction action, out string error)
        {
            error = "";
            if (action == null) { error = "面板动作不能为空。"; return false; }
            string id = action.Id ?? "";
            if (string.IsNullOrWhiteSpace(id)) { error = "面板动作必须提供稳定 Id。"; return false; }
            lock (sync)
            {
                if (actions.ContainsKey(id)) { error = $"面板动作 `{id}` 已注册。"; return false; }
                actions[id] = action;
            }
            return true;
        }

        public static bool Unregister(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return false;
            lock (sync) return actions.Remove(id);
        }

        public static ISpaceGroupPanelAction? Find(string id)
        {
            if (string.IsNullOrWhiteSpace(id)) return null;
            lock (sync) return actions.TryGetValue(id, out ISpaceGroupPanelAction? action) ? action : null;
        }

        public static void Clear()
        {
            lock (sync) actions.Clear();
        }
    }
}
