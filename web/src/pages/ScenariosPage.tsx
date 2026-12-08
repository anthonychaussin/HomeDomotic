import { useEffect, useMemo, useState } from "react";
import { useQuery } from "@tanstack/react-query";
import { api, type ConfigItem } from "../lib/api";
import { normalizeProfile, optionsForSlot, type ApiDeviceProfile, type ScenarioSlotOption } from "../lib/deviceProfile";
import { createRequestId } from "../lib/requestId";
import { useHomeData } from "../hooks/useHomeData";
import { Btn, Card, Field, Input, Muted, PageTitle, Select } from "../ui/primitives";
import { RunProgressPanel } from "../components/RunProgressPanel";

type Draft = {
  id?: string;
  name: string;
  enabled: boolean;
  trigger: string;
  deviceId: string;
  property: string;
  value: string;
  time: string;
  profile: string;
  offset: number;
  condition: string;
  conditionDeviceId: string;
  conditionProperty: string;
  conditionOperator: string;
  conditionValue: string;
  waitEnabled: boolean;
  waitKind: string;
  waitDeviceId: string;
  waitProperty: string;
  waitOperator: string;
  waitValue: string;
  waitTimeout: number;
  waitOnTimeout: string;
  action: string;
  actionDeviceId: string;
  actionProperty: string;
  actionValue: string;
  actionRoomId: string;
  actionState: string;
};

const emptyDraft = (): Draft => ({
  name: "",
  enabled: true,
  trigger: "device.changed",
  deviceId: "",
  property: "occupancy",
  value: "true",
  time: "18:00",
  profile: "all",
  offset: 0,
  condition: "none",
  conditionDeviceId: "",
  conditionProperty: "illuminance",
  conditionOperator: "lt",
  conditionValue: "50",
  waitEnabled: false,
  waitKind: "device.changed",
  waitDeviceId: "",
  waitProperty: "occupancy",
  waitOperator: "eq",
  waitValue: "true",
  waitTimeout: 120,
  waitOnTimeout: "abort",
  action: "device.set",
  actionDeviceId: "",
  actionProperty: "state",
  actionValue: '"ON"',
  actionRoomId: "",
  actionState: "ON",
});

function parseJson(text: string) {
  return JSON.parse(text);
}

function buildScenario(d: Draft) {
  const trigger: Record<string, unknown> =
    d.trigger === "device.changed"
      ? { kind: "device.changed", deviceId: d.deviceId, property: d.property, value: parseJson(d.value) }
      : d.trigger === "clock.at"
        ? { kind: "clock.at", time: d.time, profile: d.profile }
        : { kind: d.trigger, offsetMinutes: d.offset };
  const conditions =
    d.condition === "none"
      ? []
      : [
          {
            kind: "device.value",
            deviceId: d.conditionDeviceId,
            property: d.conditionProperty,
            operator: d.conditionOperator,
            value: parseJson(d.conditionValue),
          },
        ];
  const actions: Record<string, unknown>[] = [];
  if (d.waitEnabled) {
    actions.push({
      kind: "await",
      awaitKind: d.waitKind,
      deviceId: d.waitDeviceId || undefined,
      property: d.waitProperty,
      operator: d.waitOperator,
      value: parseJson(d.waitValue),
      timeoutMinutes: d.waitTimeout,
      onTimeout: d.waitOnTimeout,
    });
  }
  if (d.action === "device.set") {
    actions.push({ kind: "device.set", deviceId: d.actionDeviceId, property: d.actionProperty, value: parseJson(d.actionValue) });
  } else if (d.action === "room.lights") {
    actions.push({ kind: "room.lights", roomId: d.actionRoomId, state: d.actionState });
  } else {
    actions.push({ kind: "home.lights.off" });
  }
  return { name: d.name.trim(), enabled: d.enabled, trigger, conditions, actions };
}

