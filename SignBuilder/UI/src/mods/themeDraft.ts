import { Design, Item, clone } from "./designModel";
import { SymbolLibrary, Theme, ThemeDef, ThemeFont, ThemeShield, convertDesign, scaleDesign, scaleItem, unitScale } from "./themeModel";

// The theme being made in the theme builder (ThemeBuilder.tsx): theme.json as written (so anything the builder does not
// know is kept), its templates, and the functions that change and check it.

/** An artwork or font file in the theme's folder (C# ThemeFiles.Files). <v> changes when the file does. */
export type ThemeFile = { path: string; v: string; aspect?: number; name?: string; scale?: number; offset?: number; error?: string };
export type ThemeFiles = { images: ThemeFile[]; fonts: ThemeFile[] };
/** <file>: the template's file once saved; <changed>: to be written by the next save. */
export type DraftTemplate = { file?: string; name: string; design: Design; changed?: boolean };
export type ThemeDraft = {
  id: string; base: string; dir: string; nonce?: string;
  def: ThemeDef;
  templates: DraftTemplate[];
  /** Files of removed templates, deleted by the next save. */
  removed: string[];
};

export const readDraft = (json: string): ThemeDraft | null => {
  try {
    const d = JSON.parse(json);
    return d?.def ? { ...d, templates: d.templates ?? [], removed: [] } : null;
  } catch { return null; }
};

/** What saving would write, for "has anything changed?". */
export const draftState = (d: ThemeDraft) => JSON.stringify([d.def, d.templates.map((t) => [t.file, t.name, t.design]), d.removed]);

export const savePayload = (d: ThemeDraft) => ({
  id: d.id, def: d.def, removed: d.removed, templates: d.templates.filter((t) => t.changed || !t.file).map(({ file, name, design }) => ({ file, name, design })),
});

// ---------------------------------------------------------------- new themes

/** A theme id from a name ("Süd-Stadt 2" is "sud-stadt-2"), different from every theme there is. */
export function idFor(name: string, themes: Theme[]): string {
  let plain = name;
  try { plain = name.normalize("NFD").replace(/[̀-ͯ]/g, ""); } catch { /* accents become dashes */ }
  const stem = plain.toLowerCase().replace(/[^a-z0-9]+/g, "-").replace(/^-+|-+$/g, "").slice(0, 34).replace(/-+$/, "") || "my-theme";
  const taken = new Set(themes.map((t) => t.id.toLowerCase()));
  let id = stem;
  for (let n = 2; taken.has(id); n++) id = `${stem}-${n}`;
  return id;
}

// ---------------------------------------------------------------- drawing the draft

/** The id the draft is drawn under, so it never replaces the saved theme that signs in the designer use. */
export const DRAFT_ID = "__draft";

