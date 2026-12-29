using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Colossal.Entities;
using Game.Common;
using Game.Net;
using Game.Prefabs;
using Game.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SignBuilder.Assemblies;
using SignBuilder.Core;
using SignBuilder.Systems;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using SignBuilder.Geometry;

namespace SignBuilder.Tools
{
    /// <summary>
    /// Sign Builder's in-world tool, with three modes:
    /// <list type="bullet">
    /// <item>Posts: place one sign on roadside posts, snapped beside a road or freely placed.</item>
    /// <item>PickRoad: hover and click a road (or a free spot) to pin a gantry there.</item>
    /// <item>Arrange: the gantry is pinned and previewed live while the arrangement panel adds, drags and
    /// snaps its signs and picks the structure; Build makes it.</item>
    /// </list>
    /// Free placement rotates with a right-drag and rises with Page Up / Page Down, like vanilla props.
    /// Placed structures can be edited (Save rebuilds in place), moved or duplicated.
    /// </summary>
    public partial class SignPlacementToolSystem : ToolBaseSystem
    {
        public enum Mode { Posts, PickRoad, Arrange }

        private ToolSystem m_ToolSystem;
        private DefaultToolSystem m_DefaultTool;
        private PrefabSystem m_PrefabSystem;
        private SignBuilderUISystem m_UI;
        private Mode m_Mode;
        private readonly List<JObject> m_Designs = new();
        private readonly List<Rendering.BakedFace> m_Faces = new();
        private readonly List<List<UnityEngine.Rect>> m_Shapes = new();
        // The arrangement panel shows one side of the structure at a time.
        private bool m_ViewBack;
        private LayoutOptions m_Options = new();
        private RoadProbe.Snap m_Pinned;
        private Entity m_Replacing;
        private bool m_Busy;
        private int m_LaneCount;
        private AssemblyPlacement? m_LastPlacement;
        private int m_FacesVersion;
        // The arrangement changed since it was opened (a new gantry is always unsaved).
        private bool m_Changed;
        // Designs that could not be drawn.
        private readonly HashSet<JObject> m_Failed = new();

        // Right mouse button in free placement: a drag rotates, a click without dragging cancels.
        private bool m_RightDown;
        private bool m_RightDragged;
        private float m_RightStartX;
        private float m_RightLastX;

        // Preview: rebuilt when the position, options or faces change; drawn every frame.
        private UnityEngine.Mesh m_PreviewMesh;
        private UnityEngine.Material m_PreviewSteel;
        private List<UnityEngine.Material> m_PreviewFaceMaterials;
        private string m_PreviewKey;
        private float3 m_PreviewOrigin;
        private quaternion m_PreviewRotation;

        public override string toolID => "SignBuilderTool";
        public Mode CurrentMode => m_Mode;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_ToolSystem = World.GetOrCreateSystemManaged<ToolSystem>();
            m_DefaultTool = World.GetOrCreateSystemManaged<DefaultToolSystem>();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_UI = World.GetOrCreateSystemManaged<SignBuilderUISystem>();
        }

        // ------------------------------------------------------------------ starting

        /// <summary>Place one sign on roadside posts.</summary>
        public void BeginPosts(JObject design, LayoutOptions start = null)
        {
            SetSigns(new[] { design });
            m_Options = start?.Clone() ?? new LayoutOptions { FreeWidth = m_Options.FreeWidth };
            if (!m_Options.Standalone) m_Options.Type = "ground";
            // Surface-mounted signs are placed like props: always freely.
            if (m_Options.Type == "surface") m_Options.Free = true;
            m_Options.EnsureSigns(1);
            Activate(Mode.Posts);
        }

        /// <summary>Pick a road for a gantry carrying <paramref name="designs"/> (may be empty: signs are added while arranging).</summary>
        public void BeginGantry(IEnumerable<JObject> designs, LayoutOptions start = null)
        {
            SetSigns(designs);
            m_Options = start?.Clone() ?? new LayoutOptions
            {
                FreeWidth = m_Options.FreeWidth, Type = m_Options.Standalone ? "doubleTruss" : m_Options.Type, Span = m_Options.Span,
                RoadGap = LayoutOptions.kGantryRoadGap,
            };
            if (m_Options.Standalone) m_Options.Type = "doubleTruss";
            m_Options.EnsureSigns(m_Designs.Count);
            Activate(Mode.PickRoad);
        }

        private void Activate(Mode mode)
        {
            SignBuilderRuntime.Mark("tool: " + mode);
            m_Mode = mode;
            m_Changed = false;
            m_PreviewKey = null;
            m_Undo.Clear();
            m_Redo.Clear();
            m_ToolSystem.activeTool = this;
            Status();
        }

        /// <summary>Stops the tool (back to the game's default tool) and forgets any edit in progress.</summary>
        public void Deactivate()
        {
            SetHidden(m_Replacing, false);
            m_Replacing = Entity.Null;
            m_Pinned = null;
            if (m_ToolSystem.activeTool == this) m_ToolSystem.activeTool = m_DefaultTool;
        }

        public bool Active => m_ToolSystem.activeTool == this;

        private void Status()
        {
            if (m_Designs.Any(m_Failed.Contains))
            {
                m_UI.SetStatus($"{(m_Designs.Count > 1 ? "A sign" : "The sign")} could not be drawn: {m_FailedWhy}.");
                return;
            }
            m_UI.SetStatus("");
        }

        private void SetSigns(IEnumerable<JObject> designs)
        {
            m_Designs.Clear();
            m_Faces.Clear();
            m_Shapes.Clear();
            m_Failed.Clear();
            m_ViewBack = false;
            foreach (var d in designs) AddSign(d, bake: false);
            for (var i = 0; i < m_Designs.Count; i++) Bake(i);
        }

        private void AddSign(JObject design, bool bake = true)
        {
            m_Designs.Add(design);
            m_Faces.Add(null);
            m_Shapes.Add(null);
            m_Options.EnsureSigns(m_Designs.Count);
            m_Options.Signs[m_Designs.Count - 1].Back = m_ViewBack;
            if (bake) Bake(m_Designs.Count - 1);
        }

        private string m_FailedWhy;

        private void Bake(int index)
        {
            var design = m_Designs[index];
            SignBuilderRuntime.Run(AssemblyBuilder.BakeAll(new[] { design }, faces =>
            {
                // The sign may have been moved in the list, replaced or removed meanwhile.
                index = m_Designs.FindIndex(d => ReferenceEquals(d, design));
                if (index < 0) return;
                if (faces == null)
                {
                    m_FailedWhy = SignBuilderRuntime.Baker.LastError ?? "the renderer did not answer";
                    m_Failed.Add(design);
                    if (Active) Status();
                    return;
                }
                m_Faces[index] = faces?.FirstOrDefault();
                m_Shapes[index] = m_Faces[index] == null ? null : PanelShape.Rects(m_Faces[index].Texture);
                m_FacesVersion++;
                m_PreviewFaceMaterials = null;
            }));
        }

