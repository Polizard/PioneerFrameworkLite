using System;
using UnityEngine;
using Verse;

namespace NFexp.Ground;

/// <summary>工位的移动勤务塔。只读已提交的倒计时，0 为贴靠，1 为退出。</summary>
public static class ServiceTower
{
    public const int TravelTicks = 240;
    public const int ClearTicks = 30;

    // 短倒计时按比例缩短行程时间，保留点火前的净空时间。
    public static float Target(GroundOrderRecord? order)
    {
        if (order == null || order.IsTerminal) return 1f;
        if (order.phase != GroundOrderPhase.Countdown) return 0f;
        int total = Math.Max(1,order.countdownTicksTotal);
        int hold = Math.Min(ClearTicks,total / 9);
        int duration = Math.Min(TravelTicks,total - hold);
        return Math.Clamp((duration + hold - order.countdownTicksLeft) / (float)duration,0f,1f);
    }

    // 撤离进度由实际倒计时给出。取消或新开工时从当前位置平移回去。
    public static float Advance(float position, float target)
    {
        if (position < 0f || !float.IsFinite(position)) return target;
        return Math.Max(target,position - 1f / TravelTicks);
    }

    public static float Ease(float position) => position * position * (3f - 2f * position);

    public static float CoupledOffset(float width) => width * 0.303f + 0.34f;

    public static void DrawRail(Vector3 foot, Vector2 size, float travel)
    {
        // 轮组中心位于贴图横向 43% 处，左右各留半个底盘。
        float length = travel + size.x * 0.40f;
        foot.x -= CoupledOffset(size.x) + size.x * 0.07f + travel * 0.5f;
        foot.z -= 0.075f;
        foot.y = AltitudeLayer.Building.AltitudeFor();
        void Beam(float width, Color color)
        {
            var matrix = Matrix4x4.TRS(foot,Quaternion.identity,new Vector3(length,1f,width));
            Graphics.DrawMesh(MeshPool.plane10,matrix,SolidColorMaterials.SimpleSolidColorMaterial(color),0);
        }
        Beam(0.20f,new Color(0.105f,0.105f,0.11f));
        foot.y += 0.01f;
        Beam(0.085f,new Color(0.51f,0.49f,0.46f));
    }

    public static Vector3 Center(Vector3 foot, Vector2 size, float travel, float position)
    {
        // 三根接驳臂末端在画布宽度的 80.3%，车轮接地点接近底边。
        foot.x -= CoupledOffset(size.x) + travel * Ease(position);
        foot.z += size.y * 0.48f;
        // 低于 PFL 以 BuildingOnTop.AltitudeFor(1) 绘制的整箭，让臂端自然被箭体遮住。
        foot.y = AltitudeLayer.BuildingOnTop.AltitudeFor();
        return foot;
    }

    public static Graphic? Load(CompProperties_LaunchPad props)
    {
        var path = props.serviceTowerTexPath;
        if (string.IsNullOrEmpty(path) || ContentFinder<Texture2D>.Get(path,reportFailure:false) == null)
            return null;
        return GraphicDatabase.Get<Graphic_Single>(path,ShaderDatabase.Cutout,props.serviceTowerDrawSize,Color.white);
    }
}