export function ScenariosPage() {
  const data = useHomeData();
  const [draft, setDraft] = useState<Draft>(emptyDraft);
  const [sim, setSim] = useState("");
  const [err, setErr] = useState("");
  const [json, setJson] = useState("");
  const [presets, setPresets] = useState<{ id: string; name: string; description?: string; template?: unknown }[]>([]);
  const [runMsg, setRunMsg] = useState("");
  const [showArchived, setShowArchived] = useState(false);
  const [waitingIds, setWaitingIds] = useState<Set<string>>(new Set());

  useEffect(() => {
    api<typeof presets>("presets")
      .then(setPresets)
      .catch(() => setPresets([]));
  }, []);

  useEffect(() => {
    let alive = true;
    async function loadRuns() {
      try {
        const runs = await api<{ automationId?: string; status?: string; startedAt?: string }[]>("runs");
        if (!alive) return;
        const waiting = new Set<string>();
        for (const r of runs || []) {
          if (r.status === "waiting" && r.automationId) waiting.add(r.automationId);
        }
        setWaitingIds(waiting);
      } catch {
        /* ignore */
      }
    }
    void loadRuns();
    const t = window.setInterval(loadRuns, 8000);
    return () => {
      alive = false;
      window.clearInterval(t);
    };
  }, []);

  const deviceOptions = useMemo(() => data.devices.map((d) => ({ id: d.id, name: d.name })), [data.devices]);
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
  const profileOf = (id: string) => profilesQ.data?.get(id);
  const archivedCount = data.scenarios.filter((s) => String(s.data.name || "").startsWith("[archivé]")).length;
  const visible = data.scenarios.filter((s) => showArchived || !String(s.data.name || "").startsWith("[archivé]"));

  const [advancedProps, setAdvancedProps] = useState(false);

  function loadScenario(item: ConfigItem) {
    const d = emptyDraft();
    d.id = item.id;
    d.name = String(item.data.name || "");
    d.enabled = item.data.enabled !== false;
    const t = (item.data.trigger || {}) as Record<string, unknown>;
    d.trigger = String(t.kind || "device.changed");
    d.deviceId = String(t.deviceId || "");
    d.property = String(t.property || "occupancy");
    d.value = JSON.stringify(t.value ?? true);
    d.time = String(t.time || "18:00");
    d.profile = String(t.profile || "all");
    d.offset = Number(t.offsetMinutes || 0);
    const cond = ((item.data.conditions as unknown[]) || [])[0] as Record<string, unknown> | undefined;
    if (cond) {
      d.condition = "device.value";
      d.conditionDeviceId = String(cond.deviceId || "");
      d.conditionProperty = String(cond.property || "");
      d.conditionOperator = String(cond.operator || "eq");
      d.conditionValue = JSON.stringify(cond.value ?? true);
    }
    const acts = (item.data.actions as Record<string, unknown>[]) || [];
    const wait = acts.find((a) => a.kind === "await");
    if (wait) {
      d.waitEnabled = true;
      d.waitKind = String(wait.awaitKind || wait.kind || "device.changed");
      d.waitDeviceId = String(wait.deviceId || "");
      d.waitProperty = String(wait.property || "occupancy");
      d.waitOperator = String(wait.operator || "eq");
      d.waitValue = JSON.stringify(wait.value ?? true);
      d.waitTimeout = Number(wait.timeoutMinutes || 120);
      d.waitOnTimeout = String(wait.onTimeout || "abort");
    }
    const act = acts.find((a) => a.kind !== "await") || acts[0];
    if (act) {
      d.action = String(act.kind || "device.set");
      d.actionDeviceId = String(act.deviceId || "");
      d.actionProperty = String(act.property || "state");
      d.actionValue = JSON.stringify(act.value ?? "ON");
      d.actionRoomId = String(act.roomId || "");
      d.actionState = String(act.state || "ON");
    }
    setDraft(d);
    setJson(JSON.stringify(item.data, null, 2));
    setErr("");
    setSim("");
  }

  async function save() {
    setErr("");
    try {
      const dataBody = buildScenario(draft);
      if (!dataBody.name) throw Error("Nom requis");
      if (draft.id) await api(`config/${draft.id}`, "PUT", { kind: "automation", data: dataBody });
      else await api("config", "POST", { kind: "automation", data: dataBody });
      data.refresh();
      setSim("Enregistré");
    } catch (e) {
      setErr(e instanceof Error ? e.message : "Erreur");
    }
  }

  async function simulate() {
    setErr("");
    try {
      const result = await api("simulate", "POST", { scenario: buildScenario(draft) });
      setSim(JSON.stringify(result, null, 2));
    } catch (e) {
      setErr(e instanceof Error ? e.message : "Erreur");
    }
  }

  const [liveKey, setLiveKey] = useState<string | null>(null);

  async function runManual(id: string, editedAt?: string, name?: string) {
    try {
      const requestId = createRequestId();
      const result = await api<{ status?: string; eventKey?: string; runId?: string }>(`automations/${id}/run`, "POST", {
        requestId,
        expectedEditedAt: editedAt,
      });
      const status = result?.status;
      setLiveKey(result?.eventKey || result?.runId || `manual:${requestId}`);
      setRunMsg(
        status === "waiting"
          ? `« ${name || "Scénario"} » en attente d’un événement.`
          : status === "aborted"
            ? "Scénario interrompu : conditions non réunies."
            : status === "already_started"
              ? "Demande déjà prise en compte."
              : `« ${name || "Scénario"} » lancé.`
      );
      data.refresh();
    } catch (e) {
      setErr(e instanceof Error ? e.message : "Erreur");
    }
  }

  async function toggleEnabled(item: ConfigItem) {
    const next = { ...item.data, enabled: item.data.enabled === false };
    await api(`config/${item.id}`, "PUT", { kind: "automation", data: next });
    data.refresh();
  }

  /** Pas d’endpoint stop dédié : désactiver coupe les attentes / déclenchements. */
  async function stopScenario(item: ConfigItem) {
    const next = { ...item.data, enabled: false };
    await api(`config/${item.id}`, "PUT", { kind: "automation", data: next });
    setRunMsg(`« ${String(item.data.name || "Scénario")} » arrêté (désactivé).`);
    data.refresh();
  }

  function patch(p: Partial<Draft>) {
    setDraft((d) => ({ ...d, ...p }));
  }

  return (
    <div>
      <PageTitle title="Scénarios">
        {runMsg ? <Muted>{runMsg}</Muted> : null}
      </PageTitle>
      <RunProgressPanel eventKey={liveKey} active />
      {archivedCount ? (
        <label className="flex items-center gap-2 mb-3 text-sm text-[var(--muted)]">
          <input type="checkbox" checked={showArchived} onChange={(e) => setShowArchived(e.target.checked)} />
          Voir les archivés ({archivedCount})
        </label>
      ) : null}
      <div className="grid gap-3 mb-6">
        {visible.map((s) => {
          const enabled = s.data.enabled !== false;
          const waiting = waitingIds.has(s.id);
          const manual = (s.data.trigger as { kind?: string } | undefined)?.kind === "manual.only";
          return (
            <Card key={s.id} className={`flex flex-wrap items-center gap-3 justify-between ${enabled ? "" : "opacity-70"}`}>
              <button type="button" className="text-left bg-transparent border-0 text-[var(--text)] p-0 cursor-pointer min-w-0 flex-1" onClick={() => loadScenario(s)}>
                <strong className="block">{String(s.data.name)}</strong>
                <Muted>
                  {enabled ? "Actif" : "Désactivé"}
                  {waiting ? " · en attente…" : ""}
                </Muted>
              </button>
              <div className="flex flex-wrap gap-2">
                <Btn variant="ghost" onClick={() => toggleEnabled(s)}>
                  {enabled ? "Désactiver" : "Activer"}
                </Btn>
                {manual && enabled ? (
                  <Btn variant="ghost" onClick={() => runManual(s.id, s.editedAt, String(s.data.name || ""))}>
                    Lancer
                  </Btn>
                ) : null}
                {waiting || (manual && enabled) ? (
                  <Btn variant="ghost" onClick={() => stopScenario(s)}>
                    Arrêter
                  </Btn>
                ) : null}
                <Btn variant="ghost" onClick={() => loadScenario(s)}>
                  Éditer
                </Btn>
                <Btn
                  variant="danger"
                  onClick={async () => {
                    await api(`config/${s.id}`, "DELETE");
                    data.refresh();
                  }}
                >
                  Supprimer
                </Btn>
              </div>
            </Card>
          );
        })}
        {!visible.length ? <Muted>Aucun scénario</Muted> : null}
      </div>

      <Card className="mb-4">
        <div className="flex flex-wrap justify-between gap-3 items-start mb-4">
          <div>
            <p className="m-0 text-[var(--accent)] text-xs font-extrabold tracking-widest uppercase">Éditeur</p>
            <h2 className="mt-1 mb-0 text-xl">Quand · Si · Alors</h2>
          </div>
          <Btn
            variant="ghost"
            onClick={() => {
              setDraft(emptyDraft());
              setJson("");
              setSim("");
            }}
          >
            Nouveau
          </Btn>
        </div>
        <Field label="Nom">
          <Input value={draft.name} onChange={(e) => patch({ name: e.target.value })} placeholder="Allumer le salon" />
        </Field>
        <label className="flex items-center gap-2 mb-4 text-sm">
          <input type="checkbox" checked={draft.enabled} onChange={(e) => patch({ enabled: e.target.checked })} />
          Activer après enregistrement
        </label>

        <section className="mb-4 p-4 rounded-2xl border border-[var(--line)] bg-[#2b1b2a]">
          <h3 className="mt-0">1 · Quand</h3>
          <Field label="Événement">
            <Select value={draft.trigger} onChange={(e) => patch({ trigger: e.target.value })}>
              <option value="device.changed">Un appareil change</option>
              <option value="clock.at">À une heure donnée</option>
              <option value="sunrise">Au lever du soleil</option>
              <option value="sunset">Au coucher du soleil</option>
            </Select>
          </Field>
          {draft.trigger === "device.changed" ? (
            <GuidedDeviceProperty
              devices={deviceOptions}
              deviceId={draft.deviceId}
              property={draft.property}
              value={draft.value}
              slot="trigger"
              profile={profileOf(draft.deviceId)}
              advanced={advancedProps}
              onDevice={(deviceId) => {
                const opts = optionsForSlot(profileOf(deviceId), "trigger");
                const first = opts[0];
                patch({
                  deviceId,
                  property: first?.property || "",
                  value: first?.defaultValue || draft.value,
                });
              }}
              onProperty={(property, opt) =>
                patch({ property, value: opt?.defaultValue || draft.value, trigger: opt?.kind || "device.changed" })
              }
              onValue={(value) => patch({ value })}
            />
          ) : null}
          {draft.trigger === "clock.at" ? (
            <>
              <Field label="Heure">
                <Input type="time" value={draft.time} onChange={(e) => patch({ time: e.target.value })} />
              </Field>
              <Field label="Jours">
                <Select value={draft.profile} onChange={(e) => patch({ profile: e.target.value })}>
                  <option value="all">Tous les jours</option>
                  <option value="weekday">Semaine</option>
                  <option value="weekend">Week-end</option>
                </Select>
              </Field>
            </>
          ) : null}
          {draft.trigger === "sunrise" || draft.trigger === "sunset" ? (
            <Field label="Décalage (minutes)">
              <Input type="number" value={draft.offset} onChange={(e) => patch({ offset: Number(e.target.value) })} />
            </Field>
          ) : null}
        </section>

        <section className="mb-4 p-4 rounded-2xl border border-dashed border-[#91576b] bg-[#2b1b2a]">
          <h3 className="mt-0">2 · Si</h3>
          <Field label="Vérification">
            <Select value={draft.condition} onChange={(e) => patch({ condition: e.target.value })}>
              <option value="none">Sans condition</option>
              <option value="device.value">Une mesure correspond</option>
            </Select>
          </Field>
          {draft.condition !== "none" ? (
            <>
              <GuidedDeviceProperty
                devices={deviceOptions}
                deviceId={draft.conditionDeviceId}
                property={draft.conditionProperty}
                value={draft.conditionValue}
                slot="condition"
                profile={profileOf(draft.conditionDeviceId)}
                advanced={advancedProps}
                onDevice={(conditionDeviceId) => {
                  const opts = optionsForSlot(profileOf(conditionDeviceId), "condition");
                  const first = opts[0];
                  patch({
                    conditionDeviceId,
                    conditionProperty: first?.property || "",
                    conditionValue: first?.defaultValue || draft.conditionValue,
                    conditionOperator: first?.operators?.[0] || "eq",
                  });
                }}
                onProperty={(conditionProperty, opt) =>
                  patch({
                    conditionProperty,
                    conditionValue: opt?.defaultValue || draft.conditionValue,
                    conditionOperator: opt?.operators?.[0] || draft.conditionOperator,
                  })
                }
                onValue={(conditionValue) => patch({ conditionValue })}
              />
              <Field label="Comparaison">
                <Select value={draft.conditionOperator} onChange={(e) => patch({ conditionOperator: e.target.value })}>
                  {(optionsForSlot(profileOf(draft.conditionDeviceId), "condition").find((o) => o.property === draft.conditionProperty)
                    ?.operators || ["eq", "lt", "gt"]).map((op) => (
                    <option key={op} value={op}>
                      {opLabel(op)}
                    </option>
                  ))}
                </Select>
              </Field>
            </>
          ) : null}
        </section>

        <section className="mb-4 p-4 rounded-2xl border border-[#bb5268] bg-[#2b1b2a]">
          <h3 className="mt-0">3 · Alors</h3>
          <label className="flex items-center gap-2 mb-3 text-sm">
            <input type="checkbox" checked={draft.waitEnabled} onChange={(e) => patch({ waitEnabled: e.target.checked })} />
            Attendre un événement avant l’action
          </label>
          {draft.waitEnabled ? (
            <>
              <Field label="Attente">
                <Select value={draft.waitKind} onChange={(e) => patch({ waitKind: e.target.value })}>
                  <option value="device.changed">Un appareil change</option>
                  <option value="return.motion">Passage (présence retour)</option>
                  <option value="network.enter">Arrivée réseau</option>
                  <option value="network.leave">Départ réseau</option>
                  <option value="light.turned_on">Lumière allumée</option>
                </Select>
              </Field>
              <Field label="Délai max (minutes)">
                <Input type="number" value={draft.waitTimeout} onChange={(e) => patch({ waitTimeout: Number(e.target.value) })} />
              </Field>
            </>
          ) : null}
          <Field label="Action">
            <Select value={draft.action} onChange={(e) => patch({ action: e.target.value })}>
              <option value="device.set">Commander un appareil</option>
              <option value="room.lights">Éclairage d’une pièce</option>
              <option value="home.lights.off">Éteindre toutes les lumières</option>
            </Select>
          </Field>
          {draft.action === "device.set" ? (
            <GuidedDeviceProperty
              devices={deviceOptions}
              deviceId={draft.actionDeviceId}
              property={draft.actionProperty}
              value={draft.actionValue}
              slot="action"
              profile={profileOf(draft.actionDeviceId)}
              advanced={advancedProps}
              onDevice={(actionDeviceId) => {
                const opts = optionsForSlot(profileOf(actionDeviceId), "action");
                const first = opts[0];
                patch({
                  actionDeviceId,
                  actionProperty: first?.property || "",
                  actionValue: first?.defaultValue || draft.actionValue,
                });
              }}
              onProperty={(actionProperty, opt) =>
                patch({ actionProperty, actionValue: opt?.defaultValue || draft.actionValue })
              }
              onValue={(actionValue) => patch({ actionValue })}
            />
          ) : null}
          {draft.action === "room.lights" ? (
            <>
              <Field label="Pièce">
                <Select value={draft.actionRoomId} onChange={(e) => patch({ actionRoomId: e.target.value })}>
                  <option value="">—</option>
                  {data.rooms.map((r) => (
                    <option key={r.id} value={r.id}>
                      {String(r.data.name)}
                    </option>
                  ))}
                </Select>
              </Field>
              <Field label="État">
                <Select value={draft.actionState} onChange={(e) => patch({ actionState: e.target.value })}>
                  <option value="ON">Allumer</option>
                  <option value="OFF">Éteindre</option>
                </Select>
              </Field>
            </>
          ) : null}
        </section>

        <label className="flex items-center gap-2 mb-3 text-sm text-[var(--muted)]">
          <input type="checkbox" checked={advancedProps} onChange={(e) => setAdvancedProps(e.target.checked)} />
          Mode avancé (saisie libre du nom de propriété)
        </label>
        {err ? <p className="text-[var(--danger)]">{err}</p> : null}
        <div className="flex flex-wrap gap-2">
          <Btn variant="ghost" onClick={simulate}>
            Simuler
          </Btn>
          <Btn onClick={save}>Enregistrer</Btn>
        </div>
        {sim ? <pre className="mt-3 whitespace-pre-wrap text-sm text-[#ffd5dc]">{sim}</pre> : null}
      </Card>

      <details className="mb-4">
        <summary className="font-bold cursor-pointer mb-2">Modèles</summary>
        <Card>
          <Field label="Modèle">
            <Select
              onChange={(e) => {
                const p = presets.find((x) => x.id === e.target.value);
                if (!p?.template) return;
                setJson(JSON.stringify(p.template, null, 2));
              }}
            >
              <option value="">—</option>
              {presets.map((p) => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </Select>
          </Field>
        </Card>
      </details>

      <details>
        <summary className="font-bold cursor-pointer mb-2">Éditeur JSON</summary>
        <Card>
          <textarea
            className="w-full min-h-[210px] p-3 rounded-[10px] bg-[#1e151e] border border-[#73505d] text-[#ffd5dc] font-mono text-sm"
            value={json}
            onChange={(e) => setJson(e.target.value)}
            spellCheck={false}
          />
          <div className="flex flex-wrap gap-2 mt-2">
            <Btn
              onClick={async () => {
                try {
                  const body = JSON.parse(json);
                  if (draft.id) await api(`config/${draft.id}`, "PUT", { kind: "automation", data: body });
                  else await api("config", "POST", { kind: "automation", data: body });
                  data.refresh();
                } catch (e) {
                  setErr(e instanceof Error ? e.message : "JSON invalide");
                }
              }}
            >
              Enregistrer JSON
            </Btn>
          </div>
        </Card>
      </details>
    </div>
  );
}

function opLabel(op: string) {
  return (
    {
      eq: "Égale à",
      neq: "Différente de",
      lt: "Inférieure à",
      lte: "Inférieure ou égale",
      gt: "Supérieure à",
      gte: "Supérieure ou égale",
    } as Record<string, string>
  )[op] || op;
}

function GuidedDeviceProperty({
  devices,
  deviceId,
  property,
  value,
  slot,
  profile,
  advanced,
  onDevice,
  onProperty,
  onValue,
}: {
  devices: { id: string; name: string }[];
  deviceId: string;
  property: string;
  value: string;
  slot: "trigger" | "condition" | "action";
  profile?: ApiDeviceProfile;
  advanced: boolean;
  onDevice: (id: string) => void;
  onProperty: (property: string, opt?: ScenarioSlotOption) => void;
  onValue: (value: string) => void;
}) {
  const opts = optionsForSlot(profile, slot);
  const selected = opts.find((o) => o.property === property);
  return (
    <>
      <Field label="Appareil">
        <Select value={deviceId} onChange={(e) => onDevice(e.target.value)}>
          <option value="">—</option>
          {devices.map((d) => (
            <option key={d.id} value={d.id}>
              {d.name}
            </option>
          ))}
        </Select>
      </Field>
      <Field label={slot === "action" ? "Commande" : slot === "condition" ? "Mesure" : "Événement"}>
        {advanced || opts.length === 0 ? (
          <Input value={property} onChange={(e) => onProperty(e.target.value)} placeholder="property" />
        ) : (
          <Select
            value={property}
            onChange={(e) => {
              const opt = opts.find((o) => o.property === e.target.value);
              onProperty(e.target.value, opt);
            }}
          >
            <option value="">—</option>
            {opts.map((o) => (
              <option key={o.slot + o.property + o.kind} value={o.property}>
                {o.label}
                {o.unit ? ` (${o.unit})` : ""}
              </option>
            ))}
          </Select>
        )}
      </Field>
      <Field label="Valeur">
        {selected?.values?.length && !advanced ? (
          <Select
            value={safeJsonString(value)}
            onChange={(e) => onValue(JSON.stringify(e.target.value === "true" ? true : e.target.value === "false" ? false : e.target.value))}
          >
            {selected.values.map((v) => (
              <option key={v} value={v}>
                {v}
              </option>
            ))}
          </Select>
        ) : selected?.ui === "toggle" && !advanced ? (
          <Select
            value={safeJsonString(value)}
            onChange={(e) => onValue(e.target.value === "true" ? "true" : e.target.value === "false" ? "false" : JSON.stringify(e.target.value))}
          >
            <option value="true">Oui / true</option>
            <option value="false">Non / false</option>
            <option value="ON">ON</option>
            <option value="OFF">OFF</option>
          </Select>
        ) : (
          <Input value={value} onChange={(e) => onValue(e.target.value)} placeholder='ex. true ou "ON" ou 20' />
        )}
      </Field>
      {profile && opts.length === 0 && !advanced ? (
        <p className="text-sm text-[var(--muted)]">Aucune option guidée pour cet appareil — activez le mode avancé.</p>
      ) : null}
    </>
  );
}

function safeJsonString(raw: string) {
  try {
    const v = JSON.parse(raw);
    if (typeof v === "string" || typeof v === "boolean" || typeof v === "number") return String(v);
  } catch {
    /* ignore */
  }
  return raw.replace(/^"|"$/g, "");
}
