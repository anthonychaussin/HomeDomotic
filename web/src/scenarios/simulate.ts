/** Construit un événement synthétique qui fait correspondre un déclencheur (pour `POST /api/simulate`). */
import type { Json, Step } from "./catalog.ts";

export type SimEvent = { kind: string; payload: { [key: string]: Json }; key: string; at: string };

function opposite(value: Json | undefined): Json {
  if (typeof value === "boolean") return !value;
  if (value === "ON") return "OFF";
  if (value === "OFF") return "ON";
  if (value === "OPEN") return "CLOSE";
  if (value === "CLOSE") return "OPEN";
  if (typeof value === "number") return value + 1;
  return "__avant__";
}

/** Valeurs avant / après qui franchissent la comparaison du déclencheur `device.changed`. */
export function crossing(operator: string, value: Json | undefined): { before: Json; after: Json } {
  if (typeof value === "number") {
    switch (operator) {
      case "lt":
        return { before: value + 1, after: value - 1 };
      case "lte":
        return { before: value + 1, after: value };
      case "gt":
        return { before: value - 1, after: value + 1 };
      case "gte":
        return { before: value - 1, after: value };
    }
  }
  return { before: opposite(value), after: value ?? null };
}

export function buildSimEvent(trigger: Step, at: Date = new Date()): SimEvent {
  const kind = String(trigger.kind || "manual.only");
  const iso = at.toISOString();
  const key = `sim:${at.getTime()}`;
  const payload: { [key: string]: Json } = {};
  switch (kind) {
    case "device.changed": {
      const property = String(trigger.property || "state");
      const { before, after } = crossing(String(trigger.operator || "eq"), trigger.value);
      payload.deviceId = trigger.deviceId ?? "";
      payload.previous = { [property]: before };
      payload.current = { [property]: after };
      break;
    }
    case "return.motion":
      return {
        kind: "device.changed",
        key,
        at: iso,
        payload: { deviceId: trigger.deviceId ?? "", liveOccupancy: true, previous: { occupancy: false }, current: { occupancy: true } },
      };
    case "network.enter":
    case "network.leave":
      payload.networkDeviceId = trigger.networkDeviceId ?? "";
      break;
    case "network.quiet_departure":
      payload.networkDeviceId = trigger.networkDeviceId ?? "";
      payload.missingSince = new Date(at.getTime() - 20 * 60_000).toISOString();
      payload.lastSeen = payload.missingSince;
      break;
    case "clock.at":
      payload.time = trigger.time ?? "12:00";
      payload.profile = trigger.profile === "weekend" ? "weekend" : "weekday";
      break;
    case "sunrise":
    case "sunset":
      payload.offsetMinutes = typeof trigger.offsetMinutes === "number" ? trigger.offsetMinutes : 0;
      break;
    case "light.turned_on":
    case "sensor.lux":
      payload.deviceId = trigger.deviceId ?? "";
      break;
  }
  return { kind, payload, key, at: iso };
}
