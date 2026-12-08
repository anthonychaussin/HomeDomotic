import assert from "node:assert/strict";
import { mock, test } from "node:test";
import { createRequestId, isUuidLike } from "./requestId.ts";

test("createRequestId returns a UUID-shaped string", () => {
  const id = createRequestId();
  assert.equal(isUuidLike(id), true);
});

test("createRequestId falls back when randomUUID is missing", () => {
  const original = globalThis.crypto;
  const getRandomValues = (bytes: Uint8Array) => {
    for (let i = 0; i < bytes.length; i++) bytes[i] = (i * 17 + 3) & 0xff;
    return bytes;
  };
  Object.defineProperty(globalThis, "crypto", {
    configurable: true,
    value: { getRandomValues },
  });
  try {
    const id = createRequestId();
    assert.equal(isUuidLike(id), true);
    assert.equal(id.charAt(14), "4");
  } finally {
    Object.defineProperty(globalThis, "crypto", { configurable: true, value: original });
  }
});

test("createRequestId falls back to Math.random when crypto is unavailable", () => {
  const original = globalThis.crypto;
  Object.defineProperty(globalThis, "crypto", { configurable: true, value: undefined });
  const random = mock.method(Math, "random", () => 0.42);
  try {
    const id = createRequestId();
    assert.equal(isUuidLike(id), true);
    assert.equal(id.charAt(14), "4");
  } finally {
    random.mock.restore();
    Object.defineProperty(globalThis, "crypto", { configurable: true, value: original });
  }
});
