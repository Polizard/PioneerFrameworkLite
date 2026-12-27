using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using PioneerFramework.Ships;
using Verse;
using Xunit;

namespace PioneerFramework.Tests
{
    /// <summary>飞行程序库：实际任务创建前保存/引用/复用；Scribe 往返与版本递增。不启动游戏。</summary>
    public sealed class FlightProgramLibraryTests
    {
        private sealed class FakeGame : IDisposable
        {
            private readonly Game? previous;
            public readonly Game Game;
            public readonly FlightProgramLibrary Library;
            public FakeGame()
            {
                previous = Current.Game;
                Game = (Game)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(Game));
                Game.components = new List<GameComponent>();
                Library = new FlightProgramLibrary(Game);
                Game.components.Add(Library);
                Current.Game = Game;
            }
            public void Dispose() => Current.Game = previous;
        }

        [Fact]
        public void SaveGetDelete_RevisionAndIsolation_AndScribeRoundTrip()
        {
            string path = Path.Combine(Path.GetTempPath(), "pfl_flightlib_" + Guid.NewGuid().ToString("N") + ".xml");
            using var world = new FakeGame();
            try
            {
                FlightProgram program = world.Library.CreateEmpty("预存程序");
                program.actions.Add(new FlightProgramAction { id = "a1", actionId = FlightProgramActionIds.Ignition, enabled = true });
                FlightProgram saved = world.Library.Save(program);
                Assert.False(string.IsNullOrWhiteSpace(saved.programId));
                Assert.Equal(1, saved.revision);
                Assert.Equal("预存程序", saved.name);
                List<FlightProgram> list = world.Library.Programs.ToList();
                Assert.Single(list);
                Assert.NotSame(list[0], saved); // Save 返回副本，库内对象不被外部引用直接改写
                Assert.Equal(saved.programId, list[0].programId);

                saved.name = "外部修改";
                FlightProgram copy = world.Library.GetCopy(saved.programId)!;
                Assert.Equal("预存程序", copy.name); // GetCopy 返回副本，不受外部引用修改影响
                copy.name = "预存程序 v2";
                FlightProgram updated = world.Library.Save(copy);
                Assert.Equal(2, updated.revision);
                Assert.Equal("预存程序 v2", world.Library.GetCopy(saved.programId)!.name);

                if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
                Scribe.saver.InitSaving(path, "flightLibrary");
                world.Library.ExposeData();
                Scribe.saver.FinalizeSaving();
                Scribe.mode = LoadSaveMode.Inactive;
                var loaded = new FlightProgramLibrary(world.Game);
                Scribe.loader.InitLoading(path);
                loaded.ExposeData();
                Scribe.ExitNode();
                Scribe.mode = LoadSaveMode.Inactive;
                FlightProgram? restored = loaded.GetCopy(saved.programId);
                Assert.NotNull(restored);
                Assert.Equal("预存程序 v2", restored!.name);
                Assert.Equal(2, restored.revision);
                Assert.Single(restored.actions);
                Assert.Equal(FlightProgramActionIds.Ignition, restored.actions[0].actionId);

                Assert.True(world.Library.Delete(saved.programId));
                Assert.Null(world.Library.GetCopy(saved.programId));
                Assert.False(world.Library.Delete(saved.programId));
            }
            finally
            {
                if (Scribe.mode != LoadSaveMode.Inactive) Scribe.ForceStop();
                if (File.Exists(path)) File.Delete(path);
            }
        }
    }
}
