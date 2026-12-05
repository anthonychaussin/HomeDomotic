import { useEffect, useState } from "react";
import { api } from "../lib/api";
import { Btn, Input, Muted } from "./primitives";

const DAYS = [
  { id: 1, label: "Lun" },
  { id: 2, label: "Mar" },
  { id: 3, label: "Mer" },
  { id: 4, label: "Jeu" },
  { id: 5, label: "Ven" },
  { id: 6, label: "Sam" },
  { id: 7, label: "Dim" },
];

type Window = { days: number[]; start: string; end: string; enabled: boolean };

type Schedule = {
  deviceId: string;
  enabled: boolean;
  windows: Window[];
};

const emptyWindow = (): Window => ({
  days: [1, 2, 3, 4, 5, 6, 7],
  start: "08:00",
  end: "22:00",
  enabled: true,
});

export function PowerScheduleEditor({
  deviceId,
  scheduleId,
  initial,
  onSaved,
}: {
  deviceId: string;
  scheduleId?: string | null;
  initial?: { enabled?: boolean; windows?: Window[] } | null;
  onSaved?: () => void;
}) {
  const [enabled, setEnabled] = useState(initial?.enabled !== false);
  const [windows, setWindows] = useState<Window[]>(initial?.windows?.length ? initial.windows : [emptyWindow()]);
  const [msg, setMsg] = useState("");
  const [id, setId] = useState(scheduleId || "");

  useEffect(() => {
    if (initial) {
      setEnabled(initial.enabled !== false);
      setWindows(initial.windows?.length ? initial.windows : [emptyWindow()]);
    }
  }, [initial]);

  async function save() {
    setMsg("Enregistrement…");
    const body: Schedule = { deviceId, enabled, windows };
    try {
      if (id) await api(`config/${id}`, "PUT", { kind: "device_schedule", data: body });
      else {
        const saved = await api<{ id: string }>("config", "POST", { kind: "device_schedule", data: body });
        setId(saved.id);
      }
      setMsg("Planning enregistré");
      onSaved?.();
    } catch (e) {
      setMsg(e instanceof Error ? e.message : "Erreur");
    }
  }

  return (
    <div className="mt-4 pt-4 border-t border-[var(--line)]">
      <div className="flex items-center justify-between gap-3 mb-3">
        <h4 className="m-0">Période d’allumage</h4>
        <Btn variant={enabled ? "primary" : "ghost"} className="min-h-9 text-sm" onClick={() => setEnabled((v) => !v)}>
          {enabled ? "Activé" : "Désactivé"}
        </Btn>
      </div>
      <Muted>Allume automatiquement dans ces plages (heure locale). Hors plage : éteint.</Muted>
      <div className="grid gap-3 mt-3">
        {windows.map((w, i) => (
          <div key={i} className="rounded-[12px] border border-[var(--line)] p-3 bg-[#1a1218]">
            <div className="flex flex-wrap gap-1.5 mb-2">
              {DAYS.map((d) => {
                const on = w.days.includes(d.id);
                return (
                  <button
                    key={d.id}
                    type="button"
                    className={`min-h-9 min-w-10 px-2 rounded-lg text-sm font-semibold border ${
                      on ? "bg-[var(--btn)] text-white border-transparent" : "bg-transparent text-[var(--muted)] border-[var(--line)]"
                    }`}
                    onClick={() =>
                      setWindows((all) =>
                        all.map((x, j) =>
                          j === i
                            ? {
                                ...x,
                                days: on ? x.days.filter((n) => n !== d.id) : [...x.days, d.id].sort(),
                              }
                            : x
                        )
                      )
                    }
                  >
                    {d.label}
                  </button>
                );
              })}
            </div>
            <div className="grid grid-cols-2 gap-2">
              <label className="text-sm text-[var(--muted)]">
                Début
                <Input
                  type="time"
                  value={w.start}
                  onChange={(e) => setWindows((all) => all.map((x, j) => (j === i ? { ...x, start: e.target.value } : x)))}
                />
              </label>
              <label className="text-sm text-[var(--muted)]">
                Fin
                <Input
                  type="time"
                  value={w.end}
                  onChange={(e) => setWindows((all) => all.map((x, j) => (j === i ? { ...x, end: e.target.value } : x)))}
                />
              </label>
            </div>
            {windows.length > 1 ? (
              <Btn
                variant="ghost"
                className="min-h-9 text-sm mt-2"
                onClick={() => setWindows((all) => all.filter((_, j) => j !== i))}
              >
                Retirer cette plage
              </Btn>
            ) : null}
          </div>
        ))}
      </div>
      <div className="flex flex-wrap gap-2 mt-3">
        <Btn variant="ghost" className="min-h-9 text-sm" onClick={() => setWindows((w) => [...w, emptyWindow()])}>
          Ajouter une plage
        </Btn>
        <Btn className="min-h-9 text-sm" onClick={save}>
          Enregistrer
        </Btn>
      </div>
      {msg ? <Muted>{msg}</Muted> : null}
    </div>
  );
}
