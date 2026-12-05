export const ZONE = "Europe/Berlin";

export const TEMPO_PRICES = {
  bleuHc: 0.1356,
  bleuHp: 0.1654,
  blancHc: 0.1536,
  blancHp: 0.1921,
  rougeHc: 0.1615,
  rougeHp: 0.7295,
  aboMensuel: 15.8,
} as const;

/** Creuses = pâle ; Pleines = saturé/foncé — contraste fort (surtout Blanc). */
export const REGS = [
  { tier: 1, color: "Bleu", period: "Creuses", key: "bleuHc", fill: "#9ec9f5", hatch: true },
  { tier: 2, color: "Bleu", period: "Pleines", key: "bleuHp", fill: "#1f5fad", hatch: false },
  { tier: 3, color: "Blanc", period: "Creuses", key: "blancHc", fill: "#f4efe6", hatch: true },
  { tier: 4, color: "Blanc", period: "Pleines", key: "blancHp", fill: "#8a7350", hatch: false },
  { tier: 5, color: "Rouge", period: "Creuses", key: "rougeHc", fill: "#f0b0b0", hatch: true },
  { tier: 6, color: "Rouge", period: "Pleines", key: "rougeHp", fill: "#9a1f2e", hatch: false },
] as const;

export type TempoReg = (typeof REGS)[number];
export type Mix = Record<number, number>;

export const fmt = new Intl.NumberFormat("fr-FR", { maximumFractionDigits: 2 });
export const euro = new Intl.NumberFormat("fr-FR", { style: "currency", currency: "EUR" });

export function partsInZone(ms: number) {
  const f = new Intl.DateTimeFormat("en-GB", {
    timeZone: ZONE,
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    hour12: false,
  });
  const m = Object.fromEntries(
    f.formatToParts(new Date(ms)).filter((p) => p.type !== "literal").map((p) => [p.type, p.value])
  );
  return { y: +m.year, mo: +m.month, d: +m.day, h: +m.hour };
}

export function zonedTimeToUtc(y: number, mo: number, d: number, h = 0) {
  let t = Date.UTC(y, mo - 1, d, h);
  for (let i = 0; i < 4; i++) {
    const p = partsInZone(t);
    t += Date.UTC(y, mo - 1, d, h) - Date.UTC(p.y, p.mo - 1, p.d, p.h);
  }
  return t;
}

export function berlinNowParts() {
  return partsInZone(Date.now());
}

export function daysInMonth(y: number, mo: number) {
  return new Date(Date.UTC(y, mo, 0)).getUTCDate();
}

export function colorFromCode(code?: string | null) {
  if (!code || typeof code !== "string") return null;
  const t = code.trim().toUpperCase();
  if (!t || t === "----" || t === "-" || t === "NULL") return null;
  if (t.includes("ROUG") || t.includes("RED") || t.endsWith("JR")) return "Rouge";
  if (t.includes("BLAN") || t.includes("WHIT") || t.endsWith("JW")) return "Blanc";
  if (t.includes("BLEU") || t.includes("BLUE") || t.endsWith("JB")) return "Bleu";
  return null;
}

export function priceOf(reg: TempoReg) {
  const v = Number(TEMPO_PRICES[reg.key as keyof typeof TEMPO_PRICES]);
  return Number.isFinite(v) ? v : 0;
}

export function emptyMix(): Mix {
  const m: Mix = {};
  for (const r of REGS) m[r.tier] = 0;
  return m;
}

export function addMix(a: Mix, b: Mix): Mix {
  const o = emptyMix();
  for (const r of REGS) o[r.tier] = (a[r.tier] || 0) + (b[r.tier] || 0);
  return o;
}

export function mixKwh(mix: Mix) {
  return REGS.reduce((s, r) => s + (mix[r.tier] || 0), 0);
}

export function mixEuro(mix: Mix) {
  return REGS.reduce((s, r) => s + (mix[r.tier] || 0) * priceOf(r), 0);
}

export type LinkyRow = {
  hour: string;
  property: string;
  first: number;
  last: number;
};

export function tierDeltaInHour(points: LinkyRow[], y: number, mo: number, d: number, h: number, tier: number) {
  const key = "current_tier" + tier + "_summ_delivered";
  const rows = points.filter((p) => {
    if (p.property !== key) return false;
    const t = Date.parse(p.hour);
    if (!Number.isFinite(t)) return false;
    const parts = partsInZone(t);
    return parts.y === y && parts.mo === mo && parts.d === d && parts.h === h;
  });
  if (!rows.length) return 0;
  const delta = rows[0].last - rows[0].first;
  return Number.isFinite(delta) && delta >= 0 && delta < 50 ? delta : 0;
}

export function hourMix(points: LinkyRow[], y: number, mo: number, d: number, h: number): Mix {
  const mix = emptyMix();
  for (const r of REGS) mix[r.tier] = tierDeltaInHour(points, y, mo, d, h, r.tier);
  return mix;
}

export function dayMix(points: LinkyRow[], y: number, mo: number, d: number): Mix {
  let mix = emptyMix();
  for (let h = 0; h < 24; h++) mix = addMix(mix, hourMix(points, y, mo, d, h));
  return mix;
}

export function monthMix(points: LinkyRow[], y: number, mo: number): Mix {
  let mix = emptyMix();
  const n = daysInMonth(y, mo);
  for (let d = 1; d <= n; d++) mix = addMix(mix, dayMix(points, y, mo, d));
  return mix;
}
