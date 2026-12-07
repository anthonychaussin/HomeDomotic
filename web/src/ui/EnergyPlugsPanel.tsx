import { useMemo, useState } from "react";
import { Link } from "react-router-dom";
import { useQuery } from "@tanstack/react-query";
import { api } from "../lib/api";
import { euro, fmt } from "../lib/tempo";
import { Muted } from "./primitives";

type Slice = {
  deviceId: string;
  name: string;
  kwh: number;
  standbyWatts?: number | null;
  color: string;
};

type HourStack = {
  hour: string;
  parts: { key: string; value: number }[] | Record<string, number>[];
  restWatts: number;
};

type Breakdown = {
  plugs: Slice[];
  measuredKwh: number;
  houseKwh: number;
  unmeasuredKwh: number;
  stackedDay: HourStack[];
  note: string;
};

const REST_COLOR = "#5a3848";

function normalizeParts(parts: HourStack["parts"]): { id: string; w: number }[] {
  if (!Array.isArray(parts)) return [];
  return parts.map((p) => {
    if (p && typeof p === "object" && "key" in p && "value" in p)
      return { id: String((p as { key: string }).key), w: Number((p as { value: number }).value) };
    const e = Object.entries(p as Record<string, number>)[0];
    return e ? { id: e[0], w: Number(e[1]) } : { id: "", w: 0 };
  }).filter((x) => x.id && x.w > 0);
}

function Donut({
  slices,
  restKwh,
  restLabel,
}: {
  slices: Slice[];
  restKwh: number;
  restLabel: string;
}) {
  const parts = [...slices.filter((s) => s.kwh > 0.0005), ...(restKwh > 0.0005 ? [{ deviceId: "_rest", name: restLabel, kwh: restKwh, color: REST_COLOR }] : [])];
  const total = parts.reduce((s, p) => s + p.kwh, 0) || 1;
  const r = 42;
  const c = 2 * Math.PI * r;
  let offset = 0;
  return (
    <div className="flex flex-col sm:flex-row gap-4 items-center">
      <svg viewBox="0 0 120 120" className="w-40 h-40 shrink-0">
        <circle cx="60" cy="60" r={r} fill="none" stroke="#2a1a24" strokeWidth="16" />
        {parts.map((p) => {
          const len = (p.kwh / total) * c;
          const el = (
            <circle
              key={p.deviceId}
              cx="60"
              cy="60"
              r={r}
              fill="none"
              stroke={p.color}
              strokeWidth="16"
              strokeDasharray={`${len} ${c - len}`}
              strokeDashoffset={-offset}
              transform="rotate(-90 60 60)"
            />
          );
          offset += len;
          return el;
        })}
        <text x="60" y="58" textAnchor="middle" fill="#f4e6ea" fontSize="11" fontWeight="700">
          {fmt.format(total)}
        </text>
        <text x="60" y="72" textAnchor="middle" fill="#c9adb7" fontSize="9">
          kWh
        </text>
      </svg>
      <ul className="m-0 p-0 list-none flex flex-col gap-1.5 text-sm min-w-0 flex-1">
        {parts.map((p) => (
          <li key={p.deviceId} className="flex items-center gap-2 min-w-0">
            <span className="w-2.5 h-2.5 rounded-sm shrink-0" style={{ background: p.color }} />
            <span className="truncate flex-1 text-[var(--muted)]">{p.name}</span>
            <strong className="tabular-nums whitespace-nowrap">{fmt.format(p.kwh)}</strong>
            <span className="text-[var(--muted)] tabular-nums w-12 text-right">{Math.round((p.kwh / total) * 100)} %</span>
          </li>
        ))}
      </ul>
    </div>
  );
}

