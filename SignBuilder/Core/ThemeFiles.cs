using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Xml;
using Newtonsoft.Json.Linq;

namespace SignBuilder.Core
{
    /// <summary>A problem the player can do something about: its message is shown as it is.</summary>
    public sealed class ThemeException : Exception
    {
        public ThemeException(string message) : base(message) { }
    }

    /// <summary>
    /// The theme builder's files: makes, reads and writes the player's own themes (ModsData/SignBuilder/Themes), in the
    /// format every theme uses. It only ever changes folders there; built-in themes and theme packs are copied first.
    /// </summary>
    public static class ThemeFiles
    {
        private static readonly Regex s_Id = new Regex("^[a-z0-9][a-z0-9-]{0,39}$");
        private static string DeletedDir => Path.Combine(SignBuilderRuntime.DataDir, "DeletedThemes");

        /// <summary>The player's theme <paramref name="id"/>; throws when it is not one the builder may change.</summary>
        private static ThemeInfo Own(string id)
        {
            var theme = Themes.All.FirstOrDefault(t => t.Id == id);
            if (theme == null) throw new ThemeException($"There is no theme \"{id}\".");
            if (!theme.Own) throw new ThemeException($"\"{theme.Name}\" is not one of your themes: make a copy of it to change it.");
            return theme;
        }

        public static string DirOf(string id) => Own(id).Dir;

        // ------------------------------------------------------------------ new themes

        /// <summary>
        /// { name, id, from?, templates? }: a new theme in the player's folder, blank or a copy of the theme "from" (with
        /// its templates unless "templates" is false). Returns its id; the caller reloads the themes.
        /// </summary>
        public static string Create(JObject request)
        {
            var id = ((string)request["id"] ?? "").Trim();
            var name = ((string)request["name"] ?? "").Trim();
            if (name.Length == 0) throw new ThemeException("Give the theme a name.");
            if (!s_Id.IsMatch(id)) throw new ThemeException("A theme id is 1 to 40 lowercase letters, digits and dashes, such as \"my-city\".");
            if (Themes.All.Any(t => string.Equals(t.Id, id, StringComparison.OrdinalIgnoreCase))) throw new ThemeException($"There is already a theme with the id \"{id}\".");
            var dir = Path.Combine(Themes.UserThemesDir, id);
            if (Directory.Exists(dir)) throw new ThemeException($"The themes folder already has a folder \"{id}\": pick another id, or move that folder away.");

            var fromId = (string)request["from"];
            var source = string.IsNullOrEmpty(fromId) ? null : Themes.All.FirstOrDefault(t => t.Id == fromId) ?? throw new ThemeException($"There is no theme \"{fromId}\".");
            Directory.CreateDirectory(dir);
            try
            {
                var def = source == null ? Blank() : Copy(source, dir, id, (bool?)request["templates"] ?? true);
                def["id"] = id;
                def["name"] = name;
                foreach (var sub in new[] { "shields", "fonts", "templates" }) Directory.CreateDirectory(Path.Combine(dir, sub));
                WriteTheme(dir, def);
            }
            catch
            {
                Directory.Delete(dir, true);
                throw;
            }
            return id;
        }

