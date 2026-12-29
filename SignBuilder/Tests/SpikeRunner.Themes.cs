using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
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
        // Every theme this mode makes; nothing without this prefix is ever touched.
        private const string kThemePrefix = "sbtest-";
        private const string kBlankTheme = kThemePrefix + "blank";
        private const string kCopyTheme = kThemePrefix + "copy";

        /// <summary>
        /// Mode "theme-e2e": the theme builder through its real UI bindings. A blank theme gets a font and plate artwork of
        /// its own, a color and a template, is saved, reopened and used; its artwork is then replaced, which the preview and
        /// new signs must show without a restart. A copy of the US theme is made, and everything is deleted. A few minutes.
        /// </summary>
        private IEnumerator RunThemesE2E()
        {
            yield return WaitForGame();
            yield return new WaitForSecondsRealtime(5f);
            m_Runtime = new RuntimePrefabs();
            var world = World.DefaultGameObjectInjectionWorld;
            var ui = world.GetOrCreateSystemManaged<SignBuilderUISystem>();
            var tool = world.GetOrCreateSystemManaged<SignPlacementToolSystem>();
            CleanTestThemes();
            ui.SetEditorOpen(true);
            yield return new WaitForSecondsRealtime(3f);
            SpikeReport.Screenshot("theme_designer.png");
            // The game's whole UI goes down when another mod's UI fails while loading; nothing below can work then.
            yield return Ask(ui, "return { designer: !!window.__signBuilderDesign };", "theme.ui");
            if ((bool?)Report(ui)["designer"] != true)
            {
                Check("theme.ui", false, "the designer did not open: see UI.log and Modding.log; no theme test was run");
                RestoreContinueTarget();
                Finish();
                yield break;
            }
            yield return Test("theme.blank", TestThemeBlank(ui));
            yield return Test("theme.use", TestThemeUse(ui, tool));
            yield return Test("theme.copy", TestThemeCopy(ui));
            yield return Test("theme.delete", TestThemeDelete(ui));
            CleanTestThemes();
            ui.SetEditorOpen(false);
            SpikeReport.Set("theme.textureErrors", CountLogLines("Texture creation failed"));
            RestoreContinueTarget();
            Finish();
        }

        private static void CleanTestThemes()
        {
            foreach (var root in new[] { Themes.UserThemesDir, Path.Combine(SignBuilderRuntime.DataDir, "DeletedThemes") })
            {
                if (!Directory.Exists(root)) continue;
                foreach (var dir in Directory.GetDirectories(root, kThemePrefix + "*")) Directory.Delete(dir, true);
            }
        }

        /// <summary>The last answer of <see cref="Ask"/>; empty when the page did not answer or failed.</summary>
        private static JObject Report(SignBuilderUISystem ui)
        {
            try { return JObject.Parse(ui.TestReport ?? "{}"); }
            catch (Newtonsoft.Json.JsonException) { return new JObject(); }
        }

        private static void Check(string name, bool passed, string expected) =>
            SpikeReport.Set($"{name}.check", passed ? "passed" : "FAILED: " + expected);

        private static string ThemeDir(string id) => Path.Combine(Themes.UserThemesDir, id);
        private static JObject ThemeJson(string id) => JObject.Parse(File.ReadAllText(Path.Combine(ThemeDir(id), "theme.json")));
        private static void Trigger(string name, string argument) => Run($"engine.trigger('SignBuilder.{name}', {Newtonsoft.Json.JsonConvert.ToString(argument)});");
        private static void WriteArtwork(string color) => File.WriteAllText(Path.Combine(ThemeDir(kBlankTheme), "shields", "round.svg"),
            $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 100 100\"><circle cx=\"50\" cy=\"50\" r=\"48\" fill=\"{color}\"/></svg>");

        private const string BuilderState = "var t = window.__signBuilderTheme; return t ? { open: true, id: t.draft.id, plates: Object.keys(t.draft.def.shields || {}).length, " +
            "fonts: (t.draft.def.fonts || []).map(function (f) { return f.family; }), templates: t.draft.templates.length, issues: t.issues.map(function (i) { return i.text; }) } : { open: false };";

        private IEnumerator TestThemeBlank(SignBuilderUISystem ui)
        {
            // The dialog the player sees.
            Run(ClickText + "clickText('New theme');");
            yield return new WaitForSecondsRealtime(1.5f);
            SpikeReport.Screenshot("theme_new.png");
            yield return new WaitForSecondsRealtime(0.5f);
            Trigger("createTheme", new JObject { ["id"] = kBlankTheme, ["name"] = "Test blank" }.ToString());
            yield return new WaitForSecondsRealtime(2f);
            yield return Ask(ui, BuilderState, "theme.blank.opened");
            // Files dropped in the folder while the builder is open.
            WriteArtwork("#cc0000");
            var font = Directory.GetFiles(Path.Combine(SignBuilderRuntime.ResourcesDir, "Themes"), "D-DIN-Bold.ttf", SearchOption.AllDirectories).FirstOrDefault();
            if (font != null) File.Copy(font, Path.Combine(ThemeDir(kBlankTheme), "fonts", "TestFont.ttf"), true);
            yield return new WaitForSecondsRealtime(3f);
            var files = ThemeFiles.Files(ThemeDir(kBlankTheme));
            SpikeReport.Set("theme.blank.files", files.ToString(Newtonsoft.Json.Formatting.None));
            var metrics = (files["fonts"] as JArray)?.OfType<JObject>().FirstOrDefault();
            Run("var t = window.__signBuilderTheme; t.editDef(function (d) { " +
                "d.schemes['color-1'] = { bg: '#7a1f6b', fg: '#ffffff', label: 'Test purple' }; d.defaults.scheme = 'color-1'; d.testUnknownKey = { kept: 1 }; " +
                $"d.fonts.push({{ family: 'SbTestFont', label: 'Test font', file: 'fonts/TestFont.ttf', scale: {Number(metrics, "scale", 1.4)}, offset: {Number(metrics, "offset", 0)} }}); d.defaults.font = 'SbTestFont'; " +
                "d.shields['plate-1'] = { label: 'Round', shape: 'img', img: 'shields/round.svg', aspect: 1, num: 0.5, top: 0.25, fg: '#ffffff', 'default': '7' }; });");
            yield return new WaitForSecondsRealtime(1f);
            Run("window.__signBuilderTheme.edit(function (d) { return Object.assign({}, d, { templates: d.templates.concat([{ name: 'Test sign', changed: true, design: " +
                ThemeDesign().ToString(Newtonsoft.Json.Formatting.None) + " }]) }); });");
            foreach (var section in new[] { "general", "colors", "fonts", "sizes", "plates", "symbols", "presets", "templates" })
            {
                Run($"window.__signBuilderTheme.section('{section}');" + (section == "plates" ? "window.__signBuilderTheme.plate({ key: 'plate-1', layer: 'base' });" : ""));
                yield return new WaitForSecondsRealtime(1.5f);
                SpikeReport.Screenshot($"theme_page_{section}.png");
                yield return new WaitForSecondsRealtime(0.5f);
            }
            yield return Ask(ui, BuilderState, "theme.blank.edited");
            Check("theme.blank.edited", (bool?)Report(ui)["open"] == true && (int?)Report(ui)["templates"] == 1, "the builder open with the added template");
            Run("window.__signBuilderTheme.save();");
            yield return new WaitForSecondsRealtime(2f);
            var saved = ThemeJson(kBlankTheme);
            SpikeReport.Set("theme.blank.saved", $"plate={saved["shields"]?["plate-1"] != null} color={saved["schemes"]?["color-1"] != null} unknownKept={(int?)saved["testUnknownKey"]?["kept"] == 1} " +
                $"backup={File.Exists(Path.Combine(ThemeDir(kBlankTheme), "theme.json.bak"))} templates={Directory.GetFiles(Path.Combine(ThemeDir(kBlankTheme), "templates"), "*.json").Length}");
            Check("theme.blank.saved", saved["shields"]?["plate-1"] != null && saved["schemes"]?["color-1"] != null && (int?)saved["testUnknownKey"]?["kept"] == 1 &&
                Directory.GetFiles(Path.Combine(ThemeDir(kBlankTheme), "templates"), "*.json").Length == 1, "the plate, color, unknown key and one template on disk");
            Run("engine.trigger('SignBuilder.closeTheme');");
            yield return new WaitForSecondsRealtime(1f);
            yield return Ask(ui, BuilderState, "theme.blank.closed");
            Trigger("editTheme", kBlankTheme);
            yield return new WaitForSecondsRealtime(2f);
            yield return Ask(ui, BuilderState, "theme.blank.reopened");
            Check("theme.blank.reopened", (string)Report(ui)["id"] == kBlankTheme && (int?)Report(ui)["templates"] == 1 &&
                (Report(ui)["fonts"] as JArray)?.Any(f => (string)f == "SbTestFont") == true, "the saved theme with its font and template");
        }

        private static string Number(JObject font, string key, double fallback) =>
            ((double?)font?[key] ?? fallback).ToString(System.Globalization.CultureInfo.InvariantCulture);

        private static JObject ThemeDesign() => new JObject
        {
            ["formatVersion"] = 2, ["theme"] = kBlankTheme, ["scheme"] = "color-1",
            ["items"] = new JArray(
                new JObject { ["type"] = "shield", ["network"] = "plate-1", ["number"] = "42", ["height"] = 40 },
                new JObject { ["type"] = "text", ["text"] = "Own theme", ["height"] = 16 }),
        };

        private IEnumerator TestThemeUse(SignBuilderUISystem ui, SignPlacementToolSystem tool)
        {
            // "Use": back in the designer with the theme picked.
            Run("window.__signBuilderTheme.use();");
            yield return new WaitForSecondsRealtime(2f);
            SpikeReport.Screenshot("theme_used.png");
            yield return Ask(ui, "var d = window.__signBuilderDesign; return { theme: d && d.theme, scheme: d && d.scheme, builder: !!window.__signBuilderTheme };", "theme.use.designer");
            Check("theme.use.designer", (string)Report(ui)["theme"] == kBlankTheme && (bool?)Report(ui)["builder"] == false, "the designer in the new theme");
            var em = World.DefaultGameObjectInjectionWorld.EntityManager;
            var near = (float3)(CameraController()?.pivot ?? Camera.main.transform.position);
            var spots = HighwaySpots(em, near, 2);
            if (spots.Count == 0) { SpikeReport.Set("theme.place", "no highway"); yield break; }
            // Red artwork, then blue: the second preview and the second sign must be blue.
            string artwork = null;
            foreach (var (name, color) in new[] { ("red", "#cc0000"), ("blue", "#0033cc") })
            {
                WriteArtwork(color);
                ui.SetEditorOpen(true);
                yield return new WaitForSecondsRealtime(1f);
                ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { ThemeDesign() } }, "new");
                yield return new WaitForSecondsRealtime(3f);
                SpikeReport.Screenshot($"theme_preview_{name}.png");
                var shown = (string)Themes.All.FirstOrDefault(t => t.Id == kBlankTheme)?.Def?["shields"]?["plate-1"]?["img"];
                SpikeReport.Set($"theme.artwork.{name}", shown);
                Check($"theme.artwork.{name}", shown != null && shown != artwork, "an artwork address of its own for this version of the file");
                artwork = shown;
                yield return new WaitForSecondsRealtime(0.5f);
                ui.SetEditorOpen(false);
                var spot = spots[name == "red" ? 0 : spots.Count - 1];
                var t0 = spots.Count > 1 || name == "red" ? spot.t : math.clamp(spot.t + 0.25f, 0.05f, 0.95f);
                yield return PlaceAndWait(() => tool.PlaceForTest(spot.edge, t0, new List<JObject> { ThemeDesign() }, Options("doubleTruss", "single")));
                SpikeReport.Set($"theme.place.{name}", Describe(SignPlacementToolSystem.LastPlaced));
                yield return Shoot(SignPlacementToolSystem.LastPlaced, $"theme_placed_{name}.png", 10f, 25f);
            }
        }

        private IEnumerator TestThemeCopy(SignBuilderUISystem ui)
        {
            ui.SetEditorOpen(true);
            yield return new WaitForSecondsRealtime(1f);
            Trigger("createTheme", new JObject { ["id"] = kCopyTheme, ["name"] = "Test copy", ["from"] = "us" }.ToString());
            yield return new WaitForSecondsRealtime(3f);
            yield return Ask(ui, BuilderState, "theme.copy.opened");
            Check("theme.copy.opened", (string)Report(ui)["id"] == kCopyTheme && (int?)Report(ui)["plates"] > 1, "the builder with the copied plates");
            Run("window.__signBuilderTheme.section('plates');");
            yield return new WaitForSecondsRealtime(3f);
            SpikeReport.Screenshot("theme_copy_plates.png");
            yield return new WaitForSecondsRealtime(0.5f);
            SpikeReport.Set("theme.builtInRefused", Refuses(() => ThemeFiles.Draft("us")));
            Run("engine.trigger('SignBuilder.closeTheme');");
            yield return new WaitForSecondsRealtime(1f);
        }

        private static string Refuses(Action action)
        {
            try { action(); return "NOT REFUSED"; }
            catch (ThemeException e) { return "refused: " + e.Message; }
        }

        private IEnumerator TestThemeDelete(SignBuilderUISystem ui)
        {
            // The designer still holds a sign of the theme: it must move to the US theme.
            ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { ThemeDesign() } }, "new");
            yield return new WaitForSecondsRealtime(1.5f);
            // One per frame at least: the page sees only a binding's last value of a frame.
            Trigger("deleteTheme", kBlankTheme);
            yield return new WaitForSecondsRealtime(1.5f);
            Trigger("deleteTheme", kCopyTheme);
            yield return new WaitForSecondsRealtime(2f);
            var kept = Path.Combine(SignBuilderRuntime.DataDir, "DeletedThemes");
            SpikeReport.Set("theme.delete.files", $"left={Directory.GetDirectories(Themes.UserThemesDir, kThemePrefix + "*").Length} kept={(Directory.Exists(kept) ? Directory.GetDirectories(kept, kThemePrefix + "*").Length : 0)} " +
                $"listed={Themes.All.Count(t => t.Id.StartsWith(kThemePrefix))}");
            yield return Ask(ui, "var d = window.__signBuilderDesign; return { theme: d && d.theme, scheme: d && d.scheme };", "theme.delete.designer");
            Check("theme.delete.designer", (string)Report(ui)["theme"] == "us", "the open sign moved to the US theme");
            Check("theme.delete.files", !Directory.GetDirectories(Themes.UserThemesDir, kThemePrefix + "*").Any() && !Themes.All.Any(t => t.Id.StartsWith(kThemePrefix)), "no test theme left");
            SpikeReport.Screenshot("theme_deleted.png");
            yield return new WaitForSecondsRealtime(0.5f);
        }
    }
}
