import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, parseState, type Device } from "../lib/api";
import { assignmentFor, deviceSummary, resolveProfile, roleOptions, roleLabels } from "../lib/profiles";
import { normalizeProfile, type ApiDeviceProfile } from "../lib/deviceProfile";
import { PowerScheduleEditor } from "./PowerScheduleEditor";
import { FacetControls, MeasureList, UnsupportedList } from "./FacetControls";
import { PlugConsumptionChart } from "./PlugConsumptionChart";
import { Btn, Input, Muted, Select } from "./primitives";

export function DeviceDetail({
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
