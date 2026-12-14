using System;
using System.Collections.Generic;
using DisperSim3D.Geometry;
using DisperSim3D.Models;
using DisperSim3D.Physics;

namespace DisperSim3D.Core
{
    /// <summary>
    /// Flash fire from an ignited dispersion result.
    ///
    /// Three decisions carry the result:
    ///
    /// <para><b>Only the connected cloud burns.</b> A flood fill from the ignition cell
    /// over the envelope mask separates the pocket that catches fire from pockets that
    /// do not — the difference between summing every flammable cell in the domain and
    /// summing what the ignition actually reaches. Obstacles block the fill, so a cloud
    /// split by a wall does not burn through it.</para>
    ///
    /// <para><b>The envelope is drawn at a fraction of the LFL</b>, 0.5 by default. The
    /// concentration field is time-averaged; the momentary flammable cloud extends past
    /// the averaged LFL contour. The rich core above the UFL is inside the envelope too
    /// — it burns as it entrains air.</para>
    ///
    /// <para><b>Propagation is a constant-speed burn-back.</b> Arrival time is the
    /// geodesic distance from the ignition point, around obstacles, divided by the flame
    /// speed. The point is the duration of the exposure, not the structure of the flame:
    /// nothing here resolves combustion.</para>
    /// </summary>
    public static class FlashFireEngine
    {
        /// <summary>Arrival time stored in cells the flame never reaches. Large and
        /// finite so an isosurface at time <c>t</c> still separates "burnt by t" from
        /// everything else, and so interpolation never produces NaN.</summary>
        public const double UnreachedArrivalS = FlashFire.UnreachedArrivalS;

        public sealed class FlashFireResult
        {
            /// <summary>Time (s) at which the flame reaches each cell;
            /// <see cref="UnreachedArrivalS"/> where it never does.</summary>
            public double[,,] ArrivalTimeS;

            /// <summary>1 inside the burnt envelope, 0 outside. Take the isosurface at
            /// 0.5 to get the hazard envelope.</summary>
            public double[,,] EnvelopeMask;

            /// <summary>Volume of the burnt envelope (m³).</summary>
            public double EnvelopeVolumeM3;

            /// <summary>Volume inside the envelope that is genuinely between LFL and
            /// UFL (m³) — the flammable core, always smaller than the envelope.</summary>
            public double FlammableVolumeM3;

            /// <summary>Fuel mass inside the burnt envelope (kg).</summary>
            public double BurnedMassKg;

            /// <summary>Time for the flame to cross the whole envelope (s) — the
            /// exposure duration a thermal dose calculation needs.</summary>
            public double DurationS;

            /// <summary>Farthest the flame travels from the ignition point (m).</summary>
            public double MaxReachM;

            /// <summary>Number of disconnected pockets in the envelope mask, ignited or
            /// not. More than one means the ignition point chose which cloud burns.</summary>
            public int ConnectedComponents;

            /// <summary>Cells that burned.</summary>
            public int BurnedCells;

            /// <summary>False when the ignition point is not in, or next to, a
            /// flammable cell — nothing burns and every field is empty.</summary>
            public bool Ignited;

            /// <summary>Cell the ignition resolved to, or (-1,-1,-1).</summary>
            public (int I, int J, int K) IgnitionCell = (-1, -1, -1);
        }

