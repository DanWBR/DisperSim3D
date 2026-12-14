using System;
using System.Collections.Generic;
using DisperSim3D.Geometry;
using DisperSim3D.Models;
using DisperSim3D.Physics;

namespace DisperSim3D.Core
{
    /// <summary>
    /// The unified integral dispersion model of a project scenario. The model itself lives in the shared
    /// library (<see cref="UnifiedDispersionModel"/>, which DWSIM also uses); this class maps the scenario,
    /// its meteo and its first source onto the model's inputs, and gives the model the two-phase flash of
    /// the bundled DWSIM core.
    /// </summary>
    public class UnifiedDispersionEngine : IConcentrationField
    {
        private readonly UnifiedDispersionModel _m = new UnifiedDispersionModel();

        // ---- UDM model coefficients (see UnifiedDispersionModel) ----
        public double Alpha1 { get => _m.Alpha1; set => _m.Alpha1 = value; }
        public double Alpha2 { get => _m.Alpha2; set => _m.Alpha2 = value; }
        public double EpasCoefficient { get => _m.EpasCoefficient; set => _m.EpasCoefficient = value; }
        public double KappaTop { get => _m.KappaTop; set => _m.KappaTop = value; }
        public double CE { get => _m.CE; set => _m.CE = value; }
        public double PoolAirFactor { get => _m.PoolAirFactor; set => _m.PoolAirFactor = value; }
        public double SuppressionK { get => _m.SuppressionK; set => _m.SuppressionK = value; }
        public double NearFieldDragCd { get => _m.NearFieldDragCd; set => _m.NearFieldDragCd = value; }
        public double RuPas { get => _m.RuPas; set => _m.RuPas = value; }
        public double RrhoPas { get => _m.RrhoPas; set => _m.RrhoPas = value; }
        public double REPas { get => _m.REPas; set => _m.REPas = value; }
        public double RiPas { get => _m.RiPas; set => _m.RiPas = value; }
        public double RtrPas { get => _m.RtrPas; set => _m.RtrPas = value; }
        public double AveragingTimeS { get => _m.AveragingTimeS; set => _m.AveragingTimeS = value; }
        public bool PassiveAtActualDistance { get => _m.PassiveAtActualDistance; set => _m.PassiveAtActualDistance = value; }
        public bool UseHoskerSigmas { get => _m.UseHoskerSigmas; set => _m.UseHoskerSigmas = value; }
        public double StableBeta { get => _m.StableBeta; set => _m.StableBeta = value; }
        public double ConvectiveFactor { get => _m.ConvectiveFactor; set => _m.ConvectiveFactor = value; }
        public double PoolVaporisationFluxKgM2S { get => _m.PoolVaporisationFluxKgM2S; set => _m.PoolVaporisationFluxKgM2S = value; }
        public double ConvectiveSigmaZ { get => _m.ConvectiveSigmaZ; set => _m.ConvectiveSigmaZ = value; }
        public double MaxDownwindFactor { get => _m.MaxDownwindFactor; set => _m.MaxDownwindFactor = value; }

        public IReadOnlyList<(double x, double z, double Ry, double Rz, double cc, double rho, bool grounded)> Centreline => _m.Centreline;
        public string ThermoNote => _m.ThermoNote;

