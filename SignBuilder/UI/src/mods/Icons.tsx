// Small inline icons for the editor's option buttons (Gameface renders inline SVG; no icon font needed).
import { useRenderer } from "./SignPreview";
import { LibrarySymbol } from "./themeModel";

// The editor's own arrow buttons (raise, lower, nudge): one up-pointing shape, turned.
const BUTTON_ARROW = "M96.2 65.1 L53.5 1.9 C52.7 0.7 51.5 0 50 0 C48.5 0 47.3 0.7 46.5 1.9 L3.8 65.1 " +
  "C3.4 65.7 3.2 66.5 3.2 67.4 C3.2 69.7 5 71.6 7.4 71.6 C7.7 71.6 8 71.5 8.4 71.5 L38.7 64.2 L35 150 " +
  "L65 150 L61.3 64.2 L91.6 71.5 C92 71.5 92.3 71.6 92.6 71.6 C95 71.6 96.8 69.7 96.8 67.4 C96.8 66.5 96.6 65.7 96.2 65.1 Z";
const BUTTON_TURN: Record<string, number> = {
  up: 0, "up-right": 45, right: 90, "down-right": 135, down: 180, "down-left": -135, left: -90, "up-left": -45,
};

/** An arrow for the editor's own buttons (not a theme's arrow). */
export const ArrowIcon = (props: { direction: string; size?: number; color?: string }) => {
  const size = props.size ?? 18;
  return (
    <svg width={size + "rem"} height={size + "rem"} viewBox="-25 0 150 150">
      <path d={BUTTON_ARROW} fill={props.color ?? "#ffffff"} transform={`rotate(${BUTTON_TURN[props.direction] ?? 0} 50 75)`} />
    </svg>
  );
};

/**
 * One of a theme's arrows, drawn by the sign renderer from the theme's symbol libraries (so the button shows exactly
 * what the sign gets). <box>: the view box shared by the style's buttons; the arrow's own when absent.
 */
export const ThemeArrowIcon = (props: {
  theme: string; style?: string; direction: string; library?: string; box?: number[]; size?: number; color?: string;
}) => {
  const renderer = useRenderer();
  const size = props.size ?? 18;
  if (!renderer) return <svg width={size + "rem"} height={size + "rem"} />;
  const g = renderer.arrowGeometry(props.theme, props.style, props.direction, undefined, props.library);
  const v = g.viewBox, s = Math.max(v[2], v[3]);
  const box = props.box ?? [v[0] + v[2] / 2 - s / 2, v[1] + v[3] / 2 - s / 2, s, s];
  return (
    <svg width={size + "rem"} height={size + "rem"} viewBox={box.join(" ")}>
      <path d={g.d} fill={props.color ?? "#ffffff"} transform={g.transform ?? undefined} />
    </svg>
  );
};

/** A library symbol in a square <size> (legend-colored parts in <color>). */
export const SymbolIcon = (props: { symbol?: LibrarySymbol; size?: number; color?: string; /** As large as fits this box, instead of in a square. */ fit?: { w: number; h: number } }) => {
  const size = props.size ?? 28;
  const sym = props.symbol;
  if (sym && props.fit) {
    const [x, y, w, h] = sym.viewBox, k = Math.min(props.fit.w / w, props.fit.h / h);
    return (
      <svg width={w * k + "rem"} height={h * k + "rem"} viewBox={[x, y, w, h].join(" ")}>
        {sym.parts.map((p, i) => (
          <path key={i} d={p.d} fill={p.fill === "currentColor" ? props.color ?? "#ffffff" : p.fill} transform={p.transform} fillRule={p.rule as any} />
        ))}
      </svg>
    );
  }
  if (!sym) return <svg width={size + "rem"} height={size + "rem"} />;
  const v = sym.viewBox, s = Math.max(v[2], v[3]);
  return (
    <svg width={size + "rem"} height={size + "rem"} viewBox={[v[0] + v[2] / 2 - s / 2, v[1] + v[3] / 2 - s / 2, s, s].join(" ")}>
      {sym.parts.map((p, i) => (
        <path key={i} d={p.d} fill={p.fill === "currentColor" ? props.color ?? "#ffffff" : p.fill} transform={p.transform} fillRule={p.rule as any} />
      ))}
    </svg>
  );
};

