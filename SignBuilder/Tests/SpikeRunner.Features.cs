using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SignBuilder.Assemblies;
using SignBuilder.Core;
using SignBuilder.Systems;
using SignBuilder.Tools;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace SignBuilder.Tests
{
    internal sealed partial class SpikeRunner
    {
        /// <summary>Mode "features-e2e": undo and redo (designer and gantry, buttons and keys), and route markers. About two minutes.</summary>
        private IEnumerator RunFeaturesE2E()
        {
            yield return WaitForGame();
            yield return new WaitForSecondsRealtime(5f);
            m_Runtime = new RuntimePrefabs();
            var world = World.DefaultGameObjectInjectionWorld;
            var ui = world.GetOrCreateSystemManaged<SignBuilderUISystem>();
            var tool = world.GetOrCreateSystemManaged<SignPlacementToolSystem>();
            var near = (float3)(CameraController()?.pivot ?? Camera.main.transform.position);
            var spots = HighwaySpots(world.EntityManager, near, 6);
            yield return Test("undo.designer", UndoDesigner(ui));
            yield return Test("undo.gantry", UndoGantry(ui, tool, spots[0]));
            for (var k = 0; k < 2; k++)
            {
                // Every other time straight from the designer, as in the test above.
                if (k % 2 == 0) yield return Test("undo.designer", UndoDesigner(ui));
                yield return Test("undo.fresh" + k, UndoFresh(ui, tool, spots[k % 2], k));
            }
            yield return Test("markers.designer", MarkersDesigner(ui));
            yield return Test("markers.placed", MarkersPlaced(ui, tool, spots.Skip(1).ToList()));
            ui.SetEditorOpen(false);
            RestoreContinueTarget();
            Finish();
        }

        private const UnityEngine.InputSystem.Key kCtrl = UnityEngine.InputSystem.Key.LeftCtrl, kShift = UnityEngine.InputSystem.Key.LeftShift,
            kZ = UnityEngine.InputSystem.Key.Z, kY = UnityEngine.InputSystem.Key.Y;

        /// <summary>
        /// Holds these keys, or none. Works while another window is in front too: the keyboard is turned off then, and what
        /// happens in the background has to be allowed first or it would be turned off again.
        /// </summary>
        private static void Keys(params UnityEngine.InputSystem.Key[] keys)
        {
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            if (!Keyboard.current.enabled) InputSystem.EnableDevice(Keyboard.current);
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(keys));
        }

        private static IEnumerator Press(params UnityEngine.InputSystem.Key[] keys)
        {
            var focused = Application.isFocused;
            Keys(keys);
            yield return null;
            var seen = keys.All(k => Keyboard.current[k].isPressed);
            yield return null;
            SpikeReport.Set($"press.{Time.frameCount}.{string.Join("+", keys)}", $"focused={focused}/{Application.isFocused} seen={seen} keyboard={(Keyboard.current.enabled ? "on" : "off")}");
            Keys();
            yield return new WaitForSecondsRealtime(0.7f);
        }

        private const string ClickOn = "var clickOn = function (s) { var e = document.querySelector(s); if (e) e.dispatchEvent(new MouseEvent('click', { bubbles: true })); };";

        private IEnumerator UndoDesigner(SignBuilderUISystem ui)
        {
            ui.SetEditorOpen(true);
            yield return new WaitForSecondsRealtime(2f);
            ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { Template("guide-exit-only") } }, "new");
            yield return new WaitForSecondsRealtime(2f);
            const string look = "var d = window.__signBuilderDesign; return { parts: d.items.length, board: d.board || '' };";
            IEnumerator Expect(string name, int parts, string board)
            {
                yield return Ask(ui, look, name);
                Check(name, (int?)Report(ui)["parts"] == parts && (string)Report(ui)["board"] == board, $"{parts} parts, board \"{board}\"");
            }
            yield return Ask(ui, look, "undo.designer.start");
            var n = (int?)Report(ui)["parts"] ?? -1;
            Run(ClickText + "clickText('Add part');");
            yield return new WaitForSecondsRealtime(0.7f);
            Run(ClickText + "clickText('Arrow');");
            yield return new WaitForSecondsRealtime(1.2f);
            yield return Expect("undo.designer.added", n + 1, "");
            Run("window.__signBuilderSelect(null);");
            yield return new WaitForSecondsRealtime(0.5f);
            // By its tooltip: there is a template of the same name.
            Run(ClickOn + "clickOn('[title^=\"A black LED panel\"]');");
            yield return new WaitForSecondsRealtime(1.2f);
            yield return Expect("undo.designer.board", n + 1, "led");
            SpikeReport.Screenshot("undo_designer.png");
            Run(ClickOn + "clickOn('[data-sb-undo]');");
            yield return new WaitForSecondsRealtime(0.7f);
            yield return Expect("undo.designer.button1", n + 1, "");
            Run(ClickOn + "clickOn('[data-sb-undo]');");
            yield return new WaitForSecondsRealtime(0.7f);
            yield return Expect("undo.designer.button2", n, "");
            Run(ClickOn + "clickOn('[data-sb-redo]');");
            yield return new WaitForSecondsRealtime(0.7f);
            yield return Expect("undo.designer.redoButton", n + 1, "");
            yield return Press(kCtrl, kZ);
            yield return Expect("undo.designer.ctrlZ", n, "");
            yield return Press(kCtrl, kY);
            yield return Expect("undo.designer.ctrlY", n + 1, "");
            yield return Press(kCtrl, kZ);
            yield return Press(kCtrl, kShift, kZ);
            yield return Expect("undo.designer.ctrlShiftZ", n + 1, "");
        }

        /// <summary>The first steps back after the gantry editor opens, with every step the tool kept or took.</summary>
        private IEnumerator UndoFresh(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot, int k)
        {
            if (!ui.EditorOpen) { ui.SetEditorOpen(true); yield return new WaitForSecondsRealtime(1.5f); }
            tool.UndoLog.Clear();
            tool.ArrangeForTest(spot.edge, spot.t, new List<JObject> { Template("guide-exit-tab") }, Options("doubleTruss", "span"));
            yield return WaitArrange(tool, ui);
            string State() { var i = JObject.Parse(ui.ArrangeInfoJson); return $"{i["type"]}/{i["signs"].Count()}/{string.Join(",", i["signs"].Select(s => ((float)s["x"]).ToString("F1")))}"; }
            var seen = new List<string>();
            var last = "";
            var gap = 0f;
            var gapAt = 0;
            IEnumerator Watch(float seconds)
            {
                for (var end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end;)
                {
                    if (Time.unscaledDeltaTime > gap) { gap = Time.unscaledDeltaTime; gapAt = Time.frameCount; }
                    if (State() != last) seen.Add($"f{Time.frameCount} {Time.realtimeSinceStartup:F2}s {last = State()}");
                    yield return null;
                }
            }
            tool.Arrange(new JObject { ["op"] = "addSign", ["design"] = Template("services-blue") }.ToString());
            yield return WaitArrange(tool, ui);
            yield return Watch(1.2f);
            tool.Arrange("{\"op\":\"type\",\"value\":\"singleTruss\"}");
            yield return Watch(1.2f);
            for (var m = 0; m < 6; m++)
            {
                tool.Arrange(new JObject { ["op"] = "moveSign", ["index"] = 0, ["x"] = -3f + m * 0.5f, ["snap"] = false }.ToString());
                yield return Watch(0.1f);
            }
            yield return Watch(1f);
            seen.Add("COMMAND");
            tool.Arrange("{\"op\":\"undo\"}");
            yield return Watch(0.7f);
            const string page = "var b = document.querySelector('[data-sb-undo]'); return { button: !!b, look: b ? b.className : '', open: !!document.querySelector('[data-sb-scene]'), question: document.body.textContent.indexOf('Keep editing') >= 0 };";
            yield return Ask(ui, page, "undo.fresh" + k + ".page1");
            seen.Add($"KEY f{Time.frameCount} {Time.realtimeSinceStartup:F2}s");
            Keys(kCtrl, kZ);
            yield return null;
            yield return null;
            Keys();
            yield return Watch(0.7f);
            yield return Ask(ui, page, "undo.fresh" + k + ".page2");
            seen.Add($"BUTTON f{Time.frameCount} {Time.realtimeSinceStartup:F2}s");
            Run(ClickOn + "clickOn('[data-sb-undo]');");
            yield return Watch(0.7f);
            var ok = State().StartsWith("doubleTruss/1/");
            yield return Watch(2f);
            SpikeReport.Set("undo.fresh" + k + ".log", (ok ? "" : "BAD ") + $"longest frame {gap * 1000f:F0}ms at f{gapAt} | seen: " + string.Join("; ", seen) + " | tool: " + string.Join("; ", tool.UndoLog));
            Check("undo.fresh" + k + ".back", ok, "back to the start after three steps");
            ui.SetEditorOpen(false);
            yield return new WaitForSecondsRealtime(1f);
        }

        private IEnumerator UndoGantry(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot)
        {
            tool.UndoLog.Clear();
            tool.ArrangeForTest(spot.edge, spot.t, new List<JObject> { Template("guide-exit-tab") }, Options("doubleTruss", "span"));
            yield return WaitArrange(tool, ui);
            JObject Info() => JObject.Parse(ui.ArrangeInfoJson);
            string State()
            {
                var i = Info();
                return $"{i["type"]} signs={i["signs"].Count()} x={string.Join("/", i["signs"].Select(s => ((float)s["x"]).ToString("F1")))} canUndo={i["canUndo"]} canRedo={i["canRedo"]}";
            }
            var states = new List<string> { State() };
            tool.Arrange(new JObject { ["op"] = "addSign", ["design"] = Template("services-blue") }.ToString());
            yield return WaitArrange(tool, ui);
            yield return new WaitForSecondsRealtime(1.2f);
            states.Add(State());
            tool.Arrange("{\"op\":\"type\",\"value\":\"singleTruss\"}");
            yield return new WaitForSecondsRealtime(1.2f);
            states.Add(State());
            // A drag: many moves, undone as one.
            for (var k = 0; k < 6; k++)
            {
                tool.Arrange(new JObject { ["op"] = "moveSign", ["index"] = 0, ["x"] = -3f + k * 0.5f, ["snap"] = false }.ToString());
                yield return new WaitForSecondsRealtime(0.1f);
            }
            yield return new WaitForSecondsRealtime(1f);
            states.Add(State());
            SpikeReport.Set("undo.gantry.states", string.Join(" | ", states));
            string Plain(string s) => s.Substring(0, s.IndexOf(" canUndo", StringComparison.Ordinal));
            var back = new List<string>();
            tool.Arrange("{\"op\":\"undo\"}");
            yield return new WaitForSecondsRealtime(0.7f);
            back.Add(State());
            yield return Press(kCtrl, kZ);
            back.Add(State());
            Run(ClickOn + "clickOn('[data-sb-undo]');");
            yield return new WaitForSecondsRealtime(0.7f);
            back.Add(State());
            SpikeReport.Set("undo.gantry.back", string.Join(" | ", back));
            // Kept for each time it runs: only this tells a lost step from one that something else added.
            SpikeReport.Set($"undo.gantry.log.{Time.frameCount}", (back[2].EndsWith("canUndo=False canRedo=True") ? "" : "BAD ") + string.Join(" | ", back) + " | " + string.Join("; ", tool.UndoLog));
            Check("undo.gantry.back", Plain(back[0]) == Plain(states[2]) && Plain(back[1]) == Plain(states[1]) && Plain(back[2]) == Plain(states[0]) && back[2].EndsWith("canUndo=False canRedo=True"),
                "each step back in turn (command, Ctrl+Z, button), then nothing left to undo");
            for (var k = 0; k < 3; k++)
            {
                tool.Arrange("{\"op\":\"redo\"}");
                yield return new WaitForSecondsRealtime(0.4f);
            }
            yield return WaitArrange(tool, ui);
            SpikeReport.Set("undo.gantry.forward", State());
            Check("undo.gantry.forward", Plain(State()) == Plain(states[3]) && tool.PreviewReady, "the last arrangement again, drawn");
            // The same steps over and over: how long each takes to arrive, and whether any never does.
            var times = new List<string>();
            var lost = 0;
            for (var round = 0; round < 6; round++)
                foreach (var how in new[] { "key", "button", "redoKey", "redoButton" })
                {
                    var was = Plain(State());
                    var frame = Time.frameCount;
                    var at = Time.realtimeSinceStartup;
                    if (how == "key") Keys(kCtrl, kZ);
                    else if (how == "redoKey") Keys(kCtrl, kY);
                    else Run(ClickOn + (how == "button" ? "clickOn('[data-sb-undo]');" : "clickOn('[data-sb-redo]');"));
                    yield return null;
                    yield return null;
                    Keys();
                    while (Plain(State()) == was && Time.realtimeSinceStartup - at < 6f) yield return null;
                    var came = Plain(State()) != was;
                    if (!came) lost++;
                    times.Add($"{how} {(came ? ((Time.realtimeSinceStartup - at) * 1000f).ToString("F0") + "ms" : "LOST")} {Time.frameCount - frame}f");
                    // Right after one step, and after a rest.
                    if (round % 2 == 0) yield return new WaitForSecondsRealtime(0.7f);
                }
            SpikeReport.Set("undo.gantry.times", string.Join(", ", times));
            Check("undo.gantry.repeated", lost == 0, "24 steps by key and button, none lost");
            SpikeReport.Screenshot("undo_gantry.png");
            yield return new WaitForSecondsRealtime(0.5f);
            var before = SignPlacementToolSystem.LastPlaced;
            tool.Arrange("{\"op\":\"build\"}");
            yield return WaitBuilt(tool, before);
            var built = SignPlacementToolSystem.LastPlaced;
            Check("undo.gantry.built", built != before && built.Designs.Count == 2, "a gantry with both signs");
            if (built != before) foreach (var e in InstancesOf(built.PrefabName)) m_Runtime.Delete(e);
            ui.SetEditorOpen(false);
            yield return new WaitForSecondsRealtime(1f);
        }

        private IEnumerator MarkersDesigner(SignBuilderUISystem ui)
        {
            ui.SetEditorOpen(true);
            yield return new WaitForSecondsRealtime(1.5f);
            ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { Template("marker-assembly") } }, "new");
            yield return new WaitForSecondsRealtime(3f);
            SpikeReport.Screenshot("markers_designer.png");
            yield return new WaitForSecondsRealtime(0.5f);
            Run("window.__signBuilderSelect('0.0.1');");
            yield return new WaitForSecondsRealtime(1.5f);
            yield return Ask(ui, "var t = document.body.textContent; return { backing: t.indexOf('Backing') >= 0, board: window.__signBuilderDesign.board };", "markers.designer.shield");
            Check("markers.designer.shield", (bool?)Report(ui)["backing"] == true, "the backing setting");
            SpikeReport.Screenshot("markers_designer_shield.png");
            yield return new WaitForSecondsRealtime(0.5f);
            ui.SetEditorOpen(false);
        }

        private IEnumerator MarkersPlaced(SignBuilderUISystem ui, SignPlacementToolSystem tool, List<(Entity edge, float t)> spots)
        {
            var ids = new[] { "marker-assembly", "marker-turns", "marker-reassurance", "marker-interstate" };
            for (var k = 0; k < ids.Length && k < spots.Count; k++)
            {
                var spot = spots[k];
                yield return PlaceAndWait(() => tool.PlaceForTest(spot.edge, spot.t, new List<JObject> { Template(ids[k]) }, Options("ground", "single")));
                var record = SignPlacementToolSystem.LastPlaced;
                SpikeReport.Set($"markers.{ids[k]}", $"{Describe(record)} support={record.SupportSpec?.Kind} [{string.Join(",", record.SupportSpec?.Args.Select(a => a.ToString("F2")) ?? new string[0])}]");
                Check($"markers.{ids[k]}", record.SupportSpec?.Kind == "pole", "a slim round post");
                yield return ShootLow(record, $"markers_{ids[k]}.png");
            }
        }

        /// <summary>
        /// Editing keeps a sign where it stands: ones that did not store where they were put (made before 1.1), moved and
        /// not moved; a tilted one; and a freely placed one that was turned.
        /// </summary>
        private IEnumerator MovedSigns(SignPlacementToolSystem tool, List<(Entity edge, float t)> spots)
        {
            var kinds = new[] { "moved", "oldMoved", "oldInPlace", "tilted", "free" };
            for (var k = 0; k < kinds.Length && k < spots.Count; k++)
            {
                var spot = spots[k];
                var kind = kinds[k];
                var options = Options("ground", "single");
                if (kind == "free")
                {
                    var p = new RoadProbe(World.DefaultGameObjectInjectionWorld.EntityManager, m_Runtime.PrefabSystem).SnapAt(spot.edge, spot.t).Point + new float3(0, 0, 40f);
                    p.y = AssemblyBuilder.TerrainHeight(p);
                    options.Angle = 30f;
                    yield return PlaceAndWait(() => tool.PlaceFreeForTest(p, new List<JObject> { BugSign() }, options));
                }
                else yield return PlaceAndWait(() => tool.PlaceForTest(spot.edge, spot.t, new List<JObject> { BugSign() }, options));
                var placed = SignPlacementToolSystem.LastPlaced;
                var entity = InstancesOf(placed.PrefabName).First();
                if (kind.StartsWith("old")) placed.Context.Origin = placed.Context.Rotation = null;
                var expected = kind == "oldInPlace" ? At(entity) : MoveSign(entity, new float3(4f, 0.3f, -3f), 65f);
                if (kind == "tilted")
                {
                    expected.m_Rotation = math.mul(expected.m_Rotation, quaternion.RotateX(math.radians(12f)));
                    World.DefaultGameObjectInjectionWorld.EntityManager.SetComponentData(entity, expected);
                }
                yield return new WaitForSecondsRealtime(0.5f);
                // Twice: the second time from what the first edit stored.
                for (var n = 1; n <= 2; n++)
                {
                    var before = SignPlacementToolSystem.LastPlaced;
                    tool.EditPlaced(entity);
                    yield return new WaitForSecondsRealtime(0.5f);
                    tool.SavePosts(BugSign("blue"), false);
                    yield return WaitBuilt(tool, before);
                    entity = InstancesOf(SignPlacementToolSystem.LastPlaced.PrefabName).FirstOrDefault();
                    if (entity == Entity.Null) { Check($"moved.{kind}{n}", false, "a saved sign"); break; }
                    SpikeReport.Set($"moved.{kind}{n}", Compare(entity, expected, out var same));
                    Check($"moved.{kind}{n}", same, "the sign where it stood");
                }
                if (entity != Entity.Null) m_Runtime.Delete(entity);
            }
        }

        /// <summary>A small roadside sign, all of it from the front.</summary>
        private IEnumerator ShootLow(AssemblyRecord record, string name)
        {
            var t = At(InstancesOf(record.PrefabName).First());
            var forward = math.mul(t.m_Rotation, new float3(0, 0, 1));
            SetCamera(t.m_Position + new float3(0, -1.5f, 0), math.degrees(math.atan2(forward.x, forward.z)) + 15f, 8f, 14f);
            yield return new WaitForSecondsRealtime(2f);
            SpikeReport.Screenshot(name);
            yield return new WaitForSecondsRealtime(0.5f);
        }
    }
}
