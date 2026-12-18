/** Édition d’une étape (déclencheur, condition ou action) dans un panneau. */
import { useState } from "react";
import { Btn, Field, Select } from "../ui/primitives";
import { groupedKinds, iconFor, newStep, stepDef, type Section, type Step } from "./catalog";
import { actionWhenKey, validateStep, type Condition } from "./model";
import { conditionSentence, stepSentence } from "./sentence";
import { useScenarioEnv } from "./context";
import { FieldEditor } from "./fields";
import { ConditionTree } from "./ConditionTree";
import { Sheet } from "./Sheet";

const TITLES: Record<Section, string> = { triggers: "Déclencheur", conditions: "Condition", actions: "Action" };

export function StepEditor({
  section,
  initial,
  isNew,
  onSave,
  onClose,
  onDelete,
}: {
  section: Section;
  initial: Step;
  isNew?: boolean;
  onSave: (step: Step) => void;
  onClose: () => void;
  onDelete?: () => void;
}) {
  const env = useScenarioEnv();
  const { catalog } = env;
  const [step, setStep] = useState<Step>(initial);
  const [rawText, setRawText] = useState(() => JSON.stringify(initial, null, 2));
  const [rawError, setRawError] = useState("");
  const [showRaw, setShowRaw] = useState(false);
  const def = stepDef(catalog, section, step.kind);
  const errors = def ? validateStep(catalog, section, step) : [];
  const whenKey = actionWhenKey(step);
  const when = step[whenKey];
  const hasWhen = section === "actions" && !!when && typeof when === "object" && !Array.isArray(when);

  function changeKind(kind: string) {
    const fresh = newStep(catalog, section, kind, {
      deviceId: typeof step.deviceId === "string" ? step.deviceId : undefined,
      roomId: typeof step.roomId === "string" ? step.roomId : undefined,
      networkDeviceId: typeof step.networkDeviceId === "string" ? step.networkDeviceId : undefined,
    });
    if (hasWhen) fresh[whenKey] = when;
    setStep(fresh);
    setRawText(JSON.stringify(fresh, null, 2));
  }

  function applyRaw() {
    try {
      const parsed = JSON.parse(rawText);
      if (!parsed || typeof parsed !== "object" || Array.isArray(parsed) || typeof parsed.kind !== "string") throw Error("Objet avec un champ « kind » attendu.");
      setStep(parsed);
      setRawError("");
      return parsed as Step;
    } catch (e) {
      setRawError(e instanceof Error ? e.message : "JSON invalide");
      return null;
    }
  }

  const unknownKind = !def;
  return (
    <Sheet
      title={`${isNew ? "Ajouter" : "Modifier"} : ${TITLES[section].toLowerCase()}`}
      subtitle={def ? `${iconFor(def)} ${stepSentence(catalog, section, step, env.names)}` : undefined}
      onClose={onClose}
      dirty={JSON.stringify(step) !== JSON.stringify(initial) || (showRaw && rawText !== JSON.stringify(initial, null, 2))}
      footer={
        <>
          {onDelete ? (
            <Btn variant="danger" className="mr-auto" onClick={onDelete}>
              Supprimer
            </Btn>
          ) : null}
          <Btn variant="ghost" onClick={onClose}>
            Annuler
          </Btn>
          <Btn
            disabled={!unknownKind && errors.length > 0}
            onClick={() => {
              if (showRaw || unknownKind) {
                const parsed = applyRaw();
                if (parsed) onSave(parsed);
              } else onSave(step);
            }}
          >
            {isNew ? "Ajouter" : "Valider"}
          </Btn>
        </>
      }
    >
      <Field label="Type">
        <Select value={String(step.kind ?? "")} onChange={(e) => changeKind(e.target.value)}>
          {unknownKind ? <option value={String(step.kind ?? "")}>Étape avancée « {String(step.kind ?? "?")} »</option> : null}
          {groupedKinds(catalog, section).map((g) => (
            <optgroup key={g.group} label={g.group}>
              {g.items.map(({ kind, def: d }) => (
                <option key={kind} value={kind}>
                  {iconFor(d)} {d.label}
                </option>
              ))}
            </optgroup>
          ))}
        </Select>
      </Field>
      {def?.note ? <p className="mt-0 mb-3 text-sm text-[#ffd39a]">ℹ️ {def.note}</p> : null}
      {def?.deprecated ? <p className="mt-0 mb-3 text-sm text-[#ffd39a]">⚠️ Cette action est ignorée par le moteur actuel.</p> : null}

      {unknownKind ? (
        <p className="text-sm text-[var(--muted)]">Ce type d’étape n’est pas encore décrit : modifiez son JSON ci-dessous. Le reste du scénario reste éditable normalement.</p>
      ) : showRaw ? null : (
        def.fields.map((field) => (
          <FieldEditor key={field.key} field={field} step={step} section={section} onChange={(next) => setStep(next)} />
        ))
      )}

      {errors.length && !showRaw ? (
        <ul className="mt-1 mb-3 pl-5 text-sm text-[#ff9fb0]">
          {errors.map((e) => (
            <li key={e}>{e}</li>
          ))}
        </ul>
      ) : null}

      {section === "actions" && !showRaw && !unknownKind ? (
        <section className="mt-4 p-3 rounded-xl border border-dashed border-[var(--line)]">
          <div className="flex items-center justify-between gap-2">
            <strong className="text-sm">Seulement si…</strong>
            {hasWhen ? (
              <button
                type="button"
                className="text-xs text-[var(--danger)]"
                onClick={() => {
                  const next = { ...step };
                  delete next[whenKey];
                  setStep(next);
                }}
              >
                Retirer la condition
              </button>
            ) : (
              <button type="button" className="text-sm text-[var(--accent)]" onClick={() => setStep({ ...step, when: { all: [] } })}>
                + Ajouter une condition à cette action
              </button>
            )}
          </div>
          {hasWhen ? (
            <>
              <p className="m-0 mt-1 mb-2 text-xs text-[var(--muted)]">
                L’action est sautée (le scénario continue) si ces conditions ne sont pas réunies au moment où elle arrive.
              </p>
              <ConditionTree value={when as Condition} onChange={(c) => setStep({ ...step, [whenKey]: c })} />
              <p className="m-0 mt-2 text-xs text-[var(--muted)]">{conditionSentence(catalog, when as Condition, env.names) || "Aucune condition pour l’instant."}</p>
            </>
          ) : (
            <p className="m-0 mt-1 text-xs text-[var(--muted)]">Toujours exécutée.</p>
          )}
        </section>
      ) : null}

      <details className="mt-4" open={unknownKind || showRaw} onToggle={(e) => {
        const open = (e.target as HTMLDetailsElement).open;
        if (open) setRawText(JSON.stringify(step, null, 2));
        else applyRaw();
        setShowRaw(open);
      }}>
        <summary className="cursor-pointer text-sm text-[var(--muted)]">JSON de cette étape</summary>
        <textarea
          className="w-full min-h-[180px] mt-2 p-3 rounded-[10px] bg-[#1e151e] border border-[#73505d] text-[#ffd5dc] font-mono text-xs"
          value={rawText}
          spellCheck={false}
          onChange={(e) => setRawText(e.target.value)}
        />
        {rawError ? <p className="m-0 text-sm text-[#ff9fb0]">{rawError}</p> : null}
      </details>
    </Sheet>
  );
}
