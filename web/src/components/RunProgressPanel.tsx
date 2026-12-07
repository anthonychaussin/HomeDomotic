import { useEffect, useState } from "react";
import { api } from "../lib/api";
import { Card, Muted } from "../ui/primitives";

type Step = {
  index: number;
  kind: string;
  label: string;
  status: string;
  reason?: string | null;
  startedAt?: string | null;
  finishedAt?: string | null;
  waitUntil?: string | null;
};

type Progress = {
  eventKey: string;
  scenarioName: string;
  status: string;
  steps: Step[];
  updatedAt: string;
};

function statusLabel(s: string) {
  switch (s) {
    case "pending":
      return "en attente";
    case "running":
      return "en cours";
    case "waiting":
      return "pause";
    case "done":
      return "fait";
    case "skipped":
      return "ignorée";
    case "failed":
      return "échec";
    case "aborted":
      return "interrompu";
    default:
      return s;
  }
}

function Countdown({ until }: { until?: string | null }) {
  const [left, setLeft] = useState<number | null>(null);
  useEffect(() => {
    if (!until) {
      setLeft(null);
      return;
    }
    const tick = () => {
      const ms = new Date(until).getTime() - Date.now();
      setLeft(Math.max(0, Math.ceil(ms / 1000)));
    };
    tick();
    const id = setInterval(tick, 250);
    return () => clearInterval(id);
  }, [until]);
  if (left == null) return null;
  return <span className="tabular-nums"> · {left}s</span>;
}

export function RunProgressPanel({
  eventKey,
  active,
  onDone,
}: {
  eventKey: string | null;
  active?: boolean;
  onDone?: () => void;
}) {
  const [progress, setProgress] = useState<Progress | null>(null);

  useEffect(() => {
    if (!eventKey) {
      setProgress(null);
      return;
    }
    let stop = false;
    const poll = async () => {
      try {
        const p = await api<Progress>(`runs/live/${encodeURIComponent(eventKey)}`);
        if (stop) return;
        setProgress(p);
        if (p.status === "done" || p.status === "failed" || p.status === "aborted") onDone?.();
      } catch {
        /* pas encore prêt */
      }
    };
    poll();
    const id = setInterval(poll, 1000);
    return () => {
      stop = true;
      clearInterval(id);
    };
  }, [eventKey, onDone]);

  useEffect(() => {
    if (eventKey || !active) return;
    let stop = false;
    const poll = async () => {
      try {
        const list = await api<Progress[]>("runs/live");
        if (stop || !list?.length) return;
        setProgress(list[0]);
      } catch {
        /* ignore */
      }
    };
    poll();
    const id = setInterval(poll, 1000);
    return () => {
      stop = true;
      clearInterval(id);
    };
  }, [eventKey, active]);

  if (!progress) return null;

  return (
    <Card className="mt-3">
      <strong className="text-sm block mb-1">{progress.scenarioName}</strong>
      <Muted>Déroulement · {statusLabel(progress.status)}</Muted>
      <ol className="mt-3 grid gap-2 list-none p-0 m-0">
        {progress.steps.map((s) => (
          <li key={s.index} className="text-sm flex gap-2 items-start">
            <span className="text-[var(--muted)] w-5 shrink-0">{s.index + 1}.</span>
            <div className="min-w-0">
              <div>
                {s.label}{" "}
                <span className="text-[var(--muted)]">
                  ({statusLabel(s.status)}
                  {s.status === "waiting" || s.status === "running" ? <Countdown until={s.waitUntil} /> : null})
                </span>
              </div>
              {s.reason ? <Muted>{s.reason}</Muted> : null}
            </div>
          </li>
        ))}
      </ol>
    </Card>
  );
}