/** A theme's font that another may borrow: a font the game ships, or a built-in theme's file ("@us/fonts/..."). */
export type SharedFont = { font: ThemeFont; theme: string };
export function sharedFonts(themes: Theme[]): SharedFont[] {
  const out: SharedFont[] = [];
  const seen = new Set<string>();
  for (const t of themes.filter((x) => x.builtIn)) {
    for (const f of t.def.fonts ?? []) {
      // A resolved URL: borrowed itself, or supplied by this player (others would not have it).
      if (f.file && /^[a-z]+:\/\//.test(f.file)) continue;
      const font: ThemeFont = f.file ? { ...f, file: `@${t.id}/${f.file}` } : { ...f };
      delete font.hidden;
      delete font.optional;
      const key = font.file ?? `${font.family}/${font.weight ?? ""}`;
      if (seen.has(key)) continue;
      seen.add(key);
      out.push({ font, theme: t.name });
    }
  }
  return out;
}

const fileOf = (list: ThemeFile[], path?: string) => list.find((f) => f.path === (path ?? "").replace(/\\/g, "/"));

/** Where a font's file is: its URL, "" for a font the game ships, or null when there is no such file. */
function fontUrl(font: ThemeFont, files: ThemeFiles, themes: Theme[]): string | null {
  if (!font.file) return "";
  if (font.file.startsWith("@")) {
    const slash = font.file.indexOf("/");
    const owner = themes.find((t) => t.id === font.file!.slice(1, slash));
    return owner ? owner.base + font.file.slice(slash + 1) : null;
  }
  return fileOf(files.fonts, font.file) ? font.file : null;
}

/** The draft as the renderer takes it: fonts found, artwork with its version (a changed file shows at once). */
export function resolveDraft(draft: ThemeDraft, files: ThemeFiles, themes: Theme[]): Theme {
  const def = clone(draft.def);
  def.id = DRAFT_ID;
  def.fonts = (def.fonts ?? []).filter((f) => {
    const url = fontUrl(f, files, themes);
    if (url) f.file = url;
    return url != null;
  });
  const artwork = (s: any) => {
    for (const key of ["img", "wideImg"]) {
      const file = fileOf(files.images, s[key]);
      if (file) s[key] = `${file.path}?v=${file.v}`;
      else delete s[key];
    }
  };
  for (const s of Object.values(def.shields ?? {})) {
    artwork(s);
    for (const layer of ["onLight", "onWide", "onSingle"] as const) if (s[layer]) artwork(s[layer]);
    // No artwork chosen yet: a plain plate stands in for it.
    if ((s.shape === "img" || !s.shape) && !s.img) s.shape = "rect";
  }
  return { id: DRAFT_ID, name: def.name ?? "", builtIn: false, base: draft.base, def };
}

/** A design drawn with the draft theme. */
export const inDraft = (design: Design): Design => ({ ...design, theme: DRAFT_ID });

/** A sign that shows most of a theme: a tab, its first plates, text, an arrow and a panel. */
export function sampleSign(def: ThemeDef, scheme?: string): Design {
  const plates = Object.entries(def.shields ?? {}).slice(0, 2);
  const schemes = Object.keys(def.schemes ?? {});
  const used = scheme ?? def.defaults?.scheme ?? schemes[0];
  const panel = ["yellow", "white", ...schemes].find((s) => s !== used && schemes.includes(s));
  const th = def.defaults?.textHeight ?? 16;
  return {
    formatVersion: 2, theme: DRAFT_ID, scheme: used, align: "center",
    items: [
      { type: "tab", align: "right", items: [{ type: "text", text: def.exitTab?.font ? "EXIT 12" : "12", height: th * 0.65 }] },
      { type: "row", items: [...plates.map(([network, s]) => ({ type: "shield", network, number: s.default ?? "1" })), { type: "text", text: "North" }] },
      { type: "text", text: "Capital City" },
      { type: "row", items: [{ type: "text", text: "Airport" }, { type: "arrow", direction: "up-right" }] },
      ...(panel ? [{ type: "panel", scheme: panel, items: [{ type: "text", text: "Right lane", height: th * 0.75 }] }] : []),
    ],
  };
}

// ---------------------------------------------------------------- keyed lists (colors and plates keep their order)

/** A key not yet used in <obj>: "plate-1", "plate-2"... Signs store it, so it never changes; players see labels. */
export function freeKey(obj: Record<string, unknown> | undefined, stem: string): string {
  let n = 1;
  while (obj && `${stem}-${n}` in obj) n++;
  return `${stem}-${n}`;
}

export function moveKey<T>(obj: Record<string, T>, key: string, delta: number): Record<string, T> {
  const keys = Object.keys(obj);
  const i = keys.indexOf(key), to = i + delta;
  if (i < 0 || to < 0 || to >= keys.length) return obj;
  keys.splice(to, 0, keys.splice(i, 1)[0]);
  return Object.fromEntries(keys.map((k) => [k, obj[k]]));
}

export function insertAfter<T>(obj: Record<string, T>, after: string | null, key: string, value: T): Record<string, T> {
  const entries = Object.entries(obj);
  const i = entries.findIndex(([k]) => k === after);
  entries.splice(i < 0 ? entries.length : i + 1, 0, [key, value]);
  return Object.fromEntries(entries);
}

export function moveAt<T>(list: T[], index: number, delta: number): T[] {
  const to = index + delta;
  if (to < 0 || to >= list.length) return list;
  const next = [...list];
  next.splice(to, 0, next.splice(index, 1)[0]);
  return next;
}

// ---------------------------------------------------------------- plates

/** What a plate's settings apply to: every number, or (over those) one kind of number or background. */
export type PlateLayer = "base" | "onSingle" | "onWide" | "onLight";

/** A plate's settings as drawn for <layer> (as renderShield merges them). */
export function plateFor(plate: ThemeShield, layer: PlateLayer): ThemeShield {
  if (layer === "base") return plate;
  const s: ThemeShield = { ...plate, ...(plate[layer] ?? {}) };
  if (layer === "onWide" && (plate.wide ?? 1) > 1) {
    if (plate.wideFont) s.font = plate.wideFont;
    if (plate.wideImg) s.img = plate.wideImg;
  }
  return s;
}

/**
 * Changes a plate's settings for <layer>. A setting that ends up the same as for every number is dropped from the
 * layer, so it follows later changes there; undefined takes a setting back.
 */
export function setPlate(plate: ThemeShield, layer: PlateLayer, patch: Partial<ThemeShield>): ThemeShield {
  const tidy = (obj: any) => { for (const k of Object.keys(obj)) if (obj[k] === undefined) delete obj[k]; return obj; };
  if (layer === "base") return tidy({ ...plate, ...patch });
  const over: any = { ...(plate[layer] ?? {}), ...patch };
  for (const k of Object.keys(patch)) if (over[k] === (plate as any)[k]) delete over[k];
  const next: ThemeShield = { ...plate, [layer]: tidy(over) };
  // 1.0's "wideFont" would win over this layer's font.
  if (layer === "onWide" && "font" in patch) delete next.wideFont;
  if (Object.keys(over).length === 0) delete next[layer];
  return next;
}

/** Whether <layer> changes anything. */
export const hasLayer = (plate: ThemeShield, layer: PlateLayer): boolean =>
  layer === "base" ? false
    : Object.keys(plate[layer] ?? {}).length > 0 || (layer === "onWide" && ((plate.wide ?? 1) > 1 || !!plate.wideImg || !!plate.wideFont));

export function clearLayer(plate: ThemeShield, layer: PlateLayer): ThemeShield {
  if (layer === "base") return plate;
  const next = { ...plate };
  delete next[layer];
  if (layer === "onWide") { delete next.wide; delete next.wideImg; delete next.wideFont; }
  return next;
}

const round = (v: number, d = 4) => Math.round(v * 10 ** d) / 10 ** d;

/**
 * Sets a plate's artwork and the plate's shape from it. Wider artwork for three-character numbers is the plate's
 * "wideImg", which light backgrounds can replace too; artwork of the same shape is an ordinary setting.
 */
export function setArtwork(plate: ThemeShield, layer: PlateLayer, file: ThemeFile | null, images: ThemeFile[]): ThemeShield {
  if (layer === "onWide") {
    const next = { ...plate };
    delete next.wide;
    delete next.wideImg;
    const ratio = file ? (file.aspect ?? 1) / (plate.aspect ?? 1) : 1;
    if (file && ratio > 1.01) {
      next.wide = round(ratio);
      next.wideImg = file.path;
      return setPlate(next, "onWide", { img: undefined });
    }
    return setPlate(next, "onWide", { img: file?.path });
  }
  if (layer !== "base") return setPlate(plate, layer, { img: file?.path });
  const next: ThemeShield = { ...plate, img: file?.path, aspect: file?.aspect ?? plate.aspect };
  if (!file) delete next.img;
  // The wide artwork keeps its own shape.
  const wide = fileOf(images, plate.wideImg);
  if (wide?.aspect && next.aspect) next.wide = Math.max(1.01, round(wide.aspect / next.aspect));
  return next;
}

/** A new plate of a shape, ready to look at. */
export const newPlate = (shape: string, label: string): ThemeShield => ({
  img: { label, shape: "img", aspect: 1, fg: "#ffffff", num: 0.5, top: 0.3, default: "1" },
  rect: { label, shape: "rect", bg: "#f5c400", fg: "#111111", border: "#111111", num: 0.6, radius: 0.12, default: "1" },
  ellipse: { label, shape: "ellipse", bg: "#ffffff", fg: "#111111", border: "#111111", aspect: 1.3, num: 0.55, top: 0.22, default: "1" },
  plain: { label, shape: "plain", fg: "#f5c400", num: 0.8, default: "1", prefix: "A" },
}[shape] ?? { label, shape });

// ---------------------------------------------------------------- units

const SIZES = { textHeight: 16, shieldHeight: 36, arrowHeight: 24, border: 2, cornerRadius: 12 };
/** The renderer's defaults, for sizes a theme leaves out (inches; the ratios have no unit). */
export const DEFAULT_SIZES: Record<string, number> = { ...SIZES, lineGap: 0.75, margin: 0.75, itemGap: 0.6 };
/** Changes the unit of a theme's sizes; every sign in it (presets, templates) keeps its real size. */
export function convertUnits(draft: ThemeDraft, units: "in" | "mm"): ThemeDraft {
  const k = unitScale({ ...draft.def, units }) / unitScale(draft.def);
  if (k === 1) return draft;
  const def = clone(draft.def);
  const defaults: any = { ...(def.defaults ?? {}) };
  const decimals = units === "mm" ? 1 : 2;
  for (const key of Object.keys(SIZES)) defaults[key] = round((defaults[key] ?? (SIZES as any)[key] * unitScale(draft.def)) * k, decimals);
  def.defaults = defaults;
  if (def.laneWidth) def.laneWidth = round(def.laneWidth * k, decimals);
  def.units = units;
  def.presets = (def.presets ?? []).map((p) => ({ ...p, item: scaleItem(p.item, k) }));
  return { ...draft, def, templates: draft.templates.map((t) => ({ ...t, design: scaleDesign(t.design, k), changed: true })) };
}

// ---------------------------------------------------------------- taking signs into the theme

/** A sign of any theme as one of the draft's: its colors, fonts and plates where the draft has them, else the defaults. */
export function adopt(design: Design, draft: ThemeDraft, themes: Theme[]): Design {
  const from = themes.find((t) => t.id === design.theme);
  const to: Theme = { id: draft.id, name: draft.def.name ?? draft.id, builtIn: false, base: draft.base, def: draft.def };
  // A sign of this theme is measured in the saved theme's unit, which the draft may have changed.
  const d = convertDesign(design, to, from);
  delete d.id;
  return d;
}

// ---------------------------------------------------------------- checks

export type Section = "general" | "colors" | "fonts" | "sizes" | "plates" | "symbols" | "presets" | "templates";
/** <blocks>: the theme cannot be saved like this; otherwise signs still draw, with something missing. <key>: the color, plate or font it is about. */
export type Issue = { section: Section; text: string; blocks?: boolean; key?: string };

const luminance = (hex?: string): number | null => {
  const m = /^#([0-9a-f]{3}|[0-9a-f]{6})$/i.exec(hex ?? "");
  if (!m) return null;
  const h = m[1].length === 3 ? m[1].replace(/./g, "$&$&") : m[1];
  const [r, g, b] = [0, 2, 4].map((i) => {
    const c = parseInt(h.substr(i, 2), 16) / 255;
    return c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
};
/** WCAG contrast ratio (1 to 21), or null for colors that are not plain hex. */
export const contrast = (a?: string, b?: string): number | null => {
  const x = luminance(a), y = luminance(b);
  return x == null || y == null ? null : (Math.max(x, y) + 0.05) / (Math.min(x, y) + 0.05);
};

/** Colors, plates, fonts and libraries that parts name but the theme does not have. */
function missingIn(items: Item[], def: ThemeDef): string[] {
  const out = new Set<string>();
  const fonts = new Set((def.fonts ?? []).map((f) => f.family));
  const walk = (list: Item[]) => list.forEach((i) => {
    if (i.scheme && !(def.schemes ?? {})[i.scheme]) out.add(`the color "${i.scheme}"`);
    if (i.font && !fonts.has(i.font)) out.add(`the font "${i.font}"`);
    if (i.type === "shield" && i.network && !(def.shields ?? {})[i.network]) out.add(`the plate "${i.network}"`);
    walk(i.items ?? []);
  });
  walk(items);
  return Array.from(out);
}

export function checkDraft(draft: ThemeDraft, files: ThemeFiles, themes: Theme[], libraries: Record<string, SymbolLibrary>): Issue[] {
  const { def } = draft;
  const out: Issue[] = [];
  const add = (section: Section, text: string, key?: string, blocks?: boolean) => out.push({ section, text, key, blocks });
  if (!(def.name ?? "").trim()) add("general", "The theme needs a name.", undefined, true);

  const schemes = Object.entries(def.schemes ?? {});
  if (schemes.length === 0) add("colors", "The theme needs at least one sign color.", undefined, true);
  else if (!def.defaults?.scheme || !def.schemes![def.defaults.scheme]) add("colors", "No default color is set: new signs take the first one.");
  schemes.forEach(([id, s]) => {
    const c = contrast(s.bg, s.fg);
    if (c != null && c < 2) add("colors", `${s.label ?? id}: the legend is hard to read on its background.`, id);
  });

  const fonts = def.fonts ?? [];
  const families = new Set(fonts.map((f) => f.family));
  if (fonts.length === 0) add("fonts", "The theme has no fonts: text is drawn in the game's own font.");
  else if (!def.defaults?.font || !families.has(def.defaults.font)) add("fonts", "No default font is set.");
  fonts.forEach((f, i) => {
    const file = f.file && !f.file.startsWith("@") ? fileOf(files.fonts, f.file) : undefined;
    const url = fontUrl(f, files, themes);
    if (url == null) { if (!f.optional) add("fonts", `${f.label ?? f.family}: the file ${f.file} is missing.`, f.family); }
    else if (file?.error) add("fonts", `${f.label ?? f.family}: ${file.error}.`, f.family);
    if (fonts.findIndex((o) => o.family === f.family) !== i) add("fonts", `Two fonts are both named "${f.family}" inside the theme: only one is used.`, f.family);
    // The page keeps one font per family name, whichever theme's comes first.
    const clash = url ? themes.find((t) => t.id !== draft.id && (t.def.fonts ?? []).some((o) => o.family === f.family && o.file && (/^[a-z]+:\/\//.test(o.file) ? o.file : t.base + o.file) !== (/^[a-z]+:\/\//.test(url) ? url : draft.base + url))) : undefined;
    if (clash && file) add("fonts", `${f.label ?? f.family}: the theme "${clash.name}" has another font with this name, which may be drawn instead.`, f.family);
  });
  if (def.exitTab?.font && !families.has(def.exitTab.font)) add("fonts", `The font for tabs, "${def.exitTab.font}", is not in the theme.`);

  const plates = Object.entries(def.shields ?? {});
  if (plates.length === 0) add("plates", "The theme has no route plates.");
  plates.forEach(([id, p]) => {
    const name = p.label ?? id;
    const artwork: [string, string | undefined][] = [["artwork", p.img], ["wide artwork", p.wideImg], ["artwork for light backgrounds", p.onLight?.img], ["wide artwork for light backgrounds", p.onLight?.wideImg],
      ["artwork for long numbers", p.onWide?.img], ["artwork for one-digit numbers", p.onSingle?.img]];
    if ((p.shape === "img" || !p.shape) && !p.img) add("plates", `${name}: no artwork chosen.`, id);
    [["", p], [" on light signs", { ...p, ...p.onLight }]].forEach(([where, style]: any, i) => {
      if ((style.shape !== "rect" && style.shape !== "ellipse") || (i === 1 && !p.onLight)) return;
      const c = style.fg ? contrast(style.bg ?? "#ffffff", style.fg) : null;
      if (c != null && c < 2) add("plates", `${name}: the number is hard to read on its plate${where}.`, id);
    });
    artwork.forEach(([what, path]) => {
      if (!path) return;
      const file = fileOf(files.images, path);
      if (!file) add("plates", `${name}: the ${what}, ${path}, is missing.`, id);
      else if (file.error) add("plates", `${name}: the ${what}, ${path}: ${file.error}.`, id);
      else if (/[^\w\-. /()]/.test(path)) add("plates", `${name}: rename ${path} using plain letters, digits, dashes and dots, or the game may not find it.`, id);
    });
    [p.font, p.wideFont, p.onLight?.font, p.onWide?.font, p.onSingle?.font].forEach((f) => { if (f && !families.has(f)) add("plates", `${name}: its font, "${f}", is not in the theme.`, id); });
  });

  (def.libraries ?? []).forEach((entry) => {
    const [lib, only] = entry.split("/");
    if (!libraries[lib]) add("symbols", `The symbol library "${lib}" is not installed.`, entry);
    else if (only && !libraries[lib].arrows?.[only]) add("symbols", `${libraries[lib].name} has no "${only}" arrows.`, entry);
  });

  (def.presets ?? []).forEach((p, i) => {
    const missing = missingIn([p.item], def);
    if (missing.length) add("presets", `Preset "${p.label}" uses ${missing.join(", ")}, which the theme does not have.`, String(i));
  });
  draft.templates.forEach((t, i) => {
    const missing = missingIn([{ type: "sign", items: t.design.items ?? [], scheme: t.design.scheme, font: t.design.font }], def);
    if (missing.length) add("templates", `Template "${t.name}" uses ${missing.join(", ")}, which the theme does not have.`, String(i));
  });
  // One message each, problems that stop a save first.
  return out.filter((x, i) => out.findIndex((y) => y.text === x.text) === i).sort((a, b) => Number(!!b.blocks) - Number(!!a.blocks));
}
