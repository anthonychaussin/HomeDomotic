import { useEffect, useMemo, useRef, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, parseState, type ConfigItem, type Device } from "../lib/api";
import { Btn, Muted, Seg } from "../ui/primitives";
import type { ResolvedInteriorDoor } from "../lib/interiorDoors";
import {
  assertChronological,
  bagsAtTime,
  buildMinuteTimestamps,
  HEATER_POWER_W,
  isHeaterActiveByPower,
  seriesMap,
  sortEventsAscending,
  TIMELINE_PROPS,
  type EvolutionEvent,
} from "../lib/evolutionTimeline";
import {
  correctClimateReading,
  heightFor,
  isOutdoorClimateSensor,
  parseSensorHeights,
  type SensorHeightsSettings,
} from "../lib/sensorHeights";
import { ignoresClimate, parseClimatePolicy, type ClimatePolicySettings } from "../lib/climatePolicy";
import { parseSensorOffsets, type SensorOffsetsSettings } from "../lib/sensorOffsets";
import { EVOLUTION_MINUTES_PER_SEC } from "../lib/evolutionHeat";
import { ThermalPlan, contactLocations } from "./ThermalPlan";

type Room = { id: string; name: string; points: number[][] };
type Pin = { id: string; deviceId: string; name: string; x: number; y: number; role?: string };

type EventsPage = {
  events: EvolutionEvent[];
  truncated: string[];
  counts: Record<string, number>;
  complete: boolean;
};

const SPEEDS = [
  { id: "1", label: "×1" },
  { id: "4", label: "×4" },
  { id: "16", label: "×16" },
];

const HOUR_PRESETS = [
  { id: "1", label: "1 h", hours: 1 },
  { id: "3", label: "3 h", hours: 3 },
  { id: "5", label: "5 h", hours: 5 },
  { id: "12", label: "12 h", hours: 12 },
  { id: "24", label: "24 h", hours: 24 },
] as const;

const SEED_MS = 12 * 3_600_000;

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

function applyBags(
  base: Device[],
  bags: Map<string, Record<string, number | boolean | string>>,
  atMs: number,
  climate: ClimatePolicySettings
): Device[] {
  return base.map((d) => {
    const live = parseState(d);
    const cleaned: Record<string, unknown> = { ...live };
    for (const key of TIMELINE_PROPS) delete cleaned[key];
    const bag = bags.get(d.id);
    const merged = bag ? { ...cleaned, ...bag } : cleaned;
    if (ignoresClimate(climate, d.id, "temperature", atMs)) delete merged.temperature;
    if (ignoresClimate(climate, d.id, "humidity", atMs)) delete merged.humidity;
    return {
      ...d,
      state: JSON.stringify(merged),
      stateFresh: true,
      availability: "online",
    };
  });
}

function scaleFromCorrectedBags(
  frameBags: Map<string, Record<string, number | boolean | string>>[],
  timestamps: number[],
  metric: "temperature" | "humidity",
  deviceIds: Set<string>,
  settings: SensorHeightsSettings,
  pinNames: Map<string, string>,
  devices: Device[],
  climate: ClimatePolicySettings,
  offsets: SensorOffsetsSettings["offsets"] = {}
) {
  const vals: number[] = [];
  frameBags.forEach((bags, i) => {
    const at = timestamps[i] ?? Date.now();
    for (const id of deviceIds) {
      if (ignoresClimate(climate, id, metric, at)) continue;
      const bag = bags.get(id);
      if (!bag) continue;
      const device = devices.find((d) => d.id === id);
      const outdoor = isOutdoorClimateSensor(device || { id }, pinNames.get(id));
      const t = typeof bag.temperature === "number" ? bag.temperature : null;
      const h = typeof bag.humidity === "number" ? bag.humidity : null;
      if (metric === "temperature" && t == null) continue;
      if (metric === "humidity" && h == null) continue;
      const off = offsets[id];
      const corr = correctClimateReading(t, h, heightFor(settings, id), settings, {
        outdoor,
        temperatureOffsetC: off?.temperatureC,
        humidityOffsetPercent: off?.humidityPercent,
      });
      const v = metric === "temperature" ? corr.temperature : corr.humidity;
      if (typeof v === "number" && Number.isFinite(v) && !(metric === "humidity" && (v < 0 || v > 100))) vals.push(v);
    }
  });
  if (!vals.length) return null;
  const low = Math.floor(Math.min(...vals));
  const high = Math.max(low + 1, Math.ceil(Math.max(...vals)));
  return { low, high };
}

