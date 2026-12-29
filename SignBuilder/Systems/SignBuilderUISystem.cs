using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Colossal.UI.Binding;
using Game.SceneFlow;
using Game.UI;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using SignBuilder.Assemblies;
using SignBuilder.Core;
using SignBuilder.Tools;

namespace SignBuilder.Systems
{
    /// <summary>
    /// Bridges the React editor (UI/src/mods) and the C# side. Binding group = mod id "SignBuilder".
    /// Values: editorOpen, templates, editingDesign, toolStatus, toolMode (off|posts|pickRoad|arrange),
    /// placeInfo, arrangeInfo, replacing, undoKey, and the theme builder's themeDraft, themeFiles, themeResult.
    /// Triggers: setEditorOpen, startPosts, startGantry, adjust, arrange, savePosts, cancelTool,
    /// saveTemplate, renameTemplate, deleteTemplate, openTemplatesFolder, openThemesFolder; the theme builder's
    /// createTheme, editTheme, saveTheme, deleteTheme, closeTheme, openThemeFolder.
    /// </summary>
    public partial class SignBuilderUISystem : UISystemBase
    {
        public const string Group = "SignBuilder";

        private ValueBinding<bool> m_EditorOpen;
        private ValueBinding<string> m_Templates;
        private ValueBinding<string> m_Themes;
        private ValueBinding<string> m_Libraries;
        private ValueBinding<string> m_ThemeDraft;
        private ValueBinding<string> m_ThemeFiles;
        private ValueBinding<string> m_ThemeResult;
        private ValueBinding<string> m_EditingDesign;
        private ValueBinding<string> m_ToolStatus;
        private ValueBinding<string> m_ToolMode;
        private ValueBinding<string> m_PlaceInfo;
        private ValueBinding<string> m_ArrangeInfo;
        private ValueBinding<bool> m_Replacing;
        private ValueBinding<string> m_UndoKey;
        private int m_UndoPresses;
        private SignPlacementToolSystem m_Tool;

        public bool EditorOpen => m_EditorOpen.value;

#if TESTS
        public string TestReport { get; set; }
#endif

        /// <summary>Player templates: one JSON file per template, easy to share.</summary>
        public static string UserTemplatesDir => Path.Combine(SignBuilderRuntime.DataDir, "Templates");
        private static string HiddenFile => Path.Combine(SignBuilderRuntime.DataDir, "hidden-templates.json");