/** Built-in (read-only) template badge. */
export const LockIcon = () => (
  <svg width="10rem" height="12rem" viewBox="0 0 10 12">
    <path d="M2.5 5 V3.5 a2.5 2.5 0 0 1 5 0 V5" stroke="#ffffff" strokeWidth="1.4" fill="none" />
    <rect x="1" y="5" width="8" height="6.5" rx="1" fill="#ffffff" />
  </svg>
);

/** The player's own (editable) template badge. */
export const PencilIcon = () => (
  <svg width="12rem" height="12rem" viewBox="0 0 12 12">
    <path d="M1 11 L1.6 8.2 L8.4 1.4 L10.6 3.6 L3.8 10.4 Z" fill="#ffd400" />
  </svg>
);

/** Two overlapping sheets, for duplicate buttons. */
export const DuplicateIcon = (props: { size?: number }) => (
  <svg width={(props.size ?? 12) + "rem"} height={(props.size ?? 12) + "rem"} viewBox="0 0 12 12">
    <rect x="0.75" y="0.75" width="7" height="7" rx="1" fill="none" stroke="#ffffff" strokeWidth="1.5" />
    <rect x="4" y="4" width="7.25" height="7.25" rx="1" fill="#ffffff" />
  </svg>
);

/** A bent arrow: back (undo), or forward (redo). */
export const UndoIcon = (props: { redo?: boolean; size?: number }) => (
  <svg width={(props.size ?? 14) + "rem"} height={(props.size ?? 14) + "rem"} viewBox="0 0 16 16">
    <path d={props.redo ? "M10 1 L15 5.5 L10 10 V7 H6.5 A2.5 2.5 0 0 0 6.5 12 H11 V14 H6.5 A4.5 4.5 0 0 1 6.5 4 H10 Z" : "M6 1 L1 5.5 L6 10 V7 H9.5 A2.5 2.5 0 0 1 9.5 12 H5 V14 H9.5 A4.5 4.5 0 0 0 9.5 4 H6 Z"} fill="#ffffff" />
  </svg>
);

/** A small trash can, for delete buttons. */
export const TrashIcon = (props: { size?: number }) => (
  <svg width={(props.size ?? 12) + "rem"} height={(props.size ?? 12) + "rem"} viewBox="0 0 12 12">
    <rect x="1" y="2" width="10" height="1.5" fill="#ffffff" />
    <rect x="4.5" y="0.5" width="3" height="1.5" fill="#ffffff" />
    <path d="M2.5 4 H9.5 L9 11.5 H3 Z" fill="#ffffff" />
  </svg>
);

/** Text-alignment icon: four lines aligned left, center or right. */
export const AlignIcon = (props: { align: string }) => {
  const widths = [16, 10, 14, 8];
  const x = (w: number) => (props.align === "end" ? 18 - w : props.align === "center" ? (18 - w) / 2 : 0) + 1;
  return (
    <svg width="20rem" height="16rem" viewBox="0 0 20 16">
      {widths.map((w, i) => <rect key={i} x={x(w)} y={1 + i * 4} width={w} height="2" fill="#ffffff" />)}
    </svg>
  );
};

/** A sign outline with an exit tab on the given side (or none). */
export const ExitTabIcon = (props: { side: string }) => (
  <svg width="28rem" height="18rem" viewBox="0 0 28 18">
    {props.side !== "none" && <rect x={props.side === "left" ? 1 : 15} y="1" width="12" height="6" fill="#2e9d6a" stroke="#ffffff" strokeWidth="1" />}
    <rect x="1" y="6" width="26" height="11" fill="#2e9d6a" stroke="#ffffff" strokeWidth="1" />
  </svg>
);

/** EXIT ONLY panel icon: a sign with a yellow bar and its arrows. */
export const ExitOnlyIcon = (props: { arrows: number }) => (
  <svg width="28rem" height="18rem" viewBox="0 0 28 18">
    <rect x="1" y="1" width="26" height="16" fill="#2e9d6a" stroke="#ffffff" strokeWidth="1" />
    {props.arrows > 0 && <rect x="1.5" y="11" width="25" height="5.5" fill="#ffcc00" />}
    {props.arrows > 0 && <path d="M12 12 h2 v2 h1.5 l-2.5 2.2 l-2.5 -2.2 h1.5 z" fill="#000000" />}
    {props.arrows > 1 && <path d="M4 12 h2 v2 h1.5 l-2.5 2.2 l-2.5 -2.2 h1.5 z M21 12 h2 v2 h1.5 l-2.5 2.2 l-2.5 -2.2 h1.5 z" fill="#000000" />}
  </svg>
);

