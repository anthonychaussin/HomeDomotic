import { useEffect, useMemo, useState, type ReactNode } from "react";
import { useQuery } from "@tanstack/react-query";
import { useSearchParams } from "react-router-dom";
import { api, type ConfigItem } from "../lib/api";
import { createRequestId } from "../lib/requestId";
import { useHomeData } from "../hooks/useHomeData";
import { Btn, Card, Input, Muted, PageTitle, Seg } from "../ui/primitives";
import { RunProgressPanel } from "../components/RunProgressPanel";
import { ScenarioEnvProvider, useCatalog, useScenarioEnv } from "../scenarios/context";
import { ScenarioTimeline } from "../scenarios/ScenarioTimeline";
import { ScenarioHistory, liveMarks, useScenarioHistory } from "../scenarios/ScenarioHistory";
import { Sheet } from "../scenarios/Sheet";
import { buildSimEvent } from "../scenarios/simulate";
import {
  actionsOf,
  clone,
  conditionAt,
  conditionsOf,
  emptyScenario,
  isArchived,
  isManual,
  normalizeForSave,
  triggersOf,
  validateScenario,
  type ConditionPath,
  type Scenario,
} from "../scenarios/model";
import { conditionSentence, scenarioSummary, stepSentence } from "../scenarios/sentence";
import type { Step } from "../scenarios/catalog";

const NEW = "nouveau";

export function ScenariosPage() {
  const catalog = useCatalog();
  if (catalog.error) return <Muted>Catalogue des scénarios indisponible : {String((catalog.error as Error).message)}</Muted>;
  if (!catalog.data) return <Muted>Chargement…</Muted>;
  return (
    <ScenarioEnvProvider catalog={catalog.data}>
      <ScenariosRouter />
    </ScenarioEnvProvider>
  );
}

function ScenariosRouter() {
  const [params, setParams] = useSearchParams();
  const selected = params.get("s");
  const template = params.get("modele");
  const open = (id: string | null, extra: Record<string, string> = {}) => {
    const next = new URLSearchParams();
    if (id) next.set("s", id);
    for (const [k, v] of Object.entries(extra)) next.set(k, v);
    setParams(next);
    window.scrollTo({ top: 0 });
  };
  return selected ? <ScenarioDetail key={selected + (template || "")} id={selected} template={template} open={open} /> : <ScenarioList open={open} />;
}

// ── Liste ───────────────────────────────────────────────────────────────────

type Filter = "active" | "all" | "off" | "archived";

