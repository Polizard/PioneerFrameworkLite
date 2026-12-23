// [RMS-ADD 2026-12-23] 原因：我们加进 PFL 的新增文件，被 PFL 现有接线/内部类型引用或编译目标依赖，无法整体取出，暂留并打记号；上游基线 bbb8816；添加提交：dddf8d1
using System;
using System.Collections.Generic;
using RimWorld.Planet;

namespace PioneerFramework.Tiles
{
    /// <summary>
    /// 引用迁移上下文（P3 扩展点；预检 / 迁移 / 回滚 / 提交后回调共用同一份）。
    /// 只描述"这次编辑把旧 id 变成了什么"，不含任何内容名：
    /// <list type="bullet">
    /// <item><see cref="Remap"/>：旧 id → 新 id（-1 = 已删）；新句柄 → 新 id；</item>
    /// <item><see cref="IsPrecheck"/> = true 表示**改层之前**的预检（此时层仍是旧状态、世界未被改动；只能读、只能报问题）；</item>
    /// <item>旧 id 必须在 [0, <see cref="OldCount"/>) 内（越界由 <see cref="TileIdRemap"/> 抛）。</item>
    /// </list>
    /// </summary>
    public sealed class PlanetTileEditReferenceContext
    {
        internal PlanetTileEditReferenceContext(PlanetLayer layer, TileIdRemap remap, bool isPrecheck)
        {
            Layer = layer;
            Remap = remap;
            IsPrecheck = isPrecheck;
        }

        /// <summary>被编辑的层（同一对象，LayerID 不变）。</summary>
        public PlanetLayer Layer { get; }

        /// <summary>旧 id 去向 + 新句柄分配。</summary>
        public TileIdRemap Remap { get; }

        /// <summary>true = 改层之前的预检；false = 已提交/正在迁移/回滚阶段。</summary>
        public bool IsPrecheck { get; }

        public int OldCount => Remap.OldCount;

        public int NewCount => Remap.NewCount;

