import { Scrollable } from "cs2/ui";
import { ReactNode, useState } from "react";
import { openThemeFolder } from "./bindings";
import { Choice, ColorBox, Field, NumberBox, Option, Select, TextBox } from "./Controls";
import { clone } from "./designModel";
import { SignPreview, useRenderer } from "./SignPreview";
import {
  DEFAULT_SIZES, DRAFT_ID, ThemeDraft, ThemeFile, ThemeFiles, convertUnits, freeKey, insertAfter, moveAt, moveKey, sharedFonts,
} from "./themeDraft";
import { SymbolLibrary, Theme, ThemeDef, unitScale } from "./themeModel";
import styles from "./SignEditor.module.scss";

// The theme builder's pages, except route plates (ThemePlates.tsx) and presets and templates (ThemeSigns.tsx).

export type SectionProps = {
  draft: ThemeDraft;
  /** The draft as the renderer draws it. */
  theme: Theme;
  files: ThemeFiles;
  themes: Theme[];
  libraries: Record<string, SymbolLibrary>;
  /** Changes the draft; the function gets the latest one. */
  edit: (change: (draft: ThemeDraft) => ThemeDraft) => void;
  /** Changes theme.json: the function changes the copy it gets. */
  editDef: (change: (def: ThemeDef) => void) => void;
};

/** One entry of a page's list; its settings show beside or below the list while it is selected. */
export const ListRow = (props: { on: boolean; onClick: () => void; children: ReactNode }) => (
  <div className={props.on ? styles.listItemOn : styles.listItem} onClick={props.onClick}>{props.children}</div>
);

/** Move, duplicate and delete buttons for the selected entry of a list. */
export const RowActions = (props: { onMove?: (delta: number) => void; onDuplicate?: () => void; onDelete?: () => void; deleteLabel?: string; children?: ReactNode }) => (
  <div className={styles.inlineRow} style={{ marginTop: "4rem" }}>
    {props.children}
    {props.onMove && <div className={styles.chip} onClick={() => props.onMove!(-1)}>Move up</div>}
    {props.onMove && <div className={styles.chip} onClick={() => props.onMove!(1)}>Move down</div>}
    {props.onDuplicate && <div className={styles.chip} onClick={props.onDuplicate}>Duplicate</div>}
    {props.onDelete && <div className={styles.chip} onClick={props.onDelete}>{props.deleteLabel ?? "Delete"}</div>}
  </div>
);

export const Hint = (props: { children: ReactNode }) => <div className={styles.hint}>{props.children}</div>;

/** Opens the theme's folder, where its artwork and fonts go. */
export const FolderChip = (props: { id: string }) => (
  <div className={styles.chip} title="Files you put in this folder show up here by themselves" onClick={() => openThemeFolder(props.id)}>Open theme folder</div>
);

// ---------------------------------------------------------------- general

export const GeneralSection = (props: SectionProps & { onDelete: () => void }) => {
  const { def } = props.draft;
  return (
    <>
      <Field label="Name"><TextBox fill value={def.name ?? ""} onChange={(name) => props.editDef((d) => { d.name = name; })} /></Field>
      <Field label="Description"><TextBox fill value={def.description ?? ""} placeholder="Shown when pointing at the theme in the list" onChange={(v) => props.editDef((d) => { d.description = v; })} /></Field>
      <Field label="Id"><div className={styles.builderValue}>{props.draft.id}</div></Field>
      <Hint>Every sign made with the theme stores its id, so it stays the same when you rename the theme.</Hint>
      <div className={styles.heading}>Files</div>
      <div className={styles.inlineRow}><FolderChip id={props.draft.id} /></div>
      <Hint>Put route plate artwork (SVG or PNG) and fonts (TTF or OTF) in this folder. They show up here within a few seconds.</Hint>
      <div className={styles.heading}>Sharing</div>
      <Hint>The folder is a complete theme. Give it to another player, or put it in a theme pack to publish it on Paradox Mods: the theme guide on Sign Builder's GitHub page has a pack to start from.</Hint>
      <div className={styles.heading}>Delete</div>
      <div className={styles.inlineRow}><div className={styles.dangerButton} onClick={props.onDelete}>Delete theme</div></div>
    </>
  );
};