function ScenarioList({ open }: { open: (id: string | null, extra?: Record<string, string>) => void }) {
  const data = useHomeData();
  const env = useScenarioEnv();
  const [query, setQuery] = useState("");
  const [filter, setFilter] = useState<Filter>("all");
  const [runMsg, setRunMsg] = useState("");
  const [liveKey, setLiveKey] = useState<string | null>(null);
  const runs = useQuery({
    queryKey: ["runs"],
    queryFn: () => api<{ automationId?: string; status?: string }[]>("runs"),
    refetchInterval: 8000,
  });
  const presets = useQuery({
    queryKey: ["presets"],
    queryFn: () => api<{ id: string; name: string; description?: string }[]>("presets"),
    staleTime: Infinity,
  });
  const waiting = useMemo(() => new Set((runs.data || []).filter((r) => r.status === "waiting").map((r) => r.automationId)), [runs.data]);

  const items = data.scenarios
    .map((item) => ({ item, s: item.data as Scenario }))
    .filter(({ s }) => {
      if (filter === "archived") return isArchived(s);
      if (isArchived(s)) return false;
      if (filter === "active") return s.enabled !== false;
      if (filter === "off") return s.enabled === false;
      return true;
    })
    .map((x) => ({ ...x, summary: scenarioSummary(env.catalog, x.s, env.names) }))
    .filter(({ s, summary }) => {
      const q = query.trim().toLowerCase();
      return !q || String(s.name || "").toLowerCase().includes(q) || summary.toLowerCase().includes(q);
    })
    .sort((a, b) => String(a.s.name).localeCompare(String(b.s.name), "fr"));

  async function toggle(item: ConfigItem) {
    const next = normalizeForSave({ ...(item.data as Scenario), enabled: item.data.enabled === false });
    await api(`config/${item.id}`, "PUT", { kind: "automation", data: next });
    data.refresh();
  }

  async function run(item: ConfigItem) {
    try {
      const requestId = createRequestId();
      const result = await api<{ status?: string; eventKey?: string; runId?: string }>(`automations/${item.id}/run`, "POST", { requestId, expectedEditedAt: item.editedAt });
      setLiveKey(result?.eventKey || result?.runId || `manual:${requestId}`);
      setRunMsg(`« ${String(item.data.name)} » lancé.`);
    } catch (e) {
      setRunMsg(e instanceof Error ? e.message : "Erreur");
    }
  }

  return (
    <div>
      <PageTitle title="Scénarios">
        <Muted>Ce que la maison fait toute seule. Touchez un scénario pour voir et modifier chaque étape.</Muted>
      </PageTitle>
      {runMsg ? <p className="text-sm text-[var(--muted)]">{runMsg}</p> : null}
      <RunProgressPanel eventKey={liveKey} active />
      <div className="flex flex-wrap gap-2 items-center mb-3">
        <Btn onClick={() => open(NEW)}>+ Nouveau scénario</Btn>
        {presets.data?.length ? (
          <select
            className="min-h-11 px-3 rounded-xl bg-transparent border border-[var(--line)] text-[var(--muted)]"
            value=""
            onChange={(e) => e.target.value && open(NEW, { modele: e.target.value })}
          >
            <option value="">Partir d’un modèle…</option>
            {presets.data.map((p) => (
              <option key={p.id} value={p.id}>
                {p.name}
              </option>
            ))}
          </select>
        ) : null}
      </div>
      <div className="flex flex-wrap gap-2 items-start">
        <Input className="max-w-xs mb-2.5" placeholder="Rechercher (nom, appareil, pièce…)" value={query} onChange={(e) => setQuery(e.target.value)} />
        <Seg
          value={filter}
          onChange={(v) => setFilter(v as Filter)}
          options={[
            { id: "all", label: "Tous" },
            { id: "active", label: "Actifs" },
            { id: "off", label: "Désactivés" },
            { id: "archived", label: "Archivés" },
          ]}
        />
      </div>
      <div className="grid gap-3 md:grid-cols-2">
        {items.map(({ item, s, summary }) => {
          const enabled = s.enabled !== false;
          const isWaiting = waiting.has(item.id);
          return (
            <Card key={item.id} className={`flex flex-col gap-2 ${enabled ? "" : "opacity-65"}`}>
              <div className="flex items-start gap-3">
                <button type="button" className="flex-1 min-w-0 text-left bg-transparent border-0 p-0 text-[var(--text)] cursor-pointer" onClick={() => open(item.id)}>
                  <strong className="block text-lg leading-snug">{String(s.name || "Sans nom")}</strong>
                  <span className="flex flex-wrap gap-1.5 mt-1 text-xs">
                    <Chip tone={enabled ? "on" : "off"}>{enabled ? "Actif" : "Désactivé"}</Chip>
                    {isWaiting ? <Chip tone="wait">⏳ En attente</Chip> : null}
                    {isManual(s) ? <Chip tone="off">Manuel</Chip> : null}
                    <Chip tone="off">
                      {triggersOf(s).length} décl. · {actionsOf(s).length} action{actionsOf(s).length > 1 ? "s" : ""}
                    </Chip>
                  </span>
                </button>
                <Switch checked={enabled} label={enabled ? "Désactiver" : "Activer"} onChange={() => toggle(item)} />
              </div>
              <button type="button" className="text-left bg-transparent border-0 p-0 text-sm text-[var(--muted)] cursor-pointer line-clamp-3" onClick={() => open(item.id)}>
                {summary}
              </button>
              {isManual(s) && enabled ? (
                <div>
                  <Btn variant="ghost" className="min-h-9" onClick={() => run(item)}>
                    ▶ Lancer
                  </Btn>
                </div>
              ) : null}
            </Card>
          );
        })}
      </div>
      {!items.length ? <Muted>Aucun scénario pour ce filtre.</Muted> : null}
    </div>
  );
}

