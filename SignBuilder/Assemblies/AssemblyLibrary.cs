using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SignBuilder.Core;

namespace SignBuilder.Assemblies
{
    /// <summary>
    /// A placed sign assembly (support + sign faces) baked into one game prop. Saves reference the
    /// prop by <see cref="PrefabName"/>; the generated mesh and materials live in the mod's asset
    /// database under the stored ids, so the prefab can be re-created before a save loads.
    /// </summary>
    public sealed class AssemblyRecord
    {
        public string Id;
        public string PrefabName => "SignBuilder_A_" + Id;
        public string Support;
        public bool Reverse;
        /// <summary>The signs on this structure, left to right as seen by approaching traffic.</summary>
        public List<JObject> Designs = new();

        /// <summary>How to rebuild the support mesh (see <see cref="GantryFactory.FromSpec"/>).</summary>
        public SupportSpec SupportSpec;
        /// <summary>Sign panel centers in assembly space, x y z per sign.</summary>
        public float[] SignCenters;
        /// <summary>Where and how it was placed (road snapshot or free position, lane, shift), for Save in place.</summary>
        public PlacementContext Context;

        [JsonIgnore]
        public UnityEngine.Vector3[] Centers
        {
            get
            {
                var result = new UnityEngine.Vector3[(SignCenters?.Length ?? 0) / 3];
                for (var i = 0; i < result.Length; i++) result[i] = new UnityEngine.Vector3(SignCenters[i * 3], SignCenters[i * 3 + 1], SignCenters[i * 3 + 2]);
                return result;
            }
        }

        /// <summary>The part of the record that travels inside a save: everything needed to rebuild it.</summary>
        public JObject ToPortable() => new JObject
        {
            ["Id"] = Id, ["Support"] = Support, ["Reverse"] = Reverse, ["Designs"] = new JArray(Designs),
            ["SupportSpec"] = SupportSpec == null ? null : JObject.FromObject(SupportSpec), ["SignCenters"] = SignCenters == null ? null : new JArray(SignCenters),
            // Sign size, back-side signs and lights come from the options.
            ["Context"] = Context == null ? null : JObject.FromObject(Context),
            ["ThemeNames"] = NamesOfThemes() is { Count: > 0 } names ? JObject.FromObject(names) : null,
        };

        private Dictionary<string, string> NamesOfThemes()
        {
            var names = new Dictionary<string, string>();
            foreach (var id in ThemeIds)
            {
                var theme = Themes.Find(id);
                if (theme != null && !theme.BuiltIn) names[id] = theme.Name;
                else if (theme == null && ThemeNames != null && ThemeNames.TryGetValue(id, out var name)) names[id] = name;
            }
            return names;
        }

        public static AssemblyRecord FromPortable(JObject json) => json.ToObject<AssemblyRecord>();

        // Local asset ids (this PC's cache database).
        public string GeometryId;
        /// <summary>Sign lights: position and aim (x y z, dx dy dz) per fixture, in assembly space; they shine at night.</summary>
        public float[] LightSpots;
        /// <summary>Submeshes whose material glows (LED lettering): lit as the game lights neon signs.</summary>
        public int[] GlowMeshes;
        /// <summary>The low-detail model shown at a distance (same submeshes and surfaces).</summary>
        public string LodGeometryId;
        public int LodIndexCount;
        public int LodVertexCount;
        public List<string> SurfaceIds = new();
        /// <summary>Each sign's baked face key (see <see cref="Rendering.BakedFace.Key"/>), parallel to the face surfaces.</summary>
        public List<string> FaceKeys = new();
        public float[] Bounds; // min xyz, max xyz in assembly-local space
        public int IndexCount;
        public int VertexCount;
        public DateTime Created;
        /// <summary>Themes its signs need that were not installed when it was last built here, so they were drawn in the default one.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public List<string> MissingThemes;
        /// <summary>Names of its signs' themes by id (not the built-in ones), to tell a player who lacks one.</summary>
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public Dictionary<string, string> ThemeNames;

        /// <summary>The themes its signs use.</summary>
        [JsonIgnore]
        public IEnumerable<string> ThemeIds => Designs.Select(d => (string)d?["theme"] ?? Themes.DefaultId).Distinct();
    }

    /// <summary>All assemblies ever built, persisted as ModsData/SignBuilder/assemblies.json.</summary>
    public static class AssemblyLibrary
    {
        private static Dictionary<string, AssemblyRecord> s_Records;
        private static readonly Dictionary<string, AssemblyRecord> s_Retired = new();

        private static string FilePath => Path.Combine(SignBuilderRuntime.DataDir, "assemblies.json");

        public static IReadOnlyCollection<AssemblyRecord> All
        {
            get
            {
                Load();
                return s_Records.Values;
            }
        }

        public static AssemblyRecord Get(string id)
        {
            Load();
            return id != null && s_Records.TryGetValue(id, out var r) ? r : null;
        }

        public static AssemblyRecord FromPrefabName(string prefabName) =>
            prefabName != null && prefabName.StartsWith("SignBuilder_A_") ? Get(prefabName.Substring("SignBuilder_A_".Length)) : null;

        /// <summary>
        /// A record removed from the library this session. Its prefab stays registered (and its assets on disk) until
        /// the game restarts, so a city loaded meanwhile still shows the structure, and a save of it keeps its recipe.
        /// </summary>
        public static AssemblyRecord Retired(string prefabName) => prefabName != null && s_Retired.TryGetValue(prefabName, out var r) ? r : null;

