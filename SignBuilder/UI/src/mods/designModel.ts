// Helpers for editing sign designs (see Resources/Renderer/renderer.js for the format).
// Items are addressed by dotted paths into nested "items" arrays: "2" or "0.1".

export type Item = { type: string; [key: string]: any };
export type Design = {
  id?: string;
  /** The design format it was made with: 1 (Sign Builder 1.0) keeps 1.0's arrows; 2 draws them from the theme's libraries. */
  formatVersion?: number;
  name?: string;
  scheme?: string;
  align?: string;
  items: Item[];
  [key: string]: any;
};

/** Gantry structure types and spans (C# LayoutOptions.Type / Span). */
export const STRUCTURES = [
  { id: "doubleTruss", label: "Double truss" },
  { id: "singleTruss", label: "Single truss" },
  { id: "curved", label: "Curved tube" },
  { id: "straight", label: "Straight tube" },
];
export const SPANS = [
  { id: "span", label: "Full span", hint: "Posts on both sides; click roads alongside in the world to span them too" },
  { id: "half", label: "Half span", hint: "From beside the road to its center line, with the second post in the median" },
  { id: "cantilever", label: "Cantilever", hint: "One post beside the road, an arm over the lanes" },
];
/** Summary for a support id such as "curved/cantilever/left" or "ground". */
export function supportLabel(id: string): string {
  if (id === "ground") return "Roadside posts";
  if (id === "surface") return "Prop, no posts";
  const [type, span, side] = id.split("/");
  const t = STRUCTURES.find((x) => x.id === type)?.label ?? type;
  const s = SPANS.find((x) => x.id === span)?.label.toLowerCase() ?? span ?? "";
  return `${t}, ${s}${side === "left" ? " (left side)" : ""}`;
}

export function clone<T>(value: T): T {
  return JSON.parse(JSON.stringify(value));
}

function split(path: string): number[] {
  return path === "" ? [] : path.split(".").map((p) => parseInt(p, 10));
}

/** The items array that contains the item at `path`, and its index. */
function parentOf(design: Design, path: string): { list: Item[]; index: number } | null {
  const parts = split(path);
  if (parts.length === 0) return null;
  let list = design.items;
  for (let i = 0; i < parts.length - 1; i++) {
    const next = list[parts[i]];
    if (!next || !next.items) return null;
    list = next.items;
  }
  return { list, index: parts[parts.length - 1] };
}

export function getItem(design: Design, path: string): Item | null {
  const p = parentOf(design, path);
  return p ? p.list[p.index] ?? null : null;
}

export function updateItem(design: Design, path: string, patch: Partial<Item>): Design {
  const next = clone(design);
  const p = parentOf(next, path);
  if (p && p.list[p.index]) p.list[p.index] = { ...p.list[p.index], ...patch };
  return next;
}

export function removeItem(design: Design, path: string): Design {
  const next = clone(design);
  const p = parentOf(next, path);
  if (p) p.list.splice(p.index, 1);
  return next;
}

export function moveItem(design: Design, path: string, delta: number): { design: Design; path: string } {
  const next = clone(design);
  const p = parentOf(next, path);
  if (!p) return { design, path };
  const target = p.index + delta;
  if (target < 0 || target >= p.list.length) return { design, path };
  const [item] = p.list.splice(p.index, 1);
  p.list.splice(target, 0, item);
  const parts = split(path);
  parts[parts.length - 1] = target;
  return { design: next, path: parts.join(".") };
}

/** Inserts after the selected item (inside the same row/stack), or at the end of the sign. */
export function insertItem(design: Design, selected: string | null, item: Item): { design: Design; path: string } {
  const next = clone(design);
  const p = selected ? parentOf(next, selected) : null;
  if (p) {
    p.list.splice(p.index + 1, 0, item);
    const parts = split(selected!);
    parts[parts.length - 1] = p.index + 1;
    return { design: next, path: parts.join(".") };
  }
  next.items.push(item);
  return { design: next, path: String(next.items.length - 1) };
}

/** Copies the part at <path> (with everything inside it) right after itself; returns the copy's path. */
export function duplicateItem(design: Design, path: string): { design: Design; path: string } {
  const item = getItem(design, path);
  if (!item) return { design, path };
  return insertItem(design, path, clone(item));
}

/** Where something is dropped relative to a target part: before it, after it, or inside it (rows and stacks). */
export type DropPosition = "before" | "after" | "inside";

function findPath(items: Item[], target: Item, prefix = ""): string | null {
  for (let i = 0; i < items.length; i++) {
    const path = prefix === "" ? String(i) : `${prefix}.${i}`;
    if (items[i] === target) return path;
    if (items[i].items) {
      const inner = findPath(items[i].items, target, path);
      if (inner) return inner;
    }
  }
  return null;
}

