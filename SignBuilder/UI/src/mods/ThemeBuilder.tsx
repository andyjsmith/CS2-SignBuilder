import { Scrollable } from "cs2/ui";
import { ReactNode, useEffect, useMemo, useState } from "react";
import { createTheme } from "./bindings";
import { Choice, Field, Select, TextBox } from "./Controls";
import { Design, clone } from "./designModel";
import { Dialog } from "./Dialog";
import { SignPreview, registerDraft } from "./SignPreview";
import { Template } from "./TemplateLibrary";
import { Issue, Section, ThemeDraft, ThemeFiles, checkDraft, idFor, inDraft, resolveDraft, sampleSign } from "./themeDraft";
import { SymbolLibrary, Theme, ThemeDef } from "./themeModel";
import { ArtworkTarget, PlatePreview, PlateSelection, PlatesSection, pickArtwork } from "./ThemePlates";
import { ArtworkPicker, ColorsSection, FontsSection, GeneralSection, Hint, SectionProps, SizesSection, SymbolsSection } from "./ThemeSections";
import { PresetsSection, TemplatesSection } from "./ThemeSigns";
import styles from "./SignEditor.module.scss";

const SECTIONS: { id: Section; label: string }[] = [
  { id: "general", label: "General" }, { id: "colors", label: "Colors" }, { id: "fonts", label: "Fonts" }, { id: "sizes", label: "Sizes" },
  { id: "plates", label: "Route plates" }, { id: "symbols", label: "Arrows and symbols" }, { id: "presets", label: "Presets" }, { id: "templates", label: "Templates" },
];

/** How the last action on the theme's files went. */
export type BuilderNote = { ok: boolean; text: string } | null;

/**
 * The theme builder: changes one of the player's own themes, with a live preview, and saves it as an ordinary theme
 * folder. Opened from the designer's Theme list; the draft lives in SignEditor, so closing the window keeps it.
 */
