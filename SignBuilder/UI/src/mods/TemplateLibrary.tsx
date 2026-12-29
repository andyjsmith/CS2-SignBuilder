import { Scrollable } from "cs2/ui";
import { useState } from "react";
import { deleteTemplate, openTemplatesFolder, renameTemplate, saveTemplate } from "./bindings";
import { Design } from "./designModel";
import { SignPreview } from "./SignPreview";
import { TextBox } from "./Controls";
import { FolderIcon, PencilIcon, SaveIcon } from "./Icons";
import styles from "./SignEditor.module.scss";

export type Template = { id: string; name: string; builtIn?: boolean; design: Design };

/**
 * Template cards with a live thumbnail of each sign. Built-in templates ship with the mod (deleting one hides it);
 * the player's own are JSON files in ModsData/SignBuilder/Templates, easy to share.
 */
export const TemplateLibrary = (props: { templates: Template[]; current: Design; onPick: (t: Template) => void; onSaved?: () => void;
  onBlank: () => void }) => {
  const [naming, setNaming] = useState<{ id?: string; name: string } | null>(null);
  const [menu, setMenu] = useState<string | null>(null);
  const [search, setSearch] = useState("");
  const words = search.toLowerCase().split(/\s+/).filter((w) => w);
  const shown = props.templates.filter((t) => words.every((w) => t.name.toLowerCase().includes(w)));
  // Two cards per row, as separate rows: Gameface does not grow a wrapped flex row's height.
  const rows: Template[][] = [];
  for (let i = 0; i < shown.length; i += 2) rows.push(shown.slice(i, i + 2));

  const commit = () => {
    if (!naming || !naming.name.trim()) { setNaming(null); return; }
    if (naming.id) renameTemplate(naming.id, naming.name.trim());
    else saveTemplate(naming.name.trim(), props.current);
    if (!naming.id) props.onSaved?.();
    setNaming(null);
  };

  return (
    <div className={styles.library}>
      <div className={styles.searchRow}>
        <div className={styles.searchBox}><TextBox fill value={search} placeholder="Search templates" onChange={setSearch} /></div>
        <div className={styles.iconButton} title="Open the folder with your templates" onClick={() => openTemplatesFolder()}><FolderIcon /></div>
      </div>
      <Scrollable vertical trackVisibility="scrollable" className={styles.cards}>
        {rows.map((row, r) => (
          <div key={r} className={styles.cardRow}>
            {row.map((t) => (
              <div key={t.id} className={props.current.id && props.current.id === t.design.id ? styles.cardOn : styles.card} onClick={() => props.onPick(t)}>
                <div className={styles.thumb}>
                  <SignPreview design={t.design} interactive={false} maxWidth={106} maxHeight={66} padding={12} />
                </div>
                <div className={styles.cardName} title={t.name}>{t.name}</div>
                {!t.builtIn && <div className={styles.cardBadge} title="Your template"><PencilIcon /></div>}
                <div className={styles.cardMenu} title="More" onClick={(e) => { e.stopPropagation(); setMenu(menu === t.id ? null : t.id); }}>···</div>
                {menu === t.id && (
                  <div className={styles.cardActions} onClick={(e) => e.stopPropagation()}>
                    {!t.builtIn && <div className={styles.chip} onClick={() => { setNaming({ id: t.id, name: t.name }); setMenu(null); }}>Rename</div>}
                    {!t.builtIn && <div className={styles.chip} onClick={() => { saveTemplate(t.name, props.current, t.id); setMenu(null); }}>Overwrite with current</div>}
                    <div className={styles.chip} onClick={() => { deleteTemplate(t.id); setMenu(null); }}>{t.builtIn ? "Hide" : "Delete"}</div>
                  </div>
                )}
              </div>
            ))}
          </div>
        ))}
        {shown.length === 0 && <div className={styles.hint}>{search ? "No templates match." : "No templates yet."}</div>}
      </Scrollable>
      {naming ? (
        <div className={styles.libraryNaming}>
          <TextBox fill value={naming.name} autoFocus onChange={(name) => setNaming({ ...naming, name })} />
          <div className={styles.libraryActions}>
            <div className={styles.wideButton} onClick={commit}>{naming.id ? "Rename" : "Save template"}</div>
            <div className={styles.wideButton} onClick={() => setNaming(null)}>Cancel</div>
          </div>
        </div>
      ) : (
        <div className={styles.libraryActions}>
          <div className={styles.wideButton} onClick={props.onBlank}>New blank sign</div>
          <div className={styles.wideButton} title="Save this sign as a template of your own"
            onClick={() => setNaming({ name: props.current.name && !props.current.id ? props.current.name : "My sign" })}><SaveIcon size={0.9} /><span style={{ marginLeft: "6rem" }}>Save as mine</span></div>
        </div>
      )}
    </div>
  );
};
