using System;
using System.Collections.Generic;
using DisperSim3D.Geometry;
using DisperSim3D.Models;
using DisperSim3D.Physics;

namespace DisperSim3D.Core
{
    /// <summary>
    /// Segment / axis-aligned-box intersection by the slab method, and the occlusion
    /// query built on it.
    ///
    /// Used to let plant geometry cast radiation shadows: a panel of flame that a wall
    /// hides from the receiver contributes nothing to the flux there.
    /// </summary>
    public static class RayBoxIntersector
    {
        /// <summary>
        /// True when the segment from <paramref name="origin"/> to
        /// <paramref name="target"/> crosses <paramref name="box"/>.
        ///
        /// Slab method: clip the segment's parameter range against each axis pair of
        /// planes in turn and see whether anything survives. A segment parallel to an
        /// axis is handled by the degenerate branch rather than dividing by zero.
        /// </summary>
        public static bool SegmentHitsBox(Point3D origin, Point3D target, BoundingBox box)
            => box != null && BoxOccluder.SegmentHitsBox(ToVec(origin), ToVec(target), ToBox(box));

        internal static Vec3 ToVec(Point3D p) => new Vec3(p.X, p.Y, p.Z);
        internal static Box ToBox(BoundingBox b) => new Box(b.Min.X, b.Min.Y, b.Min.Z, b.Max.X, b.Max.Y, b.Max.Z);

        /// <summary>True when any box in <paramref name="obstacles"/> crosses the segment.</summary>
        public static bool SegmentBlocked(Point3D origin, Point3D target, IList<BoundingBox> obstacles)
        {
            if (obstacles == null) return false;
            for (int i = 0; i < obstacles.Count; i++)
                if (SegmentHitsBox(origin, target, obstacles[i])) return true;
            return false;
        }

        /// <summary>
        /// A set of obstacle boxes with their common bounding box, so a segment that
        /// misses the whole set is rejected by one slab test instead of one per box.
        ///
        /// This matters: shading the radiation field costs one query per cell per flame
        /// panel — around 2×10⁷ on a 60³ grid — and in a real plant most of those
        /// segments never come near the geometry.
        /// </summary>
        public sealed class Occluder
        {
            private readonly BoxOccluder _inner;

            private Occluder(BoxOccluder inner) { _inner = inner; }

            /// <summary>The same boxes as the shared library's occluder, for the shared radiation models.</summary>
            public IOccluder Shared => _inner;

            /// <summary>Number of boxes; zero means every query answers "clear".</summary>
            public int BoxCount => _inner.BoxCount;

            /// <summary>Builds an occluder, or returns null when there is nothing to
            /// occlude — callers can then skip the shading work entirely.</summary>
            public static Occluder From(IList<BoundingBox> obstacles)
            {
                if (obstacles == null || obstacles.Count == 0) return null;
                var boxes = new List<Box>(obstacles.Count);
                foreach (var box in obstacles) if (box != null) boxes.Add(ToBox(box));
                var inner = BoxOccluder.From(boxes);
                return inner == null ? null : new Occluder(inner);
            }

            /// <summary>True when geometry blocks the line of sight between the two points.</summary>
            public bool Blocks(Point3D origin, Point3D target) => _inner.Blocks(ToVec(origin), ToVec(target));

            /// <summary>True when the point is inside solid geometry.</summary>
            public bool Contains(double x, double y, double z) => _inner.Contains(x, y, z);
        }
    }
}