/** A theme's route plate as a small icon: its artwork, or a colored plate with its prefix. */
export const ThemeShieldIcon = (props: { theme?: { base: string; def: any }; network: string; size?: number }) => {
  const s = props.theme?.def?.shields?.[props.network];
  if (!s) return <span>{props.network}</span>;
  const size = props.size ?? 22;
  // Artwork keeps its shape (a wider plate is drawn at the icon's height).
  if (s.img) return <img src={props.theme!.base + s.img} style={{ width: `${Math.round(size * (s.aspect ?? 1))}rem`, height: `${size}rem` }} />;
  if (s.shape === "ellipse") return <div style={{ width: "24rem", height: "18rem", borderRadius: "50%", backgroundColor: s.bg ?? "#fff", border: `2rem solid ${s.border ?? "#000"}` }} />;
  const label = ((s.prefix ?? "") + (s.default ?? "")).trim() || props.network;
  return (
    <div style={{ padding: "1rem 5rem", fontSize: "12rem", fontWeight: "bold", color: s.fg ?? "#000", backgroundColor: s.shape === "plain" ? "rgba(0,0,0,0.5)" : s.bg ?? "#fff",
      border: s.border ? `2rem solid ${s.border}` : undefined, borderRadius: "3rem", whiteSpace: "nowrap" }}>{label}</div>
  );
};

// Line drawings for the editors' buttons and tiles. Colors and widths are set on every shape rather than inherited.
const LINE = { fill: "none", stroke: "#ffffff", strokeWidth: 1.6 };
const GREEN = "#006b45", YELLOW = "#ffcc00";
const svg = (w: number, h: number, body: any, size = 1) => (
  <svg width={w * size + "rem"} height={h * size + "rem"} viewBox={`0 0 ${w} ${h}`}>{body}</svg>
);
const lines = (w: number, h: number, ...paths: string[]) => (props: { size?: number; color?: string }) =>
  svg(w, h, paths.map((d, i) => <path key={i} d={d} {...LINE} stroke={props.color ?? "#ffffff"} />), props.size);

export const AutoIcon = lines(18, 16, "M1 2 V14 M17 2 V14", "M4 5 H8 V11 H4 Z", "M10 5 H14 V11 H10 Z");
export const SwapIcon = lines(18, 16, "M2 5 H15 L12 2", "M16 11 H3 L6 14");
export const MoveIcon = lines(16, 16, "M8 1 V15 M1 8 H15", "M6 3 L8 1 L10 3 M6 13 L8 15 L10 13", "M3 6 L1 8 L3 10 M13 6 L15 8 L13 10");
export const EditIcon = lines(16, 16, "M2.5 13.5 L3.2 10.5 L10.5 3 L13 5.5 L5.5 12.8 Z");
export const SaveIcon = lines(16, 16, "M2.5 2.5 H11.5 L13.5 4.5 V13.5 H2.5 Z", "M5 2.5 V6.5 H10 V2.5", "M5 13.5 V9.5 H11 V13.5");
export const FolderIcon = lines(18, 16, "M2 13.5 V2.5 H7 L9 4.5 H16 V13.5 Z");
export const PlusIcon = lines(16, 16, "M8 2 V14 M2 8 H14");
export const WidthIcon = lines(20, 20, "M2 10 H18", "M6 6 L2 10 L6 14", "M14 6 L18 10 L14 14");
export const HeightIcon = lines(20, 20, "M10 2 V18", "M6 6 L10 2 L14 6", "M6 14 L10 18 L14 14");
/** A plain triangle: moves a part up or down the list (an arrow would look like one for the sign). */
export const TriangleIcon = (props: { up?: boolean }) => (
  <svg width="11rem" height="11rem" viewBox="0 0 12 12"><path d={props.up ? "M6 2 L11.5 10 L0.5 10 Z" : "M6 10 L11.5 2 L0.5 2 Z"} fill="#ffffff" /></svg>
);

