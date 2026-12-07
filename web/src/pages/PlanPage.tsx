import { useEffect, useMemo, useRef, useState } from "react";
import { api, parseState, type ConfigItem, type Device } from "../lib/api";
import { roleLabels } from "../lib/profiles";
import { useHomeData } from "../hooks/useHomeData";
import {
  interiorDoorsDoc,
  interiorDoorsNeedMigration,
  parseInteriorDoorStates,
  resolveInteriorDoors,
  serializeInteriorDoors,
} from "../lib/interiorDoors";
import {
  cmToMeters,
  DEFAULT_GRADIENT_C_PER_M,
  DEFAULT_REF_HEIGHT_M,
  heightFor,
  isOutdoorClimateSensor,
  metersToCm,
  parseSensorHeights,
  sensorHeightsDoc,
  serializeSensorHeights,
} from "../lib/sensorHeights";
import {
  climatePolicyDoc,
  parseClimatePolicy,
  serializeClimatePolicy,
  type ClimateExclusion,
} from "../lib/climatePolicy";
import type { InteriorDoorId } from "../lib/thermalDistance";
import { ThermalPlan } from "./ThermalPlan";
import { PlanEvolution } from "./PlanEvolution";
import { Btn, Card, Field, Input, Muted, PageTitle, Seg, Select } from "../ui/primitives";

const roleOptions = Object.entries(roleLabels);

