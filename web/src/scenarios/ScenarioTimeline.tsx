/** Vue « timeline » d’un scénario : Quand → Si → Alors. Lecture et édition sur la même vue. */
import { useState, type ReactNode } from "react";
import { iconFor, newStep, stepDef, type Step } from "./catalog";
import { actionWhenKey, actionsOf, conditionsOf, triggersOf, withActions, withConditions, withTriggers, type Condition, type ConditionPath, type Scenario } from "./model";
import { conditionSentence, stepSentence } from "./sentence";
import { useScenarioEnv } from "./context";
import { ConditionTree } from "./ConditionTree";
import { StepEditor } from "./StepEditor";

export type ActionMark = { index: number; status: string; label: string };

type Editing =
  | { section: "triggers"; index: number | null; step: Step }
  | { section: "actions"; index: number | null; insertAt?: number; step: Step };

function Lane({ title, hint, accent, children }: { title: string; hint: string; accent: string; children: ReactNode }) {
  return (
    <section className="relative pl-6 pb-5 last:pb-0">
      <span className="absolute left-[7px] top-3 bottom-0 w-0.5 bg-[var(--line)]" aria-hidden />
      <span className="absolute left-0 top-1.5 w-4 h-4 rounded-full border-2 border-[var(--surface)]" style={{ background: accent }} aria-hidden />
      <h3 className="m-0 text-sm font-extrabold tracking-widest uppercase" style={{ color: accent }}>
        {title} <span className="normal-case tracking-normal font-semibold text-[var(--muted)]">· {hint}</span>
      </h3>
      <div className="mt-2">{children}</div>
    </section>
  );
}

function RowButton({ onClick, title, children, danger, disabled }: { onClick: () => void; title: string; children: ReactNode; danger?: boolean; disabled?: boolean }) {
  return (
    <button
      type="button"
      title={title}
      aria-label={title}
      disabled={disabled}
      onClick={onClick}
      className={`w-8 h-8 rounded-lg text-sm disabled:opacity-30 ${danger ? "text-[#ff9fb0] hover:bg-[#5a2030]" : "text-[var(--muted)] hover:bg-[var(--surface2)] hover:text-[var(--text)]"}`}
    >
      {children}
    </button>
  );
}

