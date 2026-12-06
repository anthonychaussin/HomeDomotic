/** Construction chronologique (ancien → récent) des images minute pour le mode Évolution. */

export type EvolutionEvent = {
  deviceId: string;
  property: string;
  numericValue?: number | null;
  recordedAt: string;
};

export type SeriesPoint = { t: number; v: number };

const LERP_PROPS = new Set(["temperature", "humidity", "position"]);
const STEP_PROPS = new Set(["contact", "occupancy", "presence", "state"]);

/** Trie croissant par date (défensif si l’API renvoie un autre ordre). */
export function sortEventsAscending(events: EvolutionEvent[]): EvolutionEvent[] {
  return [...events].sort((a, b) => Date.parse(a.recordedAt) - Date.parse(b.recordedAt));
}

/** Bornes minute : [from, to), max 1440 pas, ordre croissant. */
export function buildMinuteTimestamps(fromMs: number, toMs: number): number[] {
  if (!Number.isFinite(fromMs) || !Number.isFinite(toMs) || toMs <= fromMs) return [];
  const start = Math.floor(fromMs / 60_000) * 60_000;
  const end = Math.floor(toMs / 60_000) * 60_000;
  const out: number[] = [];
  for (let t = start; t <= end && out.length < 1440; t += 60_000) out.push(t);
  return out;
}

export function seriesMap(events: EvolutionEvent[]): Map<string, SeriesPoint[]> {
  const map = new Map<string, SeriesPoint[]>();
  for (const ev of sortEventsAscending(events)) {
    if (ev.numericValue == null || !Number.isFinite(Number(ev.numericValue))) continue;
    const key = `${ev.deviceId}\0${ev.property}`;
    const list = map.get(key) || [];
    list.push({ t: Date.parse(ev.recordedAt), v: Number(ev.numericValue) });
    map.set(key, list);
  }
  return map;
}

function valueAt(points: SeriesPoint[], at: number, mode: "lerp" | "step"): number | undefined {
  if (!points.length) return undefined;
  if (at < points[0].t) return mode === "step" ? undefined : points[0].v;
  if (at >= points[points.length - 1].t) return points[points.length - 1].v;
  // dichotomie
  let lo = 0;
  let hi = points.length - 1;
  while (lo + 1 < hi) {
    const mid = (lo + hi) >> 1;
    if (points[mid].t <= at) lo = mid;
    else hi = mid;
  }
  const a = points[lo];
  const b = points[hi];
  if (mode === "step" || b.t === a.t) return a.v;
  const w = (at - a.t) / (b.t - a.t);
  return a.v + (b.v - a.v) * w;
}

/** Sac de propriétés à l’instant `at` (ms). */
export function bagsAtTime(
  series: Map<string, SeriesPoint[]>,
  at: number
): Map<string, Record<string, number | boolean | string>> {
  const bags = new Map<string, Record<string, number | boolean | string>>();
  for (const [key, points] of series) {
    const sep = key.indexOf("\0");
    const deviceId = key.slice(0, sep);
    const property = key.slice(sep + 1);
    const mode = LERP_PROPS.has(property) ? "lerp" : "step";
    if (!LERP_PROPS.has(property) && !STEP_PROPS.has(property)) continue;
    const v = valueAt(points, at, mode);
    if (v == null || !Number.isFinite(v)) continue;
    const bag = bags.get(deviceId) || {};
    if (property === "contact" || property === "occupancy" || property === "presence") {
      bag[property] = v >= 0.5;
    } else if (property === "state") {
      bag.state = v >= 0.5 ? "ON" : "OFF";
    } else {
      bag[property] = v;
    }
    bags.set(deviceId, bag);
  }
  return bags;
}

/** Min/max d’une propriété sur la période (échelle figée). */
export function fixedScale(
  events: EvolutionEvent[],
  property: "temperature" | "humidity",
  deviceIds?: Set<string>
): { low: number; high: number } | null {
  const vals: number[] = [];
  for (const ev of events) {
    if (ev.property !== property) continue;
    if (deviceIds && !deviceIds.has(ev.deviceId)) continue;
    if (ev.numericValue == null || !Number.isFinite(Number(ev.numericValue))) continue;
    const v = Number(ev.numericValue);
    if (property === "humidity" && (v < 0 || v > 100)) continue;
    vals.push(v);
  }
  if (!vals.length) return null;
  const low = Math.floor(Math.min(...vals));
  const high = Math.max(low + 1, Math.ceil(Math.max(...vals)));
  return { low, high };
}

/** Invariant : les timestamps de lecture avancent. */
export function assertChronological(timestamps: number[]): boolean {
  for (let i = 1; i < timestamps.length; i++) {
    if (!(timestamps[i] > timestamps[i - 1])) return false;
  }
  return true;
}
