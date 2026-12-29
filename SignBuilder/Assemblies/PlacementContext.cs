using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using Newtonsoft.Json;
using Unity.Mathematics;
using SignBuilder.Core;
using SignBuilder.Geometry;
using SignBuilder.Tools;

namespace SignBuilder.Assemblies
{
    /// <summary>Where one sign sits on its structure.</summary>
    public sealed class SignSlot
    {
        /// <summary>"auto": side by side with the other auto signs over the lanes; "lane": centered over a lane;
        /// "free": at <see cref="Offset"/> meters from the center of the lanes the signs face.</summary>
        public string Mode = "auto";
        /// <summary>Lane mode: lane number counted from the nearer edge (0 = outermost), and which edge.</summary>
        public int Lane;
        public bool FromRight;
        /// <summary>Fine shift in meters (+ = drivers' right); the position itself in free mode.</summary>
        public float Offset;
        /// <summary>On the structure's back, facing the opposite direction's traffic.</summary>
        public bool Back;
        /// <summary>Height shift in meters (+ = up) from where the sign would hang; it still overlaps its beam.</summary>
        public float Raise;
        /// <summary>This sign's size relative to the structure's sign size (1 = the same).</summary>
        [DefaultValue(1f), JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public float Scale = 1f;

        public SignSlot Clone() => (SignSlot)MemberwiseClone();
    }

    /// <summary>Everything that shapes a structure besides its signs' designs and the road under it.</summary>
    public sealed class LayoutOptions
    {
        /// <summary>
        /// doubleTruss (box truss), singleTruss (planar), curved, straight, ground (roadside posts), or surface (just the
        /// sign, placed like a prop on any surface: always free placement).
        /// </summary>
        public string Type = "doubleTruss";

        /// <summary>A single sign without an overhead structure: on roadside posts or surface mounted.</summary>
        public bool Standalone => Type == "ground" || Type == "surface";
        /// <summary>"span" (posts either side of its roads), "half" (from beside its roads to their center line, the
        /// second post in the median) or "cantilever" (one post, an arm over the lanes).</summary>
        public string Span = "span";
        /// <summary>Roads alongside (Snap.Carriageways indices) that a span also crosses, besides its own.</summary>
        public List<int> ExtraRoads = new();
        /// <summary>Cantilever post on the drivers' left instead of the right (left-hand exits); a half span's outer
        /// post on a one-way road.</summary>
        public bool LeftSide;
        /// <summary>Signs face the opposite direction of the clicked road's traffic.</summary>
        public bool Reverse;
        /// <summary>Free placement: no road; the structure stands at the cursor, rotated and raised by the user.</summary>
        public bool Free;
        public float Angle;
        /// <summary>Free placement: height of the structure's base above the clicked surface.</summary>
        public float Elevation;
        /// <summary>Free placement: width of the (imaginary) roadway the structure spans.</summary>
        public float FreeWidth = 14f;
        /// <summary>Physical size of the signs relative to full MUTCD size.</summary>
        public float SignScale = kDefaultScale;
        /// <summary>Raises (or lowers) the structure's beam and its signs, meters (down to the road surface).</summary>
        public float Lift;
        /// <summary>Gap between the road's edge and the nearer edge of a roadside sign, or a gantry's post, meters.</summary>
        public float RoadGap = kDefaultRoadGap;
        /// <summary>Overhead signs get light fixtures on arms below them, and their faces glow brighter at night.</summary>
        public bool Lights;
        /// <summary>A roadside sign on slim round posts (route markers) instead of steel beams.</summary>
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)]
        public bool Pole;
        public List<SignSlot> Signs = new();

        /// <summary>Default sign size, shown to players as 100%: full MUTCD size is too big for the game's 4 m lanes.</summary>
        public const float kDefaultScale = 0.7f;
        public const float kDefaultRoadGap = 2.5f;
        /// <summary>Gantry posts' default distance from the road's edge.</summary>
        public const float kGantryRoadGap = 2.0f;

        public SignSlot Slot(int sign) => sign < Signs.Count ? Signs[sign] : new SignSlot();

        /// <summary>Sign <paramref name="sign"/>'s physical size relative to full MUTCD size.</summary>
        public float ScaleOf(int sign) => SignScale * Slot(sign).Scale;

        public void EnsureSigns(int count)
        {
            while (Signs.Count < count) Signs.Add(new SignSlot());
        }

        /// <summary>The support id used in records and the UI summary, e.g. "curved/cantilever/left".</summary>
        public string Support => Standalone ? Type : $"{Type}/{Span}{(Span == "cantilever" && LeftSide ? "/left" : "")}";

