/** Réglages du réveil (config « settings », clé wakeUp) : mêmes valeurs par défaut que WakeUpSettings côté Pi. */
export type WakeUp = { from: string; to: string; minNightMinutes: number };

export const DEFAULT_WAKE_UP: WakeUp = { from: "05:00", to: "18:00", minNightMinutes: 120 };
export const NIGHT_DELAYS = [0, 30, 60, 90, 120, 180, 240, 360];

export function parseWakeUp(settings: Record<string, unknown> | undefined): WakeUp {
  return { ...DEFAULT_WAKE_UP, ...((settings?.wakeUp as Partial<WakeUp>) || {}) };
}

export function wakeUpError(w: WakeUp): string {
  if (!w.from || !w.to) return "Indiquez les deux heures.";
  return w.from < w.to ? "" : "L’heure de début doit précéder l’heure de fin.";
}

export function delayLabel(minutes: number): string {
  if (minutes === 0) return "Aucun";
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  if (!hours) return `${rest} min`;
  return rest ? `${hours} h ${String(rest).padStart(2, "0")}` : `${hours} h`;
}
