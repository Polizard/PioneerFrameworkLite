using System;

namespace PioneerFramework
{
    /// <summary>
    /// 体素 part 的物理量（§8.3）：**增量**维护质量 / 质心 / 惯量。
    ///
    /// 累加量（绕局部原点）：
    ///   m   = Σ mᵢ
    ///   S   = Σ mᵢ·rᵢ                     → 质心 c = S/m
    ///   I_O = Σ mᵢ(|rᵢ|²E − rᵢrᵢᵀ)         → 绕质心 I_c = I_O − m(|c|²E − ccᵀ)
    ///
    /// 加/删一格 = O(1)；不重算整船。每格质量 = Density × 1 m³。
    /// 边界：只做质量属性；不含碰撞、不含存档。
    /// </summary>
    public sealed class VoxelPart
    {
        public VoxelGrid Grid;
        public float Density = 1f;      // 每立方米质量
        public int WeldGroup;

        /// <summary>
        /// 网格原点在**船体系**的位置（2026-11-28 接线）：碰撞位姿 = 组位置 + R_group·LocalOffset。
        /// 由 `VoxelShipSource.Build` 给出；手搓/加载路径默认 zero。
        /// </summary>
        public DVector3 LocalOffset;

        private double _mass;
        private double _sx, _sy, _sz;
        private double _ixx, _iyy, _izz, _ixy, _ixz, _iyz;   // 绕原点

        public double Mass => _mass;

        public DVector3 CenterOfMass => _mass > 0
            ? new DVector3(_sx / _mass, _sy / _mass, _sz / _mass)
            : DVector3.zero;

        /// <summary>绕质心的惯量张量（行主序 9 元，对称）。</summary>
        public double[] InertiaAboutCom()
        {
            double m = _mass;
            var c = CenterOfMass;
            double xx = c.x * c.x, yy = c.y * c.y, zz = c.z * c.z;
            return new[]
            {
                _ixx - m * (yy + zz),  _ixy + m * c.x * c.y,      _ixz + m * c.x * c.z,
                _ixy + m * c.x * c.y,  _iyy - m * (xx + zz),      _iyz + m * c.y * c.z,
                _ixz + m * c.x * c.z,  _iyz + m * c.y * c.z,      _izz - m * (xx + yy),
            };
        }

        /// <summary>从整张网格全量建立（只在烘焙/挂载时用）。</summary>
        public static VoxelPart FromGrid(VoxelGrid grid, float density = 1f, int weldGroup = 0)
        {
            if (grid == null) return null;
            var part = new VoxelPart { Grid = grid, Density = density, WeldGroup = weldGroup };
            part.RebuildMassProperties();
            return part;
        }

        /// <summary>清空累加量并按网格重算（仅用于装载/重建）。</summary>
        public void RebuildMassProperties()
        {
            _mass = 0; _sx = _sy = _sz = 0;
            _ixx = _iyy = _izz = _ixy = _ixz = _iyz = 0;
            if (Grid == null) return;
            for (int z = 0; z < Grid.Nz; z++)
                for (int y = 0; y < Grid.Ny; y++)
                    for (int x = 0; x < Grid.Nx; x++)
                        if (Grid.IsSolid(x, y, z)) AddContribution(x + 0.5, y + 0.5, z + 0.5, Density);
        }

        /// <summary>加一格（同时写网格与物理量）。</summary>
        public void AddCell(int x, int y, int z, byte tag = VoxelGrid.TagFloor)
        {
            if (Grid == null || !Grid.InRange(x, y, z)) return;
            if (Grid.IsSolid(x, y, z)) return;
            Grid.SetCell(x, y, z, true, tag);
            AddContribution(x + 0.5, y + 0.5, z + 0.5, Density);
        }

        /// <summary>删一格（同时写网格与物理量）。</summary>
        public void RemoveCell(int x, int y, int z)
        {
            if (Grid == null || !Grid.InRange(x, y, z)) return;
            if (!Grid.IsSolid(x, y, z)) return;
            Grid.SetCell(x, y, z, false);
            AddContribution(x + 0.5, y + 0.5, z + 0.5, -Density);
        }

        /// <summary>± 一格的贡献（<paramref name="signedMass"/> 为负即扣除）。</summary>
        private void AddContribution(double x, double y, double z, double signedMass)
        {
            double m = signedMass;
            _mass += m;
            _sx += m * x; _sy += m * y; _sz += m * z;

            // 点质量项 + 单元自身的转动惯量（1 m 立方：每轴 1/12，两轴之和 1/6）
            const double cellSelf = 1.0 / 6.0;
            double xx = x * x, yy = y * y, zz = z * z;
            _ixx += m * (yy + zz + cellSelf);
            _iyy += m * (xx + zz + cellSelf);
            _izz += m * (xx + yy + cellSelf);
            _ixy -= m * x * y;
            _ixz -= m * x * z;
            _iyz -= m * y * z;
        }

