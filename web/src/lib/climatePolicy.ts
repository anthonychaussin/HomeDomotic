import type { ConfigItem } from "./api";

const KIND = "climate_policy";

export type ClimateExclusion = {
  deviceId: string;
  properties: ("temperature" | "humidity")[];
  /** ISO instant — historique avant cette date reste utilisable. */
  since: string;
  /** ISO instant — exclusion active tant que at < until (absent = indéfini). */
  until?: string;
  note?: string;
  /** Exclut des alertes Santé (offline…) tout en gardant l’enregistrement DB. */
  hideFromHealth?: boolean;
};

export type ClimatePolicySettings = {
  exclusions: ClimateExclusion[];
};

export function climatePolicyDoc(configs: ConfigItem[]) {
  return configs.find((c) => c.kind === KIND && !c.deleted) || null;
}

export function parseClimatePolicy(configs: ConfigItem[]): ClimatePolicySettings {
  const doc = climatePolicyDoc(configs);
  const data = (doc?.data || {}) as Record<string, unknown>;
  const raw = data.ignoreTemperatureHumidity;
  const exclusions: ClimateExclusion[] = [];
  if (raw && typeof raw === "object" && !Array.isArray(raw)) {
    for (const [deviceId, v] of Object.entries(raw as Record<string, unknown>)) {
      if (!deviceId || !v || typeof v !== "object" || Array.isArray(v)) continue;
      const row = v as Record<string, unknown>;
      const since = typeof row.since === "string" ? row.since : "";
      if (!since) continue;
      const propsRaw = Array.isArray(row.properties) ? row.properties : ["temperature", "humidity"];
      const properties = propsRaw.filter((p): p is "temperature" | "humidity" => p === "temperature" || p === "humidity");
      exclusions.push({
        deviceId,
        properties: properties.length ? properties : ["temperature", "humidity"],
        since,
        until: typeof row.until === "string" ? row.until : undefined,
        note: typeof row.note === "string" ? row.note : undefined,
        hideFromHealth: row.hideFromHealth === true,
      });
    }
  }
  return { exclusions };
}

export function serializeClimatePolicy(settings: ClimatePolicySettings) {
  const ignoreTemperatureHumidity: Record<
    string,
    { since: string; until?: string; properties: string[]; note?: string; hideFromHealth?: boolean }
  > = {};
  for (const ex of settings.exclusions) {
    ignoreTemperatureHumidity[ex.deviceId] = {
      since: ex.since,
      properties: [...ex.properties],
      ...(ex.until ? { until: ex.until } : {}),
      ...(ex.note ? { note: ex.note } : {}),
      ...(ex.hideFromHealth ? { hideFromHealth: true } : {}),
    };
  }
  return { ignoreTemperatureHumidity };
}

export function ignoresClimate(
  settings: ClimatePolicySettings,
  deviceId: string,
  property: "temperature" | "humidity" | string,
  at: Date | number | string = Date.now()
): boolean {
  if (property !== "temperature" && property !== "humidity") return false;
  const t = typeof at === "number" ? at : new Date(at).getTime();
  if (!Number.isFinite(t)) return false;
  for (const ex of settings.exclusions) {
    if (ex.deviceId !== deviceId) continue;
    if (!ex.properties.includes(property as "temperature" | "humidity")) continue;
    const since = new Date(ex.since).getTime();
    if (!Number.isFinite(since) || t < since) continue;
    if (ex.until) {
      const until = new Date(ex.until).getTime();
      if (Number.isFinite(until) && t >= until) continue;
    }
    return true;
  }
  return false;
}

export function climateCutoffLabel(settings: ClimatePolicySettings, deviceId: string): string | null {
  const ex = settings.exclusions.find((e) => e.deviceId === deviceId);
  if (!ex) return null;
  try {
    return new Date(ex.since).toLocaleString("fr-FR", {
      timeZone: "Europe/Berlin",
      day: "numeric",
      month: "short",
      year: "numeric",
      hour: "2-digit",
      minute: "2-digit",
    });
  } catch {
    return ex.since;
  }
}