export const ThemeBuilder = (props: {
  draft: ThemeDraft;
  edit: (change: (draft: ThemeDraft) => ThemeDraft) => void;
  dirty: boolean;
  files: ThemeFiles;
  themes: Theme[];
  libraries: Record<string, SymbolLibrary>;
  /** The player's own templates, and the sign in the designer: presets and templates are made from them. */
  templates: Template[];
  current: Design;
  note: BuilderNote;
  onSave: () => void;
  /** Saves if needed, then goes back to the designer with the theme picked. */
  onUse: () => void;
  onDelete: () => void;
  onClose: () => void;
  /** Undo and redo buttons, for the title bar. */
  undo?: ReactNode;
  overlay?: ReactNode;
}) => {
  const { draft, files, themes, libraries } = props;
  const [section, setSection] = useState<Section>("general");
  const [color, setColor] = useState<string | null>(null);
  const [font, setFont] = useState<string | null>(null);
  const [plate, setPlate] = useState<PlateSelection>({ key: null, layer: "base" });
  const [artwork, setArtwork] = useState<ArtworkTarget | null>(null);
  // "": the sample sign; otherwise a template's place in the list.
  const [sample, setSample] = useState("");
  const theme = useMemo(() => {
    const resolved = resolveDraft(draft, files, themes);
    // Before the previews draw (their effects run ahead of this component's).
    registerDraft(resolved);
    return resolved;
  }, [draft, files, themes]);
  useEffect(() => () => registerDraft(null), []);
  const issues = useMemo(() => checkDraft(draft, files, themes, libraries), [draft, files, themes, libraries]);
  const blocked = issues.some((i) => i.blocks);
  const template = sample !== "" ? draft.templates[Number(sample)] : undefined;
  // A new object whenever the theme changes, so the preview draws it again. On the Colors page it shows the selected color.
  const shownScheme = section === "colors" && color && theme.def.schemes?.[color] ? color : undefined;
  const preview = useMemo(() => {
    if (!template) return sampleSign(theme.def, shownScheme);
    return inDraft(shownScheme ? { ...template.design, scheme: shownScheme, background: undefined, foreground: undefined } : { ...template.design });
  }, [theme, template, shownScheme]);

  const editDef = (change: (def: ThemeDef) => void) => props.edit((d) => {
    const def = clone(d.def);
    change(def);
    return { ...d, def };
  });
  const page: SectionProps = { draft, theme, files, themes, libraries, edit: props.edit, editDef };
  const goTo = (issue: Issue) => {
    setSection(issue.section);
    if (issue.section === "colors") setColor(issue.key ?? null);
    if (issue.section === "fonts") setFont(issue.key ?? null);
    if (issue.section === "plates" && issue.key) setPlate({ key: issue.key, layer: "base" });
  };

  // For the in-game tests (test builds only): move between pages and change the draft as the controls do.
  useEffect(() => {
    if (!__SIGNBUILDER_TESTS__) return;
    const hook = { section: setSection, plate: setPlate, editDef, edit: props.edit, draft, issues, save: props.onSave, use: props.onUse };
    (window as any).__signBuilderTheme = hook;
    return () => { if ((window as any).__signBuilderTheme === hook) delete (window as any).__signBuilderTheme; };
  });

  const signs = { ...page, current: props.current, templates: props.templates };
  // Where the picker's choice goes: the plate shown, which is the first one until another is picked.
  const plateKey = plate.key && draft.def.shields?.[plate.key] ? plate.key : Object.keys(draft.def.shields ?? {})[0];
  const plateNow = draft.def.shields?.[plateKey];
  return (
    <Dialog dock="center" title={`Theme builder: ${draft.def.name || draft.id}`} className={styles.panel} onClose={props.onClose} tools={props.undo}>
      <div className={styles.body}>
        <div className={styles.builderNav}>
          {SECTIONS.map((s) => {
            const count = issues.filter((i) => i.section === s.id).length;
            return (
              <div key={s.id} data-sb-section={s.id} className={s.id === section ? styles.listItemOn : styles.listItem} onClick={() => setSection(s.id)}>
                <div className={styles.rowLabel}>{s.label}</div>
                {count > 0 && <div className={styles.issueCount} title={count === 1 ? "1 thing to check" : `${count} things to check`}>{count}</div>}
              </div>
            );
          })}
        </div>

        <div className={styles.builderPage}>
          <Scrollable key={section} vertical trackVisibility="reserve" className={styles.builderScroll}>
            <div className={styles.builderContent}>
              {section === "general" && <GeneralSection {...page} onDelete={props.onDelete} />}
              {section === "colors" && <ColorsSection {...page} selected={color} onSelect={setColor} />}
              {section === "fonts" && <FontsSection {...page} selected={font} onSelect={setFont} />}
              {section === "sizes" && <SizesSection {...page} />}
              {section === "plates" && <PlatesSection {...page} at={plate} onAt={setPlate} onPickArtwork={setArtwork} />}
              {section === "symbols" && <SymbolsSection {...page} />}
              {section === "presets" && <PresetsSection {...signs} />}
              {section === "templates" && <TemplatesSection {...signs} />}
            </div>
          </Scrollable>
        </div>

        <div className={styles.builderSide}>
          {section === "plates" ? <PlatePreview {...page} at={plate} /> : (
            <>
              <div className={styles.builderSample}>
                <SignPreview design={preview} interactive={false} maxWidth={400} maxHeight={280} padding={16} />
              </div>
              <div style={{ marginTop: "6rem" }}>
                <Select value={sample} options={[{ value: "", label: "Sample sign" }, ...draft.templates.map((t, i) => ({ value: String(i), label: t.name }))]} onChange={setSample} />
              </div>
            </>
          )}
          <div className={styles.heading}>{issues.length === 0 ? "Nothing to fix" : "To check"}</div>
          <Scrollable vertical trackVisibility="scrollable" className={styles.issueList}>
            {issues.map((i) => (
              <div key={i.text} className={i.blocks ? styles.issueBlocking : styles.issue} title="Show it" onClick={() => goTo(i)}>{i.text}</div>
            ))}
            {issues.length === 0 && <Hint>Every color, font, plate and sign in the theme has what it needs.</Hint>}
          </Scrollable>
          <div className={props.note && !props.note.ok ? styles.builderError : styles.builderNote}>
            {blocked ? "Fix the first item above to save." : props.note ? props.note.text : props.dirty ? "Not saved yet." : ""}
          </div>
          <div className={styles.inlineRow}>
            <div className={props.dirty && !blocked ? styles.primaryButton : styles.primaryButtonOff} onClick={() => { if (props.dirty && !blocked) props.onSave(); }}>Save</div>
            <div className={blocked ? styles.primaryButtonOff : styles.primaryButton} title="Goes back to the designer with this theme picked"
              onClick={() => { if (!blocked) props.onUse(); }}>{props.dirty ? "Save and use" : "Use"}</div>
            <div className={styles.chip} style={{ alignSelf: "center" }} onClick={props.onClose}>Close</div>
          </div>
        </div>

        {artwork && plateNow && (
          <ArtworkPicker draft={draft} images={files.images} onClose={() => setArtwork(null)}
            value={artwork === "wideOnLight" ? plateNow.onLight?.wideImg : plate.layer === "onWide" ? plateNow.wideImg ?? plateNow.onWide?.img : plate.layer === "base" ? plateNow.img : plateNow[plate.layer]?.img}
            onPick={(file) => pickArtwork(page, { key: plateKey, layer: plate.layer }, artwork, file)} />
        )}
        {props.overlay}
      </div>
    </Dialog>
  );
};

