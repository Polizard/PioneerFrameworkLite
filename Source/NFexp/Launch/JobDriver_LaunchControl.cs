using System.Collections.Generic;
using NFexp.Ground;
using System.Linq;
using RimWorld;
using Verse;
using Verse.AI;

namespace NFexp.Launch
{
    /// <summary>值守发射：操作员走到控制台互动格/简易台操作位并留在原地，直到倒计时结束/取消/发射（由 LaunchCoordinator 结束）。</summary>
    public class JobDriver_LaunchControl : JobDriver
    {
        public override bool TryMakePreToilReservations(bool errorOnFailed) => true;

        protected override IEnumerable<Toil> MakeNewToils()
        {
            this.AddEndCondition(() =>
                AerospaceGroundService.Instance?.Orders.Any(order => order != null
                    && order.phase == GroundOrderPhase.Countdown && order.operatorPawnId == pawn.thingIDNumber
                    && order.mapId == pawn.Map?.uniqueID) == true ? JobCondition.Ongoing : JobCondition.Incompletable);
            yield return Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.OnCell);
            yield return Toils_General.Wait(60000);
        }
    }
}