        public LayoutOptions Clone()
        {
            var copy = (LayoutOptions)MemberwiseClone();
            copy.Signs = Signs.Select(x => x.Clone()).ToList();
            copy.ExtraRoads = ExtraRoads.ToList();
            return copy;
        }
    }

    /// <summary>
    /// A snapshot of where an assembly was placed: the road snap (lanes, widths, paired carriageway) or the
    /// free position, plus the layout options. Stored in its record so "Save" can rebuild an edited sign in
    /// the same spot without a road click, whether or not the road entities still exist.
    /// </summary>
    public sealed class PlacementContext
    {
        public float[] Point;
        public float[] Tangent;
        public float[] Right;
        /// <summary>Per carriageway: offset, width, and (since 2026-10) retaining walls left and right as 0/1.</summary>
        public List<float[]> Carriageways = new();
        /// <summary>Per lane: offset, direction, width, carriageway.</summary>
        public List<float[]> Lanes = new();
        public LayoutOptions Options = new();
        /// <summary>
        /// Where the structure was put (x y z, and x y z w), and any tilt in that (see <see cref="RoadProbe.Snap.Tilt"/>):
        /// how far its object is from there now is how far another mod moved it. Records from before 1.1 have none.
        /// </summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public float[] Origin;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public float[] Rotation;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public float[] Tilt;

        public void PlacedAt(AssemblyPlacement placement)
        {
            Origin = new[] { placement.Origin.x, placement.Origin.y, placement.Origin.z };
            Rotation = Values(placement.Rotation);
        }

        private static float[] Values(quaternion q) => new[] { q.value.x, q.value.y, q.value.z, q.value.w };

        /// <summary>
        /// This context's snap moved, turned and tilted with a structure placed at <paramref name="origin"/> that now stands
        /// at <paramref name="position"/>. Differences up to <paramref name="slack"/> meters and
        /// <paramref name="slackDegrees"/> degrees are not a move.
        /// </summary>
        public RoadProbe.Snap MovedSnap(float3 origin, quaternion rotation, float3 position, quaternion now, float slack, float slackDegrees)
        {
            var snap = ToSnap();
            var turned = math.degrees(2f * math.acos(math.clamp(math.abs(math.dot(rotation.value, now.value)), 0f, 1f)));
            if (math.distance(origin, position) <= slack && turned <= slackDegrees) return snap;
            // Turning about the vertical turns the snap; whatever else there is stays as the structure's tilt.
            var upright = math.mul(math.inverse(snap.Tilt), rotation);
            static float Heading(quaternion q)
            {
                var forward = math.mul(q, new float3(0, 0, 1));
                return math.atan2(forward.x, forward.z);
            }
            var turn = quaternion.RotateY(Heading(now) - Heading(upright));
            snap.Tilt = math.normalize(math.mul(now, math.inverse(math.mul(turn, upright))));
            snap.Point = position + math.mul(turn, snap.Point - origin);
            snap.Tangent = math.mul(turn, snap.Tangent);
            snap.Right = math.mul(turn, snap.Right);
            // Freely placed: the angle the player sees, and turns it from.
            if (Options.Free) snap.Turned = math.degrees(Heading(now) - Heading(upright));
            return snap;
        }

        public static PlacementContext From(RoadProbe.Snap s, LayoutOptions options) => new PlacementContext
        {
            Point = new[] { s.Point.x, s.Point.y, s.Point.z },
            Tangent = new[] { s.Tangent.x, s.Tangent.y, s.Tangent.z },
            Right = new[] { s.Right.x, s.Right.y, s.Right.z },
            Carriageways = s.Carriageways.Select(c => new[] { c.Offset, c.Width, c.WallLeft ? 1f : 0f, c.WallRight ? 1f : 0f }).ToList(),
            Lanes = s.Lanes.Select(l => new[] { l.Offset, l.Direction, l.Width, l.Carriageway }).ToList(),
            Options = (options ?? new LayoutOptions()).Clone(),
            Tilt = math.abs(s.Tilt.value.w) > 0.99999f ? null : Values(s.Tilt),
        };

        public RoadProbe.Snap ToSnap()
        {
            var s = new RoadProbe.Snap
            {
                PrefabName = Options.Free ? "free placement" : "stored road",
                Point = new float3(Point[0], Point[1], Point[2]),
                Tangent = new float3(Tangent[0], Tangent[1], Tangent[2]),
                Right = new float3(Right[0], Right[1], Right[2]),
            };
            if (Tilt != null) s.Tilt = new quaternion(Tilt[0], Tilt[1], Tilt[2], Tilt[3]);
            foreach (var c in Carriageways)
            {
                s.Carriageways.Add(new RoadProbe.Carriageway { Offset = c[0], Width = c[1], WallLeft = c.Length > 2 && c[2] > 0f, WallRight = c.Length > 3 && c[3] > 0f });
            }
            foreach (var l in Lanes)
            {
                s.Lanes.Add(new RoadProbe.LaneInfo { Offset = l[0], Direction = (int)l[1], Width = l[2], Carriageway = (int)l[3] });
            }
            return s;
        }

        /// <summary>
        /// A synthetic snap for free placement: a straight one-way "road" of the free width through the point,
        /// with 4 m lanes so signs can still be put over lanes.
        /// </summary>
        public static RoadProbe.Snap FreeSnap(float3 point, float angleDegrees, LayoutOptions options)
        {
            var a = math.radians(angleDegrees);
            var tangent = new float3(math.sin(a), 0, math.cos(a));
            var s = new RoadProbe.Snap
            {
                PrefabName = "free placement",
                Point = point + new float3(0, options.Elevation, 0),
                Tangent = tangent,
                Right = new float3(tangent.z, 0, -tangent.x),
            };
            s.Carriageways.Add(new RoadProbe.Carriageway { Offset = 0f, Width = options.FreeWidth });
            var lanes = math.max(1, (int)math.floor(options.FreeWidth / 4f));
            for (var i = 0; i < lanes; i++)
            {
                s.Lanes.Add(new RoadProbe.LaneInfo { Offset = (i + 0.5f) * 4f - lanes * 2f, Direction = 1, Width = 4f });
            }
            return s;
        }
    }
}
