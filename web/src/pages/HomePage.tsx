import { useEffect, useMemo, useRef, useState } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { useQueryClient } from "@tanstack/react-query";
import { api, parseState, type Device } from "../lib/api";
import {
  assignmentFor,
  deviceSummary,
  glyphFor,
  homeCardToggle,
  lightCardBackground,
  openPercentToRoller,
  resolveProfile,
  roleLabels,
  roleOptions,
  type DeviceProfile,
} from "../lib/profiles";
import { favoriteIds, favoritesDoc, seedFavoriteIds } from "../lib/favorites";
import { normalizeProfile, type ApiDeviceProfile } from "../lib/deviceProfile";
import { useHomeData } from "../hooks/useHomeData";
import { PowerScheduleEditor } from "../ui/PowerScheduleEditor";
import { FacetControls, MeasureList, UnsupportedList } from "../ui/FacetControls";
import { PlugConsumptionChart } from "../ui/PlugConsumptionChart";
import { Btn, Input, Muted, PageTitle, Select } from "../ui/primitives";
import { useQuery } from "@tanstack/react-query";

export function HomePage() {
  const data = useHomeData();
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();
  const [selectedId, setSelectedId] = useState<string | null>(null);
  const [toast, setToast] = useState("");
  const toastTimer = useRef<number | null>(null);
  const seeding = useRef(false);

  useEffect(() => {
    const focus = searchParams.get("device");
    if (focus) {
      setSelectedId(focus);
      const next = new URLSearchParams(searchParams);
      next.delete("device");
      setSearchParams(next, { replace: true });
    }
  }, [searchParams, setSearchParams]);

  const selected = data.devices.find((d) => d.id === selectedId) || null;
  const fav = favoriteIds(data.configs);
  const favDoc = favoritesDoc(data.configs);

  // Premier lancement : préremplir lumières / volets / prises mesurées (pas « tout »).
  useEffect(() => {
    if (seeding.current || data.loading || !data.devices.length) return;
    if (favDoc) return;
    seeding.current = true;
    const ids = seedFavoriteIds(data.devices, data.configs);
    void api("config", "POST", { kind: "favorites", data: { deviceIds: ids } })
      .then(() => data.refresh())
      .catch(() => {
        seeding.current = false;
      });
  }, [data.loading, data.devices, data.configs, favDoc, data]);

  const roomsMap = useMemo(() => {
    const map = new Map<string, { name: string; devices: Device[]; roomId: string }>();
    for (const room of data.rooms) {
      map.set(room.id, { name: String(room.data.name || "Pièce"), devices: [], roomId: room.id });
    }
    const unassigned: Device[] = [];
    for (const device of data.devices) {
      if (!fav.has(device.id)) continue;
      const asg = assignmentFor(data.configs, device.id);
      const role = String(asg?.data.role || "");
      if (role === "remote") continue;
      const roomId = String(asg?.data.roomId || "");
      if (roomId && map.has(roomId)) map.get(roomId)!.devices.push(device);
      else unassigned.push(device);
    }
    return { map, unassigned };
  }, [data.devices, data.rooms, data.configs, fav]);

  const pinned = useMemo(
    () =>
      data.scenarios
        .filter(
          (a) =>
            a.data.enabled !== false &&
            !String(a.data.name || "").startsWith("[archivé]") &&
            (a.data.trigger as { kind?: string } | undefined)?.kind === "manual.only"
        )
        .slice(0, 8),
    [data.scenarios]
  );

  function flash(msg: string, danger = false) {
    setToast(danger ? "⚠ " + msg : msg);
    if (toastTimer.current) window.clearTimeout(toastTimer.current);
    toastTimer.current = window.setTimeout(() => setToast(""), 2800);
  }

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

  async function send(deviceId: string, property: string, value: unknown, opts?: { optimistic?: boolean }) {
    // Les clients envoient le % d’ouverture ; l’état appareil stocke le rouleau Z2M.
    let wireValue = value;
    let optimisticValue = value;
    if (property === "position" && typeof value === "number") {
      const role = String(assignmentFor(data.configs, deviceId)?.data.role || "");
      const profile = resolveProfile(data.devices.find((d) => d.id === deviceId) || ({ id: deviceId, name: "", state: "{}", availability: "online", updatedAt: "" } as Device), role);
      if (profile.kind === "cover") {
        wireValue = value; // API convertit ouverture → rouleau
        optimisticValue = openPercentToRoller(value);
      }
    }
    if (opts?.optimistic !== false) optimisticState(deviceId, property, optimisticValue);
    try {
      await api("actions", "POST", { deviceId, property, value: wireValue });
      window.setTimeout(() => data.refresh(), 900);
    } catch (e) {
      flash(e instanceof Error ? e.message : "Commande refusée", true);
      data.refresh();
    }
  }

  async function setRoomLights(roomId: string, power: "ON" | "OFF") {
    const room = roomsMap.map.get(roomId);
    if (!room) return;
    const lights = room.devices
      .map((d) => {
        const role = String(assignmentFor(data.configs, d.id)?.data.role || "");
        return resolveProfile(d, role);
      })
      .filter((p) => p.kind === "light" && p.canPower);
    for (const p of lights) await send(p.device.id, "state", power);
    flash(lights.length ? `Commande envoyée à ${lights.length} lumière(s).` : "Aucune lumière dans cette pièce.");
  }

  async function toggleFavorite(deviceId: string) {
    const next = new Set(fav);
    if (next.has(deviceId)) next.delete(deviceId);
    else next.add(deviceId);
    const body = { kind: "favorites", data: { deviceIds: [...next] } };
    try {
      if (favDoc) await api(`config/${favDoc.id}`, "PUT", body);
      else await api("config", "POST", body);
      flash(next.has(deviceId) ? "Ajouté aux favoris" : "Retiré des favoris");
      data.refresh();
    } catch (e) {
      flash(e instanceof Error ? e.message : "Favori refusé", true);
    }
  }

  async function runScenario(id: string, editedAt?: string, name?: string) {
    try {
      const result = await api<{ status?: string }>(`automations/${id}/run`, "POST", {
        requestId: crypto.randomUUID(),
        expectedEditedAt: editedAt,
      });
      const status = result?.status;
      flash(
        status === "waiting"
          ? `« ${name || "Scénario"} » en attente d’un événement.`
          : status === "aborted"
            ? "Scénario interrompu."
            : `« ${name || "Scénario"} » lancé.`
      );
      data.refresh();
    } catch (e) {
      flash(e instanceof Error ? e.message : "Impossible de lancer", true);
    }
  }

  return (
    <div>
      <PageTitle title="Accueil">
        <Muted>
          {data.status?.mqttConnected ? "Maison connectée" : "MQTT hors ligne"} · Favoris
          {toast ? ` · ${toast}` : ""}
        </Muted>
      </PageTitle>
      {data.error ? <p className="text-[var(--danger)]">{(data.error as Error).message}</p> : null}

      {pinned.length ? (
        <section className="mb-6">
          <h2 className="text-xl font-bold mb-3 mt-0">Scénarios</h2>
          <div className="flex flex-wrap gap-2">
            {pinned.map((s) => (
              <Btn key={s.id} variant="ghost" className="min-h-10" onClick={() => runScenario(s.id, s.editedAt, String(s.data.name || ""))}>
                {String(s.data.name || "Scénario")}
              </Btn>
            ))}
          </div>
        </section>
      ) : null}

      {[...roomsMap.map.entries()]
        .filter(([, room]) => room.devices.length > 0)
        .map(([id, room]) => (
          <section key={id} className="mb-6">
            <div className="flex flex-wrap items-center justify-between gap-2 mb-3">
              <h2 className="text-xl font-bold m-0">{room.name}</h2>
              {room.devices.some((d) => resolveProfile(d, String(assignmentFor(data.configs, d.id)?.data.role || "")).kind === "light") ? (
                <Btn variant="ghost" className="min-h-9 text-sm" onClick={() => setRoomLights(id, "OFF")}>
                  Tout éteindre
                </Btn>
              ) : null}
            </div>
            <div className="grid gap-3 grid-cols-[repeat(auto-fill,minmax(min(100%,260px),1fr))]">
              {room.devices.map((d) => {
                const asg = assignmentFor(data.configs, d.id);
                const role = String(asg?.data.role || "");
                const profile = resolveProfile(d, role);
                return (
                  <DeviceCard
                    key={d.id}
                    profile={profile}
                    favorite
                    onOpen={() => setSelectedId(d.id)}
                    onSend={send}
                    onToggleFavorite={() => toggleFavorite(d.id)}
                  />
                );
              })}
            </div>
          </section>
        ))}

      {roomsMap.unassigned.length ? (
        <section className="mb-6">
          <h2 className="text-xl font-bold mb-3">Sans pièce</h2>
          <div className="grid gap-3 grid-cols-[repeat(auto-fill,minmax(min(100%,260px),1fr))]">
            {roomsMap.unassigned.map((d) => {
              const asg = assignmentFor(data.configs, d.id);
              const role = String(asg?.data.role || "");
              const profile = resolveProfile(d, role);
              return (
                <DeviceCard
                  key={d.id}
                  profile={profile}
                  favorite
                  onOpen={() => setSelectedId(d.id)}
                  onSend={send}
                  onToggleFavorite={() => toggleFavorite(d.id)}
                />
              );
            })}
          </div>
        </section>
      ) : null}

      {!fav.size && favDoc ? (
        <section className="mb-6 p-5 rounded-2xl border border-[var(--line)] bg-gradient-to-br from-[var(--surface)] to-[#2b1b28]">
          <h2 className="mt-0 mb-2 text-xl">Aucun favori</h2>
          <Muted>Ajoutez une étoile sur les appareils dans Équipements pour les retrouver ici.</Muted>
          <div className="flex flex-wrap gap-2 mt-4">
            <Link to="/equipements">
              <Btn>Ouvrir Équipements</Btn>
            </Link>
            <Btn
              variant="ghost"
              onClick={async () => {
                const ids = seedFavoriteIds(data.devices, data.configs);
                const body = { kind: "favorites", data: { deviceIds: ids } };
                if (favDoc) await api(`config/${favDoc.id}`, "PUT", body);
                else await api("config", "POST", body);
                flash("Sélection utile ajoutée");
                data.refresh();
              }}
            >
              Remplir une sélection utile
            </Btn>
          </div>
        </section>
      ) : null}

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
            flash={flash}
          />
        </dialog>
      ) : null}
    </div>
  );
}

