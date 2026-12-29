import { useRem } from "cs2/utils";
import { ReactNode, useMemo, useState } from "react";
import { Design, getItem, kindOf } from "./designModel";
import { ArrowIcon, DuplicateIcon, MoonIcon, SunIcon, TrashIcon } from "./Icons";
import { SignBox, SignPreview } from "./SignPreview";
import { isMarkers } from "./themeModel";
import styles from "./SignEditor.module.scss";

const BACKDROP = "coui://signbuilder/Images/stage.jpg";
/** Signs stand at 70% of their full size (shown to players as 100%: LayoutOptions.kDefaultScale). */
const METERS_PER_INCH = 0.0254 * 0.7;
/** Drawn at this many pixels per inch and scaled to fit, but never larger than MAX_PPI (at the 1080p layout). */
const PPI = 4, MAX_PPI = 5;

/**
 * The sign being designed, on its posts over a road: click a part to select it, and act on it with the small toolbar
 * above the sign. Shown by day or by night, with the size it has in the world.
 */
export const Stage = (props: {
  design: Design; selected: string | null; onSelect: (path: string | null) => void;
  night: boolean; onNight: (night: boolean) => void;
  onMove: (delta: number) => void; onDuplicate: () => void; onDelete: () => void;
}) => {
  const { design, selected } = props;
  const rem = useRem();
  const [fit, setFit] = useState<SignBox | null>(null);
  const [at, setAt] = useState<number | null>(null);
  const inset = useMemo(() => ({ left: 75 * rem, right: 75 * rem, top: 112 * rem, bottom: 150 * rem }), [rem]);
  const item = selected != null ? getItem(design, selected) : null;
  const posts = isMarkers(design) ? [0.5] : [0.2, 0.8];
  const meters = (pixels: number) => (fit ? (pixels / fit.ppi) * METERS_PER_INCH : 0);
  // Where the part sits among its neighbors: the ends have nowhere further to go. Tabs stay on top of the sign.
  const index = selected != null ? Number(selected.split(".").pop()) : 0;
  const siblings = selected != null ? (selected.includes(".") ? getItem(design, selected.split(".").slice(0, -1).join("."))?.items ?? [] : design.items) : [];
  const moves = (delta: number) => !!item && item.type !== "tab" && !!siblings[index + delta] && siblings[index + delta].type !== "tab";
  const tool = (title: string, icon: ReactNode, onClick: () => void, on = true) => (
    <div className={on ? styles.iconButton : styles.iconButtonOff} title={title} onClick={() => { if (on) onClick(); }}>{icon}</div>
  );
  return (
    <div className={styles.stage}>
      <div className={styles.stageBack} style={{ backgroundImage: `url(${BACKDROP})` }} />
      <div className={props.night ? styles.stageNight : styles.stageDay} />
      {fit && posts.map((f) => (
        <div key={f} className={props.night ? styles.stagePostNight : styles.stagePost} style={{ left: fit.x + fit.w * f - 7 * rem + "px", top: fit.y + fit.h * (isMarkers(design) ? 0.05 : 0.4) + "px" }} />
      ))}
      <div className={styles.stageSign}>
        <SignPreview design={design} selected={selected} onSelect={props.onSelect} maxWidth={700} maxHeight={470}
          inset={inset} ppi={PPI} maxScale={(MAX_PPI * rem) / PPI} onFit={setFit} onSelectedAt={setAt} />
      </div>
      {fit && (
        <div className={styles.stageSize} style={{ left: fit.x + "px", width: fit.w + "px", top: fit.y + fit.h + 18 * rem + "px" }}>
          <div className={styles.stageSizeLine}>
            <div className={styles.stageSizeTick} /><div className={styles.stageSizeBar} /><div className={styles.stageSizeTick} />
          </div>
          <div className={styles.stageSizeText} title="At 100% sign size, with 4 m lanes">
            {`${meters(fit.w).toFixed(1)} × ${meters(fit.h).toFixed(1)} m, ${(meters(fit.w) / 4).toFixed(1)} lanes wide`}
          </div>
        </div>
      )}
      <div className={styles.stageTime}>
        <div className={props.night ? styles.segment : styles.segmentOn} title="By day" onClick={() => props.onNight(false)}><SunIcon /></div>
        <div className={props.night ? styles.segmentOn : styles.segment} title="By night" onClick={() => props.onNight(true)}><MoonIcon /></div>
      </div>
      {fit && item && (
        <div className={styles.stageTools} style={{ left: Math.max(130 * rem, (at ?? fit.x + fit.w / 2)) - 120 * rem + "px", top: fit.y - 52 * rem + "px" }}>
          <div className={styles.stageToolsName}>{kindOf(item)}</div>
          {tool("Move earlier", <ArrowIcon direction="up" size={15} />, () => props.onMove(-1), moves(-1))}
          {tool("Move later", <ArrowIcon direction="down" size={15} />, () => props.onMove(1), moves(1))}
          {tool("Duplicate this part", <DuplicateIcon size={14} />, props.onDuplicate)}
          {tool("Delete this part", <TrashIcon size={14} />, props.onDelete)}
        </div>
      )}
    </div>
  );
};
