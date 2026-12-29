import { Design, Item, clone } from "./designModel";

// Sign themes (see Resources/Themes/<id>/theme.json): everything country-specific the editor offers.

/** <file>: in the theme's folder, or "@theme/path" for another's; none for a font the game ships. <optional>: dropped when its file is missing. */
export type ThemeFont = { family: string; label?: string; hidden?: boolean; file?: string; weight?: string; scale?: number; offset?: number; optional?: boolean };
/** <group>: the plate's category in the shield picker (e.g. "States"); a theme with grouped plates offers the picker instead of buttons. */
export type ThemeShield = PlateStyle & {
  label?: string; group?: string; prefix?: string; default?: string; wide?: number; wideFont?: string;
  /** The color of the square panel the plate is mounted on when it stands alone (route markers); none for a plate cut to its shape. */
  backing?: string;
  /** Settings that replace these on light backgrounds, for three-character numbers and for one-character numbers. */
  onLight?: PlateStyle; onWide?: PlateStyle; onSingle?: PlateStyle;
};
/** How a plate is drawn (see ThemeTemplate/README.md); sizes are × its height. */
export type PlateStyle = {
  shape?: string; img?: string; wideImg?: string; aspect?: number; bg?: string; fg?: string; border?: string; borderWidth?: number;
  num?: number; top?: number; dx?: number; font?: string; radius?: number; padX?: number; minAspect?: number;
};
export type ThemeDef = {
  id: string;
  name?: string;
  description?: string;
  /** The unit of every size: inches (the default) or millimeters. */
  units?: "in" | "mm";
  defaults?: {
    font?: string; textHeight?: number; shieldHeight?: number; arrowHeight?: number; scheme?: string;
    border?: number; cornerRadius?: number; lineGap?: number; margin?: number; itemGap?: number;
  };
  fonts?: ThemeFont[];
  schemes?: Record<string, { bg: string; fg: string; label?: string }>;
  shields?: Record<string, ThemeShield>;
  exitTab?: { font?: string };
  /** Ready-made combinations of the basic parts that suit the theme's signs ("Add preset"). */
  presets?: { label: string; item: Item; insert?: "first" }[];
  laneWidth?: number;
  /** The symbol libraries the theme draws its arrows and symbols from ("mutcd", or "mutcd/overhead" for one arrow category). */
  libraries?: string[];
};
/** <own>: one of the player's own themes, which the theme builder can change. */
export type Theme = { id: string; name: string; builtIn: boolean; own?: boolean; base: string; def: ThemeDef };

/** A symbol from a library, read from its SVG: drawn in its view box; "currentColor" parts take the legend color. */
export type LibrarySymbol = {
  name: string; category?: string; number?: string; viewBox: number[];
  parts: { d: string; fill: string; transform?: string; rule?: string }[];
};
/** A symbol library (Resources/Symbols/<id>/library.json): arrows by category, a diagram arrowhead, symbols. */
export type SymbolLibrary = {
  id: string; name: string; description?: string; legend?: string[]; arrows?: Record<string, any>; symbols?: Record<string, LibrarySymbol>;
};
/** The design format new signs get (C# Formats.Design). */
export const DESIGN_FORMAT = 2;

/** Millimeters or inches per inch: sizes in the code are inches. */
export const unitScale = (def?: ThemeDef) => (def?.units === "mm" ? 25.4 : 1);

export const themeOf = (themes: Theme[], design: Design): Theme | undefined =>
  themes.find((t) => t.id === (design.theme ?? "us")) ?? themes.find((t) => t.id === "us") ?? themes[0];


/** The names of a theme's route plates, by network. */
export const shieldLabels = (theme?: Theme): Record<string, string> =>
  Object.fromEntries(Object.entries(theme?.def.shields ?? {}).map(([id, s]) => [id, s.label ?? id]));

/**
 * The basic parts every theme has, sized and colored for the theme: text at its letter height, its first route plate,
 * a panel in its yellow (or white), a tab with exit text where the theme has exit tabs.
 */
export function baseParts(theme?: Theme, markers = false): { label: string; item: Item }[] {
  return markers ? markerParts(theme) : signParts(theme);
}

/** Whether a design is a route marker sign: plates standing alone on a post, without a panel. */
export const isMarkers = (design: Design) => design.board === "markers";

/** The parts of a route marker sign, sized to go with its route plates. Tabs, panels and dividers belong to a sign's panel. */
function markerParts(theme?: Theme): { label: string; item: Item }[] {
  const plate = theme?.def.defaults?.shieldHeight ?? 36;
  const sizes: Record<string, number> = { Text: 0.24, Arrow: 0.36, Symbol: 0.5, "LED text": 0.2, Diagram: 0.9 };
  return signParts(theme).filter((p) => !["Exit tab", "Panel", "Divider"].includes(p.label)).map((p) => {
    const height = sizes[p.label] ? Math.round(plate * sizes[p.label] * 10) / 10 : undefined;
    return { label: p.label, item: { ...p.item, ...(height ? { height } : {}), ...(p.label === "Text" ? { text: "NORTH" } : {}) } };
  });
}

