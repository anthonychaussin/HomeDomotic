#!/usr/bin/env node
/**
 * HOM-43 — Analyse exhaustive des définitions zigbee-herdsman-converters.
 * Usage (depuis la racine HomeDomotic) :
 *   node scripts/analyze-z2m-exposes.mjs
 * Prérequis : npm install dans .local/herdsman-analysis (ou HERDSMAN_ROOT).
 *
 * Produit :
 *   - .local/herdsman-analysis/out/stats.json          (stats agrégées)
 *   - .local/herdsman-analysis/out/summary.md           (résumé lisible)
 *   - tests/.../fixtures/z2m-herdsman-sample.json       (échantillon anonymisé)
 *   - .local/herdsman-analysis/out/catalog-seed.json    (graine catalogue modèles)
 *
 * Ne touche PAS au broker / Pi. Ne commit PAS la base complète.
 */
import fs from "node:fs";
import path from "node:path";
import { createRequire } from "node:module";
import { fileURLToPath } from "node:url";

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(__dirname, "..");
const HERDSMAN_ROOT =
  process.env.HERDSMAN_ROOT ||
  path.join(ROOT, ".local", "herdsman-analysis", "node_modules", "zigbee-herdsman-converters");
const OUT_DIR =
  process.env.OUT_DIR || path.join(ROOT, ".local", "herdsman-analysis", "out");
const FIXTURE_OUT = path.join(
  ROOT,
  "tests",
  "HomeDomotic.Tests",
  "fixtures",
  "z2m-herdsman-sample.json"
);

if (!fs.existsSync(HERDSMAN_ROOT)) {
  console.error("Package introuvable:", HERDSMAN_ROOT);
  console.error("Installer : cd .local/herdsman-analysis && npm install zigbee-herdsman-converters");
  process.exit(1);
}

const require = createRequire(path.join(HERDSMAN_ROOT, "package.json"));
const zh = require(HERDSMAN_ROOT);
const devicesDir = path.join(HERDSMAN_ROOT, "dist", "devices");

const ACCESS = { STATE: 1, SET: 2, GET: 4 };

function toPlain(ex) {
  // Classes Expose → JSON sérialisable
  return JSON.parse(JSON.stringify(ex));
}

function resolveExposes(def) {
  let prepared;
  try {
    prepared = zh.prepareDefinition(def);
  } catch {
    prepared = def;
  }
  const raw = prepared.exposes;
  let list;
  try {
    list = typeof raw === "function" ? raw({}, {}) : raw;
  } catch {
    try {
      list = typeof raw === "function" ? raw() : raw;
    } catch {
      return [];
    }
  }
  if (!Array.isArray(list)) return [];
  try {
    return toPlain(list);
  } catch {
    return [];
  }
}

function walkFeatures(node, sink, ctx = {}) {
  if (!node || typeof node !== "object") return;
  const type = node.type;
  const endpoint = node.endpoint ?? ctx.endpoint ?? null;

  if (type) sink.exposeTypeCounts[type] = (sink.exposeTypeCounts[type] || 0) + 1;

  if (Array.isArray(node.features)) {
    for (const f of node.features) walkFeatures(f, sink, { endpoint });
  }
  if (Array.isArray(node.item_type?.features)) {
    for (const f of node.item_type.features) walkFeatures(f, sink, { endpoint });
  }

  const property = node.property;
  if (!property || typeof property !== "string") return;

  const access = typeof node.access === "number" ? node.access : 0;
  const flags = {
    state: (access & ACCESS.STATE) !== 0,
    set: (access & ACCESS.SET) !== 0,
    get: (access & ACCESS.GET) !== 0,
  };

  sink.propertyCounts[property] = (sink.propertyCounts[property] || 0) + 1;
  if (!sink.propertyMeta[property]) {
    sink.propertyMeta[property] = {
      types: {},
      units: {},
      withSet: 0,
      withGet: 0,
      withState: 0,
      endpoints: 0,
      samples: 0,
    };
  }
  const meta = sink.propertyMeta[property];
  meta.samples += 1;
  meta.types[type || "unknown"] = (meta.types[type || "unknown"] || 0) + 1;
  if (node.unit) meta.units[node.unit] = (meta.units[node.unit] || 0) + 1;
  if (flags.set) meta.withSet += 1;
  if (flags.get) meta.withGet += 1;
  if (flags.state) meta.withState += 1;
  if (endpoint) meta.endpoints += 1;

  sink.accessCombo[`${flags.state ? "R" : "-"}${flags.set ? "W" : "-"}${flags.get ? "G" : "-"}`] =
    (sink.accessCombo[`${flags.state ? "R" : "-"}${flags.set ? "W" : "-"}${flags.get ? "G" : "-"}`] || 0) + 1;

  if (endpoint) sink.endpointFeatureCount += 1;
}