/** Moves the part at <from> next to (or into) the part at <target>; returns the new design and the moved part's path. */
export function moveTo(design: Design, from: string, target: string, position: DropPosition): { design: Design; path: string } {
  if (from === target || target.startsWith(from + ".")) return { design, path: from };
  const next = clone(design);
  const src = parentOf(next, from);
  const tgt = parentOf(next, target);
  if (!src || !tgt) return { design, path: from };
  const moving = src.list[src.index];
  const anchor = tgt.list[tgt.index];
  const fromParts = from.split(".");
  const oldParent = fromParts.length > 1 ? getItem(next, fromParts.slice(0, -1).join(".")) : null;
  src.list.splice(src.index, 1);
  if (position === "inside" && anchor.items) {
    anchor.items.push(moving);
  } else {
    const where = parentOf(next, findPath(next.items, anchor) ?? target);
    if (!where) return { design, path: from };
    where.list.splice(where.index + (position === "after" ? 1 : 0), 0, moving);
  }
  // A row emptied by dragging its last part out goes away.
  if (oldParent && oldParent.items && oldParent.items.length === 0) {
    const emptied = parentOf(next, findPath(next.items, oldParent) ?? "");
    if (emptied) emptied.list.splice(emptied.index, 1);
  }
  return { design: next, path: findPath(next.items, moving) ?? from };
}

/** A part's name in the parts list, as it reads on the sign; <labels> are the theme's route plate names. */
export function describe(item: Item, labels?: Record<string, string>): string {
  switch (item.type) {
    case "text": return item.text || "Empty text";
    case "shield": return `${labels?.[item.network] ?? "Shield"} ${item.number ?? ""}`.trim();
    case "symbol": return item.symbol ? `Symbol ${String(item.symbol).split("/").pop()!.replace(/-/g, " ")}` : "Symbol";
    case "chip": return "Chip";
    case "diagram": return `Diagram ${String(item.shape ?? "exit-left").replace("-", " ")}`;
    case "led": return (item.lines ?? []).filter((l: string) => l).join(" / ") || "LED text";
    case "panel": return item.side ? "Side panel" : "Panel";
    case "tab": return "Exit tab";
    case "arrow": return `Arrow ${String(item.direction ?? "up").replace("-", " ")}`;
    case "row": return "Row";
    case "column": return "Column";
    case "divider": return "Divider";
    default: return item.type;
  }
}

/** What a sign says, short enough for a heading: its first lines, or its shields; <index> names one that says nothing. */
export function titleOf(design: Design, index: number, labels?: Record<string, string>): string {
  const found: string[] = [], shields: string[] = [];
  const walk = (items: Item[]) => items.forEach((item) => {
    // Exit numbers are left out: neighboring signs often share them.
    if (item.type === "tab") return;
    if (item.type === "text" && item.text) found.push(item.text);
    if (item.type === "led") found.push(...(item.lines ?? []).filter((l: string) => l));
    if (item.type === "shield") shields.push(describe(item, labels));
    if (item.items) walk(item.items);
  });
  walk(design.items ?? []);
  // Longer lines first: "TO" or "EXIT ONLY" say less than a destination.
  const said = [...found.filter((t) => t.length > 5), ...shields, ...found.filter((t) => t.length <= 5)].slice(0, 2).join(", ");
  return said ? (said.length > 30 ? said.slice(0, 29) + "…" : said) : `Sign ${index + 1}`;
}

/** What kind of part this is, as the heading over its settings. */
export function kindOf(item: Item, labels?: Record<string, string>): string {
  switch (item.type) {
    case "text": return "Text";
    case "shield": return "Shield";
    case "symbol": return "Symbol";
    case "chip": return "Chip";
    case "diagram": return "Diagram";
    case "led": return "LED text";
    case "panel": return item.side ? "Side panel" : "Panel";
    case "tab": return "Exit tab";
    case "arrow": return "Arrow";
    case "row": return "Row";
    case "column": return "Column";
    case "divider": return "Divider";
    default: return item.type;
  }
}

/** Flattened list of (path, item, depth) for the outline. */
export function outline(design: Design): { path: string; item: Item; depth: number }[] {
  const out: { path: string; item: Item; depth: number }[] = [];
  const walk = (items: Item[], prefix: string, depth: number) =>
    items.forEach((item, i) => {
      const path = prefix === "" ? String(i) : `${prefix}.${i}`;
      out.push({ path, item, depth });
      if (item.items) walk(item.items, path, depth + 1);
    });
  walk(design.items, "", 0);
  return out;
}
