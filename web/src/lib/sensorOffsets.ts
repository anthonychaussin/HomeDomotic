import type { ConfigItem } from "./api";

const KIND = "sensor_offsets";

export type SensorOffset = {
  temperatureC?: number;
  humidityPercent?: number;
  note?: string;
};

export type SensorOffsetsSettings = {
  offsets: Record<string, SensorOffset>;
};

export function sensorOffsetsDoc(configs: ConfigItem[]) {
  return configs.find((c) => c.kind === KIND && !c.deleted) || null;
}

export function parseSensorOffsets(configs: ConfigItem[]): SensorOffsetsSettings {
  const doc = sensorOffsetsDoc(configs);
  const data = (doc?.data || {}) as Record<string, unknown>;
  const raw = data.offsets;
  const offsets: Record<string, SensorOffset> = {};
  if (raw && typeof raw === "object" && !Array.isArray(raw)) {
    for (const [id, v] of Object.entries(raw as Record<string, unknown>)) {
      if (!id || !v || typeof v !== "object" || Array.isArray(v)) continue;
      const row = v as Record<string, unknown>;
      const temperatureC = typeof row.temperatureC === "number" ? row.temperatureC : undefined;
      const humidityPercent = typeof row.humidityPercent === "number" ? row.humidityPercent : undefined;
      if (temperatureC == null && humidityPercent == null) continue;
      offsets[id] = {
        ...(temperatureC != null ? { temperatureC } : {}),
        ...(humidityPercent != null ? { humidityPercent } : {}),
        ...(typeof row.note === "string" ? { note: row.note } : {}),
      };
    }
  }
  return { offsets };
}

export function serializeSensorOffsets(settings: SensorOffsetsSettings) {
  return { offsets: { ...settings.offsets } };
}

export function offsetFor(settings: SensorOffsetsSettings, deviceId: string): SensorOffset {
  return settings.offsets[deviceId] || {};
}
