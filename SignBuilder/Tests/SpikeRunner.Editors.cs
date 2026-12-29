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

namespace SignBuilder.Tests
{
    internal sealed partial class SpikeRunner
    {
        private const string MouseOn = @"var fire = function (e, type, x, y) { var m = new MouseEvent(type, { bubbles: true, clientX: x, clientY: y });
              (window.__sbMouse = window.__sbMouse || []).push([type, Math.round(x), Math.round(y), m.clientX, m.clientY]);
              Object.defineProperty(m, 'clientX', { value: x }); Object.defineProperty(m, 'clientY', { value: y }); e.dispatchEvent(m); };
            var drag = function (s, dx, dy) { var e = document.querySelector(s); if (!e) return false; var r = e.getBoundingClientRect(), x = (r.left + r.right) / 2, y = (r.top + r.bottom) / 2;
              fire(e, 'mousedown', x, y); fire(document, 'mousemove', x + dx, y + dy); setTimeout(function () { fire(document, 'mousemove', x + dx, y + dy); fire(document, 'mouseup', x + dx, y + dy); }, 250); return true; };";

        /// <summary>Which scrollable areas of the designer and gantry editor need scrolling, and anything drawn past its panel.</summary>
        private const string EditorBoxes = @"var byClass = function (name) { return Array.prototype.slice.call(document.querySelectorAll('[class^=""' + name + '_""],[class*="" ' + name + '_""]')); };
            var box = function (e) { var r = e.getBoundingClientRect(); return [Math.round(r.left), Math.round(r.top), Math.round(r.right), Math.round(r.bottom)]; };
            var one = function (n) { var e = byClass(n)[0]; return e ? box(e) : null; };
            var perRow = byClass('tileRow').map(function (r) { return r.children.length; }).join(' ');
            var bent = byClass('tileRow').concat(byClass('cardRow')).filter(function (r) { var t = null, bad = false; Array.prototype.slice.call(r.children).forEach(function (c) { var y = c.getBoundingClientRect().top; if (t != null && Math.abs(y - t) > 1) bad = true; t = y; }); return bad; }).length;
            return { designer: one('designer'), left: one('designerLeft'), stage: one('stage'), size: one('stageSizeText'), tools: one('stageTools'), parts: one('partsScroll'), settings: one('settingsScroll'),
              place: one('placeBar'), tiles: perRow, bent: bent, arrange: one('arrange'), scene: one('scene'), window: [window.innerWidth, window.innerHeight] };";

        /// <summary>Mode "editors-e2e": the designer and the gantry editor, used with the mouse, and the other modes' tests of them. About eight minutes.</summary>
        private IEnumerator RunEditorsE2E()
        {
            yield return WaitForGame();
            yield return new WaitForSecondsRealtime(5f);
            m_Runtime = new RuntimePrefabs();
            var world = World.DefaultGameObjectInjectionWorld;
            var ui = world.GetOrCreateSystemManaged<SignBuilderUISystem>();
            var tool = world.GetOrCreateSystemManaged<SignPlacementToolSystem>();
            var near = (float3)(CameraController()?.pivot ?? Camera.main.transform.position);
            var spots = HighwaySpots(world.EntityManager, near, 3);
            yield return Test("editors.frames", EditorFrames(ui, tool, spots[2]));
            yield return Test("editors.designer", UseDesigner(ui));
            yield return Test("editors.gantry", UseGantry(ui, tool, spots[0]));
            // The other modes' tests of these two windows.
            yield return Test("editors.layout", TestLayout(ui, tool));
            yield return Test("editors.halfSpan", TestHalfSpan(ui, tool));
            yield return Test("editors.undoDesigner", UndoDesigner(ui));
            yield return Test("editors.undoGantry", UndoGantry(ui, tool, spots[1]));
            yield return Test("editors.markers", MarkersDesigner(ui));
            yield return Test("editors.symbols", TestSymbolDesigner(ui));
            yield return Test("editors.shields", TestShieldDesigner(ui));
            ui.SetEditorOpen(false);
            RestoreContinueTarget();
            Finish();
        }

