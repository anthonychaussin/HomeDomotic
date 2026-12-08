import type { ResolvedInteriorDoor } from "../lib/interiorDoors";
import { openDoorIdSet } from "../lib/interiorDoors";
import {
  applyHeightCorrectionToDevices,
  parseSensorHeights,
  type SensorHeightsSettings,
} from "../lib/sensorHeights";
import { formatTemperatureC } from "../lib/formatTemperature";
import { ignoresClimate, parseClimatePolicy } from "../lib/climatePolicy";
import floorPlan from "../assets/maison.svg";
import { useMemo, useRef, useState } from "react";
import { parseState, type ConfigItem, type Device } from "../lib/api";
import {
  buildOutsideWeightField,
  buildWeightField,
  heatFingerprint,
  renderHeatFromFields,
  type WeightField,
} from "../lib/evolutionHeat";
import { Btn, Muted } from "../ui/primitives";

type Room = { id: string; name: string; points: number[][] };
type Pin = { id: string; deviceId: string; name: string; x: number; y: number };
// Coordinates are just inside each opening in maison.svg. The entrance leads to the landing.
const contactLocations = [
  { id: "0xa4c13827bcfeffff", label: "Porte d’entrée", x: 18.1, y: 34.5, terrace: false },
  { id: "0xa4c13826790effff", label: "Porte-fenêtre séjour 1", x: 65.9, y: 49, terrace: true },
  { id: "0xa4c13827dd39ffff", label: "Porte-fenêtre séjour 2", x: 65.9, y: 60, terrace: true },
  { id: "0xa4c138277c9effff", label: "Fenêtre chambre", x: 72, y: 39.9, terrace: true },
];

function contains(room: Room, x: number, y: number) {
  let inside = false;
  const p = room.points;
  for (let i = 0, j = p.length - 1; i < p.length; j = i++) {
    const [a,b] = p[i], [c,d] = p[j];
    if ((b > y) !== (d > y) && x < (c-a)*(y-b)/(d-b)+a) inside = !inside;
  }
  return inside;
}

const palette = ["#3448bd","#318ed2","#51c5b2","#f3d16b","#de6949","#ae2546"];
function color(t: number, low: number, high: number) {
  const pos = Math.max(0, Math.min(5, 5 * (t - low) / (high - low)));
  const i = Math.floor(pos);
  const a = palette[i], b = palette[Math.min(5,i+1)];
  const channels = [1,3,5].map(k => {
    const start = parseInt(a.slice(k,k+2),16);
    return Math.round(start + (parseInt(b.slice(k,k+2),16)-start)*(pos-i));
  });
  return "rgb("+channels.join(",")+")";
}

export function Heaters() {
  return <g fill="#ffc187" stroke="#38231d" strokeWidth=".2" pointerEvents="none">
    <rect x="75.25" y="6.8" width="1.05" height="4.63" rx=".25"><title>Chauffage chambre</title></rect>
    <rect x="59.85" y="68.55" width="5.1" height="1.05" rx=".25"><title>Chauffage séjour</title></rect>
  </g>;
}

export { contactLocations };