        protected override void OnCreate()
        {
            base.OnCreate();
            m_Tool = World.GetOrCreateSystemManaged<SignPlacementToolSystem>();
            AddBinding(m_EditorOpen = new ValueBinding<bool>(Group, "editorOpen", false));
            AddBinding(m_Templates = new ValueBinding<string>(Group, "templates", "[]"));
            AddBinding(m_Themes = new ValueBinding<string>(Group, "themes", "[]"));
            AddBinding(m_Libraries = new ValueBinding<string>(Group, "libraries", "{}"));
            AddBinding(m_ThemeDraft = new ValueBinding<string>(Group, "themeDraft", ""));
            AddBinding(m_ThemeFiles = new ValueBinding<string>(Group, "themeFiles", "{}"));
            AddBinding(m_ThemeResult = new ValueBinding<string>(Group, "themeResult", ""));
            AddBinding(m_EditingDesign = new ValueBinding<string>(Group, "editingDesign", ""));
            AddBinding(m_ToolStatus = new ValueBinding<string>(Group, "toolStatus", ""));
            AddBinding(m_ToolMode = new ValueBinding<string>(Group, "toolMode", "off"));
            AddBinding(m_PlaceInfo = new ValueBinding<string>(Group, "placeInfo", "{}"));
            AddBinding(m_ArrangeInfo = new ValueBinding<string>(Group, "arrangeInfo", ""));
            AddBinding(m_Replacing = new ValueBinding<bool>(Group, "replacing", false));
            AddBinding(m_UndoKey = new ValueBinding<string>(Group, "undoKey", ""));
            AddBinding(new TriggerBinding<bool>(Group, "setEditorOpen", SetEditorOpen));
#if TESTS
            // leak-e2e: counters read from the UI page.
            AddBinding(new TriggerBinding<string>(Group, "testReport", report => TestReport = report));
#endif
            AddBinding(new TriggerBinding<string>(Group, "startPosts", json => Guard(() =>
            {
                var o = JObject.Parse(json);
                var surface = (string)o["mount"] == "surface";
                m_Tool.BeginPosts((JObject)o["design"], new LayoutOptions { Type = surface ? "surface" : "ground", Free = surface || ((bool?)o["free"] ?? false) });
            })));
            AddBinding(new TriggerBinding<string>(Group, "startGantry", json => Guard(() =>
            {
                var o = JObject.Parse(json);
                m_Tool.BeginGantry(o["designs"] is JArray list ? list.OfType<JObject>() : Enumerable.Empty<JObject>());
            })));
            AddBinding(new TriggerBinding<string>(Group, "adjust", a => m_Tool.Adjust(a)));
            AddBinding(new TriggerBinding<string, float>(Group, "setPlaceValue", (field, value) => m_Tool.SetValue(field, value)));
            AddBinding(new TriggerBinding<string>(Group, "arrange", json => m_Tool.Arrange(json)));
            AddBinding(new TriggerBinding<string>(Group, "savePosts", json => Guard(() =>
            {
                var o = JObject.Parse(json);
                m_Tool.SavePosts((JObject)o["design"], (bool?)o["lights"] ?? false);
            })));
            AddBinding(new TriggerBinding(Group, "cancelTool", () => { m_Tool.Deactivate(); SetStatus(""); }));
            AddBinding(new TriggerBinding<string>(Group, "saveTemplate", json => Guard(() => SaveTemplate(JObject.Parse(json)))));
            AddBinding(new TriggerBinding<string, string>(Group, "renameTemplate", (id, name) => Guard(() => RenameTemplate(id, name))));
            AddBinding(new TriggerBinding<string>(Group, "deleteTemplate", id => Guard(() => DeleteTemplate(id))));
            AddBinding(new TriggerBinding(Group, "openTemplatesFolder", () =>
            {
                Directory.CreateDirectory(UserTemplatesDir);
                UnityEngine.Application.OpenURL("file:///" + UserTemplatesDir.Replace('\\', '/'));
            }));
            // Player themes: one folder per theme (theme.json, fonts, shields, templates), read when the editor opens.
            AddBinding(new TriggerBinding(Group, "openThemesFolder", () => Setting.OpenFolder(Themes.UserThemesDir)));
            // The theme builder: the player's own themes only (others are copied first).
            AddBinding(new TriggerBinding<string>(Group, "createTheme", json => ThemeAction("create", () =>
            {
                var id = ThemeFiles.Create(JObject.Parse(json));
                RefreshThemes();
                EditTheme(id);
                return id;
            })));
            AddBinding(new TriggerBinding<string>(Group, "editTheme", id => ThemeAction("edit", () => { EditTheme(id); return id; })));
            AddBinding(new TriggerBinding<string>(Group, "saveTheme", json => ThemeAction("save", () =>
            {
                var payload = JObject.Parse(json);
                var id = (string)payload["id"];
                var written = ThemeFiles.Save(payload);
                // A template saved under the name of one hidden before shows again.
                var hidden = Hidden();
                if (hidden.RemoveWhere(h => written.Any(file => h == $"builtin:{id}/{file}")) > 0) File.WriteAllText(HiddenFile, JsonConvert.SerializeObject(hidden));
                RefreshThemes();
                EditTheme(id);
                return id;
            })));
            AddBinding(new TriggerBinding<string>(Group, "deleteTheme", id => ThemeAction("delete", () =>
            {
                ThemeFiles.Delete(id);
                CloseTheme();
                RefreshThemes();
                return id;
            })));
            AddBinding(new TriggerBinding(Group, "closeTheme", CloseTheme));
            AddBinding(new TriggerBinding<string>(Group, "openThemeFolder", id => ThemeAction("open", () => { Setting.OpenFolder(ThemeFiles.DirOf(id)); return id; })));
        }

        private void Guard(Action action, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0)
        {
            Core.SignBuilderRuntime.Mark($"UI action (SignBuilderUISystem.cs line {line})");
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try { action(); }
            catch (Exception e)
            {
                Mod.log.Warn(e, "Sign Builder UI action failed");
                SetStatus("Something went wrong: " + e.Message);
            }
            if (watch.ElapsedMilliseconds > 250) Mod.log.Info($"UI action (SignBuilderUISystem.cs line {line}) took {watch.ElapsedMilliseconds} ms");
        }

        // ------------------------------------------------------------------ theme builder

        private string m_ThemeDir;
        private float m_ThemeFilesAt;

        /// <summary>Runs a theme builder action and reports how it went to the builder (themeResult).</summary>
        private void ThemeAction(string action, Func<string> run)
        {
            SignBuilderRuntime.Mark("theme builder: " + action);
            var result = new JObject { ["action"] = action, ["ok"] = true, ["nonce"] = Guid.NewGuid().ToString("N") };
            try { result["id"] = run(); }
            catch (Exception e)
            {
                if (!(e is ThemeException)) Mod.log.Warn(e, $"Theme builder: {action} failed");
                result["ok"] = false;
                result["message"] = e is ThemeException ? e.Message : "That did not work: " + e.Message;
            }
            m_ThemeResult.Update(result.ToString(Formatting.None));
        }

