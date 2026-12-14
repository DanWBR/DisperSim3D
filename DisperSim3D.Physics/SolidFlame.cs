using System;

namespace DisperSim3D.Physics
{
    /// <summary>The orientation of the surface that receives the radiation.</summary>
    public enum ReceiverOrientation
    {
        /// <summary>The orientation that sees the most flame; the conservative choice for hazard contours.</summary>
        MaxOriented = 0,
        /// <summary>An upward-facing horizontal surface (a roof, the ground).</summary>
        Horizontal = 1,
        /// <summary>The best-oriented vertical surface (a wall, a standing person).</summary>
        Vertical = 2
    }

    /// <summary>One radiating patch of a flame surface.</summary>
    public struct RadiatingPanel
    {
        /// <summary>Patch centre, on the flame surface.</summary>
        public Vec3 Center;
        /// <summary>Outward unit normal.</summary>
        public Vec3 Normal;
        /// <summary>Patch area, m².</summary>
        public double AreaM2;
        public RadiatingPanel(Vec3 center, Vec3 normal, double areaM2) { Center = center; Normal = normal; AreaM2 = areaM2; }
    }

    /// <summary>
    /// Solid-flame thermal radiation: the flame is a cylinder radiating at a surface emissive power (SEP), and
    /// the flux at a receiver is I = τ · SEP · F, with F the view factor from the flame surface to the receiver
    /// and τ the atmospheric transmissivity. The flame surface is cut into panels, so the view factor holds for
    /// a tilted or arced flame and any receiver orientation, and a panel that the plant hides drops out of the
    /// sum (obstacle shading). The flame's length, diameter and SEP come from the caller's own fire model.
    /// </summary>
    public static class SolidFlame
    {
        /// <summary>Panel count around the flame axis; 12 keeps the view factor within about 1 % of a converged solution beyond one flame diameter.</summary>
        public const int DefaultCircumferentialPanels = 12;
        /// <summary>Panel count along the flame axis.</summary>
        public const int DefaultAxialPanels = 8;