export function PlanPage() {
  const data = useHomeData();
  const svgRef = useRef<SVGSVGElement>(null);
  const [role, setRole] = useState("light");
  const [deviceId, setDeviceId] = useState("");
  const [roomId, setRoomId] = useState("");
  const [placing, setPlacing] = useState(false);
  const [msg, setMsg] = useState("");
  const [draftRoom, setDraftRoom] = useState<{ name: string; points: number[][] } | null>(null);
  const [metric, setMetric] = useState<"temperature" | "humidity">("temperature");
  const [editPlan, setEditPlan] = useState(false);
  const [mode, setMode] = useState<"live" | "evolution">("live");
  const [doorBusy, setDoorBusy] = useState(false);

  const devices = data.devices;
  const selectedDevice = deviceId || devices[0]?.id || "";
  const interiorDoors = useMemo(() => resolveInteriorDoors(data.configs, devices), [data.configs, devices]);
  const contactDevices = useMemo(
    () =>
      devices.filter((d) => {
        const s = parseState(d);
        return typeof s.contact === "boolean" || /porte|fenêtre|fenetre|contact/i.test(d.name);
      }),
    [devices]
  );
  const migratedDoors = useRef(false);

  // Purge entry-living (ouverture permanente) de la config sync si encore présent.
  useEffect(() => {
    if (migratedDoors.current || data.loading || !interiorDoorsNeedMigration(data.configs)) return;
    const existing = interiorDoorsDoc(data.configs);
    if (!existing) return;
    migratedDoors.current = true;
    const states = parseInteriorDoorStates(data.configs);
    const body = { kind: "interior_doors", data: serializeInteriorDoors(states) };
    void api(`config/${existing.id}`, "PUT", body)
      .then(() => data.refresh())
      .catch(() => {
        migratedDoors.current = false;
      });
    // eslint-disable-next-line react-hooks/exhaustive-deps -- migration one-shot
  }, [data.configs, data.loading]);

  const roomPolygons = useMemo(
    () =>
      data.rooms.map((r) => ({
        id: r.id,
        name: String(r.data.name || ""),
        points: (r.data.polygon as number[][]) || [],
      })),
    [data.rooms]
  );

  const pins = useMemo(
    () =>
      data.assignments
        .filter((a) => a.data.x != null && a.data.y != null && a.data.role !== "remote")
        .map((a) => ({
          id: a.id,
          deviceId: String(a.data.deviceId),
          name: devices.find((d) => d.id === a.data.deviceId)?.name || String(a.data.deviceId),
          role: String(a.data.role || "other"),
          x: Number(a.data.x),
          y: Number(a.data.y),
        })),
    [data.assignments, devices]
  );

  function svgPoint(evt: React.PointerEvent) {
    const svg = svgRef.current;
    if (!svg) return null;
    const pt = svg.createSVGPoint();
    pt.x = evt.clientX;
    pt.y = evt.clientY;
    const ctm = svg.getScreenCTM();
    if (!ctm) return null;
    const local = pt.matrixTransform(ctm.inverse());
    return { x: local.x, y: local.y };
  }

  async function placeAt(x: number, y: number) {
    if (!selectedDevice) return;
    setMsg("Enregistrement…");
    try {
      const existing = data.assignments.find((a) => a.data.deviceId === selectedDevice);
      const body = {
        kind: "assignment",
        data: {
          deviceId: selectedDevice,
          role,
          roomId: roomId || existing?.data.roomId || null,
          x,
          y,
        },
      };
      if (existing) await api(`config/${existing.id}`, "PUT", body);
      else await api("config", "POST", body);
      setPlacing(false);
      setMsg("Emplacement enregistré");
      data.refresh();
    } catch (e) {
      setMsg(e instanceof Error ? e.message : "Erreur");
    }
  }

  async function saveRoom() {
    if (!draftRoom || draftRoom.points.length < 3 || !draftRoom.name.trim()) return;
    try {
      await api("config", "POST", { kind: "room", data: { name: draftRoom.name.trim(), polygon: draftRoom.points } });
      setDraftRoom(null);
      setMsg("Pièce créée");
      data.refresh();
    } catch (e) {
      setMsg(e instanceof Error ? e.message : "Erreur");
    }
  }

  async function removeAssignment(id: string) {
    await api(`config/${id}`, "DELETE");
    data.refresh();
  }

  async function saveInteriorDoors(mutator: (states: ReturnType<typeof parseInteriorDoorStates>) => void) {
    const states = parseInteriorDoorStates(data.configs);
    mutator(states);
    const body = { kind: "interior_doors", data: serializeInteriorDoors(states) };
    const existing = interiorDoorsDoc(data.configs);
    setDoorBusy(true);
    setMsg("Enregistrement des portes…");
    try {
      if (existing) await api(`config/${existing.id}`, "PUT", body);
      else await api("config", "POST", body);
      setMsg("Portes enregistrées");
      data.refresh();
    } catch (e) {
      setMsg(e instanceof Error ? e.message : "Erreur");
    } finally {
      setDoorBusy(false);
    }
  }

  function toggleInteriorDoor(id: string) {
    if (doorBusy) return;
    const resolved = interiorDoors.find((d) => d.id === id);
    if (!resolved) return;
    void saveInteriorDoors((states) => {
      const row = states.get(id as InteriorDoorId)!;
      if (resolved.source === "capteur" && !row.force) {
        // Premier clic manuel : forcer l’état inverse du capteur
        row.force = true;
        row.open = !resolved.open;
      } else {
        row.open = !resolved.open;
        if (row.deviceId) row.force = true;
      }
      states.set(id as InteriorDoorId, row);
    });
  }

  function linkInteriorDoor(id: InteriorDoorId, deviceIdValue: string) {
    void saveInteriorDoors((states) => {
      const row = states.get(id)!;
      row.deviceId = deviceIdValue || null;
      row.force = false;
      states.set(id, row);
    });
  }

  function followSensor(id: InteriorDoorId) {
    void saveInteriorDoors((states) => {
      const row = states.get(id)!;
      row.force = false;
      states.set(id, row);
    });
  }

  return (
    <div>
      <PageTitle title="Maison" />
      <Muted>
        {msg ||
          (editPlan
            ? "Mode édition · placez les appareils sur le plan."
            : "Carte thermique en direct · ouvrez « Éditer le plan » pour placer un appareil.")}
      </Muted>

      <div className="mt-3 flex flex-wrap gap-2 items-center">
        {!editPlan ? (
          <>
            <Seg
              value={mode}
              onChange={(id) => setMode(id as "live" | "evolution")}
              options={[
                { id: "live", label: "Maintenant" },
                { id: "evolution", label: "Évolution" },
              ]}
            />
            {mode === "live" ? (
              <Seg
                value={metric}
                onChange={(id) => setMetric(id as "temperature" | "humidity")}
                options={[
                  { id: "temperature", label: "Température" },
                  { id: "humidity", label: "Humidité" },
                ]}
              />
            ) : null}
          </>
        ) : null}
        <Btn
          variant={editPlan ? "primary" : "ghost"}
          onClick={() => {
            setEditPlan((v) => !v);
            setPlacing(false);
          }}
        >
          {editPlan ? "Retour à la carte" : "Éditer le plan"}
        </Btn>
      </div>

      {!editPlan ? (
        <div className="mt-4 grid gap-3">
          <Card className="p-3">
            {mode === "live" ? (
              <ThermalPlan
                rooms={roomPolygons}
                pins={pins}
                devices={devices}
                metric={metric}
                interiorDoors={interiorDoors}
                onToggleInteriorDoor={toggleInteriorDoor}
                configs={data.configs}
              />
            ) : (
              <PlanEvolution
                rooms={roomPolygons}
                pins={pins}
                devices={devices}
                interiorDoors={interiorDoors}
                configs={data.configs}
              />
            )}
          </Card>
          {mode === "live" ? (
            <Card>
              <h3 className="mt-0">Lier un capteur de porte</h3>
              <Muted>Optionnel · si un contact existe, la carte suit le capteur tant que vous ne forcez pas.</Muted>
              <div className="grid gap-3 mt-3">
                {interiorDoors.map((door) => (
                  <div key={door.id} className="grid gap-2 sm:grid-cols-[minmax(0,1fr)_minmax(0,1.2fr)_auto] items-end">
                    <div>
                      <strong className="text-sm">{door.label}</strong>
                      <Muted>
                        {door.between} · {door.open ? "ouverte" : "fermée"}
                        {door.source === "capteur" ? " · capteur" : door.source === "forcé" ? " · forcé" : ""}
                      </Muted>
                    </div>
                    <Field label="Capteur">
                      <Select
                        value={door.deviceId || ""}
                        onChange={(e) => linkInteriorDoor(door.id, e.target.value)}
                        disabled={doorBusy}
                      >
                        <option value="">— Manuel —</option>
                        {contactDevices.map((d) => (
                          <option key={d.id} value={d.id}>
                            {d.name}
                          </option>
                        ))}
                      </Select>
                    </Field>
                    {door.deviceId && door.force ? (
                      <Btn variant="ghost" className="min-h-11" onClick={() => followSensor(door.id)} disabled={doorBusy}>
                        Suivre le capteur
                      </Btn>
                    ) : (
                      <span />
                    )}
                  </div>
                ))}
              </div>
            </Card>
          ) : null}
        </div>
      ) : null}

      {editPlan ? (
        <div className="grid gap-4 mt-4 lg:grid-cols-[minmax(0,1.7fr)_minmax(280px,0.7fr)]">
          <Card className="p-3">
            <svg
              ref={svgRef}
              viewBox="0 0 100 80.2"
              className={`w-full aspect-[100/80.2] bg-[#1d141f] rounded-xl border border-dashed border-[#9a6377] touch-none ${placing || draftRoom ? "cursor-crosshair" : ""}`}
              role="img"
              aria-label="Plan de l’appartement — édition"
              onPointerDown={(e) => {
                const p = svgPoint(e);
                if (!p) return;
                if (draftRoom) {
                  setDraftRoom({ ...draftRoom, points: [...draftRoom.points, [p.x, p.y]] });
                  return;
                }
                if (placing) void placeAt(p.x, p.y);
              }}
            >
              <image href="/apartment-trace.svg" x="0" y="0" width="100" height="80.2" opacity="0.35" />
              {roomPolygons.map((r) => (
                <polygon
                  key={r.id}
                  points={r.points.map((p) => p.join(",")).join(" ")}
                  className="fill-[#c53e5a14] stroke-[#b75269] hover:fill-[#c53e5a30]"
                  strokeWidth={0.22}
                />
              ))}
              {draftRoom?.points.length
                ? draftRoom.points.map((p, i) => <circle key={i} cx={p[0]} cy={p[1]} r={0.7} className="fill-[#ffd480]" />)
                : null}
              {pins.map((pin) => (
                <g key={pin.id} transform={`translate(${pin.x},${pin.y})`}>
                  <circle r={1.4} className="fill-[#ad354c] stroke-[#fff7f8]" strokeWidth={0.28} />
                  <title>{pin.name}</title>
                </g>
              ))}
            </svg>
          </Card>
          <div className="grid gap-3 min-w-0">
            <Card>
              <h3 className="mt-0">Placer un appareil</h3>
              <Field label="Appareil">
                <Select value={selectedDevice} onChange={(e) => setDeviceId(e.target.value)}>
                  {devices.map((d) => (
                    <option key={d.id} value={d.id}>
                      {d.name}
                    </option>
                  ))}
                </Select>
              </Field>
              <Field label="Type">
                <Select value={role} onChange={(e) => setRole(e.target.value)}>
                  {roleOptions.map(([k, v]) => (
                    <option key={k} value={k}>
                      {v}
                    </option>
                  ))}
                </Select>
              </Field>
              <Field label="Pièce (si hors contour)">
                <Select value={roomId} onChange={(e) => setRoomId(e.target.value)}>
                  <option value="">—</option>
                  {data.rooms.map((r) => (
                    <option key={r.id} value={r.id}>
                      {String(r.data.name)}
                    </option>
                  ))}
                </Select>
              </Field>
              <div className="flex flex-wrap gap-2">
                <Btn onClick={() => setPlacing(true)}>{placing ? "Touchez le plan…" : "Choisir l’emplacement"}</Btn>
                {placing ? (
                  <Btn variant="ghost" onClick={() => setPlacing(false)}>
                    Annuler
                  </Btn>
                ) : null}
              </div>
            </Card>
            <Card>
              <h3 className="mt-0">Équipements placés</h3>
              <div className="grid gap-2">
                {pins.map((p) => (
                  <div key={p.id} className="flex justify-between gap-2 items-center text-sm">
                    <span className="min-w-0 break-words">
                      {p.name} · {roleLabels[p.role] || p.role}
                    </span>
                    <Btn variant="danger" className="min-h-9 px-2 text-sm" onClick={() => removeAssignment(p.id)}>
                      Retirer
                    </Btn>
                  </div>
                ))}
                {!pins.length ? <Muted>Aucun placement</Muted> : null}
              </div>
            </Card>
            <SensorHeightsEditor
              configs={data.configs}
              devices={devices}
              pins={pins}
              onChanged={data.refresh}
              setMsg={setMsg}
            />
            <ClimatePolicyEditor
              configs={data.configs}
              devices={devices}
              pins={pins}
              onChanged={data.refresh}
              setMsg={setMsg}
            />
            <Card>
              <h3 className="mt-0">Nouvelle pièce</h3>
              {!draftRoom ? (
                <Btn onClick={() => setDraftRoom({ name: "", points: [] })}>Tracer</Btn>
              ) : (
                <>
                  <Field label="Nom">
                    <Input value={draftRoom.name} onChange={(e) => setDraftRoom({ ...draftRoom, name: e.target.value })} placeholder="Salon" />
                  </Field>
                  <Muted>{draftRoom.points.length} points (min. 3)</Muted>
                  <div className="flex flex-wrap gap-2 mt-2">
                    <Btn onClick={saveRoom} disabled={draftRoom.points.length < 3 || !draftRoom.name.trim()}>
                      Enregistrer
                    </Btn>
                    <Btn variant="ghost" onClick={() => setDraftRoom(null)}>
                      Effacer
                    </Btn>
                  </div>
                </>
              )}
            </Card>
            <RoomsList rooms={data.rooms} onChanged={data.refresh} />
          </div>
        </div>
      ) : null}
    </div>
  );
}