/** Starts a theme: a copy of one there is, or blank. Drawn over the designer. */
export const NewTheme = (props: { themes: Theme[]; from?: Theme; error?: string; onClose: () => void }) => {
  const [from, setFrom] = useState(props.from?.id ?? "");
  const source = props.themes.find((t) => t.id === from);
  // Until the player types one, the name follows the starting theme and the id the name.
  const [typedName, setName] = useState<string | null>(null);
  const [typedId, setId] = useState<string | null>(null);
  const [templates, setTemplates] = useState(true);
  const name = typedName ?? (source ? `My ${source.name}` : "My theme");
  const id = typedId ?? idFor(name, props.themes);
  const problem = !name.trim() ? "Give the theme a name."
    : !/^[a-z0-9][a-z0-9-]{0,39}$/.test(id) ? "The id can have lowercase letters, digits and dashes."
      : props.themes.some((t) => t.id.toLowerCase() === id) ? "Another theme already has this id." : "";
  return (
    <div className={styles.confirmShade} onClick={props.onClose}>
      <div className={`${styles.dialog} ${styles.newTheme}`} onClick={(e) => e.stopPropagation()}>
        <div className={styles.dialogHeader}>
          <div className={styles.dialogTitle}>New theme</div>
          <div className={styles.dialogHeaderSpace} />
          <div className={styles.dialogClose} title="Close" onClick={props.onClose} />
        </div>
        <div className={styles.newThemeBody}>
          <Field label="Start from">
            <Select value={from} options={[{ value: "", label: "A blank theme" }, ...[...props.themes].sort((a, b) => a.name.localeCompare(b.name)).map((t) => ({ value: t.id, label: `A copy of ${t.name}` }))]} onChange={setFrom} />
          </Field>
          <Field label="Name"><TextBox fill value={name} autoFocus onChange={setName} /></Field>
          <Field label="Id"><TextBox fill value={id} onChange={(v) => setId(v.trim())} /></Field>
          <Hint>Signs remember the theme by its id. It cannot be changed later.</Hint>
          {source && (
            <Field label="Its templates">
              <Choice options={[{ value: "yes", label: "Copy them" }, { value: "no", label: "Leave them out" }]} value={templates ? "yes" : "no"} onChange={(v) => setTemplates(v === "yes")} />
            </Field>
          )}
          {source && !source.builtIn && !source.own && <Hint>This theme comes from a theme pack. Ask its author before you publish a copy.</Hint>}
          <div className={styles.builderError}>{problem || props.error || ""}</div>
          <div className={styles.inlineRow}>
            <div className={problem ? styles.primaryButtonOff : styles.primaryButton}
              onClick={() => { if (!problem) createTheme({ name: name.trim(), id, from: from || undefined, templates }); }}>Create</div>
            <div className={styles.chip} style={{ alignSelf: "center" }} onClick={props.onClose}>Cancel</div>
          </div>
        </div>
      </div>
    </div>
  );
};