        /// <summary>The longest frame (ms) after each step that draws a lot, the first time and again.</summary>
        private IEnumerator EditorFrames(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot)
        {
            var results = new List<string>();
            IEnumerator Watch(string name, float seconds = 2f)
            {
                var worst = 0f;
                for (var end = Time.realtimeSinceStartup + seconds; Time.realtimeSinceStartup < end;)
                {
                    yield return null;
                    worst = math.max(worst, Time.unscaledDeltaTime * 1000f);
                }
                results.Add($"{name}={worst:F0}");
            }
            yield return Watch("idle");
            for (var k = 0; k < 3; k++)
            {
                ui.SetEditorOpen(true);
                yield return Watch("open" + k);
                ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { Template("guide-long") } }, "new");
                yield return Watch("load" + k);
                Run(ClickText + "clickText('Add part');");
                yield return Watch("addPart" + k);
                Run("window.__signBuilderSelect('1.1');");
                yield return Watch("select" + k, 1f);
                ui.SetEditorOpen(false);
                yield return Watch("close" + k, 1f);
            }
            for (var k = 0; k < 2; k++)
            {
                ui.SetEditorOpen(true);
                tool.ArrangeForTest(spot.edge, spot.t, new List<JObject> { Template("guide-exit-tab"), Template("guide-exit-only") }, Options("doubleTruss", "span"));
                yield return Watch("gantry" + k, 3f);
                tool.Deactivate();
                ui.SetEditorOpen(false);
                yield return new WaitForSecondsRealtime(1f);
            }
            SpikeReport.Set("editors.frames.worstMs", string.Join(" ", results));
        }

        private static IEnumerator Shot(string name, float wait = 1.2f)
        {
            yield return new WaitForSecondsRealtime(wait);
            SpikeReport.Screenshot("editors_" + name + ".png");
            yield return new WaitForSecondsRealtime(0.4f);
        }

        private IEnumerator UseDesigner(SignBuilderUISystem ui)
        {
            ui.SetEditorOpen(true);
            yield return new WaitForSecondsRealtime(1.5f);
            ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { Template("guide-long") } }, "new");
            yield return new WaitForSecondsRealtime(3f);
            yield return Shot("designer_templates");
            yield return Ask(ui, EditorBoxes, "editors.designer.templates");
            Run("window.__signBuilderSelect('1.1');");
            Run(ClickOn + "clickOn('[data-sb-add-part]');");
            yield return Shot("designer_add_lit", 0.3f);
            yield return Shot("designer_add", 2.5f);
            yield return Ask(ui, EditorBoxes, "editors.designer.add");
            Check("editors.designer.tiles", (string)Report(ui)["tiles"] is { } tiles && tiles.StartsWith("3 3 1 3 2") && (int?)Report(ui)["bent"] == 0, "three tiles to a row, each row level");
            // The toolbar over the sign: later, duplicate, delete.
            const string row = "return { row: window.__signBuilderDesign.items[1].items.map(function (i) { return i.type + (i.number || i.text || ''); }).join(' ') };";
            yield return Ask(ui, row, "editors.designer.row");
            var start = (string)Report(ui)["row"];
            Run(ClickOn + "clickOn('[title=\"Move later\"]');");
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Ask(ui, row, "editors.designer.moved");
            var moved = (string)Report(ui)["row"];
            Run(ClickOn + "clickOn('[title=\"Move earlier\"]');");
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Ask(ui, row, "editors.designer.movedBack");
            Check("editors.designer.toolbar", moved != start && (string)Report(ui)["row"] == start, "a part moved along its row and back");
            // A part added with a row selected goes inside it.
            Run("window.__signBuilderSelect('1');");
            yield return new WaitForSecondsRealtime(0.6f);
            Run(ClickText + "clickText('Arrow');");
            yield return new WaitForSecondsRealtime(1f);
            yield return Ask(ui, row, "editors.designer.inside");
            Check("editors.designer.inside", ((string)Report(ui)["row"])?.EndsWith("arrow") == true, "the arrow inside the row");
            Run(ClickOn + "clickOn('[data-sb-more=closed]');");
            yield return Shot("designer_arrow");
            Run("window.__signBuilderSelect('2');");
            Run(ClickOn + "clickOn('[title=\"By night\"]');");
            yield return Shot("designer_night");
            Run("window.__signBuilderSelect(null);");
            yield return Shot("designer_whole");
            // A small sign, route markers, a theme with other parts and a metric one.
            foreach (var name in new[] { "gore-exit", "marker-assembly", "message-board", "ca/marker-highway" })
            {
                ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { Template(name) } }, "new");
                Run("window.__signBuilderSelect('0');");
                yield return Shot("designer_" + name.Replace('/', '_'), 2.5f);
                yield return Ask(ui, EditorBoxes, "editors.designer." + name);
            }
            Run(ClickOn + "clickOn('[title=\"By day\"]');");
            ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { Template("guide-exit-tab") } }, "posts");
            yield return Shot("designer_posts", 2.5f);
            ui.SetEditorOpen(false);
            yield return new WaitForSecondsRealtime(1f);
        }

        private IEnumerator UseGantry(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot)
        {
            ui.SetEditorOpen(true);
            tool.ArrangeForTest(spot.edge, spot.t, new List<JObject> { Template("guide-exit-tab"), Template("guide-exit-only") }, Options("doubleTruss", "span"));
            // Every frame from the first: the drawing has the size of its scene (it once started at a guessed size, off center).
            Run("var f = window.__sbFrames = { drawn: 0, wrong: 0, sizes: [] }, until = Date.now() + 6000; (function look() { var s = document.querySelector('[data-sb-scene]'), d = s && s.querySelector('svg');" +
                " if (d) { var a = s.clientWidth + 'x' + s.clientHeight, b = d.getAttribute('width') + 'x' + d.getAttribute('height'); f.drawn++; if (a !== b) f.wrong++; if (f.sizes.indexOf(a + ' ' + b) < 0) f.sizes.push(a + ' ' + b); }" +
                " if (Date.now() < until) requestAnimationFrame(look); })();");
            yield return WaitArrange(tool, ui);
            var snap = new RoadProbe(World.DefaultGameObjectInjectionWorld.EntityManager, m_Runtime.PrefabSystem).SnapAt(spot.edge, spot.t);
            var fwd = snap.Tangent * snap.MainDirection;
            SetCamera(snap.Point + new float3(0, 2f, 0), math.degrees(math.atan2(fwd.x, fwd.z)) + 180f, 10f, 45f);
            JObject Info() => JObject.Parse(ui.ArrangeInfoJson);
            float X(int i) => (float)Info()["signs"][i]["x"];
            float W(int i) => (float)Info()["signs"][i]["w"];
            yield return Shot("gantry", 3f);
            yield return Ask(ui, "return window.__sbFrames;", "editors.gantry.firstFrames");
            Check("editors.gantry.sceneSize", (int?)Report(ui)["drawn"] > 0 && (int?)Report(ui)["wrong"] == 0, "the drawing fits its scene from the first frame");
            yield return Ask(ui, EditorBoxes, "editors.gantry.boxes");
            SpikeReport.Set("editors.gantry.start", $"road=\"{Info()["road"]}\" clear={Info()["clear"]} {Arrangement(ui)}");
            Check("editors.gantry.road", !string.IsNullOrEmpty((string)Info()["road"]) && (float)Info()["clear"] > 4f, "the road's name and the room under the signs");
            // What was asked for, and what the engine made of it before it was set again.
            const string mouse = "var m = window.__sbMouse; window.__sbMouse = []; return { mouse: m };";
            // Drag the first sign with the mouse, then its size and height on the gantry.
            var (x, beside) = (X(0), X(1));
            Run(MouseOn + "drag('[data-sb-sign=\"0\"]', -45, 0);");
            yield return Shot("gantry_dragged");
            yield return Ask(ui, mouse, "editors.gantry.signDrag");
            // The drawing's scale, from the sign's own box.
            yield return Ask(ui, "var r = document.querySelector('[data-sb-sign=\"0\"]').getBoundingClientRect(); return { w: r.width };", "editors.gantry.signBox");
            var moved = -45f / (float)Report(ui)["w"] * W(0);
            Check("editors.gantry.drag", math.abs(X(0) - x - moved) < 0.1f || math.abs(X(0) + 4f) < 0.01f, $"x {x:F2} to {X(0):F2}, dragged {moved:F2} m (or onto lane 1's center)");
            Check("editors.gantry.dragOthers", math.abs(X(1) - beside) < 0.02f, $"the other sign {beside:F2} to {X(1):F2}");
            var w = W(0);
            var w1 = W(1);
            tool.Arrange("{\"op\":\"signSize\",\"index\":0,\"value\":60}");
            yield return new WaitForSecondsRealtime(1f);
            Check("editors.gantry.size", math.abs(W(0) / w - 0.6f) < 0.01f && math.abs(W(1) - w1) < 0.01f, $"{w:F2} to {W(0):F2} m, the other sign {W(1):F2} m");
            var lift = (float)Info()["lift"];
            Run(MouseOn + "drag('[title^=\"Drag up or down\"]', 0, -30);");
            yield return new WaitForSecondsRealtime(1f);
            yield return Ask(ui, mouse, "editors.gantry.heightDrag");
            Check("editors.gantry.height", math.abs((float)Info()["lift"] - lift - 0.75f) < 0.06f, $"lift {lift:F2} to {(float)Info()["lift"]:F2}");
            var gap = (float)Info()["gap"];
            Run(MouseOn + "drag('[title^=\"Drag sideways\"]', 40, 0);");
            yield return Shot("gantry_raised");
            yield return Ask(ui, mouse, "editors.gantry.postsDrag");
            Check("editors.gantry.posts", math.abs((float)Info()["gap"] - gap - 1f) < 0.06f, $"gap {gap:F2} to {(float)Info()["gap"]:F2}");
            // + on the beam: a new sign goes where it was clicked.
            Run(ClickOn + "clickOn('[title=\"Add a sign here\"]');");
            yield return Shot("gantry_add", 2f);
            Run(ClickText + "clickText('Add to gantry');");
            yield return WaitArrange(tool, ui);
            yield return Shot("gantry_added", 1.5f);
            Check("editors.gantry.add", Info()["signs"].Count() == 3, Arrangement(ui));
            Run(ClickOn + "clickOn('[title=\"Remove this sign\"]');");
            yield return new WaitForSecondsRealtime(1f);
            Check("editors.gantry.remove", Info()["signs"].Count() == 2, "the added sign was selected, and removed");
            foreach (var (type, span, side) in new[] { ("singleTruss", "cantilever", "left"), ("curved", "span", "right"), ("curved", "cantilever", "right"), ("straight", "half", "right") })
            {
                tool.Arrange($"{{\"op\":\"type\",\"value\":\"{type}\"}}");
                tool.Arrange($"{{\"op\":\"span\",\"value\":\"{span}\"}}");
                tool.Arrange($"{{\"op\":\"side\",\"value\":\"{side}\"}}");
                yield return Shot($"gantry_{type}_{span}");
            }
            tool.Arrange("{\"op\":\"type\",\"value\":\"doubleTruss\"}");
            tool.Arrange("{\"op\":\"span\",\"value\":\"span\"}");
            tool.Arrange("{\"op\":\"addRoads\"}");
            tool.Arrange("{\"op\":\"lights\",\"value\":true}");
            yield return Shot("gantry_roads");
            Run(ClickOn + "clickOn('[title^=\"Signs on the other face\"]');");
            yield return Shot("gantry_back");
            tool.Arrange("{\"op\":\"view\",\"value\":\"front\"}");
            yield return new WaitForSecondsRealtime(1f);
            // Built and opened again: the sign keeps its size.
            var before = SignPlacementToolSystem.LastPlaced;
            var width = W(0);
            Run(ClickText + "clickText('Build gantry');");
            yield return WaitBuilt(tool, before);
            var built = SignPlacementToolSystem.LastPlaced;
            Check("editors.gantry.built", built != before && math.abs(built.Context.Options.Signs[0].Scale - 0.6f) < 0.001f, "a gantry with its first sign at 60%");
            if (built != before)
            {
                yield return Shoot(built, "editors_gantry_built.png");
                var entity = InstancesOf(built.PrefabName).FirstOrDefault();
                ui.SetEditorOpen(true);
                tool.EditPlaced(entity);
                yield return WaitArrange(tool, ui);
                yield return Shot("gantry_reopened", 2f);
                Check("editors.gantry.reopened", math.abs(W(0) - width) < 0.01f, $"{W(0):F2} m, was {width:F2} m");
                tool.Deactivate();
                yield return null;
                foreach (var e in InstancesOf(built.PrefabName)) m_Runtime.Delete(e);
            }
            // Free placement has three settings of its own.
            var options = Options("singleTruss", "span");
            options.Free = true;
            ui.SetEditorOpen(true);
            tool.ArrangeForTest(spot.edge, spot.t, new List<JObject> { Template("guide-exit-only") }, options);
            yield return WaitArrange(tool, ui);
            yield return Shot("gantry_free", 1.5f);
            tool.Deactivate();
            ui.SetEditorOpen(false);
        }
    }
}
