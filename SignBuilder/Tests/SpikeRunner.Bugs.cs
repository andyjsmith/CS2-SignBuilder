using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Game.Common;
using Game.Prefabs;
using Newtonsoft.Json.Linq;
using SignBuilder.Assemblies;
using SignBuilder.Core;
using SignBuilder.Rendering;
using SignBuilder.Systems;
using SignBuilder.Tools;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace SignBuilder.Tests
{
    internal sealed partial class SpikeRunner
    {
        private const string kBugsSave = "SignBuilder_Bugs";
        private const string kBugsTheme = kThemePrefix + "gone";
        private const string kBugsPurple = "#7a1f6b";
        private static string BugsFile => Path.Combine(SignBuilderRuntime.DataDir, "bugs_sign.txt");

        /// <summary>
        /// Mode "bugs-e2e": one check per bug (editing a moved sign, saving twice, closing while saving, failed renders,
        /// LED characters), then a save "SignBuilder_Bugs" with a sign in a theme of its own. scripts/run-bugs.sh then
        /// damages or removes the library and the theme, and boots into it with "bugsload", which reports how the sign came back.
        /// </summary>
        private IEnumerator RunBugsE2E()
        {
            yield return WaitForGame();
            yield return new WaitForSecondsRealtime(5f);
            m_Runtime = new RuntimePrefabs();
            var world = World.DefaultGameObjectInjectionWorld;
            var ui = world.GetOrCreateSystemManaged<SignBuilderUISystem>();
            var tool = world.GetOrCreateSystemManaged<SignPlacementToolSystem>();
            CleanTestThemes();
            var near = (float3)(CameraController()?.pivot ?? Camera.main.transform.position);
            var spots = HighwaySpots(world.EntityManager, near, 7);
            SpikeReport.Set("bugs.spots", spots.Count);
            // "bugsave-e2e" does only these. Before the failed renders: those can leave the renderer unusable.
            yield return Test("bugs.led", BugLed());
            if (spots.Count >= 7) yield return Test("bugs.themeSave", BugThemeSave(tool, spots[6]));
            if (spots.Count >= 7 && m_Mode == "bugs-e2e")
            {
                yield return Test("bugs.moved.roadside", BugMovedRoadside(ui, tool, spots[0]));
                yield return Test("bugs.moved.gantry", BugMovedGantry(ui, tool, spots[1]));
                yield return Test("bugs.saveTwice", BugSave(ui, tool, spots[2], "saveTwice"));
                yield return Test("bugs.saveClose", BugSave(ui, tool, spots[3], "saveClose"));
                yield return Test("bugs.buildTwice", BugBuildTwice(ui, tool, spots[4]));
                yield return Test("bugs.renderFails", BugRenderFails(ui, tool, spots[5]));
            }
            if (m_Mode == "bugs-e2e") yield return Test("bugs.rendererRestart", BugRendererRestart());
            ui.SetEditorOpen(false);
            RestoreContinueTarget();
            Finish();
        }

        private static int s_BugSign;
        /// <summary>
        /// A roadside sign no other test drew, so its face is not cached. All are as wide: a roadside sign keeps its near
        /// edge in place, so one of another width has its middle elsewhere.
        /// </summary>
        private static JObject BugSign(string scheme = "green") => new JObject
        {
            ["formatVersion"] = 2, ["theme"] = "us", ["scheme"] = scheme, ["minWidth"] = 240,
            ["items"] = new JArray(new JObject { ["type"] = "text", ["text"] = $"Bug {++s_BugSign} {DateTime.UtcNow.Ticks % 100000}", ["height"] = 16 }),
        };

        /// <summary>Every Sign Builder object within <paramref name="radius"/> meters.</summary>
        private static List<Entity> SignsNear(float3 position, float radius)
        {
            var em = World.DefaultGameObjectInjectionWorld.EntityManager;
            var prefabs = World.DefaultGameObjectInjectionWorld.GetOrCreateSystemManaged<PrefabSystem>();
            using var query = em.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Objects.Object>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[] { ComponentType.ReadOnly<Game.Tools.Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using var entities = query.ToEntityArray(Allocator.Temp);
            return entities.Where(e => math.distance(em.GetComponentData<Game.Objects.Transform>(e).m_Position, position) < radius)
                .Where(e => (AssemblySaveSystem.PrefabNameOf(em, prefabs, em.GetComponentData<PrefabRef>(e).m_Prefab) ?? "").StartsWith("SignBuilder_A_")).ToList();
        }

        private static Game.Objects.Transform At(Entity e) => World.DefaultGameObjectInjectionWorld.EntityManager.GetComponentData<Game.Objects.Transform>(e);
        private static void Bug(string name, bool fine, string measured) => SpikeReport.Set($"bugs.{name}.result", (fine ? "FINE: " : "BUG: ") + measured);

        /// <summary>Moves and turns a sign the way Move It does.</summary>
        private static Game.Objects.Transform MoveSign(Entity e, float3 by, float degrees)
        {
            var em = World.DefaultGameObjectInjectionWorld.EntityManager;
            var t = At(e);
            t.m_Position += by;
            t.m_Rotation = math.mul(quaternion.RotateY(math.radians(degrees)), t.m_Rotation);
            em.SetComponentData(e, t);
            em.AddComponent<Updated>(e);
            em.AddComponent<BatchesUpdated>(e);
            return t;
        }

        private static string Compare(Entity e, Game.Objects.Transform expected, out bool same)
        {
            var t = At(e);
            var distance = math.distance(t.m_Position, expected.m_Position);
            var turn = math.degrees(2f * math.acos(math.clamp(math.abs(math.dot(t.m_Rotation.value, expected.m_Rotation.value)), 0f, 1f)));
            same = distance < 0.1f && turn < 1f;
            return $"saved {distance:F2} m and {turn:F1} degrees from where it stood";
        }

        private IEnumerator WaitBuilt(SignPlacementToolSystem tool, AssemblyRecord before, float seconds = 25f)
        {
            var end = Time.realtimeSinceStartup + seconds;
            while ((tool.Busy || SignPlacementToolSystem.LastPlaced == before) && Time.realtimeSinceStartup < end) yield return null;
            yield return new WaitForSecondsRealtime(2f);
        }

        private IEnumerator BugMovedRoadside(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot)
        {
            yield return PlaceAndWait(() => tool.PlaceForTest(spot.edge, spot.t, new List<JObject> { BugSign() }, Options("ground", "single")));
            var placed = SignPlacementToolSystem.LastPlaced;
            var entity = InstancesOf(placed.PrefabName).First();
            var moved = MoveSign(entity, new float3(6f, 0.5f, 4f), 40f);
            yield return new WaitForSecondsRealtime(1f);
            tool.EditPlaced(entity);
            yield return new WaitForSecondsRealtime(1f);
            tool.SavePosts(BugSign("blue"), false);
            yield return WaitBuilt(tool, placed);
            var saved = SignPlacementToolSystem.LastPlaced;
            var now = saved == placed ? Entity.Null : InstancesOf(saved.PrefabName).FirstOrDefault();
            if (now == Entity.Null) { Bug("moved.roadside", false, "nothing was saved: " + ui.Status); yield break; }
            var measured = Compare(now, moved, out var same);
            Bug("moved.roadside", same, measured);
            // And once more: a second edit must not move it either.
            tool.EditPlaced(now);
            yield return new WaitForSecondsRealtime(1f);
            tool.SavePosts(BugSign("blue"), false);
            yield return WaitBuilt(tool, saved);
            var again = InstancesOf(SignPlacementToolSystem.LastPlaced.PrefabName).FirstOrDefault();
            if (again != Entity.Null) Bug("moved.roadsideAgain", Compare(again, moved, out same) != null && same, Compare(again, moved, out _));
        }

        private IEnumerator BugMovedGantry(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot)
        {
            yield return PlaceAndWait(() => tool.PlaceForTest(spot.edge, spot.t, new List<JObject> { BugSign() }, Options("doubleTruss", "span")));
            var placed = SignPlacementToolSystem.LastPlaced;
            var entity = InstancesOf(placed.PrefabName).First();
            var moved = MoveSign(entity, new float3(-5f, 0f, 3f), 15f);
            yield return new WaitForSecondsRealtime(1f);
            tool.EditPlaced(entity);
            yield return WaitArrange(tool, ui);
            yield return new WaitForSecondsRealtime(1f);
            tool.Arrange(new JObject { ["op"] = "lights", ["value"] = true }.ToString());
            yield return new WaitForSecondsRealtime(0.5f);
            tool.Arrange("{\"op\":\"build\"}");
            yield return WaitBuilt(tool, placed);
            var saved = SignPlacementToolSystem.LastPlaced;
            var now = saved == placed ? Entity.Null : InstancesOf(saved.PrefabName).FirstOrDefault();
            if (now == Entity.Null) { Bug("moved.gantry", false, "nothing was saved: " + ui.Status); yield break; }
            var measured = Compare(now, moved, out var same);
            Bug("moved.gantry", same, measured);
        }

        /// <summary>Save clicked twice, or the designer closed right after Save: one sign must be left, the edited one.</summary>
        private IEnumerator BugSave(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot, string kind)
        {
            yield return PlaceAndWait(() => tool.PlaceForTest(spot.edge, spot.t, new List<JObject> { BugSign() }, Options("ground", "single")));
            var placed = SignPlacementToolSystem.LastPlaced;
            var entity = InstancesOf(placed.PrefabName).First();
            var position = At(entity).m_Position;
            tool.EditPlaced(entity);
            yield return new WaitForSecondsRealtime(1.5f);
            var edited = BugSign("blue");
            var records = AssemblyLibrary.All.Count;
            tool.SavePosts(edited, false);
            yield return null;
            yield return null;
            if (kind == "saveTwice") tool.SavePosts(edited, false);
            else ui.SetEditorOpen(false);
            yield return WaitBuilt(tool, placed);
            yield return new WaitForSecondsRealtime(6f);
            var left = SignsNear(position, 3f);
            var old = InstancesOf(placed.PrefabName).Count;
            Bug(kind, left.Count == 1 && old == 0, $"{left.Count} signs at the spot, {old} of them the original; library {records} -> {AssemblyLibrary.All.Count}; status \"{ui.Status}\"");
            foreach (var e in left) m_Runtime.Delete(e);
            ui.SetEditorOpen(false);
        }

        private IEnumerator BugBuildTwice(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot)
        {
            ui.SetEditorOpen(true);
            tool.ArrangeForTest(spot.edge, spot.t, new List<JObject> { BugSign() }, Options("doubleTruss", "span"));
            yield return WaitArrange(tool, ui);
            yield return new WaitForSecondsRealtime(1f);
            var before = SignPlacementToolSystem.LastPlaced;
            var records = AssemblyLibrary.All.Count;
            tool.Arrange("{\"op\":\"build\"}");
            tool.Arrange("{\"op\":\"build\"}");
            yield return WaitBuilt(tool, before);
            yield return new WaitForSecondsRealtime(3f);
            var placed = InstancesOf(SignPlacementToolSystem.LastPlaced.PrefabName).FirstOrDefault();
            var left = placed == Entity.Null ? new List<Entity>() : SignsNear(At(placed).m_Position, 3f);
            Bug("buildTwice", left.Count == 1, $"{left.Count} gantries at the spot; library {records} -> {AssemblyLibrary.All.Count}");
            foreach (var e in left) m_Runtime.Delete(e);
        }

        /// <summary>A sign that cannot be drawn (it renders nothing) on a gantry: the player must be told.</summary>
        private IEnumerator BugRenderFails(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot)
        {
            var nothing = new JObject { ["formatVersion"] = 2, ["theme"] = "us", ["background"] = "transparent", ["foreground"] = "transparent", ["items"] = new JArray() };
            ui.SetEditorOpen(true);
            tool.ArrangeForTest(spot.edge, spot.t, new List<JObject> { nothing }, Options("doubleTruss", "span"));
            var start = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - start < 20f && string.IsNullOrEmpty(ui.Status)) yield return null;
            yield return new WaitForSecondsRealtime(1f);
            var info = JObject.Parse(string.IsNullOrEmpty(ui.ArrangeInfoJson) ? "{}" : ui.ArrangeInfoJson);
            SpikeReport.Set("bugs.renderFails.error", SignBuilderRuntime.Baker.LastError);
            Bug("renderFails", !string.IsNullOrEmpty(ui.Status), $"after {Time.realtimeSinceStartup - start:F0} s the sign is ready={info["signs"]?[0]?["ready"]}, status \"{ui.Status}\"");
            SpikeReport.Screenshot("bugs_render_fails.png");
            yield return new WaitForSecondsRealtime(0.5f);
            ui.SetEditorOpen(false);
            yield return new WaitForSecondsRealtime(0.5f);
        }

        /// <summary>A renderer that could not start (its page was missing) must work once the page is there.</summary>
        private IEnumerator BugRendererRestart()
        {
            var page = Path.Combine(SignBuilderRuntime.ResourcesDir, "Renderer", "renderer.html");
            var away = page + ".away";
            var baker = new SignFaceBaker(SignBuilderRuntime.ResourcesDir, Path.Combine(SignBuilderCache.RootPath, "Faces"));
            BakedFace first = null, second = null;
            File.Move(page, away);
            try { yield return baker.Bake(BugSign(), 3f, f => first = f); }
            finally { File.Move(away, page); }
            var error = baker.LastError;
            yield return baker.Bake(BugSign(), 3f, f => second = f);
            Bug("rendererRestart", first == null && second != null, $"without its page: {(first == null ? "failed" : "drew")} ({error}); with it again: {(second == null ? "failed" : "drew")} ({baker.LastError})");
            baker.Dispose();
        }

        private IEnumerator BugLed()
        {
            var missing = "";
            const string wanted = "ÖÜÄÀÉÑÇŁŻŚŘÅØÆß°_;ЖЩЯїҐ東";
            foreach (var c in wanted)
            {
                BakedFace face = null;
                yield return SignBuilderRuntime.Baker.Bake(new JObject
                {
                    ["formatVersion"] = 2, ["theme"] = "us", ["board"] = "led", ["items"] = new JArray(new JObject { ["type"] = "led", ["lines"] = new JArray(c.ToString()), ["height"] = 12 }),
                }, 3f, f => face = f);
                if (face == null || SignBuilderRuntime.Baker.LastGlowPixels == 0) missing += c;
            }
            Bug("led", missing.Length == 0, missing.Length == 0 ? "all drawn" : $"{missing.Length} of {wanted.Length} characters are blank: {missing}");
        }

        /// <summary>The city the "bugsload" boots use: one roadside sign in a theme with its own purple.</summary>
        private IEnumerator BugThemeSave(SignPlacementToolSystem tool, (Entity edge, float t) spot)
        {
            ThemeFiles.Create(new JObject { ["id"] = kBugsTheme, ["name"] = "Test gone" });
            var file = Path.Combine(ThemeDir(kBugsTheme), "theme.json");
            var def = JObject.Parse(File.ReadAllText(file));
            def["schemes"]["purple"] = new JObject { ["bg"] = kBugsPurple, ["fg"] = "#ffffff", ["label"] = "Purple" };
            File.WriteAllText(file, def.ToString());
            Themes.Reload();
            var design = BugSign("purple");
            design["theme"] = kBugsTheme;
            design["items"][0]["height"] = 30;
            yield return PlaceAndWait(() => tool.PlaceForTest(spot.edge, spot.t, new List<JObject> { design }, Options("ground", "single")));
            var record = SignPlacementToolSystem.LastPlaced;
            var p = At(InstancesOf(record.PrefabName).First()).m_Position;
            File.WriteAllText(BugsFile, $"{record.Id} {p.x} {p.y} {p.z}");
            SpikeReport.Set("bugs.themeSave.face", FaceColor(record));
            yield return DespawnSaveAs(kBugsSave, "bugs.themeSave.save");
        }

        /// <summary>The background color of a structure's first sign as it was baked: "#rrggbb".</summary>
        private static string FaceColor(AssemblyRecord record)
        {
            var key = record?.FaceKeys?.FirstOrDefault();
            var png = Path.Combine(SignBuilderCache.RootPath, "Faces", key + ".png");
            if (key == null || !File.Exists(png)) return "no face";
            var tex = new Texture2D(2, 2);
            tex.LoadImage(File.ReadAllBytes(png));
            // Between the border and the legend.
            var c = tex.GetPixel(tex.width / 2, (int)(tex.height * 0.14f));
            Destroy(tex);
            return "#" + ColorUtility.ToHtmlStringRGB(c).ToLowerInvariant();
        }

        private IEnumerator RunBugsLoad()
        {
            yield return WaitForGame();
            m_Runtime = new RuntimePrefabs();
            yield return Test("bugsload", BugsLoad());
            RestoreContinueTarget();
            Finish();
        }

        private IEnumerator BugsLoad()
        {
            SpikeReport.Set("bugsload.libraryAtStart", AssemblyLibrary.All.Count);
            var end = Time.realtimeSinceStartup + 120f;
            yield return new WaitForSecondsRealtime(4f);
            while (AssemblyRestoreSystem.Running && Time.realtimeSinceStartup < end) yield return null;
            yield return new WaitForSecondsRealtime(4f);
            var parts = File.ReadAllText(BugsFile).Split(' ');
            var position = new float3(float.Parse(parts[1]), float.Parse(parts[2]), float.Parse(parts[3]));
            var record = AssemblyLibrary.Get(parts[0]);
            SpikeReport.Set("bugsload.themeInstalled", Themes.All.Any(t => t.Id == kBugsTheme));
            SpikeReport.Set("bugsload.restored", $"objects={AssemblyRestoreSystem.LastRestored} failed={AssemblyRestoreSystem.LastFailed}");
            SpikeReport.Set("bugsload.sign", $"shown={SignsNear(position, 2f).Count} record={record != null} theme={record?.Designs?.FirstOrDefault()?["theme"]} face={FaceColor(record)} (purple is {kBugsPurple})");
            SpikeReport.Set("bugsload.library", AssemblyLibrary.All.Count);
            SpikeReport.Set("bugsload.told", AssemblyRestoreSystem.LastMissingThemes ?? "nothing");
            SpikeReport.Screenshot("bugsload_ui.png");
            yield return new WaitForSecondsRealtime(1f);
            SetCamera(position + new float3(0, 3f, 0), 0f, 10f, 25f);
            yield return new WaitForSecondsRealtime(2f);
            SpikeReport.Screenshot("bugsload_sign.png");
            yield return new WaitForSecondsRealtime(1f);
        }
    }
}
