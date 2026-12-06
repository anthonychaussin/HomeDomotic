import { parseState, type ConfigItem, type Device } from "./api";
import { INTERIOR_DOORS, type InteriorDoorId } from "./thermalDistance";

export type InteriorDoorState = {
  id: InteriorDoorId;
  /** Intention manuelle (ou forcée). */
  open: boolean;
  /** Capteur contact optionnel. */
  deviceId?: string | null;
  /** Si true, ignore le capteur et garde `open`. */
  force?: boolean;
};

export type ResolvedInteriorDoor = {
  id: InteriorDoorId;
  label: string;
  between: string;
  x: number;
  y: number;
  open: boolean;
  source: "capteur" | "manuel" | "forcé";
  deviceId: string | null;
  force: boolean;
  sensorKnown: boolean;
};

const KIND = "interior_doors";

export function interiorDoorsDoc(configs: ConfigItem[]) {
  return configs.find((c) => c.kind === KIND && !c.deleted) || null;
}

export function parseInteriorDoorStates(configs: ConfigItem[]): Map<InteriorDoorId, InteriorDoorState> {
  const map = new Map<InteriorDoorId, InteriorDoorState>();
  for (const d of INTERIOR_DOORS) {
    map.set(d.id, { id: d.id, open: true, deviceId: null, force: false });
  }
  const doc = interiorDoorsDoc(configs);
  const doors = (doc?.data.doors as InteriorDoorState[] | undefined) || [];
  for (const row of doors) {
    if (!row || typeof row.id !== "string") continue;
    if (!INTERIOR_DOORS.some((d) => d.id === row.id)) continue;
    map.set(row.id as InteriorDoorId, {
      id: row.id as InteriorDoorId,
      open: row.open !== false,
      deviceId: typeof row.deviceId === "string" && row.deviceId ? row.deviceId : null,
      force: row.force === true,
    });
  }
  return map;
}

/** État effectif pour le calcul thermique + l’affichage. */
export function resolveInteriorDoors(configs: ConfigItem[], devices: Device[]): ResolvedInteriorDoor[] {
  const stored = parseInteriorDoorStates(configs);
  return INTERIOR_DOORS.map((meta) => {
    const row = stored.get(meta.id)!;
    const device = row.deviceId ? devices.find((d) => d.id === row.deviceId) : undefined;
    const contact = device ? parseState(device).contact : undefined;
    const sensorKnown =
      typeof contact === "boolean" && device?.availability !== "offline" && device?.stateFresh !== false;
    // contact true = fermée (convention Z2M / ThermalPlan)
    const sensorOpen = sensorKnown ? contact === false : null;

    let open = row.open !== false;
    let source: ResolvedInteriorDoor["source"] = "manuel";
    if (row.force) {
      open = row.open !== false;
      source = "forcé";
    } else if (sensorOpen != null) {
      open = sensorOpen;
      source = "capteur";
    }

    return {
      ...meta,
      open,
      source,
      deviceId: row.deviceId || null,
      force: row.force === true,
      sensorKnown,
    };
  });
}

export function openDoorIdSet(doors: ResolvedInteriorDoor[]): Set<string> {
  return new Set(doors.filter((d) => d.open).map((d) => d.id));
}

export function serializeInteriorDoors(states: Map<InteriorDoorId, InteriorDoorState>) {
  return {
    doors: INTERIOR_DOORS.map((d) => {
      const row = states.get(d.id)!;
      return {
        id: d.id,
        open: row.open !== false,
        deviceId: row.deviceId || null,
        force: row.force === true,
      };
    }),
  };
}
