/** Éditeurs de champs génériques, pilotés par le type déclaré dans le catalogue. */
import { useState } from "react";
import type { Capability } from "../lib/api";
import { createRequestId } from "../lib/requestId";
import { Field, Input, Select } from "../ui/primitives";
import { enumOptions, groupedKinds, newStep, readField, writeField, type Json, type Section, type Step, type StepField } from "./catalog";
import { awaitTriggers, withAwaitTriggers } from "./model";
import { EVENT_DEVICE, binaryPhrase, propertyLabel, stepSentence } from "./sentence";
import { useScenarioEnv } from "./context";

type Props = { field: StepField; step: Step; section: Section; onChange: (step: Step) => void };

export function FieldEditor({ field, step, section, onChange }: Props) {
  const env = useScenarioEnv();
  const set = (value: Json | undefined) => onChange(writeField(step, field, value));
  const value = readField(step, field);
  switch (field.type) {
    case "device":
      return (
        <DeviceField
          field={field}
          value={typeof value === "string" ? value : ""}
          onChange={(id) => onChange(withSuggestedProperty(writeField(step, field, id), section, id, env))}
        />
      );
    case "room":
      return <RoomField label={field.label} value={typeof value === "string" ? value : ""} onChange={set} />;
    case "network":
      return <NetworkField label={field.label} value={typeof value === "string" ? value : ""} onChange={set} />;
    case "session":
      return <SessionField label={field.label} value={typeof value === "string" ? value : ""} onChange={set} />;
    case "compare":
      return <CompareField step={step} slot={field.slot || (section === "triggers" ? "trigger" : "condition")} onChange={onChange} />;
    case "weatherCompare":
      return <WeatherField field={field} step={step} onChange={onChange} />;
    case "command":
      return <CommandField step={step} onChange={onChange} />;
    case "awaitEvents":
      return <AwaitField field={field} step={step} onChange={onChange} />;
    case "number":
    case "offset":
      return (
        <Field label={`${field.label}${field.unit ? ` (${field.unit})` : ""}${rangeHint(field)}`}>
          <NumberInput value={value} min={field.min} max={field.max} onChange={set} />
        </Field>
      );
    case "level":
      return (
        <Field label={`${field.label} (%)`}>
          <div className="flex items-center gap-3">
            <input
              type="range"
              className="flex-1 accent-[var(--accent)]"
              min={field.min ?? 0}
              max={field.max ?? 254}
              value={typeof value === "number" ? value : field.min ?? 0}
              onChange={(e) => set(Number(e.target.value))}
            />
            <span className="w-14 text-right tabular-nums">{typeof value === "number" ? Math.round((value / 254) * 100) : "?"} %</span>
          </div>
        </Field>
      );
    case "time":
      return (
        <Field label={field.label}>
          <Input type="time" value={typeof value === "string" ? value : ""} onChange={(e) => set(e.target.value)} />
        </Field>
      );
    case "text":
      return (
        <Field label={field.label}>
          <Input value={typeof value === "string" ? value : ""} maxLength={field.max} onChange={(e) => set(e.target.value)} />
        </Field>
      );
    case "bool":
      return (
        <label className="flex items-center gap-2 mb-3 text-sm font-semibold">
          <input type="checkbox" checked={value === true} onChange={(e) => set(e.target.checked)} />
          {field.label}
        </label>
      );
    case "enum":
      return <EnumField field={field} value={value} onChange={set} />;
  }
  return null;
}

/**
 * Après un changement d’appareil : si l’étape compare / commande une propriété que ce nouvel appareil
 * n’expose pas, on propose la première qu’il expose (avec une valeur cohérente).
 */
function withSuggestedProperty(step: Step, section: Section, deviceId: string, env: ReturnType<typeof useScenarioEnv>): Step {
  const def = env.catalog[section][String(step.kind)];
  const kind = def?.fields.find((f) => f.type === "compare" || f.type === "command")?.type;
  if (!kind || !deviceId || deviceId === EVENT_DEVICE) return step;
  const options = propertyOptions(deviceId, kind === "command" ? "action" : section === "triggers" ? "trigger" : "condition", env);
  if (!options.length || options.some((o) => o.property === step.property)) return step;
  const first = options[0];
  const value: Json = first.values?.[0] ?? (first.binary ? (first.property === "state" ? "ON" : true) : first.numeric ? 0 : "");
  return { ...step, property: first.property, ...(kind === "compare" ? { operator: "eq" } : {}), value };
}

