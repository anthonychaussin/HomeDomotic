import { useEffect, useState } from "react";
import { Btn, Select } from "./primitives";
import type { ResolvedFacet, UnsupportedControl } from "../lib/deviceProfile";
import { facetCurrentValue } from "../lib/deviceProfile";

const COLOR_PRESETS = ["#FFAA66", "#FFE08A", "#FFFFFF", "#7ADBCB", "#6B8CAE", "#E07A7A", "#C9A0DC", "#8FBC8F"];

export function FacetControls({
  facets,
  state,
  enabled,
  onAction,
}: {
  facets: ResolvedFacet[];
  state: Record<string, unknown>;
  enabled?: boolean;
  onAction: (property: string, value: unknown) => void;
}) {
  if (!facets.length) return null;
  return (
    <div className="grid gap-3">
      {facets.map((facet) => (
        <FacetControl key={facet.property} facet={facet} state={state} enabled={enabled !== false} onAction={onAction} />
      ))}
    </div>
  );
}

function FacetControl({
  facet,
  state,
  enabled,
  onAction,
}: {
  facet: ResolvedFacet;
  state: Record<string, unknown>;
  enabled: boolean;
  onAction: (property: string, value: unknown) => void;
}) {
  const current = facetCurrentValue(facet, state);

  // Range AVANT le heuristique toggle (values.length===2) — sinon Distance / Sensibilité
  // des radars deviennent des Oui/Non inutilisables.
  if (facet.ui === "range") {
    return (
      <RangeFacet
        facet={facet}
        current={current}
        enabled={enabled}
        onAction={onAction}
      />
    );
  }

  if (facet.ui === "toggle" || (facet.ui !== "enum" && facet.ui !== "readonly" && facet.ui !== "presence" && facet.values?.length === 2)) {
    const values = facet.values?.length ? facet.values : ["ON", "OFF"];
    const onVal = values[0];
    const offVal = values[1];
    const isOn = current === onVal || current === true || current === "ON" || current === "on";
    return (
      <div className="flex items-center justify-between gap-3">
        <span>{facet.label}</span>
        <div className="flex gap-2">
          <Btn disabled={!enabled} onClick={() => onAction(facet.property, coerceBinary(onVal))}>
            {facet.property === "state" ? "Allumer" : "Oui"}
          </Btn>
          <Btn variant="ghost" disabled={!enabled} onClick={() => onAction(facet.property, coerceBinary(offVal))}>
            {facet.property === "state" ? "Éteindre" : "Non"}
          </Btn>
        </div>
        {isOn ? <span className="text-sm text-[var(--muted)]">Actif</span> : null}
      </div>
    );
  }

  if (facet.ui === "enum" && facet.values?.length) {
    // OPEN/CLOSE/STOP ou LOCK/UNLOCK → boutons
    if (facet.values.every((v) => ["OPEN", "CLOSE", "STOP", "LOCK", "UNLOCK", "ON", "OFF"].includes(v))) {
      return (
        <div>
          <div className="mb-1 text-sm">{facet.label}</div>
          <div className="flex flex-wrap gap-2">
            {facet.values.map((v) => (
              <Btn key={v} variant={String(current) === v ? "primary" : "ghost"} disabled={!enabled} onClick={() => onAction(facet.property, v)}>
                {labelEnum(v, facet.property)}
              </Btn>
            ))}
          </div>
        </div>
      );
    }
    // Voyant prise : choix lisibles (tous les modes LED connus)
    if (
      facet.property === "indicator_mode" ||
      facet.property === "backlight_mode" ||
      facet.property === "led_control" ||
      facet.property === "status_led" ||
      facet.property === "led_mode"
    ) {
      return (
        <div>
          <div className="mb-1 text-sm">{facet.label}</div>
          <div className="flex flex-col gap-2">
            {facet.values.map((v) => (
              <Btn
                key={v}
                variant={String(current) === v ? "primary" : "ghost"}
                disabled={!enabled}
                onClick={() => onAction(facet.property, v)}
              >
                {labelEnum(v, facet.property)}
              </Btn>
            ))}
          </div>
        </div>
      );
    }
    return (
      <label className="block text-sm">
        {facet.label}
        <Select
          className="mt-1 w-full"
          disabled={!enabled}
          value={String(current ?? "")}
          onChange={(e) => onAction(facet.property, e.target.value)}
        >
          <option value="">—</option>
          {facet.values.map((v) => (
            <option key={v} value={v}>
              {labelEnum(v, facet.property)}
            </option>
          ))}
        </Select>
      </label>
    );
  }

  if (facet.ui === "color") {
    const hex =
      typeof current === "object" && current && "hex" in (current as object)
        ? String((current as { hex: string }).hex)
        : typeof current === "string" && current.startsWith("#")
          ? current
          : "#FFAA66";
    return (
      <div>
        <div className="mb-1 text-sm">{facet.label}</div>
        <div className="flex flex-wrap gap-2 items-center">
          {COLOR_PRESETS.map((c) => (
            <button
              key={c}
              type="button"
              disabled={!enabled}
              title={c}
              className="w-8 h-8 rounded-full border border-[var(--line)]"
              style={{ background: c, outline: hex.toUpperCase() === c.toUpperCase() ? "2px solid var(--accent)" : undefined }}
              onClick={() => onAction(facet.property, { hex: c })}
            />
          ))}
          <input
            type="color"
            disabled={!enabled}
            value={/^#[0-9A-Fa-f]{6}$/.test(hex) ? hex : "#FFAA66"}
            className="w-10 h-8 bg-transparent border-0"
            onChange={(e) => onAction(facet.property, { hex: e.target.value.toUpperCase() })}
          />
        </div>
      </div>
    );
  }

  if (facet.ui === "readonly" || facet.ui === "presence") {
    return (
      <div className="flex justify-between gap-3 text-sm">
        <span>{facet.label}</span>
        <strong>{formatRead(current, facet.unit)}</strong>
      </div>
    );
  }

  return null;
}

export function MeasureList({ facets, state }: { facets: ResolvedFacet[]; state: Record<string, unknown> }) {
  if (!facets.length) return null;
  return (
    <div className="grid gap-2 mb-4">
      {facets.map((f) => (
        <div key={f.property} className="flex justify-between gap-3 text-sm">
          <span className="text-[var(--muted)]">{f.label}</span>
          <strong>{formatRead(facetCurrentValue(f, state), f.unit)}</strong>
        </div>
      ))}
    </div>
  );
}

export function UnsupportedList({ items }: { items?: UnsupportedControl[] }) {
  if (!items?.length) return null;
  return (
    <details className="mt-3 text-sm text-[var(--muted)]">
      <summary className="cursor-pointer">Propriétés non contrôlables ({items.length})</summary>
      <ul className="mt-2 pl-4 list-disc">
        {items.map((u) => (
          <li key={u.property}>
            <code>{u.property}</code> — {u.reason}
          </li>
        ))}
      </ul>
    </details>
  );
}

function RangeFacet({
  facet,
  current,
  enabled,
  onAction,
}: {
  facet: ResolvedFacet;
  current: unknown;
  enabled: boolean;
  onAction: (property: string, value: unknown) => void;
}) {
  let min = facet.minimum ?? 0;
  let max = facet.maximum ?? 100;
  const step = facet.step ?? 1;
  // Délai d’absence Z2M peut aller à 28800 s — curseur inutilisable ; plafonner l’UI comme Android.
  if (facet.property === "fading_time") {
    max = Math.min(max, Math.max(600, typeof current === "number" ? current : 600));
  }
  if (max <= min) max = min + step;
  const num = typeof current === "number" ? current : Number(current);
  const initial = Number.isFinite(num) ? Math.min(max, Math.max(min, num)) : min;
  const [local, setLocal] = useState(initial);
  useEffect(() => {
    setLocal(initial);
  }, [initial, facet.property]);
  const display = Number.isFinite(local) ? (step < 1 ? Number(local.toFixed(2)) : local) : "—";
  const commit = (raw: number) => {
    const snapped = Math.round(raw / step) * step;
    const clamped = Math.min(max, Math.max(min, snapped));
    const value = step < 1 ? Number(clamped.toFixed(2)) : Math.round(clamped);
    setLocal(value);
    onAction(facet.property, value);
  };
  return (
    <label className="block text-sm">
      {facet.label}
      {facet.unit ? ` · ${facet.unit}` : ""} · {display}
      <input
        type="range"
        min={min}
        max={max}
        step={step}
        disabled={!enabled}
        value={local}
        className="w-full accent-[var(--accent)]"
        onChange={(e) => setLocal(Number(e.target.value))}
        onPointerUp={(e) => commit(Number((e.target as HTMLInputElement).value))}
        onKeyUp={(e) => {
          if (e.key === "ArrowLeft" || e.key === "ArrowRight" || e.key === "Home" || e.key === "End")
            commit(Number((e.target as HTMLInputElement).value));
        }}
      />
    </label>
  );
}

function coerceBinary(v: string) {
  if (v === "true") return true;
  if (v === "false") return false;
  return v;
}

function labelEnum(v: string, property?: string) {
  const isLed =
    property === "indicator_mode" ||
    property === "backlight_mode" ||
    property === "led_control" ||
    property === "status_led" ||
    property === "led_mode" ||
    property === "backlight";
  if (isLed) {
    return (
      {
        off: "Toujours éteint",
        OFF: "Toujours éteint",
        none: "Toujours éteint",
        on: "Toujours allumé",
        ON: "Toujours allumé",
        "on/off": "Allumé quand la prise est allumée",
        "off/on": "Allumé quand éteinte",
        relay: "Suit la prise",
        pos: "Suit le bouton",
        low: "Faible",
        medium: "Moyen",
        high: "Fort",
        normal: "Normal",
        inverted: "Inversé",
        power: "Selon la puissance",
        silence: "Silence",
        status: "État",
        switch: "Allumé quand la prise est allumée",
        led_on: "Toujours allumé",
        led_off: "Toujours éteint",
      } as Record<string, string>
    )[v] || v;
  }
  return (
    {
      OPEN: "Ouvrir",
      CLOSE: "Fermer",
      STOP: "Stop",
      LOCK: "Verrouiller",
      UNLOCK: "Déverrouiller",
      ON: "Allumer",
      OFF: "Éteindre",
    } as Record<string, string>
  )[v] || v;
}

function formatRead(value: unknown, unit?: string | null) {
  if (value === true) return "Oui";
  if (value === false) return "Non";
  if (value == null) return "—";
  if (typeof value === "object") return JSON.stringify(value);
  return `${value}${unit ? ` ${unit}` : ""}`;
}
