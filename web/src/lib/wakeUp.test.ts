import assert from "node:assert/strict";
import test from "node:test";
import { DEFAULT_WAKE_UP, delayLabel, parseWakeUp, wakeUpError } from "./wakeUp.ts";

test("un réglage absent garde sa valeur par défaut", () => {
  assert.deepEqual(parseWakeUp(undefined), DEFAULT_WAKE_UP);
  assert.deepEqual(parseWakeUp({ wakeUp: { from: "04:00" } }), { ...DEFAULT_WAKE_UP, from: "04:00" });
});

test("la plage doit être dans l’ordre", () => {
  assert.equal(wakeUpError(DEFAULT_WAKE_UP), "");
  assert.notEqual(wakeUpError({ ...DEFAULT_WAKE_UP, from: "19:00" }), "");
  assert.notEqual(wakeUpError({ ...DEFAULT_WAKE_UP, to: "" }), "");
});

test("les délais sont lisibles", () => {
  assert.deepEqual([0, 30, 90, 120].map(delayLabel), ["Aucun", "30 min", "1 h 30", "2 h"]);
});
