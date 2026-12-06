import { useMemo, useState } from "react";
import { Link } from "react-router-dom";
import { api, type Device } from "../lib/api";
import { assignmentFor, deviceSummary, glyphFor, resolveProfile, roleLabels } from "../lib/profiles";
import { favoriteIds, favoritesDoc, TYPE_FILTERS, typeFilterId } from "../lib/favorites";
import { useHomeData } from "../hooks/useHomeData";
import { Btn, Input, Muted, PageTitle } from "../ui/primitives";

export function EquipmentsPage() {
  const data = useHomeData();
  const [filter, setFilter] = useState("all");
  const [q, setQ] = useState("");
  const [msg, setMsg] = useState("");
  const fav = favoriteIds(data.configs);
  const doc = favoritesDoc(data.configs);

  const roomsByDevice = useMemo(() => {
    const map = new Map<string, string>();
    for (const a of data.assignments) {
      const room = data.rooms.find((r) => r.id === String(a.data.roomId || ""));
      if (room) map.set(String(a.data.deviceId), String(room.data.name || "Pièce"));
    }
    return map;
  }, [data.assignments, data.rooms]);

  const grouped = useMemo(() => {
    const needle = q.trim().toLowerCase();
    const buckets = new Map<string, { name: string; devices: Device[] }>();
    for (const room of data.rooms) {
      buckets.set(room.id, { name: String(room.data.name || "Pièce"), devices: [] });
    }
    const other: Device[] = [];
    for (const device of data.devices) {
      const role = String(assignmentFor(data.configs, device.id)?.data.role || "");
      if (role === "remote") continue;
      if (filter !== "all" && typeFilterId(device, role) !== filter) continue;
      if (needle && !device.name.toLowerCase().includes(needle)) continue;
      const roomId = String(assignmentFor(data.configs, device.id)?.data.roomId || "");
      if (roomId && buckets.has(roomId)) buckets.get(roomId)!.devices.push(device);
      else other.push(device);
    }
    const sections = [...buckets.entries()]
      .filter(([, b]) => b.devices.length)
      .map(([id, b]) => ({ id, ...b }));
    if (other.length) sections.push({ id: "_", name: "Sans pièce", devices: other });
    return sections;
  }, [data.devices, data.rooms, data.configs, filter, q]);

  const counts = useMemo(() => {
    const c: Record<string, number> = { all: 0 };
    for (const f of TYPE_FILTERS) if (f.id !== "all") c[f.id] = 0;
    for (const device of data.devices) {
      const role = String(assignmentFor(data.configs, device.id)?.data.role || "");
      if (role === "remote") continue;
      c.all++;
      const id = typeFilterId(device, role);
      c[id] = (c[id] || 0) + 1;
    }
    return c;
  }, [data.devices, data.configs]);

  async function toggleFavorite(deviceId: string) {
    const next = new Set(fav);
    if (next.has(deviceId)) next.delete(deviceId);
    else next.add(deviceId);
    const body = { kind: "favorites", data: { deviceIds: [...next] } };
    try {
      if (doc) await api(`config/${doc.id}`, "PUT", body);
      else await api("config", "POST", body);
      setMsg(next.has(deviceId) ? "Ajouté aux favoris" : "Retiré des favoris");
      data.refresh();
    } catch (e) {
      setMsg(e instanceof Error ? e.message : "Enregistrement refusé");
    }
  }

  return (
    <div>
      <PageTitle title="Équipements">
        <Muted>
          Tous les appareils · <Link to="/">Accueil (favoris)</Link>
          {msg ? ` · ${msg}` : ""}
        </Muted>
      </PageTitle>

      <label className="block mb-3 text-sm">
        Rechercher
        <Input className="mt-1" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Nom d’un appareil…" />
      </label>

      <div className="flex flex-wrap gap-2 mb-5">
        {TYPE_FILTERS.map((f) => {
          const n = counts[f.id] ?? 0;
          if (f.id !== "all" && n === 0) return null;
          return (
            <button
              key={f.id}
              type="button"
              onClick={() => setFilter(f.id)}
              className={`min-h-9 px-3 rounded-xl text-sm font-semibold border ${
                filter === f.id
                  ? "bg-[#5a2739] text-[#ffe6eb] border-[var(--accent)]"
                  : "bg-transparent text-[var(--muted)] border-[var(--line)] hover:text-[var(--text)]"
              }`}
            >
              {f.label}
              <span className="opacity-70 ml-1">{n}</span>
            </button>
          );
        })}
      </div>

      {grouped.map((section) => (
        <section key={section.id} className="mb-6">
          <h2 className="text-xl font-bold mt-0 mb-3">{section.name}</h2>
          <div className="grid gap-2">
            {section.devices.map((d) => {
              const role = String(assignmentFor(data.configs, d.id)?.data.role || "");
              const profile = resolveProfile(d, role);
              const starred = fav.has(d.id);
              return (
                <div
                  key={d.id}
                  className="flex items-center gap-3 p-3 rounded-2xl border border-[var(--line)] bg-gradient-to-br from-[var(--surface)] to-[#2b1b28]"
                >
                  <span className="text-xl w-8 text-center" aria-hidden>
                    {glyphFor(profile.kind)}
                  </span>
                  <div className="min-w-0 flex-1">
                    <div className="font-semibold truncate">{d.name}</div>
                    <div className="text-sm text-[var(--muted)] truncate">
                      {roleLabels[role] || deviceSummary(d, role)}
                      {roomsByDevice.get(d.id) ? ` · ${roomsByDevice.get(d.id)}` : ""}
                    </div>
                  </div>
                  <Btn variant="ghost" className="min-h-10 px-3" onClick={() => toggleFavorite(d.id)} aria-label={starred ? "Retirer des favoris" : "Ajouter aux favoris"}>
                    {starred ? "★" : "☆"}
                  </Btn>
                </div>
              );
            })}
          </div>
        </section>
      ))}
      {!grouped.length ? <Muted>Aucun équipement pour ce filtre.</Muted> : null}
    </div>
  );
}
