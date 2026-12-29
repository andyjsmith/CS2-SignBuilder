import { bindValue, trigger } from "cs2/api";
import mod from "mod.json";

// C# side: SignBuilder.Systems.SignBuilderUISystem (binding group = mod id).
const group = mod.id;

export const editorOpen$ = bindValue<boolean>(group, "editorOpen", false);
/** JSON array of { id, name, builtIn, design }: built-in templates, then the player's own. */
export const templates$ = bindValue<string>(group, "templates", "[]");
/** JSON array of { id, name, builtIn, own, base, def }: the sign themes (countries / styles). */
export const themes$ = bindValue<string>(group, "themes", "[]");
/** The theme open in the theme builder: JSON { id, base, dir, def, templates, nonce }, pushed when it is opened and after each save; "" for none. */
export const themeDraft$ = bindValue<string>(group, "themeDraft", "");
/** The artwork and fonts in that theme's folder, kept up to date while it is open: JSON { images, fonts }. */
export const themeFiles$ = bindValue<string>(group, "themeFiles", "{}");
/** How the last theme builder action went: JSON { action, ok, id?, message?, nonce }. */
export const themeResult$ = bindValue<string>(group, "themeResult", "");
/** JSON { id: library }: the symbol libraries (arrows, diagram arrowheads, symbols) themes draw from. */
export const libraries$ = bindValue<string>(group, "libraries", "{}");
/** JSON { designs, kind: "posts" | "gantry" | "new", nonce } pushed when a placed structure is opened for editing. */
export const editingDesign$ = bindValue<string>(group, "editingDesign", "");
/** Status line from the tool. */
export const toolStatus$ = bindValue<string>(group, "toolStatus", "");
/** "off", "posts" (placing a roadside sign), "pickRoad" (choosing where a gantry goes) or "arrange". */
export const toolMode$ = bindValue<string>(group, "toolMode", "off");
/** JSON { free, angle, elevation, width, scale, posts } while placing posts or picking a road. */
export const placeInfo$ = bindValue<string>(group, "placeInfo", "{}");
/** JSON arrangement (lanes, deck, structure, posts, signs with x/w/h/slot/design, options) while arranging. */
export const arrangeInfo$ = bindValue<string>(group, "arrangeInfo", "");
/** True while a placed structure is being edited (its next build replaces it). */
export const replacing$ = bindValue<boolean>(group, "replacing", false);

/** Ctrl+Z ("undo") or Ctrl+Y ("redo") pressed while the editor is open: "<count> undo|redo" (read by C#: typed keys do not reach the page). */
export const undoKey$ = bindValue<string>(group, "undoKey", "");

export const setEditorOpen = (open: boolean) => trigger(group, "setEditorOpen", open);
/** Place one sign on roadside posts, or surface mounted (just the sign, placed like a prop on any surface). */
export const startPosts = (design: object, mount: "posts" | "surface" = "posts") => trigger(group, "startPosts", JSON.stringify({ design, mount }));
/** Pick a road for a gantry, starting with these signs (may be empty). */
export const startGantry = (designs: object[]) => trigger(group, "startGantry", JSON.stringify({ designs }));
/** Placement bar: free, road, rotateLeft, rotateRight, raise, lower, wider, narrower, smaller, larger. */
export const adjust = (action: string) => trigger(group, "adjust", action);
/** A number typed into the placement bar: "bottom", "lift", "elevation", "gap", "angle" or "scale" (percent). */
export const setPlaceValue = (field: string, value: number) => trigger(group, "setPlaceValue", field, value);
/** Arrangement panel operation, e.g. { op: "moveSign", index, x, snap }. */
export const arrange = (op: object) => trigger(group, "arrange", JSON.stringify(op));
/** Save an edited roadside sign where it stands. */
export const savePosts = (design: object, lights: boolean) => trigger(group, "savePosts", JSON.stringify({ design, lights }));
/** Stop the tool. */
export const cancelTool = () => trigger(group, "cancelTool");
export const saveTemplate = (name: string, design: object, id?: string) => trigger(group, "saveTemplate", JSON.stringify({ name, design, id }));
export const renameTemplate = (id: string, name: string) => trigger(group, "renameTemplate", id, name);
export const deleteTemplate = (id: string) => trigger(group, "deleteTemplate", id);
export const openTemplatesFolder = () => trigger(group, "openTemplatesFolder");
/** Opens ModsData/SignBuilder/Themes, where players add their own themes. */
export const openThemesFolder = () => trigger(group, "openThemesFolder");

/** Selected-object panel actions on a placed structure. */
export const editSelected = () => trigger(group, "editSelected");
export const moveSelected = () => trigger(group, "moveSelected");
export const duplicateSelected = () => trigger(group, "duplicateSelected");

/** Theme builder: makes a theme in the player's folder, blank or a copy of <from>, and opens it. */
export const createTheme = (request: { name: string; id: string; from?: string; templates?: boolean }) => trigger(group, "createTheme", JSON.stringify(request));
export const editTheme = (id: string) => trigger(group, "editTheme", id);
export const saveTheme = (payload: object) => trigger(group, "saveTheme", JSON.stringify(payload));
/** Moves the theme's folder to ModsData/SignBuilder/DeletedThemes. */
export const deleteTheme = (id: string) => trigger(group, "deleteTheme", id);
export const closeTheme = () => trigger(group, "closeTheme");
export const openThemeFolder = (id: string) => trigger(group, "openThemeFolder", id);
