import { createContext, useContext, useMemo, type ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, parseState, type ConfigItem, type Device } from "../lib/api";
import { normalizeProfile, type ApiDeviceProfile } from "../lib/deviceProfile";
import { useHomeData } from "../hooks/useHomeData";
import type { Catalog, Json } from "./catalog";
import type { Names } from "./sentence";

export type ScenarioEnv = {
  catalog: Catalog;
  devices: Device[];
  rooms: ConfigItem[];
  networks: ConfigItem[];
  /** deviceId → { role, roomId } (affectations). */
  placement: Map<string, { role?: string; roomId?: string }>;
  profiles: Map<string, ApiDeviceProfile>;
  /** Identifiants de séances déjà utilisés dans les scénarios. */
  sessionIds: string[];
  names: Names;
  roomName: (id: string | undefined) => string | undefined;
  deviceState: (id: string) => Record<string, unknown>;
};

const Ctx = createContext<ScenarioEnv | null>(null);

export function useScenarioEnv() {
  const env = useContext(Ctx);
  if (!env) throw new Error("ScenarioEnv manquant");
  return env;
}

export function useCatalog() {
  return useQuery({
    queryKey: ["scenario-steps"],
    queryFn: () => api<Catalog>("scenario-steps"),
    staleTime: Infinity,
  });
}

function collectSessions(value: Json | unknown, out: Set<string>) {
  if (Array.isArray(value)) for (const v of value) collectSessions(v, out);
  else if (value && typeof value === "object")
    for (const [k, v] of Object.entries(value)) {
      if (k === "sessionId" && typeof v === "string" && v) out.add(v);
      else collectSessions(v, out);
    }
}

export function ScenarioEnvProvider({ catalog, children }: { catalog: Catalog; children: ReactNode }) {
  const data = useHomeData();
  const profilesQ = useQuery({
    queryKey: ["device-profiles"],
    queryFn: async () => {
      const list = (await api<Record<string, unknown>[]>("devices/profiles")) || [];
      const map = new Map<string, ApiDeviceProfile>();
      for (const raw of list) {
        const p = normalizeProfile(raw);
        map.set(p.deviceId, p);
      }
      return map;
    },
  });
  const env = useMemo<ScenarioEnv>(() => {
    const placement = new Map<string, { role?: string; roomId?: string }>();
    for (const a of data.assignments)
      placement.set(String(a.data.deviceId), {
        role: typeof a.data.role === "string" ? a.data.role : undefined,
        roomId: typeof a.data.roomId === "string" ? a.data.roomId : undefined,
      });
    const deviceById = new Map(data.devices.map((d) => [d.id, d]));
    const roomById = new Map(data.rooms.map((r) => [r.id, String(r.data.name || "Pièce")]));
    const networkById = new Map(data.networkDevices.map((n) => [n.id, String(n.data.name || "Téléphone")]));
    const sessions = new Set<string>();
    for (const s of data.scenarios) collectSessions(s.data, sessions);
    return {
      catalog,
      devices: data.devices,
      rooms: data.rooms,
      networks: data.networkDevices,
      placement,
      profiles: profilesQ.data || new Map(),
      sessionIds: [...sessions],
      names: {
        device: (id) => deviceById.get(id)?.name,
        room: (id) => roomById.get(id),
        network: (id) => networkById.get(id),
      },
      roomName: (id) => (id ? roomById.get(id) : undefined),
      deviceState: (id) => {
        const d = deviceById.get(id);
        return d ? parseState(d) : {};
      },
    };
  }, [catalog, data.assignments, data.devices, data.rooms, data.networkDevices, data.scenarios, profilesQ.data]);
  return <Ctx.Provider value={env}>{children}</Ctx.Provider>;
}
