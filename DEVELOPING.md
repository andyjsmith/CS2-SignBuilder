# Sign Builder: how it works

Developer notes for Sign Builder, a Cities: Skylines II code mod. [README.md](README.md) covers using the mod;
[ThemeTemplate/README.md](ThemeTemplate/README.md) covers making and publishing themes.

## Overview

A sign is a **design**: JSON describing its parts, such as text, route shields, arrows, rows, panels and LED text.
The same design goes through two paths:

1. **In the editor.** The React UI draws the design live with the sign renderer (HTML and CSS), inside the game's
   own UI page.
2. **In the world.** The same renderer draws the design in a hidden, off-screen Gameface view. The pixels are read
   back from the GPU into a texture: the sign's **face**. The face goes onto a panel mesh, which is merged with a
   generated support structure (gantry, posts or none) into one mesh. That mesh is registered as a new static
   object prefab at runtime and placed in the city.


```
design JSON ──► renderer.js ──► (editor) live preview in the game UI
                     │
                     └──► off-screen Gameface view ──► GPU readback ──► face texture (+ glow texture)
                                                                              │
road probe ──► layout (where signs go) ──► support mesh + sign panels ──► one mesh, materials
                                                                              │
                                                     runtime StaticObjectPrefab ──► object in the city
```

## Repository layout

