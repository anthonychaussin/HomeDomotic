import { useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, type Device, parseState } from "../lib/api";
import { Muted } from "./primitives";

type HistRow = {
  property?: string;
  bucketStart: string;
  lastValue?: number;
  minValue?: number;
  maxValue?: number;
};

function series(rows: HistRow[], property: string) {
  return rows
    .filter((r) => r.property === property)
    .map((r) => ({
      t: Date.parse(r.bucketStart),
      v: Number(r.lastValue ?? r.maxValue ?? r.minValue),
    }))
    .filter((p) => Number.isFinite(p.t) && Number.isFinite(p.v))
    .sort((a, b) => a.t - b.t);
}

function findLinkyId(devices: Device[]) {
  const byName = devices.find((d) => /linky|compteur/i.test(d.name));
  if (byName) return byName.id;
  return devices.find((d) => {
    const s = parseState(d);
    return Number.isFinite(Number(s.apparent_power)) || Number.isFinite(Number(s.current_summ_delivered));
  })?.id;
}

function pathFrom(points: { t: number; v: number }[], w: number, h: number, pad = 2) {
  if (points.length < 2) return "";
  const minT = points[0].t;
  const maxT = points[points.length - 1].t || minT + 1;
  const maxV = Math.max(...points.map((p) => p.v), 1e-6);
  return points
    .map((p, i) => {
      const x = pad + ((p.t - minT) / (maxT - minT || 1)) * (w - pad * 2);
      const y = h - pad - (p.v / maxV) * (h - pad * 2);
      return `${i === 0 ? "M" : "L"}${x.toFixed(2)},${y.toFixed(2)}`;
    })
    .join(" ");
}

function areaFrom(points: { t: number; v: number }[], w: number, h: number, pad = 2) {
  const line = pathFrom(points, w, h, pad);
  if (!line || points.length < 2) return "";
  const minT = points[0].t;
  const maxT = points[points.length - 1].t || minT + 1;
  const x0 = pad;
  const x1 = pad + ((maxT - minT) / (maxT - minT || 1)) * (w - pad * 2);
  return `${line} L${x1},${h - pad} L${x0},${h - pad} Z`;
}

/** Courbe de puissance d’une prise + fond discret Linky (maison). */
export function PlugConsumptionChart({
  device,
  devices,
}: {
  device: Device;
  devices: Device[];
}) {
  const hasPower =
    !!device.capabilities?.some((c) => c.property === "power") ||
    Number.isFinite(Number(parseState(device).power));
  const linkyId = useMemo(() => findLinkyId(devices), [devices]);
  const [hours, setHours] = useState(24);

  const plugQ = useQuery({
    queryKey: ["plug-hist", device.id, hours],
    queryFn: () => api<HistRow[]>(`devices/${encodeURIComponent(device.id)}/history?hours=${hours}`),
    enabled: hasPower,
  });
  const linkyQ = useQuery({
    queryKey: ["linky-hist-bg", linkyId, hours],
    queryFn: () => api<HistRow[]>(`devices/${encodeURIComponent(linkyId!)}/history?hours=${hours}`),
    enabled: hasPower && !!linkyId,
  });

  const plug = useMemo(() => series(plugQ.data || [], "power"), [plugQ.data]);
  const house = useMemo(() => series(linkyQ.data || [], "apparent_power"), [linkyQ.data]);

  if (!hasPower) return null;

  const last = plug.length ? plug[plug.length - 1].v : null;
  const w = 100;
  const h = 36;

  return (
    <div className="mt-5 pt-4 border-t border-[var(--line)]">
      <div className="flex items-end justify-between gap-3 mb-2">
        <div>
          <h4 className="m-0 mb-1">Consommation</h4>
          <Muted>
            {last != null ? `${Math.round(last * 10) / 10} W en ce moment` : "Puissance de la prise"}
            {house.length ? " · fond : maison (Linky)" : ""}
          </Muted>
        </div>
        <select
          className="rounded-lg border border-[var(--line)] bg-transparent px-2 py-1 text-sm"
          value={hours}
          onChange={(e) => setHours(Number(e.target.value))}
        >
          <option value={24}>24 h</option>
          <option value={168}>7 j</option>
        </select>
      </div>
      <div className="h-44 rounded-xl border border-[var(--line)] bg-[#1a1218] p-2 overflow-hidden">
        {plug.length < 2 && !plugQ.isLoading ? (
          <p className="m-0 h-full flex items-center justify-center text-sm text-[var(--muted)]">
            Pas encore assez de mesures pour tracer la courbe.
          </p>
        ) : (
          <svg viewBox={`0 0 ${w} ${h}`} className="w-full h-full" preserveAspectRatio="none">
            {house.length > 1 ? (
              <path d={areaFrom(house, w, h)} fill="rgba(154,123,140,0.22)" stroke="none" />
            ) : null}
            {house.length > 1 ? (
              <path d={pathFrom(house, w, h)} fill="none" stroke="rgba(154,123,140,0.55)" strokeWidth="0.35" />
            ) : null}
            {plug.length > 1 ? (
              <path d={pathFrom(plug, w, h)} fill="none" stroke="#E8A838" strokeWidth="0.7" strokeLinejoin="round" />
            ) : null}
          </svg>
        )}
      </div>
      <div className="mt-2 flex flex-wrap gap-4 text-xs text-[var(--muted)]">
        <span className="inline-flex items-center gap-1.5">
          <span className="inline-block w-3 h-0.5 bg-[#E8A838]" /> Prise
        </span>
        {house.length ? (
          <span className="inline-flex items-center gap-1.5">
            <span className="inline-block w-3 h-2 rounded-sm bg-[rgba(154,123,140,0.35)]" /> Maison
          </span>
        ) : null}
      </div>
    </div>
  );
}