        private bool FacesReady => m_Faces.All(f => f != null);

        // ------------------------------------------------------------------ adjustments

        /// <summary>Placement bar actions while placing posts or picking a road.</summary>
        public void Adjust(string action)
        {
            switch (action)
            {
                case "free": m_Options.Free = true; break;
                case "road": m_Options.Free = m_Options.Type == "surface"; break;
                case "rotateLeft": m_Options.Angle = (m_Options.Angle + 345f) % 360f; break;
                case "rotateRight": m_Options.Angle = (m_Options.Angle + 15f) % 360f; break;
                case "raise": m_Options.Elevation = math.min(m_Options.Elevation + 0.25f, 40f); break;
                case "lower": m_Options.Elevation = math.max(m_Options.Elevation - 0.25f, MinElevation); break;
                case "closer": m_Options.RoadGap = math.max(m_Options.RoadGap - 0.25f, m_Options.Type == "ground" ? kMinRoadGap : kMinGantryRoadGap); break;
                case "farther": m_Options.RoadGap = math.min(m_Options.RoadGap + 0.25f, 30f); break;
                // Snapped to a road the sign or structure itself goes up and down; freely placed, its base does.
                case "up":
                    if (m_Options.Free || m_Options.Type == "surface") goto case "raise";
                    m_Options.Lift = math.min(m_Options.Lift + 0.25f, kMaxLift);
                    break;
                case "down":
                    if (m_Options.Free || m_Options.Type == "surface") goto case "lower";
                    m_Options.Lift = math.max(m_Options.Lift - 0.25f, m_Options.Type == "ground" ? AssemblyBuilder.kMinGroundLift : -kMinOverheadClearance);
                    break;
                case "wider": m_Options.FreeWidth = math.min(m_Options.FreeWidth + 1f, 60f); break;
                case "narrower": m_Options.FreeWidth = math.max(m_Options.FreeWidth - 1f, 4f); break;
                case "lightsOn": m_Options.Lights = true; break;
                case "lightsOff": m_Options.Lights = false; break;
                case "smaller": m_Options.SignScale = Step(m_Options.SignScale, -1); break;
                case "larger": m_Options.SignScale = Step(m_Options.SignScale, 1); break;
            }
            if (m_Mode == Mode.Arrange && m_Pinned != null && m_Options.Free) RepinFree();
            Status();
        }

        /// <summary>Closest a roadside sign's edge may come to the road's edge (negative: over the shoulder).</summary>
        private const float kMinRoadGap = -1f;
        /// <summary>Gantry posts may stand this far inside the road's edge (tight spots between roads).</summary>
        private const float kMinGantryRoadGap = -2f;
        /// <summary>Highest a structure (or roadside sign) can be raised above its usual height, in meters.</summary>
        private const float kMaxLift = 12f;

        /// <summary>
        /// How far free placement may sink below the clicked surface: a roadside sign until its bottom edge is
        /// near the ground, a gantry until its signs reach the road.
        /// </summary>
        private float MinElevation => m_Options.Type == "ground" ? 0.2f - GantryFactory.kGroundClearance : -5f;

        /// <summary>Placing a surface-mounted sign (just the sign, on an overpass's side or any surface).</summary>
        private bool Surface => m_Mode == Mode.Posts && m_Options.Type == "surface";

        /// <summary>A value typed into a number field (gantry editor, placement bar), within the same limits as its buttons.</summary>
        public void SetValue(string field, float value)
        {
            switch (field)
            {
                case "lift":
                    m_Options.Lift = math.clamp(value, m_Options.Type == "ground" ? AssemblyBuilder.kMinGroundLift : -kMinOverheadClearance, kMaxLift);
                    break;
                // A roadside sign's bottom edge above the ground: freely placed its base moves, else the sign on its posts.
                case "bottom": SetValue(m_Options.Free ? "elevation" : "lift", value - GantryFactory.kGroundClearance); break;
                case "gap": m_Options.RoadGap = math.clamp(value, m_Options.Type == "ground" ? kMinRoadGap : kMinGantryRoadGap, 30f); break;
                case "scale": m_Options.SignScale = math.clamp(value / 100f, 0.5f, 1.7f) * LayoutOptions.kDefaultScale; break;
                case "angle": m_Options.Angle = ((value % 360f) + 360f) % 360f; break;
                case "elevation": m_Options.Elevation = math.clamp(value, MinElevation, 40f); break;
                case "width": m_Options.FreeWidth = math.clamp(value, 4f, 60f); break;
            }
            if (m_Mode == Mode.Arrange && m_Pinned != null && m_Options.Free) RepinFree();
        }

        /// <summary>Sign size steps of 5% of the default size (shown to players as 100%).</summary>
        private static float Step(float scale, int direction)
        {
            var shown = math.round(scale / LayoutOptions.kDefaultScale * 20f) + direction;
            return math.clamp(shown, 10f, 34f) / 20f * LayoutOptions.kDefaultScale;
        }

        private float3 m_FreePoint;

        /// <summary>The lowest overhead signs may go: their bottom edge at the road surface.</summary>
        private const float kMinOverheadClearance = 5.3f;

        private void RepinFree()
        {
            var tilt = m_Pinned?.Tilt ?? quaternion.identity;
            m_Pinned = PlacementContext.FreeSnap(m_FreePoint, m_Options.Angle, m_Options);
            m_Pinned.Tilt = tilt;
        }

        // ------------------------------------------------------------------ undo

        /// <summary>The arrangement as it was before a change.</summary>
        private sealed class Snapshot
        {
            public List<JObject> Designs;
            public List<Rendering.BakedFace> Faces;
            public List<List<UnityEngine.Rect>> Shapes;
            public LayoutOptions Options;
            public RoadProbe.Snap Pinned;
            public float3 FreePoint;
            public bool ViewBack;
            public bool Changed;
        }

        private const int kUndoLimit = 100;
        private readonly List<Snapshot> m_Undo = new();
        private readonly List<Snapshot> m_Redo = new();
        private string m_UndoKey;
        private float m_UndoAt;