        /// <summary>Opens one of the player's themes in the builder, and watches its folder for artwork and fonts.</summary>
        private void EditTheme(string id)
        {
            var draft = ThemeFiles.Draft(id);
            m_ThemeDir = (string)draft["dir"];
            UpdateThemeFiles();
            m_ThemeDraft.Update(draft.ToString(Formatting.None));
        }

        private void CloseTheme()
        {
            m_ThemeDir = null;
            m_ThemeDraft.Update("");
        }

        private void UpdateThemeFiles()
        {
            m_ThemeFilesAt = UnityEngine.Time.realtimeSinceStartup;
            var files = ThemeFiles.Files(m_ThemeDir).ToString(Formatting.None);
            if (files != m_ThemeFiles.value) m_ThemeFiles.Update(files);
        }

        /// <summary>Re-reads the themes and templates (a theme was made, saved or deleted).</summary>
        private void RefreshThemes()
        {
            Themes.Reload();
            m_Themes.Update(Themes.Json());
            m_Templates.Update(LoadTemplates());
        }

        protected override void OnUpdate()
        {
            base.OnUpdate();
            // Files the player drops into the theme's folder show up in the builder by themselves.
            if (m_ThemeDir != null && m_EditorOpen.value && UnityEngine.Time.realtimeSinceStartup - m_ThemeFilesAt > 1.5f)
            {
                try { UpdateThemeFiles(); }
                catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { /* a file is being written: next time */ }
            }
            if (Mod.ToggleAction != null && Mod.ToggleAction.WasPerformedThisFrame()) SetEditorOpen(!m_EditorOpen.value);
            if (m_EditorOpen.value) ReadUndoKeys();
            var mode = m_Tool.ModeName;
            if (mode != m_ToolMode.value) m_ToolMode.Update(mode);
            var info = m_Tool.PlacementInfo;
            if (info != m_PlaceInfo.value) m_PlaceInfo.Update(info);
            var arrange = m_Tool.ArrangeInfo();
            if (arrange != m_ArrangeInfo.value) m_ArrangeInfo.Update(arrange);
            if (m_Tool.IsReplacing != m_Replacing.value) m_Replacing.Update(m_Tool.IsReplacing);
        }

        /// <summary>Ctrl+Z undoes; Ctrl+Y or Ctrl+Shift+Z redoes. The page is told, and does it to whatever is open there.</summary>
        private void ReadUndoKeys()
        {
            var keyboard = UnityEngine.InputSystem.Keyboard.current;
            if (keyboard == null || !(keyboard.ctrlKey.isPressed || keyboard.leftCommandKey.isPressed || keyboard.rightCommandKey.isPressed) || keyboard.altKey.isPressed) return;
            // By the letter on the key, not its place: Z and Y trade places on some keyboards.
            // A layout without Latin letters has them where the US one does.
            bool Pressed(string letter, UnityEngine.InputSystem.Controls.KeyControl usual) => (keyboard.FindKeyOnCurrentKeyboardLayout(letter) ?? usual).wasPressedThisFrame;
            var z = Pressed("Z", keyboard.zKey);
            if (!z && !Pressed("Y", keyboard.yKey)) return;
            m_Tool.LogUndo("pressed");
            m_UndoKey.Update($"{++m_UndoPresses} {(z && !keyboard.shiftKey.isPressed ? "undo" : "redo")}");
        }

        public string ToolMode => m_ToolMode.value;
        public string ArrangeInfoJson => m_ArrangeInfo.value;
        public string TemplatesJson => m_Templates.value;

        protected override void OnGameLoadingComplete(Colossal.Serialization.Entities.Purpose purpose, Game.GameMode mode)
        {
            base.OnGameLoadingComplete(purpose, mode);
            // The editor preview loads renderer.js/css and fonts from the mod folder through these hosts (registered
            // when the mod loads; again here in case the game UI was not ready then).
            var ui = GameManager.instance.userInterface.view.uiSystem;
            Directory.CreateDirectory(SignBuilderRuntime.DataDir);
            SignBuilderRuntime.RegisterUIHosts();
            foreach (var (host, dir) in Themes.ModHosts) ui.AddHostLocation(host, dir, shouldWatch: false);
            // The editor starts over with each city: so does the theme builder.
            CloseTheme();
            RefreshLibrary();
            if (mode == Game.GameMode.Game) SignBuilderRuntime.Run(SignBuilderRuntime.Baker.Warmup());
        }

        public void SetEditorOpen(bool open)
        {
            m_EditorOpen.Update(open);
            if (open) RefreshLibrary();
            else
            {
                m_Tool.Deactivate();
                SetStatus("");
            }
        }