function Chip({ tone, children }: { tone: "on" | "off" | "wait" | "warn"; children: ReactNode }) {
  const cls =
    tone === "on"
      ? "bg-[#1f4a33] text-[#a8f0c0]"
      : tone === "wait"
        ? "bg-[#4a3a1a] text-[#ffd39a]"
        : tone === "warn"
          ? "bg-[#5a2030] text-[#ffb4be]"
          : "bg-[var(--surface2)] text-[var(--muted)]";
  return <span className={`px-2 py-0.5 rounded-full font-semibold ${cls}`}>{children}</span>;
}

function Switch({ checked, onChange, label }: { checked: boolean; onChange: () => void; label: string }) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={checked}
      aria-label={label}
      title={label}
      onClick={onChange}
      className={`shrink-0 relative w-12 h-7 rounded-full transition ${checked ? "bg-[var(--btn)]" : "bg-[#4a3340]"}`}
    >
      <span className={`absolute top-1 w-5 h-5 rounded-full bg-white transition-all ${checked ? "left-6" : "left-1"}`} />
    </button>
  );
}

// ── Détail / édition ────────────────────────────────────────────────────────

type SimResult = {
  triggerMatched: boolean;
  conditionsMatched: boolean;
  blockedBy?: ConditionPath | null;
  blockedKind?: string | null;
  actions: Step[];
};

