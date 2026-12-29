import { useMemo, useRef, useState } from "react";
import { Choice, ColorBox, Field, NumberBox, Option, Select, TextBox } from "./Controls";
import { clone, Design } from "./designModel";
import { ThemeShieldIcon } from "./Icons";
import { SignPreview } from "./SignPreview";
import {
  DRAFT_ID, PlateLayer, clearLayer, freeKey, hasLayer, insertAfter, moveKey, newPlate, plateFor, setArtwork, setPlate,
} from "./themeDraft";
import { Hint, ListRow, RowActions, SectionProps, fontOptions } from "./ThemeSections";
import { Theme, ThemeShield, unitScale } from "./themeModel";
import styles from "./SignEditor.module.scss";

// The theme builder's route plates: their settings, and a large preview the number can be dragged on.

const SHAPES: Option[] = [
  { value: "img", label: "Artwork", title: "Your own SVG or PNG, with the number drawn on top" },
  { value: "rect", label: "Box", title: "A colored box as wide as its text, with rounded corners and a border" },
  { value: "ellipse", label: "Oval", title: "A colored oval" },
  { value: "plain", label: "Text only", title: "Colored text without a plate" },
];
const LAYERS: Option[] = [
  { value: "base", label: "All numbers" },
  { value: "onSingle", label: "One digit", title: "Only what is different for one-character numbers" },
  { value: "onWide", label: "Three digits", title: "Only what is different for numbers of three characters or more" },
  { value: "onLight", label: "Light signs", title: "Only what is different on white, yellow and other light signs" },
];
const LAYER_HINT: Record<PlateLayer, string> = {
  base: "These settings apply to every number, unless one of the other tabs changes them.",
  onSingle: "Changes here apply only to one-character numbers. Everything else follows All numbers.",
  onWide: "Changes here apply only to numbers of three characters or more. Everything else follows All numbers.",
  onLight: "Changes here apply only on light sign colors, such as white and yellow. Everything else follows All numbers.",
};

/** A number to show the plate with, of the length <layer> is about. */
export const sampleNumber = (plate: ThemeShield | undefined, layer: PlateLayer): string => {
  const own = plate?.default ?? "1";
  if (layer === "onSingle") return own.length === 1 ? own : "5";
  if (layer === "onWide") return own.length >= 3 ? own : "405";
  return own.length === 2 ? own : "95";
};

export type PlateSelection = { key: string | null; layer: PlateLayer };
/** Which artwork the picker is choosing: the layer's own, or the wide artwork for light backgrounds. */
export type ArtworkTarget = "layer" | "wideOnLight";