        private Snapshot Now() => new Snapshot
        {
            // Designs are replaced, never changed, so the lists are enough.
            Designs = m_Designs.ToList(), Faces = m_Faces.ToList(), Shapes = m_Shapes.ToList(), Options = m_Options.Clone(),
            Pinned = m_Pinned, FreePoint = m_FreePoint, ViewBack = m_ViewBack, Changed = m_Changed,
        };

        /// <summary>
        /// Keeps <paramref name="before"/> to go back to, if the arrangement is different now. Changes of one kind
        /// (<paramref name="key"/>) within a second of each other, such as nudges or a drag, are undone together.
        /// </summary>
#if TESTS
        /// <summary>What was kept to undo and undone, with the frame and time of each.</summary>
        public readonly List<string> UndoLog = new();
#endif

        [System.Diagnostics.Conditional("TESTS")]
        internal void LogUndo(string what)
        {
#if TESTS
            UndoLog.Add($"f{UnityEngine.Time.frameCount} {UnityEngine.Time.realtimeSinceStartup:F2}s {what} undo={m_Undo.Count} redo={m_Redo.Count} lift={m_Options.Lift:F2} gap={m_Options.RoadGap:F2} scale={m_Options.SignScale:F2} roads={string.Join("+", m_Options.ExtraRoads)}");
#endif
        }

        private void Remember(Snapshot before, string key)
        {
            var same = ReferenceEquals(before.Pinned, m_Pinned) && before.Designs.SequenceEqual(m_Designs)
                && JsonConvert.SerializeObject(before.Options) == JsonConvert.SerializeObject(m_Options);
            if (same) return;
            var now = UnityEngine.Time.realtimeSinceStartup;
            if (key != m_UndoKey || now - m_UndoAt > 1f || m_Undo.Count == 0)
            {
                m_Undo.Add(before);
                if (m_Undo.Count > kUndoLimit) m_Undo.RemoveAt(0);
            }
            m_UndoKey = key;
            m_UndoAt = now;
            m_Redo.Clear();
            LogUndo("kept " + key);
        }

        private void GoBack(List<Snapshot> from, List<Snapshot> to)
        {
            LogUndo((ReferenceEquals(from, m_Undo) ? "undo" : "redo") + (m_Busy ? " while busy" : ""));
            if (from.Count == 0 || m_Busy) return;
            to.Add(Now());
            var s = from[from.Count - 1];
            from.RemoveAt(from.Count - 1);
            m_UndoKey = null;
            m_Designs.Clear();
            m_Designs.AddRange(s.Designs);
            m_Faces.Clear();
            m_Faces.AddRange(s.Faces);
            m_Shapes.Clear();
            m_Shapes.AddRange(s.Shapes);
            m_Options = s.Options.Clone();
            m_Pinned = s.Pinned;
            m_FreePoint = s.FreePoint;
            m_ViewBack = s.ViewBack;
            m_Changed = s.Changed;
            m_FacesVersion++;
            m_PreviewFaceMaterials = null;
            // Signs that were still being drawn when it was kept.
            for (var i = 0; i < m_Designs.Count; i++) if (m_Faces[i] == null && !m_Failed.Contains(m_Designs[i])) Bake(i);
        }

        /// <summary>
        /// Arrangement panel operations (JSON { op, ... }): type, span, side, reverse, scale, addSign, removeSign,
        /// replaceSign, moveSign (drop at x, snapping to lanes), signSize, slot, nudge, auto, build, cancel, repick.
        /// </summary>
        public void Arrange(string json)
        {
            if (m_Mode != Mode.Arrange) return;
            JObject a;
            try { a = JObject.Parse(json); } catch { return; }
            var i = (int?)a["index"] ?? -1;
            var op = (string)a["op"];
            if (op == "undo" || op == "redo")
            {
                GoBack(op == "undo" ? m_Undo : m_Redo, op == "undo" ? m_Redo : m_Undo);
                Status();
                return;
            }
            var before = op == "view" || op == "build" || op == "cancel" || op == "retry" ? null : Now();
            if (before != null) m_Changed = true;
            switch (op)
            {
                case "retry":
                    foreach (var k in Enumerable.Range(0, m_Designs.Count).Where(k => m_Failed.Remove(m_Designs[k])).ToList()) Bake(k);
                    break;
                case "type": m_Options.Type = (string)a["value"]; break;
                case "span": m_Options.Span = (string)a["value"]; break;
                case "side": m_Options.LeftSide = (string)a["value"] == "left"; break;
                case "reverse": m_Options.Reverse = (bool?)a["value"] ?? false; break;
                case "swap": m_Options.Reverse = !m_Options.Reverse; break;
                case "scale": m_Options.SignScale = Step(m_Options.SignScale, (int?)a["value"] ?? 0); break;
                case "lift": m_Options.Lift = math.clamp(m_Options.Lift + ((float?)a["value"] ?? 0f), -kMinOverheadClearance, kMaxLift); break;
                case "lights": m_Options.Lights = (bool?)a["value"] ?? false; break;
                case "set": SetValue((string)a["field"], (float?)a["value"] ?? 0f); break;
                case "duplicateSign":
                    if (i >= 0 && i < m_Designs.Count)
                    {
                        var copy = m_Options.Slot(i).Clone();
                        var back = m_ViewBack;
                        m_ViewBack = copy.Back;
                        AddSign((JObject)m_Designs[i].DeepClone());
                        m_ViewBack = back;
                        // Next to the original (overlaps are pushed apart).
                        var slot = m_Options.Signs[m_Designs.Count - 1];
                        slot.Mode = copy.Mode == "auto" ? "auto" : "free";
                        slot.Offset = copy.Mode == "auto" ? 0f : FreeOffsetOf(i) + 0.5f;
                    }
                    break;
                case "view": m_ViewBack = (string)a["value"] == "back"; break;
                case "addRoads": // test hook: every road alongside
                    m_Options.ExtraRoads = Enumerable.Range(0, m_Pinned?.Carriageways.Count ?? 0).ToList();
                    break;
                case "toggleRoad":
                    if (i >= 0 && !m_Options.ExtraRoads.Remove(i)) m_Options.ExtraRoads.Add(i);
                    break;
                case "addSign":
                    if (a["design"] is JObject added)
                    {
                        AddSign(added);
                        // Added at a spot on the beam rather than beside the others.
                        if (a["x"] != null) MoveSign(m_Designs.Count - 1, (float)a["x"], true);
                    }
                    break;
                case "removeSign":
                    if (i >= 0 && i < m_Designs.Count)
                    {
                        m_Designs.RemoveAt(i);
                        m_Faces.RemoveAt(i);
                        m_Shapes.RemoveAt(i);
                        if (i < m_Options.Signs.Count) m_Options.Signs.RemoveAt(i);
                        m_PreviewFaceMaterials = null;
                        m_FacesVersion++;
                    }
                    break;
                case "replaceSign":
                    if (i >= 0 && i < m_Designs.Count && a["design"] is JObject replaced)
                    {
                        m_Designs[i] = replaced;
                        m_Faces[i] = null;
                        m_Shapes[i] = null;
                        Bake(i);
                    }
                    break;
                case "moveSign": if (i >= 0) { HoldOthers(i); MoveSign(i, (float?)a["x"] ?? 0f, (bool?)a["snap"] ?? true); } break;
                case "slot":
                    if (i >= 0)
                    {
                        m_Options.EnsureSigns(i + 1);
                        var slot = m_Options.Signs[i];
                        slot.Mode = (string)a["mode"] ?? slot.Mode;
                        if (a["lane"] != null) slot.Lane = (int)a["lane"];
                        if (a["fromRight"] != null) slot.FromRight = (bool)a["fromRight"];
                        if (a["offset"] != null) slot.Offset = (float)a["offset"];
                    }
                    break;
                case "nudge":
                    if (i >= 0)
                    {
                        m_Options.EnsureSigns(i + 1);
                        m_Options.Signs[i].Offset += (float?)a["value"] ?? 0f;
                    }
                    break;
                case "signSize": // percent of the gantry's sign size
                    if (i >= 0)
                    {
                        m_Options.EnsureSigns(i + 1);
                        m_Options.Signs[i].Scale = math.clamp(((float?)a["value"] ?? 100f) / 100f, 0.4f, 2f);
                    }
                    break;
                case "raiseSign":
                    if (i >= 0)
                    {
                        m_Options.EnsureSigns(i + 1);
                        m_Options.Signs[i].Raise += (float?)a["value"] ?? 0f;
                    }
                    break;
                case "auto":
                    foreach (var slot in m_Options.Signs) { slot.Mode = "auto"; slot.Offset = 0; }
                    break;
                case "build": BuildPinned(); break;
                case "cancel": CancelArrange(); break;
                case "repick":
                    m_Mode = Mode.PickRoad;
                    m_Pinned = null;
                    break;
                default:
                    Adjust((string)a["op"]);
                    break;
            }
            if (before != null) Remember(before, $"{op} {i} {(string)a["field"]}");
            Status();
        }

