import { distanceFrom } from "./thermalDistance";

export type HeatProbe = { x: number; y: number; t: number };
export type HeatContact = { x: number; y: number; terrace: boolean; open: boolean };

const W = 400;
const H = 321;
const X0 = 72;
const X1 = 312;
const Y0 = 20;
const Y1 = 280;
const CLIP = "M18 5H78V40H66V70H18Z";

const palette = ["#3448bd", "#318ed2", "#51c5b2", "#f3d16b", "#de6949", "#ae2546"];

function color(t: number, low: number, high: number) {
  const pos = Math.max(0, Math.min(5, (5 * (t - low)) / (high - low)));
  const i = Math.floor(pos);
  const a = palette[i],
    b = palette[Math.min(5, i + 1)];
  const channels = [1, 3, 5].map((k) => {
    const start = parseInt(a.slice(k, k + 2), 16);
    return Math.round(start + (parseInt(b.slice(k, k + 2), 16) - start) * (pos - i));
  });
  return "rgb(" + channels.join(",") + ")";
}

/** Grille de poids 1/d² pour une sonde (réutilisable tant que les portes intérieures ne changent pas). */
export type WeightField = Float32Array;

export function buildWeightField(source: { x: number; y: number }, openDoors: ReadonlySet<string>): WeightField {
  const dist = distanceFrom(source, openDoors);
  const field = new Float32Array(W * H);
  for (let y = Y0; y < Y1; y++) {
    for (let x = X0; x < X1; x++) {
      const px = (x + 0.5) / 4;
      const py = (y + 0.5) / 4;
      const d = dist({ x: px, y: py });
      if (!Number.isFinite(d)) {
        field[y * W + x] = 0;
        continue;
      }
      field[y * W + x] = 1 / Math.max(0.000001, d * d);
    }
  }
  return field;
}

/** Champ pour une sonde extérieure injectée via ouvertures terrasse. */
export function buildOutsideWeightField(
  outside: { x: number; y: number },
  openTerraceContacts: { x: number; y: number }[],
  openDoors: ReadonlySet<string>
): WeightField | null {
  if (!openTerraceContacts.length) return null;
  const paths = openTerraceContacts.map((c) => ({
    inside: distanceFrom(c, openDoors),
    outside: Math.hypot(outside.x - c.x, outside.y - c.y),
  }));
  const field = new Float32Array(W * H);
  for (let y = Y0; y < Y1; y++) {
    for (let x = X0; x < X1; x++) {
      const px = (x + 0.5) / 4;
      const py = (y + 0.5) / 4;
      let best = Infinity;
      for (const path of paths) {
        const d = path.outside + path.inside({ x: px, y: py });
        if (d < best) best = d;
      }
      field[y * W + x] = Number.isFinite(best) ? 1 / Math.max(0.000001, best * best) : 0;
    }
  }
  return field;
}

export function renderHeatFromFields(
  fields: WeightField[],
  temps: number[],
  low: number,
  high: number
): { image: string; grid: Float64Array; width: number } | null {
  if (!fields.length || fields.length !== temps.length) return null;
  const canvas = document.createElement("canvas");
  canvas.width = W;
  canvas.height = H;
  const ctx = canvas.getContext("2d");
  if (!ctx) return null;
  const grid = new Float64Array(W * H).fill(NaN);
  ctx.scale(4, 4);
  ctx.clip(new Path2D(CLIP));
  for (let y = Y0; y < Y1; y++) {
    for (let x = X0; x < X1; x++) {
      const idx = y * W + x;
      let sum = 0;
      let weights = 0;
      for (let i = 0; i < fields.length; i++) {
        const w = fields[i][idx];
        if (!w) continue;
        sum += w * temps[i];
        weights += w;
      }
      if (!weights) continue;
      const value = sum / weights;
      grid[idx] = value;
      ctx.fillStyle = color(value, low, high);
      ctx.fillRect(x / 4, y / 4, 0.25, 0.25);
    }
  }
  return { image: canvas.toDataURL(), grid, width: W };
}

/** Empreinte légère pour éviter de redessiner si rien n’a changé. */
export function heatFingerprint(
  temps: number[],
  outsideT: number | null | undefined,
  openContactIds: string[],
  low: number,
  high: number,
  metric: string
): string {
  const t = temps.map((v) => (Number.isFinite(v) ? v.toFixed(1) : "x")).join(",");
  const o = outsideT == null || !Number.isFinite(outsideT) ? "x" : outsideT.toFixed(1);
  return `${metric}|${low}|${high}|${t}|${o}|${openContactIds.join(".")}`;
}

/** Cadences : minutes de timeline par seconde réelle. */
export const EVOLUTION_MINUTES_PER_SEC: Record<string, number> = {
  "1": 1,
  "4": 4,
  "16": 16,
};
