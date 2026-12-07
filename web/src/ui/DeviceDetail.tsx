import { useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, parseState, type ConfigItem, type Device } from "../lib/api";
import { assignmentFor, deviceSummary, resolveProfile, roleOptions, roleLabels } from "../lib/profiles";
import { normalizeProfile, type ApiDeviceProfile } from "../lib/deviceProfile";
import {
  cmToMeters,
  correctClimateReading,
  DEFAULT_REF_HEIGHT_M,
  heightFor,
  isOutdoorClimateSensor,
  metersToCm,
  parseSensorHeights,
  sensorHeightsDoc,
  serializeSensorHeights,
} from "../lib/sensorHeights";
import { climateCutoffLabel, ignoresClimate, parseClimatePolicy } from "../lib/climatePolicy";
import { parseSensorOffsets } from "../lib/sensorOffsets";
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
  configs = [],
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
  configs?: ConfigItem[];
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
  // Fusion : snapshot profil + état appareil (optimistic) pour que Voyant / commandes se mettent à jour au clic.
  const state = {
    ...((apiProfile?.state as Record<string, unknown>) || {}),
    ...parseState(device),
  };
  const typeId = apiProfile?.typeId || device.discoveredTypeId || cardProfile.kind;
  const statsQ = useQuery({
    queryKey: ["device-stats", device.id],
    queryFn: () => api<Record<string, { label?: string }>>(`devices/${encodeURIComponent(device.id)}/stats`),
    enabled: typeId === "light" || typeId === "switch",
  });
  const send = (property: string, value: unknown) => onAction(device.id, property, value);
  // Luminosité : l’API expose 0–100 ; la commande Z2M attend 0–254
  const sendFacet = async (property: string, value: unknown) => {
    if (property === "brightness" && typeof value === "number" && value <= 100) {
      await send(property, Math.round((Math.max(0, Math.min(100, value)) / 100) * 254));
    } else {
      await send(property, value);
    }
    void apiProfileQ.refetch();
  };
  const ledSettings = (apiProfile?.settings || []).filter(
    (s) =>
      s.write &&
      s.ui !== "schedule" &&
      /indicator|led|backlight|voyant/i.test(s.property + " " + s.label)
  );
  const otherSettings = (apiProfile?.settings || []).filter(
    (s) => s.write && s.ui !== "schedule" && !ledSettings.includes(s)
  );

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
          <CorrectedClimateHint device={device} configs={configs} state={state} />
        </div>
      ) : null}

      {(typeId === "climate_sensor" ||
        typeId === "sensor" ||
        assignmentRole === "climate_sensor" ||
        assignmentRole === "sensor" ||
        typeof state.temperature === "number") && (
        <SensorHeightField device={device} configs={configs} onSaved={onRoleSaved} flash={flash} />
      )}

      {apiProfile?.controls?.length ? (
        <div className="mt-4">
          <h4 className="m-0 mb-2">Commandes</h4>
          <FacetControls facets={apiProfile.controls.filter((c) => c.write && c.ui !== "schedule")} state={state} onAction={sendFacet} />
        </div>
      ) : null}

      {ledSettings.length ? (
        <div className="mt-4 pt-3 border-t border-[var(--line)]">
          <h4 className="m-0 mb-3">Voyant</h4>
          <FacetControls facets={ledSettings} state={state} onAction={sendFacet} />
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

      {otherSettings.length ? (
        <div className="mt-5 pt-4 border-t border-[var(--line)]">
          <h4 className="m-0 mb-3">Réglages</h4>
          <FacetControls facets={otherSettings} state={state} onAction={sendFacet} />
        </div>
      ) : null}

      <UnsupportedList items={apiProfile?.unsupportedControls} />
      <RenameForm device={device} />
    </div>
  );
}

