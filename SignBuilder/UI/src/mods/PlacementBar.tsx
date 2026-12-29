import { useValue } from "cs2/api";
import { AutoNavigationScope } from "cs2/input";
import { ReactNode, useMemo } from "react";
import { adjust, placeInfo$, setPlaceValue } from "./bindings";
import { NumberBox } from "./Controls";
import { DialogBox, useDialogDrag } from "./Dialog";
import { Design, titleOf } from "./designModel";
import { EditIcon, FreePlaceIcon, SnapIcon } from "./Icons";
import { SignPreview } from "./SignPreview";
import { Theme, shieldLabels, themeOf } from "./themeModel";
import styles from "./SignEditor.module.scss";

type PlaceInfo = {
  surface?: boolean; free?: boolean; angle?: number; elevation?: number; scale?: number; posts?: boolean; bottom?: number; lift?: number; gap?: number;
  lights?: boolean;
};
const meters = (v?: number) => Math.round((v ?? 0) * 100) / 100;

/** A setting of the bar: its name, the mouse shortcut that changes it too, and its control. */
const Setting = (p: { label: string; keys?: string; children: ReactNode }) => (
  <div className={styles.placeSetting}>
    <div className={styles.placeSettingTop}>
      <div className={styles.placeSettingName}>{p.label}</div>
      {p.keys && <div className={styles.keyHint}>{p.keys}</div>}
    </div>
    {p.children}
  </div>
);

/**
 * The bar above the game's toolbar while placing a roadside sign or prop, or choosing where a gantry goes.
 * <designs>: the signs being placed; <onEdit>: back to the designer with the sign (not offered when absent).
 */
export const PlacementBar = (props: { status: string; replacing: boolean; designs: Design[]; themes: Theme[]; onEdit?: () => void; onClose: () => void }) => {
  const infoJson = useValue(placeInfo$);
  const info: PlaceInfo = useMemo(() => { try { return JSON.parse(infoJson); } catch { return {}; } }, [infoJson]);
  const { offset, startDrag } = useDialogDrag();
  const first = props.designs[0];
  const kind = info.surface ? "Prop sign" : info.posts ? "Roadside sign" : "Gantry";
  const name = props.designs.length > 1 ? `${props.designs.length} signs`
    : first ? first.name || titleOf(first, 0, shieldLabels(themeOf(props.themes, first))) : "No signs yet";
  // Freely placed, the base goes up and down; snapped to a road, the sign or structure itself does.
  const free = !!info.free || !!info.surface;
  const mode = (value: "road" | "free", label: string, icon: ReactNode, title: string) => (
    <div data-sb-place={value} className={(value === "free") === !!info.free ? styles.placeModeOn : styles.placeMode} title={title} onClick={() => adjust(value)}>
      {icon}
      <div className={styles.pickName}>{label}</div>
    </div>
  );
  return (
    <div className={styles.dockBottom}>
      {!!props.status && <div className={styles.placeStatus}>{props.status}</div>}
      <DialogBox className={`${styles.dialog} ${styles.placingBar}`} style={{ left: offset.x + "px", top: offset.y + "px" }}>
        <AutoNavigationScope>
        <div className={styles.placeRow} data-sb-placebar>
          <div className={styles.placeSign} onMouseDown={startDrag}>
            <div className={styles.placeThumb}>{first && <SignPreview design={first} interactive={false} maxWidth={104} maxHeight={66} padding={10} />}</div>
            <div className={styles.placeTexts}>
              <div className={styles.placeKind}>{props.replacing ? `Move ${kind.toLowerCase()}` : kind}</div>
              <div className={styles.placeName} title={name}>{name}</div>
              {props.onEdit && (
                <div className={styles.placeEdit} title="Back to the designer with this sign" onMouseDown={(e) => e.stopPropagation()} onClick={props.onEdit}>
                  <EditIcon size={0.85} /><div className={styles.barButtonText}>Edit sign</div>
                </div>
              )}
            </div>
          </div>
          <div className={styles.placeLine} />
          {!info.surface && mode("road", "Snap to road", <SnapIcon />, "Stand beside the road under the mouse, turned to face its traffic")}
          {!info.surface && mode("free", "Free", <FreePlaceIcon />, "Stand anywhere, turned any way")}
          {!info.surface && <div className={styles.placeLine} />}
          <Setting label={info.posts && !info.surface ? "Sign bottom" : free && !info.surface ? "Base" : "Height"} keys="Ctrl + wheel">
            {info.posts && !info.surface
              ? <NumberBox compact value={meters(info.bottom)} step={0.25} min={0.2} max={free ? 42.15 : 14.15} unit=" m" onChange={(v) => setPlaceValue("bottom", v)} />
              : <NumberBox compact value={meters(free ? info.elevation : info.lift)} step={0.25} min={free ? -5 : -5.3} max={free ? 40 : 12} unit=" m"
                  onChange={(v) => setPlaceValue(free ? "elevation" : "lift", v)} />}
          </Setting>
          {free ? (
            <Setting label="Turn" keys="Right-drag">
              <NumberBox compact value={Math.round(info.angle ?? 0)} step={15} min={-360} max={720} unit="°" onChange={(v) => setPlaceValue("angle", v)} />
            </Setting>
          ) : (
            <Setting label={info.posts ? "From road" : "Posts from road"} keys="Alt + wheel">
              <NumberBox compact value={meters(info.gap)} step={0.25} min={info.posts ? -1 : -2} max={30} unit=" m" onChange={(v) => setPlaceValue("gap", v)} />
            </Setting>
          )}
          {info.posts && !info.surface && (
            <Setting label="Size">
              <NumberBox compact value={Math.round((info.scale ?? 1) * 100)} step={5} min={50} max={170} unit="%" onChange={(v) => setPlaceValue("scale", v)} />
            </Setting>
          )}
          {info.posts && !info.surface && (
            <Setting label="Lights">
              <div className={styles.segments} title="A light fixture below the sign, lit at night">
                <div className={info.lights ? styles.segment : styles.segmentOn} onClick={() => adjust("lightsOff")}>Off</div>
                <div className={info.lights ? styles.segmentOn : styles.segment} onClick={() => adjust("lightsOn")}>On</div>
              </div>
            </Setting>
          )}
          <div className={styles.placeClose}><div className={styles.dialogClose} title="Close" onClick={props.onClose} /></div>
        </div>
        </AutoNavigationScope>
      </DialogBox>
    </div>
  );
};
