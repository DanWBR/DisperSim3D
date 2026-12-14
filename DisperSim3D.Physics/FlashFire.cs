using System;
using System.Collections.Generic;

namespace DisperSim3D.Physics
{
    /// <summary>
    /// Flash fire from an ignited concentration field.
    ///
    /// <para><b>Only the connected cloud burns.</b> A flood fill from the ignition cell over the envelope mask
    /// separates the pocket that catches fire from pockets that do not, and obstacles block the fill, so a
    /// cloud split by a wall does not burn through it.</para>
    ///
    /// <para><b>The envelope is drawn at a fraction of the LFL</b>, 0.5 by default, because the momentary
    /// flammable cloud extends past the time-averaged LFL contour. The rich core above the UFL is inside the
    /// envelope too: it burns as it entrains air.</para>
    ///
    /// <para><b>Propagation is a constant-speed burn-back.</b> The arrival time is the geodesic distance from
    /// the ignition point, around obstacles, divided by the flame speed; it gives the duration of the exposure,
    /// not the structure of the flame.</para>
    /// </summary>
    public static class FlashFire
    {
        /// <summary>Arrival time stored in cells the flame never reaches. Large and
        /// finite so an isosurface at time <c>t</c> still separates "burnt by t" from
        /// everything else, and so interpolation never produces NaN.</summary>
        public const double UnreachedArrivalS = 1.0e9;

        /// <summary>How far from the given position the engine will look for a
        /// flammable cell before giving up, in cells. Keeps a click that lands one cell
        /// outside the cloud from silently producing an empty result.</summary>
        private const int IgnitionSearchCells = 2;

        /// <summary>
        /// Burns the cloud in <paramref name="concentrationKgM3"/> (a field [x,y,z] in kg/m³) from the ignition
        /// point. The envelope is drawn at <paramref name="envelopeFraction"/> of the LFL (0 or less: 0.5), the
        /// flame travels at <paramref name="flameSpeedMS"/> (0 or less: 10 m/s), cell [0,0,0] is centred at the
        /// origin, and the occluder's solids hold no gas and stop the flame. A UFL of 0 disables the rich cut of
        /// the flammable core.
        /// </summary>
        public static FlashFireResult Compute(
            double[,,] concentrationKgM3, double lflKgM3, double uflKgM3, Vec3 ignitionPoint,
            double envelopeFraction, double flameSpeedMS,
            double originX, double originY, double originZ,
            double cellX, double cellY, double cellZ,
            IOccluder obstacles = null)
        {
            var result = new FlashFireResult();
            if (concentrationKgM3 == null || lflKgM3 <= 0)
                return Empty(concentrationKgM3, result);

            int nx = concentrationKgM3.GetLength(0);
            int ny = concentrationKgM3.GetLength(1);
            int nz = concentrationKgM3.GetLength(2);

            double fraction = envelopeFraction > 0 ? envelopeFraction : 0.5;
            double envelopeThreshold = fraction * lflKgM3;
            double flameSpeed = flameSpeedMS > 0 ? flameSpeedMS : 10.0;

            // ── Envelope mask ───────────────────────────────────────────────
            var inEnvelope = new bool[nx, ny, nz];
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    for (int k = 0; k < nz; k++)
                    {
                        if (concentrationKgM3[i, j, k] < envelopeThreshold) continue;
                        if (obstacles != null && obstacles.Contains(originX + i * cellX, originY + j * cellY, originZ + k * cellZ))
                            continue;
                        inEnvelope[i, j, k] = true;
                    }

            result.ConnectedComponents = CountComponents(inEnvelope, nx, ny, nz);

            // ── Ignition cell ───────────────────────────────────────────────
            // The ignition has to land on genuinely flammable gas (>= LFL), not merely
            // inside the half-LFL envelope: the envelope is a fluctuation allowance, not
            // a mixture that lights.
            var cell = FindIgnitionCell(concentrationKgM3, inEnvelope, lflKgM3, ignitionPoint,
                originX, originY, originZ, cellX, cellY, cellZ, nx, ny, nz);
            if (cell.I < 0) return Empty(concentrationKgM3, result);

            result.Ignited = true;
            result.IgnitionCell = cell;

            // ── Burn-back ───────────────────────────────────────────────────
            // Dijkstra, not a plain BFS: the distance has to follow the cloud around an
            // obstacle rather than cut through it, and the three cell sizes differ.
            var distance = new double[nx, ny, nz];
            var settled = new bool[nx, ny, nz];
            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    for (int k = 0; k < nz; k++)
                        distance[i, j, k] = double.PositiveInfinity;

            var queue = new MinHeap();
            distance[cell.I, cell.J, cell.K] = 0;
            queue.Enqueue(cell, 0);

            int[] di = { 1, -1, 0, 0, 0, 0 };
            int[] dj = { 0, 0, 1, -1, 0, 0 };
            int[] dk = { 0, 0, 0, 0, 1, -1 };
            var stepLength = new[] { cellX, cellX, cellY, cellY, cellZ, cellZ };

            (int I, int J, int K) current; double currentDistance;
            while (queue.TryDequeue(out current, out currentDistance))
            {
                if (settled[current.I, current.J, current.K]) continue;
                settled[current.I, current.J, current.K] = true;
                if (currentDistance > result.MaxReachM) result.MaxReachM = currentDistance;

                for (int n = 0; n < 6; n++)
                {
                    int ni = current.I + di[n], nj = current.J + dj[n], nk = current.K + dk[n];
                    if (ni < 0 || ni >= nx || nj < 0 || nj >= ny || nk < 0 || nk >= nz) continue;
                    if (!inEnvelope[ni, nj, nk] || settled[ni, nj, nk]) continue;

                    double candidate = currentDistance + stepLength[n];
                    if (candidate >= distance[ni, nj, nk]) continue;
                    distance[ni, nj, nk] = candidate;
                    queue.Enqueue((ni, nj, nk), candidate);
                }
            }

            // ── Fields and statistics ───────────────────────────────────────
            double cellVolume = cellX * cellY * cellZ;
            var arrival = new double[nx, ny, nz];
            var mask = new double[nx, ny, nz];

            for (int i = 0; i < nx; i++)
                for (int j = 0; j < ny; j++)
                    for (int k = 0; k < nz; k++)
                    {
                        if (!settled[i, j, k])
                        {
                            arrival[i, j, k] = UnreachedArrivalS;
                            continue;
                        }

                        double t = distance[i, j, k] / flameSpeed;
                        arrival[i, j, k] = t;
                        mask[i, j, k] = 1.0;
                        if (t > result.DurationS) result.DurationS = t;

                        double c = concentrationKgM3[i, j, k];
                        result.BurnedCells++;
                        result.EnvelopeVolumeM3 += cellVolume;
                        result.BurnedMassKg += c * cellVolume;
                        if (c >= lflKgM3 && (uflKgM3 <= 0 || c <= uflKgM3))
                            result.FlammableVolumeM3 += cellVolume;
                    }

            result.ArrivalTimeS = arrival;
            result.EnvelopeMask = mask;
            return result;
        }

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

