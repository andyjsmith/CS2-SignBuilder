import { useValue } from "cs2/api";
import { BackConsumer } from "cs2/input";
import { useEffect, useMemo, useRef, useState } from "react";
import { Arrange } from "./Arrange";
import {
  arrange, arrangeInfo$, cancelTool, editingDesign$, editorOpen$, replacing$, savePosts, setEditorOpen, startGantry, startPosts, templates$, themes$, libraries$, toolMode$, toolStatus$, undoKey$,
  closeTheme, deleteTheme, editTheme, saveTheme, themeDraft$, themeFiles$, themeResult$,
} from "./bindings";
import { Choice, Confirm, Field, UndoButtons } from "./Controls";
import { Designer, DesignerAction } from "./Designer";
import { registerLibraries, registerThemes } from "./SignPreview";
import { BuilderNote, ThemeBuilder } from "./ThemeBuilder";
import { ThemeDraft, ThemeFiles, draftState, readDraft, savePayload } from "./themeDraft";
import { SymbolLibrary, Theme, blankFor, convertDesign, themeOf } from "./themeModel";
import { Design, clone } from "./designModel";
import { useHistory } from "./history";
import { PlaceIcon } from "./Icons";
import { PlacementBar } from "./PlacementBar";
import { Template } from "./TemplateLibrary";

/** What the designer's sign is for. */
type Context =
  | { kind: "new" }
  | { kind: "postsEdit" }
  | { kind: "gantrySign"; index: number }
  /** <x>: where on the beam it goes (beside the others when not given). */
  | { kind: "gantryAdd"; x?: number };

type Question = { message: string; confirm: string; onConfirm: () => void };

const LOSE_GANTRY = "Close without building? The gantry and its changes will be lost.";

/**
 * Sign Builder's UI root. The designer edits one sign; from there it goes on roadside posts (placement bar) or
 * onto a gantry (pick a road, then the arrangement panel, which can send a sign back to the designer to edit).
 * Escape closes the dialog like the game's own; unsaved changes are asked about first.
 */