        private static JObject Blank() => JObject.Parse(@"{
            ""formatVersion"": 2, ""id"": """", ""name"": """", ""description"": """", ""units"": ""in"", ""laneWidth"": 157.5,
            ""defaults"": { ""font"": ""Noto Sans"", ""textHeight"": 16, ""shieldHeight"": 24, ""arrowHeight"": 24, ""border"": 1.5, ""cornerRadius"": 4,
              ""lineGap"": 0.6, ""margin"": 0.65, ""itemGap"": 0.5, ""scheme"": ""green"" },
            ""fonts"": [ { ""family"": ""Noto Sans"", ""label"": ""Noto Sans Bold"", ""weight"": ""bold"", ""scale"": 1.4008, ""offset"": -0.0434 } ],
            ""schemes"": {
              ""green"": { ""bg"": ""#1f6b3a"", ""fg"": ""#ffffff"", ""label"": ""Guide"" },
              ""blue"": { ""bg"": ""#1d4f9c"", ""fg"": ""#ffffff"", ""label"": ""Motorway"" },
              ""white"": { ""bg"": ""#ffffff"", ""fg"": ""#111111"", ""label"": ""Local"" },
              ""yellow"": { ""bg"": ""#f5c400"", ""fg"": ""#111111"", ""label"": ""Detour"" } },
            ""shields"": { ""route"": { ""label"": ""Route"", ""shape"": ""rect"", ""bg"": ""#f5c400"", ""fg"": ""#111111"", ""border"": ""#111111"", ""num"": 0.6, ""radius"": 0.12, ""default"": ""1"" } },
            ""libraries"": [ ""mutcd"" ],
            ""presets"": []
          }");

        /// <summary>
        /// Copies a theme's artwork, templates and credits into <paramref name="dir"/> and returns its theme.json. A built-in
        /// theme's fonts are borrowed ("@us/fonts/..."), since everyone with Sign Builder has them; any other theme's are
        /// copied, so the new theme does not need it.
        /// </summary>
        private static JObject Copy(ThemeInfo source, string dir, string id, bool templates)
        {
            // theme.json as written: Def has its file references resolved.
            var def = Parse(Path.Combine(source.Dir, "theme.json"));
            foreach (var file in Directory.GetFiles(source.Dir, "*", SearchOption.AllDirectories))
            {
                var path = Relative(source.Dir, file);
                var top = path.Split('/')[0].ToLowerInvariant();
                if (top.StartsWith("theme.json") || top == "templates" || (source.BuiltIn && top == "fonts")) continue;
                CopyFile(file, dir, path);
            }
            if (def["fonts"] is JArray fonts)
            {
                foreach (var font in fonts.OfType<JObject>().ToList())
                {
                    var file = ((string)font["file"])?.Replace('\\', '/');
                    if (string.IsNullOrEmpty(file) || file.StartsWith("@")) continue;
                    var extra = Path.Combine(Themes.UserThemesDir, source.Id, file);
                    if (File.Exists(Path.Combine(source.Dir, file)))
                    {
                        if (source.BuiltIn) font["file"] = $"@{source.Id}/{file}";
                    }
                    // A font the player supplied for the source theme.
                    else if (File.Exists(extra)) CopyFile(extra, dir, file);
                    else font.Remove();
                }
            }
            if (templates)
            {
                foreach (var (file, design) in Templates(source.Dir))
                {
                    design["theme"] = id;
                    WriteJson(Path.Combine(dir, "templates", file + ".json"), design);
                }
            }
            return def;
        }

        private static void CopyFile(string file, string dir, string path)
        {
            var target = Path.Combine(dir, path);
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(file, target, true);
            File.SetAttributes(target, FileAttributes.Normal);
        }

        // ------------------------------------------------------------------ reading and saving

        /// <summary>One of the player's themes as the builder edits it: { id, base, dir, def (theme.json as written), templates: [{ file, name, design }], nonce }.</summary>
        public static JObject Draft(string id)
        {
            var theme = Own(id);
            var def = Parse(Path.Combine(theme.Dir, "theme.json"));
            def["id"] = theme.Id;
            return new JObject
            {
                ["id"] = theme.Id, ["base"] = theme.BaseUrl, ["dir"] = theme.Dir, ["def"] = def, ["nonce"] = Guid.NewGuid().ToString("N"),
                ["templates"] = new JArray(Templates(theme.Dir).Select(t => new JObject { ["file"] = t.file, ["name"] = (string)t.design["name"] ?? t.file, ["design"] = t.design })),
            };
        }

        /// <summary>
        /// { id, def, templates: [{ file?, name, design }], removed: [file] }: writes theme.json and the templates given (new
        /// or changed), and deletes the removed ones. The theme.json it replaces is kept as theme.json.bak. Returns the names
        /// of the template files written; the caller reloads the themes.
        /// </summary>
        public static List<string> Save(JObject payload)
        {
            var theme = Own((string)payload["id"]);
            if (!(payload["def"] is JObject def)) throw new ThemeException("Nothing to save.");
            if (string.IsNullOrWhiteSpace((string)def["name"])) throw new ThemeException("Give the theme a name.");
            if (!(def["schemes"] is JObject schemes) || schemes.Count == 0) throw new ThemeException("A theme needs at least one sign color.");
            // Signs store the id: it never changes.
            def["id"] = theme.Id;
            def[Formats.Key] = Formats.Theme;
            WriteTheme(theme.Dir, def);

            var dir = Path.Combine(theme.Dir, "templates");
            Directory.CreateDirectory(dir);
            foreach (var file in (payload["removed"] as JArray)?.Values<string>() ?? Enumerable.Empty<string>())
            {
                var path = Path.Combine(dir, Path.GetFileName(file) + ".json");
                if (File.Exists(path)) File.Delete(path);
            }
            var written = new List<string>();
            foreach (var template in (payload["templates"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>())
            {
                if (!(template["design"] is JObject design)) continue;
                var name = (string)template["name"] ?? "Sign";
                var file = (string)template["file"];
                if (string.IsNullOrEmpty(file))
                {
                    var slug = file = Slug(name);
                    for (var n = 2; File.Exists(Path.Combine(dir, file + ".json")); n++) file = $"{slug}-{n}";
                }
                file = Path.GetFileName(file);
                Formats.StampDesign(design);
                design["theme"] = theme.Id;
                design["name"] = name;
                WriteJson(Path.Combine(dir, file + ".json"), design);
                written.Add(file);
            }
            return written;
        }

        /// <summary>Moves one of the player's themes to ModsData/SignBuilder/DeletedThemes, where they can get it back.</summary>
        public static void Delete(string id)
        {
            var theme = Own(id);
            Directory.CreateDirectory(DeletedDir);
            Directory.Move(theme.Dir, Path.Combine(DeletedDir, $"{Path.GetFileName(theme.Dir)}-{DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}"));
        }

        private static IEnumerable<(string file, JObject design)> Templates(string themeDir)
        {
            var dir = Path.Combine(themeDir, "templates");
            if (!Directory.Exists(dir)) yield break;
            foreach (var path in Directory.GetFiles(dir, "*.json").OrderBy(f => f))
            {
                JObject design = null;
                try
                {
                    design = Parse(path);
                    if (!Formats.ReadDesign(design, path)) design = null;
                }
                catch (Exception e)
                {
                    Mod.log.Warn($"Skipping template {path}: {e.Message}");
                }
                if (design != null) yield return (Path.GetFileNameWithoutExtension(path), design);
            }
        }

        private static JObject Parse(string path) => JObject.Parse(File.ReadAllText(path));

        private static void WriteTheme(string dir, JObject def)
        {
            var path = Path.Combine(dir, "theme.json");
            if (File.Exists(path)) File.Copy(path, path + ".bak", true);
            WriteJson(path, def);
        }

        /// <summary>Written beside the file first, so a full disk or a crash never leaves half a theme.</summary>
        private static void WriteJson(string path, JObject json)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var temp = path + ".tmp";
            File.WriteAllText(temp, json.ToString(Newtonsoft.Json.Formatting.Indented));
            if (File.Exists(path)) File.Delete(path);
            File.Move(temp, path);
        }

        /// <summary>A name as a file name: lowercase letters and digits, with dashes between.</summary>
        public static string Slug(string name)
        {
            var chars = (name ?? "sign").ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
            var slug = new string(chars).Trim('-');
            while (slug.Contains("--")) slug = slug.Replace("--", "-");
            return slug.Length == 0 ? "sign" : slug.Length > 60 ? slug.Substring(0, 60) : slug;
        }

        // ------------------------------------------------------------------ artwork and fonts

        private static readonly Dictionary<string, JObject> s_FileInfo = new Dictionary<string, JObject>();

        private static string Relative(string root, string file) => file.Substring(root.Length).TrimStart('\\', '/').Replace('\\', '/');

        /// <summary>
        /// The artwork and fonts in a theme's folder, wherever the player put them:
        /// { images: [{ path, v, aspect }], fonts: [{ path, v, name, scale, offset }] }; "error" on files that cannot be read.
        /// </summary>
        public static JObject Files(string dir)
        {
            var images = new JArray();
            var fonts = new JArray();
            if (Directory.Exists(dir))
            {
                foreach (var file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase))
                {
                    var type = Path.GetExtension(file).ToLowerInvariant();
                    var image = type == ".svg" || type == ".png";
                    if (!image && type != ".ttf" && type != ".otf") continue;
                    var version = Version(file);
                    var key = file + "|" + version;
                    if (!s_FileInfo.TryGetValue(key, out var info))
                    {
                        info = new JObject { ["path"] = Relative(dir, file), ["v"] = version };
                        try
                        {
                            if (image) info["aspect"] = Math.Round(type == ".svg" ? SvgAspect(file) : PngAspect(file), 4);
                            else
                            {
                                var font = FontMetrics.Read(file);
                                info["name"] = font.Name;
                                info["scale"] = font.Scale;
                                info["offset"] = font.Offset;
                            }
                            s_FileInfo[key] = info;
                        }
                        catch (Exception e)
                        {
                            // Not remembered: a file still being copied is read again next time.
                            info["error"] = e is IndexOutOfRangeException || e is ArgumentException ? "the file is damaged" : e.Message;
                        }
                    }
                    (image ? images : fonts).Add(info.DeepClone());
                }
            }
            return new JObject { ["images"] = images, ["fonts"] = fonts };
        }

        /// <summary>
        /// Changes whenever a file does. Added to artwork URLs ("?v="): the UI engine keeps an image as it was first loaded
        /// from its URL, and finds the file by the path alone.
        /// </summary>
        public static string Version(string file)
        {
            var info = new FileInfo(file);
            return ((info.LastWriteTimeUtc.Ticks ^ (info.Length << 20)) & 0x7FFFFFFFFFFFFFFF).ToString("x");
        }

        private static double SvgAspect(string file)
        {
            // Drawing programs refer to a DTD on the web: it is never fetched.
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null };
            using (var reader = XmlReader.Create(file, settings))
            {
                reader.MoveToContent();
                if (reader.LocalName != "svg") throw new InvalidDataException("not an SVG file");
                var box = Numbers(reader.GetAttribute("viewBox"));
                if (box.Length == 4 && box[2] > 0 && box[3] > 0) return box[2] / box[3];
                double w = Numbers(reader.GetAttribute("width")).FirstOrDefault(), h = Numbers(reader.GetAttribute("height")).FirstOrDefault();
                if (w > 0 && h > 0) return w / h;
                throw new InvalidDataException("the SVG has no size (viewBox)");
            }
        }

        private static double[] Numbers(string s) => s == null ? new double[0]
            : Regex.Matches(s, @"-?(?:\d+\.?\d*|\.\d+)(?:[eE][-+]?\d+)?").Cast<Match>().Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();

        private static double PngAspect(string file)
        {
            var head = new byte[24];
            using (var stream = File.OpenRead(file))
            {
                if (stream.Read(head, 0, 24) < 24 || head[1] != 'P' || head[2] != 'N' || head[3] != 'G') throw new InvalidDataException("not a PNG file");
            }
            double Size(int at) => ((uint)head[at] << 24) | ((uint)head[at + 1] << 16) | ((uint)head[at + 2] << 8) | head[at + 3];
            if (Size(16) <= 0 || Size(20) <= 0) throw new InvalidDataException("the PNG has no size");
            return Size(16) / Size(20);
        }
    }
}
