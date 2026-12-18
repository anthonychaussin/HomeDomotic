/** « Que s’est-il passé ? » : exécutions, déclenchements bloqués par une condition, attente en cours. */
import type { ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { api } from "../lib/api";
import { conditionAt, conditionsOf, type ConditionPath, type Scenario } from "./model";
import { conditionSentence } from "./sentence";
import { useScenarioEnv } from "./context";

export type HistoryStep = { index: number; kind: string; label: string; status: string; reason?: string | null; waitUntil?: string | null };
export type ScenarioHistoryData = {
  ignoredByEngine?: string | null;
  runs: { eventKey: string; startedAt: string; status: string; details: string }[];
  blocked: { at: string; lastAt: string; eventKind: string; path: ConditionPath; conditionKind: string; repeats: number }[];
  live: { eventKey: string; status: string; updatedAt: string; steps: HistoryStep[] }[];
};

export function useScenarioHistory(id: string | undefined) {
  return useQuery({
    queryKey: ["scenario-history", id],
    queryFn: () => api<ScenarioHistoryData>(`automations/${id}/history`),
    enabled: !!id,
    refetchInterval: 8000,
  });
}

const STATUS: Record<string, { icon: string; label: string; tone: string }> = {
  started: { icon: "▶", label: "en cours", tone: "text-[#9fd3ff]" },
  done: { icon: "✓", label: "terminé", tone: "text-[#8fe3a8]" },
  waiting: { icon: "⏳", label: "en attente", tone: "text-[#ffd39a]" },
  aborted: { icon: "⛔", label: "interrompu", tone: "text-[#ff9fb0]" },
  failed: { icon: "✖", label: "échec", tone: "text-[#ff6b81]" },
  timed_out: { icon: "⌛", label: "délai dépassé", tone: "text-[#ffb37a]" },
};

function time(iso: string) {
  const d = new Date(iso);
  const today = new Date();
  const sameDay = d.toDateString() === today.toDateString();
  return d.toLocaleString("fr-FR", sameDay ? { hour: "2-digit", minute: "2-digit" } : { day: "2-digit", month: "2-digit", hour: "2-digit", minute: "2-digit" });
}

function detailsText(raw: string): string {
  try {
    const v = JSON.parse(raw);
    if (typeof v === "string") return v;
    if (v && typeof v === "object") {
      if (v.source === "manual") return "Lancé à la main";
      if (typeof v.deviceId === "string") return "";
    }
  } catch {
    return raw;
  }
  return "";
}

export function ScenarioHistory({
  data,
  scenario,
  onShowBlocked,
}: {
  data: ScenarioHistoryData | undefined;
  scenario: Scenario;
  onShowBlocked: (path: ConditionPath | undefined) => void;
}) {
  const env = useScenarioEnv();
  if (!data) return <p className="m-0 text-sm text-[var(--muted)]">Chargement de l’historique…</p>;
  type Row = { at: string; node: ReactNode };
  const rows: Row[] = [];
  for (const r of data.runs) {
    const s = STATUS[r.status] || { icon: "•", label: r.status, tone: "" };
    const text = detailsText(r.details);
    rows.push({
      at: r.startedAt,
      node: (
        <>
          <span className={`w-5 text-center ${s.tone}`}>{s.icon}</span>
          <span className="tabular-nums text-[var(--muted)] w-24 shrink-0">{time(r.startedAt)}</span>
          <span className="min-w-0">
            <strong className={`font-semibold ${s.tone}`}>{s.label}</strong>
            {text ? <span className="text-[var(--muted)]"> — {text}</span> : null}
          </span>
        </>
      ),
    });
  }
  const root = conditionsOf(scenario);
  for (const b of data.blocked) {
    const condition = conditionAt(root, b.path);
    const text = condition ? conditionSentence(env.catalog, condition, env.names) : `condition « ${b.conditionKind} » (modifiée depuis)`;
    rows.push({
      at: b.lastAt,
      node: (
        <>
          <span className="w-5 text-center text-[#ff9fb0]">⊘</span>
          <span className="tabular-nums text-[var(--muted)] w-24 shrink-0">{time(b.lastAt)}</span>
          <button type="button" className="min-w-0 text-left bg-transparent border-0 p-0 text-[var(--text)] cursor-pointer" onClick={() => onShowBlocked(condition ? b.path : undefined)}>
            <strong className="font-semibold text-[#ff9fb0]">bloqué</strong> par « {text} »
            {b.repeats > 1 ? <span className="text-[var(--muted)]"> · {b.repeats} fois depuis {time(b.at)}</span> : null}
            <span className="text-xs text-[var(--accent)] ml-1.5">voir</span>
          </button>
        </>
      ),
    });
  }
  rows.sort((a, b) => b.at.localeCompare(a.at));
  return (
    <div>
      {rows.length ? (
        <ul className="m-0 p-0 list-none grid gap-1.5 text-sm">
          {rows.slice(0, 25).map((r, i) => (
            <li key={i} className="flex items-start gap-2">
              {r.node}
            </li>
          ))}
        </ul>
      ) : (
        <p className="m-0 text-sm text-[var(--muted)]">Rien depuis le dernier démarrage du serveur (ni exécution, ni déclenchement bloqué).</p>
      )}
      <p className="m-0 mt-3 text-xs text-[var(--muted)]">
        Les déclenchements bloqués sont gardés en mémoire jusqu’au prochain redémarrage ou à la prochaine modification du scénario.
      </p>
    </div>
  );
}

/** Étapes actuellement en cours / en attente, pour les marquer dans la timeline. */
export function liveMarks(data: ScenarioHistoryData | undefined) {
  const active = data?.live.find((l) => l.status === "waiting" || l.status === "running");
  if (!active) return [];
  return active.steps
    .filter((s) => s.status === "waiting" || s.status === "running")
    .map((s) => ({
      index: s.index,
      status: s.status,
      label:
        s.status === "waiting"
          ? `En attente ici${s.waitUntil ? ` (au plus tard ${time(s.waitUntil)})` : ""}`
          : "En cours d’exécution",
    }));
}