        /// <summary>
        /// The face material another structure already has for a face with this key: identical faces share one
        /// material (and its textures) rather than storing a copy per structure. Null if none is stored.
        /// </summary>
        public static Colossal.IO.AssetDatabase.SurfaceAsset FaceSurface(string key)
        {
            Load();
            if (string.IsNullOrEmpty(key)) return null;
            foreach (var record in s_Records.Values)
            {
                var i = record.FaceKeys?.IndexOf(key) ?? -1;
                if (i < 0 || i + 1 >= record.SurfaceIds.Count || !Colossal.Hash128.TryParse(record.SurfaceIds[i + 1], out var guid)) continue;
                if (Colossal.IO.AssetDatabase.AssetDatabase.global.TryGetAsset(guid, out Colossal.IO.AssetDatabase.SurfaceAsset surface)) return surface;
            }
            return null;
        }

        public static void Add(AssemblyRecord record)
        {
            Load();
            s_Records[record.Id] = record;
            Save();
        }

        public static void Remove(AssemblyRecord record) => Remove(new[] { record });

        public static void Remove(IReadOnlyCollection<AssemblyRecord> records)
        {
            Load();
            foreach (var record in records) if (s_Records.Remove(record.Id)) s_Retired[record.PrefabName] = record;
            Save();
        }

        /// <summary>
        /// The library file could not be read in full: some structures it listed may be missing here, so nothing that looks
        /// unused may be deleted.
        /// </summary>
        public static bool Damaged
        {
            get
            {
                Load();
                return s_Damaged;
            }
        }

        private static bool s_Damaged;
        // The file is there but could not be opened: it must not be written over.
        private static bool s_Unread;
        private static string BackupPath => FilePath + ".bak";
        private static string TempPath => FilePath + ".tmp";

        private static void Load()
        {
            if (s_Records != null) return;
            s_Records = new Dictionary<string, AssemblyRecord>();
            if (File.Exists(FilePath))
            {
                var state = Read(FilePath);
                if (state == FileState.Good) return;
                s_Damaged = true;
                s_Unread = state == FileState.Locked;
                if (state == FileState.Broken)
                {
                    try { File.Copy(FilePath, Path.Combine(SignBuilderRuntime.DataDir, "assemblies.damaged.json"), true); }
                    catch (Exception e) { Mod.log.Warn($"Could not keep a copy of the damaged library: {e.Message}"); }
                }
            }
            // Gone or incomplete (the game or PC stopped while it was being written): what the last save was about to
            // replace it with, and the library before that.
            else if (!File.Exists(TempPath) && !File.Exists(BackupPath)) return;
            else s_Damaged = true;
            var found = s_Records.Count;
            foreach (var path in new[] { TempPath, BackupPath }) if (File.Exists(path)) Read(path);
            Mod.log.Warn($"The Sign Builder library was damaged: read {found} structures from it and {s_Records.Count - found} more from its backup. Any others are rebuilt from the cities that use them.");
            if (!s_Unread) TrySave();
        }

        private enum FileState { Good, Broken, Locked }

        /// <summary>Adds the records in <paramref name="path"/> that are not in the library yet, as many as can be read.</summary>
        private static FileState Read(string path)
        {
            string text = null;
            for (var attempt = 0; text == null; attempt++)
            {
                try { text = File.ReadAllText(path); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
                {
                    // Another program (a backup, a virus scanner) has it open: usually only for a moment.
                    if (attempt == 5)
                    {
                        Mod.log.Error(e, $"Could not open {Path.GetFileName(path)}");
                        return FileState.Locked;
                    }
                    System.Threading.Thread.Sleep(100);
                }
            }
            var broken = 0;
            try
            {
                using var reader = new JsonTextReader(new StringReader(text));
                if (!reader.Read() || reader.TokenType != JsonToken.StartArray) return FileState.Broken;
                while (reader.Read() && reader.TokenType != JsonToken.EndArray)
                {
                    var json = JToken.ReadFrom(reader);
                    try
                    {
                        var record = json.ToObject<AssemblyRecord>();
                        if (record?.Id == null) broken++;
                        else if (!s_Records.ContainsKey(record.Id)) s_Records[record.Id] = record;
                    }
                    catch (Exception e)
                    {
                        broken++;
                        Mod.log.Warn($"Skipping a damaged structure in {Path.GetFileName(path)}: {e.Message}");
                    }
                }
                if (reader.TokenType != JsonToken.EndArray) broken++;
            }
            catch (JsonException e)
            {
                broken++;
                Mod.log.Warn($"{Path.GetFileName(path)} is damaged: {e.Message}");
            }
            return broken == 0 ? FileState.Good : FileState.Broken;
        }

        private static void TrySave()
        {
            try { Save(); }
            catch (Exception e) { Mod.log.Error(e, "Could not save the Sign Builder library"); }
        }

        private static void Save()
        {
            if (s_Unread)
            {
                // Its structures are read now that it can be opened; if it still cannot, it is left as it is.
                if (Read(FilePath) == FileState.Locked) return;
                s_Unread = false;
            }
            File.WriteAllText(TempPath, JsonConvert.SerializeObject(s_Records.Values.OrderBy(r => r.Created).ToList(), Formatting.Indented));
            // In one step, so there is a whole file at any moment; the one before stays as the backup.
            if (File.Exists(FilePath)) File.Replace(TempPath, FilePath, BackupPath, true);
            else File.Move(TempPath, FilePath);
        }
    }
}
