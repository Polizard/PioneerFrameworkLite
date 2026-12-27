// [RMS-ADD 2026-12-23] 原因：本文件是 PFL 上游文件，其中含我方改动；文件不能整体取出，按口径打记号；上游基线 bbb8816；提交：a96812f
using System.Collections.Generic;

namespace PioneerFramework.Megastructures
{
    public interface IMegastructureService
    {
        FrameworkResult Create(CreateStructureRequest request);
        FrameworkResult Execute(StructureCommand command);
        StructureState? GetSnapshot(string instanceId);
        IReadOnlyList<StructureState> Snapshots { get; }
    }
}