function signParts(theme?: Theme): { label: string; item: Item }[] {
  const d = theme?.def;
  const th = d?.defaults?.textHeight ?? 16;
  const first = Object.keys(d?.shields ?? {})[0];
  const schemes = d?.schemes ?? {};
  const small = Math.round(th * 0.75 * 10) / 10;
  const tabFont = d?.exitTab?.font;
  return [
    { label: "Text", item: { type: "text", text: "Destination", height: th } },
    { label: "Shield", item: { type: "shield", network: first, number: (d?.shields ?? {})[first]?.default ?? "1", height: d?.defaults?.shieldHeight } },
    { label: "Arrow", item: { type: "arrow", direction: "up", height: d?.defaults?.arrowHeight } },
    { label: "Symbol", item: { type: "symbol", height: d?.defaults?.shieldHeight } },
    { label: "Diagram", item: { type: "diagram", shape: "exit-left", lanes: 2, exitLanes: 1, sharedLanes: 1, height: Math.round((d?.defaults?.arrowHeight ?? 24) * 2.2) } },
    { label: "LED text", item: { type: "led", lines: ["ACCIDENT AHEAD"], height: small } },
    { label: "Divider", item: { type: "divider" } },
    { label: "Row", item: { type: "row", align: "center", items: [] } },
    { label: "Column", item: { type: "column", align: "center", items: [] } },
    { label: "Chip", item: { type: "chip", scheme: schemes.white ? "white" : undefined, items: [{ type: "text", text: "Text", height: small }] } },
    { label: "Panel", item: { type: "panel", scheme: schemes.yellow ? "yellow" : schemes.white ? "white" : undefined, align: "center", items: [] } },
    { label: "Exit tab", item: { type: "tab", align: "right", items: [{ type: "text", text: tabFont ? "EXIT 1" : "1", height: tabFont ? 10 * unitScale(d) : Math.round(th * 0.65 * 10) / 10, font: tabFont }] } },
  ];
}

/** A new sign in the theme: its default colors and one line of text. */
export function blankFor(theme?: Theme): Design {
  const d = theme?.def;
  return {
    formatVersion: DESIGN_FORMAT,
    theme: theme?.id ?? "us",
    scheme: d?.defaults?.scheme ?? "green",
    items: [{ type: "text", text: "Destination", height: d?.defaults?.textHeight ?? 16 }],
  };
}

const LENGTHS = ["height", "width", "minWidth", "padding", "gap", "radius", "thickness", "borderWidth", "cornerRadius"];
/** A part (or sign) with every length × <k>, its parts included. */
export function scaleItem<T extends { items?: Item[]; [key: string]: any }>(item: T, k: number): T {
  const scaled = (v: any) => (typeof v === "number" ? Math.round(v * k * 100) / 100 : v);
  const out: any = { ...item };
  for (const key of LENGTHS) if (key in out) out[key] = scaled(out[key]);
  // A part's margins are per side; a sign's is one number. "border" is a width only as a number (a sign's).
  if (out.margin && typeof out.margin === "object") out.margin = Object.fromEntries(Object.entries(out.margin).map(([side, v]) => [side, scaled(v)]));
  else if ("margin" in out) out.margin = scaled(out.margin);
  if ("border" in out) out.border = scaled(out.border);
  if (out.items) out.items = out.items.map((i: Item) => scaleItem(i, k));
  return out;
}
export const scaleDesign = (design: Design, k: number): Design => scaleItem(design, k);

/**
 * Moves a sign to another theme. Themes measure in the same unit (inches) unless one uses millimeters, so sizes carry
 * over as they are, or converted from the unit of <from>; colors, fonts and plates the new theme lacks fall back to its
 * defaults. Text carries over unchanged.
 */
export function convertDesign(design: Design, to: Theme, from?: Theme): Design {
  const k = from ? unitScale(to.def) / unitScale(from.def) : 1;
  const d = k === 1 ? clone(design) : scaleDesign(clone(design), k);
  const fonts = new Set((to.def.fonts ?? []).map((f) => f.family));
  const shields = Object.keys(to.def.shields ?? {});
  const fix = (obj: any) => {
    if (obj.font && !fonts.has(obj.font)) delete obj.font;
    if (obj.type === "shield" && !shields.includes(obj.network)) obj.network = shields[0];
    if (obj.scheme && !(to.def.schemes ?? {})[obj.scheme]) delete obj.scheme;
    (obj.items ?? []).forEach(fix);
  };
  fix(d);
  d.theme = to.id;
  d.scheme = d.scheme && (to.def.schemes ?? {})[d.scheme] ? d.scheme : to.def.defaults?.scheme ?? Object.keys(to.def.schemes ?? {})[0];
  return d;
}
