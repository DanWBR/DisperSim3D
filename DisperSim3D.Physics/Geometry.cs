using System;
using System.Collections.Generic;

namespace DisperSim3D.Physics
{
    /// <summary>A point or a vector in metres; z is up. Normalising divides by the length, as the host vectors do.</summary>
    public struct Vec3
    {
        public double X, Y, Z;
        public Vec3(double x, double y, double z) { X = x; Y = y; Z = z; }
        public double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
        public void Normalize()
        {
            double len = Length;
            if (len > 0) { X /= len; Y /= len; Z /= len; }
        }
        public static Vec3 operator +(Vec3 a, Vec3 b) => new Vec3(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vec3 operator -(Vec3 a, Vec3 b) => new Vec3(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vec3 operator *(Vec3 v, double k) => new Vec3(v.X * k, v.Y * k, v.Z * k);
        public static Vec3 Cross(Vec3 a, Vec3 b) => new Vec3(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
        public static double Dot(Vec3 a, Vec3 b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public override string ToString() => string.Format(System.Globalization.CultureInfo.InvariantCulture, "({0:G6}, {1:G6}, {2:G6})", X, Y, Z);
    }

    /// <summary>An axis-aligned box, m.</summary>
    public sealed class Box
    {
        public Vec3 Min, Max;
        public Box(Vec3 min, Vec3 max) { Min = min; Max = max; }
        public Box(double x0, double y0, double z0, double x1, double y1, double z1) : this(new Vec3(x0, y0, z0), new Vec3(x1, y1, z1)) { }
    }

    /// <summary>Plant geometry that can hide a flame from a receiver, or hold a cell of a cloud.</summary>
    public interface IOccluder
    {
        /// <summary>True when the geometry blocks the line of sight between the two points.</summary>
        bool Blocks(Vec3 origin, Vec3 target);
        /// <summary>True when the point is inside solid geometry.</summary>
        bool Contains(double x, double y, double z);
    }

    /// <summary>
    /// A set of obstacle boxes with their common bounding box, so a segment that misses the whole set is
    /// rejected by one slab test instead of one per box. Shading a radiation field costs one query per cell
    /// per flame panel, and in a real plant most of those segments never come near the geometry.
    /// </summary>
    public sealed class BoxOccluder : IOccluder
    {
        private readonly Box[] _boxes;
        private readonly Box _bounds;

        private BoxOccluder(Box[] boxes, Box bounds) { _boxes = boxes; _bounds = bounds; }

        /// <summary>Number of boxes.</summary>
        public int BoxCount => _boxes.Length;

        /// <summary>Builds an occluder, or returns null when there is nothing to occlude, so that callers can skip the shading work.</summary>
        public static BoxOccluder From(IEnumerable<Box> obstacles)
        {
            if (obstacles == null) return null;
            var boxes = new List<Box>();
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
            double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
            foreach (var box in obstacles)
            {
                if (box == null) continue;
                boxes.Add(box);
                if (box.Min.X < minX) minX = box.Min.X;
                if (box.Min.Y < minY) minY = box.Min.Y;
                if (box.Min.Z < minZ) minZ = box.Min.Z;
                if (box.Max.X > maxX) maxX = box.Max.X;
                if (box.Max.Y > maxY) maxY = box.Max.Y;
                if (box.Max.Z > maxZ) maxZ = box.Max.Z;
            }
            if (boxes.Count == 0) return null;
            return new BoxOccluder(boxes.ToArray(), new Box(minX, minY, minZ, maxX, maxY, maxZ));
        }

        public bool Blocks(Vec3 origin, Vec3 target)
        {
            if (!SegmentHitsBox(origin, target, _bounds)) return false;
            for (int i = 0; i < _boxes.Length; i++)
                if (SegmentHitsBox(origin, target, _boxes[i])) return true;
            return false;
        }

        public bool Contains(double x, double y, double z)
        {
            if (x < _bounds.Min.X || x > _bounds.Max.X
                || y < _bounds.Min.Y || y > _bounds.Max.Y
                || z < _bounds.Min.Z || z > _bounds.Max.Z) return false;
            for (int i = 0; i < _boxes.Length; i++)
            {
                var box = _boxes[i];
                if (x >= box.Min.X && x <= box.Max.X
                    && y >= box.Min.Y && y <= box.Max.Y
                    && z >= box.Min.Z && z <= box.Max.Z) return true;
            }
            return false;
        }

        /// <summary>
        /// True when the segment from <paramref name="origin"/> to <paramref name="target"/> crosses the box
        /// (slab method: clip the segment's parameter range against each pair of planes in turn; a segment
        /// parallel to an axis takes the degenerate branch instead of dividing by zero).
        /// </summary>
        public static bool SegmentHitsBox(Vec3 origin, Vec3 target, Box box)
        {
            if (box == null) return false;
            double tmin = 0.0, tmax = 1.0;
            if (!ClipAxis(origin.X, target.X - origin.X, box.Min.X, box.Max.X, ref tmin, ref tmax)) return false;
            if (!ClipAxis(origin.Y, target.Y - origin.Y, box.Min.Y, box.Max.Y, ref tmin, ref tmax)) return false;
            if (!ClipAxis(origin.Z, target.Z - origin.Z, box.Min.Z, box.Max.Z, ref tmin, ref tmax)) return false;
            return true;
        }

        private static bool ClipAxis(double origin, double direction, double min, double max, ref double tmin, ref double tmax)
        {
            const double epsilon = 1e-12;
            if (Math.Abs(direction) < epsilon) return origin >= min && origin <= max;
            double t1 = (min - origin) / direction;
            double t2 = (max - origin) / direction;
            if (t1 > t2) { double swap = t1; t1 = t2; t2 = swap; }
            if (t1 > tmin) tmin = t1;
            if (t2 < tmax) tmax = t2;
            return tmin <= tmax;
        }
    }
}