function StackedPower({ stacks, colors }: { stacks: HourStack[]; colors: Map<string, string> }) {
  const cols = stacks.map((s) => {
    const parts = normalizeParts(s.parts);
    const rest = Math.max(0, s.restWatts || 0);
    const total = parts.reduce((a, p) => a + p.w, 0) + rest;
    return { parts, rest, total, label: new Date(s.hour).toLocaleTimeString("fr-FR", { hour: "2-digit", timeZone: "Europe/Berlin" }) };
  });
  const max = Math.max(...cols.map((c) => c.total), 1);
  return (
    <div className="h-44 rounded-2xl border border-[var(--line)] bg-[#1a1218] p-2 flex items-end gap-0.5">
      {cols.map((col, i) => (
        <div key={i} className="flex-1 min-w-0 h-full flex flex-col justify-end items-stretch" title={`${col.label} · ${Math.round(col.total)} W`}>
          <div className="flex flex-col-reverse flex-1 justify-start">
            {col.rest > 0 ? (
              <div style={{ height: `${(col.rest / max) * 100}%`, background: REST_COLOR, opacity: 0.55 }} />
            ) : null}
            {col.parts.map((p) => (
              <div key={p.id} style={{ height: `${(p.w / max) * 100}%`, background: colors.get(p.id) || "#E8A838" }} />
            ))}
          </div>
          {i % 3 === 0 ? <span className="text-[9px] text-center text-[var(--muted)] leading-none mt-0.5">{col.label.replace(":00", "h")}</span> : <span className="h-2.5" />}
        </div>
      ))}
    </div>
  );
}

