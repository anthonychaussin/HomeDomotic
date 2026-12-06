import { useEffect, useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, parseState, type Device } from "../lib/api";
import { Btn, Field, Input, Muted, Seg } from "../ui/primitives";
import type { ResolvedInteriorDoor } from "../lib/interiorDoors";
import {
  assertChronological,
  bagsAtTime,
  buildMinuteTimestamps,
  fixedScale,
  seriesMap,
  sortEventsAscending,
  type EvolutionEvent,
} from "../lib/evolutionTimeline";
import { ThermalPlan, contactLocations } from "./ThermalPlan";

type Room = { id: string; name: string; points: number[][] };
type Pin = { id: string; deviceId: string; name: string; x: number; y: number; role?: string };

const SPEEDS = [
  { id: "1", label: "×1", ms: 1000 },
  { id: "4", label: "×4", ms: 250 },
  { id: "16", label: "×16", ms: 62 },
];

function toLocalInputValue(d: Date) {
  const pad = (n: number) => String(n).padStart(2, "0");
  return `${d.getFullYear()}-${pad(d.getMonth() + 1)}-${pad(d.getDate())}T${pad(d.getHours())}:${pad(d.getMinutes())}`;
}

function clampWindow(from: Date, to: Date) {
  const now = new Date();
  const earliest = new Date(now.getTime() - 24 * 3_600_000);
  let a = from;
  let b = to;
  if (!(a.getTime() < b.getTime())) {
    b = now;
    a = earliest;
  }
  if (a < earliest) a = earliest;
  if (b > now) b = now;
  if (b.getTime() - a.getTime() > 24 * 3_600_000) a = new Date(b.getTime() - 24 * 3_600_000);
  if (a >= b) a = new Date(b.getTime() - 60_000);
  return { from: a, to: b };
}

function labelExact(ms: number) {
  if (!Number.isFinite(ms)) return "—";
  return new Date(ms).toLocaleString("fr-FR", {
    timeZone: "Europe/Berlin",
    weekday: "short",
    day: "numeric",
    month: "short",
    hour: "2-digit",
    minute: "2-digit",
  });
}

