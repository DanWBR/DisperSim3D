using System;

namespace DisperSim3D.Physics
{
    /// <summary>The expanded source of a jet: the diameter and velocity it has once its pressure has fallen to the ambient.</summary>
    public static class ExpandedJet
    {
        private const double R = 8.314;

        /// <summary>
        /// The real expanded source of a choked jet, which carries the jet's own momentum flux (Birch, Hughes and
        /// Swaffield 1987). The throat sits at the sonic state of the stagnation conditions, Tc = 2 T0 / (γ + 1)
        /// and pc = p0 (2 / (γ + 1))^(γ / (γ - 1)), and the jet carries J = ṁ uc + (pc - pa) Ac through it, so the
        /// expanded velocity is ue = J / ṁ = uc + (pc - pa) / (ρc uc). The expanded diameter holds ṁ at ue and at
        /// the density of the ambient pressure and the stagnation temperature. Returns zeros when the mass rate or
        /// the state is missing.
        /// </summary>
        public static void MomentumSource(double stagnationPressurePa, double stagnationTemperatureK, double gamma,
            double molarMassKgPerMol, double ambientPressurePa, double massFlowKgS,
            out double diameterM, out double velocityMS, out double temperatureK)
        {
            gamma = gamma > 1 ? gamma : 1.31;
            double m = molarMassKgPerMol > 0 ? molarMassKgPerMol : 0.016;
            double t0 = stagnationTemperatureK > 0 ? stagnationTemperatureK : 288.15;
            double pa = ambientPressurePa > 0 ? ambientPressurePa : 101325.0;
            temperatureK = t0;
            if (massFlowKgS <= 0 || stagnationPressurePa <= 0) { diameterM = 0; velocityMS = 0; return; }
            double tc = 2 * t0 / (gamma + 1);
            double pc = stagnationPressurePa * Math.Pow(2 / (gamma + 1), gamma / (gamma - 1));
            double uc = Math.Sqrt(gamma * R * tc / m);
            double rhoC = pc * m / (R * tc);
            double ue = uc + Math.Max(0, pc - pa) / (rhoC * uc);
            double rhoE = pa * m / (R * t0);
            diameterM = Math.Sqrt(4 * massFlowKgS / (Math.PI * rhoE * ue));
            velocityMS = ue;
        }
    }
}