        private static (int I, int J, int K) FindIgnitionCell(
            double[,,] concentration, bool[,,] inEnvelope, double lfl, Vec3 position,
            double originX, double originY, double originZ,
            double cellX, double cellY, double cellZ, int nx, int ny, int nz)
        {
            int ci = (int)Math.Round((position.X - originX) / cellX);
            int cj = (int)Math.Round((position.Y - originY) / cellY);
            int ck = (int)Math.Round((position.Z - originZ) / cellZ);

            var best = (I: -1, J: -1, K: -1);
            double bestDistance = double.MaxValue;

            for (int i = ci - IgnitionSearchCells; i <= ci + IgnitionSearchCells; i++)
                for (int j = cj - IgnitionSearchCells; j <= cj + IgnitionSearchCells; j++)
                    for (int k = ck - IgnitionSearchCells; k <= ck + IgnitionSearchCells; k++)
                    {
                        if (i < 0 || i >= nx || j < 0 || j >= ny || k < 0 || k >= nz) continue;
                        if (!inEnvelope[i, j, k] || concentration[i, j, k] < lfl) continue;

                        double dx = (originX + i * cellX) - position.X;
                        double dy = (originY + j * cellY) - position.Y;
                        double dz = (originZ + k * cellZ) - position.Z;
                        double d2 = dx * dx + dy * dy + dz * dz;
                        if (d2 < bestDistance) { bestDistance = d2; best = (i, j, k); }
                    }

            return best;
        }

