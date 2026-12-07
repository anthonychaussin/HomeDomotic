import { useEffect, useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, parseState, type Device } from "../lib/api";
import { Btn, Field, Input, Muted, Seg } from "../ui/primitives";
import type { ResolvedInteriorDoor } from "../lib/interiorDoors";
import { ThermalPlan, contactLocations } from "./ThermalPlan";

type MetricRow = {
  deviceId: string;
  property: string;
  bucketStart: string;
  lastValue?: number | null;
  minValue?: number | null;
  maxValue?: number | null;
};

type Room = { id: string; name: string; points: number[][] };
type Pin = { id: string; deviceId: string; name: string; x: number; y: number; role?: string };

const SPEEDS = [
  { id: "1", label: "×1", ms: 900 },
  { id: "4", label: "×4", ms: 280 },
  { id: "16", label: "×16", ms: 90 },
];

const CLIMATE_PROPS = new Set([
  "temperature",
  "humidity",
  "contact",
  "occupancy",
  "presence",
  "state",
  "position",
  "power",
]);

function hourKey(iso: string) {
  const t = Date.parse(iso);
  if (!Number.isFinite(t)) return "";
  const d = new Date(t);
  const parts = new Intl.DateTimeFormat("en-GB", {
    timeZone: "Europe/Berlin",
    year: "numeric",
    month: "2-digit",
    day: "2-digit",
    hour: "2-digit",
    hour12: false,
  })
    .formatToParts(d)
    .filter((p) => p.type !== "literal");
  const m = Object.fromEntries(parts.map((p) => [p.type, p.value]));
  return `${m.year}-${m.month}-${m.day}T${m.hour}`;
}

function labelHour(key: string) {
  if (!key) return "—";
  const [date, hour] = key.split("T");
  const [y, mo, d] = date.split("-").map(Number);
  const dt = new Date(Date.UTC(y, mo - 1, d, Number(hour)));
  return dt.toLocaleString("fr-FR", {
    timeZone: "Europe/Berlin",
    weekday: "short",
    day: "numeric",
    month: "short",
    hour: "2-digit",
  });
}

