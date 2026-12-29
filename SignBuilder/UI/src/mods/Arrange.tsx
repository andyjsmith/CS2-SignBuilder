import { useValue } from "cs2/api";
import { useRem } from "cs2/utils";
import { Dialog } from "./Dialog";
import { ReactNode, useEffect, useMemo, useRef, useState } from "react";
import { arrange, arrangeInfo$, toolStatus$ } from "./bindings";
import { Choice, NumberBox, UndoButtons } from "./Controls";
import { Design, SPANS, STRUCTURES, titleOf } from "./designModel";
import { ArrowIcon, AutoIcon, BulbIcon, DuplicateIcon, EditIcon, HeightIcon, MoveIcon, SpanIcon, StructureIcon, SwapIcon, TrashIcon, WidthIcon, trussPaths } from "./Icons";
import { SignPreview } from "./SignPreview";
import { Theme, shieldLabels, themeOf } from "./themeModel";
import styles from "./SignEditor.module.scss";

type Sign = { index: number; x: number; w: number; h: number; ready: boolean; mode: string; lane: number; fromRight: boolean; offset: number; raise?: number;
  /** Relative to the gantry's sign size (1 = the same). */
  size?: number; design: Design };
type Info = {
  lanes: number[]; allLanes: [number, boolean][]; deck: number[]; roads: [number, number, boolean][]; structure: number[]; posts: number[]; signs: Sign[];
  type: string; span: string; side: string; reverse: boolean; free: boolean; scale: number; lift: number; lights: boolean; gap: number;
  view: string; otherSide: number; total: number;
  angle: number; elevation: number; width: number; replacing: boolean; busy: boolean; dirty: boolean;
  canUndo?: boolean; canRedo?: boolean; /** Signs that could not be drawn (on either side). */ failed?: number;
  /** The road's name ("" when not known), and the room under the lowest sign in meters. */
  road?: string; clear?: number;
};

/** Nudge step in meters: Shift for larger steps, Ctrl for finer ones (as the number boxes do). */
const NUDGE = 0.25;
const stepOf = (e: { shiftKey?: boolean; ctrlKey?: boolean }) => NUDGE * (e.shiftKey ? 10 : e.ctrlKey ? 0.1 : 1);
const round = (v: number, step: number) => Math.round(v / step) * step;
const nearest = (xs: number[], x: number) => (xs.length ? xs.reduce((b, l, k) => (Math.abs(l - x) < Math.abs(xs[b] - x) ? k : b), 0) : -1);

/** Follows the mouse until it is released: <onMove> at most every <every> ms, and once more at the end. */
const follow = (e: any, onMove: (dx: number, dy: number, done: boolean) => void, every = 0) => {
  const { clientX, clientY } = e;
  let last = 0;
  const move = (ev: MouseEvent) => {
    const now = Date.now();
    if (now - last < every) return;
    last = now;
    onMove(ev.clientX - clientX, ev.clientY - clientY, false);
  };
  const up = (ev: MouseEvent) => {
    document.removeEventListener("mousemove", move);
    document.removeEventListener("mouseup", up);
    onMove(ev.clientX - clientX, ev.clientY - clientY, true);
  };
  document.addEventListener("mousemove", move);
  document.addEventListener("mouseup", up);
};

const Tile = (p: { on: boolean; small?: boolean; label: string; title?: string; icon: ReactNode; onClick: () => void }) => (
  <div className={`${p.on ? styles.pickOn : styles.pick} ${p.small ? styles.pickSmall : ""}`} title={p.title} onClick={p.onClick}>
    {p.icon}
    <div className={styles.pickName}>{p.label}</div>
  </div>
);
const Step = (p: { onClick: (e: { shiftKey?: boolean; ctrlKey?: boolean }) => void; children: ReactNode; title?: string }) => (
  <div className={styles.step} title={p.title} onClick={p.onClick}>{p.children}</div>
);

