import { useEffect, useMemo, useRef, useState } from "react";
import { Link } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { api, type Device, type LinkyPoint, parseState } from "../lib/api";
import {
  REGS,
  berlinNowParts,
  colorFromCode,
  dayMix,
  daysInMonth,
  euro,
  fmt,
  hourMix,
  indexByHour,
  mixEuro,
  mixKwh,
  monthMix,
  priceOf,
  zonedTimeToUtc,
  type Mix,
} from "../lib/tempo";
import { EnergyPlugsPanel } from "../ui/EnergyPlugsPanel";
import { Muted, PageTitle, Seg } from "../ui/primitives";

type Cursor = { y: number; mo: number; d: number };
type Bar = { label: string; mix: Mix };

function isMeter(d: Device) {
  const s = parseState(d);
  return Object.keys(s).some((k) => /^current_tier\d+_summ_delivered$/.test(k)) || Number.isFinite(Number(s.current_summ_delivered));
}

function clampCursor(c: Cursor): Cursor {
  const n = berlinNowParts();
  const dim = daysInMonth(c.y, c.mo);
  let d = Math.min(c.d, dim);
  if (c.y > n.y || (c.y === n.y && c.mo > n.mo) || (c.y === n.y && c.mo === n.mo && d > n.d))
    return { y: n.y, mo: n.mo, d: n.d };
  return { y: c.y, mo: c.mo, d };
}

function periodLabel(scale: string, c: Cursor) {
  if (scale === "hour") {
    return new Date(zonedTimeToUtc(c.y, c.mo, c.d, 12)).toLocaleDateString("fr-FR", {
      timeZone: "Europe/Berlin",
      weekday: "long",
      day: "numeric",
      month: "long",
    });
  }
  if (scale === "day") {
    return new Date(zonedTimeToUtc(c.y, c.mo, 1, 12)).toLocaleDateString("fr-FR", {
      timeZone: "Europe/Berlin",
      month: "long",
      year: "numeric",
    });
  }
  return String(c.y);
}

function buildBars(points: LinkyPoint[], scale: string, c: Cursor): Bar[] {
  const index = indexByHour(points);
  if (scale === "hour") {
    return Array.from({ length: 24 }, (_, h) => ({
      label: String(h).padStart(2, "0"),
      mix: hourMix(index, c.y, c.mo, c.d, h),
    }));
  }
  if (scale === "day") {
    const n = daysInMonth(c.y, c.mo);
    return Array.from({ length: n }, (_, i) => {
      const d = i + 1;
      return { label: String(d), mix: dayMix(index, c.y, c.mo, d) };
    });
  }
  return Array.from({ length: 12 }, (_, i) => {
    const mo = i + 1;
    return {
      label: new Date(Date.UTC(c.y, mo - 1, 1)).toLocaleDateString("fr-FR", { month: "short" }),
      mix: monthMix(index, c.y, mo),
    };
  });
}

function sinceIso(scale: string, c: Cursor) {
  // Inclure la veille pour les deltas d’index de l’heure 0, et toute la période demandée.
  if (scale === "hour") return new Date(zonedTimeToUtc(c.y, c.mo, c.d, 0) - 36 * 3600 * 1000).toISOString();
  if (scale === "day") return new Date(zonedTimeToUtc(c.y, c.mo, 1, 0) - 24 * 3600 * 1000).toISOString();
  return new Date(zonedTimeToUtc(c.y, 1, 1, 0) - 24 * 3600 * 1000).toISOString();
}

function TempoBadge({ label, color }: { label: string; color: string | null }) {
  const tone =
    color === "Bleu"
      ? "border-[#5a8fc4] from-[#1a2740] to-[#243552] text-[#9ec5f5]"
      : color === "Blanc"
        ? "border-[#cfc7b8] from-[#2a2722] to-[#3a3630] text-[#f3ebe0]"
        : color === "Rouge"
          ? "border-[#c45b5b] from-[#3a1c22] to-[#4a242c] text-[#f2a8a8]"
          : "border-[var(--line)] from-[var(--surface)] to-[#2b1b28] text-[var(--muted)]";
  return (
    <article className={`min-w-0 p-3.5 rounded-2xl border bg-gradient-to-br text-center ${tone}`}>
      <small className="block text-[0.72rem] font-extrabold tracking-wider uppercase text-[var(--muted)]">{label}</small>
      <strong className="block mt-1.5 text-[clamp(1.35rem,5.5vw,1.8rem)] leading-tight">{color || "—"}</strong>
    </article>
  );
}