export const CaretIcon = (props: { up?: boolean }) => svg(12, 8, <path d={props.up ? "M1 7 L6 2 L11 7" : "M1 1 L6 6 L11 1"} {...LINE} strokeWidth={2} />);
export const BulbIcon = (props: { on?: boolean }) => svg(16, 16, (
  <>
    <path d="M5.5 12.5 V11 A4.5 4.5 0 1 1 10.5 11 V12.5 Z" {...LINE} stroke={props.on ? "#ffe48a" : "#ffffff"} fill={props.on ? "#ffd400" : "none"} />
    <path d="M6.5 14.8 H9.5" {...LINE} stroke={props.on ? "#ffe48a" : "#ffffff"} />
  </>
));
export const SunIcon = () => svg(16, 16, (
  <>
    <circle cx="8" cy="8" r="3" {...LINE} />
    <path d="M8 1 V2.6 M8 13.4 V15 M1 8 H2.6 M13.4 8 H15 M3 3 L4.2 4.2 M11.8 11.8 L13 13 M13 3 L11.8 4.2 M4.2 11.8 L3 13" {...LINE} />
  </>
));
export const MoonIcon = () => svg(16, 16, <path d="M13.5 9.5 A6 6 0 0 1 6.5 2.5 A6 6 0 1 0 13.5 9.5 Z" {...LINE} />);

/** What each kind of part looks like, for the "Add part" tiles and the parts list. */
export const PartIcon = (props: { type: string; size?: number }) => {
  const faint = { ...LINE, stroke: "rgba(255, 255, 255, 0.55)" };
  const body = (() => {
    switch (props.type) {
      case "text": return <path d="M7 9 V7 H23 V9 M15 7 V23 M12 23 H18" {...LINE} />;
      case "arrow": return <path d="M8 22 L22 8 M11 8 H22 V19" {...LINE} strokeWidth={3} />;
      case "symbol": return <><rect x="4" y="4" width="22" height="22" rx="3" {...LINE} /><path d="M10 22 V9 H17 V22 M8.5 22 H18.5 M17 13 H19.5 V19 A1.5 1.5 0 0 0 22.5 19 V12 L20.5 10" {...LINE} /></>;
      case "diagram": return <><path d="M12 26 V6 M12 18 C12 13 21 14 21 7" {...LINE} strokeWidth={3} /><path d="M8.5 9 L12 4.5 L15.5 9" {...LINE} strokeWidth={2} /></>;
      case "led": return (
        <>
          <rect x="1" y="7" width="28" height="16" rx="1.5" {...LINE} />
          {[0, 1, 2, 3, 4, 5].map((i) => [0, 1, 2].map((j) => ((i * 3 + j * 2) % 4 ? <circle key={`${i}${j}`} cx={6.5 + i * 3.4} cy={11 + j * 4} r="1.3" fill="#ffb000" /> : null)))}
        </>
      );
      case "divider": return <><path d="M3 15 H27" {...LINE} strokeWidth={2.5} /><path d="M8 8 H22 M8 22 H22" {...faint} /></>;
      case "row": return [3, 11.5, 20].map((x) => <rect key={x} x={x} y="9" width="7" height="12" rx="1" {...LINE} />);
      case "column": return [3, 11.7, 20.4].map((y) => <rect key={y} x="7" y={y} width="16" height="6.5" rx="1" {...LINE} />);
      case "chip": return <><rect x="3" y="5" width="24" height="20" rx="2" {...faint} /><rect x="8" y="11" width="14" height="8" rx="2" fill={YELLOW} /></>;
      case "panel": return <><rect x="3" y="5" width="24" height="20" rx="2" {...faint} /><path d="M4 18 H26 V24 H4 Z" fill={YELLOW} /></>;
      case "tab": return <><rect x="3" y="11" width="24" height="15" rx="2" {...faint} /><rect x="16" y="4" width="11" height="7" rx="1" {...LINE} fill="#2e9d6a" /></>;
      default: return <rect x="4" y="8" width="22" height="14" rx="2" {...LINE} fill={GREEN} />;
    }
  })();
  return svg(30, 30, body, props.size);
};