function rangeHint(field: StepField) {
  return field.min !== undefined && field.max !== undefined ? ` · ${field.min} à ${field.max}` : "";
}

function NumberInput({ value, min, max, onChange }: { value: Json | undefined; min?: number; max?: number; onChange: (v: Json | undefined) => void }) {
  const [text, setText] = useState(typeof value === "number" ? String(value) : "");
  const shown = typeof value === "number" && Number(text) !== value ? String(value) : text;
  return (
    <Input
      type="number"
      inputMode="decimal"
      min={min}
      max={max}
      value={shown}
      onChange={(e) => {
        setText(e.target.value);
        const n = Number(e.target.value.replace(",", "."));
        onChange(e.target.value.trim() === "" || !Number.isFinite(n) ? undefined : n);
      }}
    />
  );
}

function EnumField({ field, value, onChange }: { field: StepField; value: Json | undefined; onChange: (v: Json) => void }) {
  const { catalog } = useScenarioEnv();
  const options = enumOptions(catalog, field);
  const known = options.some((o) => o.value === value);
  return (
    <Field label={field.label}>
      <Select value={typeof value === "string" ? value : ""} onChange={(e) => onChange(e.target.value)}>
        {!known ? <option value={typeof value === "string" ? value : ""}>{value === undefined ? "—" : `${String(value)} (inconnu)`}</option> : null}
        {options.map((o) => (
          <option key={o.value} value={o.value}>
            {o.label}
          </option>
        ))}
      </Select>
    </Field>
  );
}

export function DeviceField({ field, value, onChange }: { field: Pick<StepField, "label" | "filter" | "allowEvent">; value: string; onChange: (id: string) => void }) {
  const env = useScenarioEnv();
  const [showAll, setShowAll] = useState(false);
  const matches = (id: string) => {
    const f = field.filter;
    if (!f) return true;
    const device = env.devices.find((d) => d.id === id);
    if (f.role && env.placement.get(id)?.role === f.role) return true;
    if (f.capability) {
      if (device?.capabilities?.some((c) => c.property === f.capability)) return true;
      if (Object.prototype.hasOwnProperty.call(env.deviceState(id), f.capability)) return true;
    }
    return false;
  };
  const filtered = env.devices.filter((d) => matches(d.id));
  const list = showAll || !field.filter || filtered.length === 0 ? env.devices : filtered;
  const byRoom = new Map<string, typeof list>();
  for (const d of [...list].sort((a, b) => a.name.localeCompare(b.name, "fr"))) {
    const room = env.roomName(env.placement.get(d.id)?.roomId) || "Sans pièce";
    byRoom.set(room, [...(byRoom.get(room) || []), d]);
  }
  const known = value === "" || value === EVENT_DEVICE || env.devices.some((d) => d.id === value);
  return (
    <Field label={field.label}>
      <Select value={value} onChange={(e) => onChange(e.target.value)}>
        <option value="">— choisir —</option>
        {field.allowEvent ? <option value={EVENT_DEVICE}>⚡ L’appareil qui a déclenché le scénario</option> : null}
        {!known ? <option value={value}>{value} (introuvable)</option> : null}
        {[...byRoom.entries()]
          .sort(([a], [b]) => a.localeCompare(b, "fr"))
          .map(([room, devices]) => (
            <optgroup key={room} label={room}>
              {devices.map((d) => (
                <option key={d.id} value={d.id}>
                  {d.name}
                </option>
              ))}
            </optgroup>
          ))}
      </Select>
      {field.filter && filtered.length > 0 && filtered.length < env.devices.length ? (
        <label className="flex items-center gap-2 mt-1.5 text-xs font-normal text-[var(--muted)]">
          <input type="checkbox" checked={showAll} onChange={(e) => setShowAll(e.target.checked)} />
          Afficher tous les appareils
        </label>
      ) : null}
    </Field>
  );
}

function RoomField({ label, value, onChange }: { label: string; value: string; onChange: (v: string) => void }) {
  const { rooms } = useScenarioEnv();
  const known = value === "" || rooms.some((r) => r.id === value);
  return (
    <Field label={label}>
      <Select value={value} onChange={(e) => onChange(e.target.value)}>
        <option value="">— choisir —</option>
        {!known ? <option value={value}>Pièce supprimée ({value.slice(0, 8)})</option> : null}
        {rooms.map((r) => (
          <option key={r.id} value={r.id}>
            {String(r.data.name || "Pièce")}
          </option>
        ))}
      </Select>
    </Field>
  );
}

