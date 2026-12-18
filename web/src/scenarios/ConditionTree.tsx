/** Arbre de conditions éditable : « toutes » / « au moins une », groupes imbriqués, inversion (« pas »). */
import { useState } from "react";
import { iconFor, newStep, stepDef, type Step } from "./catalog";
import { childrenOf, groupKind, samePath, type Condition, type ConditionPath } from "./model";
import { stepSentence } from "./sentence";
import { useScenarioEnv } from "./context";
import { StepEditor } from "./StepEditor";

type Editing = { index: number | null; leaf: Step };

export function ConditionTree({
  value,
  onChange,
  readOnly,
  highlight,
  path = [],
  depth = 0,
}: {
  value: Condition;
  onChange?: (c: Condition) => void;
  readOnly?: boolean;
  /** Chemin d’une condition à mettre en évidence (bloquée dans l’historique ou la simulation). */
  highlight?: ConditionPath;
  path?: ConditionPath;
  depth?: number;
}) {
  const env = useScenarioEnv();
  const [editing, setEditing] = useState<Editing | null>(null);
  const kind = groupKind(value);
  // Une racine feuille / « pas » s’affiche comme un groupe « toutes » d’un élément.
  const group: "all" | "any" = kind === "any" ? "any" : "all";
  const wrapped = kind === "leaf" || kind === "not";
  const children = wrapped ? [value] : childrenOf(value);
  const childPath = (i: number): ConditionPath => (wrapped ? path : [...path, group, i]);
  const emit = (next: Condition[]) => onChange?.({ [group]: next });
  const replace = (i: number, c: Condition) => emit(children.map((x, j) => (j === i ? c : x)));
  const remove = (i: number) => emit(children.filter((_, j) => j !== i));
  const groupBlamed = samePath(highlight, path) && (kind === "any" || kind === "all");

  return (
    <div className={`rounded-xl ${depth ? "border border-[var(--line)] p-2.5 bg-[#ffffff06]" : ""} ${groupBlamed ? "ring-2 ring-[#ff6b81]" : ""}`}>
      {children.length > 1 || depth > 0 || group === "any" ? (
        <div className="flex items-center gap-2 mb-2 text-xs uppercase tracking-wider text-[var(--muted)]">
          {readOnly ? (
            <span>{env.catalog.groups[group]?.label}</span>
          ) : (
            <select
              className="bg-transparent border border-[var(--line)] rounded-lg px-2 py-1 text-xs uppercase tracking-wider text-[var(--text)]"
              value={group}
              onChange={(e) => onChange?.({ [e.target.value]: children })}
            >
              <option value="all">Toutes ces conditions</option>
              <option value="any">Au moins une de ces conditions</option>
            </select>
          )}
        </div>
      ) : null}
      <ul className="m-0 p-0 list-none grid gap-1.5">
        {children.map((child, i) => {
          const childKind = groupKind(child);
          const joiner = i > 0 ? <span className="block text-[11px] font-bold uppercase tracking-wider text-[var(--muted)] mb-1">{group === "all" ? "et" : "ou"}</span> : null;
          if (childKind === "all" || childKind === "any")
            return (
              <li key={i}>
                {joiner}
                <ConditionTree
                  value={child}
                  readOnly={readOnly}
                  highlight={highlight}
                  path={childPath(i)}
                  depth={depth + 1}
                  onChange={(c) => replace(i, c)}
                />
                {!readOnly ? (
                  <button type="button" className="mt-1 text-xs text-[var(--danger)]" onClick={() => remove(i)}>
                    Retirer ce groupe
                  </button>
                ) : null}
              </li>
            );
          const negated = childKind === "not";
          const inner = negated ? (child.not as Condition) : child;
          const innerIsGroup = groupKind(inner) === "all" || groupKind(inner) === "any";
          const leafPath = negated ? [...childPath(i), "not"] : childPath(i);
          const blamed = samePath(highlight, childPath(i)) || samePath(highlight, leafPath);
          return (
            <li key={i}>
              {joiner}
              <div className={`flex items-start gap-2 rounded-lg px-2.5 py-2 bg-[#1e151e] border ${blamed ? "border-[#ff6b81] bg-[#3a1820]" : "border-transparent"}`}>
                {negated ? <span className="shrink-0 px-1.5 py-0.5 rounded bg-[#5a2a3a] text-[11px] font-bold uppercase">pas</span> : null}
                {innerIsGroup ? (
                  <div className="flex-1 min-w-0">
                    <ConditionTree value={inner} readOnly={readOnly} highlight={highlight} path={leafPath} depth={depth + 1} onChange={(c) => replace(i, { not: c })} />
                  </div>
                ) : (
                  <button
                    type="button"
                    disabled={readOnly}
                    className="flex-1 min-w-0 text-left bg-transparent border-0 p-0 text-[var(--text)] enabled:cursor-pointer"
                    onClick={() => setEditing({ index: i, leaf: inner as Step })}
                  >
                    <span className="mr-1.5">{iconFor(stepDef(env.catalog, "conditions", inner.kind))}</span>
                    {stepSentence(env.catalog, "conditions", inner as Step, env.names)}
                    {blamed ? <span className="block text-xs text-[#ff9fb0] mt-0.5">⛔ C’est elle qui a bloqué</span> : null}
                  </button>
                )}
                {!readOnly ? (
                  <span className="shrink-0 flex gap-1">
                    <button
                      type="button"
                      title={negated ? "Ne plus inverser" : "Inverser (pas)"}
                      className="px-1.5 text-xs text-[var(--muted)] hover:text-[var(--text)]"
                      onClick={() => replace(i, negated ? inner : { not: child })}
                    >
                      ¬
                    </button>
                    <button type="button" title="Retirer" className="px-1.5 text-xs text-[var(--danger)]" onClick={() => remove(i)}>
                      ✕
                    </button>
                  </span>
                ) : null}
              </div>
            </li>
          );
        })}
      </ul>
      {!children.length ? <p className="m-0 text-sm text-[var(--muted)]">Aucune condition : s’exécute toujours.</p> : null}
      {!readOnly && depth < 5 && children.length < 20 ? (
        <div className="flex flex-wrap gap-3 mt-2">
          <button type="button" className="text-sm text-[var(--accent)]" onClick={() => setEditing({ index: null, leaf: newStep(env.catalog, "conditions", "device.value") })}>
            + Condition
          </button>
          <button type="button" className="text-sm text-[var(--accent)]" onClick={() => emit([...children, { any: [] }])}>
            + Groupe « ou »
          </button>
        </div>
      ) : null}
      {editing ? (
        <StepEditor
          section="conditions"
          initial={editing.leaf}
          isNew={editing.index === null}
          onClose={() => setEditing(null)}
          onDelete={editing.index === null ? undefined : () => {
            remove(editing.index!);
            setEditing(null);
          }}
          onSave={(leaf) => {
            if (editing.index === null) emit([...children, leaf]);
            else {
              const original = children[editing.index];
              replace(editing.index, groupKind(original) === "not" ? { not: leaf } : leaf);
            }
            setEditing(null);
          }}
        />
      ) : null}
    </div>
  );
}
