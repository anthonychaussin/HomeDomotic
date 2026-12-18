import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import { newStep, type Catalog, type Step } from "./catalog.ts";
import {
  awaitTriggers,
  conditionAt,
  normalizeForSave,
  validateScenario,
  withAwaitTriggers,
  type Scenario,
} from "./model.ts";
import { conditionSentence, scenarioSummary, stepSentence, type Names } from "./sentence.ts";

const catalog = JSON.parse(
  readFileSync(new URL("../../../shared/scenario-steps.json", import.meta.url), "utf8")
) as Catalog;

const names: Names = {
  device: (id) => ({ "0xa4c1385f8eca4db4": "Radar Salon", "0x20918a000013399c": "Volet Salon" })[id],
  room: (id) => ({ "23c8d9e9-e764-4a7a-bc6e-22fd49245fb1": "Salon" })[id],
  network: (id) => ({ "11111111-1111-1111-1111-111111111111": "Téléphone Anthony" })[id],
};

/** Forme réelle d’un scénario de production (plusieurs déclencheurs, délais, conditions par action, clé inconnue). */
const real: Scenario = {
  name: "Présence – pièce active",
  enabled: true,
  customFlag: { keep: [1, 2, 3] },
  trigger: { kind: "device.changed", value: true, deviceId: "0xa4c1385f8eca4db4", operator: "eq", property: "presence" },
  triggers: [
    { kind: "device.changed", value: true, deviceId: "0xa4c1385f8eca4db4", operator: "eq", property: "presence" },
    { kind: "device.changed", value: false, deviceId: "0xa4c13827bcfeffff", operator: "eq", property: "contact" },
  ],
  conditions: { all: [] },
  actions: [
    { kind: "wait.delay", seconds: 3 },
    {
      kind: "room.lights",
      state: "ON",
      roomId: "23c8d9e9-e764-4a7a-bc6e-22fd49245fb1",
      when: {
        all: [
          { kind: "device.value", value: true, deviceId: "0xa4c1385f8eca4db4", operator: "eq", property: "presence" },
          { kind: "device.value", value: 20, deviceId: "0x20918a000013399c", operator: "lte", property: "position" },
        ],
      },
    },
    { kind: "light.start_level", deviceId: "$event", value: 127, futureKey: "x" },
    { kind: "room.lights_off_elsewhere", roomId: "23c8d9e9-e764-4a7a-bc6e-22fd49245fb1" },
  ],
};

test("normalizeForSave keeps every existing field (no loss)", () => {
  const saved = normalizeForSave(real);
  assert.equal(saved.schemaVersion, 1);
  assert.deepEqual(saved.customFlag, real.customFlag);
  assert.deepEqual(saved.triggers, real.triggers);
  assert.deepEqual(saved.trigger, (real.triggers as Step[])[0]);
  assert.deepEqual(saved.actions, real.actions);
  assert.deepEqual(saved.conditions, real.conditions);
  assert.equal(saved.name, real.name);
});

test("normalizeForSave repairs the old web format (array conditions, single trigger)", () => {
  const saved = normalizeForSave({
    name: "  Ancien  ",
    enabled: true,
    trigger: { kind: "clock.at", time: "07:00", profile: "all" },
    conditions: [{ kind: "sun.after" }],
    actions: [{ kind: "home.lights.off" }],
  });
  assert.equal(saved.name, "Ancien");
  assert.deepEqual(saved.conditions, { all: [{ kind: "sun.after" }] });
  assert.deepEqual(saved.triggers, [{ kind: "clock.at", time: "07:00", profile: "all" }]);
});

test("wait.event keeps the simple form for one event and switches to awaitAny for several", () => {
  const action: Step = {
    kind: "wait.event",
    awaitKind: "network.enter",
    networkDeviceId: "11111111-1111-1111-1111-111111111111",
    timeoutMinutes: 30,
    onTimeout: "continue",
  };
  const list = awaitTriggers(action);
  assert.deepEqual(list, [{ kind: "network.enter", networkDeviceId: "11111111-1111-1111-1111-111111111111" }]);
  const two = withAwaitTriggers(action, [...list, { kind: "return.motion", deviceId: "0xa4c1385f8eca4db4" }]);
  assert.equal(two.awaitKind, undefined);
  assert.equal(two.networkDeviceId, undefined);
  assert.equal((two.awaitAny as Step[]).length, 2);
  assert.equal(two.timeoutMinutes, 30);
  const back = withAwaitTriggers(two, [list[0]]);
  assert.deepEqual(back, action);
});