function Chart({ bars, unit, activeIndex }: { bars: Bar[]; unit: "kwh" | "euro"; activeIndex?: number | null }) {
  const ref = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const canvas = ref.current;
    if (!canvas) return;
    const dpr = Math.min(window.devicePixelRatio || 1, 2);
    const cssW = canvas.clientWidth || 320;
    const cssH = canvas.clientHeight || 260;
    canvas.width = Math.round(cssW * dpr);
    canvas.height = Math.round(cssH * dpr);
    const ctx = canvas.getContext("2d");
    if (!ctx) return;
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, cssW, cssH);

    const hatchPatterns = new Map<number, CanvasPattern>();
    for (const r of REGS) {
      if (!r.hatch) continue;
      const pat = document.createElement("canvas");
      pat.width = 6;
      pat.height = 6;
      const pctx = pat.getContext("2d");
      if (!pctx) continue;
      pctx.fillStyle = r.fill;
      pctx.fillRect(0, 0, 6, 6);
      pctx.strokeStyle = "rgba(20,10,14,0.45)";
      pctx.lineWidth = 1;
      pctx.beginPath();
      pctx.moveTo(0, 6);
      pctx.lineTo(6, 0);
      pctx.stroke();
      const created = ctx.createPattern(pat, "repeat");
      if (created) hatchPatterns.set(r.tier, created);
    }

    const padL = 36,
      padR = 8,
      padT = 12,
      padB = 28;
    const plotW = cssW - padL - padR,
      plotH = cssH - padT - padB;
    const values = bars.map((b) => (unit === "euro" ? mixEuro(b.mix) : mixKwh(b.mix)));
    const max = Math.max(...values, 0.001);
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
      const isActive = activeIndex === i;
      for (const r of REGS) {
        const val = unit === "euro" ? (bar.mix[r.tier] || 0) * priceOf(r) : bar.mix[r.tier] || 0;
        if (val <= 0) continue;
        const h = (val / max) * plotH;
        y -= h;
        const pattern = hatchPatterns.get(r.tier);
        ctx.fillStyle = r.hatch && pattern ? pattern : r.fill;
        ctx.fillRect(x, y, barW, Math.max(h, 0.5));
        if (r.hatch) {
          ctx.strokeStyle = "rgba(255,255,255,0.35)";
          ctx.lineWidth = 1;
          ctx.strokeRect(x + 0.5, y + 0.5, Math.max(barW - 1, 0), Math.max(h - 1, 0));
        }
      }
      if (isActive) {
        ctx.strokeStyle = "#ffd5dc";
        ctx.lineWidth = 2;
        ctx.strokeRect(x - 1, padT, barW + 2, plotH);
      }
      if (bars.length <= 31 || i % Math.ceil(bars.length / 12) === 0) {
        ctx.fillStyle = isActive ? "#ffe6eb" : "#c9adb7";
        ctx.textAlign = "center";
        ctx.font = isActive ? "bold 10px system-ui,sans-serif" : "10px system-ui,sans-serif";
        ctx.fillText(bar.label, x + barW / 2, cssH - 8);
      }
    });
  }, [bars, unit, activeIndex]);
  return (
    <canvas
      ref={ref}
      className="w-full h-[min(42vh,320px)] block bg-[#1a1218] rounded-2xl border border-[var(--line)]"
      role="img"
      aria-label="Consommation"
    />
  );
}