/** The structure over the road, as drivers see it (pixels): posts at <posts>, its beam from <a> to <b> centered on <y>. */
const Structure = (props: { type: string; a: number; b: number; y: number; road: number; posts: number[]; meter: number; rem: number; width: number; height: number }) => {
  const { type, a, b, y, road, posts, rem } = props;
  const tube = (d: string, w: number) => [
    <path key="shade" d={d} fill="none" stroke="#7d8992" strokeWidth={w} />,
    <path key="light" d={d} fill="none" stroke="#dfe6ea" strokeWidth={w * 0.4} />,
  ];
  let parts: ReactNode;
  if (type === "curved" || type === "straight") {
    const near = (end: number) => posts.some((p) => Math.abs(p - end) < Math.min(1.5 * props.meter, (b - a) / 2));
    const left = near(a), right = near(b);
    const r = type === "curved" ? Math.min(46 * rem, (b - a) / 3, (road - y) * 0.6) : 0;
    const d = (left ? `M${a} ${road} V${y + r} Q${a} ${y} ${a + r} ${y}` : `M${a} ${y}`) + (right ? ` H${b - r} Q${b} ${y} ${b} ${y + r} V${road}` : ` H${b}`);
    // A post away from the beam's ends (a half span's median post can stand inside it).
    const others = posts.filter((p) => !(left && Math.abs(p - a) < 1.5 * props.meter) && !(right && Math.abs(p - b) < 1.5 * props.meter));
    parts = <>{others.map((p) => <g key={p}>{tube(`M${p} ${y} V${road}`, 13 * rem)}</g>)}{tube(d, 13 * rem)}</>;
  } else {
    const half = Math.max(7 * rem, 0.6 * props.meter);
    const [chords, web] = trussPaths(a, b, y - half, y + half);
    parts = (
      <>
        {type === "doubleTruss" && <path d={`M${a} ${y - half * 1.45} H${b}`} fill="none" stroke="rgba(223, 230, 234, 0.55)" strokeWidth={2.5 * rem} />}
        {posts.map((p) => <g key={p}>{tube(`M${p} ${y - half - 5 * rem} V${road}`, 12 * rem)}</g>)}
        <path d={web} fill="none" stroke="#aeb9c0" strokeWidth={2.2 * rem} />
        <path d={chords} fill="none" stroke="#e8eef1" strokeWidth={4 * rem} />
      </>
    );
  }
  return <svg className={styles.sceneLayer} width={props.width} height={props.height} viewBox={`0 0 ${props.width} ${props.height}`}>{parts}</svg>;
};

/**
 * The gantry arrangement panel, docked at the bottom of the screen: a to-scale view of the structure over the lanes it
 * crosses, as drivers see it. The structure is picked on the left; signs are dragged along the beam (they snap to lane
 * centers) and added at the + on its free stretches; its height and posts are dragged where they are drawn; the
 * selected sign's settings and Build are on the right.
 */