function classifyHeuristic(exposeTypes, properties) {
  const types = new Set(exposeTypes.map((t) => t.toLowerCase()));
  const props = new Set(properties);
  if (types.has("light")) return "light";
  if (types.has("cover")) return "cover";
  if (types.has("lock")) return "lock";
  if (types.has("fan")) return "fan";
  if (types.has("climate")) {
    if ([...props].some((p) => /setpoint|system_mode|running_mode/.test(p))) return "thermostat";
    return "climate_sensor";
  }
  if (types.has("switch")) {
    if (props.has("brightness") || props.has("color_temp") || props.has("color")) return "light";
    if (props.has("power") || props.has("energy")) return "switch";
    return "switch_ambiguous";
  }
  if (props.has("action") || props.has("click")) return "remote";
  if (props.has("smoke") || props.has("gas") || props.has("carbon_monoxide")) return "smoke";
  if (props.has("water_leak")) return "water_leak";
  if (props.has("contact")) return "contact";
  if (props.has("occupancy") || props.has("presence")) return "presence";
  if (props.has("voc") || props.has("co2") || props.has("pm25") || props.has("formaldehyde")) return "air_quality";
  if (props.has("warning") || props.has("alarm") || props.has("siren_state")) return "siren";
  if (props.has("temperature") || props.has("humidity") || props.has("pressure")) return "climate_sensor";
  if (props.has("current_summ_delivered") || props.has("energy")) return "meter";
  return "generic";
}

function pickSamples(records) {
  /** Un échantillon représentatif par famille (anonymisé). */
  const wanted = [
    ["light_rgb", (r) => r.heuristic === "light" && r.properties.includes("color")],
    ["light_ct", (r) => r.heuristic === "light" && r.properties.includes("color_temp") && !r.properties.includes("color")],
    ["switch_plug", (r) => r.heuristic === "switch"],
    ["switch_onoff_only", (r) => r.heuristic === "switch_ambiguous"],
    ["cover_position", (r) => r.heuristic === "cover" && r.properties.includes("position")],
    ["cover_no_position", (r) => r.heuristic === "cover" && !r.properties.includes("position")],
    ["cover_tilt", (r) => r.heuristic === "cover" && r.properties.includes("tilt")],
    ["thermostat", (r) => r.heuristic === "thermostat"],
    ["lock", (r) => r.heuristic === "lock"],
    ["fan", (r) => r.heuristic === "fan"],
    ["remote_action", (r) => r.heuristic === "remote"],
    ["presence", (r) => r.heuristic === "presence"],
    ["contact", (r) => r.heuristic === "contact"],
    ["water_leak", (r) => r.heuristic === "water_leak"],
    ["smoke", (r) => r.heuristic === "smoke"],
    ["air_quality", (r) => r.heuristic === "air_quality"],
    ["siren", (r) => r.heuristic === "siren"],
    ["climate_sensor", (r) => r.heuristic === "climate_sensor"],
    ["meter", (r) => r.heuristic === "meter"],
    ["multichannel", (r) => r.hasEndpoint],
  ];
  const picked = [];
  const used = new Set();
  for (const [tag, pred] of wanted) {
    const hit = records.find((r, i) => !used.has(i) && pred(r));
    if (!hit) continue;
    used.add(records.indexOf(hit));
    picked.push({ tag, ...hit });
  }
  return picked;
}

