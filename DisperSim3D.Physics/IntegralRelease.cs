namespace DisperSim3D.Physics
{
    /// <summary>A continuous release for the unified integral model.</summary>
    public sealed class IntegralRelease
    {
        /// <summary>Position of the release, m; z is the height above the ground.</summary>
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        /// <summary>Release rate, kg/s.</summary>
        public double RateKgPerS { get; set; }
        /// <summary>Molar mass of the released gas, kg/mol (0 or less: 0.029).</summary>
        public double MolarMassKgPerMol { get; set; } = 0.029;
        /// <summary>Specific heat of the released gas, J/(kg K).</summary>
        public double SpecificHeatJPerKgK { get; set; } = 1000.0;
        /// <summary>Temperature of the gas at the exit (after the expansion), K (0 or less: the air temperature).</summary>
        public double ExitTemperatureK { get; set; }
        /// <summary>Diameter of the source (the expanded jet, or the pool), m.</summary>
        public double DiameterM { get; set; }
        /// <summary>Exit velocity, m/s (0 or less: a source without momentum).</summary>
        public double ExitVelocityMPerS { get; set; }
        /// <summary>Direction of the release (need not be normalised); z is up.</summary>
        public double DirectionX { get; set; } = 1.0;
        public double DirectionY { get; set; }
        public double DirectionZ { get; set; }
        /// <summary>True when the gas is cryogenic (a boiling pool sizes itself from the vaporisation flux).</summary>
        public bool IsCryogenic { get; set; }

        /// <summary>True to carry the flashed liquid as aerosol (needs <see cref="AerosolCompound"/> and the vessel state).</summary>
        public bool CarryAerosol { get; set; }
        /// <summary>The released component, as the thermodynamics provider names it.</summary>
        public string AerosolCompound { get; set; }
        /// <summary>The state behind the hole, for the two-phase path: temperature in K and pressure in Pa (NaN when unknown).</summary>
        public double VesselTemperatureK { get; set; } = double.NaN;
        public double VesselPressurePa { get; set; } = double.NaN;
    }
}
