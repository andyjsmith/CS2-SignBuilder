import { useMemo, useState } from "react";
import { Choice, Field, Flow, Select, TextBox } from "./Controls";
import { Design, clone, describe } from "./designModel";
import { SignPreview } from "./SignPreview";
import { Template } from "./TemplateLibrary";
import { DraftTemplate, adopt, inDraft, moveAt } from "./themeDraft";
import { Hint, ListRow, RowActions, SectionProps } from "./ThemeSections";
import styles from "./SignEditor.module.scss";

// The theme builder's presets and templates: both are made from signs designed in the designer.

type SignsProps = SectionProps & {
  /** The sign in the designer. */
  current: Design;
  /** The player's own templates. */
  templates: Template[];
};

/** The signs parts can be taken from: the designer's, the player's templates, the theme's. */
const sourcesOf = (props: SignsProps) => [
  { id: "current", label: "The sign in the designer", design: props.current },
  ...props.templates.map((t) => ({ id: t.id, label: `My template: ${t.name}`, design: t.design })),
  ...props.draft.templates.map((t, i) => ({ id: `theme:${i}`, label: `Theme template: ${t.name}`, design: t.design })),
];

export const PresetsSection = (props: SignsProps) => {
  const presets = props.draft.def.presets ?? [];
  const [index, setIndex] = useState(0);
  const [source, setSource] = useState("current");
  const at = Math.min(index, presets.length - 1);
  const preset = presets[at];
  const sources = sourcesOf(props);
  const from = sources.find((s) => s.id === source) ?? sources[0];
  const add = (k: number) => {
    const item = adopt(from.design, props.draft, props.themes).items[k];
    props.editDef((d) => { d.presets = [...(d.presets ?? []), { label: describe(item).replace(/"/g, "") || "Preset", item: clone(item) }]; });
    setIndex(presets.length);
  };
  const set = (patch: any) => props.editDef((d) => {
    const p: any = d.presets?.[at];
    if (!p) return;
    Object.assign(p, patch);
    for (const k of Object.keys(patch)) if (patch[k] === undefined) delete p[k];
  });
  const shown = useMemo(() => (preset ? inDraft({ formatVersion: 2, items: [preset.item], align: "center" }) : null), [props.theme, at]);
  return (
    <>
      <Hint>Ready-made parts, offered under Add preset in the designer: an exit panel, a distance row, a toll plate.</Hint>
      {presets.map((p, i) => (
        <ListRow key={i} on={i === at} onClick={() => setIndex(i)}>
          <div className={styles.rowLabel}>{p.label}</div>
          <div className={styles.hintInline}>{p.insert === "first" ? "Top of the sign" : ""}</div>
        </ListRow>
      ))}
      {preset && shown && (
        <>
          <div className={styles.heading}>{p_label(preset.label)}</div>
          <div className={styles.builderStripTall}><SignPreview design={shown} interactive={false} maxWidth={520} maxHeight={96} padding={8} /></div>
          <Field label="Name"><TextBox fill value={preset.label} onChange={(label) => set({ label })} /></Field>
          <Field label="Goes">
            <Choice options={[{ value: "", label: "After the selected part" }, { value: "first", label: "At the top of the sign" }]} value={preset.insert ?? ""}
              onChange={(v) => set({ insert: v || undefined })} />
          </Field>
          <RowActions onMove={(delta) => { props.editDef((d) => { d.presets = moveAt(d.presets ?? [], at, delta); }); setIndex(Math.max(0, Math.min(presets.length - 1, at + delta))); }}
            onDelete={() => props.editDef((d) => { d.presets = (d.presets ?? []).filter((_, i) => i !== at); })} />
        </>
      )}
      <div className={styles.heading}>Add a preset</div>
      <Field label="Take a part from"><Select value={from.id} options={sources.map((s) => ({ value: s.id, label: s.label }))} onChange={setSource} /></Field>
      <Flow>
        {(from.design.items ?? []).map((item, k) => <div key={k} className={styles.chip} onClick={() => add(k)}>{describe(item)}</div>)}
      </Flow>
      <Hint>To combine several parts, put them in a Row, Column, Panel or Chip in the designer first.</Hint>
    </>
  );
};

const p_label = (label: string) => label || "Preset";

export const TemplatesSection = (props: SignsProps) => {
  const list = props.draft.templates;
  const [index, setIndex] = useState(0);
  const at = Math.min(index, list.length - 1);
  const template = list[at];
  const add = (name: string, design: Design) => {
    props.edit((d) => ({ ...d, templates: [...d.templates, { name, design: adopt(design, d, props.themes), changed: true }] }));
    setIndex(list.length);
  };
  const set = (patch: Partial<DraftTemplate>) => props.edit((d) => ({ ...d, templates: d.templates.map((t, i) => (i === at ? { ...t, ...patch, changed: true } : t)) }));
  const shown = useMemo(() => (template ? inDraft(template.design) : null), [props.theme, template?.design]);
  const nameOf = (d: Design) => d.name || "New sign";
  return (
    <>
      <Hint>Finished signs to start from, shown in the designer when the theme is picked.</Hint>
      {list.map((t, i) => (
        <ListRow key={t.file ?? `new ${i}`} on={i === at} onClick={() => setIndex(i)}>
          <div className={styles.rowLabel}>{t.name}</div>
          <div className={styles.hintInline}>{t.file ? "" : "New"}</div>
        </ListRow>
      ))}
      {list.length === 0 && <Hint>No templates yet.</Hint>}
      {template && shown && (
        <>
          <div className={styles.heading}>{p_label(template.name)}</div>
          <div className={styles.builderStripTall}><SignPreview design={shown} interactive={false} maxWidth={520} maxHeight={96} padding={8} /></div>
          <Field label="Name"><TextBox fill value={template.name} onChange={(name) => set({ name })} /></Field>
          <RowActions onDelete={() => props.edit((d) => ({ ...d, templates: d.templates.filter((_, i) => i !== at), removed: template.file ? [...d.removed, template.file] : d.removed }))}>
            <div className={styles.chip} title="Puts the sign that is open in the designer in this template's place"
              onClick={() => set({ design: adopt(props.current, props.draft, props.themes) })}>Replace with the sign in the designer</div>
          </RowActions>
        </>
      )}
      <div className={styles.heading}>Add a template</div>
      <div className={styles.inlineRow}><div className={styles.chip} onClick={() => add(nameOf(props.current), props.current)}>Add the sign in the designer</div></div>
      {props.templates.length > 0 && (
        <Field label="Or one of your own templates">
          <Select value="" options={[{ value: "", label: "Choose…" }, ...props.templates.map((t) => ({ value: t.id, label: t.name }))]}
            onChange={(id) => { const t = props.templates.find((x) => x.id === id); if (t) add(t.name, t.design); }} />
        </Field>
      )}
    </>
  );
};
