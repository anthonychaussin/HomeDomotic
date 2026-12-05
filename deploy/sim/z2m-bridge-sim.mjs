#!/usr/bin/env node
/**
 * Simulateur Zigbee2MQTT minimal pour tests d'installation.
 * - Publie zigbee2mqtt/bridge/devices (retain) depuis une fixture JSON
 * - Écoute les topics .../set et journalise FORBIDDEN_SET si une commande apparaît
 *   (la découverte HomeDomotic ne doit rien publier ici)
 * Aucune clé USB, aucun permit_join.
 */
import fs from "node:fs";
import net from "node:net";
import { createRequire } from "node:module";

const MQTT_URL = process.env.MQTT_URL || "mqtt://mqtt:1883";
const DEVICES_FILE = process.env.DEVICES_FILE || "/sim/devices.json";

function parseUrl(url) {
  const u = new URL(url);
  return { host: u.hostname, port: Number(u.port || 1883) };
}

/** Client MQTT v3.1.1 minimal (CONNECT + PUBLISH + SUBSCRIBE) sans dépendance npm. */
function mqttConnect({ host, port }) {
  return new Promise((resolve, reject) => {
    const socket = net.connect({ host, port }, () => {
      const clientId = Buffer.from("hom45-sim");
      const remaining = 2 + 4 + 1 + 1 + 2 + 2 + clientId.length; // protocol + flags + keepalive + clientId
      const packet = Buffer.alloc(2 + remaining);
      let o = 0;
      packet[o++] = 0x10; // CONNECT
      packet[o++] = remaining;
      packet.writeUInt16BE(4, o); o += 2;
      packet.write("MQTT", o); o += 4;
      packet[o++] = 4; // protocol level
      packet[o++] = 0x02; // clean session
      packet.writeUInt16BE(30, o); o += 2; // keepalive
      packet.writeUInt16BE(clientId.length, o); o += 2;
      clientId.copy(packet, o);
      socket.write(packet);
    });
    socket.once("error", reject);
    socket.on("data", (buf) => {
      // CONNACK
      if (buf[0] === 0x20 && buf[3] === 0x00) {
        resolve(socket);
      } else if (buf[0] === 0x20) {
        reject(new Error("MQTT CONNACK refused: " + buf[3]));
      }
    });
  });
}

function encodeString(s) {
  const b = Buffer.from(s, "utf8");
  const out = Buffer.alloc(2 + b.length);
  out.writeUInt16BE(b.length, 0);
  b.copy(out, 2);
  return out;
}

function encodeRemainingLength(n) {
  const bytes = [];
  do {
    let enc = n % 128;
    n = Math.floor(n / 128);
    if (n > 0) enc |= 0x80;
    bytes.push(enc);
  } while (n > 0);
  return Buffer.from(bytes);
}

function mqttPublish(socket, topic, payload, retain = false) {
  const t = encodeString(topic);
  const p = Buffer.from(payload, "utf8");
  const remaining = t.length + p.length;
  const header = Buffer.from([0x30 | (retain ? 0x01 : 0)]);
  socket.write(Buffer.concat([header, encodeRemainingLength(remaining), t, p]));
}

function mqttSubscribe(socket, topic) {
  const packetId = Buffer.alloc(2);
  packetId.writeUInt16BE(1, 0);
  const t = encodeString(topic);
  const qos = Buffer.from([0]);
  const remaining = 2 + t.length + 1;
  const header = Buffer.from([0x82, remaining]);
  socket.write(Buffer.concat([header, packetId, t, qos]));
}

function decodeIncoming(buf, onPublish) {
  let offset = 0;
  while (offset < buf.length) {
    const type = buf[offset] >> 4;
    let multiplier = 1;
    let value = 0;
    let digit;
    let lenBytes = 0;
    do {
      lenBytes++;
      digit = buf[offset + lenBytes];
      value += (digit & 127) * multiplier;
      multiplier *= 128;
    } while ((digit & 128) !== 0);
    const start = offset + 1 + lenBytes;
    const end = start + value;
    const body = buf.subarray(start, end);
    if (type === 3) {
      const tlen = body.readUInt16BE(0);
      const topic = body.subarray(2, 2 + tlen).toString("utf8");
      const payload = body.subarray(2 + tlen).toString("utf8");
      onPublish(topic, payload);
    }
    offset = end;
  }
}

const { host, port } = parseUrl(MQTT_URL);
const devices = JSON.parse(fs.readFileSync(DEVICES_FILE, "utf8"));
const inventory = Array.isArray(devices) ? devices : devices.devices || [];

console.log(`[z2m-sim] connecting ${host}:${port}, ${inventory.length} devices`);
const socket = await mqttConnect({ host, port });
console.log("[z2m-sim] connected");

mqttSubscribe(socket, "zigbee2mqtt/#");
socket.on("data", (buf) => {
  try {
    decodeIncoming(buf, (topic, payload) => {
      if (topic.includes("/set") || topic.includes("permit_join")) {
        console.error("FORBIDDEN_SET", topic, payload.slice(0, 200));
      }
    });
  } catch {
    /* ignore partial frames */
  }
});

mqttPublish(socket, "zigbee2mqtt/bridge/devices", JSON.stringify(inventory), true);
console.log("[z2m-sim] published bridge/devices (retain)");

// Republier périodiquement (au cas où le serveur démarre après)
setInterval(() => {
  mqttPublish(socket, "zigbee2mqtt/bridge/devices", JSON.stringify(inventory), true);
}, 15000);

process.on("SIGTERM", () => process.exit(0));
