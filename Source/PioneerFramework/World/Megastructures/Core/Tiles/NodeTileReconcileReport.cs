using System;

namespace PioneerFramework.Megastructures
{
    /// <summary>一次节点瓦片对账的结果（供日志与测试断言）。类型契约留在 PFL，计算核心在 RMS。</summary>
    public readonly record struct NodeTileReconcileReport(int Declarations, int Present, int Created, int Skipped,
                                                         int MissingGenerator, int Failed,
                                                         int Mismatched = 0)
    {
        public bool Anything => Created > 0 || MissingGenerator > 0 || Failed > 0 || Mismatched > 0;

        public override string ToString()
            => "声明=" + Declarations + " 已有=" + Present + " 新建=" + Created
               + " 跳过=" + Skipped + " 缺生成器=" + MissingGenerator + " 失败=" + Failed
               + (Mismatched > 0 ? " 与数据体不一致=" + Mismatched : "");
    }
}
