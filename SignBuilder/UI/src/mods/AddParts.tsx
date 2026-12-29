import { Scrollable } from "cs2/ui";
import { ReactNode } from "react";
import { Item } from "./designModel";
import { PartIcon, ThemeShieldIcon } from "./Icons";
import { SignPreview } from "./SignPreview";
import { DESIGN_FORMAT, Theme, baseParts } from "./themeModel";
import styles from "./SignEditor.module.scss";

const LAYOUT = ["row", "column", "chip", "panel", "tab"];

/** Tiles in rows of <per>: laid out by hand, as a wrapped flex row does not grow in Gameface. */
const Tiles = (props: { per: number; tiles: ReactNode[] }) => (
  <>
    {Array.from({ length: Math.ceil(props.tiles.length / props.per) }, (_, r) => (
      <div key={r} className={styles.tileRow}>{props.tiles.slice(r * props.per, (r + 1) * props.per)}</div>
    ))}
  </>
);

/** Everything that can be added to the sign, by picture: the basic parts, and the theme's ready-made pieces as they will look. */
export const AddParts = (props: { theme?: Theme; markers: boolean; onAdd: (item: Item, insert?: "first") => void }) => {
  const { theme } = props;
  const parts = baseParts(theme, props.markers);
  const presets = props.markers ? [] : theme?.def.presets ?? [];
  const tile = (p: { label: string; item: Item }) => (
    <div key={p.label} className={styles.tile} onClick={() => props.onAdd(p.item)}>
      <div className={styles.tileArt}>
        {p.item.type === "shield" && theme?.def.shields?.[p.item.network]?.img
          ? <ThemeShieldIcon theme={theme} network={p.item.network} size={26} /> : <PartIcon type={p.item.type} size={0.85} />}
      </div>
      <div className={styles.tileName}>{p.label}</div>
    </div>
  );
  return (
    <Scrollable vertical trackVisibility="scrollable" className={styles.libraryScroll}>
      <div className={styles.label}>Content</div>
      <Tiles per={3} tiles={parts.filter((p) => !LAYOUT.includes(p.item.type)).map(tile)} />
      <div className={styles.tileHeading}>Layout</div>
      <Tiles per={3} tiles={parts.filter((p) => LAYOUT.includes(p.item.type)).map(tile)} />
      {presets.length > 0 && <div className={styles.tileHeading}>Ready-made</div>}
      <Tiles per={2} tiles={presets.map((p, i) => (
        <div key={i} className={styles.tileWide} title={p.label} onClick={() => props.onAdd(p.item, p.insert)}>
          <div className={styles.tileArtWide}>
            <SignPreview interactive={false} maxWidth={100} maxHeight={32} padding={2}
              design={presetSign(theme!, p.item)} />
          </div>
          <div className={styles.tileName}>{p.label}</div>
        </div>
      ))} />
    </Scrollable>
  );
};

const made = new Map<Item, any>();
/** A small sign with just a ready-made piece on it (kept, so its picture is only drawn once). */
const presetSign = (theme: Theme, item: Item) => {
  let sign = made.get(item);
  if (!sign) made.set(item, (sign = { formatVersion: DESIGN_FORMAT, theme: theme.id, scheme: theme.def.defaults?.scheme, border: 0, cornerRadius: 0, align: "center", items: [item] }));
  return sign;
};
