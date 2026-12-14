namespace DisperSim3D.Physics
{
    /// <summary>The equilibrium state of a dispersing cloud after a pressure-enthalpy flash.</summary>
    public struct CloudState
    {
        public bool Ok;
        public double T, RhoMix, LiquidFraction, VaporDensity, LiquidDensity, VaporMolarMass;
        /// <summary>Condensed water mass flow / total water mass flow.</summary>
        public double WaterLiquidFraction;
        /// <summary>All liquid (component + water) / total cloud mass.</summary>
        public double TotalLiquidMassFraction;
    }

    /// <summary>
    /// The thermodynamics of a cloud made of one released component (vapour and liquid aerosol) mixed with
    /// humid air, for the two-phase path of the integral model. The host program implements it with its own
    /// flash: DisperSim 3D with its bundled DWSIM core, DWSIM with the property package of the study.
    /// </summary>
    public interface ICloudThermo
    {
        /// <summary>The released component, as the host's database names it.</summary>
        string Compound { get; }
        /// <summary>The mass enthalpy of the entrained air at the ambient state, kJ/kg, on the host's enthalpy basis.</summary>
        double AirEnthalpyKJkg { get; }
        /// <summary>The molar mass of the released component, kg/mol.</summary>
        double ComponentMolarMass { get; }
        /// <summary>The mass enthalpy of the pure component at T (K) and P (Pa), kJ/kg, on the same basis.</summary>
        double ComponentEnthalpyKJkg(double T, double P);
        /// <summary>The PH flash of the cloud: mc and ma in kg/s of component and air, Hf in W, a temperature guess in K.</summary>
        CloudState Flash(double mc, double ma, double HfWatt, double Tguess);
    }

    /// <summary>Creates the cloud thermodynamics of a component, or returns null with the reason.</summary>
    public interface ICloudThermoProvider
    {
        /// <summary>The name of the property package, for the notes of a run.</summary>
        string PackageName { get; }
        ICloudThermo TryCreate(string compound, double pressurePa, double airTempK, double relativeHumidity, out string error);
    }
}