        /// <summary>
        /// Keeps the automatically placed signs beside sign <paramref name="index"/> where they are now: with one of them
        /// taken out and moved, the rest would center themselves again and push the moved one away from the mouse.
        /// </summary>
        private void HoldOthers(int index)
        {
            var xs = m_LastPlacement?.SignXs;
            if (xs == null || xs.Length != m_Designs.Count) return;
            m_Options.EnsureSigns(m_Designs.Count);
            for (var k = 0; k < m_Designs.Count; k++)
            {
                var slot = m_Options.Signs[k];
                if (k == index || slot.Mode != "auto" || slot.Back != m_Options.Signs[index].Back) continue;
                slot.Offset = FreeOffsetOf(k);
                slot.Mode = "free";
            }
        }

        /// <summary>
        /// Drops sign <paramref name="index"/> at structure x: within 0.75 m of a lane center it snaps to that lane,
        /// remembered from the nearer edge ("2nd from right"); otherwise it stays where dropped, relative to the lanes.
        /// </summary>
        private void MoveSign(int index, float x, bool snap)
        {
            if (m_LastPlacement == null) return;
            var p = m_LastPlacement.Value;
            m_Options.EnsureSigns(index + 1);
            var slot = m_Options.Signs[index];
            var lanes = (m_ViewBack ? p.BackLaneXs : p.LaneXs) ?? System.Array.Empty<float>();
            if (snap && lanes.Length > 0)
            {
                var nearest = Enumerable.Range(0, lanes.Length).OrderBy(k => math.abs(lanes[k] - x)).First();
                if (math.abs(lanes[nearest] - x) < 0.75f)
                {
                    slot.Mode = "lane";
                    slot.FromRight = nearest >= (lanes.Length - 1) * 0.5f;
                    slot.Lane = slot.FromRight ? lanes.Length - 1 - nearest : nearest;
                    slot.Offset = 0f;
                    return;
                }
            }
            var center = lanes.Length > 0 ? lanes.Average() : 0f;
            // Over any other lane (one carrying the other direction, or on a road the span does not include).
            if (snap && p.AllLanes != null)
            {
                foreach (var l in p.AllLanes)
                {
                    var lx = m_ViewBack ? -l.x : l.x;
                    if (math.abs(lx - x) < 0.75f) { x = lx; break; }
                }
            }
            slot.Mode = "free";
            slot.Offset = x - center;
        }

        /// <summary>Sign <paramref name="index"/>'s position as a free-mode offset in its side's view.</summary>
        private float FreeOffsetOf(int index)
        {
            if (m_LastPlacement == null) return 0f;
            var p = m_LastPlacement.Value;
            var back = m_Options.Slot(index).Back;
            var lanes = (back ? p.BackLaneXs : p.LaneXs) ?? System.Array.Empty<float>();
            var x = p.SignXs != null && index < p.SignXs.Length ? p.SignXs[index] : 0f;
            return (back ? -x : x) - (lanes.Length > 0 ? lanes.Average() : 0f);
        }

        private void CancelArrange()
        {
            m_Pinned = null;
            SetHidden(m_Replacing, false);
            m_Replacing = Entity.Null;
            Deactivate();
            m_UI.SetStatus("");
        }

        private Entity m_NamedEdge;
        private string m_RoadName = "";

        /// <summary>The name of the road the gantry is pinned to ("" when it stands free or the road is not known).</summary>
        private string RoadName()
        {
            var edge = m_Pinned?.Edge ?? Entity.Null;
            if (edge == m_NamedEdge) return m_RoadName;
            m_NamedEdge = edge;
            m_RoadName = "";
            if (edge != Entity.Null && EntityManager.Exists(edge) && EntityManager.HasComponent<Aggregated>(edge))
            {
                var road = EntityManager.GetComponentData<Aggregated>(edge).m_Aggregate;
                if (road != Entity.Null && EntityManager.Exists(road)) m_RoadName = World.GetOrCreateSystemManaged<Game.UI.NameSystem>().GetRenderedLabelName(road) ?? "";
            }
            return m_RoadName;
        }

