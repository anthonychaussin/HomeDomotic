import { useMemo, useState } from "react";
import { Link } from "react-router-dom";
import { useQueryClient } from "@tanstack/react-query";
import { api, parseState, type Device } from "../lib/api";
import { assignmentFor, glyphFor, openPercentToRoller, resolveProfile, roleLabels } from "../lib/profiles";
import { favoriteIds, favoritesDoc, TYPE_FILTERS, typeFilterId } from "../lib/favorites";
import { useHomeData } from "../hooks/useHomeData";
import { DeviceDetail } from "../ui/DeviceDetail";
import { Btn, Input, Muted, PageTitle } from "../ui/primitives";

export function EquipmentsPage() {
  const data = useHomeData();
  const qc = useQueryClient();
  const [filter, setFilter] = useState("all");
  const [q, setQ] = useState("");
  const [msg, setMsg] = useState("");
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const fav = favoriteIds(data.configs);
  const doc = favoritesDoc(data.configs);
  const selected = data.devices.find((d) => d.id === selectedId) || null;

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

  function optimisticState(deviceId: string, property: string, value: unknown) {
    qc.setQueryData<Device[]>(["devices"], (prev) => {
      if (!prev) return prev;
      return prev.map((d) => {
        if (d.id !== deviceId) return d;
        const state = { ...parseState(d), [property]: value };
        return { ...d, state: JSON.stringify(state) };
      });
    });
  }

  async function send(deviceId: string, property: string, value: unknown) {
    let wireValue = value;
    let optimisticValue = value;
    if (property === "position" && typeof value === "number") {
      const role = String(assignmentFor(data.configs, deviceId)?.data.role || "");
      const device = data.devices.find((d) => d.id === deviceId);
      if (device) {
        const profile = resolveProfile(device, role);
        if (profile.kind === "cover") {
          wireValue = value;
          optimisticValue = openPercentToRoller(value);
        }
      }
    }
    optimisticState(deviceId, property, optimisticValue);
    try {
      await api("actions", "POST", { deviceId, property, value: wireValue });
      window.setTimeout(() => data.refresh(), 900);
    } catch (e) {
      setMsg(e instanceof Error ? e.message : "Commande refusée");
      data.refresh();
    }
  }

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

      <label className="block mb-2 text-sm">
        Rechercher
        <Input className="mt-1" value={q} onChange={(e) => setQ(e.target.value)} placeholder="Nom d’un appareil…" />
      </label>

      <div className="flex flex-wrap gap-1.5 mb-4">
        {TYPE_FILTERS.map((f) => {
          const n = counts[f.id] ?? 0;
          if (f.id !== "all" && n === 0) return null;
          return (
            <button
              key={f.id}
              type="button"
              onClick={() => setFilter(f.id)}
              className={`min-h-8 px-2.5 rounded-lg text-xs font-semibold border ${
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
        <section key={section.id} className="mb-4">
          <h2 className="text-base font-bold mt-0 mb-2 text-[var(--muted)]">{section.name}</h2>
          <div className="grid gap-1.5 grid-cols-1 sm:grid-cols-2 xl:grid-cols-3">
            {section.devices.map((d) => {
              const role = String(assignmentFor(data.configs, d.id)?.data.role || "");
              const profile = resolveProfile(d, role);
              const starred = fav.has(d.id);
              const offline = d.availability === "offline";
              const typeLabel = roleLabels[role] || "Appareil";
              return (
                <button
                  key={d.id}
                  type="button"
                  onClick={() => setSelectedId(d.id)}
                  className={`flex items-center gap-2 px-2.5 py-1.5 rounded-xl border border-[var(--line)] text-left text-[var(--text)] cursor-pointer hover:border-[var(--accent)] transition-colors ${
                    offline ? "opacity-70" : ""
                  }`}
                  style={{ background: "linear-gradient(to bottom right, var(--surface), #2b1b28)" }}
                >
                  <span
                    className="shrink-0 w-7 h-7 rounded-full grid place-items-center text-sm text-[#10151E]"
                    style={{ background: offline ? "#5A6470" : profile.accent }}
                    aria-hidden
                  >
                    {glyphFor(profile.kind)}
                  </span>
                  <span className="min-w-0 flex-1">
                    <span className="block text-sm font-semibold truncate leading-tight">{d.name}</span>
                    <span className={`block text-[11px] truncate leading-snug ${offline ? "text-[var(--danger)]" : "text-[var(--muted)]"}`}>
                      {typeLabel}
                      {offline ? " · hors ligne" : profile.summary ? ` · ${profile.summary}` : ""}
                    </span>
                  </span>
                  <span
                    role="button"
                    tabIndex={0}
                    className="shrink-0 min-w-8 min-h-8 grid place-items-center text-base text-[#F2C27A] rounded-lg hover:bg-[#ffffff12]"
                    aria-label={starred ? "Retirer des favoris" : "Ajouter aux favoris"}
                    onClick={(e) => {
                      e.stopPropagation();
                      void toggleFavorite(d.id);
                    }}
                    onKeyDown={(e) => {
                      if (e.key === "Enter" || e.key === " ") {
                        e.preventDefault();
                        e.stopPropagation();
                        void toggleFavorite(d.id);
                      }
                    }}
                  >
                    {starred ? "★" : "☆"}
                  </span>
                </button>
              );
            })}
          </div>
        </section>
      ))}
      {!grouped.length ? <Muted>Aucun équipement pour ce filtre.</Muted> : null}

      {selected ? (
        <dialog
          open
          className="fixed inset-0 z-50 m-auto w-[min(520px,94vw)] max-h-[90vh] overflow-auto rounded-[18px] border border-[var(--line)] bg-gradient-to-br from-[var(--surface)] to-[#2b1b28] text-[var(--text)] p-0 shadow-2xl backdrop:bg-[#0a0508a6]"
        >
          <div className="flex justify-end p-3 pb-0">
            <Btn variant="ghost" onClick={() => setSelectedId(null)}>
              Fermer
            </Btn>
          </div>
          <DeviceDetail
            device={selected}
            devices={data.devices}
            assignment={assignmentFor(data.configs, selected.id)}
            assignmentRole={String(assignmentFor(data.configs, selected.id)?.data.role || "")}
            favorite={fav.has(selected.id)}
            onAction={send}
            onRoleSaved={() => data.refresh()}
            onToggleFavorite={() => toggleFavorite(selected.id)}
            flash={(m, danger) => setMsg(danger ? `⚠ ${m}` : m)}
            configs={data.configs}
          />
        </dialog>
      ) : null}
    </div>
  );
}