function DeviceCard({
  profile,
  favorite,
  onOpen,
  onSend,
  onToggleFavorite,
}: {
  profile: DeviceProfile;
  favorite?: boolean;
  onOpen: () => void;
  onSend: (id: string, property: string, value: unknown) => Promise<void>;
  onToggleFavorite?: () => void;
}) {
  const offline = profile.device.availability === "offline";
  const toggle = homeCardToggle(profile);
  const longTimer = useRef<number | null>(null);
  const bg = lightCardBackground(profile, offline);

  function clearLong() {
    if (longTimer.current) {
      window.clearTimeout(longTimer.current);
      longTimer.current = null;
    }
  }

  async function onPrimary() {
    if (toggle && !offline) await onSend(profile.device.id, toggle.property, toggle.value);
    else onOpen();
  }

  return (
    <article
      className={`rounded-[var(--radius)] border border-[var(--line)] p-3 min-w-0 ${offline ? "opacity-75" : ""}`}
      style={{ background: bg || "linear-gradient(to bottom right, var(--surface), #2b1b28)" }}
      onPointerDown={() => {
        clearLong();
        longTimer.current = window.setTimeout(() => {
          longTimer.current = null;
          onOpen();
        }, 520);
      }}
      onPointerUp={clearLong}
      onPointerLeave={clearLong}
      onPointerCancel={clearLong}
    >
      <div className="flex items-center gap-3">
        {onToggleFavorite ? (
          <button
            type="button"
            className="shrink-0 min-w-9 min-h-9 border-0 bg-transparent text-lg text-[#F2C27A]"
            aria-label={favorite ? "Retirer des favoris" : "Ajouter aux favoris"}
            onClick={(e) => {
              e.stopPropagation();
              clearLong();
              onToggleFavorite();
            }}
          >
            {favorite ? "★" : "☆"}
          </button>
        ) : null}
        <button
          type="button"
          className="shrink-0 w-12 h-12 rounded-full border-0 grid place-items-center text-xl text-[#10151E]"
          style={{ background: offline ? "#5A6470" : profile.accent }}
          aria-label={toggle ? toggle.label : "Détail de " + profile.device.name}
          title={toggle ? toggle.label : "Ouvrir le détail"}
          onClick={(e) => {
            e.stopPropagation();
            clearLong();
            if (toggle && !offline) void onSend(profile.device.id, toggle.property, toggle.value);
            else onOpen();
          }}
        >
          {glyphFor(profile.kind)}
        </button>
        <button type="button" className="flex-1 min-w-0 text-left bg-transparent border-0 p-0 text-[var(--text)]" onClick={() => { clearLong(); void onPrimary(); }}>
          <strong className="block text-[1.05rem] truncate">{profile.device.name}</strong>
          <span className={`block text-sm mt-0.5 ${offline ? "text-[var(--danger)]" : "text-[var(--muted)]"}`}>{profile.summary}</span>
        </button>
        <button type="button" className="shrink-0 text-2xl text-[var(--accent)] bg-transparent border-0 px-1" aria-label="Fiche" onClick={() => { clearLong(); onOpen(); }}>
          ›
        </button>
      </div>

    </article>
  );
}