        /// <summary>Re-reads themes, symbol libraries and templates from disk (players may have added files).</summary>
        public void RefreshLibrary()
        {
            Themes.Reload();
            SymbolLibraries.Reload();
            m_Themes.Update(Themes.Json());
            m_Libraries.Update(SymbolLibraries.Json());
            m_Templates.Update(LoadTemplates());
        }

        /// <summary>Opens the editor on a placed structure's signs (kind: "posts" or "gantry").</summary>
        public void OpenForEdit(AssemblyRecord record, string kind, bool lights = false)
        {
            m_EditorOpen.Update(true);
            // A fresh object each time so the React effect fires even for the same structure.
            m_EditingDesign.Update(new JObject
            {
                ["designs"] = new JArray(record.Designs.Select(d => Formats.Versioned((JObject)d.DeepClone()))), ["kind"] = kind, ["lights"] = lights, ["nonce"] = Guid.NewGuid().ToString("N"),
            }.ToString(Formatting.None));
        }

        public void SetStatus(string status) => m_ToolStatus.Update(status ?? "");

        public string Status => m_ToolStatus.value;

        // ------------------------------------------------------------------ templates

        private static HashSet<string> Hidden()
        {
            try { return File.Exists(HiddenFile) ? JsonConvert.DeserializeObject<HashSet<string>>(File.ReadAllText(HiddenFile)) ?? new HashSet<string>() : new HashSet<string>(); }
            catch { return new HashSet<string>(); }
        }

        /// <summary>Each theme's templates (minus hidden ones), then the player's own; every design names its theme.</summary>
        private static string LoadTemplates()
        {
            var list = new JArray();
            var hidden = Hidden();
            void AddFrom(string dir, bool builtIn, string theme)
            {
                if (!Directory.Exists(dir)) return;
                foreach (var file in Directory.GetFiles(dir, "*.json").OrderBy(f => f))
                {
                    var id = (builtIn ? $"builtin:{theme}/" : "user:") + Path.GetFileNameWithoutExtension(file);
                    if (hidden.Contains(id)) continue;
                    try
                    {
                        var design = JObject.Parse(File.ReadAllText(file));
                        if (!Formats.ReadDesign(design, file)) continue;
                        if (design["theme"] == null) design["theme"] = theme ?? Themes.DefaultId;
                        list.Add(new JObject
                        {
                            ["id"] = id, ["builtIn"] = builtIn,
                            ["name"] = (string)design["name"] ?? Path.GetFileNameWithoutExtension(file),
                            ["theme"] = design["theme"],
                            ["design"] = design,
                        });
                    }
                    catch (Exception e)
                    {
                        Mod.log.Warn($"Skipping template {file}: {e.Message}");
                    }
                }
            }
            foreach (var theme in Themes.All) AddFrom(Path.Combine(theme.Dir, "templates"), true, theme.Id);
            AddFrom(UserTemplatesDir, false, null);
            return list.ToString(Formatting.None);
        }

        private static string UserPath(string id) => id != null && id.StartsWith("user:") ? Path.Combine(UserTemplatesDir, id.Substring(5) + ".json") : null;

        /// <summary>{ name, design, id? }: overwrites a player template with that id, or creates a new file.</summary>
        public void SaveTemplate(JObject payload)
        {
            Directory.CreateDirectory(UserTemplatesDir);
            var design = Formats.StampDesign((JObject)payload["design"]);
            var name = (string)payload["name"] ?? "My sign";
            design["name"] = name;
            var path = UserPath((string)payload["id"]);
            if (path == null)
            {
                var slug = ThemeFiles.Slug(name);
                path = Path.Combine(UserTemplatesDir, slug + ".json");
                for (var n = 2; File.Exists(path); n++) path = Path.Combine(UserTemplatesDir, $"{slug}-{n}.json");
            }
            File.WriteAllText(path, design.ToString(Formatting.Indented));
            m_Templates.Update(LoadTemplates());
            SetStatus($"Saved template \"{name}\".");
        }

        public void RenameTemplate(string id, string name)
        {
            var path = UserPath(id);
            if (path == null || !File.Exists(path)) return;
            var design = JObject.Parse(File.ReadAllText(path));
            design["name"] = name;
            File.WriteAllText(path, design.ToString(Formatting.Indented));
            m_Templates.Update(LoadTemplates());
        }

        /// <summary>Deletes a player template file; built-in templates are hidden instead.</summary>
        public void DeleteTemplate(string id)
        {
            var path = UserPath(id);
            if (path != null)
            {
                if (File.Exists(path)) File.Delete(path);
            }
            else if (id != null && id.StartsWith("builtin:"))
            {
                var hidden = Hidden();
                hidden.Add(id);
                Directory.CreateDirectory(SignBuilderRuntime.DataDir);
                File.WriteAllText(HiddenFile, JsonConvert.SerializeObject(hidden));
            }
            m_Templates.Update(LoadTemplates());
        }
    }
}