/** The whole sign, at the top of the parts list. */
export const SignIcon = () => svg(22, 18, <><rect x="2" y="2" width="18" height="11" rx="2" {...LINE} fill={GREEN} /><path d="M7 13 V17 M15 13 V17" {...LINE} /></>);

/** What a sign can be placed as. */
export const PlaceIcon = (props: { kind: "gantry" | "roadside" | "prop" }) => {
  const sign = (x: number, y: number, w: number, h: number) => <rect x={x} y={y} width={w} height={h} rx="1.5" {...LINE} fill={GREEN} />;
  return svg(44, 34, props.kind === "gantry"
    ? <><path d="M4 33 V7 H40 V33 M4 12 H40" {...LINE} />{sign(11, 3, 10, 13)}{sign(24, 3, 10, 13)}</>
    : props.kind === "roadside" ? <><path d="M15 20 V33 M29 20 V33" {...LINE} />{sign(8, 3, 28, 17)}</> : sign(7, 8, 30, 18), 0.58);
};

/** Placing beside a road, or anywhere. */
export const SnapIcon = () => svg(44, 28, (
  <>
    <path d="M4 26 L12 5 M26 26 L20 5" {...LINE} strokeWidth={2} /><path d="M15.500 24 L16 18 M16 13 V9" {...LINE} />
    <rect x="31" y="6" width="10" height="7" rx="1" {...LINE} fill={GREEN} /><path d="M36 13 V26" {...LINE} /><path d="M27 21 H33" {...LINE} stroke={YELLOW} />
  </>
));
export const FreePlaceIcon = () => svg(44, 28, (
  <>
    <ellipse cx="22.5" cy="21" rx="15" ry="5" {...LINE} stroke={YELLOW} />
    <rect x="17" y="3" width="11" height="7" rx="1" {...LINE} fill={GREEN} /><path d="M22.5 10 V20" {...LINE} />
  </>
));
export const SearchIcon = () => svg(16, 16, <><circle cx="7" cy="7" r="4.5" {...LINE} /><path d="M10.5 10.5 L14 14" {...LINE} /></>);

/** The members of a truss between two heights, as path data: the chords, and the diagonals. */
export const trussPaths = (x0: number, x1: number, y0: number, y1: number): [string, string] => {
  const n = Math.max(1, Math.round((x1 - x0) / ((y1 - y0) * 1.15))), s = (x1 - x0) / n;
  let web = `M${x0} ${y1}`;
  for (let i = 0; i < n; i++) web += ` L${x0 + s * (i + 0.5)} ${y0} L${x0 + s * (i + 1)} ${y1}`;
  return [`M${x0} ${y0} H${x1} M${x0} ${y1} H${x1}`, web];
};

/** A gantry's structure type. */
export const StructureIcon = (props: { type: string }) => {
  const stroke = { ...LINE, strokeWidth: 1.8 };
  if (props.type === "curved") return svg(56, 28, <path d="M4 26 V13 Q4 5 12 5 H44 Q52 5 52 13 V26" {...stroke} strokeWidth={2.5} />, 0.85);
  if (props.type === "straight") return svg(56, 28, <path d="M4 26 V8 H52 V26" {...stroke} strokeWidth={2.5} />, 0.85);
  const [chords, web] = trussPaths(4, 52, 8, 15);
  return svg(56, 28, (
    <>
      <path d="M4 26 V6 M52 26 V6" {...stroke} strokeWidth={2} />
      <path d={chords} {...stroke} /><path d={web} {...stroke} strokeWidth={1.3} />
      {props.type === "doubleTruss" && <path d="M4 5 H52" {...stroke} stroke="rgba(255, 255, 255, 0.5)" />}
    </>
  ), 0.85);
};

/** How far a gantry reaches over the road. */
export const SpanIcon = (props: { span: string; left?: boolean }) => svg(56, 28, (
  <>
    <path d="M10 26 H46" {...LINE} stroke="rgba(255, 255, 255, 0.45)" strokeWidth={3} />
    <path d={props.span === "span" ? "M5 26 V6 H51 V26" : props.span === "half" ? (props.left ? "M5 26 V6 H28 V26" : "M28 26 V6 H51 V26") : props.left ? "M5 26 V6 H34" : "M51 26 V6 H22"}
      {...LINE} strokeWidth={2.2} />
  </>
), 0.85);
