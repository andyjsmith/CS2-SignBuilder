using System.Collections.Generic;
using Colossal.IO.AssetDatabase;
using Colossal.Mathematics;
using Colossal.Serialization.Entities;
using Game;
using Game.Prefabs;
using Unity.Entities;
using Unity.Mathematics;
using SignBuilder.Core;
using SignBuilder.Geometry;
using SignBuilder.Tools;

namespace SignBuilder.Assemblies
{
    /// <summary>
    /// Keeps assembly prefabs alive across sessions: before any save is deserialized it re-registers
    /// every recorded assembly from its stored mesh/material asset ids (so saved instances resolve).
    /// Their Overridable and Brushable flags are cleared by <see cref="SignPrefabFlagsSystem"/>.
    /// </summary>
    public partial class AssemblyBootstrapSystem : GameSystemBase
    {
        private static bool s_Registered;

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            if (s_Registered || !mode.IsGameOrEditor()) return;
            s_Registered = true;
            RedrawFoundThemes();
            AssemblyCleanup.SweepOrphans();
            var prefabs = new RuntimePrefabs();
            SurfaceAsset donor = null;
            try { donor = SignBuilderRuntime.Donor(prefabs); }
            catch (System.Exception e) { Mod.log.Warn($"Sign faces: no donor surface, faces not checked: {e.Message}"); }
            int ok = 0, missing = 0;
            foreach (var record in AssemblyLibrary.All)
            {
                // One damaged record must not keep the others from loading.
                try { if (Register(record, prefabs, donor)) ok++; else missing++; }
                catch (System.Exception e)
                {
                    missing++;
                    Mod.log.Warn($"{record.PrefabName} could not be registered: {e.Message}");
                }
            }
            Mod.log.Info($"Registered {ok} sign assemblies before load ({missing} with missing assets)");
            if (FaceMaterials.Upgraded > 0) Mod.log.Info($"Sign faces: moved {FaceMaterials.Upgraded} face materials to the alpha-test template");
        }

        /// <summary>
        /// Structures drawn in the default theme because theirs was not installed, and is now: they leave the library, so
        /// the cities they stand in rebuild them from their own recipes. The rest that lack a theme are noted for that.
        /// </summary>
        private static void RedrawFoundThemes()
        {
            var again = new List<AssemblyRecord>();
            var noted = new List<AssemblyRecord>();
            foreach (var record in AssemblyLibrary.All)
            {
                if (record.MissingThemes != null && record.MissingThemes.Exists(id => Themes.Find(id) != null)) again.Add(record);
                else if (record.MissingThemes == null && AssemblyBuilder.MissingThemes(record) is { } missing)
                {
                    record.MissingThemes = missing;
                    noted.Add(record);
                }
            }
            if (again.Count == 0 && noted.Count == 0) return;
            AssemblyLibrary.Remove(again);
            Mod.log.Info($"{again.Count} structures are drawn again, now that their theme is installed; {noted.Count} more have a theme that is not");
        }

        private static bool Register(AssemblyRecord record, RuntimePrefabs prefabs, SurfaceAsset donor)
        {
            if (!AssetDatabase.global.TryGetAsset(Colossal.Hash128.Parse(record.GeometryId), out GeometryAsset geometry)) return false;
            var surfaces = new List<SurfaceAsset>();
            foreach (var id in record.SurfaceIds)
            {
                if (AssetDatabase.global.TryGetAsset(Colossal.Hash128.Parse(id), out SurfaceAsset surface)) surfaces.Add(surface);
            }
            if (surfaces.Count != record.SurfaceIds.Count) return false;
            // Faces made before 1.0.5 move to the alpha-test template here, before any batch is made for them.
            if (donor != null) for (var i = 1; i < surfaces.Count; i++) FaceMaterials.Upgrade(surfaces[i], donor);
            var b = record.Bounds;
            var bounds = new Bounds3(new float3(b[0], b[1], b[2]), new float3(b[3], b[4], b[5]));
            (GeometryAsset, int, int)? lod = null;
            if (record.LodGeometryId != null && AssetDatabase.global.TryGetAsset(Colossal.Hash128.Parse(record.LodGeometryId), out GeometryAsset lodGeometry))
            {
                lod = (lodGeometry, record.LodIndexCount, record.LodVertexCount);
            }
            prefabs.Register(record.PrefabName, geometry, surfaces.ToArray(), bounds, record.IndexCount, record.VertexCount, lod, record.LightSpots, record.GlowMeshes);
            return true;
        }

        protected override void OnUpdate()
        {
        }
    }
}
