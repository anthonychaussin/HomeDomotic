/** Catalogue d’étapes partagé (`shared/scenario-steps.json`, servi par `GET /api/scenario-steps`). */

export type Json = null | boolean | number | string | Json[] | { [key: string]: Json };
export type Step = { [key: string]: Json };
export type Section = "triggers" | "conditions" | "actions";

export type FieldType =
  | "device"
  | "room"
  | "network"
  | "session"
  | "compare"
  | "weatherCompare"
  | "command"
  | "awaitEvents"
  | "number"
  | "level"
  | "offset"
  | "time"
  | "text"
  | "bool"
  | "enum";

export type FieldOption = { value: string; label: string; unit?: string };

export type StepField = {
  key: string;
  type: FieldType;
  label: string;
  required?: boolean;
  default?: Json;
  min?: number;
  max?: number;
  unit?: string;
  filter?: { role?: string; capability?: string };
  allowEvent?: boolean;
  options?: FieldOption[];
  optionsRef?: string;
  slot?: "trigger" | "condition" | "action";
  trueText?: string;
  falseText?: string;
  aliases?: string[];
  kinds?: string[];
  properties?: FieldOption[];
};

export type StepDef = {
  label: string;
  icon: string;
  group: string;
  sentence: string;
  fields: StepField[];
  note?: string;
  deprecated?: boolean;
};

export type Catalog = {
  schemaVersion: number;
  operators: Record<string, { label: string; symbol: string }>;
  groups: Record<string, { label: string; joiner: string }>;
  triggers: Record<string, StepDef>;
  conditions: Record<string, StepDef>;
  actions: Record<string, StepDef>;
  optionSets: Record<string, FieldOption[]>;
};

export const ICONS: Record<string, string> = {
  device: "🔌",
  clock: "⏰",
  sun: "☀️",
  sunset: "🌇",
  hand: "✋",
  arrive: "🏠",
  leave: "🚪",
  bulb: "💡",
  lux: "🔆",
  motion: "🚶",
  cover: "🪟",
};

export function iconFor(def: StepDef | undefined) {
  return (def && ICONS[def.icon]) || "⚙️";
}

export function stepDef(catalog: Catalog, section: Section, kind: unknown): StepDef | undefined {
  return typeof kind === "string" ? catalog[section][kind] : undefined;
}

/** Options d’un champ `enum` (inline, `optionsRef` vers `optionSets`, ou liste des déclencheurs). */
export function enumOptions(catalog: Catalog, field: StepField): FieldOption[] {
  if (field.options) return field.options;
  if (field.optionsRef === "triggerKinds")
    return Object.entries(catalog.triggers).map(([value, def]) => ({ value, label: def.label }));
  if (field.optionsRef) return catalog.optionSets[field.optionsRef] || [];
  return [];
}

/** Kinds groupés pour un sélecteur (`<optgroup>`), dans l’ordre du catalogue. */
export function groupedKinds(catalog: Catalog, section: Section, only?: string[]) {
  const groups = new Map<string, { kind: string; def: StepDef }[]>();
  for (const [kind, def] of Object.entries(catalog[section])) {
    if (only && !only.includes(kind)) continue;
    const list = groups.get(def.group) || [];
    list.push({ kind, def });
    groups.set(def.group, list);
  }
  return [...groups.entries()].map(([group, items]) => ({ group, items }));
}

/** Nouvelle étape remplie avec les valeurs par défaut du catalogue. */
export function newStep(catalog: Catalog, section: Section, kind: string, defaults: { deviceId?: string; roomId?: string; networkDeviceId?: string } = {}): Step {
  const def = catalog[section][kind];
  const step: Step = { kind };
  if (!def) return step;
  for (const field of def.fields) {
    switch (field.type) {
      case "device":
        step[field.key] = defaults.deviceId || "";
        break;
      case "room":
        step[field.key] = defaults.roomId || "";
        break;
      case "network":
        step[field.key] = defaults.networkDeviceId || "";
        break;
      case "session":
        step[field.key] = "";
        break;
      case "compare":
        step.property = "";
        step.operator = "eq";
        step.value = true;
        break;
      case "weatherCompare":
        step.property = field.properties?.[0]?.value || "temperature_2m";
        step.operator = "lt";
        step.value = 10;
        break;
      case "command":
        step.property = "state";
        step.value = "ON";
        break;
      case "awaitEvents":
        step.awaitKind = field.kinds?.[0] || "device.changed";
        step.deviceId = defaults.deviceId || "";
        step.property = "occupancy";
        step.operator = "eq";
        step.value = true;
        break;
      case "number":
      case "level":
      case "offset":
        if (field.default !== undefined) step[field.key] = field.default;
        else if (field.required) step[field.key] = field.min ?? 0;
        break;
      case "time":
        step[field.key] = field.default ?? "12:00";
        break;
      case "text":
        step[field.key] = field.default ?? "";
        break;
      case "bool":
        if (field.default !== undefined) step[field.key] = field.default;
        else if (field.required) step[field.key] = false;
        break;
      case "enum": {
        const first = enumOptions(catalog, field)[0]?.value;
        if (field.default !== undefined) step[field.key] = field.default;
        else if (first !== undefined) step[field.key] = first;
        break;
      }
    }
  }
  return step;
}

/** Lecture d’un champ en tenant compte des alias (`wait.delay` : `seconds` ou `minutes`). */
export function readField(step: Step, field: StepField): Json | undefined {
  if (step[field.key] !== undefined) return step[field.key];
  for (const alias of field.aliases || []) if (step[alias] !== undefined) return step[alias];
  return undefined;
}

/** Écrit un champ et retire ses alias (une seule source de vérité). */
export function writeField(step: Step, field: StepField, value: Json | undefined): Step {
  const next: Step = { ...step };
  for (const alias of field.aliases || []) delete next[alias];
  if (value === undefined) delete next[field.key];
  else next[field.key] = value;
  return next;
}