        private static int CountComponents(bool[,,] mask, int nx, int ny, int nz)
        {
            var seen = new bool[nx, ny, nz];
            var stack = new Stack<(int I, int J, int K)>();
            int components = 0;

            for (int i0 = 0; i0 < nx; i0++)
                for (int j0 = 0; j0 < ny; j0++)
                    for (int k0 = 0; k0 < nz; k0++)
                    {
                        if (!mask[i0, j0, k0] || seen[i0, j0, k0]) continue;
                        components++;
                        seen[i0, j0, k0] = true;
                        stack.Push((i0, j0, k0));

                        while (stack.Count > 0)
                        {
                            var (i, j, k) = stack.Pop();
                            PushNeighbour(mask, seen, stack, i + 1, j, k, nx, ny, nz);
                            PushNeighbour(mask, seen, stack, i - 1, j, k, nx, ny, nz);
                            PushNeighbour(mask, seen, stack, i, j + 1, k, nx, ny, nz);
                            PushNeighbour(mask, seen, stack, i, j - 1, k, nx, ny, nz);
                            PushNeighbour(mask, seen, stack, i, j, k + 1, nx, ny, nz);
                            PushNeighbour(mask, seen, stack, i, j, k - 1, nx, ny, nz);
                        }
                    }

            return components;
        }

        private static void PushNeighbour(bool[,,] mask, bool[,,] seen,
            Stack<(int I, int J, int K)> stack, int i, int j, int k, int nx, int ny, int nz)
        {
            if (i < 0 || i >= nx || j < 0 || j >= ny || k < 0 || k >= nz) return;
            if (!mask[i, j, k] || seen[i, j, k]) return;
            seen[i, j, k] = true;
            stack.Push((i, j, k));
        }

        /// <summary>A binary min-heap of cells by distance, for the burn-back.</summary>
        private sealed class MinHeap
        {
            private readonly List<KeyValuePair<double, (int I, int J, int K)>> _a = new List<KeyValuePair<double, (int I, int J, int K)>>();
            public void Enqueue((int I, int J, int K) item, double priority)
            {
                _a.Add(new KeyValuePair<double, (int I, int J, int K)>(priority, item));
                int c = _a.Count - 1;
                while (c > 0)
                {
                    int p = (c - 1) / 2;
                    if (_a[p].Key <= _a[c].Key) break;
                    var t = _a[p]; _a[p] = _a[c]; _a[c] = t; c = p;
                }
            }
            public bool TryDequeue(out (int I, int J, int K) item, out double priority)
            {
                if (_a.Count == 0) { item = (-1, -1, -1); priority = 0; return false; }
                item = _a[0].Value; priority = _a[0].Key;
                int last = _a.Count - 1;
                _a[0] = _a[last]; _a.RemoveAt(last);
                int n = _a.Count, c = 0;
                while (true)
                {
                    int l = 2 * c + 1, r = l + 1, m = c;
                    if (l < n && _a[l].Key < _a[m].Key) m = l;
                    if (r < n && _a[r].Key < _a[m].Key) m = r;
                    if (m == c) break;
                    var t = _a[m]; _a[m] = _a[c]; _a[c] = t; c = m;
                }
                return true;
            }
        }
    }

    /// <summary>The result of a flash fire.</summary>
    public sealed class FlashFireResult
    {
        /// <summary>Time (s) at which the flame reaches each cell; <see cref="FlashFire.UnreachedArrivalS"/> where it never does.</summary>
        public double[,,] ArrivalTimeS;
        /// <summary>1 inside the burnt envelope, 0 outside; the isosurface at 0.5 is the hazard envelope.</summary>
        public double[,,] EnvelopeMask;
        /// <summary>Volume of the burnt envelope, m³.</summary>
        public double EnvelopeVolumeM3;
        /// <summary>Volume inside the envelope that is between LFL and UFL, m³ (the flammable core).</summary>
        public double FlammableVolumeM3;
        /// <summary>Fuel mass inside the burnt envelope, kg.</summary>
        public double BurnedMassKg;
        /// <summary>Time for the flame to cross the whole envelope, s: the exposure a thermal dose needs.</summary>
        public double DurationS;
        /// <summary>Farthest the flame travels from the ignition point, m.</summary>
        public double MaxReachM;
        /// <summary>Number of disconnected pockets in the envelope mask, ignited or not.</summary>
        public int ConnectedComponents;
        /// <summary>Cells that burned.</summary>
        public int BurnedCells;
        /// <summary>False when the ignition point is not in, or next to, a flammable cell.</summary>
        public bool Ignited;
        /// <summary>Cell the ignition resolved to, or (-1,-1,-1).</summary>
        public (int I, int J, int K) IgnitionCell = (-1, -1, -1);
    }
}