        /// <summary>
        /// The arrangement panel's data for the side being viewed, in its drivers' view (their right = +x): lanes,
        /// deck, structure, posts and that side's signs (with their index among all signs).
        /// </summary>
        public string ArrangeInfo()
        {
            if (m_Mode != Mode.Arrange || m_LastPlacement == null) return "";
            var p = m_LastPlacement.Value;
            var sizes = Sizes();
            float V(float x) => m_ViewBack ? -x : x;
            float2 Span(float2 r) => m_ViewBack ? new float2(-r.y, -r.x) : r;
            var signs = new JArray();
            var other = 0;
            for (var i = 0; i < m_Designs.Count; i++)
            {
                var slot = m_Options.Slot(i);
                if (slot.Back != m_ViewBack)
                {
                    other++;
                    continue;
                }
                signs.Add(new JObject
                {
                    ["index"] = i,
                    ["x"] = V(p.SignXs != null && i < p.SignXs.Length ? p.SignXs[i] : 0f),
                    ["w"] = sizes[i].x, ["h"] = sizes[i].y, ["ready"] = m_Faces[i] != null,
                    ["mode"] = slot.Mode, ["lane"] = slot.Lane, ["fromRight"] = slot.FromRight, ["offset"] = slot.Offset,
                    ["raise"] = slot.Raise, ["size"] = slot.Scale,
                    ["design"] = m_Designs[i],
                });
            }
            var structure = Span(p.StructureX);
            var deck = Span(p.DeckX);
            return new JObject
            {
                ["lanes"] = new JArray((m_ViewBack ? p.BackLaneXs : p.LaneXs) ?? System.Array.Empty<float>()),
                // Every lane alongside, in this side's view: x and whether its traffic faces this side.
                ["allLanes"] = new JArray((p.AllLanes ?? System.Array.Empty<float2>()).Select(l => new JArray(V(l.x), (l.y > 0) != m_ViewBack))),
                ["deck"] = new JArray(deck.x, deck.y),
                ["structure"] = new JArray(structure.x, structure.y),
                ["posts"] = new JArray((p.PostXs ?? System.Array.Empty<float>()).Select(V)),
                ["signs"] = signs, ["otherSide"] = other, ["view"] = m_ViewBack ? "back" : "front", ["total"] = m_Designs.Count,
                ["roads"] = new JArray((p.Roads ?? System.Array.Empty<float3>()).Select(r =>
                {
                    var a = m_ViewBack ? -r.y : r.x;
                    var b = m_ViewBack ? -r.x : r.y;
                    return new JArray(a, b, r.z > 0.5f);
                })),
                ["type"] = m_Options.Type, ["span"] = m_Options.Span, ["side"] = m_Options.LeftSide ? "left" : "right",
                ["reverse"] = m_Options.Reverse, ["free"] = m_Options.Free, ["scale"] = m_Options.SignScale / LayoutOptions.kDefaultScale,
                ["lift"] = m_Options.Lift, ["angle"] = m_Options.Angle, ["elevation"] = m_Options.Elevation, ["width"] = m_Options.FreeWidth,
                ["replacing"] = m_Replacing != Entity.Null, ["busy"] = m_Busy, ["lights"] = m_Options.Lights, ["gap"] = m_Options.RoadGap,
                ["road"] = RoadName(),
                // Room under the lowest sign (or the beam, without signs), meters above the road.
                ["clear"] = sizes.Count == 0 || p.SignCenters == null ? GantryFactory.kMountHeight + m_Options.Lift
                    : Enumerable.Range(0, math.min(sizes.Count, p.SignCenters.Length)).Min(k => p.SignCenters[k].y - sizes[k].y * 0.5f),
                ["dirty"] = m_Changed || m_Replacing == Entity.Null,
                ["canUndo"] = m_Undo.Count > 0, ["canRedo"] = m_Redo.Count > 0, ["failed"] = m_Designs.Count(m_Failed.Contains),
            }.ToString(Formatting.None);
        }

        /// <summary>Placement bar data while placing posts or picking a road.</summary>
        public string PlacementInfo => !Active ? "{}" : new JObject
        {
            ["free"] = m_Options.Free, ["angle"] = m_Options.Angle, ["elevation"] = m_Options.Elevation, ["width"] = m_Options.FreeWidth,
            ["scale"] = m_Options.SignScale / LayoutOptions.kDefaultScale, ["posts"] = m_Mode == Mode.Posts, ["surface"] = Surface,
            // Height of a roadside sign's bottom edge above the ground (or a gantry's lift), and the gap to the road's edge.
            ["bottom"] = (m_Options.Free ? m_Options.Elevation : m_Options.Lift) + GantryFactory.kGroundClearance,
            ["lift"] = m_Options.Lift, ["gap"] = m_Options.RoadGap, ["lights"] = m_Options.Lights,
        }.ToString(Formatting.None);

        /// <summary>Sign sizes in meters at the current scale; signs still baking use a placeholder size.</summary>
        private List<UnityEngine.Vector2> Sizes() =>
            m_Faces.Select((f, i) => f == null ? new UnityEngine.Vector2(3f, 2f) * m_Options.ScaleOf(i) / LayoutOptions.kDefaultScale * 0.7f
                : new UnityEngine.Vector2(f.WidthMeters, f.HeightMeters) * m_Options.ScaleOf(i)).ToList();

        // ------------------------------------------------------------------ update

        public override void InitializeRaycast()
        {
            base.InitializeRaycast();
            var free = m_Options.Free || Surface;
            // Surface-mounted signs go on anything: the ground, buildings and other objects, roads and bridges.
            m_ToolRaycastSystem.typeMask = free ? TypeMask.Terrain | TypeMask.Net | (Surface ? TypeMask.StaticObjects : TypeMask.None) : TypeMask.Net;
            m_ToolRaycastSystem.netLayerMask = free ? Layer.All : Layer.Road;
            m_ToolRaycastSystem.collisionMask = CollisionMask.OnGround | CollisionMask.Overground;
        }