        // ================================================================ initialisation
        public void Initialize(DispersionScenario scenario)
        {
            _m.ApplyEnvironmentOverrides();
            var meteo = CalmWind.AtLeast(scenario.Meteo, CalmWind.UnifiedMinimumMPerS);
            var atm = new Atmosphere
            {
                TemperatureK = meteo.AmbientTemperature,
                PressurePa = meteo.AmbientPressure,
                RelativeHumidity = meteo.RelativeHumidity,
                RoughnessLengthM = meteo.RoughnessLengthM,
                StabilityClass = (StabilityClass)(int)meteo.StabilityClass,
                StabilityIndex = meteo.StabilityIndex,
                WindSpeedMPerS = meteo.WindSpeed,
                WindMeasurementHeightM = meteo.WindMeasurementHeightM,
                AveragingTimeS = meteo.AveragingTimeS,
                WindDirectionDeg = meteo.WindDirectionDeg
            };
            IntegralRelease rel = null;
            if (scenario.Sources != null && scenario.Sources.Count > 0)
            {
                var src = scenario.Sources[0];
                var dir = src.ReleaseDirection;
                rel = new IntegralRelease
                {
                    X = src.EffectivePosition.X, Y = src.EffectivePosition.Y, Z = src.EffectivePosition.Z,
                    RateKgPerS = src.EffectiveReleaseRateKgPerS,
                    MolarMassKgPerMol = src.Gas != null && src.Gas.MolarMass > 0 ? src.Gas.MolarMass : 0.029,
                    SpecificHeatJPerKgK = src.Gas != null ? src.Gas.EffectiveSpecificHeatJPerKgK : 1000.0,
                    ExitTemperatureK = src.ExitTemperatureK,
                    DiameterM = src.EffectiveDiameterM,
                    ExitVelocityMPerS = src.ExitVelocityMPerS > 0 ? src.ExitVelocityMPerS : src.ComputedExitVelocity,
                    DirectionX = dir.X, DirectionY = dir.Y, DirectionZ = dir.Z,
                    IsCryogenic = src.Gas != null && src.Gas.IsCryogenic,
                    CarryAerosol = src.CarryAerosol && src.HighPressureLeak != null,
                    AerosolCompound = !string.IsNullOrWhiteSpace(src.AerosolCompound) ? src.AerosolCompound : (src.Gas != null ? src.Gas.Name : null)
                };
                if (src.HighPressureLeak != null)
                {
                    rel.VesselTemperatureK = src.HighPressureLeak.VesselTemperatureK;
                    rel.VesselPressurePa = src.HighPressureLeak.VesselPressurePa;
                }
            }
            _m.Initialize(atm, rel, scenario.DomainSizeM, DwsimCloudThermoProvider.Instance);
        }

        /// <summary>Gas concentration, kg/m³.</summary>
        public double EvaluateConcentration(double x, double y, double z) => _m.EvaluateConcentration(x, y, z);

        /// <summary>Gas mass fraction of the local mixture.</summary>
        public double EvaluateMassFraction(double x, double y, double z) => _m.EvaluateMassFraction(x, y, z);

        /// <summary>Gas volume (mole) fraction of the local mixture.</summary>
        public double EvaluateVolumeFraction(double x, double y, double z) => _m.EvaluateVolumeFraction(x, y, z);

        /// <summary>
        /// The cloud centreline in world coordinates, as a single path. Mirrors
        /// <see cref="GaussianPlumeEngine.GetTrajectoryPaths"/> so a viewport can draw this
        /// model's trajectory with the same code it uses for the Gaussian jet.
        /// </summary>
        public List<List<Point3D>> GetTrajectoryPaths()
        {
            var paths = new List<List<Point3D>>();
            var c = _m.CentrelinePoints();
            if (c.Count < 2) return paths;
            var pts = new List<Point3D>(c.Count);
            foreach (var p in c) pts.Add(new Point3D(p[0], p[1], p[2]));
            paths.Add(pts);
            return paths;
        }
    }

    /// <summary>The two-phase cloud flash of the bundled DWSIM core, for the shared integral model.</summary>
    public sealed class DwsimCloudThermoProvider : ICloudThermoProvider
    {
        public static readonly DwsimCloudThermoProvider Instance = new DwsimCloudThermoProvider();
        public string PackageName => DwsimThermo.PropertyPackageName;
        public ICloudThermo TryCreate(string compound, double pressurePa, double airTempK, double relativeHumidity, out string error)
            => AerosolCloudThermo.TryCreate(compound, pressurePa, airTempK, relativeHumidity, out error);
    }
}
