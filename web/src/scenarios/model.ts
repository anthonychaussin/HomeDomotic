/**
 * Modèle d’édition sans perte : on travaille directement sur l’arbre JSON du scénario.
 * Toute clé inconnue est conservée telle quelle.
 */
import { enumOptions, readField, stepDef, type Catalog, type Json, type Section, type Step } from "./catalog.ts";

export type Scenario = { [key: string]: Json };
/** Condition : feuille `{kind,…}` ou groupe `{all:[…]}` / `{any:[…]}` / `{not:{…}}`. */
export type Condition = { [key: string]: Json };
/** Chemin dans l’arbre de conditions, ex. `["all", 1, "not"]` (format renvoyé par l’historique). */
export type ConditionPath = (string | number)[];

const isObject = (v: unknown): v is { [key: string]: Json } => typeof v === "object" && v !== null && !Array.isArray(v);

export function clone<T>(value: T): T {
  return JSON.parse(JSON.stringify(value)) as T;
}

export function triggersOf(s: Scenario): Step[] {
  if (Array.isArray(s.triggers) && s.triggers.length) return s.triggers.filter(isObject) as Step[];
  return isObject(s.trigger) ? [s.trigger as Step] : [];
}

/** Conditions racine en objet ; accepte l’ancien format web (tableau) et l’absence. */
export function conditionsOf(s: Scenario): Condition {
  const c = s.conditions;
  if (Array.isArray(c)) return { all: c };
  if (isObject(c)) return c;
  return { all: [] };
}

export function actionsOf(s: Scenario): Step[] {
  return Array.isArray(s.actions) ? (s.actions.filter(isObject) as Step[]) : [];
}

export function withTriggers(s: Scenario, triggers: Step[]): Scenario {
  const next: Scenario = { ...s, triggers };
  if (triggers.length) next.trigger = triggers[0];
  else delete next.trigger;
  return next;
}

export function withConditions(s: Scenario, conditions: Condition): Scenario {
  return { ...s, conditions };
}

export function withActions(s: Scenario, actions: Step[]): Scenario {
  return { ...s, actions };
}

/** Forme attendue par le serveur : `schemaVersion`, `triggers[]` + `trigger` (compat), `conditions` objet. */
export function normalizeForSave(s: Scenario): Scenario {
  const out = clone(s);
  out.schemaVersion = 1;
  out.name = typeof out.name === "string" ? out.name.trim() : "";
  out.enabled = out.enabled !== false;
  const triggers = triggersOf(out);
  out.triggers = triggers;
  if (triggers.length) out.trigger = triggers[0];
  out.conditions = conditionsOf(out);
  out.actions = actionsOf(out);
  return out;
}

export function emptyScenario(): Scenario {
  return {
    schemaVersion: 1,
    name: "",
    enabled: true,
    triggers: [{ kind: "manual.only" }],
    trigger: { kind: "manual.only" },
    conditions: { all: [] },
    actions: [],
  };
}

export function isManual(s: Scenario) {
  return triggersOf(s).some((t) => t.kind === "manual.only");
}

export function isArchived(s: Scenario) {
  return typeof s.name === "string" && s.name.startsWith("[archivé]");
}

// ── Conditions : groupes et chemins ─────────────────────────────────────────

export type GroupKind = "all" | "any";

export function groupKind(c: Condition): GroupKind | "not" | "leaf" {
  if (Array.isArray(c.all)) return "all";
  if (Array.isArray(c.any)) return "any";
  if (isObject(c.not)) return "not";
  return "leaf";
}

export function childrenOf(c: Condition): Condition[] {
  const kind = groupKind(c);
  if (kind === "all" || kind === "any") return (c[kind] as Json[]).filter(isObject) as Condition[];
  return [];
}

/** Résout un chemin d’historique (`["all",1,"not"]`) vers la condition visée. */
export function conditionAt(root: Condition, path: ConditionPath): Condition | undefined {
  let node: Json | undefined = root;
  for (const segment of path) {
    if (node === undefined || node === null) return undefined;
    if (typeof segment === "number") node = Array.isArray(node) ? node[segment] : undefined;
    else node = isObject(node) ? node[segment] : undefined;
  }
  return isObject(node) ? node : undefined;
}

export function samePath(a: ConditionPath | undefined, b: ConditionPath | undefined) {
  return !!a && !!b && a.length === b.length && a.every((s, i) => s === b[i]);
}

// ── Attente d’événement (`wait.event`) ──────────────────────────────────────

const AWAIT_FIELDS = ["deviceId", "property", "operator", "value", "networkDeviceId"] as const;

/** Événements attendus, qu’ils soient en `awaitAny` ou en forme simple `awaitKind`. */
export function awaitTriggers(action: Step): Step[] {
  if (Array.isArray(action.awaitAny) && action.awaitAny.length) return action.awaitAny.filter(isObject) as Step[];
  if (typeof action.awaitKind === "string" && action.awaitKind) {
    const t: Step = { kind: action.awaitKind };
    for (const key of AWAIT_FIELDS) if (action[key] !== undefined) t[key] = action[key];
    return [t];
  }
  return [];
}

/** Réécrit les événements attendus : forme simple pour un seul, `awaitAny` au-delà. */
export function withAwaitTriggers(action: Step, triggers: Step[]): Step {
  const next: Step = { ...action };
  delete next.awaitAny;
  delete next.awaitKind;
  for (const key of AWAIT_FIELDS) delete next[key];
  if (triggers.length === 1) {
    const [t] = triggers;
    next.awaitKind = t.kind;
    for (const key of AWAIT_FIELDS) if (t[key] !== undefined) next[key] = t[key];
  } else if (triggers.length > 1) {
    next.awaitAny = triggers;
  }
  return next;
}

