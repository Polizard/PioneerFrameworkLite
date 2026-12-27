using System;
using System.Collections.Generic;
using Verse;

namespace PioneerFramework.Ships
{
    /// <summary>
    /// 飞行程序库（阶段二 §4「设计图、飞行程序、任务模板可以提前保存」）：
    /// 在创建实际发射任务之前保存/编辑/复用程序；任务通过 id 引用，或把 GetCopy 赋给 LaunchMissionSpec.program。
    /// 运行态飞行结果不保存在这里；实际任务/结果仍归 LaunchMissionService。
    /// </summary>
    public sealed class FlightProgramLibrary : GameComponent
    {
        private List<FlightProgram> programs = new();
        private int nextProgramNumber = 1;

        public FlightProgramLibrary(Game game) { }

        public static FlightProgramLibrary? Instance => Current.Game?.GetComponent<FlightProgramLibrary>();

        public static FlightProgramLibrary Require()
        {
            Game? game = Current.Game;
            if (game == null) throw new InvalidOperationException("FlightProgramLibrary requires Current.Game.");
            FlightProgramLibrary? library = game.GetComponent<FlightProgramLibrary>();
            if (library == null)
            {
                library = new FlightProgramLibrary(game);
                game.components.Add(library);
            }
            return library;
        }

        public IReadOnlyList<FlightProgram> Programs => programs;

        /// <summary>保存程序副本（不覆盖调用方对象）；返回库内副本。空 programId 自动分配；同 id 覆盖并递增 revision。</summary>
        public FlightProgram Save(FlightProgram? program)
        {
            if (program == null) throw new ArgumentNullException(nameof(program));
            FlightProgram copy = program.Clone();
            if (string.IsNullOrWhiteSpace(copy.programId)) copy.programId = "flight-program-" + (nextProgramNumber++);
            copy.name ??= "";
            copy.designId ??= "";
            copy.notes ??= "";
            int index = programs.FindIndex(p => p != null && p.programId == copy.programId);
            if (index >= 0)
            {
                copy.revision = Math.Max(programs[index].revision, copy.revision) + 1;
                programs[index] = copy;
                return copy.Clone();
            }
            copy.revision = Math.Max(1, copy.revision);
            programs.Add(copy);
            return copy.Clone();
        }

        public FlightProgram? GetCopy(string? programId)
        {
            if (string.IsNullOrWhiteSpace(programId)) return null;
            for (int i = 0; i < programs.Count; i++)
                if (programs[i] != null && programs[i].programId == programId) return programs[i].Clone();
            return null;
        }

        public bool Delete(string? programId)
        {
            if (string.IsNullOrWhiteSpace(programId)) return false;
            return programs.RemoveAll(p => p != null && p.programId == programId) > 0;
        }

        /// <summary>分配一个新的空程序（带稳定 id）；玩家/子模组可随后编辑并 Save。</summary>
        public FlightProgram CreateEmpty(string name = "")
            => FlightProgramRules.CreateEmpty(name, "flight-program-" + (nextProgramNumber++));

        public override void ExposeData()
        {
            base.ExposeData();
            Scribe_Collections.Look(ref programs, "flightPrograms", LookMode.Deep);
            Scribe_Values.Look(ref nextProgramNumber, "nextFlightProgramNumber", 1);
            if (Scribe.mode == LoadSaveMode.PostLoadInit)
            {
                programs ??= new List<FlightProgram>();
                programs.RemoveAll(p => p == null);
                nextProgramNumber = Math.Max(1, nextProgramNumber);
                foreach (FlightProgram p in programs)
                    if (string.IsNullOrWhiteSpace(p.programId)) p.programId = "flight-program-" + (nextProgramNumber++);
            }
        }

        public override void StartedNewGame()
        {
            programs.Clear();
            nextProgramNumber = 1;
        }
    }
}
