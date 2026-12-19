import assert from "node:assert/strict";
import { test } from "node:test";
import { dayMix, hourMix, indexByHour, mixKwh, monthMix, zonedTimeToUtc, type LinkyRow } from "./tempo.ts";

function row(ms: number, tier: number, first: number, last: number): LinkyRow {
  return { hour: new Date(ms).toISOString(), property: `current_tier${tier}_summ_delivered`, first, last };
}

test("range chaque relevé dans son heure locale et son tarif", () => {
  const index = indexByHour([
    row(zonedTimeToUtc(2026, 12, 19, 0), 1, 10, 10.5),
    row(zonedTimeToUtc(2026, 12, 19, 7), 2, 20, 21),
    row(zonedTimeToUtc(2026, 12, 18, 23), 1, 9, 10),
    { ...row(zonedTimeToUtc(2026, 12, 19, 7), 2, 0, 5), property: "apparent_power" },
  ]);
  assert.equal(hourMix(index, 2026, 12, 19, 0)[1], 0.5);
  assert.equal(hourMix(index, 2026, 12, 19, 7)[2], 1);
  assert.equal(mixKwh(dayMix(index, 2026, 12, 19)), 1.5);
  assert.equal(mixKwh(monthMix(index, 2026, 12)), 2.5);
});

test("ignore les deltas aberrants et les heures sans relevé", () => {
  const t = zonedTimeToUtc(2026, 12, 5, 8);
  const index = indexByHour([row(t, 1, 10, 9), row(t, 2, 0, 50), row(t, 3, Number.NaN, 2)]);
  assert.equal(mixKwh(monthMix(index, 2026, 12)), 0);
});

test("compte un jour regroupé en entier, même au-delà du plafond horaire", () => {
  const index = indexByHour([{ ...row(zonedTimeToUtc(2026, 10, 3, 0), 2, 100, 160), daily: true }]);
  assert.equal(mixKwh(dayMix(index, 2026, 10, 3)), 60);
  assert.equal(mixKwh(dayMix(index, 2026, 10, 2)), 0);
});

test("une année complète se calcule sans figer la page", () => {
  const start = zonedTimeToUtc(2026, 1, 1, 0);
  const rows: LinkyRow[] = [];
  for (let h = 0; h < 365 * 24; h++) for (let t = 1; t <= 6; t++) rows.push(row(start + h * 3600000, t, 0, 1));
  const began = performance.now();
  const index = indexByHour(rows);
  let total = 0;
  for (let mo = 1; mo <= 12; mo++) total += mixKwh(monthMix(index, 2026, mo));
  assert.ok(performance.now() - began < 2000);
  assert.equal(total, 365 * 24 * 6);
});
