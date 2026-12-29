using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Colossal.Entities;
using Colossal.Serialization.Entities;
using Game;
using Game.Common;
using Game.Prefabs;
using Game.Tools;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SignBuilder.Core;
using Unity.Collections;
using Unity.Entities;
using SignBuilder.Geometry;
using SignBuilder.Tools;

namespace SignBuilder.Assemblies
{
    /// <summary>
    /// Carries one assembly's recipe (designs, support spec, sign positions) inside the save, so a city
    /// shared with another player rebuilds its signs there. Same approach as Road Builder: entities with
    /// this component are created just before saving and removed again afterwards.
    /// </summary>
    public struct AssemblySaveData : IComponentData, ISerializable
    {
        public const ushort kVersion = 1;

        public FixedString128Bytes PrefabName;

        public void Serialize<TWriter>(TWriter writer) where TWriter : IWriter
        {
            writer.Write(kVersion);
            var name = PrefabName.ToString();
            var record = AssemblySaveSystem.RecipeOf(name);
            writer.Write(record == null ? "" : record.ToPortable().ToString(Formatting.None));
        }

        public void Deserialize<TReader>(TReader reader) where TReader : IReader
        {
            reader.Read(out ushort version);
            reader.Read(out string json);
            if (string.IsNullOrEmpty(json)) return;
            try
            {
                var record = AssemblyRecord.FromPortable(JObject.Parse(json));
                PrefabName = record.PrefabName;
                AssemblyRestoreSystem.Loaded(record);
            }
            catch (Exception e)
            {
                Mod.log.Warn($"Could not read a saved sign assembly (data version {version}): {e.Message}");
            }
        }
    }

    /// <summary>Before saving: one <see cref="AssemblySaveData"/> entity per assembly placed in the city.</summary>
    public partial class AssemblySaveSystem : GameSystemBase
    {
        private EntityQuery m_Objects;
        private PrefabSystem m_PrefabSystem;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
            m_Objects = GetEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Objects.Object>(), ComponentType.ReadOnly<PrefabRef>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
        }

        protected override void OnUpdate()
        {
            var names = new HashSet<string>();
            using (var refs = m_Objects.ToComponentDataArray<PrefabRef>(Allocator.Temp))
            {
                var seen = new HashSet<Entity>();
                foreach (var r in refs)
                {
                    if (!seen.Add(r.m_Prefab)) continue;
                    var name = PrefabNameOf(EntityManager, m_PrefabSystem, r.m_Prefab);
                    if (name != null && RecipeOf(name) != null) names.Add(name);
                }
            }
            foreach (var name in names)
            {
                var entity = EntityManager.CreateEntity();
                EntityManager.AddComponentData(entity, new AssemblySaveData { PrefabName = name });
            }
        }

        /// <summary>
        /// The recipe saved for <paramref name="prefabName"/>: the library's, else one removed from the library this
        /// session, else the one read from the loaded save. The last covers structures not rebuilt yet (a save made while
        /// they are being rebuilt after loading) and ones that could not be rebuilt here, so re-saving never loses them.
        /// </summary>
        public static AssemblyRecord RecipeOf(string prefabName) =>
            AssemblyLibrary.FromPrefabName(prefabName) ?? AssemblyLibrary.Retired(prefabName) ?? AssemblyRestoreSystem.FromSave(prefabName);