        protected override JobHandle OnUpdate(JobHandle inputDeps)
        {
            applyAction.shouldBeEnabled = !m_Busy;
            // While arranging, Escape belongs to the arrangement panel (which asks before discarding changes).
            cancelAction.shouldBeEnabled = m_Mode != Mode.Arrange;

            // Free placement: right-drag rotates like vanilla prop placement; a right click without a drag
            // still cancels (on release). Other cancel inputs (Escape) work as usual.
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var rotating = m_Options.Free && mouse != null;
            if (rotating && TrackRightDrag(mouse) && m_Mode != Mode.Arrange)
            {
                Cancel();
                return base.OnUpdate(inputDeps);
            }
            if (m_Mode != Mode.Arrange && cancelAction.WasPressedThisFrame() && !(rotating && (mouse.rightButton.isPressed || mouse.rightButton.wasReleasedThisFrame)))
            {
                Cancel();
                return base.OnUpdate(inputDeps);
            }
            HandleKeys();

            var hit = GetRaycastResult(out Entity entity, out RaycastHit raycast);
            if (hit && !EntityManager.HasComponent<Edge>(entity) && EdgeAtNode(entity, raycast.m_HitPosition, out var nodeEdge, out var nodeT))
            {
                entity = nodeEdge;
                raycast.m_CurvePosition = nodeT;
            }
#if TESTS
            Hovered = hit ? entity : Entity.Null;
#endif
            RoadProbe.Snap snap = null;
            string key = null;
            // A surface-mounted sign hovering an elevated road hangs on that road's side (the edge nearer the cursor);
            // anywhere else it stands where it is clicked.
            if (hit && Surface)
            {
                var onDeck = false;
                if (EntityManager.HasComponent<Edge>(entity) && EntityManager.HasComponent<Curve>(entity))
                {
                    var deck = new RoadProbe(EntityManager, m_PrefabSystem).SnapAt(entity, raycast.m_CurvePosition);
                    if (deck != null && deck.Point.y - AssemblyBuilder.TerrainHeight(deck.Point) > 2f)
                    {
                        onDeck = true;
                        snap = deck;
                        m_Options.LeftSide = math.dot(raycast.m_HitPosition - deck.Point, deck.Right) < 0f;
                        key = $"deck {entity} {math.round(raycast.m_CurvePosition * 100f)} {m_Options.LeftSide}";
                    }
                }
                m_Options.Free = !onDeck;
                if (!onDeck)
                {
                    snap = PlacementContext.FreeSnap(raycast.m_HitPosition, m_Options.Angle, m_Options);
                    key = $"free {math.round(raycast.m_HitPosition * 10f)}";
                }
            }
            else if (hit && m_Options.Free)
            {
                snap = PlacementContext.FreeSnap(raycast.m_HitPosition, m_Options.Angle, m_Options);
                key = $"free {math.round(raycast.m_HitPosition * 10f)}";
            }
            else if (hit && EntityManager.HasComponent<Edge>(entity) && EntityManager.HasComponent<Curve>(entity))
            {
                snap = new RoadProbe(EntityManager, m_PrefabSystem).SnapAt(entity, raycast.m_CurvePosition);
                key = $"road {entity} {math.round(raycast.m_CurvePosition * 100f)}";
            }

            if (m_Mode == Mode.Arrange)
            {
                // The pinned gantry is previewed. Clicking a road alongside adds it to (or removes it from) the span;
                // other clicks do nothing: the gantry only moves with "Move gantry".
                if (snap != null && !m_Busy && applyAction.WasPressedThisFrame() && !m_Options.Free && m_Options.Span != "cantilever")
                {
                    var road = RoadAlongside(entity);
                    if (road > 0 && road != m_LastPlacement?.BaseRoad)
                    {
                        var before = Now();
                        m_Changed = true;
                        if (!m_Options.ExtraRoads.Remove(road)) m_Options.ExtraRoads.Add(road);
                        Remember(before, "road");
                    }
                }
                if (m_Pinned != null) DrawPreview(m_Pinned, "pinned " + m_Pinned.Point);
            }
            else if (snap != null && !m_Busy)
            {
                DrawPreview(snap, key);
                var clicked = applyAction.WasPressedThisFrame();
#if TESTS
                clicked |= ClickForTest;
                ClickForTest = false;
#endif
                if (clicked)
                {
                    if (m_Mode == Mode.Posts) Build(snap, "");
                    else
                    {
                        m_Pinned = snap;
                        if (m_Options.Free) m_FreePoint = raycast.m_HitPosition;
                        m_Mode = Mode.Arrange;
                        Status();
                    }
                }
            }
            return base.OnUpdate(inputDeps);
        }

        /// <summary>
        /// The clicked road as one of the pinned gantry's roads (Snap.Carriageways index): any road the gantry line
        /// crosses while running alongside, however far, is added to the snap's roads. -1 when it is not one.
        /// </summary>
        private int RoadAlongside(Entity edge) =>
            m_Pinned == null ? -1 : new RoadProbe(EntityManager, m_PrefabSystem).AddRoad(m_Pinned, edge);

        /// <summary>
        /// A node (where road pieces join, an intersection) stands for the nearest of its roads, at the point closest to
        /// the cursor just short of the node: placing there snaps as it does along the road.
        /// </summary>
        private bool EdgeAtNode(Entity node, float3 point, out Entity edge, out float t)
        {
            edge = Entity.Null;
            t = 0f;
            if (!EntityManager.HasComponent<Game.Net.Node>(node) || !EntityManager.HasBuffer<ConnectedEdge>(node)) return false;
            var best = float.MaxValue;
            foreach (var connected in EntityManager.GetBuffer<ConnectedEdge>(node, true))
            {
                if (!EntityManager.HasComponent<Curve>(connected.m_Edge) || !EntityManager.HasComponent<PrefabRef>(connected.m_Edge)
                    || !EntityManager.HasComponent<RoadData>(EntityManager.GetComponentData<PrefabRef>(connected.m_Edge).m_Prefab)) continue;
                var curve = EntityManager.GetComponentData<Curve>(connected.m_Edge).m_Bezier;
                var distance = Colossal.Mathematics.MathUtils.Distance(curve.xz, point.xz, out var along);
                if (distance >= best) continue;
                best = distance;
                edge = connected.m_Edge;
                t = math.clamp(along, 0.02f, 0.98f);
            }
            return edge != Entity.Null;
        }

        private void Cancel()
        {
            if (m_Mode == Mode.Arrange) CancelArrange();
            else Deactivate();
        }