function NetworkField({ label, value, onChange }: { label: string; value: string; onChange: (v: string) => void }) {
  const { networks } = useScenarioEnv();
  const known = value === "" || networks.some((n) => n.id === value);
  return (
    <Field label={label}>
      <Select value={value} onChange={(e) => onChange(e.target.value)}>
        <option value="">— choisir —</option>
        {!known ? <option value={value}>Téléphone supprimé ({value.slice(0, 8)})</option> : null}
        {networks.map((n) => (
          <option key={n.id} value={n.id}>
            {String(n.data.name || "Téléphone")}
          </option>
        ))}
      </Select>
    </Field>
  );
}

function SessionField({ label, value, onChange }: { label: string; value: string; onChange: (v: string) => void }) {
  const { sessionIds } = useScenarioEnv();
  const options = value && !sessionIds.includes(value) ? [value, ...sessionIds] : sessionIds;
  return (
    <Field label={label}>
      <div className="flex gap-2">
        <Select value={value} onChange={(e) => onChange(e.target.value)}>
          <option value="">— choisir —</option>
          {options.map((id) => (
            <option key={id} value={id}>
              Séance « {id.slice(0, 8)} »
            </option>
          ))}
        </Select>
        <button
          type="button"
          className="shrink-0 px-3 rounded-[10px] border border-[var(--line)] text-sm text-[var(--muted)] hover:text-[var(--text)]"
          onClick={() => onChange(createRequestId())}
        >
          Nouvelle
        </button>
      </div>
    </Field>
  );
}

// ── Comparaisons (déclencheur / condition sur un appareil) ──────────────────

type PropOption = { property: string; label: string; unit?: string | null; values?: string[] | null; numeric: boolean; binary: boolean; operators?: string[] | null };

function capabilityOption(c: Capability): PropOption {
  const numeric = c.type === "numeric";
  const binary = c.type === "binary";
  return { property: c.property, label: propertyLabel(c.property), unit: c.unit, values: c.values, numeric, binary };
}

function propertyOptions(deviceId: string, slot: "trigger" | "condition" | "action", env: ReturnType<typeof useScenarioEnv>): PropOption[] {
  const device = env.devices.find((d) => d.id === deviceId);
  const out = new Map<string, PropOption>();
  const profile = env.profiles.get(deviceId);
  for (const o of profile?.scenarioOptions || []) {
    if (o.slot !== slot || !o.property) continue;
    out.set(o.property, {
      property: o.property,
      label: o.label || propertyLabel(o.property),
      unit: o.unit,
      values: o.values,
      numeric: o.ui === "slider" || o.ui === "number" || o.ui === "numeric" || o.minimum != null,
      binary: o.ui === "toggle",
      operators: o.operators,
    });
  }
  for (const c of device?.capabilities || []) {
    if (slot === "action" ? !c.canWrite : !c.canRead && c.canRead !== undefined) continue;
    if (!out.has(c.property)) out.set(c.property, capabilityOption(c));
  }
  if (!out.size && slot !== "action")
    for (const [k, v] of Object.entries(env.deviceState(deviceId)))
      if (["string", "number", "boolean"].includes(typeof v) && k !== "last_seen" && k !== "linkquality")
        out.set(k, { property: k, label: propertyLabel(k), numeric: typeof v === "number", binary: typeof v === "boolean" });
  return [...out.values()];
}

function ValueInput({ option, property, value, onChange }: { option?: PropOption; property: string; value: Json | undefined; onChange: (v: Json | undefined) => void }) {
  if (option?.values?.length)
    return (
      <Select value={typeof value === "string" ? value : String(value ?? "")} onChange={(e) => onChange(e.target.value)}>
        {option.values.map((v) => (
          <option key={v} value={v}>
            {v}
          </option>
        ))}
      </Select>
    );
  if (option?.binary || typeof value === "boolean" || value === "ON" || value === "OFF") {
    const pairs: [Json, Json] = property === "state" || value === "ON" || value === "OFF" ? ["ON", "OFF"] : [true, false];
    return (
      <Select value={JSON.stringify(value ?? pairs[0])} onChange={(e) => onChange(JSON.parse(e.target.value) as Json)}>
        {pairs.map((v) => (
          <option key={String(v)} value={JSON.stringify(v)}>
            {binaryPhrase(property, v) || (v === true ? "oui" : v === false ? "non" : String(v))}
          </option>
        ))}
      </Select>
    );
  }
  if (option?.numeric || typeof value === "number") return <NumberInput value={value} onChange={onChange} />;
  return <Input value={value === undefined || value === null ? "" : String(value)} onChange={(e) => onChange(e.target.value)} />;
}

