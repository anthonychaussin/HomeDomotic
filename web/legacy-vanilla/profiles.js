/** Device profiles aligned with the Android DeviceProfile model. */
(function (global) {
  function parseState(device) {
    try { return typeof device.state === "string" ? JSON.parse(device.state) : (device.state || {}); }
    catch { return {}; }
  }

  function brightnessToPct(brightness) {
    return Math.round((Math.max(0, Math.min(254, brightness)) / 254) * 100);
  }
  function pctToBrightness(pct) {
    return Math.round((Math.max(0, Math.min(100, pct)) / 100) * 254);
  }
  function colorTempLabel(mired) {
    if (mired <= 200) return "blanc froid";
    if (mired <= 280) return "blanc neutre";
    if (mired <= 330) return "blanc chaud";
    return "blanc très chaud";
  }
  function miredToApproxHex(mired) {
    const t = (370 - Math.max(153, Math.min(370, mired))) / (370 - 153);
    const r = 255;
    const g = Math.max(0, Math.min(255, Math.round(180 + t * 50)));
    const b = Math.max(0, Math.min(255, Math.round(120 + t * 120)));
    return "#" + [r, g, b].map(v => v.toString(16).padStart(2, "0")).join("").toUpperCase();
  }
  function xyToHex(x, y) {
    if (y <= 0.0001) return null;
    const Y = 1, X = (x / y) * Y, Z = ((1 - x - y) / y) * Y;
    let r = X * 3.2406 + Y * -1.5372 + Z * -0.4986;
    let g = X * -0.9689 + Y * 1.8758 + Z * 0.0415;
    let b = X * 0.0557 + Y * -0.2040 + Z * 1.0570;
    const gamma = c => {
      const v = c <= 0.0031308 ? 12.92 * c : 1.055 * Math.pow(Math.max(0, c), 1 / 2.4) - 0.055;
      return Math.round(Math.max(0, Math.min(1, v)) * 255);
    };
    return "#" + [gamma(r), gamma(g), gamma(b)].map(v => v.toString(16).padStart(2, "0")).join("").toUpperCase();
  }
  function extractColorHex(state) {
    const color = state.color;
    if (!color || typeof color !== "object") return null;
    if (typeof color.hex === "string" && /^#[0-9a-fA-F]{6}$/.test(color.hex)) return color.hex.toUpperCase();
    if ("x" in color && "y" in color) return xyToHex(Number(color.x), Number(color.y));
    if ("r" in color && "g" in color && "b" in color)
      return "#" + [color.r, color.g, color.b].map(v => Number(v).toString(16).padStart(2, "0")).join("").toUpperCase();
    return null;
  }
  function formatNumber(value) {
    return Number.isInteger(value) ? String(value) : value.toFixed(1);
  }
  /** Libellés FR pour exposes Zigbee (capteurs présence, etc.) — pas de jargon technique. */
  const propertyLabels = {
    fading_time: "Délai d’absence",
    detection_distance: "Distance",
    detection_range: "Distance",
    motion_detection_sensitivity: "Sensibilité mouvement",
    static_detection_sensitivity: "Sensibilité présence",
    motion_sensitivity: "Sensibilité mouvement",
    sensitivity: "Sensibilité",
    indicator: "Voyant LED",
    led_indicator: "Voyant LED",
    anti_interference: "Anti-interférences"
  };
  const propertyOrder = [
    "detection_distance", "detection_range", "fading_time",
    "motion_detection_sensitivity", "motion_sensitivity",
    "static_detection_sensitivity", "sensitivity",
    "indicator", "led_indicator", "anti_interference"
  ];
  function propertyLabel(property) {
    return propertyLabels[property] || String(property || "").replace(/_/g, " ");
  }
  function sortWritable(list) {
    return [...(list || [])].sort((a, b) => {
      const ia = propertyOrder.indexOf(a.property);
      const ib = propertyOrder.indexOf(b.property);
      return (ia < 0 ? 99 : ia) - (ib < 0 ? 99 : ib) ||
        String(a.property).localeCompare(String(b.property), "fr");
    });
  }
  function formatCapabilityValue(property, value, unit) {
    if (value == null || value === "") return "—";
    if (property === "fading_time") {
      const s = Number(value);
      if (!Number.isFinite(s)) return String(value);
      if (s >= 60 && s % 60 === 0) return (s / 60) + " min";
      if (s >= 60) return Math.floor(s / 60) + " min " + (s % 60) + " s";
      return s + " s";
    }
    if (property === "detection_distance" || property === "detection_range") {
      const n = Number(value);
      return Number.isFinite(n) ? formatNumber(n) + " m" : String(value);
    }
    const n = Number(value);
    const text = Number.isFinite(n) ? formatNumber(n) : String(value);
    return unit ? text + " " + unit : text;
  }
  function capabilityUiRange(capability, current) {
    let min = capability.minimum ?? 0;
    let max = capability.maximum ?? 100;
    let step = capability.step ?? 1;
    if (capability.property === "fading_time") {
      const cur = Number(current);
      max = Math.min(max, Math.max(600, Number.isFinite(cur) ? cur : 0));
    }
    return { min, max, step };
  }
  function capBool(item, ...keys) {
    return keys.some(k => item && item[k] === true);
  }
  function capString(item, ...keys) {
    for (const k of keys) if (item && item[k] != null && item[k] !== "") return String(item[k]);
    return "";
  }
  function parseCapabilities(array) {
    return (array || []).map(item => {
      if (!item) return null;
      const property = capString(item, "property", "Property");
      if (!property) return null;
      return {
        property,
        type: capString(item, "type", "Type") || "unknown",
        canRead: capBool(item, "canRead", "CanRead"),
        canWrite: capBool(item, "canWrite", "CanWrite"),
        minimum: item.minimum ?? item.Minimum ?? null,
        maximum: item.maximum ?? item.Maximum ?? null,
        step: item.step ?? item.Step ?? null,
        unit: capString(item, "unit", "Unit") || null,
        values: item.values || item.Values || []
      };
    }).filter(Boolean);
  }
  function inferWritable(state, role) {
    const inferred = [];
    const add = (property, type, opts = {}) => inferred.push({
      property, type, canRead: true, canWrite: true,
      minimum: opts.min ?? null, maximum: opts.max ?? null, step: opts.step ?? null,
      unit: opts.unit ?? null, values: opts.values || []
    });
    if (role === "shutter" || ["OPEN", "CLOSE"].includes(state.state) || "position" in state) {
      add("state", "enum", { values: ["OPEN", "CLOSE", "STOP"] });
      if ("position" in state || role === "shutter") add("position", "numeric", { min: 0, max: 100, unit: "%" });
      if ("tilt" in state) add("tilt", "numeric", { min: 0, max: 100, unit: "%" });
    } else if ("brightness" in state || "color_temp" in state || "color" in state || role === "light") {
      add("state", "binary", { values: ["ON", "OFF"] });
      if ("brightness" in state || role === "light") add("brightness", "numeric", { min: 0, max: 254 });
      if ("color_temp" in state || role === "light") add("color_temp", "numeric", { min: 153, max: 370 });
      if ("color" in state || role === "light") add("color", "unknown");
    } else if (role === "plug" || ["ON", "OFF"].includes(state.state)) {
      add("state", "binary", { values: ["ON", "OFF"] });
    }
    return inferred;
  }
  function readableSummary(state) {
    const parts = [];
    if ("temperature" in state) parts.push(formatNumber(Number(state.temperature)) + " °C");
    if ("humidity" in state) parts.push(formatNumber(Number(state.humidity)) + " %");
    if ("state" in state) parts.push(String(state.state));
    return parts.join(" · ");
  }
  function lightAccent(profile) {
    if (profile.powerOn === false) return "#5A6470";
    if ((profile.colorMode === "xy" || profile.colorMode === "hs") && profile.colorHex) return profile.colorHex;
    if (profile.canColorTemp && profile.colorTempMired != null) return miredToApproxHex(profile.colorTempMired);
    if (profile.colorHex) return profile.colorHex;
    if (profile.powerOn === true) return "#F2C27A";
    return "#7ADBCB";
  }
  function lightSummary(device, profile) {
    if (device.availability === "offline") {
      if (profile.powerOn === true) return "Hors ligne · Allumée";
      if (profile.powerOn === false) return "Hors ligne · Éteinte";
      return "Hors ligne";
    }
    const parts = [];
    if (profile.powerOn === true) parts.push("Allumée");
    if (profile.powerOn === false) parts.push("Éteinte");
    if (profile.brightnessPct != null) parts.push(profile.brightnessPct + " %");
    if (profile.colorMode === "color_temp" || (profile.colorTempMired != null && profile.colorMode !== "xy" && profile.colorMode !== "hs"))
      parts.push(colorTempLabel(profile.colorTempMired));
    else if (profile.colorHex) parts.push("couleur");
    return parts.join(" · ") || "Lumière";
  }
  function sensorSummary(device, profile) {
    const parts = [];
    if (device.availability === "offline") parts.push("Hors ligne");
    if (profile.temperature != null) parts.push(formatNumber(profile.temperature) + " °C");
    if (profile.humidity != null) parts.push(formatNumber(profile.humidity) + " %");
    if (profile.occupancy === true) parts.push("Présence");
    if (profile.occupancy === false) parts.push("Libre");
    if (profile.illuminance != null) parts.push(formatNumber(profile.illuminance) + " lx");
    if (profile.battery != null) parts.push("Batt. " + profile.battery + " %");
    if (profile.batteryLow) parts.push("Batterie faible");
    if (profile.tamper) parts.push("Altéré");
    return parts.join(" · ") || "Capteur";
  }
  function switchSummary(device, state) {
    const parts = [];
    if (device.availability === "offline") parts.push("Hors ligne");
    else if (state.state === "ON") parts.push("Allumée");
    else if (state.state === "OFF") parts.push("Éteinte");
    else parts.push("Prise");
    const watts = Number(state.power);
    if (Number.isFinite(watts)) parts.push(formatNumber(watts) + " W");
    return parts.join(" · ");
  }
  const coverSamples = new Map();
  function closureState(device, position) {
    const now = Date.now();
    const previous = coverSamples.get(device.id);
    if (position == null || device.availability === "offline" || device.stateFresh === false) {
      coverSamples.delete(device.id);
      return "Position inconnue";
    }
    let direction = previous?.direction;
    let until = previous?.until || 0;
    if (previous && previous.position !== position && now - previous.seen < 20000) {
      direction = position > previous.position ? "Fermeture en cours" : "Ouverture en cours";
      until = now + 15000;
    }
    coverSamples.set(device.id, {position, seen: now, direction, until});
    if (position === 0) return "OPEN";
    if (position === 100) return "CLOSE";
    return now < until ? direction : "Partiellement ouvert";
  }

  function coverSummary(device, profile) {
    const parts = [];
    if (device.availability === "offline") parts.push("Hors ligne");
    if (profile.state === "OPEN") parts.push("Ouvert");
    else if (profile.state === "CLOSE") parts.push("Fermé");
    else if (profile.state) parts.push(profile.state);
    if (profile.position != null) parts.push((profile.closureScale ? "Fermeture " : "") + profile.position + " %");
    if (profile.tilt != null) parts.push("Lames " + profile.tilt + " %");
    return parts.join(" · ") || "Volet";
  }

  const kindAccents = {
    light: "#F2C27A",
    sensor: "#3DB8A8",
    cover: "#6B8CAE",
    switch: "#E8A838",
    heater: "#D4784A",
    remote: "#6E6670",
    generic: "#9A7B8C"
  };

  function resolveProfile(device, role, closureScale = false) {
    const state = parseState(device);
    if (role === "remote") {
      return {
        kind: "remote",
        device,
        state,
        estimated: false,
        hideFromHome: true,
        writable: [],
        advanced: [],
        accent: kindAccents.remote,
        summary: device.availability === "offline" ? "Hors ligne" : "Télécommande"
      };
    }
    const caps = parseCapabilities(device.capabilities);
    const estimated = caps.length === 0;
    const writable = caps.length ? caps.filter(c => c.canWrite) : inferWritable(state, role);
    const byProperty = Object.fromEntries(writable.map(c => [c.property, c]));
    const hasWrite = p => p in byProperty;
    const hasState = (...keys) => keys.some(k => k in state);

    const stateValues = byProperty.state && byProperty.state.values ? byProperty.state.values : [];
    let looksLight = role === "light";
    if (!role) {
      looksLight = hasWrite("brightness") || hasWrite("color_temp") || hasWrite("color") ||
        hasState("brightness", "color_temp", "color") ||
        (hasWrite("state") && ["ON", "OFF"].includes(state.state) && hasState("brightness"));
    }
    let looksCover = role === "shutter";
    if (!role) {
      looksCover = hasWrite("position") || hasWrite("tilt") ||
        ["OPEN", "CLOSE"].includes(state.state) ||
        (hasWrite("state") && stateValues.some(v => ["OPEN", "CLOSE"].includes(v)));
    }
    const looksSensor = role === "sensor" || (!role && hasState("temperature", "humidity", "occupancy", "presence", "illuminance"));
    const looksSwitch = role === "plug" || (!role && hasWrite("state") && !looksLight && !looksCover &&
      (stateValues.some(v => ["ON", "OFF"].includes(v)) || ["ON", "OFF"].includes(state.state)));
    const looksHeater = role === "heater";

    if (looksLight) {
      const props = new Set(writable.map(c => c.property));
      const brightness = "brightness" in state ? Number(state.brightness) : null;
      const mired = "color_temp" in state ? Number(state.color_temp) : null;
      const advancedKeys = new Set(["state", "brightness", "color_temp", "color"]);
      const profile = {
        kind: "light",
        device,
        state,
        estimated,
        canPower: props.has("state") || "state" in state,
        canBrightness: props.has("brightness") || "brightness" in state,
        canColorTemp: props.has("color_temp") || "color_temp" in state,
        canColor: props.has("color") || "color" in state,
        powerOn: state.state === "ON" ? true : state.state === "OFF" ? false : null,
        brightnessPct: brightness == null ? null : brightnessToPct(brightness),
        colorTempMired: mired,
        colorHex: extractColorHex(state),
        colorMode: state.color_mode || null,
        advanced: writable.filter(c => !advancedKeys.has(c.property)),
        writable
      };
      profile.accent = lightAccent(profile);
      profile.summary = lightSummary(device, profile);
      return profile;
    }
    if (looksCover) {
      const profile = {
        kind: "cover",
        device,
        state,
        estimated,
        canState: "state" in byProperty || "state" in state,
        canPosition: "position" in byProperty || "position" in state,
        canTilt: "tilt" in byProperty || "tilt" in state,
        state: state.state || null,
        position: "position" in state ? Number(state.position) : null,
        tilt: "tilt" in state ? Number(state.tilt) : null,
        stateValues: (byProperty.state?.values?.length ? byProperty.state.values : ["OPEN", "CLOSE", "STOP"]),
        advanced: writable.filter(c => !["state", "position", "tilt"].includes(c.property)),
        writable,
        accent: kindAccents.cover
      };
      profile.closureScale = closureScale;
      if (closureScale) {
        const value = state.position;
        profile.position = Number.isFinite(value) && value >= 0 && value <= 100 ? value : null;
        profile.state = closureState(device, profile.position);
      }
      profile.summary = coverSummary(device, profile);
      return profile;
    }
    if (looksSensor && (!writable.length || !looksSwitch)) {
      const settings = sortWritable(writable);
      const profile = {
        kind: "sensor",
        device,
        state,
        estimated,
        temperature: "temperature" in state ? Number(state.temperature) : null,
        humidity: "humidity" in state ? Number(state.humidity) : null,
        illuminance: "illuminance" in state ? Number(state.illuminance) : null,
        occupancy: "occupancy" in state ? Boolean(state.occupancy) :
          ("presence" in state ? Boolean(state.presence) : null),
        battery: "battery" in state ? Number(state.battery) : null,
        tamper: "tamper" in state ? Boolean(state.tamper) : null,
        batteryLow: "battery_low" in state ? Boolean(state.battery_low) : null,
        advanced: settings,
        writable: settings,
        accent: kindAccents.sensor
      };
      profile.summary = sensorSummary(device, profile);
      return profile;
    }
    if (looksSwitch) {
      const on = state.state === "ON";
      const watts = "power" in state && Number.isFinite(Number(state.power)) ? Number(state.power) : null;
      return {
        kind: "switch",
        device,
        state,
        estimated,
        powerOn: state.state === "ON" ? true : state.state === "OFF" ? false : null,
        powerWatts: watts,
        stateValues: (byProperty.state?.values?.length ? byProperty.state.values : ["ON", "OFF"]),
        advanced: writable.filter(c => c.property !== "state"),
        writable,
        accent: on ? kindAccents.switch : "#5A6470",
        summary: switchSummary(device, state)
      };
    }
    if (looksHeater) {
      return {
        kind: "generic",
        device,
        state,
        estimated,
        writable,
        advanced: writable,
        accent: kindAccents.heater,
        summary: device.availability === "offline" ? "Hors ligne" : (readableSummary(state) || "Chauffage")
      };
    }
    if (writable.length) {
      return {
        kind: "generic",
        device,
        state,
        estimated,
        writable,
        advanced: writable,
        accent: kindAccents.generic,
        summary: device.availability === "offline" ? "Hors ligne" : (readableSummary(state) || (writable.length + " contrôle(s)"))
      };
    }
    if (looksSensor) {
      const settings = sortWritable(writable);
      const profile = {
        kind: "sensor", device, state, estimated,
        temperature: "temperature" in state ? Number(state.temperature) : null,
        humidity: "humidity" in state ? Number(state.humidity) : null,
        illuminance: "illuminance" in state ? Number(state.illuminance) : null,
        occupancy: "occupancy" in state ? Boolean(state.occupancy) :
          ("presence" in state ? Boolean(state.presence) : null),
        battery: "battery" in state ? Number(state.battery) : null,
        tamper: "tamper" in state ? Boolean(state.tamper) : null,
        batteryLow: "battery_low" in state ? Boolean(state.battery_low) : null,
        advanced: settings, writable: settings, accent: kindAccents.sensor
      };
      profile.summary = sensorSummary(device, profile);
      return profile;
    }
    return {
      kind: "generic", device, state, estimated, writable: [], advanced: [],
      accent: kindAccents.generic,
      summary: device.availability === "offline" ? "Hors ligne" : (readableSummary(state) || "Appareil")
    };
  }

  function deviceRole(configs, deviceId) {
    const assignment = (configs || []).find(c => c.kind === "assignment" && !c.deleted && c.data?.deviceId === deviceId);
    return assignment?.data?.role || null;
  }

  function buildRoomSections(devices, configs) {
    const rooms = (configs || []).filter(c => c.kind === "room" && !c.deleted)
      .sort((a, b) => String(a.data?.name || "").localeCompare(String(b.data?.name || ""), "fr"));
    const assignments = (configs || []).filter(c => c.kind === "assignment" && !c.deleted);
    const byDevice = Object.fromEntries(assignments.map(a => [a.data.deviceId, a]));
    const grouped = new Map();
    rooms.forEach(r => grouped.set(r.id, []));
    grouped.set(null, []);
    [...devices].sort((a, b) => String(a.name).localeCompare(String(b.name), "fr")).forEach(device => {
      const assignment = byDevice[device.id];
      const role = assignment?.data?.role || null;
      if (role === "remote") return;
      const roomId = assignment?.data?.roomId && rooms.some(r => r.id === assignment.data.roomId)
        ? assignment.data.roomId : null;
      const profile = resolveProfile(device, role, role === "shutter" && assignment?.data?.coverPositionScale === "closure");
      if (profile.hideFromHome) return;
      if (!grouped.has(roomId)) grouped.set(roomId, []);
      grouped.get(roomId).push({ device, profile, role, roomId, assignmentId: assignment?.id || null });
    });
    const sections = [];
    rooms.forEach(room => {
      const items = grouped.get(room.id) || [];
      if (items.length) sections.push({ roomId: room.id, name: room.data?.name || "Pièce", items });
    });
    const orphan = grouped.get(null) || [];
    if (orphan.length) sections.push({ roomId: null, name: "Non rangés", items: orphan });
    return sections;
  }

  global.HomeProfiles = {
    parseState, brightnessToPct, pctToBrightness, colorTempLabel, extractColorHex, miredToApproxHex,
    resolveProfile, deviceRole, buildRoomSections, formatNumber, kindAccents,
    propertyLabel, formatCapabilityValue, capabilityUiRange, sortWritable
  };
})(window);