        private void HandleKeys()
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard == null) return;
            var used = keyboard.pageUpKey.wasPressedThisFrame || keyboard.pageDownKey.wasPressedThisFrame
                || ((keyboard.altKey.isPressed || keyboard.ctrlKey.isPressed) && math.abs(UnityEngine.InputSystem.Mouse.current?.scroll.ReadValue().y ?? 0f) > 0.01f);
            if (!used) return;
            var before = m_Mode == Mode.Arrange ? Now() : null;
            HandleKeys(keyboard);
            if (before != null) Remember(before, "keys");
        }

        private void HandleKeys(UnityEngine.InputSystem.Keyboard keyboard)
        {
            // Alt + mouse wheel: distance from the road; Ctrl + mouse wheel: height. (Shift is left to the camera.)
            var mouse = UnityEngine.InputSystem.Mouse.current;
            var wheel = mouse?.scroll.ReadValue().y ?? 0f;
            if (math.abs(wheel) > 0.01f)
            {
                if (keyboard.altKey.isPressed && !m_Options.Free) Adjust(wheel > 0 ? "farther" : "closer");
                else if (keyboard.ctrlKey.isPressed) Adjust(wheel > 0 ? "up" : "down");
            }
            if (!m_Options.Free && m_Options.Type != "surface") return;
            if (keyboard.pageUpKey.wasPressedThisFrame) Adjust("raise");
            if (keyboard.pageDownKey.wasPressedThisFrame) Adjust("lower");
        }

        /// <summary>Right-button handling in free placement; returns true when a plain right click asks to cancel.</summary>
        private bool TrackRightDrag(UnityEngine.InputSystem.Mouse mouse)
        {
            var x = mouse.position.ReadValue().x;
            if (mouse.rightButton.wasPressedThisFrame)
            {
                m_RightDown = true;
                m_RightDragged = false;
                m_RightStartX = m_RightLastX = x;
                return false;
            }
            if (!m_RightDown) return false;
            if (mouse.rightButton.isPressed)
            {
                if (math.abs(x - m_RightStartX) > 4f) m_RightDragged = true;
                if (m_RightDragged)
                {
                    var before = m_Mode == Mode.Arrange ? Now() : null;
                    m_Options.Angle = ((m_Options.Angle + (x - m_RightLastX) * 0.5f) % 360f + 360f) % 360f;
                    if (m_Mode == Mode.Arrange && m_Pinned != null) RepinFree();
                    if (before != null) Remember(before, "turn");
                }
                m_RightLastX = x;
                return false;
            }
            m_RightDown = false;
            return !m_RightDragged;
        }

        /// <summary>Route markers stand on slim round posts, other roadside signs on steel beams.</summary>
        private static void PickPosts(LayoutOptions options, List<JObject> designs) =>
            options.Pole = options.Type == "ground" && designs.Count == 1 && (string)designs[0]["board"] == "markers";

        private string OptionsKey => JsonConvert.SerializeObject(m_Options) + "|" + m_FacesVersion;

        private void DrawPreview(RoadProbe.Snap snap, string key)
        {
            PickPosts(m_Options, m_Designs);
            key += OptionsKey;
            if (key != m_PreviewKey)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var placement = AssemblyBuilder.Layout(snap, Sizes(), m_Options, m_Shapes);
                m_LastPlacement = placement;
                m_LaneCount = placement.LaneCount;
                if (FacesReady)
                {
                    if (m_PreviewMesh != null) UnityEngine.Object.Destroy(m_PreviewMesh);
                    m_PreviewMesh = AssemblyBuilder.Merge(placement.Support, m_Faces, placement.SignCenters, m_Options, placement.SignBack);
                    m_PreviewOrigin = placement.Origin;
                    m_PreviewRotation = placement.Rotation;
                }
                UnityEngine.Object.Destroy(placement.Support);
                m_PreviewKey = FacesReady ? key : null;
                if (watch.ElapsedMilliseconds > 100) Mod.log.Info($"Preview rebuild took {watch.ElapsedMilliseconds} ms");
            }
            if (m_PreviewMesh == null) return;
            m_PreviewSteel ??= Rendering.SignPanelRenderer.CreateMaterial("SignBuilder.PreviewSteel", UnityEngine.Texture2D.whiteTexture, new UnityEngine.Color(0.7f, 0.72f, 0.75f), 0.4f);
            m_PreviewFaceMaterials ??= m_Faces.Where(f => f != null).Select(f => Rendering.SignPanelRenderer.CreateFaceMaterial(f.Texture, 0.3f)).ToList();
            var matrix = UnityEngine.Matrix4x4.TRS(m_PreviewOrigin, m_PreviewRotation, UnityEngine.Vector3.one);
            UnityEngine.Graphics.DrawMesh(m_PreviewMesh, matrix, m_PreviewSteel, 0, null, 0);
            for (var i = 0; i < m_PreviewFaceMaterials.Count && i + 1 < m_PreviewMesh.subMeshCount; i++)
            {
                UnityEngine.Graphics.DrawMesh(m_PreviewMesh, matrix, m_PreviewFaceMaterials[i], 0, null, i + 1);
            }
        }


        // ------------------------------------------------------------------ building

        private void BuildPinned()
        {
            if (m_Busy || m_Pinned == null || m_Designs.Count == 0 || !FacesReady) return;
            var pinned = m_Pinned;
            Build(pinned, m_Replacing != Entity.Null ? "Saved." : "Built.", afterwards: () =>
            {
                // Closed meanwhile, or something else is open.
                if (m_Pinned != pinned) return;
                m_Pinned = null;
                Deactivate();
                m_UI.SetEditorOpen(false);
            });
        }

        /// <summary>
        /// Builds the signs at <paramref name="snap"/>, instead of the structure being edited (as it is when this is called:
        /// closing the editor right after Save must not leave both standing). One build at a time.
        /// </summary>
        private void Build(RoadProbe.Snap snap, string doneStatus, System.Action afterwards = null)
        {
            if (m_Designs.Count > 0) Build(snap, m_Designs.ToList(), m_Options.Clone(), m_Replacing, doneStatus, afterwards);
        }

        private void Build(RoadProbe.Snap snap, List<JObject> designs, LayoutOptions options, Entity replacing, string doneStatus, System.Action afterwards)
        {
            m_Busy = true;
            m_UI.SetStatus("Building...");
            PickPosts(options, designs);
            void Failed(string error)
            {
                m_Busy = false;
                m_UI.SetStatus(error);
            }
            SignBuilderRuntime.Run(Coroutines.Guarded(AssemblyBuilder.Build(designs,
                (sizes, shapes) => AssemblyBuilder.Layout(snap, sizes, options, shapes),
                (record, placement) =>
                {
                    m_Busy = false;
                    // The editor may have been closed, or opened for another sign, while this one was built.
                    var open = m_Replacing == replacing;
                    if (replacing != Entity.Null)
                    {
                        AssemblyCleanup.AfterReplace(RecordOf(replacing));
                        new RuntimePrefabs().Delete(replacing);
                        if (open) m_Replacing = Entity.Null;
                    }
#if TESTS
                    LastPlaced = record;
#endif
                    m_UI.SetStatus(m_UI.EditorOpen && open ? doneStatus : "");
                    if (open) afterwards?.Invoke();
                },
                Failed, PlacementContext.From(snap, options)), e =>
                {
                    Mod.log.Error(e, "Building a sign failed");
                    Failed("Building the sign failed: " + e.Message);
                }));
        }

        // ------------------------------------------------------------------ placed structures

        private AssemblyRecord RecordOf(Entity entity) =>
            EntityManager.TryGetComponent(entity, out PrefabRef prefabRef) && m_PrefabSystem.TryGetPrefab(prefabRef, out PrefabBase prefab)
                ? AssemblyLibrary.FromPrefabName(prefab.name) : null;

        private static LayoutOptions OptionsOf(AssemblyRecord record) =>
            record.Context.Options.Clone();

        /// <summary>
        /// Where a placed structure stands: the road (or free) position it was built at, moved and turned as its object has
        /// been since by other mods. Structures from before 1.1 did not store where they were put: it is worked out from
        /// their signs, which takes a moment, and small differences count as none (the ground may have changed since).
        /// </summary>
        private IEnumerator PlacedSnap(AssemblyRecord record, Entity entity, System.Action<RoadProbe.Snap> onDone)
        {
            var context = record.Context;
            if (context.Origin != null && context.Rotation != null)
            {
                var o = context.Origin;
                var r = context.Rotation;
                onDone(Moved(new float3(o[0], o[1], o[2]), new quaternion(r[0], r[1], r[2], r[3]), 0.02f, 0.2f));
                yield break;
            }
            List<Rendering.BakedFace> faces = null;
            yield return AssemblyBuilder.BakeAll(record.Designs, f => faces = f);
            if (faces == null || !EntityManager.Exists(entity))
            {
                onDone(context.ToSnap());
                yield break;
            }
            var then = AssemblyBuilder.Layout(context.ToSnap(), AssemblyBuilder.Sizes(faces, context.Options), context.Options, AssemblyBuilder.Shapes(faces));
            UnityEngine.Object.Destroy(then.Support);
            onDone(Moved(then.Origin, then.Rotation, 0.5f, 2f));

            RoadProbe.Snap Moved(float3 origin, quaternion rotation, float slack, float slackDegrees)
            {
                var now = EntityManager.GetComponentData<Game.Objects.Transform>(entity);
                return context.MovedSnap(origin, rotation, now.m_Position, now.m_Rotation, slack, slackDegrees);
            }
        }

        /// <summary>The placement angle after another mod turned the structure.</summary>
        private static void Turn(LayoutOptions options, RoadProbe.Snap snap) => options.Angle = ((options.Angle + snap.Turned) % 360f + 360f) % 360f;

        /// <summary>
        /// Edit a placed structure: a gantry reopens in the arrangement panel pinned where it stands (Save
        /// rebuilds it there); a roadside sign opens in the designer (its Save rebuilds it in place).
        /// </summary>
        public bool EditPlaced(Entity entity)
        {
            var record = RecordOf(entity);
            if (record == null) return false;
            var options = OptionsOf(record);
            if (options.Standalone)
            {
                Deactivate();
                m_Replacing = entity;
                m_Options = options;
                m_UI.OpenForEdit(record, "posts", options.Lights);
                return true;
            }
            SetSigns(record.Designs);
            m_Options = options;
            m_Options.EnsureSigns(m_Designs.Count);
            m_Replacing = entity;
            SetHidden(entity, true);
            m_UI.OpenForEdit(record, "gantry");
            Activate(Mode.Arrange);
            m_Pinned = null;
            m_LastPlacement = null;
            SignBuilderRuntime.Run(PlacedSnap(record, entity, snap =>
            {
                if (m_Replacing != entity || m_Mode != Mode.Arrange) return;
                m_Pinned = snap;
                if (!m_Options.Free) return;
                Turn(m_Options, snap);
                m_FreePoint = snap.Point - new float3(0, m_Options.Elevation, 0);
            }));
            return true;
        }

        /// <summary>Saves a roadside sign edited in the designer, rebuilt where it stands.</summary>
        public bool SavePosts(JObject design, bool lights)
        {
            if (m_Replacing == Entity.Null || m_Busy) return false;
            var record = RecordOf(m_Replacing);
            if (record == null) return false;
            var options = OptionsOf(record);
            options.Lights = lights;
            // Busy from here on: a second click on Save, or closing the editor, must not start or stop anything.
            m_Busy = true;
            m_UI.SetStatus("Building...");
            var entity = m_Replacing;
            SignBuilderRuntime.Run(Coroutines.Guarded(PlacedSnap(record, entity, snap =>
            {
                Turn(options, snap);
                Build(snap, new List<JObject> { design }, options, entity, "Saved.", afterwards: () => m_UI.SetEditorOpen(false));
            }), e =>
            {
                m_Busy = false;
                Mod.log.Error(e, "Saving a sign failed");
                m_UI.SetStatus("Saving the sign failed: " + e.Message);
            }));
            return true;
        }

        /// <summary>
        /// Move (the original is removed once placed again) or duplicate a placed structure, keeping its signs
        /// and arrangement: gantries pick a new road, roadside signs a new spot.
        /// </summary>
        public bool PlaceAgain(Entity entity, bool move)
        {
            var record = RecordOf(entity);
            if (record == null) return false;
            var options = OptionsOf(record);
            SetHidden(m_Replacing, false);
            m_Replacing = move ? entity : Entity.Null;
            SetHidden(m_Replacing, true);
            if (options.Standalone) BeginPosts(record.Designs[0], options);
            else BeginGantry(record.Designs, options);
            m_UI.OpenForEdit(record, options.Standalone ? "posts" : "gantry", options.Lights);
            return true;
        }

        public bool IsReplacing => m_Replacing != Entity.Null;

        /// <summary>
        /// Hides (or shows again) a placed structure while it is being edited or moved, so the live preview does
        /// not overlap it. It is deleted when the edit is built.
        /// </summary>
        private void SetHidden(Entity entity, bool hidden)
        {
            if (entity == Entity.Null || !EntityManager.Exists(entity) || EntityManager.HasComponent<Deleted>(entity)) return;
            if (hidden == EntityManager.HasComponent<Hidden>(entity)) return;
            if (hidden) EntityManager.AddComponent<Hidden>(entity);
            else EntityManager.RemoveComponent<Hidden>(entity);
            EntityManager.AddComponent<BatchesUpdated>(entity);
        }

        /// <summary>Whether the tool is active, and in which mode: "off", "posts", "pickRoad" or "arrange".</summary>
        public string ModeName => !Active ? "off" : m_Mode switch { Mode.Posts => "posts", Mode.PickRoad => "pickRoad", _ => "arrange" };

        public override PrefabBase GetPrefab() => null;

        public override bool TrySetPrefab(PrefabBase prefab) => false;
    }
}