export function ScenarioTimeline({
  scenario,
  onChange,
  readOnly,
  blockedPath,
  actionMarks = [],
}: {
  scenario: Scenario;
  onChange: (s: Scenario) => void;
  readOnly?: boolean;
  blockedPath?: ConditionPath;
  actionMarks?: ActionMark[];
}) {
  const env = useScenarioEnv();
  const { catalog, names } = env;
  const [editing, setEditing] = useState<Editing | null>(null);
  const triggers = triggersOf(scenario);
  const actions = actionsOf(scenario);
  const conditions = conditionsOf(scenario);

  const setTriggers = (next: Step[]) => onChange(withTriggers(scenario, next));
  const setActions = (next: Step[]) => onChange(withActions(scenario, next));
  const move = (i: number, delta: number) => {
    const next = [...actions];
    const [item] = next.splice(i, 1);
    next.splice(i + delta, 0, item);
    setActions(next);
  };
  const defaultDevice = env.devices[0]?.id;

  return (
    <div>
      <Lane title="Quand" hint={triggers.length > 1 ? "l’un de ces événements" : "cet événement"} accent="#ff9f6e">
        <ul className="m-0 p-0 list-none grid gap-1.5">
          {triggers.map((t, i) => (
            <li key={i} className="flex items-center gap-2 rounded-xl px-3 py-2 bg-[#ffffff08] border border-[var(--line)]">
              {i > 0 ? <span className="text-[11px] font-bold uppercase text-[var(--muted)]">ou</span> : null}
              <button
                type="button"
                disabled={readOnly}
                className="flex-1 min-w-0 text-left bg-transparent border-0 p-0 text-[var(--text)] enabled:cursor-pointer"
                onClick={() => setEditing({ section: "triggers", index: i, step: t })}
              >
                <span className="mr-2">{iconFor(stepDef(catalog, "triggers", t.kind))}</span>
                {stepSentence(catalog, "triggers", t, names)}
              </button>
              {!readOnly && triggers.length > 1 ? (
                <RowButton title="Retirer ce déclencheur" danger onClick={() => setTriggers(triggers.filter((_, j) => j !== i))}>
                  ✕
                </RowButton>
              ) : null}
            </li>
          ))}
        </ul>
        {!readOnly && triggers.length < 10 ? (
          <button
            type="button"
            className="mt-2 text-sm text-[var(--accent)]"
            onClick={() => setEditing({ section: "triggers", index: null, step: newStep(catalog, "triggers", "device.changed", { deviceId: defaultDevice }) })}
          >
            + Ajouter un déclencheur
          </button>
        ) : null}
      </Lane>

      <Lane title="Si" hint={conditionSentence(catalog, conditions) ? "ces conditions sont réunies" : "toujours"} accent="#e7a5ff">
        <ConditionTree value={conditions} readOnly={readOnly} highlight={blockedPath} onChange={(c: Condition) => onChange(withConditions(scenario, c))} />
      </Lane>

      <Lane title="Alors" hint={actions.length > 1 ? "dans l’ordre" : "faire"} accent="#ff6b8a">
        <ol className="m-0 p-0 list-none grid gap-1">
          {actions.map((a, i) => {
            const def = stepDef(catalog, "actions", a.kind);
            const guard = a[actionWhenKey(a)];
            const guardText = guard && typeof guard === "object" && !Array.isArray(guard) ? conditionSentence(catalog, guard as Condition, names) : "";
            const mark = actionMarks.find((m) => m.index === i);
            const isWait = a.kind === "wait.delay" || a.kind === "wait.event";
            return (
              <li key={i}>
                {!readOnly && i > 0 ? (
                  <button
                    type="button"
                    className="block w-full text-center text-[11px] leading-4 text-transparent hover:text-[var(--accent)] focus:text-[var(--accent)]"
                    onClick={() => setEditing({ section: "actions", index: null, insertAt: i, step: newStep(catalog, "actions", "wait.delay") })}
                  >
                    + insérer ici
                  </button>
                ) : null}
                <div
                  className={`flex flex-wrap sm:flex-nowrap items-start gap-x-2 gap-y-1 rounded-xl px-3 py-2 border ${
                    mark ? "border-[#ffd39a] bg-[#3a2a18]" : def?.deprecated ? "border-dashed border-[var(--line)] opacity-70" : isWait ? "border-[var(--line)] bg-transparent" : "border-[var(--line)] bg-[#ffffff08]"
                  }`}
                >
                  <span className="shrink-0 w-6 h-6 mt-0.5 grid place-items-center rounded-full bg-[var(--surface2)] text-xs font-bold">{i + 1}</span>
                  <button
                    type="button"
                    disabled={readOnly}
                    className="flex-1 min-w-[calc(100%-2.5rem)] sm:min-w-0 text-left bg-transparent border-0 p-0 text-[var(--text)] enabled:cursor-pointer"
                    onClick={() => setEditing({ section: "actions", index: i, step: a })}
                  >
                    <span className={isWait ? "text-[var(--muted)]" : ""}>
                      <span className="mr-2">{iconFor(def)}</span>
                      {stepSentence(catalog, "actions", a, names)}
                    </span>
                    {guardText ? <span className="block mt-1 text-sm text-[#e7a5ff]">↳ seulement si : {guardText}</span> : null}
                    {mark ? <span className="block mt-1 text-sm text-[#ffd39a]">⏳ {mark.label}</span> : null}
                  </button>
                  {!readOnly ? (
                    <span className="shrink-0 flex ml-auto">
                      <RowButton title="Monter" disabled={i === 0} onClick={() => move(i, -1)}>
                        ↑
                      </RowButton>
                      <RowButton title="Descendre" disabled={i === actions.length - 1} onClick={() => move(i, 1)}>
                        ↓
                      </RowButton>
                      <RowButton title="Dupliquer" disabled={actions.length >= 20} onClick={() => setActions([...actions.slice(0, i + 1), structuredClone(a), ...actions.slice(i + 1)])}>
                        ⧉
                      </RowButton>
                      <RowButton title="Supprimer" danger onClick={() => setActions(actions.filter((_, j) => j !== i))}>
                        ✕
                      </RowButton>
                    </span>
                  ) : null}
                </div>
              </li>
            );
          })}
        </ol>
        {!actions.length ? <p className="m-0 text-sm text-[var(--muted)]">Aucune action.</p> : null}
        {!readOnly && actions.length < 20 ? (
          <button
            type="button"
            className="mt-2 text-sm text-[var(--accent)]"
            onClick={() => setEditing({ section: "actions", index: null, step: newStep(catalog, "actions", "room.lights", { roomId: env.rooms[0]?.id }) })}
          >
            + Ajouter une action
          </button>
        ) : null}
      </Lane>

      {editing ? (
        <StepEditor
          section={editing.section}
          initial={editing.step}
          isNew={editing.index === null}
          onClose={() => setEditing(null)}
          onDelete={
            editing.index === null || (editing.section === "triggers" && triggers.length <= 1)
              ? undefined
              : () => {
                  if (editing.section === "triggers") setTriggers(triggers.filter((_, j) => j !== editing.index));
                  else setActions(actions.filter((_, j) => j !== editing.index));
                  setEditing(null);
                }
          }
          onSave={(step) => {
            if (editing.section === "triggers")
              setTriggers(editing.index === null ? [...triggers, step] : triggers.map((t, j) => (j === editing.index ? step : t)));
            else if (editing.index !== null) setActions(actions.map((a, j) => (j === editing.index ? step : a)));
            else if (editing.insertAt !== undefined) setActions([...actions.slice(0, editing.insertAt), step, ...actions.slice(editing.insertAt)]);
            else setActions([...actions, step]);
            setEditing(null);
          }}
        />
      ) : null}
    </div>
  );
}
