using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using SignBuilder.Assemblies;
using SignBuilder.Systems;
using SignBuilder.Tools;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace SignBuilder.Tests
{
    internal sealed partial class SpikeRunner
    {
        /// <summary>
        /// Mode "panels-e2e": the bar while placing (each kind of sign, numbers typed into it, its buttons), the panel of a
        /// placed sign, and the symbol and shield pickers. About two minutes.
        /// </summary>
        private IEnumerator RunPanelsE2E()
        {
            yield return WaitForGame();
            yield return new WaitForSecondsRealtime(5f);
            m_Runtime = new RuntimePrefabs();
            var world = World.DefaultGameObjectInjectionWorld;
            var ui = world.GetOrCreateSystemManaged<SignBuilderUISystem>();
            var tool = world.GetOrCreateSystemManaged<SignPlacementToolSystem>();
            var near = (float3)(CameraController()?.pivot ?? Camera.main.transform.position);
            var spots = HighwaySpots(world.EntityManager, near, 3);
            yield return Test("panels.bar", UsePlacementBar(ui, tool));
            yield return Test("panels.info", UseInfoPanel(ui, tool, spots));
            yield return Test("panels.symbols", TestSymbolDesigner(ui));
            yield return Test("panels.shields", TestShieldDesigner(ui));
            yield return Test("panels.recent", RecentPicks(ui));
            RestoreContinueTarget();
            Finish();
        }

        // The bar's settings by name, and whether anything in it is cut off, overlaps or leaves the screen.
        private const string kBar = "var bar = document.querySelector('[data-sb-placebar]'); if (!bar) return { open: false }; var b = bar.getBoundingClientRect(); " +
            "var kids = Array.prototype.slice.call(bar.children), bad = []; kids.forEach(function (k, i) { var r = k.getBoundingClientRect(); " +
            "if (r.left < b.left - 1 || r.right > b.right + 1 || r.top < b.top - 1 || r.bottom > b.bottom + 1) bad.push('outside ' + i); " +
            "if (i > 0 && r.left < kids[i - 1].getBoundingClientRect().right - 1) bad.push('overlap ' + i); }); " +
            "var values = {}; kids.forEach(function (k) { var i = k.querySelector('input, textarea'); if (i) values[k.children[0].children[0].textContent] = i.value; }); " +
            "return { open: true, values: values, bad: bad.join(', '), onScreen: b.left >= 0 && b.right <= window.innerWidth && b.bottom <= window.innerHeight, width: Math.round(b.right - b.left), text: bar.textContent };";

        /// <summary>Types <paramref name="text"/> into the bar's setting <paramref name="label"/>, as a player does (Enter at the end).</summary>
        private static void TypeInBar(string label, string text) => Run("var bar = document.querySelector('[data-sb-placebar]'); Array.prototype.slice.call(bar.children).forEach(function (k) { " +
            $"var i = k.querySelector('input, textarea'); if (!i || k.children[0].children[0].textContent !== '{label}') return; " +
            "var p = Object.getPrototypeOf(i), desc = null; while (p && !(desc = Object.getOwnPropertyDescriptor(p, 'value'))) p = Object.getPrototypeOf(p); " +
            $"i.focus(); if (desc && desc.set) desc.set.call(i, '{text}'); else i.value = '{text}'; i.dispatchEvent(new Event('input', {{ bubbles: true }})); i.dispatchEvent(new Event('change', {{ bubbles: true }})); " +
            "setTimeout(function () { var e = new KeyboardEvent('keydown', { key: 'Enter', keyCode: 13, which: 13, bubbles: true }); if (e.keyCode !== 13) Object.defineProperty(e, 'keyCode', { value: 13 }); i.dispatchEvent(e); }, 200); });");

        private IEnumerator UsePlacementBar(SignBuilderUISystem ui, SignPlacementToolSystem tool)
        {
            string Value(string label) => (string)Report(ui)["values"]?[label];
            IEnumerator Bar(string name)
            {
                yield return new WaitForSecondsRealtime(1.2f);
                SpikeReport.Screenshot($"panels_{name}.png");
                yield return Ask(ui, kBar, "panels." + name);
                Check($"panels.{name}.layout", (bool?)Report(ui)["open"] == true && (string)Report(ui)["bad"] == "" && (bool?)Report(ui)["onScreen"] == true, "the bar on screen, nothing cut off or overlapping");
                Check($"panels.{name}.status", ui.Status == "", "no instructions over the bar");
            }
            foreach (var (template, button, name) in new[] { ("marker-assembly", "Roadside", "roadside"), ("services-blue", "Prop", "prop"), ("guide-exit-tab", "Gantry", "gantry") })
            {
                ui.SetEditorOpen(true);
                ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { Template(template) } }, "new");
                yield return new WaitForSecondsRealtime(2f);
                Run(ClickText + $"clickText('{button}');");
                yield return Bar(name);
                if (name == "roadside")
                {
                    TypeInBar("Sign bottom", "3.4");
                    yield return new WaitForSecondsRealtime(0.8f);
                    TypeInBar("From road", "4,5");
                    yield return new WaitForSecondsRealtime(0.8f);
                    TypeInBar("Size", "120");
                    yield return Bar("typed");
                    var info = JObject.Parse(tool.PlacementInfo);
                    SpikeReport.Set("panels.typed.tool", info.ToString(Newtonsoft.Json.Formatting.None));
                    Check("panels.typed", math.abs((float)info["bottom"] - 3.4f) < 0.01f && math.abs((float)info["gap"] - 4.5f) < 0.01f && math.abs((float)info["scale"] - 1.2f) < 0.01f
                        && Value("Sign bottom") == "3.4" && Value("From road") == "4.5" && Value("Size") == "120", "typed numbers reach the tool and show in the bar");
                    TypeInBar("Sign bottom", "-9");
                    yield return new WaitForSecondsRealtime(0.8f);
                    yield return Ask(ui, kBar, "panels.lowest");
                    Check("panels.lowest", Value("Sign bottom") == "0.2", "a number past the limit stops at it");
                    // The mouse wheel's way of changing it shows in the bar too.
                    tool.Adjust("up");
                    yield return new WaitForSecondsRealtime(0.5f);
                    yield return Ask(ui, kBar, "panels.wheel");
                    Check("panels.wheel", Value("Sign bottom") == "0.45", "a step from the mouse wheel shows in the bar");
                    Run(ClickText + "clickText('On');");
                }
                if (name != "prop")
                {
                    Run("var f = document.querySelector('[data-sb-place=\"free\"]'); f.dispatchEvent(new MouseEvent('click', { bubbles: true }));");
                    yield return new WaitForSecondsRealtime(0.5f);
                    TypeInBar("Turn", "45");
                    yield return Bar(name + "_free");
                    var info = JObject.Parse(tool.PlacementInfo);
                    Check($"panels.{name}.free", (bool)info["free"] && (float)info["angle"] == 45f && Value("From road") == null && Value("Posts from road") == null && (name == "gantry" || (bool)info["lights"]), "placed freely, turned 45 degrees");
                }
                Run(ClickText + "clickText('Edit sign');");
                yield return new WaitForSecondsRealtime(1f);
                yield return Ask(ui, "return { designer: document.body.textContent.indexOf('Place as') >= 0 };", $"panels.{name}.back");
                Check($"panels.{name}.edit", ui.ToolMode == "off" && (bool?)Report(ui)["designer"] == true, "Edit sign goes back to the designer");
            }
            ui.SetEditorOpen(false);
            yield return new WaitForSecondsRealtime(1f);
        }

        private IEnumerator UseInfoPanel(SignBuilderUISystem ui, SignPlacementToolSystem tool, List<(Entity edge, float t)> spots)
        {
            var info = World.DefaultGameObjectInjectionWorld.GetOrCreateSystemManaged<Game.UI.InGame.SelectedInfoUISystem>();
            var lit = Options("ground", "single");
            lit.Lights = true;
            var cases = new (string name, List<JObject> designs, LayoutOptions options)[]
            {
                ("roadside", new List<JObject> { Template("marker-assembly") }, lit),
                ("gantry", new List<JObject> { Template("guide-exit-tab"), Template("guide-exit-only") }, Options("doubleTruss", "span")),
            };
            for (var i = 0; i < cases.Length; i++)
            {
                var (name, designs, options) = cases[i];
                yield return PlaceAndWait(() => tool.PlaceForTest(spots[i].edge, spots[i].t, designs, options));
                var entity = InstancesOf(SignPlacementToolSystem.LastPlaced.PrefabName).FirstOrDefault();
                tool.Deactivate();
                LookAt(entity);
                info.SetSelection(entity);
                yield return new WaitForSecondsRealtime(2.5f);
                SpikeReport.Screenshot($"panels_info_{name}.png");
                yield return Ask(ui, "var p = document.querySelector('[data-sb-info]'); if (!p) return { open: false }; var b = p.getBoundingClientRect(), bad = 0; " +
                    "Array.prototype.slice.call(p.querySelectorAll('button')).forEach(function (e) { var r = e.getBoundingClientRect(); if (r.left < b.left || r.right > b.right || r.bottom > b.bottom) bad++; }); " +
                    "return { open: true, text: p.textContent, buttons: p.querySelectorAll('button').length, bad: bad, width: Math.round(b.right - b.left), picture: !!p.querySelector('.sb-sign') };", "panels.info." + name);
                var text = (string)Report(ui)["text"] ?? "";
                Check($"panels.info.{name}.shown", (int?)Report(ui)["buttons"] == 3 && (int?)Report(ui)["bad"] == 0 && (bool?)Report(ui)["picture"] == true
                    && text.Contains(name == "gantry" ? "2 signs, lights off" : "1 sign, lights on"), "the sign's picture, facts and three buttons");
                // Move, from its button: the bar shows this sign (or how many), and says it moves.
                Run("var p = document.querySelector('[data-sb-info]'); var b = p.querySelectorAll('button')[1]; b.dispatchEvent(new MouseEvent('click', { bubbles: true }));");
                yield return new WaitForSecondsRealtime(2f);
                SpikeReport.Screenshot($"panels_move_{name}.png");
                yield return Ask(ui, kBar, "panels.move." + name);
                text = (string)Report(ui)["text"] ?? "";
                Check($"panels.move.{name}", tool.IsReplacing && text.Contains(name == "gantry" ? "Move gantry2 signs" : "Move roadside sign") && text.Contains("Edit sign") == (name != "gantry"), "Move opens the bar with the sign being moved");
                tool.Deactivate();
                ui.SetEditorOpen(false);
                yield return new WaitForSecondsRealtime(0.5f);
                m_Runtime.Delete(entity);
                yield return new WaitForSecondsRealtime(0.5f);
            }
        }

        /// <summary>A plate picked before (Texas, in the shield test) is offered first the next time.</summary>
        private IEnumerator RecentPicks(SignBuilderUISystem ui)
        {
            ui.SetEditorOpen(true);
            yield return new WaitForSecondsRealtime(1f);
            ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { ShieldDesign("us", new[] { "US:CA", "I" }, "RECENT", 8) } }, "new");
            yield return new WaitForSecondsRealtime(2.5f);
            yield return SelectPart(ui, "1.0", "panels.recent.select");
            ClickRoute();
            yield return new WaitForSecondsRealtime(1.5f);
            SpikeReport.Screenshot("panels_recent_shields.png");
            const string picker = "var p = document.querySelector('[data-sb-picker]'); if (!p) return { open: false }; var b = p.getBoundingClientRect(), r = p.querySelector('[data-sb-recent]'); " +
                "var cut = Array.prototype.slice.call(p.querySelectorAll('[class*=\"pickerCell\"]')).filter(function (c) { return c.getBoundingClientRect().right > b.right; }).length; " +
                "return { open: true, recent: r ? r.textContent : '', cut: cut, onScreen: b.top >= 0 && b.bottom <= window.innerHeight, w: Math.round(b.right - b.left), h: Math.round(b.bottom - b.top) };";
            yield return Ask(ui, picker, "panels.recent.shields");
            Check("panels.recent", ((string)Report(ui)["recent"] ?? "").Contains("Texas") && (int?)Report(ui)["cut"] == 0 && (bool?)Report(ui)["onScreen"] == true, "the plate picked before is offered first");
            ui.SetEditorOpen(false);
            yield return new WaitForSecondsRealtime(0.5f);
        }
    }
}