/** Condition « seulement si » d’une action (`when`, ou l’alias historique `if`). */
export function actionWhenKey(action: Step): "when" | "if" {
  return action.when === undefined && action.if !== undefined ? "if" : "when";
}

// ── Validation (miroir des bornes de ConfigValidator, via le catalogue) ──────

export type Problem = { where: string; message: string };

export function validateStep(catalog: Catalog, section: Section, step: Step): string[] {
  const def = stepDef(catalog, section, step.kind);
  if (!def) return [];
  const errors: string[] = [];
  for (const field of def.fields) {
    const value = readField(step, field);
    const missing = value === undefined || value === null || value === "";
    switch (field.type) {
      case "device":
      case "room":
      case "network":
      case "session":
        if (field.required && missing) errors.push(`${field.label} à choisir`);
        break;
      case "compare":
      case "weatherCompare":
        if (!step.property) errors.push("Propriété à choisir");
        if (step.value === undefined || step.value === null || step.value === "") errors.push("Valeur à saisir");
        else if (step.operator !== "eq" && typeof step.value !== "number") errors.push("La comparaison demande un nombre");
        break;
      case "command":
        if (!step.property) errors.push("Commande à choisir");
        if (step.value === undefined || step.value === null || step.value === "") errors.push("Valeur à saisir");
        break;
      case "awaitEvents": {
        const list = awaitTriggers(step);
        if (!list.length) errors.push("Événement attendu à choisir");
        if (list.length > 8) errors.push("8 événements attendus au maximum");
        for (const t of list) for (const e of validateStep(catalog, "triggers", t)) errors.push(`Événement attendu : ${e}`);
        break;
      }
      case "number":
      case "level":
      case "offset":
        if (missing) {
          if (field.required) errors.push(`${field.label} à saisir`);
        } else if (typeof value !== "number" || !Number.isFinite(value)) errors.push(`${field.label} : nombre attendu`);
        else if ((field.min !== undefined && value < field.min) || (field.max !== undefined && value > field.max))
          errors.push(`${field.label} entre ${field.min} et ${field.max}${field.unit ? " " + field.unit : ""}`);
        break;
      case "time":
        if (typeof value !== "string" || !/^([01]\d|2[0-3]):[0-5]\d$/.test(value)) errors.push(`${field.label} : heure HH:mm`);
        break;
      case "text":
        if (field.required && (typeof value !== "string" || !value.trim())) errors.push(`${field.label} à saisir`);
        else if (field.max && typeof value === "string" && value.length > field.max) errors.push(`${field.label} : ${field.max} caractères max`);
        break;
      case "enum":
        if (field.required && missing) errors.push(`${field.label} à choisir`);
        else if (!missing && field.optionsRef !== "triggerKinds" && !enumOptions(catalog, field).some((o) => o.value === value))
          errors.push(`${field.label} : valeur inconnue`);
        break;
      case "bool":
        break;
    }
  }
  return errors;
}

function validateConditionTree(catalog: Catalog, c: Condition, where: string, depth: number, out: Problem[]) {
  if (depth > 5) {
    out.push({ where, message: "Conditions trop imbriquées (5 niveaux max)" });
    return;
  }
  const kind = groupKind(c);
  if (kind === "all" || kind === "any") {
    const children = childrenOf(c);
    if (children.length > 20) out.push({ where, message: "20 conditions max par groupe" });
    children.forEach((child, i) => validateConditionTree(catalog, child, `${where} › ${i + 1}`, depth + 1, out));
    return;
  }
  if (kind === "not") return validateConditionTree(catalog, c.not as Condition, where, depth + 1, out);
  for (const message of validateStep(catalog, "conditions", c as Step)) out.push({ where, message });
}

export function validateScenario(catalog: Catalog, s: Scenario): Problem[] {
  const out: Problem[] = [];
  if (typeof s.name !== "string" || !s.name.trim()) out.push({ where: "Nom", message: "Nom requis" });
  else if (s.name.trim().length > 100) out.push({ where: "Nom", message: "100 caractères max" });
  const triggers = triggersOf(s);
  if (!triggers.length) out.push({ where: "Quand", message: "Au moins un déclencheur" });
  if (triggers.length > 10) out.push({ where: "Quand", message: "10 déclencheurs max" });
  triggers.forEach((t, i) => validateStep(catalog, "triggers", t).forEach((message) => out.push({ where: `Quand ${i + 1}`, message })));
  validateConditionTree(catalog, conditionsOf(s), "Si", 0, out);
  const actions = actionsOf(s);
  if (!actions.length) out.push({ where: "Alors", message: "Au moins une action" });
  if (actions.length > 20) out.push({ where: "Alors", message: "20 actions max" });
  actions.forEach((a, i) => {
    validateStep(catalog, "actions", a).forEach((message) => out.push({ where: `Action ${i + 1}`, message }));
    const when = a[actionWhenKey(a)];
    if (isObject(when)) validateConditionTree(catalog, when, `Action ${i + 1} › seulement si`, 0, out);
  });
  if (actions.some((a) => a.kind === "room.regulate_lux")) {
    const sensor = actions[0]?.sensorId;
    const ok = actions.length === 1 && triggers.some((t) => t.kind === "sensor.lux" && t.deviceId === sensor);
    if (!ok)
      out.push({ where: "Alors", message: "La régulation doit être la seule action, déclenchée par une mesure du même capteur" });
  }
  return out;
}
