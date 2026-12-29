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
            yield return Test("markers.designer", MarkersDesigner(ui));
            yield return Test("markers.placed", MarkersPlaced(ui, tool, spots.Skip(1).ToList()));
            ui.SetEditorOpen(false);
            RestoreContinueTarget();
            Finish();
        }

        private const UnityEngine.InputSystem.Key kCtrl = UnityEngine.InputSystem.Key.LeftCtrl, kShift = UnityEngine.InputSystem.Key.LeftShift,
            kZ = UnityEngine.InputSystem.Key.Z, kY = UnityEngine.InputSystem.Key.Y;

        private static IEnumerator Press(params UnityEngine.InputSystem.Key[] keys)
        {
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState(keys));
            yield return null;
            yield return null;
            InputSystem.QueueStateEvent(Keyboard.current, new KeyboardState());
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

        private IEnumerator UndoGantry(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot)
        {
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