        /// <summary>
        /// The panels of a flame: a straight momentum section from <paramref name="basePoint"/> along
        /// <paramref name="axisUnit"/>, then a buoyant section lifted by <paramref name="liftAngleRad"/> in the
        /// vertical plane of the axis, and the tip cap. A pool fire or a vertical jet passes the whole length as
        /// the momentum section and a zero lift. The base cap stays out: it faces the orifice or the pool.
        /// </summary>
        public static RadiatingPanel[] BuildPanels(Vec3 basePoint, Vec3 axisUnit, double length, double radius,
            double momentumLengthM, double liftAngleRad,
            int circumferentialPanels = DefaultCircumferentialPanels, int axialPanels = DefaultAxialPanels)
        {
            if (length < 1e-3 || radius < 1e-4) return new RadiatingPanel[0];
            int nCirc = Math.Max(3, circumferentialPanels);
            int nAxial = Math.Max(1, axialPanels);
            var axis = axisUnit;

            var seed = Math.Abs(axis.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
            var u = Vec3.Cross(axis, seed); u.Normalize();
            var v = Vec3.Cross(axis, u); v.Normalize();

            var buoyantAxis = LiftAxis(axis, liftAngleRad);
            double momentumLength = Math.Min(momentumLengthM, length);
            double buoyantLength = length - momentumLength;

            int momentumRings = (int)Math.Round(nAxial * momentumLength / length);
            if (momentumRings < 0) momentumRings = 0;
            if (momentumRings > nAxial) momentumRings = nAxial;
            int buoyantRings = nAxial - momentumRings;

            double panelArea = (2.0 * Math.PI * radius / nCirc) * (length / nAxial);
            var panels = new RadiatingPanel[nCirc * nAxial + nCirc];
            int p = 0;

            var jointPoint = new Vec3(
                basePoint.X + axis.X * momentumLength,
                basePoint.Y + axis.Y * momentumLength,
                basePoint.Z + axis.Z * momentumLength);

            AddSection(panels, ref p, basePoint, axis, u, v, momentumLength, momentumRings, nCirc, radius, panelArea);
            // The buoyant section needs its own cross-axis basis, or the panel normals stop being
            // perpendicular to the section they wrap and the tube degenerates at a steep lift angle.
            var seed2 = Math.Abs(buoyantAxis.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
            var u2 = Vec3.Cross(buoyantAxis, seed2); u2.Normalize();
            var v2 = Vec3.Cross(buoyantAxis, u2); v2.Normalize();
            AddSection(panels, ref p, jointPoint, buoyantAxis, u2, v2, buoyantLength, buoyantRings, nCirc, radius, panelArea);

            // Tip cap: nCirc wedges of the end disc at the area centroid radius 2r/3, facing along the flame axis.
            axis = buoyantAxis; basePoint = jointPoint; length = buoyantLength; u = u2; v = v2;
            double capArea = Math.PI * radius * radius / nCirc;
            double capRadius = 2.0 * radius / 3.0;
            var tipCenter = new Vec3(basePoint.X + axis.X * length, basePoint.Y + axis.Y * length, basePoint.Z + axis.Z * length);
            for (int c = 0; c < nCirc; c++)
            {
                double phi = 2.0 * Math.PI * (c + 0.5) / nCirc;
                double cos = Math.Cos(phi), sin = Math.Sin(phi);
                var center = new Vec3(
                    tipCenter.X + (u.X * cos + v.X * sin) * capRadius,
                    tipCenter.Y + (u.Y * cos + v.Y * sin) * capRadius,
                    tipCenter.Z + (u.Z * cos + v.Z * sin) * capRadius);
                panels[p++] = new RadiatingPanel(center, axis, capArea);
            }
            return panels;
        }

        /// <summary>Rotates the axis upward by the lift angle, in the vertical plane that contains it; a vertical axis comes back unchanged.</summary>
        public static Vec3 LiftAxis(Vec3 axis, double liftAngleRad)
        {
            if (liftAngleRad <= 1e-9) return axis;
            var horizontal = new Vec3(axis.X, axis.Y, 0);
            if (horizontal.Length < 1e-9) return axis;
            horizontal.Normalize();
            double cos = Math.Cos(liftAngleRad), sin = Math.Sin(liftAngleRad);
            double alongGround = axis.X * horizontal.X + axis.Y * horizontal.Y;
            double alongVertical = axis.Z;
            double newGround = alongGround * cos - alongVertical * sin;
            double newVertical = alongGround * sin + alongVertical * cos;
            var lifted = new Vec3(horizontal.X * newGround, horizontal.Y * newGround, newVertical);
            if (lifted.Length < 1e-9) return axis;
            lifted.Normalize();
            return lifted;
        }

        private static void AddSection(RadiatingPanel[] panels, ref int p, Vec3 start, Vec3 axis, Vec3 u, Vec3 v,
            double length, int rings, int nCirc, double radius, double panelArea)
        {
            if (rings <= 0 || length <= 0) return;
            for (int a = 0; a < rings; a++)
            {
                double s = (a + 0.5) / rings * length;
                var centerline = new Vec3(start.X + axis.X * s, start.Y + axis.Y * s, start.Z + axis.Z * s);
                for (int c = 0; c < nCirc; c++)
                {
                    double phi = 2.0 * Math.PI * (c + 0.5) / nCirc;
                    double cos = Math.Cos(phi), sin = Math.Sin(phi);
                    var normal = new Vec3(u.X * cos + v.X * sin, u.Y * cos + v.Y * sin, u.Z * cos + v.Z * sin);
                    var center = new Vec3(centerline.X + normal.X * radius, centerline.Y + normal.Y * radius, centerline.Z + normal.Z * radius);
                    panels[p++] = new RadiatingPanel(center, normal, panelArea);
                }
            }
        }

        /// <summary>
        /// The incident flux at a receiver, kW/m², for a flame of surface emissive power <paramref name="sepKwM2"/>.
        /// Each panel adds τ·cosθs·dA/(π r²) along the unit vector from the receiver to the panel; the view factor
        /// of a surface with normal n is n·G, so the worst case is |G|, a horizontal receiver gets Gz and the best
        /// vertical one the horizontal part of G. A panel that the occluder hides adds nothing.
        /// </summary>
        /// <param name="transmissivity">τ for a path length in m; null takes <see cref="Transmissivity"/> with the ambient temperature and humidity.</param>
        public static double FluxKwM2(RadiatingPanel[] panels, double sepKwM2, double flameDiameterM, Vec3 receiver,
            ReceiverOrientation mode, double ambientTempK, double relativeHumidity, IOccluder occluder = null,
            Func<double, double> transmissivity = null)
        {
            if (panels == null || panels.Length == 0 || sepKwM2 <= 0) return 0;
            // A receiver closer than this to a panel centre sits on the flame surface; clamping keeps 1/r² finite.
            double minDistance = Math.Max(0.05, 0.1 * flameDiameterM);
            double gx = 0, gy = 0, gz = 0;
            for (int i = 0; i < panels.Length; i++)
            {
                double dx = panels[i].Center.X - receiver.X;
                double dy = panels[i].Center.Y - receiver.Y;
                double dz = panels[i].Center.Z - receiver.Z;
                double r = Math.Sqrt(dx * dx + dy * dy + dz * dz);
                if (r < minDistance) r = minDistance;
                double ux = dx / r, uy = dy / r, uz = dz / r;
                // the panel radiates toward the receiver only from its outward side (self-shielding of the far side)
                var n = panels[i].Normal;
                double cosSource = -(n.X * ux + n.Y * uy + n.Z * uz);
                if (cosSource <= 0) continue;
                if (occluder != null && occluder.Blocks(receiver, panels[i].Center)) continue;
                double tau = transmissivity != null ? transmissivity(r) : Transmissivity(r, ambientTempK, relativeHumidity);
                double w = tau * cosSource * panels[i].AreaM2 / (Math.PI * r * r);
                gx += w * ux; gy += w * uy; gz += w * uz;
            }
            double viewFactor;
            switch (mode)
            {
                case ReceiverOrientation.Horizontal: viewFactor = gz > 0 ? gz : 0; break;
                case ReceiverOrientation.Vertical: viewFactor = Math.Sqrt(gx * gx + gy * gy); break;
                default: viewFactor = Math.Sqrt(gx * gx + gy * gy + gz * gz); break;
            }
            return sepKwM2 * viewFactor;
        }

        /// <summary>
        /// Atmospheric transmissivity by the Pietersen correlation τ = 2.02 (Pw X)^-0.09, with the water vapour
        /// pressure from the relative humidity (0-1, or 0-100) and the Buck saturation curve; clamped to [0, 1],
        /// and 1 below the correlation's range.
        /// </summary>
        public static double Transmissivity(double distanceM, double ambientTempK, double relativeHumidity)
        {
            if (distanceM <= 0) return 1.0;
            double rh = relativeHumidity;
            if (rh <= 0) return 1.0;
            if (rh > 1.0) rh /= 100.0;
            rh = Math.Min(rh, 1.0);
            double pw = rh * SaturationVapourPressurePa(ambientTempK);
            double x = pw * distanceM;
            if (x < 1.0) return 1.0;
            double tau = 2.02 * Math.Pow(x, -0.09);
            return tau < 0 ? 0 : (tau > 1 ? 1 : tau);
        }

        /// <summary>Buck (1981) saturation vapour pressure over water, Pa.</summary>
        public static double SaturationVapourPressurePa(double tempK)
        {
            double tc = tempK - 273.15;
            if (tc < -60) tc = -60;
            if (tc > 100) tc = 100;
            return 611.21 * Math.Exp((18.678 - tc / 234.5) * (tc / (257.14 + tc)));
        }
    }
}