function SensorHeightsEditor({
  configs,
  devices,
  pins,
  onChanged,
  setMsg,
}: {
  configs: ConfigItem[];
  devices: Device[];
  pins: { deviceId: string; name: string }[];
  onChanged: () => void;
  setMsg: (m: string) => void;
}) {
  const settings = parseSensorHeights(configs);
  const [refCm, setRefCm] = useState(() => String(metersToCm(settings.referenceHeightM)));
  const [grad, setGrad] = useState(() => String(settings.gradientCPerM));
  const climatePins = pins.filter((p) => {
    const d = devices.find((x) => x.id === p.deviceId);
    if (!d) return false;
    try {
      const s = JSON.parse(d.state || "{}");
      return typeof s.temperature === "number";
    } catch {
      return false;
    }
  });
  const [heightsCm, setHeightsCm] = useState<Record<string, string>>(() => {
    const m: Record<string, string> = {};
    for (const p of climatePins) m[p.deviceId] = String(metersToCm(heightFor(settings, p.deviceId)));
    return m;
  });

  async function save() {
    const referenceHeightM = cmToMeters(Number(refCm.replace(",", ".")));
    const gradientCPerM = Number(grad.replace(",", "."));
    if (!(referenceHeightM > 0 && referenceHeightM <= 5)) {
      setMsg("Hauteur de référence invalide");
      return;
    }
    if (!(gradientCPerM >= 0 && gradientCPerM <= 10)) {
      setMsg("Gradient invalide");
      return;
    }
    const heights: Record<string, number> = { ...settings.heights };
    for (const [id, raw] of Object.entries(heightsCm)) {
      const cm = Number(raw.replace(",", "."));
      if (!Number.isFinite(cm) || cm < 0 || cm > 500) {
        setMsg("Hauteur invalide (0–500 cm)");
        return;
      }
      heights[id] = cmToMeters(cm);
    }
    const body = {
      kind: "sensor_heights",
      data: serializeSensorHeights({ referenceHeightM, gradientCPerM, heights }),
    };
    const doc = sensorHeightsDoc(configs);
    try {
      if (doc) await api(`config/${doc.id}`, "PUT", body);
      else await api("config", "POST", body);
      setMsg("Hauteurs enregistrées");
      onChanged();
    } catch (e) {
      setMsg(e instanceof Error ? e.message : "Erreur");
    }
  }

  return (
    <Card>
      <h3 className="mt-0">Hauteur des capteurs</h3>
      <Muted>
        Corrige température et humidité selon la hauteur (réf. {metersToCm(DEFAULT_REF_HEIGHT_M)}&nbsp;cm, défaut{" "}
        {DEFAULT_GRADIENT_C_PER_M}&nbsp;°C/m). Extérieur non corrigé.
      </Muted>
      <div className="grid gap-2 sm:grid-cols-2 mt-3">
        <Field label="Hauteur de référence (cm)">
          <Input type="number" min={1} max={500} value={refCm} onChange={(e) => setRefCm(e.target.value)} />
        </Field>
        <Field label="Écart °C par mètre">
          <Input type="number" min={0} max={10} step={0.1} value={grad} onChange={(e) => setGrad(e.target.value)} />
        </Field>
      </div>
      <div className="grid gap-2 mt-3">
        {climatePins.map((p, i) => {
          const outdoor = isOutdoorClimateSensor({ name: p.name });
          return (
            <div key={p.deviceId} className="flex flex-wrap items-center gap-2 text-sm">
              <span className="min-w-[9rem] truncate">
                {i + 1}. {p.name}
                {outdoor ? " · ext." : ""}
              </span>
              <Input
                className="w-24"
                type="number"
                min={0}
                max={500}
                disabled={outdoor}
                value={heightsCm[p.deviceId] ?? String(metersToCm(DEFAULT_REF_HEIGHT_M))}
                onChange={(e) => setHeightsCm((prev) => ({ ...prev, [p.deviceId]: e.target.value }))}
              />
              <span className="text-[var(--muted)]">cm</span>
            </div>
          );
        })}
      </div>
      <Btn className="mt-3" onClick={() => void save()}>
        Enregistrer les hauteurs
      </Btn>
    </Card>
  );
}

