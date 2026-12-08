import type { Capability, ConfigItem, Device } from "./api";
import { parseState } from "./api";
import { formatTemperatureC } from "./formatTemperature";

const propertyLabels: Record<string, string> = {
  fading_time: "Délai d’absence",
  detection_distance: "Distance",
  detection_range: "Distance",
  motion_detection_sensitivity: "Sensibilité mouvement",
  static_detection_sensitivity: "Sensibilité présence",
  motion_sensitivity: "Sensibilité mouvement",
  sensitivity: "Sensibilité",
  indicator: "Voyant",
  led_indicator: "Voyant",
  indicator_mode: "Voyant",
  backlight_mode: "Voyant",
  backlight: "Voyant",
  backlight_switch: "Voyant",
  backlight_onoff: "Voyant",
  switch_backlight: "Voyant",
  led_enable: "Voyant",
  led_control: "Voyant",
  led_state: "Voyant",
  light_indicator: "Voyant",
  status_led: "Voyant",
  led_mode: "Voyant",
  led_disabled_night: "Voyant la nuit",
  led_in_dark: "Voyant dans le noir",
  led_if_on: "Voyant quand allumée",
  power_outage_indicator: "Voyant après coupure",
  anti_interference: "Anti-interférences",
  power_on_behavior: "Après une coupure",
  power_outage_memory: "Après une coupure",
  temperature: "Température",
  humidity: "Humidité",
  illuminance: "Luminosité",
  occupancy: "Présence",
  presence: "Présence",
  power: "Puissance",
  energy: "Énergie",
  current_summ_delivered: "Index total",
  apparent_power: "Puissance apparente",
  rms_current: "Courant",
};

const propertyOrder = [
  "detection_distance",
  "detection_range",
  "fading_time",
  "motion_detection_sensitivity",
  "motion_sensitivity",
  "static_detection_sensitivity",
  "sensitivity",
  "indicator",
  "led_indicator",
  "indicator_mode",
  "backlight_mode",
  "backlight",
  "backlight_switch",
  "backlight_onoff",
  "switch_backlight",
  "led_enable",
  "led_control",
  "led_state",
  "light_indicator",
  "status_led",
  "led_mode",
  "led_disabled_night",
  "led_in_dark",
  "led_if_on",
  "power_outage_indicator",
  "anti_interference",
];

export const kindAccents: Record<string, string> = {
  light: "#F2C27A",
  sensor: "#3DB8A8",
  cover: "#6B8CAE",
  switch: "#E8A838",
  heater: "#D4784A",
  remote: "#6E6670",
  generic: "#9A7B8C",
};

export const roleLabels: Record<string, string> = {
  light: "Ampoule",
  sensor: "Capteur",
  presence: "Radar de présence",
  plug: "Prise connectée",
  shutter: "Volet électrique",
  thermostat: "Thermostat",
  heater: "Chauffage",
  lock: "Serrure",
  fan: "Ventilateur",
  siren: "Sirène",
  contact: "Contact porte / fenêtre",
  water_leak: "Fuite d’eau",
  smoke: "Fumée / gaz",
  air_quality: "Qualité de l’air",
  remote: "Télécommande",
  other: "Autre",
};

export const roleOptions = [
  ["light", "Ampoule"],
  ["sensor", "Capteur"],
  ["presence", "Radar de présence"],
  ["plug", "Prise connectée"],
  ["shutter", "Volet électrique"],
  ["thermostat", "Thermostat"],
  ["heater", "Chauffage"],
  ["lock", "Serrure"],
  ["fan", "Ventilateur"],
  ["siren", "Sirène"],
  ["contact", "Contact porte / fenêtre"],
  ["water_leak", "Fuite d’eau"],
  ["smoke", "Fumée / gaz"],
  ["air_quality", "Qualité de l’air"],
  ["remote", "Télécommande (masquée)"],
  ["other", "Autre"],
] as const;

export type DeviceKind = "light" | "cover" | "sensor" | "switch" | "remote" | "generic";

