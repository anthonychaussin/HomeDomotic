"use strict";
const el = id => document.getElementById(id);
const fmt = new Intl.NumberFormat("fr-FR", { maximumFractionDigits: 2 });
const euro = new Intl.NumberFormat("fr-FR", { style: "currency", currency: "EUR" });
const ZONE = "Europe/Berlin";
const PRICES = window.TEMPO_PRICES || {};
const REGS = [
  { tier: 1, color: "Bleu", period: "Creuses", key: "bleuHc", fill: "#6aa3e0" },
  { tier: 2, color: "Bleu", period: "Pleines", key: "bleuHp", fill: "#3d6fad" },
  { tier: 3, color: "Blanc", period: "Creuses", key: "blancHc", fill: "#e8e0d0" },
  { tier: 4, color: "Blanc", period: "Pleines", key: "blancHp", fill: "#c4b8a0" },
  { tier: 5, color: "Rouge", period: "Creuses", key: "rougeHc", fill: "#e09090" },
  { tier: 6, color: "Rouge", period: "Pleines", key: "rougeHp", fill: "#b84a4a" }
];
let serial = 0, scale = "hour", unit = "kwh", cursor = null, points = [], live = {};

async function read(path) {
  const res = await fetch("/api/" + path, { headers: { "X-Local-Key": sessionStorage.getItem("localKey") || "" }, cache: "no-store" });
  if (!res.ok) throw Error(res.status === 401 || res.status === 403 ? "Connectez-vous depuis Maison." : "Lecture impossible.");
  return res.json();
}