function anonymizeFixture(sample, index) {
  const ieee = `0xhom43sample${String(index).padStart(4, "0")}`;
  const friendly = `sample_${sample.tag}`;
  return {
    ieee_address: ieee,
    type: "EndDevice",
    network_address: 1000 + index,
    friendly_name: friendly,
    manufacturer: sample.vendor || "SampleVendor",
    model_id: sample.model,
    definition: {
      model: sample.model,
      vendor: sample.vendor || "SampleVendor",
      description: `[sample] ${sample.tag}`,
      exposes: sample.exposes,
    },
    _hom43: {
      tag: sample.tag,
      heuristic: sample.heuristic,
      exposeTypes: sample.exposeTypes,
    },
  };
}

// --- main ---
fs.mkdirSync(OUT_DIR, { recursive: true });

const files = fs
  .readdirSync(devicesDir)
  .filter((f) => f.endsWith(".js") && f !== "index.js");

const sink = {
  exposeTypeCounts: {},
  propertyCounts: {},
  propertyMeta: {},
  accessCombo: {},
  endpointFeatureCount: 0,
  heuristicCounts: {},
  comboMotifs: {},
  edgeCases: {
    coverWithoutPosition: 0,
    coverWithTilt: 0,
    thermostat: 0,
    lock: 0,
    fan: 0,
    siren: 0,
    contact: 0,
    waterLeak: 0,
    smoke: 0,
    airQuality: 0,
    remote: 0,
    multichannel: 0,
    climateAsSensorOnly: 0,
  },
};

let definitionCount = 0;
let exposeResolveErrors = 0;
const records = [];

for (const file of files) {
  let mod;
  try {
    mod = require(path.join(devicesDir, file));
  } catch {
    continue;
  }
  const defs = Array.isArray(mod) ? mod : mod.definitions || mod.default;
  if (!Array.isArray(defs)) continue;

  for (const def of defs) {
    if (!def || typeof def !== "object") continue;
    definitionCount += 1;
    let exposes;
    try {
      exposes = resolveExposes(def);
    } catch {
      exposeResolveErrors += 1;
      exposes = [];
    }

    const exposeTypes = [];
    const properties = [];
    let hasEndpoint = false;
    const localSink = {
      exposeTypeCounts: {},
      propertyCounts: {},
      propertyMeta: {},
      accessCombo: {},
      endpointFeatureCount: 0,
    };

    for (const node of exposes) {
      if (node?.type) exposeTypes.push(node.type);
      walkFeatures(node, localSink);
      walkFeatures(node, sink);
    }
    for (const p of Object.keys(localSink.propertyCounts)) properties.push(p);
    hasEndpoint = localSink.endpointFeatureCount > 0;

    const heuristic = classifyHeuristic(exposeTypes, properties);
    sink.heuristicCounts[heuristic] = (sink.heuristicCounts[heuristic] || 0) + 1;

    // Motifs de combinaison (expose types top-level)
    const motif = [...new Set(exposeTypes)].sort().join("+") || "(none)";
    sink.comboMotifs[motif] = (sink.comboMotifs[motif] || 0) + 1;

    // Cas limites
    if (exposeTypes.includes("cover") && !properties.includes("position")) sink.edgeCases.coverWithoutPosition += 1;
    if (properties.includes("tilt")) sink.edgeCases.coverWithTilt += 1;
    if (heuristic === "thermostat") sink.edgeCases.thermostat += 1;
    if (heuristic === "lock") sink.edgeCases.lock += 1;
    if (heuristic === "fan") sink.edgeCases.fan += 1;
    if (heuristic === "siren") sink.edgeCases.siren += 1;
    if (heuristic === "contact") sink.edgeCases.contact += 1;
    if (heuristic === "water_leak") sink.edgeCases.waterLeak += 1;
    if (heuristic === "smoke") sink.edgeCases.smoke += 1;
    if (heuristic === "air_quality") sink.edgeCases.airQuality += 1;
    if (heuristic === "remote") sink.edgeCases.remote += 1;
    if (hasEndpoint) sink.edgeCases.multichannel += 1;
    if (exposeTypes.includes("climate") && heuristic === "climate_sensor") sink.edgeCases.climateAsSensorOnly += 1;

    records.push({
      model: def.model || def.zigbeeModel?.[0] || file,
      vendor: def.vendor || null,
      file: file.replace(/\.js$/, ""),
      exposeTypes: [...new Set(exposeTypes)],
      properties,
      heuristic,
      hasEndpoint,
      exposes,
    });
  }
}

const topProperties = Object.entries(sink.propertyCounts)
  .sort((a, b) => b[1] - a[1])
  .slice(0, 80);