function toLocalInputValue(d: Date) {
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:00`;
}

function hoursBetween(from: Date, to: Date) {
  return Math.max(1, Math.min(8760, Math.ceil((to.getTime() - from.getTime()) / 3_600_000)));
}

/** Dernières valeurs connues jusqu’à `frameKey` (ordre lexicographique YYYY-MM-DDTHH). */
function devicesAt(base: Device[], rows: MetricRow[], frameKey: string): Device[] {
  const carry = new Map<string, Record<string, number | boolean | string>>();
  for (const row of rows) {
    const k = hourKey(row.bucketStart);
    if (!k || k > frameKey) continue;
    const bag = carry.get(row.deviceId) || {};
    if (row.property === "contact") {
      if (row.lastValue != null) bag.contact = Number(row.lastValue) >= 0.5;
    } else if (row.property === "occupancy" || row.property === "presence") {
      if (row.lastValue != null) bag[row.property] = Number(row.lastValue) >= 0.5;
    } else if (row.property === "state") {
      // lastValue numérique : 1≈ON dans les agrégats horaires
      if (row.lastValue != null) bag.state = Number(row.lastValue) >= 0.5 ? "ON" : "OFF";
    } else if (row.lastValue != null && Number.isFinite(Number(row.lastValue))) {
      bag[row.property] = Number(row.lastValue);
    }
    carry.set(row.deviceId, bag);
  }
  return base.map((d) => {
    const bag = carry.get(d.id);
    if (!bag) return d;
    const state = { ...parseState(d), ...bag };
    return { ...d, state: JSON.stringify(state), stateFresh: true, availability: "online" };
  });
}

export function PlanEvolution({
  rooms,
  pins,
  devices,
  interiorDoors = [],
}: {
  rooms: Room[];
  pins: Pin[];
  devices: Device[];
  interiorDoors?: ResolvedInteriorDoor[];
}) {
  const now = useMemo(() => new Date(), []);
  const [range, setRange] = useState<"24" | "168" | "720" | "custom">("24");
  const [fromInput, setFromInput] = useState(() => toLocalInputValue(new Date(now.getTime() - 24 * 3_600_000)));
  const [toInput, setToInput] = useState(() => toLocalInputValue(now));
  const [metric, setMetric] = useState<"temperature" | "humidity">("temperature");
  const [playing, setPlaying] = useState(false);
  const [speed, setSpeed] = useState("1");
  const [index, setIndex] = useState(0);

  const windowBounds = useMemo(() => {
    if (range !== "custom") {
      const hours = Number(range);
      const to = new Date();
      const from = new Date(to.getTime() - hours * 3_600_000);
      return { from, to, hours };
    }
    const from = new Date(fromInput);
    const to = new Date(toInput);
    if (!Number.isFinite(from.getTime()) || !Number.isFinite(to.getTime()) || to <= from) {
      const fallbackTo = new Date();
      const fallbackFrom = new Date(fallbackTo.getTime() - 24 * 3_600_000);
      return { from: fallbackFrom, to: fallbackTo, hours: 24 };
    }
    return { from, to, hours: hoursBetween(from, to) };
  }, [range, fromInput, toInput]);

  const metricsQ = useQuery({
    queryKey: ["plan-metrics", windowBounds.hours],
    queryFn: () => api<MetricRow[]>(`metrics?hours=${windowBounds.hours}`),
  });

  const rows = useMemo(() => {
    const fromKey = hourKey(windowBounds.from.toISOString());
    const toKey = hourKey(windowBounds.to.toISOString());
    return (metricsQ.data || []).filter((r) => {
      if (!CLIMATE_PROPS.has(r.property || "")) return false;
      const k = hourKey(r.bucketStart);
      if (!k) return false;
      if (range === "custom") return k >= fromKey && k <= toKey;
      return true;
    });
  }, [metricsQ.data, windowBounds, range]);

  const frameKeys = useMemo(() => {
    const set = new Set<string>();
    for (const r of rows) {
      const k = hourKey(r.bucketStart);
      if (k) set.add(k);
    }
    return [...set].sort();
  }, [rows]);

  useEffect(() => {
    setIndex(0);
    setPlaying(false);
  }, [range, rows.length, fromInput, toInput]);

  useEffect(() => {
    if (!playing || frameKeys.length < 2) return;
    const ms = SPEEDS.find((s) => s.id === speed)?.ms || 900;
    const id = window.setInterval(() => {
      setIndex((i) => {
        if (i >= frameKeys.length - 1) {
          setPlaying(false);
          return i;
        }
        return i + 1;
      });
    }, ms);
    return () => window.clearInterval(id);
  }, [playing, speed, frameKeys.length]);

  const frameKey = frameKeys[index] || "";
  const override = useMemo(() => devicesAt(devices, rows, frameKey), [devices, rows, frameKey]);

  const openContacts = useMemo(() => {
    return contactLocations.filter((c) => {
      const d = override.find((x) => x.id === c.id);
      const v = d && parseState(d).contact;
      return typeof v === "boolean" && v === false;
    });
  }, [override]);

  const presencePins = useMemo(() => {
    return pins
      .filter((p) => {
        const d = override.find((x) => x.id === p.deviceId);
        if (!d) return false;
        const s = parseState(d);
        return s.occupancy === true || s.presence === true;
      })
      .map((p) => ({ id: p.id, x: p.x, y: p.y, name: p.name }));
  }, [pins, override]);

  const heaterOn = useMemo(() => {
    return devices.some((d) => {
      if (!/chauffage/i.test(d.name)) return false;
      const live = override.find((x) => x.id === d.id) || d;
      const s = parseState(live);
      return s.state === "ON" || (Number.isFinite(Number(s.power)) && Number(s.power) > 50);
    });
  }, [devices, override]);

  const shuttersOpen = useMemo(() => {
    return pins.filter((p) => {
      if (p.role !== "cover" && !/volet/i.test(p.name)) return false;
      const d = override.find((x) => x.id === p.deviceId);
      if (!d) return false;
      const pos = Number(parseState(d).position);
      return Number.isFinite(pos) && pos > 5;
    }).length;
  }, [pins, override]);

  const outdoor = useMemo(() => {
    const terracePin = pins.find((p) => /terrasse|extérieur|exterieur/i.test(p.name));
    const d = override.find((x) => /terrasse|extérieur|exterieur/i.test(x.name) || x.id === terracePin?.deviceId);
    if (!d) return null;
    const t = parseState(d).temperature;
    return typeof t === "number" ? t : null;
  }, [override, pins]);

  const events = useMemo(() => {
    const marks: { key: string; label: string }[] = [];
    for (const loc of contactLocations) {
      let openSince: string | null = null;
      const byHour = new Map<string, boolean>();
      for (const r of rows.filter((x) => x.deviceId === loc.id && x.property === "contact")) {
        const k = hourKey(r.bucketStart);
        if (k && r.lastValue != null) byHour.set(k, Number(r.lastValue) < 0.5);
      }
      for (const k of frameKeys) {
        const open = byHour.get(k);
        if (open === true) {
          if (!openSince) openSince = k;
        } else if (open === false) {
          openSince = null;
        }
        if (openSince && k > openSince) {
          const i0 = frameKeys.indexOf(openSince);
          const i1 = frameKeys.indexOf(k);
          if (i1 - i0 >= 2) {
            marks.push({ key: k, label: `Ouverture prolongée · ${loc.label}` });
            openSince = null;
          }
        }
      }
    }
    return marks;
  }, [rows, frameKeys]);

  function applyShortcut(id: "24" | "168" | "720") {
    const to = new Date();
    const from = new Date(to.getTime() - Number(id) * 3_600_000);
    setFromInput(toLocalInputValue(from));
    setToInput(toLocalInputValue(to));
    setRange(id);
  }

  return (
    <section className="grid gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <strong className="mr-1">Évolution</strong>
        <Seg
          value={range === "custom" ? "custom" : range}
          onChange={(id) => {
            if (id === "custom") setRange("custom");
            else applyShortcut(id as "24" | "168" | "720");
          }}
          options={[
            { id: "24", label: "24 h" },
            { id: "168", label: "7 j" },
            { id: "720", label: "30 j" },
            { id: "custom", label: "Période" },
          ]}
        />
        <Seg
          value={metric}
          onChange={(id) => setMetric(id as "temperature" | "humidity")}
          options={[
            { id: "temperature", label: "Température" },
            { id: "humidity", label: "Humidité" },
          ]}
        />
      </div>

      {range === "custom" ? (
        <div className="flex flex-wrap gap-3 items-end">
          <Field label="Début">
            <Input type="datetime-local" value={fromInput} onChange={(e) => setFromInput(e.target.value)} />
          </Field>
          <Field label="Fin">
            <Input type="datetime-local" value={toInput} onChange={(e) => setToInput(e.target.value)} />
          </Field>
        </div>
      ) : null}

      <div className="flex flex-wrap items-center gap-2">
        <Btn onClick={() => setPlaying((p) => !p)} disabled={frameKeys.length < 2}>
          {playing ? "Pause" : "Lecture"}
        </Btn>
        <Seg value={speed} onChange={setSpeed} options={SPEEDS.map((s) => ({ id: s.id, label: s.label }))} />
        <Muted>
          {labelHour(frameKey)}
          {outdoor != null ? ` · Ext. ${outdoor.toLocaleString("fr-FR")} °C` : ""}
          {heaterOn ? " · Chauffage d’appoint allumé" : ""}
          {openContacts.length ? ` · ${openContacts.length} ouverture(s)` : ""}
          {presencePins.length ? ` · Présence` : ""}
          {shuttersOpen ? ` · ${shuttersOpen} volet(s) ouvert(s)` : ""}
        </Muted>
      </div>

      {metricsQ.isLoading ? (
        <Muted>Chargement de l’historique…</Muted>
      ) : frameKeys.length < 2 ? (
        <Muted>
          Pas assez de mesures horaires sur cette période pour animer. Élargissez la période (7 j / 30 j) ou laissez les
          capteurs remonter plus longtemps.
        </Muted>
      ) : (
        <>
          <input
            type="range"
            min={0}
            max={frameKeys.length - 1}
            value={index}
            onChange={(e) => {
              setPlaying(false);
              setIndex(Number(e.target.value));
            }}
            className="w-full"
            aria-label="Curseur temporel"
          />
          <div className="relative h-3 rounded-full bg-[#2a1a24] overflow-hidden" aria-hidden>
            {events.map((ev) => {
              const i = frameKeys.indexOf(ev.key);
              if (i < 0) return null;
              return (
                <span
                  key={ev.key + ev.label}
                  title={ev.label}
                  className="absolute top-0 bottom-0 w-0.5 bg-[#F2C27A]"
                  style={{ left: `${(i / Math.max(1, frameKeys.length - 1)) * 100}%` }}
                />
              );
            })}
            {frameKeys.map((k, i) => {
              const open = contactLocations.some((c) => {
                const row = rows.find(
                  (r) => r.deviceId === c.id && r.property === "contact" && hourKey(r.bucketStart) === k
                );
                return row && row.lastValue != null && Number(row.lastValue) < 0.5;
              });
              if (!open) return null;
              return (
                <span
                  key={`o-${k}`}
                  className="absolute top-1 bottom-1 w-1 rounded-sm bg-[#7ADBCB]"
                  style={{ left: `${(i / Math.max(1, frameKeys.length - 1)) * 100}%` }}
                  title="Ouverture"
                />
              );
            })}
          </div>
          <ThermalPlan
            rooms={rooms}
            pins={pins}
            devices={devices}
            devicesOverride={override}
            metric={metric}
            presencePins={presencePins}
            highlightHeaters={heaterOn}
            interiorDoors={interiorDoors}
          />
        </>
      )}
      <p className="m-0 text-xs text-[var(--muted)] leading-relaxed">
        Mesures horaires (température, humidité, contacts, présence, volets, chauffage). Traits menthe = ouverture ;
        marqueurs or = ouverture prolongée (≥ 2 h). Pastilles menthe = présence. Contour orangé = chauffage d’appoint.
        Même dégradé que la carte « Maintenant ».
      </p>
    </section>
  );
}