function CorrectedClimateHint({
  device,
  configs,
  state,
}: {
  device: Device;
  configs: ConfigItem[];
  state: Record<string, unknown>;
}) {
  const climate = parseClimatePolicy(configs);
  const cutoff = climateCutoffLabel(climate, device.id);
  if (cutoff && (ignoresClimate(climate, device.id, "temperature") || ignoresClimate(climate, device.id, "humidity"))) {
    return (
      <p className="mt-2 mb-0 text-xs text-[var(--muted)]">
        Température et humidité de ce capteur ne servent plus à la maison depuis {cutoff}
        (luminosité / présence inchangées). Les relevés d’avant restent dans l’historique.
      </p>
    );
  }
  if (isOutdoorClimateSensor(device)) return null;
  const settings = parseSensorHeights(configs);
  const off = parseSensorOffsets(configs).offsets[device.id];
  const rawT = typeof state.temperature === "number" ? Number(state.temperature) : null;
  const rawH = typeof state.humidity === "number" ? Number(state.humidity) : null;
  if (rawT == null) return null;
  const corr = correctClimateReading(rawT, rawH, heightFor(settings, device.id), settings, {
    temperatureOffsetC: off?.temperatureC,
    humidityOffsetPercent: off?.humidityPercent,
  });
  if (!corr.corrected) return null;
  return (
    <p className="mt-2 mb-0 text-xs text-[var(--muted)]">
      À hauteur de référence&nbsp;: {corr.temperature!.toLocaleString("fr-FR", { maximumFractionDigits: 1 })}&nbsp;°C
      {corr.humidity != null
        ? ` · ${corr.humidity.toLocaleString("fr-FR", { maximumFractionDigits: 0 })}&nbsp;%`
        : ""}
      {" "}
      (lu {rawT.toLocaleString("fr-FR", { maximumFractionDigits: 1 })}&nbsp;°C
      {rawH != null ? ` · ${rawH.toLocaleString("fr-FR", { maximumFractionDigits: 0 })}&nbsp;%` : ""})
    </p>
  );
}

function SensorHeightField({
  device,
  configs,
  onSaved,
  flash,
}: {
  device: Device;
  configs: ConfigItem[];
  onSaved: () => void;
  flash: (msg: string, danger?: boolean) => void;
}) {
  const settings = parseSensorHeights(configs);
  const outdoor = isOutdoorClimateSensor(device);
  const [cm, setCm] = useState(() => String(metersToCm(heightFor(settings, device.id))));
  const [busy, setBusy] = useState(false);
  if (outdoor) {
    return (
      <p className="mt-4 mb-0 text-sm text-[var(--muted)]">
        Capteur extérieur · pas de correction de hauteur.
      </p>
    );
  }
  return (
    <form
      className="mt-4 pt-3 border-t border-[var(--line)] flex flex-wrap gap-2 items-end"
      onSubmit={async (e) => {
        e.preventDefault();
        const n = Number(cm.replace(",", "."));
        if (!Number.isFinite(n) || n < 0 || n > 500) {
          flash("Hauteur entre 0 et 500 cm", true);
          return;
        }
        const next = {
          ...settings,
          heights: { ...settings.heights, [device.id]: cmToMeters(n) },
        };
        const body = { kind: "sensor_heights", data: serializeSensorHeights(next) };
        const doc = sensorHeightsDoc(configs);
        setBusy(true);
        try {
          if (doc) await api(`config/${doc.id}`, "PUT", body);
          else await api("config", "POST", body);
          flash("Hauteur enregistrée");
          onSaved();
        } catch (err) {
          flash(err instanceof Error ? err.message : "Enregistrement refusé", true);
        } finally {
          setBusy(false);
        }
      }}
    >
      <label className="flex-1 min-w-[140px] text-sm">
        Hauteur du capteur (cm)
        <Input
          type="number"
          min={0}
          max={500}
          step={1}
          value={cm}
          onChange={(e) => setCm(e.target.value)}
          disabled={busy}
        />
      </label>
      <Btn type="submit" disabled={busy}>
        Enregistrer
      </Btn>
      <Muted>
        {metersToCm(DEFAULT_REF_HEIGHT_M)}&nbsp;cm = aucune correction
      </Muted>
    </form>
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
