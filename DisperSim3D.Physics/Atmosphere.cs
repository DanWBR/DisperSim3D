namespace DisperSim3D.Physics
{
    /// <summary>The Pasquill-Gifford stability classes, A (very unstable) to F (moderately stable).</summary>
    public enum StabilityClass { A, B, C, D, E, F }

    /// <summary>The ambient state and the wind that a model runs in.</summary>
    public sealed class Atmosphere
    {
        /// <summary>Air temperature, K (0 or less: 293.15 K).</summary>
        public double TemperatureK { get; set; } = 293.15;
        /// <summary>Air pressure, Pa (0 or less: 101325 Pa).</summary>
        public double PressurePa { get; set; } = 101325.0;
        /// <summary>Relative humidity as a fraction (0 or less: 0.5).</summary>
        public double RelativeHumidity { get; set; } = 0.5;
        /// <summary>Surface roughness length, m (0 or less: 0.03 m).</summary>
        public double RoughnessLengthM { get; set; } = 0.03;
        public StabilityClass StabilityClass { get; set; } = StabilityClass.D;
        /// <summary>A fractional class index, 1 = A to 6 = F, for intermediate classes ("D-E" = 4.5); 0 uses <see cref="StabilityClass"/>.</summary>
        public double StabilityIndex { get; set; }
        /// <summary>Wind speed at the measurement height, m/s.</summary>
        public double WindSpeedMPerS { get; set; } = 5.0;
        /// <summary>Height of the wind measurement, m (0 or less: 10 m).</summary>
        public double WindMeasurementHeightM { get; set; } = 10.0;
        /// <summary>Averaging time of the concentrations, s (0 or less: 600 s).</summary>
        public double AveragingTimeS { get; set; } = 600.0;
        /// <summary>The direction the wind blows from, degrees clockwise from north (+y); the cloud travels the opposite way.</summary>
        public double WindDirectionDeg { get; set; }
    }
}
