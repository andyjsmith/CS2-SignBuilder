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
        /// <summary>
        /// Mode "place-e2e": signs placed as a player does, first thing after the city loads: from the designer's own button, with the
        /// preview under the mouse, and a click on the road. The other modes place signs from code, without the preview. About two minutes.
        /// </summary>
        private IEnumerator RunPlaceE2E()
        {
            yield return WaitForGame();
            yield return new WaitForSecondsRealtime(5f);
            m_Runtime = new RuntimePrefabs();
            var world = World.DefaultGameObjectInjectionWorld;
            var ui = world.GetOrCreateSystemManaged<SignBuilderUISystem>();
            var tool = world.GetOrCreateSystemManaged<SignPlacementToolSystem>();
            var near = (float3)(CameraController()?.pivot ?? Camera.main.transform.position);
            var spots = HighwaySpots(world.EntityManager, near, 4);
            SpikeReport.Set("place.ready", "yes");
            SpikeReport.Write();
            // Time for a debugger to attach.
            yield return new WaitForSecondsRealtime(4f);
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            // Where the game crashed on placing marker-assembly (December 28), if that road is there.
            var crash = NearestRoad(world.EntityManager, new float3(-1336.91f, 324.94f, -463.54f));
            SpikeReport.Set("place.crashRoad", crash.edge);
            if (crash.edge != Entity.Null) spots.Insert(0, crash);
            WriteSystemAddresses(world);
            // From the least to the most like the crash: the first one to crash tells what it takes.
            var road = spots[1];
            var steps = new[]
            {
                (false, road, "Roadside", "gore-exit"), (true, road, "Roadside", "gore-exit"), (true, crash.edge != Entity.Null ? crash : road, "Roadside", "gore-exit"),
                (false, road, "Roadside", "marker-assembly"), (true, road, "Roadside", "marker-assembly"), (true, crash.edge != Entity.Null ? crash : road, "Roadside", "marker-assembly"),
                (true, road, "Prop", "marker-assembly"), (true, road, "Roadside", "marker-turns"),
            };
            for (var k = 0; k < steps.Length; k++)
            {
                var (mouse, spot, button, template) = steps[k];
                var name = $"place.{k}.{(mouse ? "mouse" : "code")}.{button}.{template}";
                SpikeReport.Set(name, "started");
                SpikeReport.Write();
                if (mouse) yield return Test($"place.{k}", PlaceWithMouse(ui, tool, spot, button, template, name));
                else yield return Test($"place.{k}", PlaceAndWait(() => tool.PlaceForTest(spot.edge, spot.t, new List<JObject> { Template(template) }, Options("ground", "single"))));
            }
            RestoreContinueTarget();
            Finish();
        }

        /// <summary>Where each game system's update is in memory, for a debugger to name what the main thread is running.</summary>
        private static void WriteSystemAddresses(World world)
        {
            var lines = new List<string>();
            foreach (var system in world.Systems)
            {
                try
                {
                    var update = system.GetType().GetMethod("OnUpdate", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public,
                        null, System.Type.EmptyTypes, null);
                    if (update != null && !update.IsAbstract) lines.Add($"{update.MethodHandle.GetFunctionPointer().ToInt64():x} {system.GetType().FullName}");
                }
                catch (System.Exception) { }
            }
            System.IO.File.WriteAllLines(System.IO.Path.Combine(SpikeReport.OutputDir, "systems.txt"), lines);
        }

        private static (Entity edge, float t) NearestRoad(EntityManager em, float3 point)
        {
            using var query = em.CreateEntityQuery(ComponentType.ReadOnly<Game.Net.Edge>(), ComponentType.ReadOnly<Game.Net.Curve>(), ComponentType.ReadOnly<Game.Net.Road>(),
                ComponentType.Exclude<Game.Common.Deleted>(), ComponentType.Exclude<Game.Tools.Temp>());
            using var edges = query.ToEntityArray(Unity.Collections.Allocator.Temp);
            var best = (Entity.Null, 0f);
            var closest = 5f;
            foreach (var edge in edges)
            {
                var distance = Colossal.Mathematics.MathUtils.Distance(em.GetComponentData<Game.Net.Curve>(edge).m_Bezier, point, out var t);
                if (distance < closest) (closest, best) = (distance, (edge, t));
            }
            return best;
        }

        /// <summary>The mouse at a place in the world view, with the game's window in front or not.</summary>
        private static void Mouse(Vector2 at, bool down)
        {
            var input = Game.Input.InputManager.instance;
            input.OnFocusChanged(true);
            input.mouseOverUI = false;
            InputSystem.QueueStateEvent(UnityEngine.InputSystem.Mouse.current, new MouseState { position = at }.WithButton(MouseButton.Left, down));
        }

        private IEnumerator PlaceWithMouse(SignBuilderUISystem ui, SignPlacementToolSystem tool, (Entity edge, float t) spot, string button, string template, string name)
        {
            var before = SignPlacementToolSystem.LastPlaced;
            ui.SetEditorOpen(true);
            yield return new WaitForSecondsRealtime(1.5f);
            ui.OpenForEdit(new AssemblyRecord { Designs = new List<JObject> { Template(template) } }, "new");
            yield return new WaitForSecondsRealtime(2f);
            Run(ClickText + $"clickText('{button}');");
            var snap = new RoadProbe(World.DefaultGameObjectInjectionWorld.EntityManager, m_Runtime.PrefabSystem).SnapAt(spot.edge, spot.t);
            var fwd = snap.Tangent * snap.MainDirection;
            SetCamera(snap.Point, math.degrees(math.atan2(fwd.x, fwd.z)) + 15f, 25f, 45f);
            yield return new WaitForSecondsRealtime(2f);
            var at = (Vector2)Camera.main.WorldToScreenPoint(snap.Point);
            // The preview follows the mouse along the road for a second, then a click.
            for (var end = Time.realtimeSinceStartup + 1.5f; Time.realtimeSinceStartup < end;)
            {
                Mouse(at + new Vector2(Mathf.Sin(Time.realtimeSinceStartup * 6f) * 25f, 0f), false);
                yield return null;
            }
            SpikeReport.Set(name + ".hover", $"mode={tool.ModeName} hovered={tool.Hovered} spot={spot.edge}");
            SpikeReport.Write();
            Mouse(at, true);
            for (var i = 0; i < 4; i++) yield return null;
            Mouse(at, false);
            yield return new WaitForSecondsRealtime(0.5f);
            if (SignPlacementToolSystem.LastPlaced == before && !tool.Busy) tool.ClickForTest = true;
            SpikeReport.Set(name + ".click", tool.ClickForTest ? "by the test" : "by the mouse");
            for (var end = Time.realtimeSinceStartup + 15f; SignPlacementToolSystem.LastPlaced == before && Time.realtimeSinceStartup < end;)
            {
                Mouse(at, false);
                yield return null;
            }
            var placed = SignPlacementToolSystem.LastPlaced;
            SpikeReport.Set(name + ".built", placed == before ? "(nothing)" : placed.PrefabName);
            SpikeReport.Write();
            // The mouse goes on over the road and the new sign, as it does while looking for the next spot.
            for (var end = Time.realtimeSinceStartup + 5f; Time.realtimeSinceStartup < end;)
            {
                Mouse(at + new Vector2(Mathf.Sin(Time.realtimeSinceStartup * 3f) * 160f, Mathf.Cos(Time.realtimeSinceStartup * 2f) * 90f), false);
                yield return null;
            }
            SpikeReport.Screenshot(name + ".png");
            Check(name, placed != before && InstancesOf(placed.PrefabName).Any(), "a sign built by a click on the road, still standing after five seconds");
            tool.Deactivate();
            ui.SetEditorOpen(false);
            yield return new WaitForSecondsRealtime(1f);
        }
    }
}
