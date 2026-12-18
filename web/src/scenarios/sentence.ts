/** Phrases en français, générées depuis le catalogue : ce que fait chaque étape et le scénario entier. */
import { enumOptions, readField, stepDef, type Catalog, type Json, type Section, type Step, type StepField } from "./catalog.ts";
import { actionWhenKey, actionsOf, awaitTriggers, childrenOf, conditionsOf, groupKind, triggersOf, type Condition, type Scenario } from "./model.ts";

export type Names = {
  device: (id: string) => string | undefined;
  room: (id: string) => string | undefined;
  network: (id: string) => string | undefined;
};

export const NO_NAMES: Names = { device: () => undefined, room: () => undefined, network: () => undefined };

export const EVENT_DEVICE = "$event";

const PROPERTY_LABELS: Record<string, string> = {
  state: "état",
  occupancy: "présence",
  presence: "présence",
  contact: "contact",
  illuminance: "luminosité",
  illuminance_lux: "luminosité",
  temperature: "température",
  humidity: "humidité",
  brightness: "luminosité",
  color_temp: "température de blanc",
  position: "ouverture",
  battery: "batterie",
  action: "bouton",
  power: "puissance",
  occupied_heating_setpoint: "consigne de chauffage",
  water_leak: "fuite d’eau",
  smoke: "fumée",
  vibration: "vibration",
};

const PROPERTY_UNITS: Record<string, string> = {
  illuminance: "lx",
  illuminance_lux: "lx",
  temperature: "°C",
  humidity: "%",
  position: "%",
  battery: "%",
  power: "W",
  occupied_heating_setpoint: "°C",
};

export function propertyLabel(property: unknown) {
  return typeof property === "string" ? PROPERTY_LABELS[property] || property.replace(/_/g, " ") : "?";
}

/** Phrase naturelle pour les cas binaires courants (présence détectée, porte ouverte…). */
export function binaryPhrase(property: string, value: Json): string | undefined {
  if (typeof value !== "boolean" && value !== "ON" && value !== "OFF") return undefined;
  const on = value === true || value === "ON";
  switch (property) {
    case "occupancy":
    case "presence":
      return on ? "présence détectée" : "plus de présence";
    case "contact":
      return on ? "fermé" : "ouvert";
    case "state":
      return on ? "allumé" : "éteint";
    case "water_leak":
      return on ? "fuite détectée" : "pas de fuite";
    case "smoke":
      return on ? "fumée détectée" : "pas de fumée";
    case "vibration":
      return on ? "vibration détectée" : "plus de vibration";
  }
  return undefined;
}

export function valueLabel(value: Json | undefined, unit?: string): string {
  if (value === true) return "oui";
  if (value === false) return "non";
  if (value === "ON") return "allumé";
  if (value === "OFF") return "éteint";
  if (value === "OPEN") return "ouvert";
  if (value === "CLOSE") return "fermé";
  if (value === undefined || value === null || value === "") return "?";
  if (typeof value === "object") return JSON.stringify(value);
  return unit ? `${value} ${unit}` : String(value);
}

export function comparePhrase(catalog: Catalog, step: Step, unit?: string, label?: string): string {
  const property = typeof step.property === "string" ? step.property : "";
  if (!property) return "mesure à choisir";
  const op = typeof step.operator === "string" ? step.operator : "eq";
  if (op === "eq") {
    const binary = binaryPhrase(property, step.value);
    if (binary) return binary;
  }
  const opLabel = catalog.operators[op]?.label || op;
  return `${label || propertyLabel(property)} ${opLabel} ${valueLabel(step.value, unit ?? PROPERTY_UNITS[property])}`;
}

function commandPhrase(step: Step): string {
  const property = typeof step.property === "string" ? step.property : "";
  const value = step.value;
  if (property === "state") {
    if (value === "ON") return "allumer";
    if (value === "OFF") return "éteindre";
    if (value === "TOGGLE") return "inverser";
    if (value === "OPEN") return "ouvrir";
    if (value === "CLOSE") return "fermer";
    if (value === "STOP") return "arrêter";
  }
  if (property === "brightness" && typeof value === "number") return `luminosité à ${Math.round((value / 254) * 100)} %`;
  if (property === "position" && typeof value === "number") return `ouvrir à ${value} %`;
  if (property === "color" && value && typeof value === "object" && !Array.isArray(value) && typeof value.hex === "string")
    return `couleur ${value.hex}`;
  return `${propertyLabel(property)} → ${valueLabel(value, PROPERTY_UNITS[property])}`;
}

function nameOr(id: Json | undefined, lookup: (id: string) => string | undefined, missing: string) {
  if (typeof id !== "string" || !id) return missing;
  return lookup(id) || id;
}

