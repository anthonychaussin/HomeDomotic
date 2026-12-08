const UUID_RE =
  /^[0-9a-f]{8}-[0-9a-f]{4}-[1-8][0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/i;

function bytesToUuid(bytes: Uint8Array): string {
  bytes[6] = (bytes[6] & 0x0f) | 0x40;
  bytes[8] = (bytes[8] & 0x3f) | 0x80;
  const hex = Array.from(bytes, (byte) => byte.toString(16).padStart(2, "0")).join("");
  return [hex.slice(0, 8), hex.slice(8, 12), hex.slice(12, 16), hex.slice(16, 20), hex.slice(20)].join("-");
}

function uuidFromMathRandom(): string {
  const bytes = new Uint8Array(16);
  for (let i = 0; i < 16; i++) bytes[i] = Math.floor(Math.random() * 256);
  return bytesToUuid(bytes);
}

/** UUID v4 utilisable hors contexte sécurisé (HTTP LAN) où crypto.randomUUID manque. */
export function createRequestId(): string {
  const c = typeof globalThis !== "undefined" ? (globalThis as { crypto?: Crypto }).crypto : undefined;
  if (c && typeof c.randomUUID === "function") {
    try {
      return c.randomUUID();
    } catch {
      /* insecure context / polyfill quirks */
    }
  }
  if (c && typeof c.getRandomValues === "function") {
    try {
      return bytesToUuid(c.getRandomValues(new Uint8Array(16)));
    } catch {
      /* fall through */
    }
  }
  return uuidFromMathRandom();
}

export function isUuidLike(value: string): boolean {
  return UUID_RE.test(value);
}