function ClimatePolicyEditor({
  configs,
  devices,
  pins,
  onChanged,
  setMsg,
}: {
  configs: ConfigItem[];
  devices: Device[];
  pins: { deviceId: string; name: string }[];
  onChanged: () => void;
  setMsg: (m: string) => void;
}) {
  const settings = parseClimatePolicy(configs);
  const climatePins = pins.filter((p) => {
    const d = devices.find((x) => x.id === p.deviceId);
    if (!d) return false;
    try {
      const s = JSON.parse(d.state || "{}");
      return typeof s.temperature === "number" || typeof s.humidity === "number";
    } catch {
      return false;
    }
  });
  const [ignored, setIgnored] = useState<Record<string, boolean>>(() => {
    const m: Record<string, boolean> = {};
    for (const ex of settings.exclusions) m[ex.deviceId] = true;
    return m;
  });

  async function save() {
    const exclusions: ClimateExclusion[] = [];
    const nowIso = new Date().toISOString();
    const pinIds = new Set(climatePins.map((p) => p.deviceId));
    // Préserver les exclusions hors pastilles (ex. TH Étalonnage hideFromHealth).
    for (const previous of settings.exclusions) {
      if (pinIds.has(previous.deviceId)) continue;
      exclusions.push({ ...previous });
    }
    for (const p of climatePins) {
      if (!ignored[p.deviceId]) continue;
      const previous = settings.exclusions.find((e) => e.deviceId === p.deviceId);
      exclusions.push({
        deviceId: p.deviceId,
        properties: ["temperature", "humidity"],
        since: previous?.since || nowIso,
        ...(previous?.until ? { until: previous.until } : {}),
        note: previous?.note || `T/HR ignorés pour ${p.name}`,
        ...(previous?.hideFromHealth ? { hideFromHealth: true } : {}),
      });
    }
    const body = { kind: "climate_policy", data: serializeClimatePolicy({ exclusions }) };
    const doc = climatePolicyDoc(configs);
    try {
      if (doc) await api(`config/${doc.id}`, "PUT", body);
      else await api("config", "POST", body);
      setMsg("Politique climatique enregistrée");
      onChanged();
    } catch (e) {
      setMsg(e instanceof Error ? e.message : "Erreur");
    }
  }

  return (
    <Card>
      <h3 className="mt-0">Température / humidité à ignorer</h3>
      <Muted>
        Décochez pour réutiliser un capteur. L’historique avant la date de bascule reste affiché en Évolution ;
        après, seule la luminosité / présence compte pour ce capteur.
      </Muted>
      <div className="grid gap-2 mt-3">
        {climatePins.map((p) => {
          const ex = settings.exclusions.find((e) => e.deviceId === p.deviceId);
          const sinceLabel = ex
            ? new Date(ex.since).toLocaleString("fr-FR", {
                timeZone: "Europe/Berlin",
                day: "numeric",
                month: "short",
                hour: "2-digit",
                minute: "2-digit",
              })
            : null;
          return (
            <label key={p.deviceId} className="flex items-start gap-2 text-sm">
              <input
                type="checkbox"
                className="mt-1"
                checked={!!ignored[p.deviceId]}
                onChange={(e) => setIgnored((prev) => ({ ...prev, [p.deviceId]: e.target.checked }))}
              />
              <span>
                {p.name}
                {sinceLabel ? (
                  <span className="block text-[var(--muted)]">Ignoré depuis {sinceLabel} (Europe/Berlin)</span>
                ) : null}
              </span>
            </label>
          );
        })}
        {!climatePins.length ? <Muted>Aucun capteur T/HR placé</Muted> : null}
      </div>
      <Btn className="mt-3" onClick={() => void save()}>
        Enregistrer
      </Btn>
    </Card>
  );
}

function RoomsList({ rooms, onChanged }: { rooms: ConfigItem[]; onChanged: () => void }) {
  return (
    <Card>
      <h3 className="mt-0">Pièces</h3>
      <div className="grid gap-2">
        {rooms.map((r) => (
          <div key={r.id} className="flex justify-between gap-2 items-center text-sm">
            <span>{String(r.data.name)}</span>
            <Btn
              variant="danger"
              className="min-h-9 px-2 text-sm"
              onClick={async () => {
                await api(`config/${r.id}`, "DELETE");
                onChanged();
              }}
            >
              Supprimer
            </Btn>
          </div>
        ))}
        {!rooms.length ? <Muted>Aucune pièce</Muted> : null}
      </div>
    </Card>
  );
}