function ScenarioDetail({ id, template, open }: { id: string; template: string | null; open: (id: string | null, extra?: Record<string, string>) => void }) {
  const data = useHomeData();
  const env = useScenarioEnv();
  const isNew = id === NEW;
  const item = isNew ? undefined : data.scenarios.find((s) => s.id === id);
  const presets = useQuery({
    queryKey: ["presets"],
    queryFn: () => api<{ id: string; name: string; template?: Scenario }[]>("presets"),
    staleTime: Infinity,
    enabled: isNew && !!template,
  });
  const [original, setOriginal] = useState<Scenario | null>(null);
  const [draft, setDraft] = useState<Scenario | null>(null);
  const [saving, setSaving] = useState(false);
  const [serverError, setServerError] = useState("");
  const [notice, setNotice] = useState("");
  const [highlight, setHighlight] = useState<ConditionPath | undefined>();
  const [sim, setSim] = useState<SimResult | null>(null);
  const [simTrigger, setSimTrigger] = useState(0);
  const [jsonOpen, setJsonOpen] = useState(false);
  const [liveKey, setLiveKey] = useState<string | null>(null);
  const history = useScenarioHistory(isNew ? undefined : id);

  // Initialisation (une fois les données chargées).
  useEffect(() => {
    if (draft) return;
    if (isNew) {
      if (template && !presets.data) return;
      const preset = presets.data?.find((p) => p.id === template)?.template;
      const start = preset ? normalizeForSave({ ...clone(preset), enabled: false }) : emptyScenario();
      setOriginal(null);
      setDraft(start);
    } else if (item) {
      const start = clone(item.data as Scenario);
      setOriginal(start);
      setDraft(start);
    }
  }, [draft, isNew, item, presets.data, template]);

  if (!isNew && !item && !data.loading) return <Missing back={() => open(null)} />;
  if (!draft) return <Muted>Chargement…</Muted>;

  const problems = validateScenario(env.catalog, draft);
  const dirty = isNew || JSON.stringify(normalizeForSave(draft)) !== JSON.stringify(normalizeForSave(original || {}));
  const ignored = history.data?.ignoredByEngine;
  const marks = liveMarks(history.data);
  const triggers = triggersOf(draft);

  function back() {
    if (dirty && !isNew && !window.confirm("Quitter sans enregistrer les modifications ?")) return;
    open(null);
  }

  async function save(next: Scenario = draft!) {
    setServerError("");
    setNotice("");
    const body = normalizeForSave(next);
    const issues = validateScenario(env.catalog, body);
    if (issues.length) {
      setServerError(issues.map((p) => `${p.where} : ${p.message}`).join(" · "));
      return false;
    }
    setSaving(true);
    try {
      if (isNew) {
        const saved = await api<ConfigItem>("config", "POST", { kind: "automation", data: body });
        data.refresh();
        if (saved?.id) open(saved.id);
      } else {
        await api(`config/${id}`, "PUT", { kind: "automation", data: body });
        setOriginal(body);
        setDraft(body);
        setNotice("Enregistré.");
        data.refresh();
        void history.refetch();
      }
      return true;
    } catch (e) {
      setServerError(e instanceof Error ? e.message : "Erreur à l’enregistrement");
      return false;
    } finally {
      setSaving(false);
    }
  }

  async function simulate() {
    setServerError("");
    try {
      const trigger = triggers[Math.min(simTrigger, triggers.length - 1)] || { kind: "manual.only" };
      const result = await api<SimResult>("simulate", "POST", { scenario: normalizeForSave(draft!), event: buildSimEvent(trigger) });
      setSim(result);
      setHighlight(result.blockedBy || undefined);
    } catch (e) {
      setServerError(e instanceof Error ? e.message : "Test impossible");
    }
  }

  async function run() {
    if (!item) return;
    try {
      const requestId = createRequestId();
      const result = await api<{ status?: string; eventKey?: string; runId?: string }>(`automations/${id}/run`, "POST", { requestId, expectedEditedAt: item.editedAt });
      setLiveKey(result?.eventKey || result?.runId || `manual:${requestId}`);
      setNotice(result?.status === "aborted" ? "Interrompu : une étape a arrêté le scénario." : "Lancé.");
      void history.refetch();
    } catch (e) {
      setServerError(e instanceof Error ? e.message : "Erreur");
    }
  }

  async function duplicate() {
    const copy = normalizeForSave({ ...clone(draft!), name: `${String(draft!.name || "Scénario")} (copie)`.slice(0, 100), enabled: false });
    try {
      const saved = await api<ConfigItem>("config", "POST", { kind: "automation", data: copy });
      data.refresh();
      if (saved?.id) open(saved.id);
    } catch (e) {
      setServerError(e instanceof Error ? e.message : "Erreur");
    }
  }

  async function archive() {
    const name = String(draft!.name || "");
    const next = isArchived(draft!)
      ? { ...draft!, name: name.replace(/^\[archivé\]\s*/, "") }
      : { ...draft!, name: `[archivé] ${name}`.slice(0, 100), enabled: false };
    if (await save(next)) setDraft(normalizeForSave(next));
  }

  async function remove() {
    if (!window.confirm(`Supprimer définitivement « ${String(draft!.name)} » ? Cette action est irréversible (préférez « Archiver »).`)) return;
    await api(`config/${id}`, "DELETE");
    data.refresh();
    open(null);
  }

  const blockedText = (path: ConditionPath | null | undefined) => {
    const c = path ? conditionAt(conditionsOf(draft), path) : undefined;
    return c ? conditionSentence(env.catalog, c, env.names) : "une condition";
  };

  return (
    <div className="pb-28">
      <button type="button" className="mb-3 bg-transparent border-0 p-0 text-[var(--muted)] hover:text-[var(--text)] cursor-pointer" onClick={back}>
        ← Scénarios
      </button>

      <Card className="mb-4">
        <div className="flex flex-wrap items-start gap-3">
          <input
            aria-label="Nom du scénario"
            className="flex-1 basis-full sm:basis-auto min-w-0 bg-transparent border-0 border-b border-transparent focus:border-[var(--line)] outline-none text-[clamp(1.4rem,5vw,2rem)] font-bold tracking-tight text-[var(--text)]"
            placeholder="Nom du scénario"
            value={String(draft.name ?? "")}
            maxLength={100}
            onChange={(e) => setDraft({ ...draft, name: e.target.value })}
          />
          <label className="flex items-center gap-2 text-sm font-semibold">
            <Switch checked={draft.enabled !== false} label="Actif" onChange={() => setDraft({ ...draft, enabled: draft.enabled === false })} />
            {draft.enabled !== false ? "Actif" : "Désactivé"}
          </label>
        </div>
        <p className="mt-3 mb-0 text-[1.02rem] leading-relaxed text-[#f5dce2]">« {scenarioSummary(env.catalog, draft, env.names)} »</p>
        <div className="flex flex-wrap gap-2 mt-4">
          {!isNew && isManual(draft) && draft.enabled !== false ? (
            <Btn variant="ghost" className="min-h-10" disabled={dirty} title={dirty ? "Enregistrez d’abord" : undefined} onClick={run}>
              ▶ Lancer
            </Btn>
          ) : null}
          <Btn variant="ghost" className="min-h-10" onClick={simulate}>
            🧪 Tester maintenant
          </Btn>
          {!isNew ? (
            <>
              <Btn variant="ghost" className="min-h-10" onClick={duplicate}>
                Dupliquer
              </Btn>
              <Btn variant="ghost" className="min-h-10" onClick={archive}>
                {isArchived(draft) ? "Désarchiver" : "Archiver"}
              </Btn>
            </>
          ) : null}
          <Btn variant="ghost" className="min-h-10" onClick={() => setJsonOpen(true)}>
            {"{ }"} JSON
          </Btn>
          {!isNew ? (
            <Btn variant="ghost" className="min-h-10 text-[#ff9fb0]" onClick={remove}>
              Supprimer
            </Btn>
          ) : null}
        </div>
      </Card>

      {ignored ? (
        <div className="mb-4 p-3 rounded-xl border border-[#ffd39a] bg-[#3a2a18] text-[#ffe2b8] text-sm">⚠️ {ignored}</div>
      ) : null}
      {notice ? <p className="text-sm text-[#8fe3a8]">{notice}</p> : null}
      <RunProgressPanel eventKey={liveKey} active />

      {sim ? (
        <Card className="mb-4">
          <div className="flex items-start justify-between gap-3">
            <h2 className="m-0 text-base">🧪 Si cela arrivait maintenant…</h2>
            <button type="button" className="text-[var(--muted)]" aria-label="Fermer le test" onClick={() => { setSim(null); setHighlight(undefined); }}>
              ×
            </button>
          </div>
          {triggers.length > 1 ? (
            <label className="block mt-2 text-sm text-[var(--muted)]">
              Déclencheur testé :{" "}
              <select className="bg-transparent border border-[var(--line)] rounded-lg px-2 py-1 text-[var(--text)]" value={simTrigger} onChange={(e) => setSimTrigger(Number(e.target.value))}>
                {triggers.map((t, i) => (
                  <option key={i} value={i}>
                    {stepSentence(env.catalog, "triggers", t, env.names)}
                  </option>
                ))}
              </select>{" "}
              <button type="button" className="text-[var(--accent)]" onClick={simulate}>
                relancer
              </button>
            </label>
          ) : null}
          <ul className="mt-3 mb-0 pl-0 list-none grid gap-1 text-sm">
            <li>{sim.triggerMatched ? "✓ Le déclencheur est reconnu." : "⊘ Le déclencheur ne correspond pas (événement de test incomplet)."}</li>
            {sim.triggerMatched ? (
              <li>{sim.conditionsMatched ? "✓ Les conditions sont réunies en ce moment." : <span className="text-[#ff9fb0]">⛔ Bloqué en ce moment par « {blockedText(sim.blockedBy)} » (surlignée ci-dessous).</span>}</li>
            ) : null}
            {sim.conditionsMatched ? (
              <li>
                Il ferait :
                <ol className="mt-1 mb-0">
                  {sim.actions.map((a, i) => (
                    <li key={i}>{stepSentence(env.catalog, "actions", a, env.names)}</li>
                  ))}
                  {!sim.actions.length ? <li>rien (aucune action applicable)</li> : null}
                </ol>
              </li>
            ) : null}
          </ul>
          <p className="m-0 mt-2 text-xs text-[var(--muted)]">Test sans effet sur la maison. Les conditions « seulement si » des actions ne sont pas évaluées ici.</p>
        </Card>
      ) : null}

      <Card className="mb-4">
        <ScenarioTimeline
          scenario={draft}
          onChange={(next) => {
            setDraft(next);
            setNotice("");
          }}
          blockedPath={highlight}
          actionMarks={marks}
        />
      </Card>

      {!isNew ? (
        <Card className="mb-4">
          <h2 className="m-0 mb-3 text-base">Que s’est-il passé ?</h2>
          <ScenarioHistory
            data={history.data}
            scenario={original || draft}
            onShowBlocked={(path) => {
              setHighlight(path);
              window.scrollTo({ top: 0, behavior: "smooth" });
            }}
          />
        </Card>
      ) : null}

      {dirty || serverError ? (
        <div className="fixed bottom-0 inset-x-0 z-40 border-t border-[var(--line)] bg-[#1a1018f2] backdrop-blur px-4 py-3">
          <div className="max-w-5xl mx-auto flex flex-wrap items-center gap-3">
            <div className="flex-1 min-w-[12rem] text-sm">
              {serverError ? (
                <span className="text-[#ff9fb0]">{serverError}</span>
              ) : problems.length ? (
                <span className="text-[#ffd39a]">
                  À compléter : {problems.slice(0, 3).map((p) => `${p.where} — ${p.message}`).join(" · ")}
                  {problems.length > 3 ? ` (+${problems.length - 3})` : ""}
                </span>
              ) : (
                <span className="text-[var(--muted)]">{isNew ? "Nouveau scénario, pas encore enregistré." : "Modifications non enregistrées."}</span>
              )}
            </div>
            {!isNew && dirty ? (
              <Btn variant="ghost" onClick={() => { setDraft(clone(original!)); setServerError(""); }}>
                Annuler les modifications
              </Btn>
            ) : null}
            {dirty ? (
              <Btn disabled={saving || problems.length > 0} onClick={() => save()}>
                {saving ? "Enregistrement…" : "Enregistrer"}
              </Btn>
            ) : null}
          </div>
        </div>
      ) : null}

      {jsonOpen ? <JsonSheet scenario={draft} onClose={() => setJsonOpen(false)} onApply={(s) => { setDraft(s); setJsonOpen(false); }} /> : null}
    </div>
  );
}