        /// <summary>A prefab entity's name, also for prefabs missing on this PC (kept as "obsolete" by the game).</summary>
        public static string PrefabNameOf(EntityManager em, PrefabSystem prefabSystem, Entity prefab)
        {
            if (!em.TryGetComponent(prefab, out PrefabData data)) return null;
            if (data.m_Index >= 0) return prefabSystem.TryGetPrefab(data, out PrefabBase p) ? p.name : null;
            try { return prefabSystem.GetObsoleteID(data).GetName(); } catch { return null; }
        }
    }

    /// <summary>Removes the save-data entities (after saving, and the ones read from a loaded save).</summary>
    public partial class AssemblySaveCleanupSystem : GameSystemBase
    {
        private EntityQuery m_Query;

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Query = GetEntityQuery(ComponentType.ReadOnly<AssemblySaveData>());
            RequireForUpdate(m_Query);
        }

        protected override void OnUpdate() => EntityManager.DestroyEntity(m_Query);
    }

    /// <summary>
    /// After a city loads: assemblies it uses that this PC does not have (a shared save, or a cleared
    /// cache) are rebuilt from the recipes in the save, and their objects, which the game kept with a
    /// missing prefab, are replaced by new ones at the same spots.
    /// </summary>
    public partial class AssemblyRestoreSystem : GameSystemBase
    {
        private static readonly List<AssemblyRecord> s_Loaded = new();
        /// <summary>Every recipe read from the loaded save, kept until the next load.</summary>
        private static readonly Dictionary<string, AssemblyRecord> s_FromSave = new();

        public static AssemblyRecord FromSave(string prefabName)
        {
            if (prefabName == null) return null;
            lock (s_Loaded) return s_FromSave.TryGetValue(prefabName, out var r) ? r : null;
        }
        private PrefabSystem m_PrefabSystem;

        public static int LastRestored { get; private set; } = -1;
        public static int LastFailed { get; private set; }
        public static bool Running { get; private set; }

        public static void Loaded(AssemblyRecord record)
        {
            lock (s_Loaded)
            {
                s_Loaded.Add(record);
                s_FromSave[record.PrefabName] = record;
            }
        }

        protected override void OnCreate()
        {
            base.OnCreate();
            m_PrefabSystem = World.GetOrCreateSystemManaged<PrefabSystem>();
        }

        protected override void OnUpdate() { }

        protected override void OnGamePreload(Purpose purpose, GameMode mode)
        {
            base.OnGamePreload(purpose, mode);
            lock (s_Loaded)
            {
                s_Loaded.Clear();
                s_FromSave.Clear();
            }
        }

        protected override void OnGameLoadingComplete(Purpose purpose, GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            List<AssemblyRecord> records;
            lock (s_Loaded)
            {
                records = s_Loaded.ToList();
                s_Loaded.Clear();
            }
            var missing = records.Where(r => !m_PrefabSystem.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), r.PrefabName), out _))
                .GroupBy(r => r.PrefabName).Select(g => g.First()).ToList();
            if (missing.Count == 0) return;
            Mod.log.Info($"Rebuilding {missing.Count} sign assemblies from the save");
            SignBuilderRuntime.Run(Restore(missing));
        }

        private IEnumerator Restore(List<AssemblyRecord> records)
        {
            Running = true;
            int restored = 0, failed = 0;
            var built = new List<AssemblyRecord>();
            foreach (var record in records)
            {
                var ok = false;
                yield return AssemblyBuilder.Rebuild(record, r => ok = r);
                if (ok) built.Add(record);
                else failed++;
            }
            // Let the new prefabs initialize before spawning their objects.
            for (var i = 0; i < 10; i++) yield return null;
            var runtime = new RuntimePrefabs();
            foreach (var record in built)
            {
                if (!m_PrefabSystem.TryGetPrefab(new PrefabID(nameof(StaticObjectPrefab), record.PrefabName), out var prefab)) continue;
                if (!runtime.Ready((StaticObjectPrefab)prefab))
                {
                    // The saved objects stay as they are: the next load tries again.
                    Mod.log.Error($"{record.PrefabName} was not restored: the game has not set up its prefab");
                    failed++;
                    continue;
                }
                foreach (var orphan in OrphansOf(record.PrefabName))
                {
                    var t = EntityManager.GetComponentData<Game.Objects.Transform>(orphan);
                    runtime.Spawn((StaticObjectPrefab)prefab, t.m_Position, t.m_Rotation);
                    runtime.Delete(orphan);
                    restored++;
                }
            }
            TellMissingThemes(built);
            LastRestored = restored;
            LastFailed = failed;
            Running = false;
            Mod.log.Info($"Restored {restored} sign objects from the save ({failed} assemblies failed)");
        }

        /// <summary>
        /// Tells the player which themes the city's signs need that are not installed. Only for structures just rebuilt
        /// without them, so once per city rather than on every load.
        /// </summary>
        private static void TellMissingThemes(List<AssemblyRecord> built)
        {
            var lacking = built.Where(r => r.MissingThemes != null).ToList();
            if (lacking.Count == 0) return;
            var names = lacking.SelectMany(r => r.MissingThemes.Select(id => r.ThemeNames != null && r.ThemeNames.TryGetValue(id, out var name) ? name : id))
                .Distinct().OrderBy(n => n).ToList();
            LastMissingThemes = string.Join(", ", names);
            Mod.log.Warn($"{lacking.Count} sign structures use themes that are not installed: {LastMissingThemes}");
            var signs = lacking.Count == 1 ? "A sign structure in this city uses" : $"{lacking.Count} sign structures in this city use";
            var message = names.Count == 1
                ? $"{signs} the theme \"{names[0]}\", which is not installed. The United States theme is shown instead. To get the original look back, install the theme and restart the game."
                : $"{signs} themes that are not installed: {LastMissingThemes}. The United States theme is shown instead. To get the original look back, install the themes and restart the game.";
            try
            {
                Game.SceneFlow.GameManager.instance.userInterface.appBindings.ShowMessageDialog(new Game.UI.MessageDialog(
                    Game.UI.Localization.LocalizedString.Value("Sign Builder"), Game.UI.Localization.LocalizedString.Value(message),
                    Game.UI.Localization.LocalizedString.IdWithFallback("Common.OK", "OK")), _ => { });
            }
            catch (Exception e)
            {
                Mod.log.Warn($"Could not show the missing themes message: {e.Message}");
            }
        }

        /// <summary>The themes the player was last told about.</summary>
        public static string LastMissingThemes { get; private set; }

        /// <summary>Objects whose prefab is missing (obsolete) and was saved under <paramref name="prefabName"/>.</summary>
        private List<Entity> OrphansOf(string prefabName)
        {
            using var query = EntityManager.CreateEntityQuery(new EntityQueryDesc
            {
                All = new[] { ComponentType.ReadOnly<Game.Objects.Object>(), ComponentType.ReadOnly<PrefabRef>(), ComponentType.ReadOnly<Game.Objects.Transform>() },
                None = new[] { ComponentType.ReadOnly<Temp>(), ComponentType.ReadOnly<Deleted>() },
            });
            using var entities = query.ToEntityArray(Allocator.Temp);
            var result = new List<Entity>();
            foreach (var e in entities)
            {
                var prefab = EntityManager.GetComponentData<PrefabRef>(e).m_Prefab;
                if (!EntityManager.TryGetComponent(prefab, out PrefabData data) || data.m_Index >= 0) continue;
                if (AssemblySaveSystem.PrefabNameOf(EntityManager, m_PrefabSystem, prefab) == prefabName) result.Add(e);
            }
            return result;
        }
    }
}