test("every catalog step built from defaults has a readable sentence", () => {
  for (const section of ["triggers", "conditions", "actions"] as const)
    for (const kind of Object.keys(catalog[section])) {
      const text = stepSentence(catalog, section, newStep(catalog, section, kind), names);
      assert.ok(text.length > 3, `${section}.${kind}`);
      assert.ok(!text.includes("{"), `${section}.${kind} : ${text}`);
      assert.ok(!text.includes("undefined"), `${section}.${kind} : ${text}`);
    }
});

test("sentences use device and room names and natural phrasing", () => {
  const trigger = (real.triggers as Step[])[0];
  assert.equal(stepSentence(catalog, "triggers", trigger, names), "Radar Salon : présence détectée");
  assert.equal(
    stepSentence(catalog, "actions", { kind: "wait.delay", seconds: 3 }, names),
    "Attendre 3 s"
  );
  assert.equal(
    stepSentence(catalog, "actions", { kind: "light.start_level", deviceId: "$event", value: 127 }, names),
    "Allumer l’appareil déclencheur à 50 %"
  );
  assert.equal(
    conditionSentence(catalog, { all: [{ kind: "sun.after" }, { not: { kind: "mode", value: "away" } }] }, names),
    "Après le lever du soleil et pas : mode Absent"
  );
  assert.equal(
    stepSentence(catalog, "triggers", { kind: "sunset", offsetMinutes: -30 }, names),
    "Au coucher du soleil − 30 min"
  );
  assert.match(stepSentence(catalog, "actions", { kind: "mystery.kind" }), /Étape avancée/);
});

test("scenario summary reads as one sentence with action guards", () => {
  const summary = scenarioSummary(catalog, real, names);
  assert.ok(summary.startsWith("Quand Radar Salon : présence détectée ou 0xa4c13827bcfeffff : ouvert, alors attendre 3 s, puis "), summary);
  assert.ok(summary.includes("allumer les lumières de Salon (si Radar Salon : présence détectée et Volet Salon : ouverture inférieur ou égal à 20 %)"), summary);
  assert.ok(summary.endsWith("."), summary);
});

test("conditionAt resolves history paths", () => {
  const root = { all: [{ kind: "sun.after" }, { not: { kind: "mode", value: "away" } }] };
  assert.deepEqual(conditionAt(root, ["all", 1, "not"]), { kind: "mode", value: "away" });
  assert.deepEqual(conditionAt(root, ["all", 1]), { not: { kind: "mode", value: "away" } });
  assert.deepEqual(conditionAt(root, []), root);
  assert.equal(conditionAt(root, ["any", 0]), undefined);
});

test("validateScenario mirrors server bounds", () => {
  assert.deepEqual(validateScenario(catalog, real), []);
  const problems = validateScenario(catalog, {
    name: "",
    triggers: [{ kind: "clock.at", time: "25:00", profile: "all" }],
    conditions: { all: [] },
    actions: [{ kind: "wait.delay", seconds: 45 }, { kind: "device.set", deviceId: "", property: "state", value: "ON" }],
  });
  const messages = problems.map((p) => `${p.where}: ${p.message}`);
  assert.ok(messages.includes("Nom: Nom requis"), messages.join("\n"));
  assert.ok(messages.includes("Quand 1: Heure : heure HH:mm"), messages.join("\n"));
  assert.ok(messages.includes("Action 1: Durée entre 1 et 30 s"), messages.join("\n"));
  assert.ok(messages.includes("Action 2: Appareil à choisir"), messages.join("\n"));
});

test("wait.delay legacy `minutes` key is read as seconds and rewritten once", async () => {
  const { readField, writeField } = await import("./catalog.ts");
  const field = catalog.actions["wait.delay"].fields[0];
  const legacy: Step = { kind: "wait.delay", minutes: 4 };
  assert.equal(readField(legacy, field), 4);
  assert.deepEqual(writeField(legacy, field, 6), { kind: "wait.delay", seconds: 6 });
});

test("simulation events cross the trigger comparison", async () => {
  const { buildSimEvent, crossing } = await import("./simulate.ts");
  assert.deepEqual(crossing("lt", 50), { before: 51, after: 49 });
  assert.deepEqual(crossing("eq", true), { before: false, after: true });
  assert.deepEqual(crossing("eq", "ON"), { before: "OFF", after: "ON" });
  const e = buildSimEvent({ kind: "device.changed", deviceId: "0x1", property: "illuminance", operator: "lt", value: 50 }, new Date(0));
  assert.deepEqual(e.payload, { deviceId: "0x1", previous: { illuminance: 51 }, current: { illuminance: 49 } });
  assert.equal(buildSimEvent({ kind: "return.motion", deviceId: "0x2" }).kind, "device.changed");
  assert.equal(buildSimEvent({ kind: "clock.at", time: "07:00", profile: "all" }).payload.profile, "weekday");
});
