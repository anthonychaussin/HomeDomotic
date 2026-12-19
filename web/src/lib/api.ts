const KEY = "localKey";

export function getLocalKey(): string {
  return sessionStorage.getItem(KEY) || "";
}

export function setLocalKey(value: string) {
  if (value) sessionStorage.setItem(KEY, value);
  else sessionStorage.removeItem(KEY);
}

export class ApiError extends Error {
  status: number;
  constructor(status: number, message: string) {
    super(message);
    this.status = status;
  }
}

export async function api<T = unknown>(
  path: string,
  method: string = "GET",
  body?: unknown
): Promise<T> {
  const res = await fetch("/api/" + path.replace(/^\//, ""), {
    method,
    headers: {
      "X-Local-Key": getLocalKey(),
      "Content-Type": "application/json",
    },
    body: body === undefined ? undefined : JSON.stringify(body),
    cache: "no-store",
  });
  if (!res.ok) {
    const text = (await res.text()) || String(res.status);
    if (res.status === 401 || res.status === 403)
      throw new ApiError(res.status, "Connectez-vous avec la clé locale.");
    throw new ApiError(res.status, text);
  }
  if (res.status === 204 || res.status === 202) return null as T;
  return res.json() as Promise<T>;
}

export type Device = {
  id: string;
  name: string;
  state: string;
  updatedAt: string;
  availability: string;
  stateFresh?: boolean;
  capabilities?: Capability[];
  ieeeAddress?: string | null;
  mqttName?: string | null;
  discoveredTypeId?: string | null;
  needsReview?: boolean;
};

export type Capability = {
  property: string;
  type: string;
  canRead: boolean;
  canWrite: boolean;
  minimum?: number | null;
  maximum?: number | null;
  step?: number | null;
  unit?: string | null;
  values?: string[];
};

export type ConfigItem = {
  id: string;
  kind: string;
  data: Record<string, unknown>;
  deleted?: boolean;
  editedAt?: string;
};

export type LinkyPoint = {
  hour: string;
  property: string;
  start: string;
  end: string;
  first: number;
  last: number;
  minimum: number;
  maximum: number;
  average: number;
  samples: number;
  /** Jour regroupé (plus de 30 jours) : un seul point par jour, à minuit. */
  daily?: boolean;
};

export function parseState(device: Device): Record<string, unknown> {
  try {
    return typeof device.state === "string" ? JSON.parse(device.state) : (device.state as Record<string, unknown>) || {};
  } catch {
    return {};
  }
}

export function byKind(configs: ConfigItem[], kind: string) {
  return configs.filter((c) => c.kind === kind && !c.deleted);
}