export type DeviceProfile = {
  kind: DeviceKind;
  device: Device;
  state: Record<string, unknown>;
  summary: string;
  accent: string;
  canPower?: boolean;
  powerOn?: boolean | null;
  brightnessPct?: number | null;
  colorTempMired?: number | null;
  colorHex?: string | null;
  canBrightness?: boolean;
  canColorTemp?: boolean;
  canColor?: boolean;
  canState?: boolean;
  canPosition?: boolean;
  canTilt?: boolean;
  coverState?: string | null;
  /** % d’ouverture humain (100 = ouvert). Le fil Z2M reste en déploiement de rouleau. */
  position?: number | null;
  rollerPosition?: number | null;
  coverMoving?: "OPENING" | "CLOSING" | null;
  tilt?: number | null;
  stateValues?: string[];
  powerWatts?: number | null;
  temperature?: number | null;
  humidity?: number | null;
  illuminance?: number | null;
  occupancy?: boolean | null;
  writable: Capability[];
  advanced: Capability[];
  hideFromHome?: boolean;
};

export function propertyLabel(property: string) {
  if (propertyLabels[property]) return propertyLabels[property];
  const tier = /^current_tier(\d+)_summ_delivered$/.exec(property);
  if (tier) return "Index tempo " + tier[1];
  return String(property || "").replace(/_/g, " ");
}

export function sortWritable(list: Capability[]) {
  return [...(list || [])].sort((a, b) => {
    const ia = propertyOrder.indexOf(a.property);
    const ib = propertyOrder.indexOf(b.property);
    return (ia < 0 ? 99 : ia) - (ib < 0 ? 99 : ib) || a.property.localeCompare(b.property, "fr");
  });
}

function formatNumber(value: number) {
  return Number.isInteger(value) ? String(value) : value.toFixed(1);
}

export function formatCapabilityValue(property: string, value: unknown, unit?: string | null) {
  if (value == null || value === "") return "—";
  if (property === "fading_time") {
    const s = Number(value);
    if (!Number.isFinite(s)) return String(value);
    if (s >= 60 && s % 60 === 0) return s / 60 + " min";
    if (s >= 60) return Math.floor(s / 60) + " min " + (s % 60) + " s";
    return s + " s";
  }
  if (property === "detection_distance" || property === "detection_range") {
    const n = Number(value);
    return Number.isFinite(n) ? formatNumber(n) + " m" : String(value);
  }
  const n = Number(value);
  if (
    Number.isFinite(n) &&
    (property === "temperature" ||
      property === "local_temperature" ||
      unit === "°C" ||
      unit === "C")
  ) {
    return unit ? `${formatTemperatureC(n)} ${unit}` : formatTemperatureC(n);
  }
  const text = Number.isFinite(n) ? formatNumber(n) : String(value);
  return unit ? text + " " + unit : text;
}

export function capabilityUiRange(capability: Capability, current: unknown) {
  let min = capability.minimum ?? 0;
  let max = capability.maximum ?? 100;
  const step = capability.step ?? 1;
  if (capability.property === "fading_time") {
    const cur = Number(current);
    max = Math.min(max, Math.max(600, Number.isFinite(cur) ? cur : 0));
  }
  return { min, max, step };
}

export function writableSettings(device: Device) {
  const caps = (device.capabilities || []).filter((c) => c.canWrite);
  return sortWritable(caps).filter(
    (c) => propertyOrder.includes(c.property) || c.type === "numeric" || c.type === "binary" || c.type === "enum"
  );
}

export function brightnessToPct(brightness: number) {
  return Math.round((Math.max(0, Math.min(254, brightness)) / 254) * 100);
}

export function pctToBrightness(pct: number) {
  return Math.round((Math.max(0, Math.min(100, pct)) / 100) * 254);
}

export function colorTempLabel(mired: number) {
  if (mired <= 200) return "blanc froid";
  if (mired <= 280) return "blanc neutre";
  if (mired <= 330) return "blanc chaud";
  return "blanc très chaud";
}

function miredToApproxHex(mired: number) {
  const t = (370 - Math.max(153, Math.min(370, mired))) / (370 - 153);
  const r = 255;
  const g = Math.max(0, Math.min(255, Math.round(180 + t * 50)));
  const b = Math.max(0, Math.min(255, Math.round(120 + t * 120)));
  return (
    "#" +
    [r, g, b]
      .map((v) => v.toString(16).padStart(2, "0"))
      .join("")
      .toUpperCase()
  );
}

