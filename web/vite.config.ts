import tailwindcss from "@tailwindcss/vite";
import react from "@vitejs/plugin-react";
import { defineConfig } from "vite";
import { execSync } from "node:child_process";

function buildStamp() {
  if (process.env.HOMEDOMOTIC_BUILD && process.env.HOMEDOMOTIC_BUILD !== "unknown") {
    return process.env.HOMEDOMOTIC_BUILD;
  }
  try {
    return execSync("git rev-parse --short HEAD", { encoding: "utf8" }).trim();
  } catch {
    return new Date().toISOString().slice(0, 16);
  }
}

const stamp = buildStamp();

export default defineConfig({
  plugins: [
    react(),
    tailwindcss(),
    {
      name: "homedomotic-build-stamp",
      transformIndexHtml(html) {
        return html.replace(/%VITE_BUILD_STAMP%/g, stamp);
      },
    },
  ],
  define: {
    __HOMEDOMOTIC_BUILD__: JSON.stringify(stamp),
  },
  server: {
    proxy: {
      "/api": "http://127.0.0.1:8080",
      "/labels.json": "http://127.0.0.1:8080",
      "/apartment-plan.png": "http://127.0.0.1:8080",
      "/apartment-trace.svg": "http://127.0.0.1:8080",
    },
  },
  build: {
    outDir: "dist",
    sourcemap: false,
  },
});