// ---------------------------------------------------------------- colors

export const ColorsSection = (props: SectionProps & { selected: string | null; onSelect: (key: string | null) => void }) => {
  const { def } = props.draft;
  const schemes = def.schemes ?? {};
  const keys = Object.keys(schemes);
  const selected = props.selected && schemes[props.selected] ? props.selected : keys[0];
  const s = selected ? schemes[selected] : undefined;
  const set = (patch: Partial<{ bg: string; fg: string; label: string }>) => props.editDef((d) => { if (d.schemes?.[selected]) Object.assign(d.schemes[selected], patch); });
  const add = (from: string | null) => {
    const key = freeKey(schemes, "color");
    const value = from ? { ...schemes[from], label: `${schemes[from].label ?? from} copy` } : { bg: "#1d4f9c", fg: "#ffffff", label: "New color" };
    props.editDef((d) => {
      d.schemes = insertAfter(d.schemes ?? {}, from, key, value);
      if (!d.defaults?.scheme) d.defaults = { ...d.defaults, scheme: key };
    });
    props.onSelect(key);
  };
  return (
    <>
      <Hint>The colors a sign, panel, chip or tab can take: a background, and a legend color for its text and border.</Hint>
      {keys.map((id) => (
        <ListRow key={id} on={id === selected} onClick={() => props.onSelect(id)}>
          <div className={styles.colorSample} style={{ backgroundColor: schemes[id].bg, color: schemes[id].fg, borderColor: schemes[id].fg }}>Aa</div>
          <div className={styles.rowLabel}>{schemes[id].label ?? id}</div>
          {def.defaults?.scheme === id && <div className={styles.hintInline}>Default for new signs</div>}
        </ListRow>
      ))}
      <div className={styles.inlineRow}><div className={styles.chip} onClick={() => add(null)}>Add color</div></div>
      {s && (
        <>
          <div className={styles.heading}>{s.label ?? selected}</div>
          <Field label="Name"><TextBox fill value={s.label ?? ""} onChange={(label) => set({ label })} /></Field>
          <div className={styles.customColors}>
            <Field label="Background"><ColorBox key={`bg ${selected}`} value={s.bg} onChange={(bg) => set({ bg })} /></Field>
            <Field label="Legend and border"><ColorBox key={`fg ${selected}`} value={s.fg} onChange={(fg) => set({ fg })} /></Field>
          </div>
          <RowActions onMove={(delta) => props.editDef((d) => { d.schemes = moveKey(d.schemes ?? {}, selected, delta); })} onDuplicate={() => add(selected)}
            onDelete={keys.length > 1 ? () => props.editDef((d) => {
              delete d.schemes![selected];
              if (d.defaults?.scheme === selected) d.defaults.scheme = Object.keys(d.schemes!)[0];
            }) : undefined}>
            {def.defaults?.scheme !== selected && (
              <div className={styles.chip} onClick={() => props.editDef((d) => { d.defaults = { ...d.defaults, scheme: selected }; })}>Make default</div>
            )}
          </RowActions>
        </>
      )}
    </>
  );
};

// ---------------------------------------------------------------- fonts

/** The theme's fonts as options for a list; <none>: the label of "no font of its own". */
export const fontOptions = (def: ThemeDef, none?: string): Option[] => [
  ...(none ? [{ value: "", label: none }] : []), ...(def.fonts ?? []).map((f) => ({ value: f.family, label: f.label ?? f.family })),
];

