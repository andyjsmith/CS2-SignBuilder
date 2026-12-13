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
        /// <summary>
        /// Mode "shields-e2e": the US state, Canadian provincial and Australian route shields (theme plates with a "group"). The
        /// designer's shield picker (Routes, States, Provinces, search) with a state picked, and every grouped plate baked onto
        /// gantries with two- and three-digit numbers. A few minutes.
        /// </summary>
        private IEnumerator RunShieldsE2E()
        {
            yield return WaitForGame();
            yield return new WaitForSecondsRealtime(5f);
            m_Runtime = new RuntimePrefabs();
            var world = World.DefaultGameObjectInjectionWorld;
            var ui = world.GetOrCreateSystemManaged<SignBuilderUISystem>();
            var tool = world.GetOrCreateSystemManaged<SignPlacementToolSystem>();
            yield return Test("shields.themes", TestShieldThemes());
            yield return Test("shields.designer", TestShieldDesigner(ui));
            yield return Test("shields.place", TestShieldPlace(tool));
            ui.SetEditorOpen(false);
            RestoreContinueTarget();
            Finish();
        }

        // The theme's grouped plates (the state or province list), in theme order.
        private static List<string> GroupedShields(string theme)
        {
            var def = Themes.All.FirstOrDefault(t => t.Id == theme)?.Def;
            return (def?["shields"] as JObject)?.Properties().Where(p => p.Value["group"] != null).Select(p => p.Name).ToList() ?? new List<string>();
        }

        private IEnumerator TestShieldThemes()
        {
            foreach (var theme in new[] { "us", "ca", "au" })
            {
                var def = Themes.All.FirstOrDefault(t => t.Id == theme)?.Def;
                var shields = def?["shields"] as JObject;
                var grouped = GroupedShields(theme);
                SpikeReport.Set($"shields.theme.{theme}", $"plates={shields?.Count ?? 0} grouped={grouped.Count} groups={string.Join(",", grouped.Select(n => (string)shields[n]["group"]).Distinct())}");
            }
            yield break;
        }

        private static JObject ShieldDesign(string theme, IEnumerable<string> networks, string heading, int perRow)
        {
            var rows = new JArray();
            var list = networks.ToList();
            for (var i = 0; i < list.Count; i += perRow)
            {
                var row = new JArray();
                for (var j = i; j < math.min(i + perRow, list.Count); j++)
                    row.Add(new JObject { ["type"] = "shield", ["network"] = list[j], ["number"] = j % 2 == 0 ? "12" : "345", ["height"] = 24 });
                rows.Add(new JObject { ["type"] = "row", ["items"] = row });
            }
            rows.Insert(0, new JObject { ["type"] = "text", ["text"] = heading });
            return new JObject { ["formatVersion"] = 2, ["theme"] = theme, ["scheme"] = "green", ["align"] = "center", ["items"] = rows };
        }

        // Selects the part at <path>: the designer's test hook, or (when the hook is missing) a click on its row in the
        // Parts list. Reports which one worked.
        private IEnumerator SelectPart(SignBuilderUISystem ui, string path, string key)
        {
            yield return Ask(ui, "return { hook: typeof window.__signBuilderSelect };", key + ".hook");
            Run($"if (window.__signBuilderSelect) window.__signBuilderSelect('{path}'); else {{ var r = document.querySelector(\"[data-part-path='{path}']\"); " +
                "if (r) { var b = r.getBoundingClientRect(); r.dispatchEvent(new MouseEvent('mousedown', { bubbles: true, clientX: b.left + 5, clientY: b.top + 5 })); " +
                "document.dispatchEvent(new MouseEvent('mouseup', { bubbles: true, clientX: b.left + 5, clientY: b.top + 5 })); } }");
            yield return new WaitForSecondsRealtime(1.5f);
            yield return Ask(ui, $"var r = document.querySelector(\"[data-part-path='{path}']\"); return {{ row: !!r, rowClass: r ? r.className : '', route: document.body.textContent.indexOf('Number') >= 0 }};", key + ".selected");
        }

        // Clicks the Route button (opens the shield picker), or the picker cell titled <title>.
        private static void ClickRoute(string label) => Run("var b = Array.prototype.slice.call(document.querySelectorAll('div')).filter(function (d) { return d.textContent === '" + label +
            "' && d.children.length === 0; })[0]; if (b) b.parentElement.dispatchEvent(new MouseEvent('click', { bubbles: true }));");
        private static void ClickTitle(string title) => Run($"var c = document.querySelector('[title=\"{title}\"]'); if (c) c.dispatchEvent(new MouseEvent('click', {{ bubbles: true }}));");
        private const string PickerDialog = "var t0 = Array.prototype.slice.call(document.querySelectorAll('div')).filter(function (e) { return e.textContent === 'Choose a route shield' && e.children.length === 0; })[0]; " +
            "var d = t0 && t0.parentElement && t0.parentElement.parentElement; ";
        private const string PickerState = "var t = document.body.textContent; var cats = Array.prototype.slice.call(document.querySelectorAll('div')).filter(function (d) { return d.children.length === 0; }).map(function (d) { return d.textContent; }); " +
            "return { open: t.indexOf('Choose a route shield') >= 0, routes: cats.indexOf('Routes') >= 0, states: cats.indexOf('States') >= 0, provinces: cats.indexOf('Provinces') >= 0, " +
            "cells: document.querySelectorAll('img[src*=\"shields/states/\"]').length };";

        private IEnumerator TestShieldDesigner(SignBuilderUISystem ui)
        {
            ui.SetEditorOpen(true);
            yield return new WaitForSecondsRealtime(2f);
            var us = ShieldDesign("us", new[] { "US:CA", "I", "STATE" }, "STATES", 8);
            ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { us } }, "new");
            yield return new WaitForSecondsRealtime(3f);
            // California: the Route button shows it; it opens the picker at the States category.
            yield return SelectPart(ui, "1.0", "shields.designer.selectState");
            SpikeReport.Screenshot("shields_designer_state.png");
            yield return Ask(ui, "var t = document.body.textContent; return { routeButton: t.indexOf('California') >= 0, picker: t.indexOf('Choose a route shield') >= 0 };", "shields.designer.state");
            ClickRoute("California");
            yield return new WaitForSecondsRealtime(1.5f);
            SpikeReport.Screenshot("shields_picker_states.png");
            yield return Ask(ui, PickerState, "shields.picker.states");
            // Pick Texas in the picker.
            ClickTitle("Texas");
            yield return new WaitForSecondsRealtime(1.5f);
            yield return Ask(ui, "return { network: window.__signBuilderDesign ? window.__signBuilderDesign.items[1].items[0].network : 'no hook', open: document.body.textContent.indexOf('Choose a route shield') >= 0, " +
                "button: document.body.textContent.indexOf('Texas') >= 0 };", "shields.picker.pickedTexas");
            // The Interstate plate: the picker opens at Routes; search finds a state.
            yield return SelectPart(ui, "1.1", "shields.designer.selectInterstate");
            ClickRoute("Interstate");
            yield return new WaitForSecondsRealtime(1.5f);
            SpikeReport.Screenshot("shields_picker_routes.png");
            yield return Ask(ui, PickerState, "shields.picker.routes");
            // The picker's own search box and close button (inside the dialog titled "Choose a route shield").
            // The game's text box may be a textarea; React reads the value through the element's own setter.
            yield return Ask(ui, PickerDialog + "var i = d && d.querySelector('input, textarea'); " +
                "if (i) { var p = Object.getPrototypeOf(i), desc = null; while (p && !(desc = Object.getOwnPropertyDescriptor(p, 'value'))) p = Object.getPrototypeOf(p); " +
                "if (desc && desc.set) desc.set.call(i, 'caro'); else i.value = 'caro'; i.dispatchEvent(new Event('input', { bubbles: true })); i.dispatchEvent(new Event('change', { bubbles: true })); } " +
                "return { dialog: !!d, tag: i ? i.tagName : 'none', value: i ? i.value : '' };", "shields.picker.searchBox");
            yield return new WaitForSecondsRealtime(1.5f);
            SpikeReport.Screenshot("shields_picker_search.png");
            yield return Ask(ui, "return { north: !!document.querySelector('[title=\"North Carolina\"]'), south: !!document.querySelector('[title=\"South Carolina\"]'), " +
                "cells: document.querySelectorAll('img[src*=\"shields/states/\"]').length };", "shields.picker.search");
            Run(PickerDialog + "var s = d && d.querySelector('[title=\"Close\"]'); if (s) s.dispatchEvent(new MouseEvent('click', { bubbles: true }));");
            yield return Ask(ui, "return { open: document.body.textContent.indexOf('Choose a route shield') >= 0 };", "shields.picker.closed");
            yield return new WaitForSecondsRealtime(1f);
            // Canada: British Columbia, the picker at Provinces.
            var ca = ShieldDesign("ca", new[] { "CA:BC", "ON" }, "PROVINCES", 8);
            ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { ca } }, "new");
            yield return new WaitForSecondsRealtime(3f);
            yield return SelectPart(ui, "1.0", "shields.designer.selectProvince");
            ClickRoute("British Columbia");
            yield return new WaitForSecondsRealtime(1.5f);
            SpikeReport.Screenshot("shields_picker_provinces.png");
            yield return Ask(ui, PickerState, "shields.picker.provinces");
            ui.SetEditorOpen(false);
            yield return new WaitForSecondsRealtime(1f);
        }

        private IEnumerator TestShieldPlace(SignPlacementToolSystem tool)
        {
            var em = World.DefaultGameObjectInjectionWorld.EntityManager;
            var near = (float3)(CameraController()?.pivot ?? Camera.main.transform.position);
            var spots = HighwaySpots(em, near, 3);
            if (spots.Count == 0) { SpikeReport.Set("shields.place", "no highway"); yield break; }
            var states = GroupedShields("us");
            var provinces = GroupedShields("ca");
            var half = (states.Count + 1) / 2;
            var signs = new[]
            {
                ("us1", ShieldDesign("us", states.Take(half), "STATES A-M", 10)),
                ("us2", ShieldDesign("us", states.Skip(half), "STATES N-W", 10)),
                ("ca", ShieldDesign("ca", new[] { "ON", "TCH" }.Concat(provinces), "PROVINCES", 7)),
                // The Australian artwork and text plates, main ones included.
                ("au", ShieldDesign("au", new[] { "M", "C", "R", "ALT", "STATE", "METROAD", "TOURIST" }.Concat(GroupedShields("au")), "AUSTRALIA", 7)),
            };
            for (var i = 0; i < signs.Length; i++)
            {
                var spot = spots[i % spots.Count];
                var t = spots.Count > i ? spot.t : math.clamp(spot.t + 0.25f * i, 0.05f, 0.95f);
                yield return PlaceAndWait(() => tool.PlaceForTest(spot.edge, t, new List<JObject> { signs[i].Item2 }, Options("doubleTruss", "full")));
                SpikeReport.Set($"shields.place.{signs[i].Item1}", Describe(SignPlacementToolSystem.LastPlaced));
                yield return Shoot(SignPlacementToolSystem.LastPlaced, $"shields_{signs[i].Item1}.png", 10f, 30f);
            }
            SpikeReport.Set("shields.place.batchErrors", CountLogLines("Error when initializing batch"));
            SpikeReport.Set("shields.place.textureErrors", CountLogLines("Texture creation failed"));
        }
    }
}