function extractColorHex(state: Record<string, unknown>) {
  const color = state.color;
  if (!color || typeof color !== "object") return null;
  const c = color as Record<string, unknown>;
  if (typeof c.hex === "string" && /^#[0-9a-fA-F]{6}$/.test(c.hex)) return c.hex.toUpperCase();
  if ("r" in c && "g" in c && "b" in c)
    return (
      "#" +
      [c.r, c.g, c.b]
        .map((v) => Number(v).toString(16).padStart(2, "0"))
        .join("")
        .toUpperCase()
    );
  return null;
}

function inferWritable(state: Record<string, unknown>, role: string | null): Capability[] {
  const inferred: Capability[] = [];
  const add = (property: string, type: string, opts: Partial<Capability> = {}) =>
    inferred.push({
      property,
      type,
      canRead: true,
      canWrite: true,
      minimum: opts.minimum ?? null,
      maximum: opts.maximum ?? null,
      step: opts.step ?? null,
      unit: opts.unit ?? null,
      values: opts.values || [],
    });
  if (role === "shutter" || ["OPEN", "CLOSE"].includes(String(state.state)) || "position" in state) {
    add("state", "enum", { values: ["OPEN", "CLOSE", "STOP"] });
    if ("position" in state || role === "shutter") add("position", "numeric", { minimum: 0, maximum: 100, unit: "%" });
    if ("tilt" in state) add("tilt", "numeric", { minimum: 0, maximum: 100, unit: "%" });
  } else if ("brightness" in state || "color_temp" in state || "color" in state || role === "light") {
    add("state", "binary", { values: ["ON", "OFF"] });
    if ("brightness" in state || role === "light") add("brightness", "numeric", { minimum: 0, maximum: 254 });
    if ("color_temp" in state || role === "light") add("color_temp", "numeric", { minimum: 153, maximum: 370 });
  } else if (role === "plug" || ["ON", "OFF"].includes(String(state.state))) {
    add("state", "binary", { values: ["ON", "OFF"] });
  }
  return inferred;
}

function lightAccent(profile: {
  powerOn?: boolean | null;
  colorHex?: string | null;
  canColorTemp?: boolean;
  colorTempMired?: number | null;
}) {
  if (profile.powerOn === false) return "#5A6470";
  if (profile.colorHex) return profile.colorHex;
  if (profile.canColorTemp && profile.colorTempMired != null) return miredToApproxHex(profile.colorTempMired);
  if (profile.powerOn === true) return "#F2C27A";
  return "#7ADBCB";
}

/** Position Z2M (rouleau) → % d’ouverture humain. */
export function rollerToOpenPercent(roller: number | null | undefined): number | null {
  if (roller == null || !Number.isFinite(roller) || roller < 0 || roller > 100) return null;
  return Math.max(0, Math.min(100, 100 - Math.round(roller)));
}

/** % d’ouverture UI → position rouleau Z2M. */
export function openPercentToRoller(openPercent: number): number {
  const pct = Math.max(0, Math.min(100, Math.round(openPercent)));
  return 100 - pct;
}

function coverStateFromOpen(openPercent: number | null): string | null {
  if (openPercent == null) return null;
  if (openPercent === 100) return "OPEN";
  if (openPercent === 0) return "CLOSE";
  return "PARTIAL";
}

function coverStateLabel(coverState: string | null | undefined): string {
  if (coverState === "OPEN") return "Ouvert";
  if (coverState === "CLOSE") return "Fermé";
  if (coverState === "PARTIAL") return "Partiellement ouvert";
  if (coverState === "OPENING") return "Ouverture en cours";
  if (coverState === "CLOSING") return "Fermeture en cours";
  return coverState || "Volet";
}

type CoverSample = { openPercent: number; seen: number; moving: "OPENING" | "CLOSING" | null; until: number };
const coverSamples = new Map<string, CoverSample>();

function trackCoverMovement(deviceId: string, openPercent: number | null): "OPENING" | "CLOSING" | null {
  const now = Date.now();
  if (openPercent == null) {
    coverSamples.delete(deviceId);
    return null;
  }
  const previous = coverSamples.get(deviceId);
  let moving = previous?.moving ?? null;
  let until = previous?.until ?? 0;
  if (previous && previous.openPercent !== openPercent && now - previous.seen < 20000) {
    moving = openPercent > previous.openPercent ? "OPENING" : "CLOSING";
    until = now + 15000;
  }
  if (now >= until) moving = null;
  coverSamples.set(deviceId, { openPercent, seen: now, moving, until });
  return now < until ? moving : null;
}

export function resolveProfile(device: Device, role: string | null = null, _closureScale = true): DeviceProfile {
  const state = parseState(device);
  if (role === "remote") {
    return {
      kind: "remote",
      device,
      state,
      summary: device.availability === "offline" ? "Hors ligne" : "Télécommande",
      accent: kindAccents.remote,
      writable: [],
      advanced: [],
      hideFromHome: true,
    };
  }
  const caps = (device.capabilities || []).map((c) => ({ ...c }));
  // Capacités Z2M présentes → commandes uniquement wrables déclarées (jamais inventées).
  // Sans caps : n’inférer que si un rôle manuel est déjà posé.
  const writable = caps.length
    ? caps.filter((c) => c.canWrite && c.property !== "action" && c.property !== "click")
    : role
      ? inferWritable(state, role)
      : [];
  const byProperty = Object.fromEntries(writable.map((c) => [c.property, c]));
  const hasWrite = (p: string) => p in byProperty;
  const hasState = (...keys: string[]) => keys.some((k) => k in state);
  const stateValues = byProperty.state?.values || [];

  let looksLight = role === "light";
  if (!role) {
    looksLight =
      hasWrite("brightness") ||
      hasWrite("color_temp") ||
      hasWrite("color") ||
      hasState("brightness", "color_temp", "color") ||
      (hasWrite("state") && ["ON", "OFF"].includes(String(state.state)) && hasState("brightness"));
  }
  let looksCover = role === "shutter";
  if (!role) {
    looksCover =
      hasWrite("position") ||
      hasWrite("tilt") ||
      ["OPEN", "CLOSE"].includes(String(state.state)) ||
      (hasWrite("state") && stateValues.some((v) => ["OPEN", "CLOSE"].includes(v)));
  }
  const looksSensor =
    role === "sensor" || (!role && hasState("temperature", "humidity", "occupancy", "presence", "illuminance"));
  const looksSwitch =
    role === "plug" ||
    (!role &&
      hasWrite("state") &&
      !looksLight &&
      !looksCover &&
      (stateValues.some((v) => ["ON", "OFF"].includes(v)) || ["ON", "OFF"].includes(String(state.state))));

  if (looksLight) {
    const props = new Set(writable.map((c) => c.property));
    const brightness = "brightness" in state ? Number(state.brightness) : null;
    const mired = "color_temp" in state ? Number(state.color_temp) : null;
    const advancedKeys = new Set(["state", "brightness", "color_temp", "color"]);
    const profile: DeviceProfile = {
      kind: "light",
      device,
      state,
      canPower: props.has("state") || "state" in state,
      canBrightness: props.has("brightness") || "brightness" in state,
      canColorTemp: props.has("color_temp") || "color_temp" in state,
      canColor: props.has("color") || "color" in state,
      powerOn: state.state === "ON" ? true : state.state === "OFF" ? false : null,
      brightnessPct: brightness == null || !Number.isFinite(brightness) ? null : brightnessToPct(brightness),
      colorTempMired: mired,
      colorHex: extractColorHex(state),
      advanced: writable.filter((c) => !advancedKeys.has(c.property)),
      writable,
      summary: "",
      accent: "",
    };
    profile.accent = lightAccent(profile);
    const parts: string[] = [];
    if (device.availability === "offline") {
      if (profile.powerOn === true) parts.push("Hors ligne · Allumée");
      else if (profile.powerOn === false) parts.push("Hors ligne · Éteinte");
      else parts.push("Hors ligne");
    } else {
      if (profile.powerOn === true) parts.push("Allumée");
      if (profile.powerOn === false) parts.push("Éteinte");
      if (profile.brightnessPct != null) parts.push(profile.brightnessPct + " %");
      if (profile.colorTempMired != null) parts.push(colorTempLabel(profile.colorTempMired));
      else if (profile.colorHex) parts.push("couleur");
    }
    profile.summary = parts.join(" · ") || "Lumière";
    return profile;
  }

  if (looksCover) {
    const roller = "position" in state && Number.isFinite(Number(state.position)) ? Number(state.position) : null;
    const openPercent = rollerToOpenPercent(roller);
    const moving =
      device.availability === "offline" || device.stateFresh === false
        ? null
        : trackCoverMovement(device.id, openPercent);
    let coverState = coverStateFromOpen(openPercent);
    if (moving) coverState = moving;
    else if (openPercent == null && device.availability !== "offline") coverState = null;
    const parts: string[] = [];
    if (device.availability === "offline") parts.push("Hors ligne");
    parts.push(coverStateLabel(coverState));
    if (openPercent != null) parts.push(openPercent + " %");
    return {
      kind: "cover",
      device,
      state,
      canState: "state" in byProperty || "state" in state,
      canPosition: "position" in byProperty || "position" in state,
      canTilt: "tilt" in byProperty || "tilt" in state,
      coverState,
      position: openPercent,
      rollerPosition: roller,
      coverMoving: moving,
      tilt: "tilt" in state ? Number(state.tilt) : null,
      stateValues: byProperty.state?.values?.length ? byProperty.state.values : ["OPEN", "CLOSE", "STOP"],
      advanced: writable.filter((c) => !["state", "position", "tilt"].includes(c.property)),
      writable,
      accent: kindAccents.cover,
      summary: parts.filter(Boolean).join(" · ") || "Volet",
    };
  }

  if (looksSensor && (!writable.length || !looksSwitch)) {
    const settings = sortWritable(writable);
    const temperature = "temperature" in state ? Number(state.temperature) : null;
    const humidity = "humidity" in state ? Number(state.humidity) : null;
    const illuminance = "illuminance" in state ? Number(state.illuminance) : null;
    const occupancy =
      "occupancy" in state ? Boolean(state.occupancy) : "presence" in state ? Boolean(state.presence) : null;
    const parts: string[] = [];
    if (device.availability === "offline") parts.push("Hors ligne");
    if (temperature != null && Number.isFinite(temperature)) parts.push(formatTemperatureC(temperature) + " °C");
    if (humidity != null && Number.isFinite(humidity)) parts.push(formatNumber(humidity) + " %");
    if (occupancy === true) parts.push("Présence");
    if (occupancy === false) parts.push("Libre");
    if (illuminance != null && Number.isFinite(illuminance)) parts.push(formatNumber(illuminance) + " lx");
    return {
      kind: "sensor",
      device,
      state,
      temperature,
      humidity,
      illuminance,
      occupancy,
      advanced: settings,
      writable: settings,
      accent: kindAccents.sensor,
      summary: parts.join(" · ") || "Capteur",
    };
  }

  if (looksSwitch) {
    const on = state.state === "ON";
    const watts = "power" in state && Number.isFinite(Number(state.power)) ? Number(state.power) : null;
    const parts: string[] = [];
    if (device.availability === "offline") parts.push("Hors ligne");
    else if (state.state === "ON") parts.push("Allumée");
    else if (state.state === "OFF") parts.push("Éteinte");
    else parts.push("Prise");
    if (watts != null) parts.push(formatNumber(watts) + " W");
    return {
      kind: "switch",
      device,
      state,
      powerOn: state.state === "ON" ? true : state.state === "OFF" ? false : null,
      powerWatts: watts,
      stateValues: byProperty.state?.values?.length ? byProperty.state.values : ["ON", "OFF"],
      advanced: writable.filter((c) => c.property !== "state"),
      writable,
      accent: on ? kindAccents.switch : "#5A6470",
      summary: parts.join(" · "),
    };
  }

  const parts: string[] = [];
  if (device.availability === "offline") parts.push("Hors ligne");
  if ("temperature" in state) parts.push(formatTemperatureC(Number(state.temperature)) + " °C");
  if ("humidity" in state) parts.push(formatNumber(Number(state.humidity)) + " %");
  if ("state" in state) parts.push(String(state.state));
  return {
    kind: "generic",
    device,
    state,
    writable,
    advanced: writable,
    accent: role === "heater" ? kindAccents.heater : kindAccents.generic,
    summary: parts.join(" · ") || (writable.length ? writable.length + " contrôle(s)" : "Appareil"),
  };
}

export function deviceSummary(device: Device, role?: string | null) {
  return resolveProfile(device, role || null).summary;
}

export function homeCardToggle(profile: DeviceProfile): { property: string; value: string; label: string } | null {
  if (profile.kind === "light" && profile.canPower) {
    const next = profile.powerOn === true ? "OFF" : "ON";
    return { property: "state", value: next, label: (next === "OFF" ? "Éteindre" : "Allumer") + " " + profile.device.name };
  }
  if (profile.kind === "switch" && (profile.powerOn != null || "state" in profile.state)) {
    const next = profile.powerOn === true ? "OFF" : "ON";
    return { property: "state", value: next, label: (next === "OFF" ? "Éteindre" : "Allumer") + " " + profile.device.name };
  }
  if (profile.kind === "cover" && profile.canState) {
    const values = profile.stateValues || [];
    if (profile.coverMoving || profile.coverState === "OPENING" || profile.coverState === "CLOSING") {
      const stopOk = !values.length || values.includes("STOP");
      if (!stopOk) return null;
      return { property: "state", value: "STOP", label: "Stop " + profile.device.name };
    }
    const openOk = !values.length || values.includes("OPEN");
    const closeOk = !values.length || values.includes("CLOSE");
    if (!openOk || !closeOk) return null;
    const closed = profile.coverState === "CLOSE" || (profile.position != null && profile.position <= 10);
    const next = closed ? "OPEN" : "CLOSE";
    return { property: "state", value: next, label: (next === "CLOSE" ? "Fermer" : "Ouvrir") + " " + profile.device.name };
  }
  return null;
}

export function lightCardBackground(profile: DeviceProfile, offline: boolean) {
  if (profile.kind !== "light" || offline || profile.powerOn === false) return undefined;
  const accent = profile.accent || kindAccents.light;
  const pct = Math.max(0.18, Math.min(1, (profile.brightnessPct ?? 70) / 100));
  const alpha = Math.round(40 + pct * 140);
  const hex = accent.replace("#", "");
  const r = parseInt(hex.slice(0, 2), 16);
  const g = parseInt(hex.slice(2, 4), 16);
  const b = parseInt(hex.slice(4, 6), 16);
  return `linear-gradient(135deg, rgba(${r},${g},${b},${alpha / 255}) 0%, #241922 ${55 + pct * 25}%, #241922 100%)`;
}

export function assignmentFor(configs: ConfigItem[], deviceId: string) {
  return configs.find((c) => c.kind === "assignment" && !c.deleted && c.data.deviceId === deviceId);
}

/** Capteurs / compteurs / prises mesurées pour la page Mesures. */
export const METRIC_KEYS = [
  "temperature",
  "humidity",
  "illuminance",
  "occupancy",
  "presence",
  "power",
  "energy",
  "current_summ_delivered",
  "apparent_power",
  "rms_current",
] as const;

export function metricProperties(device: Device): string[] {
  const state = parseState(device);
  const keys = new Set<string>();
  for (const k of METRIC_KEYS) if (k in state) keys.add(k);
  for (const k of Object.keys(state)) {
    if (/^current_tier\d+_summ_delivered$/.test(k)) keys.add(k);
  }
  const preferred = [...METRIC_KEYS, ...Object.keys(state).filter((k) => /^current_tier\d+_summ_delivered$/.test(k))];
  return preferred.filter((k) => keys.has(k));
}

export function isMetricDevice(device: Device) {
  return metricProperties(device).length > 0;
}

export function metricUnit(property: string) {
  if (property === "temperature") return "°C";
  if (property === "humidity") return "%";
  if (property === "illuminance") return "lx";
  if (property === "power" || property === "apparent_power") return "W";
  if (property === "energy" || property.includes("summ_delivered")) return "kWh";
  if (property === "rms_current") return "A";
  return "";
}

export function glyphFor(kind: DeviceKind) {
  if (kind === "light") return "☀";
  if (kind === "sensor") return "◎";
  if (kind === "cover") return "≡";
  if (kind === "switch") return "⏻";
  if (kind === "remote") return "▤";
  return "•";
}
