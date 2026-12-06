/** Profil résolu API (`GET /api/devices/{id}/profile`) — source de vérité UI / scénarios HOM-44. */

export type ResolvedFacet = {
  property: string;
  label: string;
  ui: string;
  unit?: string | null;
  minimum?: number | null;
  maximum?: number | null;
  step?: number | null;
  values?: string[] | null;
  write: boolean;
  value?: unknown;
};

export type ScenarioSlotOption = {
  kind: string;
  slot: string;
  property: string;
  label: string;
  ui: string;
  unit?: string | null;
  minimum?: number | null;
  maximum?: number | null;
  step?: number | null;
  values?: string[] | null;
  operators?: string[] | null;
  defaultValue?: string | null;
  source?: string;
};

export type UnsupportedControl = {
  property: string;
  reason: string;
};

export type ApiDeviceProfile = {
  deviceId: string;
  name: string;
  typeId: string;
  typeLabel: string;
  accent: string;
  icon: string;
  summary: string;
  availability: string;
  hideFromHome: boolean;
  role?: string | null;
  controls: ResolvedFacet[];
  measures: ResolvedFacet[];
  settings: ResolvedFacet[];
  stats: string[];
  events: string[];
  scenario: { kind: string; label: string; slot: string; property?: string; defaultValue?: string }[];
  state: Record<string, unknown>;
  schedule?: Record<string, unknown> | null;
  scheduleId?: string | null;
  needsReview?: boolean;
  scenarioOptions?: ScenarioSlotOption[];
  unsupportedControls?: UnsupportedControl[];
};

export function optionsForSlot(profile: ApiDeviceProfile | undefined, slot: "trigger" | "condition" | "action") {
  return (profile?.scenarioOptions || []).filter((o) => o.slot === slot);
}

/** Compat JSON camelCase .NET */
export function normalizeProfile(raw: Record<string, unknown>): ApiDeviceProfile {
  const camel = raw as unknown as ApiDeviceProfile;
  // ASP.NET serialise en camelCase par défaut
  return {
    ...camel,
    controls: camel.controls || [],
    measures: camel.measures || [],
    settings: camel.settings || [],
    scenarioOptions: camel.scenarioOptions || [],
    unsupportedControls: camel.unsupportedControls || [],
  };
}

export function facetCurrentValue(facet: ResolvedFacet, state: Record<string, unknown>) {
  // Préférer l’état live (optimistic / devices) au snapshot figé du profil.
  if (Object.prototype.hasOwnProperty.call(state, facet.property)) return state[facet.property];
  if (facet.value !== undefined && facet.value !== null) return facet.value;
  return undefined;
}
