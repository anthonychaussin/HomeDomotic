/** Affichage température : une décimale, arrondi half-up. Stockage inchangé. */

export function roundTemperatureC(value: number): number {
  return Math.round(value * 10) / 10;
}

/** Ex. 21,99 → « 22,0 » (locale fr-FR). */
export function formatTemperatureC(value: number | null | undefined): string {
  if (value == null || !Number.isFinite(value)) return "—";
  return roundTemperatureC(value).toLocaleString("fr-FR", {
    minimumFractionDigits: 1,
    maximumFractionDigits: 1,
  });
}
