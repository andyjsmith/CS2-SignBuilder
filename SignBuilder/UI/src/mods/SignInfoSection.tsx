import { useValue } from "cs2/api";
import { getModule } from "cs2/modding";
import { AutoNavigationScope, type NavigationDirection } from "cs2/input";
import { Button } from "cs2/ui";
import { ReactNode, useMemo } from "react";
import { duplicateSelected, editSelected, moveSelected, themes$ } from "./bindings";
import { Design, supportLabel, titleOf } from "./designModel";
import { DuplicateIcon, EditIcon, MoveIcon } from "./Icons";
import { SignPreview } from "./SignPreview";
import { Theme, shieldLabels, themeOf } from "./themeModel";
import styles from "./SignEditor.module.scss";

// Vanilla selected-info building blocks; plain divs if a game update moves them.
const load = (path: string, name: string): any => {
  try { return getModule(path, name); } catch { return null; }
};
const InfoSection = load("game-ui/game/components/selected-info-panel/shared-components/info-section/info-section.tsx", "InfoSection");

// Declared once at module level: a component declared inside another's render is a new type on every render, so
// React would recreate these game buttons (and their focus registrations) each time the panel updates.
const Action = (p: { label: string; icon: ReactNode; onSelect: () => void }) => (
  <div className={styles.infoAction}>
    <Button variant="flat" className={styles.infoButton} onSelect={p.onSelect}>
      <div className={styles.infoActionLabel}>{p.icon}<div className={styles.barButtonText}>{p.label}</div></div>
    </Button>
  </div>
);

/**
 * Selected-object panel section for placed Sign Builder structures (C#: Systems/SignInfoSection.cs): the sign (the
 * first of a gantry's), what it stands on, and Edit, Move and Duplicate. <design>: the sign as JSON.
 */
export const SignInfoSection = (props: { support?: string; signs?: number; lights?: boolean; design?: string }) => {
  const design: Design | null = useMemo(() => { try { return props.design ? JSON.parse(props.design) : null; } catch { return null; } }, [props.design]);
  const themesJson = useValue(themes$);
  const name = useMemo(() => {
    if (!design) return "No signs";
    let themes: Theme[] = [];
    try { themes = JSON.parse(themesJson); } catch { /* plates go by their codes */ }
    return titleOf(design, 0, shieldLabels(themeOf(themes, design)));
  }, [design, themesJson]);
  const signs = props.signs ?? 0;
  const content = (
    <div className={styles.infoSection} data-sb-info>
      <div className={styles.infoTop}>
        <div className={styles.infoThumb}>{design && <SignPreview design={design} interactive={false} maxWidth={136} maxHeight={86} padding={14} />}</div>
        <div className={styles.infoTexts}>
          <div className={styles.infoName}>{name}</div>
          <div className={styles.infoFact}>{props.support ? supportLabel(props.support) : ""}</div>
          <div className={styles.infoFact}>{`${signs === 1 ? "1 sign" : `${signs} signs`}, lights ${props.lights ? "on" : "off"}`}</div>
        </div>
      </div>
      {/* The section's focus node takes a single child: the three buttons go in one navigation scope. */}
      <AutoNavigationScope direction={"horizontal" as NavigationDirection}>
        <div className={styles.infoButtons}>
          <Action label="Edit" icon={<EditIcon />} onSelect={() => editSelected()} />
          <Action label="Move" icon={<MoveIcon />} onSelect={() => moveSelected()} />
          <Action label="Duplicate" icon={<DuplicateIcon size={13} />} onSelect={() => duplicateSelected()} />
        </div>
      </AutoNavigationScope>
    </div>
  );
  return InfoSection ? <InfoSection disableFocus>{content}</InfoSection> : content;
};