| Path                                     | What                                                                                                                                                                                                                                                                                        |
| ---------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `SignBuilder/Mod.cs`                     | Entry point: registers systems, settings and the UI module                                                                                                                                                                                                                                  |
| `SignBuilder/Resources/Renderer/`        | `renderer.js` / `renderer.css`: the sign renderer, shared by the editor and the baker. `renderer.html` and `renderer-b.html` are the bake pages; `preview.html` is for desktop browsers                                                                                                     |
| `SignBuilder/Resources/Themes/<id>/`     | Built-in themes: `theme.json`, `fonts/`, `shields/`, `templates/`                                                                                                                                                                                                                           |
| `SignBuilder/Rendering/SignFaceBaker.cs` | Off-screen rendering of designs into textures, and the face cache                                                                                                                                                                                                                           |
| `SignBuilder/Assemblies/`                | Building structures: layout (`PlacementContext`), meshes and materials (`AssemblyBuilder`, `SurfaceFactory`), prefabs (`RuntimePrefabs`), the library of built structures (`AssemblyLibrary`), save data, start-up registration (`AssemblyBootstrapSystem`) and cleanup (`AssemblyCleanup`) |
| `SignBuilder/Geometry/`                  | Mesh generation: supports and panels (`GantryFactory`, `MeshBuilder`) and the steel material                                                                                                                                                                                                |
| `SignBuilder/Tests/`                     | The in-game test harness (`SpikeRunner*`), the placement tool's test hooks and the test pages. Compiled only in test builds                                                                                                                                                                 |
| `SignBuilder/Tools/`                     | `RoadProbe` (lanes and carriageways at a road position) and `SignPlacementToolSystem`, the placement tool: picking roads, the live preview, arranging signs on a gantry, building, editing placed structures                                                                                |
| `SignBuilder/Systems/`                   | `SignBuilderUISystem` (bindings between C# and the React UI) and `SignInfoSection` (the selected-object panel section)                                                                                                                                                                      |
| `SignBuilder/Core/`                      | Shared services (`SignBuilderRuntime`: asset database, baker, coroutines), theme loading (`Themes`), making and saving player themes (`ThemeFiles`, `FontMetrics`), localized names                                                                                                                                                                        |
| `SignBuilder/UI/`                        | The React UI module (TypeScript, built with the game's modding toolchain)                                                                                                                                                                                                                   |
| `scripts/run-spike.sh`                   | Launches the game through Steam into a test run and waits for it to finish                                                                                                                                                                                                                  |
| `ThemeTemplate/`                         | A starter theme pack to copy                                                                                                                                                                                                                                                                |

## The design format

A design is the JSON that `renderer.js` draws:

```json
{
  "theme": "us", "scheme": "green", "align": "center",
  "items": [
    { "type": "tab", "align": "right", "items": [{ "type": "text", "text": "EXIT 27", "height": 10 }] },
    { "type": "row", "items": [{ "type": "shield", "network": "I", "number": "95" }, { "type": "text", "text": "SOUTH" }] },
    { "type": "text", "text": "Washington" },
    { "type": "panel", "scheme": "yellow", "items": [{ "type": "text", "text": "EXIT ONLY" }] }
  ]
}
```

- **Part types:** `text`, `shield`, `arrow`, `diagram`, `led` (LED text), `divider`, `row`, `column`, `chip` (a small colored box), `panel` (a band across the sign) and `tab` (on top of the sign).
- **Sizes** are in the theme's units: roughly inches of a full-size sign for every built-in theme.
- **Spacing** follows the theme's `defaults`. Gaps scale from the legend (letter) height, as sign manuals specify.
- **`formatVersion`** (currently 1) is stamped on every stored design and on theme.json. `Core/Formats.cs`
  skips files from a newer format; a future format change bumps it there and upgrades older files on read.
- **Sign-level fields:**
  - `board: "led"` makes the sign a message board; `board: "markers"` makes it route markers (no panel: each part is a
    plate of its own, and roadside ones stand on a slim round post).
  - `minLanes` / `laneKind` set a minimum width in lanes.
  - `minWidth` sets a minimum width.
- **Per-part fields** are `margin` and `place`.

`UI/src/mods/designModel.ts` edits designs: paths such as `"1.0"` address parts. `themeModel.ts` maps between
themes.

## Rendering a face (SignFaceBaker)

1. **Start-up.** A `UIView` is created on the game's `UISystem` with a dummy, disabled camera. The game never draws
   or presents it. It loads `coui://signbuilder/Renderer/renderer.html`, served from the mod's `Resources` folder.
   This happens once, after a city loads (`Warmup`).
2. **Rendering.** For each design, `window.hsRender(json, pixelsPerInch)` runs in that view (`View.ExecuteScript`).
   The renderer builds the sign as DOM, top-left on a transparent page.
3. **Drawing.** After a few frames for layout, fonts and images, the view is drawn from
   `RenderPipelineManager.endFrameRendering`. The baker issues `BackendBeginFrame`, `View.Draw()` and
   `BackendEndFrame` itself (cohtml render events, reached by reflection).
4. **Readback.** The view's render texture is read back (`AsyncGPUReadback`). The bounding box of non-transparent
   pixels is the sign; its pixel size divided by pixels per inch gives the size in meters. A sign touching the
   view's edge was clipped, so it is drawn again at a smaller scale.
5. **Glow.** Designs with LED lettering get a second pass, `hsRender(json, ppi, true)`. Everything is hidden
   except the LED dots, with the same layout and the same crop. The result is the glow texture.
6. **Cache.** Faces are cached as PNG and JSON in `Cache/Faces`, keyed by a hash of the design, the resolution,
   the renderer sources and a cache version. A design is rendered once, however often it is placed.

If `ExecuteScript` ever stops repainting in a game build, the baker falls back to navigating to the page with the
design in the URL hash. It alternates between two identical pages, so every bake is a full load.

Slow bakes are logged with a breakdown of where the time went. A frame longer than 0.75 s is logged with the last
step Sign Builder was doing (`SignBuilderRuntime.Mark`), so a freeze can be traced afterwards.

### The renderer (renderer.js)

The renderer is plain ES5 with no build step, because the bake page loads it directly. It renders to DOM: flexbox
layout, SVG for arrows, diagrams and LED dots, and `<img>` for shield artwork.

Gameface supports a subset of CSS:

- `gap` is not supported.
- Wrapped flex rows don't grow their container.
- There is no `stroke-dasharray`, so dashes are filled polygons.
- `var(--x, fallback)` drops the whole declaration.
- Font family names containing digits must be quoted.

Each theme's fonts are registered as `@font-face` rules. A font without a file uses a family the game ships, such
as Noto Sans.

LED lettering is the renderer's own 5×7 dot-matrix font (`LED_GLYPHS`), drawn as one SVG path per line.

## Building a structure

1. **Probing the road** (`RoadProbe`). The clicked road edge gives its direction, lanes (positions and travel
   direction), width and elevation. Clicking more roads adds them to a gantry's span.
2. **Layout** (`PlacementContext`, `LayoutOptions`). Sign slots are positioned by lane, offset or automatically,
   on the front or back of the structure, with a scale and height. The result is a span length, post positions
   and sign centers.
3. **Meshes:**
   - `GantryFactory` generates the support for the structure type: double or single truss, curved or straight
     tube, cantilevers, roadside posts, or nothing for props.
   - Each sign gets a panel shaped to its face (tabs leave notches, from `PanelShape`) and optional light
     fixtures.
   - Everything merges into one mesh: submesh 0 is the steel, then one submesh per sign face. A low-detail copy
     becomes the LOD mesh.
4. **Materials** (`SurfaceFactory`):
   - Materials copy a vanilla surface's template (a park light pole's), so the game's batch renderer accepts them.
   - Each face is its own material. Faces with LED lettering also get a glow (emissive) map.
   - The game draws an emissive map only for submeshes that the mesh's `EmissiveProperties` lists as lights. LED
     faces are listed as neon signs (`RuntimePrefabs.AddGlow`, the record's `GlowMeshes`), which the game keeps lit
     day and night like the glowing signs on buildings; a standalone object counts as powered. An emissive map on any
     other material is ignored.
   - Light fixtures switch the way the game switches street lights: by the rendered daylight
     (`LightingSystem.dayLightBrightness`, which the debug time of day also moves), each sign below its own 20-30 %
     threshold. They are effects forbidden while the sign's `StreetLight` state is `TurnedOff`. The game sets that
     state only on lamps a road or building owns, so `SignLightSystem` sets it for signs. It visits only signs with
     fixtures, which `SignLightTrackingSystem` collects: every object once after a city loads, then only objects
     as they are created.
   - The steel material is shared by every structure.
5. **Prefab** (`RuntimePrefabs`). A `StaticObjectPrefab` with a `RenderPrefab` (mesh and materials, and the LOD) is
   added through `PrefabSystem.AddPrefab`. Lights are `EffectSource` entries pointing at a runtime `EffectPrefab`
   with a spot `LightEffect` that is on when it gets dark (`SignLightSystem`). The object is then spawned at the placement transform.

The meshes, materials and textures are saved as assets in Sign Builder's own asset database
(`ModsData/SignBuilder/Cache`). The structure's recipe goes into the library (`ModsData/SignBuilder/assemblies.json`; `assemblies.json.bak` is the
one before, read when that file is damaged).

## Persistence and sharing

- **Library.** `AssemblyLibrary` records every built structure: prefab name, asset ids, designs, support spec,
  sign centers and placement context.
- **Start-up.** `AssemblyBootstrapSystem` deletes cached assets no structure uses (`AssemblyCleanup.SweepOrphans`).
  It then registers every recorded structure's prefab from its stored asset ids, before any save is loaded, so
  saved objects resolve.
- **Saves.** Each save also carries the recipes of the structures it uses (`AssemblySaveData`). On a PC without
  those assets, Sign Builder rebuilds them from the recipe: it bakes the faces and regenerates the meshes. A city
  shared with another player only needs the mod installed.
- **Cleanup.**
  - An edited or moved structure's old assets are removed once its object is gone.
  - **Delete unused sign structures** in the options removes structures that have no object in the open city.
  - The start-up sweep removes anything left over. It reads the `.cid` file next to each cached asset (it holds
    the asset's id) rather than listing every asset the game knows, which takes seconds.
  - Delete an asset through its own database (`asset.database`), then remove its files.
    `SignBuilderRuntime.Database.DeleteAsset` on an asset indexed by another instance only drops it from the index
    and leaves the files on disk. That's how the cache once grew to 3 GB.
- **Per face on disk:** the base texture, a tiny mask, and for LED lettering a glow map at half the size. Template textures such as the game's blue noise are not copied into our materials.

## The UI (SignBuilder/UI)

- React, built by the game's modding toolchain into `SignBuilder.mjs`.
- **Bindings** in `bindings.ts` mirror `SignBuilderUISystem`. Values are JSON strings (tool mode, arrangement
  state, templates, themes). Triggers are actions (`startGantry`, `arrange`, `savePosts` and so on).
- **`SignEditor.tsx`** is the root. It shows one of:
  - the designer (`Designer.tsx`: the window and the settings; `TemplateLibrary.tsx` and `AddParts.tsx` on its left, `Stage.tsx` the sign over a road, `PartsList.tsx`);
  - the gantry editor (`Arrange.tsx`, docked at the bottom);
  - the placement bar (`PlacementBar.tsx`);
  - the theme builder (`ThemeBuilder.tsx`, pages in `ThemeSections.tsx`, `ThemePlates.tsx` and `ThemeSigns.tsx`).
- **The theme builder** edits a draft, `themeDraft.ts`: theme.json as written, plus the templates. C# hands it over
  (`themeDraft`), lists the folder's artwork and fonts every 1.5 s (`themeFiles`) and reports each action
  (`themeResult`). It draws through the renderer as the theme `__draft`, so the saved theme stays as it is until
  **Save**. Keys it does not know are kept. Only themes in `ModsData/SignBuilder/Themes` can be edited, and their
  artwork URLs carry `?v=<file version>` so a changed file is drawn again.
- **`SignPreview.tsx`** draws designs with the renderer. Clicks map back to part paths through `data-sb-path`
  attributes. Template thumbnails are drawn two per frame.
- **Dialogs** (`Dialog.tsx`) are positioned with CSS, so they're in place from the first frame. Each gets its own
  focus tree, the way the game's `Panel` builds one: `FocusRoot`, then an `ActiveFocusDiv`, then one
  `AutoNavigationScope` around all content.
- **Focus rules.** The game's inputs and buttons register with the nearest focus node, and each node accepts a
  **single** child. Without a focus root, inputs land in the game UI's root controller. Creating or removing one
  then fails and logs an error, which stalled the game for 150 ms to 2 s per input. Wrap any group of game inputs
  or buttons in one `AutoNavigationScope`, as `SignInfoSection` does for its buttons.
- **Components** must be declared at module level. A component declared inside another's render function is a new
  type on every render, so React recreates it (and its focus registrations) each time.
- **Vanilla modules** come through `getModule`: the text input, color field, drop-down items and focus components.
  Each falls back to plain elements if a game update moves it.

## Building

Requirements: the Cities: Skylines II modding toolchain (`CSII_TOOLPATH`) and Node.js.

```bash
dotnet build SignBuilder/SignBuilder.csproj -c Release
```

The build compiles the mod, copies `Resources` and builds the UI into the game's local `Mods/SignBuilder` folder.
This is the release build: it contains no test code.

For the in-game tests, build with the test harness compiled in (it defines `TESTS`, compiles `SignBuilder/Tests`,
ships the test pages and keeps the UI's test hooks):

```bash
dotnet build SignBuilder/SignBuilder.csproj -c Release -p:SignBuilderTests=true
```

`npm run build` in `SignBuilder/UI` rebuilds only the UI. Publishing uses the toolchain's profiles in
`Properties/PublishProfiles` (`PublishNewMod`, `PublishNewVersion`) with `Properties/PublishConfiguration.xml`.

## Testing

The in-game harness (`Tests/SpikeRunner*.cs`, test builds only) runs when `ModsData/SignBuilder/spike.flag` exists.
`scripts/run-spike.sh <mode> [save-guid]` writes the flag, launches the game through Steam (straight into a save),
waits up to 5 minutes for it to start, and kills it after 10 minutes at most.

| Mode         | What it covers                                                                                                                                                                                                                                                                     |
| ------------ | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `e2e`        | Everything: every structure type, gantry arranging and editing, roadside editing, free and prop placement, the selected-object panel, performance (worst frame after selecting objects, opening the designer, selecting parts), templates, all themes, and a save. About 8 minutes |
| `ui-e2e`     | The designer: opening it and switching between parts, with the worst frame time of each; its layout; half-span gantries on two-way, one-way and divided roads (posts against the road center and edges, removed again). About 3 minutes                                                                                                                                                                      |
| `led-e2e` | An LED board and a lit roadside LED sign: their light states by day and at night, with screenshots. About 3 minutes |
| `theme-e2e` | The theme builder: a blank theme with its own font, artwork, color and template, saved, reopened and used on gantries; changed artwork; a copy of the US theme; deleting both. About 3 minutes |
| `place-e2e` | Signs placed through the placement tool, with the game's own road picking and a click inside the tool's update (placing from test code misses what only happens there). About 3 minutes |
| `panels-e2e` | The placement bar (numbers typed into it, its buttons, each kind of sign), the panel of a placed sign, and the shield and symbol pickers. About 2 minutes |
| `editors-e2e` | The designer and the gantry editor used with the mouse: toolbar, adding parts, dragging signs, height and posts, + on the beam, a sign's own size kept through a build; screenshots of each state; and the other modes' tests of these two windows. About 8 minutes |
| `features-e2e` | Undo and redo in the designer and on a gantry (buttons, Ctrl+Z, Ctrl+Y), and route marker signs designed and placed. About 3 minutes |
| `bugs-e2e` | Editing signs moved the way Move It does, saving twice, closing while saving, signs that cannot be drawn, a renderer that did not start, LED characters. `scripts/run-bugs.sh` goes on to load a city with a damaged library, without library and theme, and with the theme back (four game starts; it damages `assemblies.json`, so back it up) |
| `lights-perf` | The cost of switching sign lights (the old whole-city pass against the tracked signs), then LED signs with and without fixtures by day and at night. About 4 minutes |
| `render-perf` | LOD setup against a vanilla prop, frame times with signs shown and hidden, and with the designer and gantry editor open and closed. About 4 minutes |
| `leak-e2e` | Whether anything of Sign Builder keeps running once its panel is closed: renderer and baker counters, frame times and memory per phase. About 3 minutes |
| `reload-e2e` | Loads the save written by `e2e` and checks that every structure came back                                                                                                                                                                                                          |
| `overridesave` / `overrideload` / `overrideforce` | Signs the game hides as Overridden (shown only in marker views such as Better Bulldozer's Net-Lanes): places posts, gantries and props on every road kind, watches every frame (just before the game's override check) for a sign prefab carrying Overridable, updates all roads, saves `SignBuilder_Override`; `overrideload <guid>` reloads it; `overrideforce <guid>` also updates every road on the first frames of the load, as mods that update roads while a city loads do |
| `roadsave` / `roadload` | Posts, gantries and props (hung and free-placed) on the 10 nearest road kinds, saved as `SignBuilder_RoadTypes`; `roadload <guid>` boots into it with the city running, watches every frame and updates all roads |
| `restoresave` / `restoreload` | Run with the RoadTypes structures removed from `assemblies.json`: saves while their rebuild from the save is under way, then boots into that save (with them removed again) and checks every one comes back |
| `night-perf` | Frame times with 24 lit gantries in view by day, at night, with our lights kept out of the volumetric fog, with the fixtures off and with the gantries removed |

Results go to `ModsData/SignBuilder/spike/results.json`, with screenshots next to it. The game's `Logs/UI.log`
shows UI errors (focus errors included). `Logs/SignBuilder.Mod.log` has Sign Builder's own log: bake timings and
long frames.

A crash inside the game leaves no stack trace, since its jobs are compiled by Burst. Run the same test with
`SPIKE_GAME_ARGS=--burst-disable-compilation` set: the crash becomes an exception with a stack trace in `Player.log`.

For the renderer alone, open `Resources/Renderer/preview.html` in a desktop browser (served over HTTP, so the
fonts load).