export const PlatesSection = (props: SectionProps & { at: PlateSelection; onAt: (at: PlateSelection) => void; onPickArtwork: (target: ArtworkTarget) => void }) => {
  const { def } = props.draft;
  const shields = def.shields ?? {};
  const keys = Object.keys(shields);
  const [adding, setAdding] = useState(false);
  const { layer } = props.at;
  const key = props.at.key && shields[props.at.key] ? props.at.key : keys[0];
  const plate = key ? shields[key] : undefined;
  const change = (fn: (p: ThemeShield) => ThemeShield) => props.editDef((d) => { if (d.shields?.[key]) d.shields[key] = fn(d.shields[key]); });
  const set = (patch: Partial<ThemeShield>) => change((p) => setPlate(p, layer, patch));
  const setBase = (patch: Partial<ThemeShield>) => change((p) => setPlate(p, "base", patch));
  const insert = (after: string | null, value: ThemeShield) => {
    const made = freeKey(shields, "plate");
    props.editDef((d) => { d.shields = insertAfter(d.shields ?? {}, after, made, value); });
    props.onAt({ key: made, layer: "base" });
  };
  const s = plate ? plateFor(plate, layer) : undefined;
  const shape = s?.shape ?? (s?.img ? "img" : "rect");
  const number = (label: string, field: keyof ThemeShield, fallback: number, o: { min?: number; max?: number; step?: number } = {}) => (
    <Field label={label}>
      <NumberBox compact value={Math.round(((s as any)?.[field] ?? fallback) * 1000) / 1000} min={o.min ?? 0} max={o.max ?? 3} step={o.step ?? 0.01} decimals={3}
        onChange={(v) => set({ [field]: v })} />
    </Field>
  );
  const color = (label: string, field: "bg" | "fg" | "border", fallback: string) => (
    <Field label={label}><ColorBox key={`${key} ${layer} ${field}`} value={s?.[field] ?? fallback} onChange={(c) => set({ [field]: c })} /></Field>
  );
  return (
    <div className={styles.platesPage}>
      <div className={styles.platesList}>
        {keys.map((id) => (
          <ListRow key={id} on={id === key} onClick={() => props.onAt({ key: id, layer })}>
            <div className={styles.plateIcon}><ThemeShieldIcon theme={props.theme} network={id} size={20} /></div>
            <div className={styles.plateName}>{shields[id].label ?? id}</div>
          </ListRow>
        ))}
        {!adding && <div className={styles.inlineRow}><div className={styles.chip} onClick={() => setAdding(true)}>Add plate</div></div>}
        {adding && (
          <div className={styles.builderMenu}>
            {SHAPES.map((o) => (
              <div key={o.value} className={styles.chip} title={o.title}
                onClick={() => { setAdding(false); insert(null, newPlate(o.value, "New plate")); }}>{o.label}</div>
            ))}
            <div className={styles.chip} onClick={() => setAdding(false)}>Cancel</div>
          </div>
        )}
      </div>
      {plate && s && (
        <div className={styles.platesForm}>
          <div className={styles.inlineRow}>
            <div style={{ width: "190rem" }}><Field label="Name"><TextBox fill value={plate.label ?? ""} onChange={(label) => setBase({ label })} /></Field></div>
            <div style={{ width: "10rem" }} />
            <div style={{ width: "130rem" }}>
              <Field label="Category (optional)"><TextBox fill value={plate.group ?? ""} placeholder="None" onChange={(v) => setBase({ group: v || undefined })} /></Field>
            </div>
          </div>
          {Object.values(shields).some((p) => p.group) && <Hint>With categories, the designer offers the theme's plates in a searchable picker. Plates without one are under Routes.</Hint>}
          <div className={styles.inlineRow}>
            <div style={{ width: "90rem" }}><Field label="First number"><TextBox fill value={plate.default ?? ""} onChange={(v) => setBase({ default: v })} /></Field></div>
            <div style={{ width: "10rem" }} />
            <div style={{ width: "90rem" }}><Field label="Text before it"><TextBox fill value={plate.prefix ?? ""} placeholder="None" onChange={(v) => setBase({ prefix: v || undefined })} /></Field></div>
          </div>
          <Field label="Shape"><Choice options={SHAPES} value={plate.shape ?? (plate.img ? "img" : "rect")} onChange={(v) => setBase({ shape: v, ...((v === "img" || v === "ellipse") && plate.top == null ? { top: Math.round((1 - (plate.num ?? 0.6)) * 500) / 1000 } : {}) })} /></Field>

          <Field label="Settings for">
            <Choice options={LAYERS.map((o) => ({ ...o, label: o.label + (hasLayer(plate, o.value as PlateLayer) ? " •" : "") }))} value={layer} onChange={(v) => props.onAt({ key, layer: v as PlateLayer })} />
          </Field>
          <Hint>{LAYER_HINT[layer]}</Hint>
          {hasLayer(plate, layer) && (
            <div className={styles.inlineRow}><div className={styles.chip} onClick={() => change((p) => clearLayer(p, layer))}>Use the same as All numbers</div></div>
          )}

          {shape === "img" && (
            <Field label="Artwork">
              <div className={styles.symbolButton} onClick={() => props.onPickArtwork("layer")}>
                <div className={styles.symbolButtonText}>{s.img ? s.img.split("/").pop() : "Choose artwork…"}</div>
              </div>
            </Field>
          )}
          {shape === "img" && layer === "onLight" && !!plate.wideImg && (
            <Field label="Artwork for three digits">
              <div className={styles.symbolButton} onClick={() => props.onPickArtwork("wideOnLight")}>
                <div className={styles.symbolButtonText}>{s.wideImg ? s.wideImg.split("/").pop() : "Choose artwork…"}</div>
              </div>
            </Field>
          )}

          <div className={styles.customColors}>
            {(shape === "rect" || shape === "ellipse") && color("Plate", "bg", "#ffffff")}
            {color("Number", "fg", "#000000")}
            {(shape === "rect" || shape === "ellipse") && s.border && color("Border", "border", "#000000")}
          </div>
          {(shape === "rect" || shape === "ellipse") && (
            <Field label="Border">
              {/* A layer takes the border away with an empty color, since no setting at all follows All numbers. */}
              <Choice options={[{ value: "no", label: "None" }, { value: "yes", label: "Line" }]} value={s.border ? "yes" : "no"}
                onChange={(v) => set({ border: v === "yes" ? plate.border || "#111111" : layer === "base" ? undefined : "" })} />
            </Field>
          )}

          {layer === "base" && (
            <Field label="Backing on route markers">
              <Choice options={[{ value: "no", label: "None", title: "The plate is cut to its shape" }, { value: "yes", label: "Square panel", title: "The plate is mounted on a colored square when it stands alone on a post" }]}
                value={plate.backing ? "yes" : "no"} onChange={(v) => setBase({ backing: v === "yes" ? plate.backing ?? "#000000" : undefined })} />
              {!!plate.backing && <ColorBox key={`${key} backing`} value={plate.backing} onChange={(backing) => setBase({ backing })} />}
            </Field>
          )}

          <Field label="Number font">
            <Select value={s.font ?? ""} options={fontOptions(def, layer === "base" ? "Same as the sign" : plate.font ? "Same as All numbers" : "Same as the sign")}
              onChange={(font) => set({ font: font || undefined })} />
          </Field>
          <div className={styles.inlineRow}>
            {number("Number height", "num", 0.6, { min: 0.05, max: 1.5 })}
            {(shape === "img" || shape === "ellipse") && <div style={{ width: "12rem" }} />}
            {(shape === "img" || shape === "ellipse") && number("From the top", "top", 0.3, { min: -1, max: 2 })}
            {(shape === "img" || shape === "ellipse") && <div style={{ width: "12rem" }} />}
            {(shape === "img" || shape === "ellipse") && number("To the right", "dx", 0, { min: -1, max: 1 })}
          </div>
          {(shape === "img" || shape === "ellipse") && (
            <div className={styles.inlineRow}>
              <div className={styles.chip} onClick={() => set({ top: Math.round((1 - (s.num ?? 0.6)) * 500) / 1000, dx: layer === "base" ? undefined : 0 })}>Center the number</div>
            </div>
          )}
          {shape === "ellipse" && number("Width ÷ height", "aspect", 1, { min: 0.2, max: 5, step: 0.05 })}
          {shape === "rect" && (
            <div className={styles.inlineRow}>
              {number("Corners", "radius", 0.12, { max: 0.5 })}
              <div style={{ width: "12rem" }} />
              {number("Side space", "padX", 0.25)}
              <div style={{ width: "12rem" }} />
              {number("Least width", "minAspect", 0, { max: 5, step: 0.05 })}
            </div>
          )}
          {shape === "rect" && !!s.border && number("Border width", "borderWidth", 0.06, { min: 0.01, max: 0.3 })}
          {shape === "plain" && number("Side space", "padX", 0.25)}
          {layer === "onWide" && (shape === "img" || shape === "ellipse") && (
            <Field label="Plate width, × the usual">
              <NumberBox compact value={plate.wide ?? 1} min={1} max={4} step={0.05} decimals={3} onChange={(v) => setBase({ wide: v > 1 ? v : undefined })} />
            </Field>
          )}
          <Hint>Sizes are × the plate's height.</Hint>
          <RowActions onMove={(delta) => props.editDef((d) => { d.shields = moveKey(d.shields ?? {}, key, delta); })}
            onDuplicate={() => insert(key, { ...clone(plate), label: `${plate.label ?? key} copy` })}
            onDelete={() => props.editDef((d) => { delete d.shields![key]; })} />
        </div>
      )}
    </div>
  );
};

/** Sets the artwork the picker was opened for. */
export const pickArtwork = (props: SectionProps, at: PlateSelection, target: ArtworkTarget, file: any) => props.editDef((d) => {
  const key = at.key && d.shields?.[at.key] ? at.key : Object.keys(d.shields ?? {})[0];
  if (!d.shields?.[key]) return;
  d.shields[key] = target === "wideOnLight" ? setPlate(d.shields[key], "onLight", { wideImg: file.path }) : setArtwork(d.shields[key], at.layer, file, props.files.images);
});

/** The plate on a dark (the theme's default) and a light sign, with one, two and three digits. */
const stripDesign = (theme: Theme, key: string, light: boolean): Design => {
  const plate = theme.def.shields?.[key];
  const height = 24 * unitScale(theme.def);
  return {
    formatVersion: 2, theme: DRAFT_ID, align: "center", ...(light ? { background: "#ffffff", foreground: "#111111" } : {}),
    items: [{ type: "row", items: (["onSingle", "base", "onWide"] as PlateLayer[]).map((l) => ({ type: "shield", network: key, number: sampleNumber(plate, l), height })) }],
  };
};

/**
 * The selected plate, large, with a number of the length being set; on artwork and ovals the number can be dragged.
 * Below it, every length on a dark and a light sign.
 */
export const PlatePreview = (props: SectionProps & { at: PlateSelection }) => {
  const { theme, at } = props;
  const keys = Object.keys(theme.def.shields ?? {});
  const key = at.key && theme.def.shields?.[at.key] ? at.key : keys[0];
  const plate = key ? theme.def.shields![key] : undefined;
  const light = at.layer === "onLight";
  const box = useRef<HTMLDivElement>(null);
  const large = useMemo((): Design => ({
    formatVersion: 2, theme: DRAFT_ID, border: 0, cornerRadius: 0, ...(light ? { background: "#ffffff", foreground: "#111111" } : {}),
    items: [{ type: "shield", network: key, number: sampleNumber(plate, at.layer), height: 100 * unitScale(theme.def) }],
  }), [theme, key, at.layer]);
  const dark = useMemo(() => stripDesign(theme, key, false), [theme, key]);
  const white = useMemo(() => stripDesign(theme, key, true), [theme, key]);
  if (!plate) return <Hint>Add a route plate to see it here.</Hint>;
  const s = plateFor(plate, at.layer);
  const draggable = (s.shape ?? (s.img ? "img" : "rect")) === "img" || s.shape === "ellipse";

  const startDrag = (e: any) => {
    const drawn = box.current?.querySelector(".sb-shield") as HTMLElement | null;
    if (!draggable || !drawn) return;
    const r = drawn.getBoundingClientRect();
    const w = r.right - r.left, h = r.bottom - r.top;
    if (!(w > 0) || !(h > 0)) return;
    const from = { x: e.clientX, y: e.clientY, top: s.top ?? 0.3, dx: s.dx ?? 0 };
    const snap = (v: number) => Math.round(v * 200) / 200;
    const onMove = (ev: MouseEvent) => props.editDef((d) => {
      const p = d.shields?.[key];
      if (!p) return;
      // Straight up and down unless clearly moved sideways: most numbers stay centered.
      const right = (ev.clientX - from.x) / w;
      const dx = Math.abs(right) < 0.03 ? from.dx : snap(from.dx + right);
      d.shields![key] = setPlate(p, at.layer, { top: snap(from.top + (ev.clientY - from.y) / h), ...(dx !== (s.dx ?? 0) || s.dx != null ? { dx } : {}) });
    });
    const onUp = () => {
      document.removeEventListener("mousemove", onMove);
      document.removeEventListener("mouseup", onUp);
    };
    document.addEventListener("mousemove", onMove);
    document.addEventListener("mouseup", onUp);
  };

  return (
    <>
      <div ref={box} className={styles.plateLarge} onMouseDown={startDrag}>
        <SignPreview design={large} interactive={false} maxWidth={400} maxHeight={230} padding={10} />
      </div>
      <Hint>{draggable ? "Drag the number to move it." : "The plate grows with its text."}</Hint>
      <div className={styles.plateStrip}><SignPreview design={dark} interactive={false} maxWidth={400} maxHeight={84} padding={6} /></div>
      <div className={styles.plateStrip}><SignPreview design={white} interactive={false} maxWidth={400} maxHeight={84} padding={6} /></div>
    </>
  );
};