export function PlanEvolution({
  rooms,
  pins,
  devices,
  interiorDoors = [],
  configs = [],
}: {
  rooms: Room[];
  pins: Pin[];
  devices: Device[];
  interiorDoors?: ResolvedInteriorDoor[];
  configs?: ConfigItem[];
}) {
  const [hoursPreset, setHoursPreset] = useState<(typeof HOUR_PRESETS)[number]["id"]>("3");
  const [metric, setMetric] = useState<"temperature" | "humidity">("temperature");
  const [playing, setPlaying] = useState(false);
  const [speed, setSpeed] = useState("1");
  const [index, setIndex] = useState(0);

  const windowBounds = useMemo(() => {
    const hours = HOUR_PRESETS.find((p) => p.id === hoursPreset)?.hours ?? 3;
    const to = new Date();
    return { from: new Date(to.getTime() - hours * 3_600_000), to };
  }, [hoursPreset]);

  const fetchBounds = useMemo(() => {
    const fetchFrom = new Date(Math.max(windowBounds.from.getTime() - SEED_MS, Date.now() - 36 * 3_600_000));
    return { from: fetchFrom, to: windowBounds.to };
  }, [windowBounds]);

  // Seul usage légitime du power en Évolution : état actif du chauffage d’appoint (>25 W).
  const heaterDeviceIds = useMemo(
    () => devices.filter((d) => /chauffage/i.test(d.name)).map((d) => d.id),
    [devices]
  );

  const eventsQ = useQuery({
    queryKey: [
      "plan-metric-events",
      fetchBounds.from.toISOString(),
      fetchBounds.to.toISOString(),
      heaterDeviceIds.join(","),
    ],
    queryFn: () => {
      const from = encodeURIComponent(fetchBounds.from.toISOString());
      const to = encodeURIComponent(fetchBounds.to.toISOString());
      const powerDevices = encodeURIComponent(heaterDeviceIds.join(","));
      return api<EventsPage>(`metrics/events?from=${from}&to=${to}&powerDevices=${powerDevices}`);
    },
    staleTime: Infinity,
    refetchOnWindowFocus: false,
    refetchOnReconnect: false,
  });

  const page = eventsQ.data;
  const events = useMemo(() => sortEventsAscending(page?.events || []), [page?.events]);
  const windowEvents = useMemo(() => {
    const a = windowBounds.from.getTime();
    const b = windowBounds.to.getTime();
    return events.filter((e) => {
      const t = Date.parse(e.recordedAt);
      return t >= a && t <= b;
    });
  }, [events, windowBounds]);

  const series = useMemo(() => seriesMap(events), [events]);
  const timestamps = useMemo(
    () => buildMinuteTimestamps(windowBounds.from.getTime(), windowBounds.to.getTime()),
    [windowBounds]
  );
  const chronological = assertChronological(timestamps);

  const heightSettings = useMemo(() => parseSensorHeights(configs), [configs]);
  const climatePolicy = useMemo(() => parseClimatePolicy(configs), [configs]);
  const sensorOffsets = useMemo(() => parseSensorOffsets(configs).offsets, [configs]);
  const pinNames = useMemo(() => new Map(pins.map((p) => [p.deviceId, p.name])), [pins]);
  const isOutdoorPin = (p: Pin) => /terrasse|extérieur|exterieur|\bext\b/i.test(p.name);

  const indoorDeviceIds = useMemo(() => {
    const ids = new Set<string>();
    for (const p of pins) {
      if (isOutdoorPin(p)) continue;
      ids.add(p.deviceId);
    }
    return ids;
  }, [pins]);

  const terraceDeviceIds = useMemo(() => {
    const ids = new Set<string>();
    for (const p of pins) {
      if (isOutdoorPin(p)) ids.add(p.deviceId);
    }
    return ids;
  }, [pins]);

  // Précalcul de tous les sacs minute (une fois par charge).
  const frameBags = useMemo(() => {
    if (!timestamps.length || !chronological) return [] as Map<string, Record<string, number | boolean | string>>[];
    return timestamps.map((at) => bagsAtTime(series, at + 59_999));
  }, [timestamps, series, chronological]);

  const scaleIndoor = useMemo(
    () =>
      scaleFromCorrectedBags(
        frameBags,
        timestamps,
        metric,
        indoorDeviceIds,
        heightSettings,
        pinNames,
        devices,
        climatePolicy,
        sensorOffsets
      ),
    [frameBags, timestamps, metric, indoorDeviceIds, heightSettings, pinNames, devices, climatePolicy, sensorOffsets]
  );
  const scaleWithTerrace = useMemo(() => {
    const ids = new Set([...indoorDeviceIds, ...terraceDeviceIds]);
    return scaleFromCorrectedBags(
      frameBags,
      timestamps,
      metric,
      ids,
      heightSettings,
      pinNames,
      devices,
      climatePolicy,
      sensorOffsets
    );
  }, [
    frameBags,
    timestamps,
    metric,
    indoorDeviceIds,
    terraceDeviceIds,
    heightSettings,
    pinNames,
    devices,
    climatePolicy,
    sensorOffsets,
  ]);

  useEffect(() => {
    setIndex(0);
    setPlaying(false);
  }, [events.length, timestamps.length, hoursPreset]);

  // Lecture : requestAnimationFrame + delta réel (x1=1 min/s, x4=4, x16=16).
  const playingRef = useRef(playing);
  const speedRef = useRef(speed);
  const indexRef = useRef(index);
  playingRef.current = playing;
  speedRef.current = speed;
  indexRef.current = index;

  useEffect(() => {
    if (!playing || timestamps.length < 2) return;
    let raf = 0;
    let last = performance.now();
    let acc = 0;
    const tick = (now: number) => {
      const dt = Math.min(0.25, (now - last) / 1000);
      last = now;
      if (!playingRef.current) return;
      const rate = EVOLUTION_MINUTES_PER_SEC[speedRef.current] || 1;
      acc += dt * rate;
      if (acc >= 1) {
        const steps = Math.floor(acc);
        acc -= steps;
        const next = Math.min(timestamps.length - 1, indexRef.current + steps);
        // setState seulement si l’index (donc l’image / l’heure) change.
        if (next !== indexRef.current) {
          indexRef.current = next;
          setIndex(next);
        }
        if (next >= timestamps.length - 1) {
          setPlaying(false);
          return;
        }
      }
      raf = requestAnimationFrame(tick);
    };
    raf = requestAnimationFrame(tick);
    return () => cancelAnimationFrame(raf);
  }, [playing, timestamps.length]);

  const bags = frameBags[index] || new Map();
  const atMs = timestamps[index] ?? Date.now();
  const override = useMemo(() => applyBags(devices, bags, atMs, climatePolicy), [devices, bags, atMs, climatePolicy]);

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
      const live = override.find((x) => x.id === d.id);
      if (!live) return false;
      return isHeaterActiveByPower(parseState(live).power, HEATER_POWER_W);
    });
  }, [devices, override]);

  const outdoor = useMemo(() => {
    const terracePin = pins.find((p) => /terrasse|extérieur|exterieur/i.test(p.name));
    const d = override.find((x) => /terrasse|extérieur|exterieur/i.test(x.name) || x.id === terracePin?.deviceId);
    if (!d) return null;
    const t = parseState(d).temperature;
    return typeof t === "number" ? t : null;
  }, [override, pins]);

  const sparse = windowEvents.length > 0 && windowEvents.length < timestamps.length / 4;
  const scaleLabel = scaleIndoor;
  const at = timestamps[index] || 0;
  const incomplete = page && page.complete === false;
  const counts = page?.counts;

  const climateOk =
    !!counts &&
    (counts.temperature || 0) > 0 &&
    (counts.humidity || 0) > 0 &&
    (counts.contact || 0) >= 0;

  return (
    <section className="grid gap-3">
      <div className="flex flex-wrap items-center gap-2">
        <strong className="mr-1">Évolution</strong>
        <Seg
          value={hoursPreset}
          onChange={(id) => setHoursPreset(id as (typeof HOUR_PRESETS)[number]["id"])}
          options={HOUR_PRESETS.map((p) => ({ id: p.id, label: p.label }))}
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

      <div className="flex flex-wrap items-center gap-2">
        <Btn onClick={() => setPlaying((p) => !p)} disabled={timestamps.length < 2 || !chronological || eventsQ.isLoading}>
          {playing ? "Pause" : "Lecture"}
        </Btn>
        <Seg value={speed} onChange={setSpeed} options={SPEEDS.map((s) => ({ id: s.id, label: s.label }))} />
        <Muted>
          {labelExact(at)}
          {outdoor != null ? ` · Ext. ${outdoor.toLocaleString("fr-FR")} °C` : ""}
          {heaterOn ? " · Chauffage d’appoint allumé" : ""}
          {openContacts.length ? ` · ${openContacts.length} ouverture(s)` : ""}
          {presencePins.length ? ` · Présence` : ""}
          {playing ? ` · ${EVOLUTION_MINUTES_PER_SEC[speed] || 1} min/s` : ""}
        </Muted>
      </div>

      {eventsQ.isLoading ? (
        <Muted>Chargement de toute la période ({HOUR_PRESETS.find((p) => p.id === hoursPreset)?.label})…</Muted>
      ) : eventsQ.isError ? (
        <Muted>Impossible de charger l’historique.</Muted>
      ) : !chronological || timestamps.length < 2 ? (
        <Muted>Fenêtre trop courte pour animer (il faut au moins deux minutes).</Muted>
      ) : (
        <>
          {incomplete ? (
            <Muted>
              Historique tronqué ({(page?.truncated || []).join(", ") || "?"}) — certaines minutes peuvent manquer de
              puissance.
            </Muted>
          ) : counts ? (
            <Muted>
              {climatePolicy.exclusions.length
                ? `T/HR ignorés après bascule pour ${climatePolicy.exclusions.length} capteur(s) · `
                : ""}
              Période chargée · T {counts.temperature || 0} · HR {counts.humidity || 0} · contacts {counts.contact || 0} ·
              puissance chauffage {counts.power || 0}
              {heaterDeviceIds.length ? ` (${heaterDeviceIds.length} prise)` : " (aucune prise)"}
              {!climateOk ? " · lacune T/HR" : ""}
            </Muted>
          ) : null}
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
          {scaleLabel ? (
            <Muted>
              Échelle fixe (pièces) · {scaleLabel.low.toLocaleString("fr-FR")}
              {metric === "humidity" ? " %" : " °C"} → {scaleLabel.high.toLocaleString("fr-FR")}
              {metric === "humidity" ? " %" : " °C"}
              {scaleWithTerrace && scaleWithTerrace.high !== scaleLabel.high ? " · avec terrasse si cochée" : ""}
            </Muted>
          ) : null}
          {sparse ? (
            <Muted>
              Les capteurs n’envoient pas une mesure chaque minute : les valeurs entre deux points sont estimées en ligne
              droite. Les ouvertures suivent le dernier événement connu (pas l’état actuel).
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
            scaleRangeIndoor={scaleIndoor || undefined}
            scaleRangeWithTerrace={scaleWithTerrace || undefined}
            heightSettings={heightSettings}
          />
        </>
      )}
      <p className="m-0 text-xs text-[var(--muted)] leading-relaxed">
        ×1 = 1&nbsp;min/s, ×4 = 4&nbsp;min/s, ×16 = 16&nbsp;min/s. Une seule charge d’historique à la sélection de période,
        puis lecture locale minute par minute. L’échelle hors terrasse reste fixe.
      </p>
    </section>
  );
}
