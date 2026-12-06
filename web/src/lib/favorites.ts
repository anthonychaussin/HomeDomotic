import { parseState, type ConfigItem, type Device } from "./api";
import { assignmentFor, resolveProfile } from "./profiles";

/** Document config unique `kind=favorites` partagé web/Android (sync Pi / Supabase). */
export function favoritesDoc(configs: ConfigItem[]) {
  return configs.find((c) => c.kind === "favorites" && !c.deleted) || null;
}

export function favoriteIds(configs: ConfigItem[]): Set<string> {
  const doc = favoritesDoc(configs);
  const ids = (doc?.data.deviceIds as string[] | undefined) || [];
  return new Set(ids.filter((id) => typeof id === "string" && id.length > 0));
}

/** Sélection initiale raisonnable : lumières, volets, prises mesurées (pas capteurs/Linky/portes). */
export function seedFavoriteIds(devices: Device[], configs: ConfigItem[]): string[] {
  const ids: string[] = [];
  for (const d of devices) {
    const role = String(assignmentFor(configs, d.id)?.data.role || "");
    if (role === "remote") continue;
    const profile = resolveProfile(d, role || null);
    const state = parseState(d);
    const measuredPlug =
      (profile.kind === "switch" || role === "plug") &&
      (Number.isFinite(Number(state.power)) || Number.isFinite(Number(state.energy)) ||
        d.capabilities?.some((c) => c.property === "power" || c.property === "energy"));
    if (profile.kind === "light" || profile.kind === "cover" || measuredPlug) ids.push(d.id);
  }
  return ids;
}

export function typeFilterId(device: Device, role: string): string {
  const profile = resolveProfile(device, role || null);
  const state = parseState(device);
  if (role === "presence" || "occupancy" in state || "presence" in state) {
    if (!("temperature" in state) || role === "presence") return "presence";
  }
  if (profile.kind === "light") return "light";
  if (profile.kind === "cover" || role === "shutter") return "cover";
  if (profile.kind === "switch" || role === "plug") return "plug";
  if (profile.kind === "sensor" || role === "sensor") return "sensor";
  if ("contact" in state || /porte|fenêtre|fenetre|ouverture/i.test(device.name)) return "opening";
  if (role === "heater") return "thermostat";
  if (/linky|compteur/i.test(device.name) || "apparent_power" in state) return "meter";
  return "other";
}

export const TYPE_FILTERS: { id: string; label: string }[] = [
  { id: "all", label: "Tous" },
  { id: "light", label: "Lumières" },
  { id: "plug", label: "Prises" },
  { id: "cover", label: "Volets" },
  { id: "sensor", label: "Capteurs" },
  { id: "presence", label: "Présence" },
  { id: "opening", label: "Ouvertures" },
  { id: "thermostat", label: "Thermostats" },
  { id: "meter", label: "Compteur" },
  { id: "other", label: "Autres" },
];