export const FontsSection = (props: SectionProps & { selected: string | null; onSelect: (key: string | null) => void }) => {
  const { def } = props.draft;
  const fonts = def.fonts ?? [];
  const index = Math.max(0, fonts.findIndex((f) => f.family === props.selected));
  const font = fonts[index];
  const set = (patch: any) => props.editDef((d) => {
    const f: any = d.fonts?.[index];
    if (!f) return;
    Object.assign(f, patch);
    for (const k of Object.keys(patch)) if (patch[k] === undefined) delete f[k];
  });
  const add = (made: any) => {
    props.editDef((d) => {
      d.fonts = [...(d.fonts ?? []), made];
      if (!d.defaults?.font) d.defaults = { ...d.defaults, font: made.family };
    });
    props.onSelect(made.family);
  };
  // A font is known by its family name on the whole page: one already taken by another font gets the theme's id added.
  const taken = (family: string) => fonts.some((f) => f.family === family) || props.themes.some((t) => t.id !== props.draft.id && (t.def.fonts ?? []).some((f) => f.family === family));
  const familyFor = (name: string) => {
    let family = name.replace(/["\\]/g, "");
    if (taken(family)) family = `${family} ${props.draft.id}`;
    const stem = family;
    for (let n = 2; taken(family); n++) family = `${stem} ${n}`;
    return family;
  };
  const own = props.files.fonts.filter((f) => !f.error && !fonts.some((x) => x.file === f.path));
  const broken = props.files.fonts.filter((f) => f.error);
  const shared = sharedFonts(props.themes).filter((s) => !fonts.some((f) => f.family === s.font.family));
  return (
    <>
      {fonts.map((f, i) => (
        <ListRow key={`${f.family} ${i}`} on={i === index} onClick={() => props.onSelect(f.family)}>
          <div className={styles.rowLabel}>{f.label ?? f.family}</div>
          <div className={styles.hintInline}>{[def.defaults?.font === f.family ? "Default" : "", f.hidden ? "Not in the font list" : ""].filter((x) => x).join(" · ")}</div>
        </ListRow>
      ))}
      <div className={styles.heading}>Add a font</div>
      <div className={styles.inlineRow}>
        {shared.length > 0 && (
          <Select value="" options={[{ value: "", label: "From Sign Builder…" }, ...shared.map((s, i) => ({ value: String(i), label: `${s.font.label ?? s.font.family} (${s.theme})` }))]}
            onChange={(v) => { if (v !== "") add(clone(shared[Number(v)].font)); }} />
        )}
        <div style={{ width: "8rem" }} />
        {own.length > 0 && (
          <Select value="" options={[{ value: "", label: "From the theme's folder…" }, ...own.map((f) => ({ value: f.path, label: f.name ?? f.path, title: f.path }))]}
            onChange={(path) => {
              const f = own.find((x) => x.path === path);
              if (f) add({ family: familyFor(f.name ?? f.path), file: f.path, label: f.name ?? f.path, scale: f.scale, offset: f.offset });
            }} />
        )}
      </div>
      <div className={styles.inlineRow}><FolderChip id={props.draft.id} /></div>
      <Hint>{`${own.length > 0 ? "" : "To use a font of your own, put its TTF or OTF file in the theme's folder. "}Publish a theme only with fonts whose license allows sharing them.`}</Hint>
      {broken.map((f) => <Hint key={f.path}>{`${f.path}: ${f.error}.`}</Hint>)}
      {font && (
        <>
          <div className={styles.heading}>{font.label ?? font.family}</div>
          <div className={styles.builderStrip}>
            <SignPreview design={textSample(props.theme, font.family)} interactive={false} maxWidth={520} maxHeight={54} padding={6} />
          </div>
          <Field label="Name"><TextBox fill value={font.label ?? ""} onChange={(label) => set({ label })} /></Field>
          <Field label="In the designer's font list">
            <Choice options={[{ value: "", label: "Shown" }, { value: "hidden", label: "Hidden", title: "Only for plates, tabs, presets and templates" }]} value={font.hidden ? "hidden" : ""}
              onChange={(v) => set({ hidden: v ? true : undefined })} />
          </Field>
          <div className={styles.inlineRow}>
            <Field label="Letter size"><NumberBox value={font.scale ?? 1.75} min={0.2} max={6} step={0.01} decimals={4} onChange={(scale) => set({ scale })} /></Field>
            <div style={{ width: "16rem" }} />
            <Field label="Letter position"><NumberBox value={font.offset ?? 0.125} min={-3} max={3} step={0.01} decimals={4} onChange={(offset) => set({ offset })} /></Field>
          </div>
          <Hint>Measured from the font file, so a text height is the height of its capital letters. Change them only if letters sit too high, too low or at the wrong size.</Hint>
          <RowActions onMove={(delta) => props.editDef((d) => { d.fonts = moveAt(d.fonts ?? [], index, delta); })}
            onDelete={() => props.editDef((d) => {
              d.fonts = (d.fonts ?? []).filter((_, i) => i !== index);
              if (d.defaults?.font === font.family) d.defaults.font = d.fonts[0]?.family;
              if (d.exitTab?.font === font.family) delete d.exitTab;
            })} deleteLabel="Remove">
            {def.defaults?.font !== font.family && (
              <div className={styles.chip} onClick={() => props.editDef((d) => { d.defaults = { ...d.defaults, font: font.family }; })}>Make default</div>
            )}
          </RowActions>
        </>
      )}
      <div className={styles.heading}>Tabs on top of signs</div>
      <Field label="Font">
        <Select value={def.exitTab?.font ?? ""} options={fontOptions(def, "Same as the sign")}
          onChange={(v) => props.editDef((d) => { if (v) d.exitTab = { ...d.exitTab, font: v }; else delete d.exitTab; })} />
      </Field>
    </>
  );
};

// One sample per theme and font, so the preview is not drawn again while nothing changed.
const samples = new WeakMap<Theme, Map<string, any>>();
const textSample = (theme: Theme, font: string) => {
  let byFont = samples.get(theme);
  if (!byFont) samples.set(theme, (byFont = new Map()));
  if (!byFont.has(font)) {
    const h = 16 * unitScale(theme.def);
    byFont.set(font, { formatVersion: 2, theme: DRAFT_ID, margin: h * 0.3, items: [{ type: "text", text: "ABC Hamburg gjy 0123456789", font, height: h }] });
  }
  return byFont.get(font);
};

// ---------------------------------------------------------------- sizes

const UNITS: Option[] = [{ value: "in", label: "Inches" }, { value: "mm", label: "Millimeters" }];

export const SizesSection = (props: SectionProps) => {
  const { def } = props.draft;
  const k = unitScale(def);
  const mm = k !== 1;
  // <ratio>: a multiple of the letter height, which has no unit.
  const size = (key: string, label: string, hint: string, ratio?: boolean) => (
    <div className={styles.sizeRow}>
      <NumberBox compact value={(def.defaults as any)?.[key] ?? DEFAULT_SIZES[key] * (ratio ? 1 : k)} min={0} max={ratio ? 5 : undefined}
        step={ratio ? 0.05 : key === "border" ? (mm ? 5 : 0.25) : mm ? 10 : 1}
        onChange={(v) => props.editDef((d) => { d.defaults = { ...d.defaults, [key]: v }; })} />
      <div className={styles.sizeText}>
        <div>{label}</div>
        <div className={styles.hintInline}>{hint}</div>
      </div>
    </div>
  );
  return (
    <>
      <Field label="Sizes are in"><Choice options={UNITS} value={def.units ?? "in"} onChange={(u) => props.edit((d) => convertUnits(d, u as "in" | "mm"))} /></Field>
      <Hint>As on a full-size sign. Changing the unit converts every size in the theme, so its signs stay the same.</Hint>
      <div className={styles.heading}>New parts</div>
      {size("textHeight", "Text", "Height of the capital letters")}
      {size("shieldHeight", "Route plates and symbols", "Height")}
      {size("arrowHeight", "Arrows", "Height")}
      <div className={styles.heading}>Sign</div>
      {size("border", "Border", "Width of the line around the sign")}
      {size("cornerRadius", "Corners", "Radius of the sign's corners; 0 is square")}
      <div className={styles.heading}>Spacing</div>
      {size("lineGap", "Between lines", "× the height of the taller line", true)}
      {size("itemGap", "Between parts side by side", "× their height", true)}
      {size("margin", "Inside the border", "× the tallest text on the sign", true)}
      <div className={styles.heading}>Road</div>
      <div className={styles.sizeRow}>
        <NumberBox compact value={def.laneWidth ?? 157.5 * k} min={k * 40} step={mm ? 50 : 2} onChange={(laneWidth) => props.editDef((d) => { d.laneWidth = laneWidth; })} />
        <div className={styles.sizeText}>
          <div>Lane width</div>
          <div className={styles.hintInline}>{`For signs as wide as a number of lanes; the game's highway lanes are 4 m (${mm ? "4000" : "157.5"})`}</div>
        </div>
      </div>
    </>
  );
};

// ---------------------------------------------------------------- arrows and symbols

export const SymbolsSection = (props: SectionProps) => {
  const { def } = props.draft;
  const renderer = useRenderer();
  const list = def.libraries ?? [];
  const [library, setLibrary] = useState("");
  const [part, setPart] = useState("");
  const all = Object.values(props.libraries).filter((l) => l.id !== "basic").sort((a, b) => a.name.localeCompare(b.name));
  const describeEntry = (entry: string) => {
    const [id, only] = entry.split("/");
    const lib = props.libraries[id];
    const arrows = Object.entries(lib?.arrows ?? {});
    const symbols = Object.keys(lib?.symbols ?? {}).length;
    return {
      name: lib?.name ?? id,
      what: !lib ? "Not installed" : only ? `Only its ${(lib.arrows?.[only]?.label ?? only).toLowerCase()} arrows`
        : [arrows.length ? `Arrows: ${arrows.map(([k, a]) => a.label ?? k).join(", ")}` : "", symbols ? `${symbols} symbols` : ""].filter((x) => x).join(" · "),
    };
  };
  const categories = Object.entries(props.libraries[library]?.arrows ?? {});
  const entry = part ? `${library}/${part}` : library;
  // The straight arrows signs get from these libraries, in order of importance.
  const arrows = renderer ? renderer.arrowStyles(props.theme.id) : [];
  return (
    <>
      <Hint>Arrows, road diagrams and symbols come from symbol libraries. For an arrow that several have, the first in this list is used. Players can still pick from the others in the designer.</Hint>
      {list.map((e, i) => {
        const d = describeEntry(e);
        return (
          <div key={e} className={styles.listItem}>
            <div className={styles.rowLabel}>
              <div>{d.name}</div>
              <div className={styles.hintInline}>{d.what}</div>
            </div>
            <div className={styles.chip} onClick={() => props.editDef((x) => { x.libraries = moveAt(x.libraries ?? [], i, -1); })}>Up</div>
            <div className={styles.chip} onClick={() => props.editDef((x) => { x.libraries = moveAt(x.libraries ?? [], i, 1); })}>Down</div>
            <div className={styles.chip} onClick={() => props.editDef((x) => { x.libraries = (x.libraries ?? []).filter((y) => y !== e); })}>Remove</div>
          </div>
        );
      })}
      {list.length === 0 && <Hint>No libraries: signs get plain arrows, and the symbol picker starts empty.</Hint>}
      <div className={styles.heading}>Add a library</div>
      <div className={styles.inlineRow}>
        <Select value={library} options={[{ value: "", label: "Choose…" }, ...all.map((l) => ({ value: l.id, label: l.name, title: l.description }))]}
          onChange={(v) => { setLibrary(v); setPart(""); }} />
        <div style={{ width: "8rem" }} />
        {library !== "" && categories.length > 0 && (
          <Select value={part} options={[{ value: "", label: "All of it" }, ...categories.map(([id, a]) => ({ value: id, label: `Only ${(a.label ?? id).toLowerCase()} arrows` }))]} onChange={setPart} />
        )}
      </div>
      {library !== "" && (
        <div className={styles.inlineRow} style={{ marginTop: "6rem" }}>
          {list.includes(entry) ? <Hint>Already in the theme.</Hint>
            : <div className={styles.chip} onClick={() => { props.editDef((x) => { x.libraries = [...(x.libraries ?? []), entry]; }); setLibrary(""); setPart(""); }}>Add</div>}
        </div>
      )}
      <div className={styles.heading}>Arrows in this theme</div>
      <Hint>{arrows.map((s) => `${s.label} (${s.directions.length})`).join(", ")}</Hint>
      {!!(def as any).arrow && (
        <>
          <Hint>The theme also has an arrow of its own, used for straight directions its libraries do not have.</Hint>
          <div className={styles.inlineRow}><div className={styles.chip} onClick={() => props.editDef((x) => { delete (x as any).arrow; })}>Remove its own arrow</div></div>
        </>
      )}
    </>
  );
};

// ---------------------------------------------------------------- artwork

/** Picks one of the theme's image files, drawn over the whole builder like the designer's pickers. */
export const ArtworkPicker = (props: { draft: ThemeDraft; images: ThemeFile[]; value?: string; onPick: (file: ThemeFile) => void; onClose: () => void }) => {
  const [search, setSearch] = useState("");
  const term = search.trim().toLowerCase();
  const shown = props.images.filter((f) => !term || f.path.toLowerCase().includes(term));
  const cells = shown.map((f) => {
    // Fits the cell: 60 wide, 34 tall.
    const aspect = f.aspect ?? 1, h = Math.min(34, 60 / aspect);
    return (
      <div key={f.path} className={f.path === props.value ? styles.shieldCellOn : styles.shieldCell} title={f.error ? `${f.path}: ${f.error}` : f.path}
        onClick={() => { if (!f.error) { props.onPick(f); props.onClose(); } }}>
        {f.error ? <div className={styles.hintInline}>Unreadable</div>
          : <img src={`${props.draft.base}${f.path}?v=${f.v}`} style={{ width: `${h * aspect}rem`, height: `${h}rem` }} />}
        <div className={styles.shieldCaption}>{f.path.split("/").pop()}</div>
      </div>
    );
  });
  return (
    <div className={styles.confirmShade} onClick={props.onClose}>
      <div className={`${styles.dialog} ${styles.symbolDialog}`} onClick={(e) => e.stopPropagation()}>
        <div className={styles.dialogHeader}>
          <div className={styles.dialogTitle}>Choose artwork</div>
          <div className={styles.dialogHeaderSpace} />
          <div className={styles.dialogClose} title="Close" onClick={props.onClose} />
        </div>
        <div className={styles.symbolTop}>
          <div className={styles.symbolSearch}><TextBox fill value={search} placeholder="Search" onChange={setSearch} /></div>
          <FolderChip id={props.draft.id} />
        </div>
        <div className={styles.artworkHint}>
          {props.images.length === 0 ? "No artwork yet. " : ""}Put SVG or PNG files of the empty plate, without a number, in the theme's folder. They show up here within a few seconds.
        </div>
        <div className={styles.symbolBody}>
          <Scrollable vertical trackVisibility="scrollable" className={styles.symbolGrid}>
            {/* Rows of eight: a wrapped flex row does not grow in Gameface. */}
            {Array.from({ length: Math.ceil(cells.length / 8) }, (_, r) => <div key={r} className={styles.symbolCells}>{cells.slice(r * 8, r * 8 + 8)}</div>)}
          </Scrollable>
        </div>
      </div>
    </div>
  );
};
