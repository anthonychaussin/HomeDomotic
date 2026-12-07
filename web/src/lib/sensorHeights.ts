import type { ConfigItem, Device } from "./api";
import { parseState } from "./api";

/** Hauteur de référence (m) : pas de correction si h_capteur = h_ref. */
export const DEFAULT_REF_HEIGHT_M = 1.1;
/** Gradient vertical par défaut (°C / m). */
export const DEFAULT_GRADIENT_C_PER_M = 1;

const KIND = "sensor_heights";

export type SensorHeightsSettings = {
  referenceHeightM: number;
  gradientCPerM: number;
  /** Hauteur en mètres par deviceId. */
  heights: Record<string, number>;
};

export function sensorHeightsDoc(configs: ConfigItem[]) {
  return configs.find((c) => c.kind === KIND && !c.deleted) || null;
}

export function parseSensorHeights(configs: ConfigItem[]): SensorHeightsSettings {
  const doc = sensorHeightsDoc(configs);
  const data = (doc?.data || {}) as Record<string, unknown>;
  const ref = Number(data.referenceHeightM);
  const g = Number(data.gradientCPerM);
  const heights: Record<string, number> = {};
  const raw = data.heights;
  if (raw && typeof raw === "object" && !Array.isArray(raw)) {
    for (const [id, v] of Object.entries(raw as Record<string, unknown>)) {
      const h = Number(v);
      if (id && Number.isFinite(h) && h >= 0 && h <= 5) heights[id] = Math.round(h * 100) / 100;
    }
  }
  return {
    referenceHeightM: Number.isFinite(ref) && ref > 0 && ref <= 5 ? ref : DEFAULT_REF_HEIGHT_M,
    gradientCPerM: Number.isFinite(g) && g >= 0 && g <= 10 ? g : DEFAULT_GRADIENT_C_PER_M,
    heights,
  };
}

export function serializeSensorHeights(settings: SensorHeightsSettings) {
  return {
    referenceHeightM: settings.referenceHeightM,
    gradientCPerM: settings.gradientCPerM,
    heights: { ...settings.heights },
  };
}

export function heightFor(settings: SensorHeightsSettings, deviceId: string): number {
  const h = settings.heights[deviceId];
  return Number.isFinite(h) ? Number(h) : DEFAULT_REF_HEIGHT_M;
}

/** Conversion UI (cm) ↔ config (m). */
export function metersToCm(m: number): number {
  return Math.round(m * 100);
}

export function cmToMeters(cm: number): number {
  return Math.round(cm) / 100;
}

/** Capteur extérieur : pas de correction (TH Ext / terrasse). */
export function isOutdoorClimateSensor(device: { id?: string; name?: string }, pinName?: string): boolean {
  const n = `${device.name || ""} ${pinName || ""}`;
  return /terrasse|extérieur|exterieur|\bext\b/i.test(n);
}

/**
 * Point de rosée (°C) — Magnus Tetens, a=17.62, b=243.12.
 * T en °C, RH en % (0–100).
 */
export function dewPointMagnus(tempC: number, rhPercent: number, a = 17.62, b = 243.12): number {
  const rh = Math.max(1e-6, Math.min(100, rhPercent));
  const alpha = Math.log(rh / 100) + (a * tempC) / (b + tempC);
  return (b * alpha) / (a - alpha);
}

/** HR (%) à température Tcorr pour un point de rosée Td donné. */
export function relativeHumidityAt(tempC: number, dewPointC: number, a = 17.62, b = 243.12): number {
  const expTd = Math.exp((a * dewPointC) / (b + dewPointC));
  const expT = Math.exp((a * tempC) / (b + tempC));
  const rh = 100 * (expTd / expT);
  return Math.max(0, Math.min(100, rh));
}

/** T_corr = T + G × (h_ref − h_capteur). */
export function correctTemperature(
  tempC: number,
  heightM: number,
  referenceHeightM = DEFAULT_REF_HEIGHT_M,
  gradientCPerM = DEFAULT_GRADIENT_C_PER_M
): number {
  return tempC + gradientCPerM * (referenceHeightM - heightM);
}

export type CorrectedClimate = {
  temperature?: number;
  humidity?: number;
  rawTemperature?: number;
  rawHumidity?: number;
  corrected: boolean;
};

export function correctClimateReading(
  tempC: number | undefined | null,
  rhPercent: number | undefined | null,
  heightM: number,
  settings: Pick<SensorHeightsSettings, "referenceHeightM" | "gradientCPerM">,
  opts?: {
    outdoor?: boolean;
    /** Offset capteur (°C) appliqué avant correction de hauteur. */
    temperatureOffsetC?: number;
    /** Offset capteur (points de %) appliqué avant correction de hauteur. */
    humidityOffsetPercent?: number;
  }
): CorrectedClimate {
  const rawT = typeof tempC === "number" && Number.isFinite(tempC) ? tempC : undefined;
  const rawH = typeof rhPercent === "number" && Number.isFinite(rhPercent) ? rhPercent : undefined;
  const tOff = opts?.temperatureOffsetC ?? 0;
  const hOff = opts?.humidityOffsetPercent ?? 0;
  const inT = rawT != null ? rawT + tOff : undefined;
  const inH = rawH != null ? Math.max(0, Math.min(100, rawH + hOff)) : undefined;
  if (opts?.outdoor || inT == null) {
    const changed = (rawT != null && Math.abs(tOff) > 1e-9) || (rawH != null && Math.abs(hOff) > 1e-9);
    return {
      temperature: inT ?? rawT,
      humidity: inH ?? rawH,
      rawTemperature: rawT,
      rawHumidity: rawH,
      corrected: changed,
    };
  }
  const tCorr = correctTemperature(inT, heightM, settings.referenceHeightM, settings.gradientCPerM);
  const corrected = Math.abs(tCorr - (rawT ?? tCorr)) > 1e-9 || Math.abs(hOff) > 1e-9;
  let hCorr = inH;
  if (inH != null) {
    const td = dewPointMagnus(inT, inH);
    hCorr = relativeHumidityAt(tCorr, td);
  }
  return {
    temperature: tCorr,
    humidity: hCorr,
    rawTemperature: rawT,
    rawHumidity: rawH,
    corrected,
  };
}

/** Applique offset + correction hauteur sur une copie des devices (état JSON). */
export function applyHeightCorrectionToDevices(
  devices: Device[],
  settings: SensorHeightsSettings,
  pinNames?: Map<string, string>,
  offsets?: Record<string, { temperatureC?: number; humidityPercent?: number }>
): Device[] {
  return devices.map((d) => {
    const outdoor = isOutdoorClimateSensor(d, pinNames?.get(d.id));
    const state = parseState(d);
    const hasT = typeof state.temperature === "number";
    const hasH = typeof state.humidity === "number";
    if (!hasT && !hasH) return d;
    const off = offsets?.[d.id];
    const corr = correctClimateReading(
      hasT ? Number(state.temperature) : null,
      hasH ? Number(state.humidity) : null,
      heightFor(settings, d.id),
      settings,
      {
        outdoor,
        temperatureOffsetC: off?.temperatureC,
        humidityOffsetPercent: off?.humidityPercent,
      }
    );
    if (!corr.corrected) return d;
    const next = { ...state };
    if (corr.temperature != null) next.temperature = corr.temperature;
    if (corr.humidity != null) next.humidity = corr.humidity;
    if (corr.rawTemperature != null) next.rawTemperature = corr.rawTemperature;
    if (corr.rawHumidity != null) next.rawHumidity = corr.rawHumidity;
    return { ...d, state: JSON.stringify(next) };
  });
}