function DeviceDetail({
  device,
  devices,
  assignment,
  assignmentRole,
  favorite,
  onAction,
  onRoleSaved,
  onToggleFavorite,
  flash,
}: {
  device: Device;
  devices: Device[];
  assignment: ReturnType<typeof assignmentFor>;
  assignmentRole: string;
  favorite?: boolean;
  onAction: (id: string, property: string, value: unknown) => Promise<void>;
  onRoleSaved: () => void;
  onToggleFavorite?: () => void;
  flash: (msg: string, danger?: boolean) => void;
}) {
  const cardProfile = resolveProfile(device, assignmentRole || null);
  const needsReview =
    (!assignmentRole && (device.needsReview || cardProfile.kind === "generic")) ||
    (!assignmentRole && device.discoveredTypeId === "unverified");
  const apiProfileQ = useQuery({
    queryKey: ["device-profile", device.id],
    queryFn: async () => normalizeProfile((await api(`devices/${encodeURIComponent(device.id)}/profile`)) as Record<string, unknown>),
  });
  const apiProfile: ApiDeviceProfile | undefined = apiProfileQ.data;
  const state = (apiProfile?.state as Record<string, unknown>) || parseState(device);
  const typeId = apiProfile?.typeId || device.discoveredTypeId || cardProfile.kind;
  const statsQ = useQuery({
    queryKey: ["device-stats", device.id],
    queryFn: () => api<Record<string, { label?: string }>>(`devices/${encodeURIComponent(device.id)}/stats`),
    enabled: typeId === "light" || typeId === "switch",
  });
  const send = (property: string, value: unknown) => onAction(device.id, property, value);
  // Luminosité : l’API expose 0–100 ; la commande Z2M attend 0–254
  const sendFacet = (property: string, value: unknown) => {
    if (property === "brightness" && typeof value === "number" && value <= 100)
      return send(property, Math.round((Math.max(0, Math.min(100, value)) / 100) * 254));
    return send(property, value);
  };

  return (
    <div className="px-5 pb-5">
      <div className="flex items-start justify-between gap-2">
        <h3 className="mt-0 mb-1 text-xl">{device.name}</h3>
        {onToggleFavorite ? (
          <Btn variant="ghost" className="min-h-10 px-3" onClick={onToggleFavorite}>
            {favorite ? "★ Favori" : "☆ Favori"}
          </Btn>
        ) : null}
      </div>
      <Muted>
        {assignmentRole
          ? roleLabels[assignmentRole] || assignmentRole
          : apiProfile?.typeLabel ||
            (device.needsReview || device.discoveredTypeId === "unverified" ? "À vérifier" : "Appareil")}{" "}
        · {apiProfile?.summary || deviceSummary(device, assignmentRole)}
      </Muted>
      {needsReview ? (
        <p className="mt-2 mb-0 text-sm text-[var(--accent)]">Type détecté ambigu — choisissez le bon type ci-dessous.</p>
      ) : null}
      <label className="block mt-3 text-sm">
        Type d’appareil
        <Select
          className="mt-1 w-full"
          value={assignmentRole || ""}
          onChange={async (e) => {
            const role = e.target.value;
            if (!role) return;
            try {
              const roomId = String(assignment?.data.roomId || "");
              const data: Record<string, unknown> = { ...(assignment?.data || {}), deviceId: device.id, role };
              if (roomId) data.roomId = roomId;
              else delete data.roomId;
              if (assignment?.id) await api(`config/${assignment.id}`, "PUT", { kind: "assignment", data });
              else await api("config", "POST", { kind: "assignment", data });
              flash(role === "remote" ? "Appareil masqué de l’accueil." : "Type enregistré.");
              onRoleSaved();
            } catch (err) {
              flash(err instanceof Error ? err.message : "Enregistrement refusé", true);
            }
          }}
        >
          {!assignmentRole ? <option value="">Choisir…</option> : null}
          {roleOptions.map(([value, label]) => (
            <option key={value} value={value}>
              {label}
            </option>
          ))}
        </Select>
      </label>
      {statsQ.data?.on_time_today?.label || statsQ.data?.energy_estimate?.label ? (
        <p className="mt-2 mb-0 text-sm text-[var(--muted)]">
          {[statsQ.data.on_time_today?.label && `Aujourd’hui ${statsQ.data.on_time_today.label}`, statsQ.data.energy_estimate?.label]
            .filter(Boolean)
            .join(" · ")}
        </p>
      ) : null}

      {apiProfileQ.isLoading ? (
        <p className="mt-4 text-sm text-[var(--muted)]">Chargement du profil…</p>
      ) : null}

      {apiProfile?.measures?.length ? (
        <div className="mt-4">
          <h4 className="m-0 mb-2">Mesures</h4>
          <MeasureList facets={apiProfile.measures} state={state} />
        </div>
      ) : null}

      {apiProfile?.controls?.length ? (
        <div className="mt-4">
          <h4 className="m-0 mb-2">Commandes</h4>
          <FacetControls facets={apiProfile.controls.filter((c) => c.write && c.ui !== "schedule")} state={state} onAction={sendFacet} />
        </div>
      ) : null}

      {(typeId === "switch" || assignmentRole === "plug") && (
        <PlugConsumptionChart device={device} devices={devices} />
      )}

      {typeId === "light" || typeId === "switch" ? (
        <PowerScheduleEditor
          deviceId={device.id}
          scheduleId={apiProfile?.scheduleId ?? undefined}
          initial={apiProfile?.schedule as { enabled?: boolean; windows?: { days: number[]; start: string; end: string; enabled: boolean }[] } | undefined}
          onSaved={() => apiProfileQ.refetch()}
        />
      ) : null}

      {apiProfile?.settings?.filter((s) => s.write && s.ui !== "schedule").length ? (
        <div className="mt-5 pt-4 border-t border-[var(--line)]">
          <h4 className="m-0 mb-3">Réglages</h4>
          <FacetControls
            facets={apiProfile.settings.filter((s) => s.write && s.ui !== "schedule")}
            state={state}
            onAction={sendFacet}
          />
        </div>
      ) : null}

      <UnsupportedList items={apiProfile?.unsupportedControls} />
      <RenameForm device={device} />
    </div>
  );
}

function RenameForm({ device }: { device: Device }) {
  const [name, setName] = useState(device.name);
  const [status, setStatus] = useState("");
  return (
    <form
      className="mt-4 pt-3 border-t border-[var(--line)] flex flex-wrap gap-2 items-end"
      onSubmit={async (e) => {
        e.preventDefault();
        try {
          await api(`devices/${encodeURIComponent(device.id)}/name`, "PUT", { name });
          setStatus("Nom enregistré");
        } catch (err) {
          setStatus(err instanceof Error ? err.message : "Erreur");
        }
      }}
    >
      <label className="flex-1 min-w-[160px] text-sm">
        Nom
        <Input value={name} onChange={(e) => setName(e.target.value)} />
      </label>
      <Btn type="submit">Renommer</Btn>
      {status ? <Muted>{status}</Muted> : null}
    </form>
  );
}