const topMotifs = Object.entries(sink.comboMotifs)
  .sort((a, b) => b[1] - a[1])
  .slice(0, 40);

const samples = pickSamples(records);
const fixtures = samples.map((s, i) => anonymizeFixture(s, i + 1));

const catalogSeed = records
  .filter((r) =>
    ["light", "switch", "cover", "thermostat", "lock", "fan", "remote", "presence", "contact", "water_leak", "smoke", "air_quality", "siren", "climate_sensor", "meter"].includes(
      r.heuristic
    )
  )
  .slice(0, 0); // seed volontairement vide ici — généré à part pour modèles maison

// Seed catalogue : un modèle exemplaire par famille (pas toute la base)
const catalogByFamily = {};
for (const s of samples) {
  catalogByFamily[s.tag] = {
    modelKey: s.model,
    vendor: s.vendor,
    typeHint: s.heuristic,
    exposeTypes: s.exposeTypes,
    notes: `Échantillon herdsman (${s.file})`,
  };
}

const stats = {
  generatedAt: new Date().toISOString(),
  package: "zigbee-herdsman-converters",
  packagePath: HERDSMAN_ROOT,
  vendorFiles: files.length,
  definitionCount,
  exposeResolveErrors,
  exposeTypeCounts: sink.exposeTypeCounts,
  accessCombo: sink.accessCombo,
  endpointFeatureCount: sink.endpointFeatureCount,
  heuristicCounts: sink.heuristicCounts,
  edgeCases: sink.edgeCases,
  topProperties: Object.fromEntries(topProperties),
  propertyMetaTop: Object.fromEntries(
    topProperties.slice(0, 40).map(([p]) => [p, sink.propertyMeta[p]])
  ),
  topMotifs: Object.fromEntries(topMotifs),
  sampleTags: samples.map((s) => s.tag),
};

fs.writeFileSync(path.join(OUT_DIR, "stats.json"), JSON.stringify(stats, null, 2));
fs.writeFileSync(path.join(OUT_DIR, "catalog-seed.json"), JSON.stringify(catalogByFamily, null, 2));
fs.mkdirSync(path.dirname(FIXTURE_OUT), { recursive: true });
fs.writeFileSync(
  FIXTURE_OUT,
  JSON.stringify(
    {
      _comment:
        "Échantillon anonymisé généré par scripts/analyze-z2m-exposes.mjs — ne pas confondre avec un inventaire réel.",
      devices: fixtures,
    },
    null,
    2
  )
);

const md = [];
md.push(`# Analyse zigbee-herdsman-converters`);
md.push("");
md.push(`Généré : ${stats.generatedAt}`);
md.push(`Définitions : **${definitionCount}** (${files.length} fichiers vendeurs)`);
md.push(`Erreurs résolution exposes : ${exposeResolveErrors}`);
md.push("");
md.push(`## Types d'expose (nœuds)`);
for (const [k, v] of Object.entries(sink.exposeTypeCounts).sort((a, b) => b[1] - a[1])) {
  md.push(`- \`${k}\` : ${v}`);
}
md.push("");
md.push(`## Heuristique familles`);
for (const [k, v] of Object.entries(sink.heuristicCounts).sort((a, b) => b[1] - a[1])) {
  md.push(`- **${k}** : ${v}`);
}
md.push("");
md.push(`## Cas limites`);
for (const [k, v] of Object.entries(sink.edgeCases)) {
  md.push(`- ${k} : ${v}`);
}
md.push("");
md.push(`## Top propriétés`);
for (const [k, v] of topProperties.slice(0, 30)) {
  md.push(`- \`${k}\` : ${v}`);
}
md.push("");
md.push(`## Échantillons exportés`);
md.push(samples.map((s) => s.tag).join(", "));
fs.writeFileSync(path.join(OUT_DIR, "summary.md"), md.join("\n"));

console.log(JSON.stringify({
  definitionCount,
  vendorFiles: files.length,
  exposeTypes: sink.exposeTypeCounts,
  heuristics: sink.heuristicCounts,
  edgeCases: sink.edgeCases,
  samples: samples.map((s) => s.tag),
  out: OUT_DIR,
  fixture: FIXTURE_OUT,
}, null, 2));
