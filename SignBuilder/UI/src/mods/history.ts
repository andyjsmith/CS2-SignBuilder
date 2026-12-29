import { useCallback, useState } from "react";

const LIMIT = 100;
/** Changes to the same setting within this time (typing a word, dragging in the color wheel) are undone together. */
const TOGETHER_MS = 1000;

type State<T> = { past: T[]; now: T; future: T[]; key: string | null; at: number };

export type History<T> = {
  value: T;
  /** Changes the value; it can be undone. */
  set: (next: T | ((now: T) => T)) => void;
  /** Starts over from <value>, with nothing to undo. */
  reset: (value: T) => void;
  undo: () => void;
  redo: () => void;
  canUndo: boolean;
  canRedo: boolean;
};

/** The one setting that differs between two values, as a dotted path; null when more than one does (or parts came, went or moved). */
export function changedPath(a: any, b: any): string | null {
  const isObject = (v: any) => v !== null && typeof v === "object";
  if (!isObject(a) || !isObject(b)) return "";
  if (Array.isArray(a) !== Array.isArray(b) || (Array.isArray(a) && a.length !== b.length)) return null;
  const same = (x: any, y: any) => x === y || JSON.stringify(x) === JSON.stringify(y);
  const keys = Array.from(new Set([...Object.keys(a), ...Object.keys(b)])).filter((k) => !same(a[k], b[k]));
  if (keys.length !== 1) return null;
  const inner = changedPath(a[keys[0]], b[keys[0]]);
  return inner === null ? null : inner === "" ? keys[0] : `${keys[0]}.${inner}`;
}

/** What changing <s> to <next> at <time> leaves to undo and redo. */
export function step<T>(s: State<T>, next: T, time: number): State<T> {
  if (next === s.now || JSON.stringify(next) === JSON.stringify(s.now)) return next === s.now ? s : { ...s, now: next };
  const key = changedPath(s.now, next);
  const together = key !== null && key === s.key && time - s.at < TOGETHER_MS && s.past.length > 0;
  return { past: together ? s.past : [...s.past, s.now].slice(-LIMIT), now: next, future: [], key, at: time };
}

/** A value that remembers its changes. */
export function useHistory<T>(initial: T | (() => T)): History<T> {
  const [s, setS] = useState<State<T>>(() => ({ past: [], now: typeof initial === "function" ? (initial as () => T)() : initial, future: [], key: null, at: 0 }));
  const set = useCallback((next: T | ((now: T) => T)) => {
    const time = Date.now();
    setS((p) => step(p, typeof next === "function" ? (next as (now: T) => T)(p.now) : next, time));
  }, []);
  const reset = useCallback((value: T) => setS({ past: [], now: value, future: [], key: null, at: 0 }), []);
  const undo = useCallback(() => setS((p) => (p.past.length === 0 ? p
    : { past: p.past.slice(0, -1), now: p.past[p.past.length - 1], future: [p.now, ...p.future], key: null, at: 0 })), []);
  const redo = useCallback(() => setS((p) => (p.future.length === 0 ? p
    : { past: [...p.past, p.now], now: p.future[0], future: p.future.slice(1), key: null, at: 0 })), []);
  return { value: s.now, set, reset, undo, redo, canUndo: s.past.length > 0, canRedo: s.future.length > 0 };
}