function applyBags(base: Device[], bags: Map<string, Record<string, number | boolean | string>>): Device[] {
  return base.map((d) => {
    const bag = bags.get(d.id);
    if (!bag) return d;
    return {
      ...d,
      state: JSON.stringify({ ...parseState(d), ...bag }),
      stateFresh: true,
      availability: "online",
    };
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
  const [preset, setPreset] = useState<"24" | "custom">("24");
  const [fromInput, setFromInput] = useState(() => toLocalInputValue(new Date(now.getTime() - 24 * 3_600_000)));
  const [toInput, setToInput] = useState(() => toLocalInputValue(now));
  const [metric, setMetric] = useState<"temperature" | "humidity">("temperature");
  const [playing, setPlaying] = useState(false);
  const [speed, setSpeed] = useState("1");
  const [index, setIndex] = useState(0);

  const windowBounds = useMemo(() => {
    if (preset === "24") {
      const to = new Date();
      return { from: new Date(to.getTime() - 24 * 3_600_000), to };
    }
    return clampWindow(new Date(fromInput), new Date(toInput));
  }, [preset, fromInput, toInput]);

  const eventsQ = useQuery({
    queryKey: ["plan-metric-events", windowBounds.from.toISOString(), windowBounds.to.toISOString()],
    queryFn: () => {
      const from = encodeURIComponent(windowBounds.from.toISOString());
      const to = encodeURIComponent(windowBounds.to.toISOString());
      return api<EvolutionEvent[]>(`metrics/events?from=${from}&to=${to}`);
    },
  });

  const events = useMemo(() => sortEventsAscending(eventsQ.data || []), [eventsQ.data]);
  const series = useMemo(() => seriesMap(events), [events]);
  const timestamps = useMemo(
    () => buildMinuteTimestamps(windowBounds.from.getTime(), windowBounds.to.getTime()),
    [windowBounds]
  );
  const chronological = assertChronological(timestamps);

  const climateDeviceIds = useMemo(() => {
    const ids = new Set<string>();
    for (const p of pins) {
      if (/terrasse|extérieur|exterieur/i.test(p.name)) continue;
      ids.add(p.deviceId);
    }
    return ids;
  }, [pins]);

  const scale = useMemo(() => fixedScale(events, metric, climateDeviceIds), [events, metric, climateDeviceIds]);

  // Précalcul des sacs minute (une passe, pas de requête par image).
  const frameBags = useMemo(() => {
    if (!timestamps.length || !chronological) return [] as Map<string, Record<string, number | boolean | string>>[];
    return timestamps.map((at) => bagsAtTime(series, at));
  }, [timestamps, series, chronological]);

  useEffect(() => {
    setIndex(0);
    setPlaying(false);
  }, [events.length, timestamps.length, preset, fromInput, toInput]);

  useEffect(() => {
    if (!playing || timestamps.length < 2) return;
    const ms = SPEEDS.find((s) => s.id === speed)?.ms || 1000;
    const id = window.setInterval(() => {
      setIndex((i) => {
        if (i >= timestamps.length - 1) {
          setPlaying(false);
          return i;
        }
        return i + 1;
      });
    }, ms);
    return () => window.clearInterval(id);
  }, [playing, speed, timestamps.length]);

  const at = timestamps[index] || 0;
  const bags = frameBags[index] || new Map();
  const override = useMemo(() => applyBags(devices, bags), [devices, bags]);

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

  const outdoor = useMemo(() => {
    const terracePin = pins.find((p) => /terrasse|extérieur|exterieur/i.test(p.name));
    const d = override.find((x) => /terrasse|extérieur|exterieur/i.test(x.name) || x.id === terracePin?.deviceId);
    if (!d) return null;
    const t = parseState(d).temperature;
    return typeof t === "number" ? t : null;
  }, [override, pins]);

  const sparse = events.length > 0 && events.length < timestamps.length / 4;

  return (
    <section className="grid gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <strong className="mr-1">Évolution</strong>
        <Seg
          value={preset}
          onChange={(id) => setPreset(id as "24" | "custom")}
          options={[
            { id: "24", label: "24 h" },
            { id: "custom", label: "Fenêtre" },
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

      {preset === "custom" ? (
        <div className="flex flex-wrap gap-3 items-end">
          <Field label="Début (dans les 24 h)">
            <Input type="datetime-local" value={fromInput} onChange={(e) => setFromInput(e.target.value)} />
          </Field>
          <Field label="Fin">
            <Input type="datetime-local" value={toInput} onChange={(e) => setToInput(e.target.value)} />
          </Field>
        </div>
      ) : null}

      <div className="flex flex-wrap items-center gap-2">
        <Btn onClick={() => setPlaying((p) => !p)} disabled={timestamps.length < 2 || !chronological}>
          {playing ? "Pause" : "Lecture"}
        </Btn>
        <Seg value={speed} onChange={setSpeed} options={SPEEDS.map((s) => ({ id: s.id, label: s.label }))} />
        <Muted>
          {labelExact(at)}
          {outdoor != null ? ` · Ext. ${outdoor.toLocaleString("fr-FR")} °C` : ""}
          {heaterOn ? " · Chauffage d’appoint allumé" : ""}
          {openContacts.length ? ` · ${openContacts.length} ouverture(s)` : ""}
          {presencePins.length ? ` · Présence` : ""}
        </Muted>
      </div>

      {eventsQ.isLoading ? (
        <Muted>Chargement de l’historique…</Muted>
      ) : !chronological || timestamps.length < 2 ? (
        <Muted>Fenêtre trop courte pour animer (il faut au moins deux minutes).</Muted>
      ) : (
        <>
          <input
            type="range"
            min={0}
            max={timestamps.length - 1}
            value={index}
            onChange={(e) => {
              setPlaying(false);
              setIndex(Number(e.target.value));
            }}
            className="w-full"
            aria-label="Curseur temporel (gauche = début, droite = fin)"
          />
          <div className="flex justify-between text-xs text-[var(--muted)]">
            <span>{labelExact(timestamps[0])}</span>
            <span>
              {index + 1} / {timestamps.length} min
            </span>
            <span>{labelExact(timestamps[timestamps.length - 1])}</span>
          </div>
          {scale ? (
            <Muted>
              Échelle fixe sur la période · {scale.low.toLocaleString("fr-FR")}
              {metric === "humidity" ? " %" : " °C"} → {scale.high.toLocaleString("fr-FR")}
              {metric === "humidity" ? " %" : " °C"}
            </Muted>
          ) : null}
          {sparse ? (
            <Muted>
              Les capteurs n’envoient pas une mesure chaque minute : les valeurs entre deux points sont estimées en
              ligne droite.
            </Muted>
          ) : null}
          <ThermalPlan
            rooms={rooms}
            pins={pins}
            devices={devices}
            devicesOverride={override}
            metric={metric}
            presencePins={presencePins}
            highlightHeaters={heaterOn}
            interiorDoors={interiorDoors}
            scaleRange={scale || undefined}
          />
        </>
      )}
      <p className="m-0 text-xs text-[var(--muted)] leading-relaxed">
        Lecture minute par minute (max. 24 h), du plus ancien au plus récent. Une seule charge d’historique, puis
        interpolation locale. L’échelle de couleurs reste fixe pendant toute la période.
      </p>
    </section>
  );
}