export function EnergyPage() {
  const n = berlinNowParts();
  const [scale, setScale] = useState("hour");
  const [unit, setUnit] = useState<"kwh" | "euro">("kwh");
  const [cursor, setCursor] = useState<Cursor>({ y: n.y, mo: n.mo, d: n.d });

  const devicesQ = useQuery({
    queryKey: ["devices"],
    queryFn: () => api<Device[]>("devices"),
    refetchInterval: 10000,
  });

  const meter = useMemo(() => (devicesQ.data || []).find(isMeter), [devicesQ.data]);
  const live = meter ? parseState(meter) : {};
  const today = colorFromCode(String(live.current_price || "")) || colorFromCode(String(live.tariff_period || "")) || colorFromCode(String(live.active_register_tier_delivered || ""));
  const tomorrow = colorFromCode(String(live.tomorrow_color || ""));

  const linkyQ = useQuery({
    queryKey: ["linky", meter?.id, scale, cursor.y, cursor.mo, cursor.d],
    enabled: !!meter?.id,
    queryFn: () =>
      api<LinkyPoint[]>(
        `devices/${encodeURIComponent(meter!.id)}/linky?since=${encodeURIComponent(sinceIso(scale, cursor))}`
      ),
  });

  const bars = useMemo(() => buildBars(linkyQ.data || [], scale, cursor), [linkyQ.data, scale, cursor]);
  const totalK = bars.reduce((s, b) => s + mixKwh(b.mix), 0);
  const totalE = bars.reduce((s, b) => s + mixEuro(b.mix), 0);
  const dayStart = zonedTimeToUtc(cursor.y, cursor.mo, cursor.d, 0);
  const dailyOnly = scale === "hour" && (linkyQ.data || []).some((p) => p.daily && Date.parse(p.hour) === dayStart);
  const now = berlinNowParts();
  const activeIndex =
    scale === "hour" && cursor.y === now.y && cursor.mo === now.mo && cursor.d === now.d
      ? now.h
      : scale === "day" && cursor.y === now.y && cursor.mo === now.mo
        ? now.d - 1
        : scale === "month" && cursor.y === now.y
          ? now.mo - 1
          : null;

  function shift(dir: number) {
    setCursor((prev) => {
      let next = { ...prev };
      if (scale === "hour") {
        const t = zonedTimeToUtc(prev.y, prev.mo, prev.d, 12) + dir * 86400000;
        const p = berlinNowParts();
        void p;
        const parts = new Intl.DateTimeFormat("en-GB", {
          timeZone: "Europe/Berlin",
          year: "numeric",
          month: "2-digit",
          day: "2-digit",
        })
          .formatToParts(new Date(t))
          .filter((x) => x.type !== "literal");
        const m = Object.fromEntries(parts.map((x) => [x.type, x.value]));
        next = { y: +m.year, mo: +m.month, d: +m.day };
      } else if (scale === "day") {
        let mo = prev.mo + dir,
          y = prev.y;
        while (mo < 1) {
          mo += 12;
          y--;
        }
        while (mo > 12) {
          mo -= 12;
          y++;
        }
        next = { y, mo, d: Math.min(prev.d, daysInMonth(y, mo)) };
      } else next = { ...prev, y: prev.y + dir };
      return clampCursor(next);
    });
  }

  return (
    <div className="w-[min(720px,100%)] mx-auto min-w-0">
      <Link to="/" className="text-[var(--muted)] font-semibold hover:text-[var(--text)]">
        ← Maison
      </Link>
      <PageTitle title="Énergie">
        <div className="grid grid-cols-2 gap-2.5 mt-4">
          <TempoBadge label="Aujourd’hui" color={today} />
          <TempoBadge label="Demain" color={tomorrow} />
        </div>
      </PageTitle>
      {!meter ? (
        <Muted>{devicesQ.isError ? "Connexion requise." : "Aucun compteur."}</Muted>
      ) : (
        <>
          <Seg
            value={scale}
            onChange={setScale}
            options={[
              { id: "hour", label: "Heure" },
              { id: "day", label: "Jour" },
              { id: "month", label: "Mois" },
            ]}
          />
          <div className="grid grid-cols-[44px_1fr_44px] gap-2 items-center mb-2.5">
            <button type="button" className="min-h-11 rounded-xl bg-[#382430] border border-[var(--line)] text-xl" onClick={() => shift(-1)} aria-label="Précédent">
              ‹
            </button>
            <strong className="text-center text-[1.05rem] break-words">{periodLabel(scale, cursor)}</strong>
            <button type="button" className="min-h-11 rounded-xl bg-[#382430] border border-[var(--line)] text-xl" onClick={() => shift(1)} aria-label="Suivant">
              ›
            </button>
          </div>
          <Seg
            value={unit}
            onChange={(id) => setUnit(id as "kwh" | "euro")}
            options={[
              { id: "kwh", label: "kWh" },
              { id: "euro", label: "€" },
            ]}
          />
          <p className="my-2 mb-3 text-[clamp(1.55rem,6vw,2.15rem)] font-extrabold leading-tight tabular-nums">
            {fmt.format(totalK)} kWh · {euro.format(totalE)}
          </p>
          {linkyQ.isLoading ? (
            <Muted>Lecture…</Muted>
          ) : dailyOnly ? (
            <Muted>Au-delà de 30 jours, seul le total de la journée est conservé.</Muted>
          ) : totalK <= 0 && !linkyQ.isFetching ? (
            <Muted>Pas encore de conso sur cette période — essayez Jour ou un jour précédent.</Muted>
          ) : (
            <Chart bars={bars} unit={unit} activeIndex={activeIndex} />
          )}
          <ul className="flex flex-wrap gap-x-3 gap-y-2 mt-3 p-0 list-none text-[0.78rem] text-[var(--muted)]">
            {REGS.map((r) => (
              <li key={r.tier} className="inline-flex items-center gap-1.5 whitespace-nowrap">
                <i
                  className="w-3.5 h-3.5 rounded-sm inline-block border border-[#00000055]"
                  style={{
                    background: r.hatch
                      ? `repeating-linear-gradient(-45deg, ${r.fill}, ${r.fill} 2px, #1a1218 2px, #1a1218 4px)`
                      : r.fill,
                  }}
                />
                {r.color} {r.period.toLowerCase()}
              </li>
            ))}
          </ul>
          <details className="mt-5 p-3 rounded-[14px] border border-[var(--line)] bg-[#1d131c]">
            <summary className="cursor-pointer font-bold">Détails Tempo</summary>
            <div className="mt-2.5">
              {REGS.map((r) => {
                const key = "current_tier" + r.tier + "_summ_delivered";
                const rows = (linkyQ.data || []).filter((p) => p.property === key).sort((a, b) => Date.parse(a.hour) - Date.parse(b.hour));
                if (!rows.length && !Number.isFinite(Number(live[key]))) return null;
                const a = rows[0]?.first;
                const b = rows.length ? rows[rows.length - 1].last : Number(live[key]);
                return (
                  <div key={r.tier} className="flex justify-between gap-2.5 py-1.5 border-b border-[#3a2430] text-sm last:border-0">
                    <span className="text-[var(--muted)] min-w-0 break-words">
                      {r.color} · {r.period}
                    </span>
                    <strong className="tabular-nums whitespace-nowrap">
                      {Number.isFinite(a) ? fmt.format(a) : "—"} → {Number.isFinite(b) ? fmt.format(b) : "—"}
                    </strong>
                  </div>
                );
              })}
            </div>
          </details>

          <EnergyPlugsPanel
            hours={
              scale === "hour"
                ? 36
                : scale === "day"
                  ? daysInMonth(cursor.y, cursor.mo) * 24 + 24
                  : Math.min(400 * 24, 8760)
            }
            fromIso={
              scale === "hour"
                ? new Date(zonedTimeToUtc(cursor.y, cursor.mo, cursor.d, 0)).toISOString()
                : scale === "day"
                  ? new Date(zonedTimeToUtc(cursor.y, cursor.mo, 1, 0)).toISOString()
                  : new Date(zonedTimeToUtc(cursor.y, 1, 1, 0)).toISOString()
            }
            toIso={
              scale === "hour"
                ? new Date(zonedTimeToUtc(cursor.y, cursor.mo, cursor.d, 0) + 24 * 3600 * 1000).toISOString()
                : scale === "day"
                  ? new Date(zonedTimeToUtc(cursor.y, cursor.mo, daysInMonth(cursor.y, cursor.mo), 0) + 24 * 3600 * 1000).toISOString()
                  : new Date(zonedTimeToUtc(cursor.y + 1, 1, 1, 0)).toISOString()
            }
            houseKwh={totalK}
            houseEuro={totalE}
            linkyId={meter.id}
            showStack={scale === "hour"}
          />
        </>
      )}
    </div>
  );
}