function CompareField({ step, slot, onChange }: { step: Step; slot: "trigger" | "condition" | "action"; onChange: (s: Step) => void }) {
  const env = useScenarioEnv();
  const deviceId = typeof step.deviceId === "string" ? step.deviceId : "";
  const property = typeof step.property === "string" ? step.property : "";
  const options = propertyOptions(deviceId, slot, env);
  const option = options.find((o) => o.property === property);
  const [free, setFree] = useState(!!property && !option && options.length > 0);
  const operator = typeof step.operator === "string" ? step.operator : "eq";
  const allowedOps = option?.operators?.length ? option.operators : option && !option.numeric ? ["eq"] : Object.keys(env.catalog.operators);
  return (
    <>
      <Field label="Mesure">
        {free || !options.length ? (
          <div className="flex gap-2">
            <Input value={property} placeholder="ex. occupancy" onChange={(e) => onChange({ ...step, property: e.target.value })} />
            {options.length ? (
              <button type="button" className="shrink-0 px-3 text-sm text-[var(--muted)]" onClick={() => setFree(false)}>
                Liste
              </button>
            ) : null}
          </div>
        ) : (
          <Select
            value={property}
            onChange={(e) => {
              if (e.target.value === "__free") return setFree(true);
              const next = options.find((o) => o.property === e.target.value);
              const value: Json = next?.values?.[0] ?? (next?.binary ? (e.target.value === "state" ? "ON" : true) : next?.numeric ? 0 : "");
              onChange({ ...step, property: e.target.value, operator: next?.numeric ? operator : "eq", value });
            }}
          >
            <option value="">— choisir —</option>
            {options.map((o) => (
              <option key={o.property} value={o.property}>
                {o.label}
                {o.unit ? ` (${o.unit})` : ""}
              </option>
            ))}
            <option value="__free">Autre propriété…</option>
          </Select>
        )}
      </Field>
      <div className="grid grid-cols-[minmax(0,10rem)_1fr] gap-2">
        <Field label="Comparaison">
          <Select value={operator} onChange={(e) => onChange({ ...step, operator: e.target.value })}>
            {[...new Set([...allowedOps, operator])].map((op) => (
              <option key={op} value={op}>
                {env.catalog.operators[op]?.label || op}
              </option>
            ))}
          </Select>
        </Field>
        <Field label="Valeur">
          <ValueInput option={option} property={property} value={step.value} onChange={(v) => onChange({ ...step, value: v ?? null })} />
        </Field>
      </div>
    </>
  );
}

function WeatherField({ field, step, onChange }: { field: StepField; step: Step; onChange: (s: Step) => void }) {
  const env = useScenarioEnv();
  return (
    <>
      <Field label={field.label}>
        <Select value={String(step.property ?? "")} onChange={(e) => onChange({ ...step, property: e.target.value })}>
          {(field.properties || []).map((p) => (
            <option key={p.value} value={p.value}>
              {p.label} ({p.unit})
            </option>
          ))}
        </Select>
      </Field>
      <div className="grid grid-cols-[minmax(0,10rem)_1fr] gap-2">
        <Field label="Comparaison">
          <Select value={String(step.operator ?? "lt")} onChange={(e) => onChange({ ...step, operator: e.target.value })}>
            {Object.entries(env.catalog.operators).map(([op, o]) => (
              <option key={op} value={op}>
                {o.label}
              </option>
            ))}
          </Select>
        </Field>
        <Field label="Valeur">
          <NumberInput value={step.value} onChange={(v) => onChange({ ...step, value: v ?? null })} />
        </Field>
      </div>
    </>
  );
}

// ── Commande d’appareil (`device.set`) ──────────────────────────────────────