export function ThermalPlan({
  rooms,
  pins,
  devices,
  metric,
  devicesOverride,
  hideLegend: _hideLegend,
  presencePins = [],
  highlightHeaters = false,
  interiorDoors = [],
  onToggleInteriorDoor,
  scaleRange,
  scaleRangeIndoor,
  scaleRangeWithTerrace,
  configs,
  heightSettings: heightSettingsProp,
}: {
  metric: "temperature" | "humidity";
  rooms: Room[];
  pins: Pin[];
  devices: Device[];
  /** États synthétiques (ex. mode Évolution). */
  devicesOverride?: Device[];
  hideLegend?: boolean;
  /** Pastilles présence (mode Évolution). */
  presencePins?: { id: string; x: number; y: number; name: string }[];
  /** Met en évidence les radiateurs d’appoint allumés. */
  highlightHeaters?: boolean;
  /** Portes intérieures (ouverte = échange thermique). */
  interiorDoors?: ResolvedInteriorDoor[];
  onToggleInteriorDoor?: (id: string) => void;
  /** Échelle figée unique (legacy). */
  scaleRange?: { low: number; high: number };
  /** Échelle période hors terrasse (Évolution). */
  scaleRangeIndoor?: { low: number; high: number };
  /** Échelle période avec terrasse (Évolution). */
  scaleRangeWithTerrace?: { low: number; high: number };
  configs?: ConfigItem[];
  heightSettings?: SensorHeightsSettings;
}) {
  void _hideLegend;
  const heightSettings = heightSettingsProp || (configs ? parseSensorHeights(configs) : null);
  const climatePolicy = useMemo(() => (configs ? parseClimatePolicy(configs) : { exclusions: [] }), [configs]);
  const pinNames = useMemo(() => new Map(pins.map((p) => [p.deviceId, p.name])), [pins]);
  const rawSource = devicesOverride || devices;
  const source = useMemo(() => {
    if (!heightSettings) return rawSource;
    return applyHeightCorrectionToDevices(rawSource, heightSettings, pinNames);
  }, [rawSource, heightSettings, pinNames]);
  const humidity = metric === "humidity";
  const unit = humidity ? "%" : "°C";
  const openDoors = useMemo(() => openDoorIdSet(interiorDoors), [interiorDoors]);
  const [showTerrace, setShowTerrace] = useState(() => localStorage.getItem("thermal.terrace") !== "hidden");
  const contacts = useMemo(() => contactLocations.map(location => {
    const device = source.find(d => d.id === location.id);
    const value = device && parseState(device).contact;
    const known = typeof value === "boolean" && device?.availability !== "offline" && device?.stateFresh !== false;
    return { ...location, state: known ? (value ? "fermée" : "ouverte") : "inconnue" };
  }), [source]);
  const samples = useMemo(() => pins.flatMap(p => {
    const device = source.find(d => d.id === p.deviceId);
    if (!device) return [];
    if (ignoresClimate(climatePolicy, p.deviceId, metric)) return [];
    const st = parseState(device);
    const t = st[metric];
    if (typeof t !== "number" || !Number.isFinite(t) || (humidity && (t < 0 || t > 100))) return [];
    const room = rooms.find(r => contains(r,p.x,p.y));
    const rawKey = metric === "humidity" ? "rawHumidity" : "rawTemperature";
    const raw = st[rawKey];
    return [{
      ...p,
      t,
      raw: typeof raw === "number" ? raw : undefined,
      room,
      label: p.name === "Capteur Salon" ? "Cuisine · Capteur Salon" : p.name,
    }];
  }),[pins,source,rooms,metric,humidity,climatePolicy]);
  const indoor = useMemo(() => samples.filter(s => s.room && s.room.name !== "Terrasse"), [samples]);
  const outside = samples.find(s => s.room?.name === "Terrasse");
  const values = indoor.map(s => s.t);
  if (showTerrace && outside) values.push(outside.t);
  const liveLow = values.length ? Math.floor(Math.min(...values)) : 0;
  const liveHigh = Math.max(liveLow + 1, Math.ceil(Math.max(...values, liveLow + 1)));
  const periodScale =
    showTerrace && scaleRangeWithTerrace
      ? scaleRangeWithTerrace
      : scaleRangeIndoor || scaleRange || null;
  const low = periodScale ? periodScale.low : liveLow;
  const high = periodScale ? Math.max(periodScale.high, periodScale.low + 1) : liveHigh;
  // Cache des champs 1/d² : recalcul IDW géométrique seulement si portes / positions changent.
  const weightCache = useRef<{
    doorKey: string;
    pinFields: Map<string, WeightField>;
    outsideByContacts: Map<string, WeightField | null>;
  }>({ doorKey: "", pinFields: new Map(), outsideByContacts: new Map() });
  const heatImageCache = useRef<Map<string, { image: string; grid: Float64Array; width: number }>>(new Map());

  const heat = useMemo(() => {
    if (!indoor.length) return null;
    const openContactIds = contacts.filter((c) => c.terrace && c.state === "ouverte").map((c) => c.id);
    const fp = heatFingerprint(
      indoor.map((s) => s.t),
      showTerrace && outside ? outside.t : null,
      openContactIds,
      low,
      high,
      metric
    );
    const cachedImg = heatImageCache.current.get(fp);
    if (cachedImg) return cachedImg;

    const doorKey = [...openDoors].sort().join(",");
    if (weightCache.current.doorKey !== doorKey) {
      weightCache.current = { doorKey, pinFields: new Map(), outsideByContacts: new Map() };
      heatImageCache.current.clear();
    }
    const fields: WeightField[] = [];
    const temps: number[] = [];
    for (const s of indoor) {
      let field = weightCache.current.pinFields.get(s.deviceId);
      if (!field) {
        field = buildWeightField(s, openDoors);
        weightCache.current.pinFields.set(s.deviceId, field);
      }
      fields.push(field);
      temps.push(s.t);
    }
    if (showTerrace && outside && openContactIds.length) {
      const cKey = openContactIds.slice().sort().join(",");
      let outField = weightCache.current.outsideByContacts.get(cKey);
      if (outField === undefined) {
        outField = buildOutsideWeightField(
          outside,
          contacts.filter((c) => c.terrace && c.state === "ouverte"),
          openDoors
        );
        weightCache.current.outsideByContacts.set(cKey, outField);
      }
      if (outField) {
        fields.push(outField);
        temps.push(outside.t);
      }
    }
    const rendered = renderHeatFromFields(fields, temps, low, high);
    if (!rendered) return null;
    if (heatImageCache.current.size > 64) heatImageCache.current.clear();
    heatImageCache.current.set(fp, rendered);
    return rendered;
  }, [indoor, low, high, outside, contacts, openDoors, showTerrace, metric]);
  const [cursor, setCursor] = useState<{x:number; y:number} | null>(null);
  const sensor = cursor && samples.find(s => Math.hypot(s.x - cursor.x, s.y - cursor.y) <= 1.55);
  const onTerrace = cursor && outside?.room && contains(outside.room, cursor.x, cursor.y);
  const value = sensor ? sensor.t : onTerrace ? (showTerrace ? outside?.t : undefined)
    : cursor && heat ? heat.grid[Math.floor(cursor.y * 4) * heat.width + Math.floor(cursor.x * 4)] : undefined;
  return (
    <section className="grid gap-3 text-[var(--text)]">
      <label className="flex items-center gap-2 text-sm text-[var(--muted)]">
        <input
          type="checkbox"
          checked={showTerrace}
          onChange={(event) => {
            setShowTerrace(event.target.checked);
            localStorage.setItem("thermal.terrace", event.target.checked ? "visible" : "hidden");
          }}
        />{" "}
        Colorer la terrasse
      </label>
      <div className="relative w-full max-w-4xl">
        <svg
          onPointerLeave={() => setCursor(null)}
          onPointerMove={(event) => {
            const matrix = event.currentTarget.getScreenCTM();
            if (matrix) setCursor(new DOMPoint(event.clientX, event.clientY).matrixTransform(matrix.inverse()));
          }}
          viewBox="0 0 100 80.2"
          className="w-full max-w-4xl rounded-xl bg-[#1a1218]"
          aria-label={humidity ? "Carte d’humidité" : "Carte thermique"}
        >
          <image href={floorPlan} width="100" height="80.2" />
          {heat && <image href={heat.image} width="100" height="80.25" opacity=".8" style={{ mixBlendMode: "multiply" }} />}
          {showTerrace && outside && (
            <polygon
              aria-label={humidity ? "Humidité de la terrasse" : "Température de la terrasse"}
              points={outside.room?.points.map((p) => p.join(",")).join(" ")}
              fill={color(outside.t, low, high)}
              opacity=".8"
              style={{ mixBlendMode: "multiply" }}
            />
          )}
          <Heaters />
          {highlightHeaters ? (
            <g fill="none" stroke="#de6949" strokeWidth="0.45" opacity="0.95" pointerEvents="none">
              <rect x="75.05" y="6.6" width="1.45" height="5.05" rx=".35" />
              <rect x="59.65" y="68.35" width="5.5" height="1.45" rx=".35" />
              <title>Chauffage d’appoint allumé</title>
            </g>
          ) : null}
          {interiorDoors.map((door) => (
            <g
              key={`door-${door.id}`}
              style={{ cursor: onToggleInteriorDoor ? "pointer" : "default" }}
              onPointerDown={(e) => {
                e.stopPropagation();
                onToggleInteriorDoor?.(door.id);
              }}
            >
              <title>
                {door.label} · {door.open ? "ouverte" : "fermée"}
                {door.source === "capteur" ? " (capteur)" : door.source === "forcé" ? " (forcé)" : ""}
              </title>
              <rect
                x={door.x - 1.6}
                y={door.y - 1.1}
                width="3.2"
                height="2.2"
                rx="0.45"
                fill={door.open ? "#1a322c" : "#2a1a24"}
                stroke={door.open ? "#7ADBCB" : "#9a6377"}
                strokeWidth="0.3"
              />
              <text
                x={door.x}
                y={door.y + 0.55}
                fontSize="1.35"
                textAnchor="middle"
                fill={door.open ? "#7ADBCB" : "#e8b4c4"}
              >
                {door.open ? "O" : "F"}
              </text>
            </g>
          ))}
          {contacts
            .filter((c) => c.state === "ouverte")
            .map((c) => (
              <g key={`open-${c.id}`} pointerEvents="none">
                <title>
                  {c.label} · ouverte
                </title>
                <circle cx={c.x} cy={c.y} r="1.35" fill="#1a1218" stroke="#F2C27A" strokeWidth="0.35" />
                <text x={c.x} y={c.y + 0.55} fontSize="1.5" textAnchor="middle" fill="#F2C27A">
                  O
                </text>
              </g>
            ))}
          {presencePins.map((p) => (
            <g key={`pres-${p.id}`} pointerEvents="none">
              <title>{p.name} · présence</title>
              <circle cx={p.x} cy={p.y} r="1.2" fill="#7ADBCB" opacity="0.85" />
            </g>
          ))}
          {samples.map((s, i) => (
            <g key={s.id}>
              <title>
                {s.label} · {s.t} {unit}
              </title>
              <circle cx={s.x} cy={s.y} r="1.55" fill="#222" />
              <text x={s.x} y={s.y + 0.58} fontSize="1.7" textAnchor="middle" fill="white">
                {i + 1}
              </text>
            </g>
          ))}
        </svg>
        {cursor && value != null && Number.isFinite(value) && (
          <div
            role="tooltip"
            className="pointer-events-none absolute z-10 rounded-lg bg-[#0a0508] border border-[var(--line)] px-2 py-1 text-sm text-white whitespace-nowrap"
            style={{
              left: cursor.x + "%",
              top: (cursor.y / 80.2) * 100 + "%",
              transform: (cursor.x > 60 ? "translateX(calc(-100% - 10px))" : "translateX(10px)") + " translateY(-100%)",
            }}
          >
            {sensor ? sensor.label : onTerrace ? "Terrasse" : "Estimation"} ·{" "}
            {humidity ? value.toLocaleString("fr-FR", { maximumFractionDigits: 0 }) : formatTemperatureC(value)} {unit}
          </div>
        )}
      </div>
      <div className="max-w-sm">
        <div className="h-2.5 rounded-full" style={{ background: "linear-gradient(to right," + palette.join(",") + ")" }} />
        <div className="flex justify-between text-xs text-[var(--muted)] mt-1">
          {[low, (low + high) / 2, high].map((t) => (
            <span key={t}>
              {humidity ? t.toLocaleString("fr-FR", { maximumFractionDigits: 0 }) : formatTemperatureC(t)} {unit}
            </span>
          ))}
        </div>
      </div>
      {showTerrace && outside && (
        <p className="m-0 text-sm text-[var(--muted)]">
          Terrasse · {humidity ? outside.t.toLocaleString("fr-FR", { maximumFractionDigits: 0 }) : formatTemperatureC(outside.t)} {unit}
        </p>
      )}
      {interiorDoors.length ? (
        <div className="grid gap-2">
          <Muted>Portes intérieures · touchez le plan ou les boutons</Muted>
          <div className="flex flex-wrap gap-2">
            {interiorDoors.map((door) => (
              <Btn
                key={door.id}
                variant={door.open ? "primary" : "ghost"}
                className="min-h-10 text-sm"
                onClick={() => onToggleInteriorDoor?.(door.id)}
                disabled={!onToggleInteriorDoor}
              >
                {door.label} · {door.open ? "ouverte" : "fermée"}
                {door.source === "capteur" ? " · capteur" : door.source === "forcé" ? " · forcé" : ""}
              </Btn>
            ))}
          </div>
        </div>
      ) : null}
      <ul className="m-0 p-0 list-none flex flex-wrap gap-x-4 gap-y-1 text-sm text-[var(--muted)]">
        {contacts.map((c) => (
          <li key={c.id}>
            {c.label} · {c.state}
          </li>
        ))}
      </ul>
      <p className="m-0 text-xs text-[var(--muted)] leading-relaxed">
        Dernières mesures reçues. Le dégradé estime {humidity ? "l’humidité relative intérieure" : "la température intérieure"} selon la
        distance aux sondes : une porte intérieure ouverte laisse la chaleur circuler entre les pièces, une porte fermée les sépare. Une
        ouverture côté terrasse laisse contribuer la sonde extérieure. La porte d’entrée donne sur le palier, sans sonde.
      </p>
      <ol className="m-0 pl-5 text-sm">
        {samples.map((s) => (
          <li key={s.id}>
            {s.label} · {s.room?.name || "Hors contour"} ·{" "}
            {humidity ? s.t.toLocaleString("fr-FR", { maximumFractionDigits: 0 }) : formatTemperatureC(s.t)} {unit}
            {s.raw != null && Math.abs(s.raw - s.t) > 0.05 ? (
              <span className="text-[var(--muted)]">
                {" "}
                (lu{" "}
                {humidity
                  ? s.raw.toLocaleString("fr-FR", { maximumFractionDigits: 0 })
                  : formatTemperatureC(s.raw)}{" "}
                {unit})
              </span>
            ) : null}
          </li>
        ))}
      </ol>
      {!samples.length && <p className="m-0 text-sm text-[var(--muted)]">Aucune mesure positionnée disponible.</p>}
    </section>
  );
}