        /// <summary>
        /// Burns the cloud in <paramref name="concentrationKgM3"/> from
        /// <paramref name="ignition"/>.
        /// </summary>
        /// <param name="concentrationKgM3">Concentration field [x,y,z] in kg/m³.</param>
        /// <param name="lflKgM3">Lower flammability limit (kg/m³).</param>
        /// <param name="uflKgM3">Upper flammability limit (kg/m³); 0 disables the rich cut
        /// when reporting the flammable core.</param>
        /// <param name="ignition">Ignition point, time and burn parameters.</param>
        /// <param name="originX">World X of cell [0,0,0]'s centre.</param>
        /// <param name="originY">World Y of cell [0,0,0]'s centre.</param>
        /// <param name="originZ">World Z of cell [0,0,0]'s centre.</param>
        /// <param name="cellX">Cell size in X (m).</param>
        /// <param name="cellY">Cell size in Y (m).</param>
        /// <param name="cellZ">Cell size in Z (m).</param>
        /// <param name="obstacles">Solid boxes the flame cannot cross; may be null.</param>
        public static FlashFireResult Compute(
            double[,,] concentrationKgM3, double lflKgM3, double uflKgM3, IgnitionEvent ignition,
            double originX, double originY, double originZ,
            double cellX, double cellY, double cellZ,
            IList<BoundingBox> obstacles = null)
        {
            var result = new FlashFireResult();
            if (concentrationKgM3 == null || ignition == null || lflKgM3 <= 0)
                return Empty(concentrationKgM3, result);

            var occluder = obstacles != null ? RayBoxIntersector.Occluder.From(obstacles) : null;
            var r = FlashFire.Compute(concentrationKgM3, lflKgM3, uflKgM3,
                new Vec3(ignition.Position.X, ignition.Position.Y, ignition.Position.Z),
                ignition.EnvelopeFraction, ignition.FlameSpeedMS,
                originX, originY, originZ, cellX, cellY, cellZ, occluder?.Shared);
            result.ArrivalTimeS = r.ArrivalTimeS;
            result.EnvelopeMask = r.EnvelopeMask;
            result.EnvelopeVolumeM3 = r.EnvelopeVolumeM3;
            result.FlammableVolumeM3 = r.FlammableVolumeM3;
            result.BurnedMassKg = r.BurnedMassKg;
            result.DurationS = r.DurationS;
            result.MaxReachM = r.MaxReachM;
            result.ConnectedComponents = r.ConnectedComponents;
            result.BurnedCells = r.BurnedCells;
            result.Ignited = r.Ignited;
            result.IgnitionCell = r.IgnitionCell;
            return result;
        }

        /// <summary>
        /// Convenience overload for the renderers: derives the grid mapping from the
        /// domain half-width the way the isosurface builders do — cubic cells of
        /// <c>2·half/nx</c> with the origin at <c>(-half, -half, 0)</c> — and pulls the
        /// obstacles out of the scene.
        /// </summary>
        public static double[,,] BuildViewField(Scene3D scene, View view,
            double[,,] concentrationKgM3, GasProperties gas, double halfM,
            double centerX = 0, double centerY = 0)
        {
            if (scene == null || view == null || concentrationKgM3 == null) return null;

            var ignition = FindIgnitionFor(scene, view.SimulationId);
            if (ignition == null) return null;

            double lfl = gas != null && gas.LFL > 0 ? gas.LFL : 0.033;
            double ufl = gas != null && gas.UFL > 0 ? gas.UFL : 0;
            double cell = 2.0 * halfM / concentrationKgM3.GetLength(0);

            var result = Compute(concentrationKgM3, lfl, ufl, ignition,
                centerX - halfM, centerY - halfM, 0, cell, cell, cell, CollectObstacles(scene));

            return view.FieldProperty == ViewFieldProperty.FlashFireArrivalS
                ? result.ArrivalTimeS
                : result.EnvelopeMask;
        }

        /// <summary>The ignition attached to a simulation, or null.</summary>
        public static IgnitionEvent FindIgnitionFor(Scene3D scene, string simulationId)
        {
            if (scene?.Ignitions == null || string.IsNullOrEmpty(simulationId)) return null;
            foreach (var ignition in scene.Ignitions)
                if (ignition != null && ignition.SimulationId == simulationId) return ignition;
            return null;
        }

        /// <summary>Obstacle boxes from the scene. Kept as a forwarder so callers
        /// that already reach for the engine keep working.</summary>
        public static List<BoundingBox> CollectObstacles(Scene3D scene)
            => SceneObstacles.Collect(scene);

        // ── Helpers ─────────────────────────────────────────────────────────

        private static FlashFireResult Empty(double[,,] template, FlashFireResult result)
        {
            int nx = template?.GetLength(0) ?? 1;
            int ny = template?.GetLength(1) ?? 1;
            int nz = template?.GetLength(2) ?? 1;
            var arrival = new double[nx, ny, nz];
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    for (int k = 0; k < nz; k++)
                        arrival[i, j, k] = UnreachedArrivalS;
            result.ArrivalTimeS = arrival;
            result.EnvelopeMask = new double[nx, ny, nz];
            return result;
        }
    }
}