function formatField(catalog: Catalog, field: StepField, step: Step, names: Names): string {
  const value = readField(step, field);
  switch (field.type) {
    case "device":
      if (value === EVENT_DEVICE) return "l’appareil déclencheur";
      return nameOr(value, names.device, "un appareil ?");
    case "room":
      return nameOr(value, names.room, "une pièce ?");
    case "network":
      return nameOr(value, names.network, "un téléphone ?");
    case "session":
      return typeof value === "string" && value ? `« ${value.slice(0, 8)} »` : "?";
    case "compare":
      return comparePhrase(catalog, step);
    case "weatherCompare": {
      const p = field.properties?.find((o) => o.value === step.property);
      return comparePhrase(catalog, step, p?.unit, p?.label ? lowerFirst(p.label) : undefined);
    }
    case "command":
      return commandPhrase(step);
    case "awaitEvents": {
      const list = awaitTriggers(step).map((t) => stepSentence(catalog, "triggers", t, names));
      return list.length ? list.map((s) => `« ${s} »`).join(" ou ") : "un événement ?";
    }
    case "number": {
      if (typeof value !== "number") return "?";
      const unit = field.unit === "min" ? "min" : field.unit === "s" ? "s" : field.unit;
      return unit ? `${value} ${unit}` : String(value);
    }
    case "level":
      return typeof value === "number" ? `${Math.round((value / 254) * 100)} %` : "?";
    case "offset":
      if (typeof value !== "number" || value === 0) return "";
      return ` ${value > 0 ? "+" : "−"} ${Math.abs(value)} min`;
    case "time":
      return typeof value === "string" && value ? value : "?";
    case "text":
      return typeof value === "string" ? value : "";
    case "bool":
      return value === true ? field.trueText ?? "oui" : field.falseText ?? "non";
    case "enum": {
      const option = enumOptions(catalog, field).find((o) => o.value === value);
      return option?.label ?? (value === undefined ? "?" : String(value));
    }
  }
  return "?";
}

function capitalize(text: string) {
  return text ? text[0].toUpperCase() + text.slice(1) : text;
}

/**
 * Phrase d’une étape (déclencheur, condition feuille ou action).
 * `inline` : en milieu de phrase (minuscule initiale du texte fixe, jamais des noms d’appareils).
 */
export function stepSentence(catalog: Catalog, section: Section, step: Step, names: Names = NO_NAMES, inline = false): string {
  const def = stepDef(catalog, section, step.kind);
  if (!def) return `${inline ? "é" : "É"}tape avancée « ${String(step.kind ?? "?")} »`;
  const template = inline && def.sentence[0] !== "{" ? lowerFirst(def.sentence) : def.sentence;
  const text = template.replace(/\{(\w+)\}/g, (_, key: string) => {
    const field = def.fields.find((f) => f.key === key);
    return field ? formatField(catalog, field, step, names) : "";
  });
  const clean = text.replace(/\s+/g, " ").trim();
  if (!inline) return capitalize(clean);
  // Placeholder en tête : on ne baisse la casse que d’un libellé fixe (« Allumer »), jamais d’un nom.
  const lead = /^\{(\w+)\}/.exec(def.sentence)?.[1];
  const leadType = lead ? def.fields.find((f) => f.key === lead)?.type : undefined;
  return leadType === "enum" || leadType === "bool" ? lowerFirst(clean) : clean;
}

/** Phrase d’un arbre de conditions (« A et (B ou C) »). Vide si aucune condition. */
export function conditionSentence(catalog: Catalog, c: Condition, names: Names = NO_NAMES, nested = false, inline = false): string {
  const kind = groupKind(c);
  if (kind === "not") return `${inline ? "p" : "P"}as : ${conditionSentence(catalog, c.not as Condition, names, true, true)}`;
  if (kind === "leaf") return stepSentence(catalog, "conditions", c as Step, names, inline);
  const parts = childrenOf(c)
    .map((child, i) => conditionSentence(catalog, child, names, true, inline || i > 0))
    .filter(Boolean);
  if (!parts.length) return "";
  const joined = parts.join(kind === "all" ? " et " : " ou ");
  return nested && parts.length > 1 ? `(${joined})` : joined;
}

function lowerFirst(text: string) {
  return text ? text[0].toLowerCase() + text.slice(1) : text;
}

/** Résumé d’un scénario en une phrase : « Quand A ou B, si C : X, puis Y. » */
export function scenarioSummary(catalog: Catalog, s: Scenario, names: Names = NO_NAMES): string {
  const triggers = triggersOf(s).map((t) => stepSentence(catalog, "triggers", t, names, true));
  const shownTriggers = triggers.length > 3 ? [...triggers.slice(0, 2), `${triggers.length - 2} autres déclencheurs`] : triggers;
  const when = shownTriggers.length ? `Quand ${shownTriggers.join(" ou ")}` : "Sans déclencheur";
  const cond = conditionSentence(catalog, conditionsOf(s), names, false, true);
  const actions = actionsOf(s).map((a) => {
    const text = stepSentence(catalog, "actions", a, names, true);
    const guard = a[actionWhenKey(a)];
    return guard && typeof guard === "object" && !Array.isArray(guard)
      ? `${text} (si ${conditionSentence(catalog, guard as Condition, names, false, true)})`
      : text;
  });
  const then = actions.length ? actions.join(", puis ") : "ne rien faire";
  return `${when}${cond ? `, si ${cond}` : ""}, alors ${then}.`;
}