        /// <summary>是否有格被删除（旧 id → -1）。</summary>
        public bool HasDeletions
        {
            get
            {
                for (int old = 0; old < OldCount; old++)
                {
                    if (Remap.MapOld(old) < 0)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        /// <summary>是否有格被搬动（旧 id → 另一个新 id；交换删除的末格）。</summary>
        public bool HasMoves
        {
            get
            {
                for (int old = 0; old < OldCount; old++)
                {
                    int mapped = Remap.MapOld(old);
                    if (mapped >= 0 && mapped != old)
                    {
                        return true;
                    }
                }
                return false;
            }
        }

        /// <summary>是否发生任何 id 变化（删除或搬动）——没有就不必预检/迁移引用。</summary>
        public bool HasStructuralChanges => HasDeletions || HasMoves;

        public bool IsDeleted(int oldTileId) => Remap.IsDeleted(oldTileId);

        public bool IsMoved(int oldTileId)
        {
            int mapped = Remap.MapOld(oldTileId);
            return mapped >= 0 && mapped != oldTileId;
        }

        /// <summary>旧 id 的新 id（-1 = 已删）。</summary>
        public int NewIdOf(int oldTileId) => Remap.MapOld(oldTileId);

        /// <summary>旧 id 对应的新 <see cref="PlanetTile"/>（同层）；已删则抛。</summary>
        public PlanetTile NewTileOf(int oldTileId)
        {
            int mapped = Remap.MapOld(oldTileId);
            if (mapped < 0)
            {
                throw new InvalidOperationException("旧格 #" + oldTileId + " 已被删除，没有新 PlanetTile");
            }
            return new PlanetTile(mapped, Layer);
        }
    }

    /// <summary>
    /// 引用迁移的可逆记录：迁移方每改一处就 <see cref="Add"/> 一条"如何撤销"的动作；
    /// 框架回滚时按**登记逆序**执行全部 undo 动作（<see cref="UndoAll"/>）。动作抛异常 = 回滚失败（FATAL）。
    /// </summary>
    public sealed class TileReferenceChangeLog
    {
        private readonly List<Entry> entries = new List<Entry>();

        private readonly struct Entry
        {
            public readonly string Owner;
            public readonly string Description;
            public readonly Action Undo;

            public Entry(string owner, string description, Action undo)
            {
                Owner = owner;
                Description = description;
                Undo = undo;
            }
        }

        /// <summary>当前未撤销的记录条数。</summary>
        public int Count => entries.Count;

        /// <summary>登记一条可撤销的迁移动作（<paramref name="owner"/> = 迁移器 Id 或内置标记）。</summary>
        public void Add(string owner, string description, Action undo)
        {
            if (string.IsNullOrEmpty(owner))
            {
                throw new ArgumentException("owner 不能为空", nameof(owner));
            }
            if (string.IsNullOrEmpty(description))
            {
                throw new ArgumentException("description 不能为空", nameof(description));
            }
            entries.Add(new Entry(owner, description, undo ?? throw new ArgumentNullException(nameof(undo))));
        }

        /// <summary>登记的说明（日志/诊断用）。</summary>
        public IReadOnlyList<string> Descriptions
        {
            get
            {
                string[] list = new string[entries.Count];
                for (int i = 0; i < list.Length; i++)
                {
                    list[i] = entries[i].Owner + ":" + entries[i].Description;
                }
                return list;
            }
        }

        /// <summary>逆序执行全部 undo 并清空；任一 undo 抛异常则立即向上抛（剩余条目保留，便于诊断）。</summary>
        public void UndoAll()
        {
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                entries[i].Undo();
                entries.RemoveAt(i);
            }
        }

        /// <summary>丢弃全部记录（不回滚；仅用于失败后确认已撤销/清理）。</summary>
        public void Clear() => entries.Clear();
    }

    /// <summary>
    /// 外部系统的"瓦片引用迁移器"（P3 扩展点；本轮只给接口与注册表，暂无具体业务迁移器）。
    /// 约定：
    /// <list type="bullet">
    /// <item><see cref="ValidateReferences"/>：**改层之前**调用，只读、把问题逐条加进 <c>issues</c>（一次列全）；
    /// 有任何问题 ⇒ 整批拒绝、层零改动。</item>
    /// <item><see cref="MigrateReferences"/>：层已覆写（S3）后、外部刷新（S4）前调用；把改动登记为 undo 动作
    /// （<see cref="TileReferenceChangeLog.Add"/>）；抛异常 ⇒ 回滚。</item>
    /// <item><see cref="RollbackReferences"/>：回滚时调用（在框架执行完 <see cref="TileReferenceChangeLog.UndoAll"/> 之后），
    /// 用于不在 log 里的状态复原/核对；抛异常 ⇒ 回滚失败（FATAL）。</item>
    /// </list>
    /// 一个迁移器只应对自己负责的数据做"检查—迁移—逆迁移"；不得改层数组（那是 Writer 的活）。
    /// </summary>
    public interface ITileReferenceMigrator
    {
        /// <summary>稳定 Id（注册表内唯一；用于日志/去重）。</summary>
        string Id { get; }

        /// <summary>预检（只读）：把未处置的问题加进 <paramref name="issues"/>。</summary>
        void ValidateReferences(PlanetTileEditReferenceContext context, List<string> issues);

        /// <summary>迁移（可逆）：执行迁移，并把每处改动的 undo 动作登记进 <paramref name="log"/>。</summary>
        void MigrateReferences(PlanetTileEditReferenceContext context, TileReferenceChangeLog log);

        /// <summary>回滚收尾（在 log.UndoAll 之后调用）：用于非 log 状态复原或核对。</summary>
        void RollbackReferences(PlanetTileEditReferenceContext context, TileReferenceChangeLog log);
    }

    /// <summary>
    /// 编辑参与者（P3 扩展点；不碰迁移，只在提交成功 / 回滚完成后收到通知，用于清缓存、刷新派生显示等）。
    /// 回调抛异常的处理：<see cref="OnAfterCommit"/> 抛 → 视为 S5 失败并回滚；
    /// <see cref="OnAfterRollback"/> 抛 → 回滚失败（FATAL）。回调内不得再调用 Apply（重入禁止）。
    /// </summary>
    public interface IPlanetTileEditParticipant
    {
        /// <summary>提交成功后（H5 校验通过、旧对象释放之前）调用。</summary>
        void OnAfterCommit(PlanetTileEditReferenceContext context);

        /// <summary>回滚成功（R1/R2/R3 均通过）后调用。</summary>
        void OnAfterRollback(PlanetTileEditReferenceContext context);
    }

    /// <summary>
    /// 扩展点注册表（P3）：**静态（进程级）**，非实例级。
    /// 生命周期：世界每次 <c>World.FinalizeInit</c>（新开局 / 读档）后由 <c>PlanetLayerEditHooks</c> 的后置补丁调用
    /// <see cref="Reset"/> **清空**（避免旧世界对象被旧迁移器引用）；需要迁移器的内容包应在世界就绪后重新注册
    /// （启动期静态注册会在首次读档/新局时被清掉）。`Reset()` 公开，测试/调试可随时清空。
    /// 迁移器按注册顺序执行（回滚逆序）；参与者同理。注册的委托对象由注册方持有。
    /// </summary>
    public static class PlanetTileEditExtensions
    {
        private static readonly List<ITileReferenceMigrator> migrators = new List<ITileReferenceMigrator>();
        private static readonly List<IPlanetTileEditParticipant> participants = new List<IPlanetTileEditParticipant>();

        public static IReadOnlyList<ITileReferenceMigrator> Migrators => migrators;

        public static IReadOnlyList<IPlanetTileEditParticipant> Participants => participants;

        /// <summary>注册一个引用迁移器（Id 不得重复/为空，否则抛 <see cref="InvalidOperationException"/>）。</summary>
        public static void Register(ITileReferenceMigrator migrator)
        {
            if (migrator == null)
            {
                throw new ArgumentNullException(nameof(migrator));
            }
            if (string.IsNullOrEmpty(migrator.Id))
            {
                throw new InvalidOperationException("迁移器 Id 不能为空");
            }
            for (int i = 0; i < migrators.Count; i++)
            {
                if (migrators[i].Id == migrator.Id)
                {
                    throw new InvalidOperationException("迁移器 Id 重复：" + migrator.Id);
                }
            }
            migrators.Add(migrator);
        }

        /// <summary>注销迁移器（按引用相等；返回是否存在过）。</summary>
        public static bool Unregister(ITileReferenceMigrator migrator) => migrators.Remove(migrator);

        /// <summary>注册一个编辑参与者（重复注册同一实例被忽略）。</summary>
        public static void Register(IPlanetTileEditParticipant participant)
        {
            if (participant == null)
            {
                throw new ArgumentNullException(nameof(participant));
            }
            if (participants.Contains(participant))
            {
                return;
            }
            participants.Add(participant);
        }

        /// <summary>注销参与者（按引用相等）。</summary>
        public static bool Unregister(IPlanetTileEditParticipant participant) => participants.Remove(participant);

        /// <summary>清空全部迁移器与参与者（世界 FinalizeInit 后自动调用；也供测试/调试显式清理）。</summary>
        public static void Reset()
        {
            migrators.Clear();
            participants.Clear();
        }

        internal static ITileReferenceMigrator[] SnapshotMigrators() => migrators.ToArray();

        internal static IPlanetTileEditParticipant[] SnapshotParticipants() => participants.ToArray();
    }
}