function CommandField({ step, onChange }: { step: Step; onChange: (s: Step) => void }) {
  const env = useScenarioEnv();
  const deviceId = typeof step.deviceId === "string" ? step.deviceId : "";
  const property = typeof step.property === "string" ? step.property : "";
  const options = deviceId === EVENT_DEVICE ? [] : propertyOptions(deviceId, "action", env);
  if (!options.some((o) => o.property === "state")) options.unshift({ property: "state", label: "allumer / éteindre / ouvrir", numeric: false, binary: false });
  const option = options.find((o) => o.property === property);
  return (
    <>
      <Field label="Commande">
        <Select
          value={property}
          onChange={(e) => {
            const next = options.find((o) => o.property === e.target.value);
            const value: Json = e.target.value === "state" ? "ON" : e.target.value === "color" ? { hex: "#ffd7a0" } : next?.values?.[0] ?? (next?.numeric ? 0 : "");
            onChange({ ...step, property: e.target.value, value });
          }}
        >
          {!option ? <option value={property}>{property || "—"}</option> : null}
          {options.map((o) => (
            <option key={o.property} value={o.property}>
              {o.label}
              {o.unit ? ` (${o.unit})` : ""}
            </option>
          ))}
        </Select>
      </Field>
      <Field label="Valeur">
        {property === "state" ? (
          <Select value={String(step.value ?? "ON")} onChange={(e) => onChange({ ...step, value: e.target.value })}>
            {[
              ["ON", "Allumer"],
              ["OFF", "Éteindre"],
              ["TOGGLE", "Inverser"],
              ["OPEN", "Ouvrir (volet)"],
              ["CLOSE", "Fermer (volet)"],
              ["STOP", "Arrêter (volet)"],
            ].map(([v, l]) => (
              <option key={v} value={v}>
                {l}
              </option>
            ))}
          </Select>
        ) : property === "brightness" ? (
          <div className="flex items-center gap-3">
            <input
              type="range"
              className="flex-1 accent-[var(--accent)]"
              min={0}
              max={254}
              value={typeof step.value === "number" ? step.value : 127}
              onChange={(e) => onChange({ ...step, value: Number(e.target.value) })}
            />
            <span className="w-14 text-right">{typeof step.value === "number" ? Math.round((step.value / 254) * 100) : "?"} %</span>
          </div>
        ) : property === "color" ? (
          <Input
            type="color"
            value={step.value && typeof step.value === "object" && !Array.isArray(step.value) && typeof step.value.hex === "string" ? step.value.hex : "#ffd7a0"}
            onChange={(e) => onChange({ ...step, value: { hex: e.target.value } })}
          />
        ) : (
          <ValueInput option={option} property={property} value={step.value} onChange={(v) => onChange({ ...step, value: v ?? null })} />
        )}
      </Field>
    </>
  );
}

// ── Événements attendus (`wait.event`) ──────────────────────────────────────

function AwaitField({ field, step, onChange }: { field: StepField; step: Step; onChange: (s: Step) => void }) {
  const env = useScenarioEnv();
  const list = awaitTriggers(step);
  const kinds = field.kinds || Object.keys(env.catalog.triggers);
  const update = (next: Step[]) => onChange(withAwaitTriggers(step, next));
  return (
    <div className="mb-3">
      <span className="block mb-1.5 text-sm font-semibold text-[#f5dce2]">{field.label}</span>
      <div className="grid gap-2">
        {list.map((t, i) => (
          <div key={i} className="rounded-xl border border-[var(--line)] p-3 bg-[#1e151e]">
            <div className="flex items-center justify-between gap-2 mb-2">
              <span className="text-xs uppercase tracking-wider text-[var(--muted)]">{i === 0 ? "Attendre" : "ou"}</span>
              {list.length > 1 ? (
                <button type="button" className="text-xs text-[var(--danger)]" onClick={() => update(list.filter((_, j) => j !== i))}>
                  Retirer
                </button>
              ) : null}
            </div>
            <Field label="Événement">
              <Select
                value={String(t.kind)}
                onChange={(e) => update(list.map((x, j) => (j === i ? newStep(env.catalog, "triggers", e.target.value) : x)))}
              >
                {groupedKinds(env.catalog, "triggers", kinds).map((g) => (
                  <optgroup key={g.group} label={g.group}>
                    {g.items.map(({ kind, def }) => (
                      <option key={kind} value={kind}>
                        {def.label}
                      </option>
                    ))}
                  </optgroup>
                ))}
              </Select>
            </Field>
            {(env.catalog.triggers[String(t.kind)]?.fields || []).map((f) => (
              <FieldEditor
                key={f.key}
                field={f}
                step={t}
                section="triggers"
                onChange={(changed) => update(list.map((x, j) => (j === i ? changed : x)))}
              />
            ))}
            <p className="m-0 text-xs text-[var(--muted)]">{stepSentence(env.catalog, "triggers", t, env.names)}</p>
          </div>
        ))}
      </div>
      {list.length < 8 ? (
        <button
          type="button"
          className="mt-2 text-sm text-[var(--accent)]"
          onClick={() => update([...list, newStep(env.catalog, "triggers", kinds[0])])}
        >
          + ou un autre événement
        </button>
      ) : null}
    </div>
  );
}