export const Arrange = (props: {
  themes: Theme[];
  onEditSign: (index: number, design: Design) => void;
  /** <x>: where on the beam it goes. */
  onAddSign: (x?: number) => void;
  /** Close (X) or Cancel; the argument says whether anything would be lost. */
  onClose: (unsaved: boolean) => void;
  onCancel: (unsaved: boolean) => void;
  overlay?: ReactNode;
}) => {
  const json = useValue(arrangeInfo$);
  const status = useValue(toolStatus$);
  const info: Info | null = useMemo(() => { try { return json ? JSON.parse(json) : null; } catch { return null; } }, [json]);
  const rem = useRem();
  const [selected, setSelected] = useState(0);
  const [drag, setDrag] = useState<{ index: number; x: number } | null>(null);
  // The drawing fills the scene, whose size is only known once the game has laid it out (some frames after it first
  // appears) and changes with the window. Nothing is drawn before that: a guess would sit off center.
  const area = useRef<HTMLDivElement>(null);
  const [size, setSize] = useState({ w: 0, h: 0 });
  const shown = !!info;
  useEffect(() => {
    const scene = area.current;
    if (!scene) return;
    const watch = new ResizeObserver(() => {
      const w = scene.clientWidth, h = scene.clientHeight;
      if (w && h) setSize((s) => (s.w === w && s.h === h ? s : { w, h }));
    });
    watch.observe(scene);
    return () => watch.disconnect();
  }, [shown]);
  // A sign just added (or duplicated) is the selected one.
  const total = info?.total ?? 0;
  const view = useRef({ min: -10, max: 10 });
  const known = useRef(total);
  useEffect(() => {
    if (total === known.current + 1 && known.current > 0) setSelected(total - 1);
    known.current = total;
  }, [total]);

  if (!info) {
    return (
      <Dialog dock="bottom" title="Gantry" className={styles.arrange} onClose={() => props.onClose(true)}>
        <div className={styles.compactBody}><div className={styles.status}>{status || "Preparing..."}</div></div>
      </Dialog>
    );
  }

  const signs = info.signs;
  const sel = Math.min(Math.max(0, signs.findIndex((s) => s.index === selected)), signs.length - 1);
  const current: Sign | undefined = signs[sel];
  const xOf = (s: Sign) => (drag && drag.index === s.index ? drag.x : s.x);
  const allLanes = info.allLanes ?? info.lanes.map((x) => [x, true] as [number, boolean]);
  const roads = info.roads.length ? info.roads : [[info.deck[0], info.deck[1], true] as [number, number, boolean]];

  // What has to be in view, in meters. It stays as it was during a drag: the drawing would shift under the cursor.
  const still = signs.map((s) => [s.x - s.w / 2, s.x + s.w / 2]);
  if (!drag) {
    view.current = {
      min: Math.min(info.structure[0], ...roads.map((r) => r[0]), ...still.map((s) => s[0])) - 0.8,
      max: Math.max(info.structure[1], ...roads.map((r) => r[1]), ...still.map((s) => s[1])) + 0.8,
    };
  }
  const { min, max } = view.current;
  const over = Math.max(1, ...signs.map((s) => s.h / 2 + (s.raise ?? 0)));
  const under = Math.max(1, ...signs.map((s) => s.h / 2 - (s.raise ?? 0)));
  // Room for the tags: height and posts at the right, position and warnings at the top.
  const side = 170 * rem, top = 38 * rem, roadHeight = 46 * rem, gap = 16 * rem;
  const meter = Math.max(1, Math.min((size.w - side - 16 * rem) / (max - min), (size.h - top - roadHeight - gap) / (over + under), 46 * rem));
  const left = (size.w - side - (max - min) * meter) / 2 + 8 * rem;
  const px = (x: number) => left + (x - min) * meter;
  const roadY = size.h - roadHeight;
  const beamY = top + over * meter + Math.max(0, (roadY - gap - top - (over + under) * meter) * 0.4);
  // The road comes toward the viewer: everything on it spreads a little from the middle of the view.
  const middle = px((min + max) / 2);
  const near = (x: number) => middle + (px(x) - middle) * 1.08;
  const strip = (x: number, w: number, from = 0, to = 1) => {
    const at = (t: number) => px(x) + (near(x) - px(x)) * t, y = (t: number) => roadY + roadHeight * t;
    return `M${at(from) - w} ${y(from)} L${at(from) + w} ${y(from)} L${at(to) + w * 1.3} ${y(to)} L${at(to) - w * 1.3} ${y(to)} Z`;
  };
  const ordered = allLanes.map((l) => ({ x: l[0], faces: l[1] })).sort((p, q) => p.x - q.x);
  const [a, b] = [px(info.structure[0]), px(info.structure[1])];

  const startDrag = (e: any, s: Sign) => {
    setSelected(s.index);
    let sent = 0;
    follow(e, (dx, _, done) => {
      const x = s.x + dx / meter;
      if (done) {
        if (Math.abs(dx) > 3) arrange({ op: "moveSign", index: s.index, x, snap: true });
        setTimeout(() => setDrag(null), 150);
        return;
      }
      setDrag({ index: s.index, x });
      const now = Date.now();
      if (now - sent > 120) {
        sent = now;
        arrange({ op: "moveSign", index: s.index, x, snap: false });
      }
    });
  };
  const set = (field: string, value: number) => arrange({ op: "set", field, value });
  const dragHeight = (e: any) => { const from = info.lift; follow(e, (_, dy) => set("lift", round(from - dy / (30 * rem), 0.05)), 80); };
  const dragPosts = (e: any) => { const from = info.gap ?? 2; follow(e, (dx) => set("gap", round(from + dx / (30 * rem), 0.05)), 80); };

  // Where a sign is, in words: over a lane, or how far from the center of the nearest one.
  const laneXs = allLanes.map((l) => l[0]);
  const laneName = (k: number) => {
    const n = info.lanes.findIndex((x) => Math.abs(x - laneXs[k]) < 0.01);
    return n >= 0 ? `lane ${n + 1}` : allLanes[k][1] ? "the nearest lane" : "an oncoming lane";
  };
  const laneAt = current ? nearest(laneXs, xOf(current)) : -1;
  const from = current && laneAt >= 0 ? xOf(current) - laneXs[laneAt] : 0;
  const centered = laneAt >= 0 && Math.abs(from) < 0.05;
  const snapping = !!drag && laneAt >= 0 && Math.abs(from) < 0.75;
  const where = laneAt < 0 ? "" : centered ? `Centered on ${laneName(laneAt)}` : `${Math.abs(from).toFixed(1)} m ${from < 0 ? "left" : "right"} of ${laneName(laneAt)}'s center`;
  const placed = signs.map((s) => ({ from: xOf(s) - s.w / 2, to: xOf(s) + s.w / 2 })).sort((p, q) => p.from - q.from);
  const overlap = placed.some((s, i) => i > 0 && s.from < placed[i - 1].to - 0.05);
  const hanging = placed.some((s) => s.from < info.structure[0] - 0.4 || s.to > info.structure[1] + 0.4);
  const failed = !!info.failed;
  const warning = failed ? status : overlap ? "Two signs overlap" : hanging ? "A sign hangs past the beam" : "";
  // The free stretches of the beam, wide enough for a + between the signs.
  const free: number[] = [];
  if (!drag) {
    const edges = [info.structure[0], ...placed.flatMap((s) => [s.from, s.to]), info.structure[1]];
    for (let i = 0; i < edges.length; i += 2) if ((edges[i + 1] - edges[i]) * meter > 34 * rem) free.push((edges[i] + edges[i + 1]) / 2);
  }

  // A half span on a two-way road always covers the faced lanes; only a one-way road needs a side.
  const oneWay = !allLanes.some((l) => !l[1]);
  const picksSide = info.span === "cantilever" || (info.span === "half" && oneWay);
  const unsaved = info.dirty !== false;
  const ready = info.total > 0 && !info.busy && !info.failed && !signs.some((s) => !s.ready);
  const back = info.view === "back";
  const count = (n: number) => (n === 0 ? "empty" : n === 1 ? "1 sign" : `${n} signs`);
  const reach = current ? Math.max(0, current.h / 2 - 0.15) : 0;
  const raise = current ? Math.max(-reach, Math.min(reach, current.raise ?? 0)) : 0;
  const theme = current ? themeOf(props.themes, current.design) : undefined;
  const labels = shieldLabels(theme);

  return (
    <Dialog dock="bottom" title={info.replacing ? "Edit gantry" : "Gantry"} className={styles.arrange} onClose={() => props.onClose(unsaved)}
      tools={<UndoButtons canUndo={!!info.canUndo && !props.overlay} canRedo={!!info.canRedo && !props.overlay} onUndo={() => arrange({ op: "undo" })} onRedo={() => arrange({ op: "redo" })} />}
      header={
        <div className={styles.arrangeBar}>
          {!!info.road && <div className={styles.roadName}>{info.road}</div>}
          <div className={styles.segments}>
            <div className={back ? styles.segment : styles.segmentOn} onClick={() => { arrange({ op: "view", value: "front" }); setSelected(-1); }}>{`Front, ${count(back ? info.otherSide : signs.length)}`}</div>
            <div className={back ? styles.segmentOn : styles.segment} title="Signs on the other face of the structure, for traffic the other way"
              onClick={() => { arrange({ op: "view", value: "back" }); setSelected(-1); }}>{`Back, ${count(back ? signs.length : info.otherSide)}`}</div>
          </div>
          <div className={styles.barButton} title="Spread the signs over the lanes again" onClick={() => arrange({ op: "auto" })}><AutoIcon /><span className={styles.barButtonText}>Auto arrange</span></div>
          {!info.free && <div className={styles.barButton} title="Face the signs the other way" onClick={() => arrange({ op: "swap" })}><SwapIcon /><span className={styles.barButtonText}>Swap directions</span></div>}
          <div className={styles.barButton} title="Click another spot on a road to move the gantry there" onClick={() => arrange({ op: "repick" })}><MoveIcon /><span className={styles.barButtonText}>Move gantry</span></div>
          <div className={info.lights ? styles.barButtonLit : styles.barButton} title="Light fixtures below each sign, lit at night" onClick={() => arrange({ op: "lights", value: !info.lights })}>
            <BulbIcon on={info.lights} /><span className={styles.barButtonText}>{info.lights ? "Lights on" : "Lights off"}</span>
          </div>
          <div className={styles.barSize} title="The size of every sign on this gantry">
            <div className={styles.barLabel}>All signs</div>
            <NumberBox compact value={Math.round(info.scale * 100)} step={5} min={50} max={170} unit="%" onChange={(v) => set("scale", v)} />
          </div>
        </div>
      }>
      <div className={styles.arrangeBody}>
        <div className={styles.arrangeLeft}>
          <div className={styles.label}>Structure</div>
          {[0, 2].map((r) => (
            <div key={r} className={styles.tileRow}>
              {STRUCTURES.slice(r, r + 2).map((s) => (
                <Tile key={s.id} label={s.label} on={info.type === s.id} icon={<StructureIcon type={s.id} />} onClick={() => arrange({ op: "type", value: s.id })} />
              ))}
            </div>
          ))}
          <div className={styles.label}>Reach</div>
          <div className={styles.tileRow}>
            {SPANS.map((s) => (
              <Tile key={s.id} small label={s.label} title={s.hint} on={info.span === s.id} icon={<SpanIcon span={s.id} left={picksSide && info.span === s.id && info.side === "left"} />}
                onClick={() => arrange({ op: "span", value: s.id })} />
            ))}
          </div>
          {picksSide ? (
            <Choice options={["left", "right"].map((v) => ({ value: v, label: `Post ${v}`,
              title: info.span === "half" ? `Outer post on the ${v} of this one-way road; the other post stands at its far edge` : undefined }))}
              value={info.side} onChange={(value) => arrange({ op: "side", value })} />
          ) : info.span !== "cantilever" && !info.free && (
            <div className={styles.sideHint}>Click a road in the city to add it to the span, or again to remove it.</div>
          )}
        </div>

        <div className={styles.arrangeCenter}>
          <div ref={area} className={styles.scene} data-sb-scene>
            {size.w > 0 && <>
            <svg className={styles.sceneLayer} width={size.w} height={size.h} viewBox={`0 0 ${size.w} ${size.h}`}>
              {roads.map((r, k) => (
                <path key={`r${k}`} fill={r[2] ? "#454a50" : "#5b625f"} d={`M${px(r[0])} ${roadY} L${px(r[1])} ${roadY} L${near(r[1])} ${size.h} L${near(r[0])} ${size.h} Z`} />
              ))}
              {roads.map((r, k) => [r[0] + 0.35, r[1] - 0.35].map((x, i) => <path key={`e${k}${i}`} d={strip(x, 1 * rem)} fill="rgba(255, 255, 255, 0.75)" />))}
              {ordered.slice(1).map((l, k) => {
                const before = ordered[k], x = (l.x + before.x) / 2;
                // Only between lanes side by side on one road.
                if (l.x - before.x > 5.5) return null;
                return before.faces === l.faces
                  ? [[0.05, 0.3], [0.6, 0.95]].map(([f, t], i) => <path key={`d${k}${i}`} d={strip(x, 1.2 * rem, f, t)} fill="#ffffff" />)
                  : <path key={`d${k}`} d={strip(x, 1.4 * rem)} fill="#e8b923" />;
              })}
              {snapping && <path d={`M${px(laneXs[laneAt]) - rem} ${beamY} h${2 * rem} V${roadY} h${-2 * rem} Z`} fill="#ffd400" />}
            </svg>
            {allLanes.map((l, k) => {
              const n = info.lanes.findIndex((x) => Math.abs(x - l[0]) < 0.01);
              const on = k === laneAt && (snapping || centered);
              return (
                <div key={k} className={on ? styles.laneOn : l[1] ? styles.lane : styles.laneOther} title={l[1] ? "A lane this side's signs face" : "Traffic the other way"}
                  style={{ left: (px(l[0]) + near(l[0])) / 2 - 40 * rem + "px", top: roadY + 16 * rem + "px" }}>
                  <ArrowIcon direction={l[1] ? "up" : "down"} size={11} color={on ? "#ffd400" : "#ffffff"} />
                  {n >= 0 && <span style={{ marginLeft: "3rem" }}>{meter * 4 > 70 * rem ? `Lane ${n + 1}` : `${n + 1}`}</span>}
                </div>
              );
            })}
            <Structure type={info.type} a={a} b={b} y={beamY} road={roadY + 3 * rem} posts={info.posts.map(px)} meter={meter} rem={rem} width={size.w} height={size.h} />
            {signs.map((s) => {
              const w = s.w * meter, h = s.h * meter, y = beamY - h / 2 - (s.raise ?? 0) * meter;
              return (
                <div key={s.index} className={s === current ? styles.signBoxOn : styles.signBox} data-sb-sign={s.index}
                  style={{ left: px(xOf(s)) - w / 2 + "px", top: y + "px", width: w + "px", height: h + "px" }} onMouseDown={(e) => startDrag(e, s)}>
                  <SignPreview design={s.design} interactive={false} maxWidth={w} maxHeight={h} padding={0} />
                  {info.lights && <div className={styles.signLight} />}
                </div>
              );
            })}
            {free.map((x) => (
              <div key={x.toFixed(2)} className={styles.addHere} title="Add a sign here" style={{ left: px(x) - 13 * rem + "px", top: beamY - 13 * rem + "px" }}
                onClick={() => props.onAddSign(x)}><div className={styles.addHereText}>+</div></div>
            ))}
            {where && current && <div className={styles.whereTag}>{where}</div>}
            {warning && (
              <div className={styles.warnTag}>
                {warning}
                {failed && <div className={styles.warnButton} onClick={() => arrange({ op: "retry" })}>Try again</div>}
              </div>
            )}
            <div className={styles.measureTag} style={{ top: Math.max(40 * rem, Math.min(roadY - 76 * rem, beamY - 24 * rem)) + "px" }}>
              <div className={styles.measureName}>{info.clear != null ? `Height (${info.clear.toFixed(1)} m clear)` : "Height"}</div>
              <div className={styles.inlineRow}>
                <div className={styles.measureGrip} title="Drag up or down to raise or lower the gantry" onMouseDown={dragHeight}><HeightIcon size={0.9} /></div>
                <NumberBox compact value={info.lift} step={0.25} min={-5.3} max={12} unit=" m" onChange={(v) => set("lift", v)} />
              </div>
            </div>
            {!info.free && (
              <div className={styles.measureTag} style={{ top: roadY - 14 * rem + "px" }}>
                <div className={styles.measureName}>Posts from the road</div>
                <div className={styles.inlineRow}>
                  <div className={styles.measureGrip} title="Drag sideways to move the posts" onMouseDown={dragPosts}><WidthIcon size={0.9} /></div>
                  <NumberBox compact value={info.gap ?? 2} step={0.25} min={-2} max={30} unit=" m" onChange={(v) => set("gap", v)} />
                </div>
              </div>
            )}
            </>}
          </div>
          {info.free && (
            <div className={styles.freeBar}>
              <div className={styles.barLabel}>Rotate</div>
              <NumberBox compact value={Math.round(info.angle)} step={15} min={-360} max={720} unit="°" onChange={(v) => set("angle", v)} />
              <div className={styles.barLabel} style={{ marginLeft: "24rem" }}>Base</div>
              <NumberBox compact value={info.elevation} step={0.25} min={-5} max={40} unit=" m" onChange={(v) => set("elevation", v)} />
              <div className={styles.barLabel} style={{ marginLeft: "24rem" }}>Road width</div>
              <NumberBox compact value={info.width} step={1} min={4} max={60} unit=" m" onChange={(v) => set("width", v)} />
            </div>
          )}
        </div>

        <div className={styles.arrangeRight}>
          {current ? (
            <>
              <div className={styles.inlineRow}>
                <div className={styles.signName}>{titleOf(current.design, current.index, labels)}</div>
                <div className={styles.iconButton} title="Duplicate this sign" onClick={() => arrange({ op: "duplicateSign", index: current.index })}><DuplicateIcon size={14} /></div>
                <div className={styles.iconButton} title="Remove this sign" onClick={() => { arrange({ op: "removeSign", index: current.index }); setSelected(0); }}><TrashIcon size={14} /></div>
              </div>
              <div className={styles.signFacts}>{`${current.w.toFixed(1)} × ${current.h.toFixed(1)} m`}</div>
              <div className={styles.settingLine} title="This sign's size, compared with the others on the gantry">
                <div className={styles.settingName}>Size</div>
                <NumberBox compact value={Math.round((current.size ?? 1) * 100)} step={5} min={40} max={200} unit="%" onChange={(v) => arrange({ op: "signSize", index: current.index, value: v })} />
              </div>
              <div className={styles.settingLine}>
                <div className={styles.settingName}>Up or down</div>
                <NumberBox compact value={Math.round(raise * 100) / 100} step={0.1} min={-Math.round(reach * 100) / 100} max={Math.round(reach * 100) / 100} unit=" m"
                  onChange={(v) => arrange({ op: "raiseSign", index: current.index, value: v - (current.raise ?? 0) })} />
              </div>
              <div className={styles.settingLine}>
                <div className={styles.settingName}>Left or right</div>
                <Step title="Left (Shift: more, Ctrl: less)" onClick={(e) => arrange({ op: "nudge", index: current.index, value: -stepOf(e) })}><ArrowIcon direction="left" size={12} /></Step>
                <div style={{ width: "6rem" }} />
                <Step title="Right (Shift: more, Ctrl: less)" onClick={(e) => arrange({ op: "nudge", index: current.index, value: stepOf(e) })}><ArrowIcon direction="right" size={12} /></Step>
              </div>
              <div className={styles.libraryActions}>
                <div className={styles.wideButton} onClick={() => props.onEditSign(current.index, current.design)}><EditIcon size={0.9} /><span className={styles.barButtonText}>Edit sign</span></div>
                <div className={styles.wideButton} onClick={() => props.onAddSign()}>Add sign</div>
              </div>
            </>
          ) : (
            <>
              <div className={styles.signName}>{back ? "Nothing on the back yet" : "No signs yet"}</div>
              <div className={styles.signFacts}>Click the + on the beam to add one.</div>
              <div className={styles.libraryActions}><div className={styles.wideButton} onClick={() => props.onAddSign()}>Add sign</div></div>
            </>
          )}
          <div style={{ flexGrow: 1 }} />
          <div className={styles.inlineRow}>
            <div className={ready ? styles.buildButton : styles.buildButtonOff} onClick={() => ready && arrange({ op: "build" })}>{info.replacing ? "Save" : "Build gantry"}</div>
            <div className={styles.cancelButton} onClick={() => props.onCancel(unsaved)}>Cancel</div>
          </div>
        </div>
        {props.overlay}
      </div>
    </Dialog>
  );
};