/** Répartition / classement / courbe empilée / veille — période alignée sur l’écran Énergie. */
export function EnergyPlugsPanel({
  hours,
  fromIso,
  toIso,
  houseKwh,
  houseEuro,
  linkyId,
  showStack,
}: {
  hours: number;
  fromIso: string;
  toIso: string;
  houseKwh: number;
  houseEuro: number;
  linkyId?: string;
  showStack: boolean;
}) {
  const [selected, setSelected] = useState<string | null>(null);
  const q = useQuery({
    queryKey: ["energy-plugs", hours, fromIso, toIso, houseKwh, showStack, linkyId],
    queryFn: () =>
      api<Breakdown>(
        `energy/plugs?hours=${hours}&houseKwh=${houseKwh}&stack=${showStack ? "true" : "false"}&from=${encodeURIComponent(fromIso)}&to=${encodeURIComponent(toIso)}${linkyId ? `&linkyId=${encodeURIComponent(linkyId)}` : ""}`
      ),
    enabled: hours > 0 && Number.isFinite(houseKwh) && !!fromIso && !!toIso,
  });

  const data = q.data;
  const colors = useMemo(() => new Map((data?.plugs || []).map((p) => [p.deviceId, p.color])), [data]);
  const avgEuro = houseKwh > 0.001 ? houseEuro / houseKwh : 0;
  const standby = (data?.plugs || []).filter((p) => p.standbyWatts != null && p.standbyWatts > 0.5);

  if (q.isLoading)
    return (
      <div className="mt-6">
        <Muted>Lecture des prises…</Muted>
      </div>
    );
  if (!data?.plugs?.length)
    return (
      <div className="mt-6">
        <Muted>Aucune prise mesurée pour l’instant.</Muted>
      </div>
    );

  return (
    <section className="mt-8 pt-6 border-t border-[var(--line)]">
      <h2 className="m-0 mb-1 text-lg">Qui consomme ?</h2>
      <Muted>Prises mesurées · reste = compteur maison − somme des prises</Muted>

      <div className="mt-4 p-3.5 rounded-2xl border border-[var(--line)] bg-gradient-to-br from-[var(--surface)] to-[#2b1b28]">
        <h3 className="m-0 mb-3 text-sm font-bold tracking-wide uppercase text-[var(--muted)]">Répartition</h3>
        <Donut slices={data.plugs} restKwh={data.unmeasuredKwh} restLabel="Reste de la maison" />
      </div>

      <div className="mt-4 p-3.5 rounded-2xl border border-[var(--line)] bg-gradient-to-br from-[var(--surface)] to-[#2b1b28]">
        <h3 className="m-0 mb-3 text-sm font-bold tracking-wide uppercase text-[var(--muted)]">Classement</h3>
        <ol className="m-0 p-0 list-none flex flex-col gap-1">
          {data.plugs.map((p, idx) => {
            const pct = data.houseKwh > 0.001 ? (p.kwh / data.houseKwh) * 100 : 0;
            const cost = p.kwh * avgEuro;
            return (
              <li key={p.deviceId}>
                <button
                  type="button"
                  onClick={() => setSelected(selected === p.deviceId ? null : p.deviceId)}
                  className="w-full text-left flex items-center gap-2 py-2 px-2 rounded-xl hover:bg-[#382430] border border-transparent hover:border-[var(--line)]"
                >
                  <span className="w-5 text-[var(--muted)] tabular-nums">{idx + 1}</span>
                  <span className="w-2.5 h-2.5 rounded-sm shrink-0" style={{ background: p.color }} />
                  <span className="flex-1 min-w-0 truncate font-semibold">{p.name}</span>
                  <span className="tabular-nums text-sm">{fmt.format(p.kwh)} kWh</span>
                  <span className="tabular-nums text-sm text-[var(--muted)] w-[4.5rem] text-right">{euro.format(cost)}</span>
                  <span className="tabular-nums text-sm w-10 text-right">{Math.round(pct)} %</span>
                </button>
                {selected === p.deviceId ? (
                  <div className="px-2 pb-2">
                    <Link className="text-sm font-semibold text-[var(--accent)]" to={`/?device=${encodeURIComponent(p.deviceId)}`}>
                      Voir le détail de la prise →
                    </Link>
                  </div>
                ) : null}
              </li>
            );
          })}
          {data.unmeasuredKwh > 0.0005 ? (
            <li className="flex items-center gap-2 py-2 px-2 text-[var(--muted)]">
              <span className="w-5" />
              <span className="w-2.5 h-2.5 rounded-sm shrink-0" style={{ background: REST_COLOR }} />
              <span className="flex-1">Reste de la maison</span>
              <span className="tabular-nums text-sm">{fmt.format(data.unmeasuredKwh)} kWh</span>
              <span className="tabular-nums text-sm w-[4.5rem] text-right">{euro.format(data.unmeasuredKwh * avgEuro)}</span>
              <span className="tabular-nums text-sm w-10 text-right">
                {Math.round((data.unmeasuredKwh / Math.max(data.houseKwh, 0.001)) * 100)} %
              </span>
            </li>
          ) : null}
        </ol>
        <p className="mt-2 mb-0 text-xs text-[var(--muted)]">
          Coût estimé au tarif moyen Tempo de la période ({euro.format(avgEuro)}/kWh).
        </p>
      </div>

      {showStack && data.stackedDay?.length ? (
        <div className="mt-4 p-3.5 rounded-2xl border border-[var(--line)] bg-gradient-to-br from-[var(--surface)] to-[#2b1b28]">
          <h3 className="m-0 mb-1 text-sm font-bold tracking-wide uppercase text-[var(--muted)]">Puissance dans la journée</h3>
          <Muted>Empilé · fond = reste maison</Muted>
          <div className="mt-3">
            <StackedPower stacks={data.stackedDay} colors={colors} />
          </div>
        </div>
      ) : null}

      {standby.length ? (
        <div className="mt-4 p-3.5 rounded-2xl border border-[var(--line)] bg-gradient-to-br from-[var(--surface)] to-[#2b1b28]">
          <h3 className="m-0 mb-1 text-sm font-bold tracking-wide uppercase text-[var(--muted)]">Veille la nuit</h3>
          <Muted>Puissance minimale entre minuit et 5 h</Muted>
          <ul className="mt-3 m-0 p-0 list-none flex flex-col gap-1.5">
            {standby
              .slice()
              .sort((a, b) => (b.standbyWatts || 0) - (a.standbyWatts || 0))
              .map((p) => (
                <li key={p.deviceId} className="flex justify-between gap-2 text-sm">
                  <span className="text-[var(--muted)] truncate">{p.name}</span>
                  <strong className="tabular-nums">{fmt.format(p.standbyWatts || 0)} W</strong>
                </li>
              ))}
          </ul>
        </div>
      ) : (
        <div className="mt-4">
          <Muted>Pas assez de mesures de nuit pour estimer la veille.</Muted>
        </div>
      )}

      <p className="mt-4 mb-0 text-xs text-[var(--muted)] leading-relaxed">{data.note}</p>
    </section>
  );
}