function partsInZone(ms) {
  const f = new Intl.DateTimeFormat("en-GB", { timeZone: ZONE, year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", hour12: false });
  const m = Object.fromEntries(f.formatToParts(new Date(ms)).filter(p => p.type !== "literal").map(p => [p.type, p.value]));
  return { y: +m.year, mo: +m.month, d: +m.day, h: +m.hour };
}
function zonedTimeToUtc(y, mo, d, h = 0) {
  let t = Date.UTC(y, mo - 1, d, h);
  for (let i = 0; i < 4; i++) {
    const p = partsInZone(t);
    t += Date.UTC(y, mo - 1, d, h) - Date.UTC(p.y, p.mo - 1, p.d, p.h);
  }
  return t;
}
function berlinNowParts() { return partsInZone(Date.now()); }
function daysInMonth(y, mo) { return new Date(Date.UTC(y, mo, 0)).getUTCDate(); }
function colorFromCode(code) {
  if (!code || typeof code !== "string") return null;
  const t = code.trim().toUpperCase();
  if (!t || t === "----" || t === "-" || t === "NULL") return null;
  if (t.includes("ROUG") || t.includes("RED") || t.endsWith("JR")) return "Rouge";
  if (t.includes("BLAN") || t.includes("WHIT") || t.endsWith("JW")) return "Blanc";
  if (t.includes("BLEU") || t.includes("BLUE") || t.endsWith("JB")) return "Bleu";
  return null;
}
function priceOf(reg) { const v = Number(PRICES[reg.key]); return Number.isFinite(v) ? v : 0; }

function tierDeltaInHour(hourMs, tier) {
  const key = "current_tier" + tier + "_summ_delivered";
  const rows = points.filter(p => p.property === key && Date.parse(p.hour) === hourMs);
  if (!rows.length) return 0;
  const r = rows[0];
  const d = r.last - r.first;
  return Number.isFinite(d) && d >= 0 && d < 50 ? d : 0;
}
function emptyMix() {
  const m = {};
  for (const r of REGS) m[r.tier] = 0;
  return m;
}
function addMix(a, b) {
  const o = emptyMix();
  for (const r of REGS) o[r.tier] = (a[r.tier] || 0) + (b[r.tier] || 0);
  return o;
}
function mixKwh(mix) { return REGS.reduce((s, r) => s + (mix[r.tier] || 0), 0); }
function mixEuro(mix) { return REGS.reduce((s, r) => s + (mix[r.tier] || 0) * priceOf(r), 0); }
function mixValue(mix) { return unit === "euro" ? mixEuro(mix) : mixKwh(mix); }

function hourMix(y, mo, d, h) {
  const hourMs = zonedTimeToUtc(y, mo, d, h);
  const mix = emptyMix();
  for (const r of REGS) mix[r.tier] = tierDeltaInHour(hourMs, r.tier);
  return mix;
}
function dayMix(y, mo, d) {
  let mix = emptyMix();
  for (let h = 0; h < 24; h++) mix = addMix(mix, hourMix(y, mo, d, h));
  return mix;
}
function monthMix(y, mo) {
  let mix = emptyMix();
  const n = daysInMonth(y, mo);
  for (let d = 1; d <= n; d++) mix = addMix(mix, dayMix(y, mo, d));
  return mix;
}

function setBadge(node, label, color) {
  node.querySelector("small").textContent = label;
  node.querySelector("strong").textContent = color || "—";
  node.className = "tempo-badge tone-" + (color ? color.toLowerCase() : "na");
}

function ensureCursor() {
  const n = berlinNowParts();
  if (!cursor) cursor = { y: n.y, mo: n.mo, d: n.d };
}
function clampCursor() {
  const n = berlinNowParts();
  const dim = daysInMonth(cursor.y, cursor.mo);
  if (cursor.d > dim) cursor.d = dim;
  if (cursor.y > n.y || (cursor.y === n.y && cursor.mo > n.mo) || (cursor.y === n.y && cursor.mo === n.mo && cursor.d > n.d))
    cursor = { y: n.y, mo: n.mo, d: n.d };
}

function shift(dir) {
  ensureCursor();
  if (scale === "hour") {
    const t = zonedTimeToUtc(cursor.y, cursor.mo, cursor.d, 12) + dir * 86400000;
    const p = partsInZone(t);
    cursor = { y: p.y, mo: p.mo, d: p.d };
  } else if (scale === "day") {
    let mo = cursor.mo + dir, y = cursor.y;
    while (mo < 1) { mo += 12; y--; }
    while (mo > 12) { mo -= 12; y++; }
    cursor = { y, mo, d: Math.min(cursor.d, daysInMonth(y, mo)) };
  } else {
    cursor = { y: cursor.y + dir, mo: cursor.mo, d: cursor.d };
  }
  clampCursor();
  render();
}

function periodLabel() {
  ensureCursor();
  if (scale === "hour") {
    return new Date(zonedTimeToUtc(cursor.y, cursor.mo, cursor.d, 12)).toLocaleDateString("fr-FR", { timeZone: ZONE, weekday: "long", day: "numeric", month: "long" });
  }
  if (scale === "day") {
    return new Date(zonedTimeToUtc(cursor.y, cursor.mo, 1, 12)).toLocaleDateString("fr-FR", { timeZone: ZONE, month: "long", year: "numeric" });
  }
  return String(cursor.y);
}

function buildBars() {
  ensureCursor();
  const bars = [];
  if (scale === "hour") {
    for (let h = 0; h < 24; h++) {
      bars.push({ label: String(h).padStart(2, "0"), mix: hourMix(cursor.y, cursor.mo, cursor.d, h) });
    }
  } else if (scale === "day") {
    const n = daysInMonth(cursor.y, cursor.mo);
    for (let d = 1; d <= n; d++) {
      bars.push({ label: String(d), mix: dayMix(cursor.y, cursor.mo, d) });
    }
  } else {
    for (let mo = 1; mo <= 12; mo++) {
      bars.push({
        label: new Date(Date.UTC(cursor.y, mo - 1, 1)).toLocaleDateString("fr-FR", { month: "short" }),
        mix: monthMix(cursor.y, mo)
      });
    }
  }
  return bars;
}

function drawChart(bars) {
  const canvas = el("chart");
  const dpr = Math.min(window.devicePixelRatio || 1, 2);
  const cssW = canvas.clientWidth || 320;
  const cssH = canvas.clientHeight || 260;
  canvas.width = Math.round(cssW * dpr);
  canvas.height = Math.round(cssH * dpr);
  const ctx = canvas.getContext("2d");
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  ctx.clearRect(0, 0, cssW, cssH);
  const padL = 36, padR = 8, padT = 12, padB = 28;
  const plotW = cssW - padL - padR, plotH = cssH - padT - padB;
  const max = Math.max(...bars.map(b => mixValue(b.mix)), 0.001);
  ctx.strokeStyle = "#5d3848";
  ctx.lineWidth = 1;
  ctx.beginPath();
  ctx.moveTo(padL, padT);
  ctx.lineTo(padL, padT + plotH);
  ctx.lineTo(padL + plotW, padT + plotH);
  ctx.stroke();
  ctx.fillStyle = "#c9adb7";
  ctx.font = "11px system-ui,sans-serif";
  ctx.textAlign = "right";
  for (let i = 0; i <= 3; i++) {
    const v = max * (1 - i / 3);
    const y = padT + (plotH * i) / 3;
    ctx.fillText(unit === "euro" ? euro.format(v).replace(/\s/g, "\u00a0") : fmt.format(v), padL - 4, y + 3);
  }
  const gap = bars.length > 20 ? 2 : 4;
  const barW = Math.max(2, (plotW - gap * (bars.length + 1)) / bars.length);
  bars.forEach((bar, i) => {
    const x = padL + gap + i * (barW + gap);
    let y = padT + plotH;
    for (const r of REGS) {
      const val = unit === "euro" ? (bar.mix[r.tier] || 0) * priceOf(r) : (bar.mix[r.tier] || 0);
      if (val <= 0) continue;
      const h = (val / max) * plotH;
      y -= h;
      ctx.fillStyle = r.fill;
      ctx.fillRect(x, y, barW, Math.max(h, 0.5));
    }
    if (bars.length <= 31 || i % Math.ceil(bars.length / 12) === 0) {
      ctx.fillStyle = "#c9adb7";
      ctx.textAlign = "center";
      ctx.font = "10px system-ui,sans-serif";
      ctx.fillText(bar.label, x + barW / 2, cssH - 8);
    }
  });
}

function renderDetails(bars) {
  const box = el("details");
  box.replaceChildren();
  const first = {}, last = {};
  for (const r of REGS) {
    const key = "current_tier" + r.tier + "_summ_delivered";
    const rows = points.filter(p => p.property === key).sort((a, b) => Date.parse(a.hour) - Date.parse(b.hour));
    if (!rows.length) continue;
    first[r.tier] = rows[0].first;
    last[r.tier] = rows[rows.length - 1].last;
  }
  for (const r of REGS) {
    if (!Number.isFinite(first[r.tier]) && !Number.isFinite(live["current_tier" + r.tier + "_summ_delivered"])) continue;
    const row = document.createElement("div");
    row.className = "detail-row";
    const span = document.createElement("span");
    span.textContent = r.color + " · " + r.period;
    const strong = document.createElement("strong");
    const a = first[r.tier], b = last[r.tier] ?? live["current_tier" + r.tier + "_summ_delivered"];
    strong.textContent = (Number.isFinite(a) ? fmt.format(a) : "—") + " → " + (Number.isFinite(b) ? fmt.format(b) : "—");
    row.append(span, strong);
    box.append(row);
  }
}

function render() {
  ensureCursor();
  clampCursor();
  el("period-label").textContent = periodLabel();
  document.querySelectorAll("[data-scale]").forEach(b => b.classList.toggle("is-on", b.dataset.scale === scale));
  document.querySelectorAll("[data-unit]").forEach(b => b.classList.toggle("is-on", b.dataset.unit === unit));
  const bars = buildBars();
  const totalK = bars.reduce((s, b) => s + mixKwh(b.mix), 0);
  const totalE = bars.reduce((s, b) => s + mixEuro(b.mix), 0);
  el("period-total").textContent = fmt.format(totalK) + " kWh · " + euro.format(totalE);
  drawChart(bars);
  renderDetails(bars);
  el("board").hidden = false;
}

function sinceIsoForLoad() {
  ensureCursor();
  const n = berlinNowParts();
  if (scale === "hour") {
    const start = zonedTimeToUtc(cursor.y, cursor.mo, cursor.d, 0);
    return new Date(Math.min(start, Date.now() - 86400000)).toISOString();
  }
  if (scale === "day") {
    return new Date(zonedTimeToUtc(cursor.y, cursor.mo, 1, 0)).toISOString();
  }
  return new Date(zonedTimeToUtc(cursor.y, 1, 1, 0)).toISOString();
}

async function load() {
  const mine = ++serial;
  el("status").textContent = "Lecture…";
  try {
    const devices = await read("devices");
    const meters = devices.filter(d => {
      try {
        const s = JSON.parse(d.state || "{}");
        return Object.keys(s).some(k => /^current_tier\d+_summ_delivered$/.test(k)) || Number.isFinite(s.current_summ_delivered);
      } catch { return false; }
    });
    const sel = el("meter");
    if (!sel.options.length) {
      for (const m of meters) {
        const o = document.createElement("option");
        o.value = m.id; o.textContent = m.name || m.id; sel.append(o);
      }
    }
    if (!meters.length) throw Error("Aucun compteur.");
    if (!sel.value) sel.value = meters[0].id;
    const device = meters.find(m => m.id === sel.value) || meters[0];
    live = JSON.parse(device.state || "{}");
    const today = colorFromCode(live.current_price) || colorFromCode(live.tariff_period) || colorFromCode(live.active_register_tier_delivered);
    const tomorrow = colorFromCode(live.tomorrow_color);
    setBadge(el("tempo-today"), "Aujourd’hui", today);
    setBadge(el("tempo-tomorrow"), "Demain", tomorrow);
    el("tempo-row").hidden = false;
    ensureCursor();
    const since = sinceIsoForLoad();
    points = await read("devices/" + encodeURIComponent(device.id) + "/linky?since=" + encodeURIComponent(since));
    if (mine !== serial) return;
    el("status").textContent = "";
    render();
  } catch (e) {
    if (mine !== serial) return;
    el("status").textContent = e.message || "Erreur";
    el("board").hidden = true;
  }
}

document.querySelectorAll("[data-scale]").forEach(b => b.addEventListener("click", () => {
  scale = b.dataset.scale;
  load();
}));
document.querySelectorAll("[data-unit]").forEach(b => b.addEventListener("click", () => {
  unit = b.dataset.unit;
  render();
}));
el("prev").addEventListener("click", () => { shift(-1); load(); });
el("next").addEventListener("click", () => { shift(1); load(); });
window.addEventListener("resize", () => { if (!el("board").hidden) render(); });
load();