        /// <summary>
        /// 转成引擎的 `InertiaTensor.PartContribution`（接 `Compose` 用）。
        /// <paramref name="offset"/> 是本品体局部原点在群体系的位置。
        /// </summary>
        public InertiaTensor.PartContribution ToContribution(DVector3 offset)
        {
            var c = CenterOfMass;
            var i = InertiaAboutCom();
            return new InertiaTensor.PartContribution
            {
                mass = _mass,
                px = c.x + offset.x,
                py = c.y + offset.y,
                pz = c.z + offset.z,
                cxx = i[0], cyy = i[4], czz = i[8],
                cxy = i[1], cxz = i[2], cyz = i[5],
                rotation = DQuaternion.identity,
            };
        }

        /// <summary>主惯量（升序 p1≤p2≤p3）与主轴（列向量，行主序 3×3，与 p1..p3 对应）。</summary>
        public void Principal(out double p1, out double p2, out double p3, out double[] axes)
        {
            var a = InertiaAboutCom();
            SymmetricEigen3(a, out double[] vals, out double[] vec);

            var order = new[] { 0, 1, 2 };
            Array.Sort(order, (i, j) => vals[i].CompareTo(vals[j]));

            p1 = vals[order[0]];
            p2 = vals[order[1]];
            p3 = vals[order[2]];

            axes = new double[9];
            for (int c = 0; c < 3; c++)
                for (int r = 0; r < 3; r++)
                    axes[r * 3 + c] = vec[r * 3 + order[c]];
        }

        /// <summary>序列化为字节（网格体 + 密度 + 焊接组）；装载后可从字节复原。</summary>
        public byte[] ToBytes()
        {
            if (Grid == null) return null;
            var grid = Grid.Write();
            var data = new byte[grid.Length + 8];
            BitConverter.GetBytes(Density).CopyTo(data, 0);
            BitConverter.GetBytes(WeldGroup).CopyTo(data, 4);
            Buffer.BlockCopy(grid, 0, data, 8, grid.Length);
            return data;
        }

        /// <summary>从字节复原（含质量属性重算）；失败返回 null。</summary>
        public static VoxelPart FromBytes(byte[] data, out bool hashOk)
        {
            hashOk = false;
            if (data == null || data.Length <= 8) return null;
            float density = BitConverter.ToSingle(data, 0);
            int weld = BitConverter.ToInt32(data, 4);
            var gridBytes = new byte[data.Length - 8];
            Buffer.BlockCopy(data, 8, gridBytes, 0, gridBytes.Length);
            var g = VoxelGrid.Read(gridBytes, out hashOk);
            if (g == null) return null;
            var part = FromGrid(g, density, weld);
            return part;
        }

        /// <summary>3×3 对称阵的 Jacobi 特征分解（值升序由调用方排）。</summary>
        private static void SymmetricEigen3(double[] a, out double[] values, out double[] vecs)
        {
            var m = (double[])a.Clone();
            var v = new double[9] { 1, 0, 0, 0, 1, 0, 0, 0, 1 };

            for (int sweep = 0; sweep < 32; sweep++)
            {
                double off = Math.Abs(m[1]) + Math.Abs(m[2]) + Math.Abs(m[5]);
                if (off < 1e-12) break;

                for (int p = 0; p < 2; p++)
                    for (int q = p + 1; q < 3; q++)
                    {
                        double apq = m[p * 3 + q];
                        if (Math.Abs(apq) < 1e-15) continue;
                        double app = m[p * 3 + p], aqq = m[q * 3 + q];
                        double theta = (aqq - app) / (2 * apq);
                        double t = Math.Sign(theta) / (Math.Abs(theta) + Math.Sqrt(theta * theta + 1));
                        if (theta == 0) t = 1;
                        double c = 1 / Math.Sqrt(t * t + 1), s = t * c;

                        // 旋转
                        for (int k = 0; k < 3; k++)
                        {
                            double mkp = m[k * 3 + p], mkq = m[k * 3 + q];
                            m[k * 3 + p] = c * mkp - s * mkq;
                            m[k * 3 + q] = s * mkp + c * mkq;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double mpk = m[p * 3 + k], mqk = m[q * 3 + k];
                            m[p * 3 + k] = c * mpk - s * mqk;
                            m[q * 3 + k] = s * mpk + c * mqk;
                        }
                        for (int k = 0; k < 3; k++)
                        {
                            double vkp = v[k * 3 + p], vkq = v[k * 3 + q];
                            v[k * 3 + p] = c * vkp - s * vkq;
                            v[k * 3 + q] = s * vkp + c * vkq;
                        }
                    }
            }

            values = new[] { m[0], m[4], m[8] };
            vecs = v;
        }
    }
}