export const SignEditor = () => {
  const open = useValue(editorOpen$);
  const templatesJson = useValue(templates$);
  const editing = useValue(editingDesign$);
  const status = useValue(toolStatus$);
  const mode = useValue(toolMode$);
  const replacing = useValue(replacing$);
  const arrangeJson = useValue(arrangeInfo$);
  // Whether closing the arrangement would lose anything (a new gantry, or changes to a placed one).
  const gantryUnsaved = useMemo(() => { try { return arrangeJson ? JSON.parse(arrangeJson).dirty !== false : true; } catch { return true; } }, [arrangeJson]);
  const templates: Template[] = useMemo(() => { try { return JSON.parse(templatesJson); } catch { return []; } }, [templatesJson]);
  const themesJson = useValue(themes$);
  const themes: Theme[] = useMemo(() => { try { return JSON.parse(themesJson); } catch { return []; } }, [themesJson]);
  const librariesJson = useValue(libraries$);
  const libraries: Record<string, SymbolLibrary> = useMemo(() => { try { return JSON.parse(librariesJson); } catch { return {}; } }, [librariesJson]);
  // Libraries first: a theme's arrows come from them.
  useEffect(() => registerLibraries(libraries), [libraries]);
  useEffect(() => registerThemes(themes), [themes]);

  const history = useHistory<Design>(() => blankFor());
  const design = history.value;
  const setDesign = history.set;
  const [context, setContext] = useState<Context>({ kind: "new" });
  // The design as last loaded, placed or saved: any difference is an unsaved change.
  const [baseline, setBaseline] = useState(() => JSON.stringify(blankFor()));
  const [question, setQuestion] = useState<Question | null>(null);
  // A placed roadside sign's lights (as placed, and as changed in the designer).
  // The signs of a gantry being moved or duplicated (the designer holds only the sign it was last used for).
  const [moving, setMoving] = useState<Design[] | null>(null);
  const [lights, setLights] = useState({ placed: false, now: false });
  const dirty = JSON.stringify(design) !== baseline || lights.placed !== lights.now;
  /** Loads a design (template, placed sign, blank): it starts out unchanged. <fresh>: another sign, so earlier changes cannot be undone. */
  const load = (d: Design, fresh = false) => {
    if (fresh) history.reset(d);
    else setDesign(d);
    setBaseline(JSON.stringify(d));
  };
  const settle = () => setBaseline(JSON.stringify(design));
  /** Runs <then> now, or once the player confirms when there is something to lose. */
  const guard = (unsaved: boolean, message: string, then: () => void, confirm = "Discard") => {
    if (!unsaved) then();
    else setQuestion({ message, confirm, onConfirm: () => { setQuestion(null); then(); } });
  };

  // A placed structure opened for editing (or a design pushed by the harness).
  useEffect(() => {
    if (!editing) return;
    try {
      const payload = JSON.parse(editing);
      const first = (payload.designs ?? [])[0];
      setMoving(payload.kind === "gantry" ? payload.designs ?? [] : null);
      if (payload.kind === "posts" && first) {
        load(clone(first), true);
        setLights({ placed: !!payload.lights, now: !!payload.lights });
        setContext({ kind: "postsEdit" });
      } else if (payload.kind === "new" && first) {
        load(clone(first), true);
        setContext({ kind: "new" });
      } else {
        setContext({ kind: "new" });
      }
    } catch { /* ignore malformed payloads */ }
  }, [editing]);

  // Leaving the arrangement (built or canceled) returns any half-finished gantry sign edit to a plain design.
  useEffect(() => {
    if (mode !== "arrange" && (context.kind === "gantrySign" || context.kind === "gantryAdd")) setContext({ kind: "new" });
  }, [mode]);

  useEffect(() => { if (!open) setQuestion(null); }, [open]);

  // The theme builder's draft, and what it was when opened or last saved.
  const draftJson = useValue(themeDraft$);
  const filesJson = useValue(themeFiles$);
  const resultJson = useValue(themeResult$);
  const files: ThemeFiles = useMemo(() => {
    try { const f = JSON.parse(filesJson); return { images: f.images ?? [], fonts: f.fonts ?? [] }; } catch { return { images: [], fonts: [] }; }
  }, [filesJson]);
  const drafts = useHistory<ThemeDraft | null>(null);
  const draft = drafts.value;
  const [draftSaved, setDraftSaved] = useState("");
  const [note, setNote] = useState<BuilderNote>(null);
  // "Save and use": goes on to the designer once the save is in.
  const [using, setUsing] = useState(false);
  useEffect(() => {
    const d = draftJson ? readDraft(draftJson) : null;
    // The same theme read back after a save: what was changed before it can still be undone.
    if (d && draft && d.id === draft.id) drafts.set(d);
    else drafts.reset(d);
    setDraftSaved(d ? draftState(d) : "");
    if (!d) setNote(null);
  }, [draftJson]);
  const draftDirty = useMemo(() => !!draft && draftState(draft) !== draftSaved, [draft, draftSaved]);
  /** The theme picked in the designer: on a fresh sign, or the sign there moved to it. */
  const pickTheme = (id: string) => {
    const theme = themes.find((t) => t.id === id);
    if (theme) {
      if (context.kind === "new" && !dirty) load(blankFor(theme));
      else setDesign(convertDesign(design, theme, themeOf(themes, design)));
    }
    closeTheme();
  };
  // The theme being deleted: the designer's sign needs its unit to move to another theme.
  const deleting = useRef<Theme | undefined>(undefined);
  useEffect(() => {
    if (!resultJson) return;
    let result: { action: string; ok: boolean; id?: string; message?: string };
    try { result = JSON.parse(resultJson); } catch { return; }
    setNote(!result.ok ? { ok: false, text: result.message ?? "That did not work." } : result.action === "save" ? { ok: true, text: "Saved." } : null);
    // The designer's sign cannot stay in a theme that is gone.
    const us = themes.find((t) => t.id === "us");
    if (result.action === "delete" && result.ok && us && design.theme === result.id) {
      const moved = convertDesign(design, us, deleting.current);
      // Not undoable: the theme is gone.
      history.reset(moved);
      if (!dirty) setBaseline(JSON.stringify(moved));
    }
    if (result.action !== "save") return;
    if (using && result.ok && result.id) pickTheme(result.id);
    setUsing(false);
  }, [resultJson]);

  // Ctrl+Z and Ctrl+Y go to whatever is open: the gantry, the theme builder or the designer.
  const undoKey = useValue(undoKey$);
  const undoSeen = useRef(undoKey);
  useEffect(() => {
    if (undoKey === undoSeen.current) return;
    undoSeen.current = undoKey;
    if (!open || question) return;
    const op = undoKey.endsWith("redo") ? "redo" : "undo";
    if (mode === "arrange" && context.kind !== "gantrySign" && context.kind !== "gantryAdd") arrange({ op });
    else if (mode === "posts" || mode === "pickRoad") return;
    else if (draft) drafts[op]();
    else history[op]();
  }, [undoKey]);

  if (!open) return null;
  const close = () => { setQuestion(null); cancelTool(); setEditorOpen(false); };
  const overlay = question && (
    <Confirm message={question.message} confirm={question.confirm} cancel="Keep editing" onConfirm={question.onConfirm} onCancel={() => setQuestion(null)} />
  );
  // Escape works like the game's own dialogs: it closes this one (or dismisses an open question).
  const withBack = (content: any, onBack: () => void) => (
    <BackConsumer onAction={() => (question ? setQuestion(null) : onBack())}>{content}</BackConsumer>
  );

  if (mode === "arrange" && context.kind !== "gantrySign" && context.kind !== "gantryAdd") {
    const closeGantry = (unsaved: boolean) => guard(unsaved, LOSE_GANTRY, close);
    return withBack(
      <Arrange overlay={overlay} onClose={closeGantry}
        onCancel={(unsaved) => guard(unsaved, "Cancel this gantry? Its changes will be lost.", () => arrange({ op: "cancel" }))}
        themes={themes} onEditSign={(index, d) => { load(clone(d), true); setContext({ kind: "gantrySign", index }); }}
        onAddSign={(x) => { load(blankFor(themeOf(themes, design)), true); setContext({ kind: "gantryAdd", x }); }} />,
      // Escape always asks (it is easy to press by accident).
      () => guard(true, gantryUnsaved ? LOSE_GANTRY : "Close the gantry editor?", close, gantryUnsaved ? "Discard" : "Close"),
    );
  }
  if (mode === "posts" || mode === "pickRoad") {
    const placed = mode === "pickRoad" ? moving : null;
    return <PlacementBar status={status} replacing={replacing} designs={placed ?? [design]} themes={themes} onClose={close} onEdit={placed ? undefined : () => cancelTool()} />;
  }

  if (draft) {
    const closeBuilder = () => guard(draftDirty, "Close the theme builder? Your changes to the theme since the last save will be lost.", closeTheme);
    const save = () => { setNote(null); saveTheme(savePayload(draft)); };
    return withBack(
      <ThemeBuilder key={draft.id} draft={draft} dirty={draftDirty} files={files} themes={themes} libraries={libraries} current={design} note={note}
        templates={templates.filter((t) => !t.builtIn)} edit={(change) => { setNote(null); drafts.set((d) => (d ? change(d) : d)); }}
        undo={<UndoButtons canUndo={drafts.canUndo && !question} canRedo={drafts.canRedo && !question} onUndo={drafts.undo} onRedo={drafts.redo} />}
        onSave={save} onUse={() => { if (draftDirty) { setUsing(true); save(); } else pickTheme(draft.id); }}
        onDelete={() => guard(true, "Delete this theme? Signs made with it are drawn in the United States theme when they are next rebuilt. Its folder is kept in ModsData/SignBuilder/DeletedThemes.",
          () => { deleting.current = themes.find((t) => t.id === draft.id); deleteTheme(draft.id); }, "Delete")}
        onClose={closeBuilder} overlay={overlay} />,
      closeBuilder,
    );
  }

  let title = "Sign Builder";
  let actions: DesignerAction[];
  // Once the placed sign is saved, moved or duplicated (nothing is being replaced), it is a plain design again.
  const shown: Context = context.kind === "postsEdit" && !replacing ? { kind: "new" } : context;
  const editingPosts = shown.kind === "postsEdit";
  switch (shown.kind) {
    case "postsEdit":
      title = "Edit roadside sign";
      actions = [
        { label: "Save", primary: true, onSelect: () => { settle(); setLights({ placed: lights.now, now: lights.now }); savePosts(design, lights.now); } },
        { label: "Cancel", title: "Keep the placed sign as it is",
          onSelect: () => guard(dirty, "Discard your changes to this sign?", close) },
      ];
      break;
    case "gantrySign":
      title = `Edit gantry sign ${shown.index + 1}`;
      actions = [
        { label: "Done", primary: true, onSelect: () => { arrange({ op: "replaceSign", index: shown.index, design }); setContext({ kind: "new" }); } },
        { label: "Cancel", onSelect: () => guard(dirty, "Discard your changes to this sign?", () => setContext({ kind: "new" })) },
      ];
      break;
    case "gantryAdd":
      title = "Add a sign to the gantry";
      actions = [
        { label: "Add to gantry", primary: true, onSelect: () => { arrange({ op: "addSign", design, x: shown.x }); setContext({ kind: "new" }); } },
        { label: "Cancel", onSelect: () => guard(dirty, "Discard this sign?", () => setContext({ kind: "new" })) },
      ];
      break;
    default:
      actions = [
        { label: "Gantry", icon: <PlaceIcon kind="gantry" />, title: "Over the road on a truss or tube structure", onSelect: () => { settle(); setMoving(null); startGantry([design]); } },
        { label: "Roadside", icon: <PlaceIcon kind="roadside" />, title: "On posts beside the road", onSelect: () => { settle(); startPosts(design); } },
        { label: "Prop", icon: <PlaceIcon kind="prop" />, title: "Just the sign, no supports: on any surface or the side of an elevated road", onSelect: () => { settle(); startPosts(design, "surface"); } },
      ];
  }

  // Closing while one of a gantry's signs is open loses the whole gantry.
  const inGantry = context.kind === "gantrySign" || context.kind === "gantryAdd";
  const requestClose = () => guard(dirty || inGantry, inGantry ? LOSE_GANTRY : "Close the Sign Builder? Your changes to this sign will be lost.", close);
  const escape = () => (dirty || inGantry ? requestClose() : guard(true, "Close the Sign Builder?", close, "Close"));
  return withBack(
    <Designer design={design} setDesign={setDesign} onTemplateSaved={settle}
      onLoad={(d, then) => guard(dirty, "Load this? Your changes to the current sign will be lost.", () => { load(d); then(); })} templates={templates} themes={themes} libraries={libraries}
      title={title} actions={actions} onClose={requestClose} overlay={overlay} onEditTheme={editTheme} themeError={note && !note.ok ? note.text : undefined}
      undo={<UndoButtons canUndo={history.canUndo && !question} canRedo={history.canRedo && !question} onUndo={history.undo} onRedo={history.redo} />}
      extra={editingPosts ? (
        <Field label="Lights">
          <Choice options={[{ value: "off", label: "Off" }, { value: "on", label: "On", title: "A light fixture below the sign, lit at night" }]}
            value={lights.now ? "on" : "off"} onChange={(v) => setLights({ ...lights, now: v === "on" })} />
        </Field>
      ) : undefined} />,
    escape,
  );
};