function JsonSheet({ scenario, onClose, onApply }: { scenario: Scenario; onClose: () => void; onApply: (s: Scenario) => void }) {
  const [text, setText] = useState(() => JSON.stringify(normalizeForSave(scenario), null, 2));
  const [error, setError] = useState("");
  return (
    <Sheet
      title="JSON du scénario"
      subtitle="Pour les cas avancés. Les changements s’appliquent à la vue ; il faut encore enregistrer."
      onClose={onClose}
      footer={
        <>
          <Btn variant="ghost" onClick={onClose}>
            Annuler
          </Btn>
          <Btn
            onClick={() => {
              try {
                const parsed = JSON.parse(text);
                if (!parsed || typeof parsed !== "object" || Array.isArray(parsed)) throw Error("Objet JSON attendu.");
                onApply(parsed);
              } catch (e) {
                setError(e instanceof Error ? e.message : "JSON invalide");
              }
            }}
          >
            Appliquer
          </Btn>
        </>
      }
    >
      <textarea
        className="w-full min-h-[60vh] p-3 rounded-[10px] bg-[#1e151e] border border-[#73505d] text-[#ffd5dc] font-mono text-xs"
        value={text}
        spellCheck={false}
        onChange={(e) => setText(e.target.value)}
      />
      {error ? <p className="text-sm text-[#ff9fb0]">{error}</p> : null}
    </Sheet>
  );
}

function Missing({ back }: { back: () => void }) {
  return (
    <div>
      <Muted>Ce scénario n’existe plus.</Muted>
      <Btn variant="ghost" className="mt-3" onClick={back}>
        ← Scénarios
      </Btn>
    </div>
  );
}
