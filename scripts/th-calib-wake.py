#!/usr/bin/env python3
"""Calibration TH au réveil — écoute MQTT, un capteur à la fois.

- Référence : TH Mobile (jamais écrit, jamais réveillé artificiellement)
- Écrit temperature_calibration Z2M pendant la fenêtre d'éveil
- Si confirmé : retire l'offset serveur T du même capteur (anti double correction)
- Ignore TH Ext et toute humidité
- Mobile stable = deux lectures identiques consécutives
- État persistant consultable en français sur http://127.0.0.1:8095/
"""
from __future__ import annotations

import json
import os
import subprocess
import threading
import time
import urllib.request
from datetime import datetime
from http.server import BaseHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
from typing import Any
from zoneinfo import ZoneInfo

try:
    import paho.mqtt.client as mqtt
except ImportError as e:  # pragma: no cover
    raise SystemExit("paho-mqtt manquant — utiliser le venv") from e

TZ = ZoneInfo("Europe/Berlin")
BASE = "http://127.0.0.1:8081"
MQTT_HOST = os.environ.get("TH_CALIB_MQTT_HOST", "127.0.0.1")
MQTT_PORT = int(os.environ.get("TH_CALIB_MQTT_PORT", "1883"))
STATUS_PORT = int(os.environ.get("TH_CALIB_STATUS_PORT", "8095"))
DIR = Path(os.environ.get("TH_CALIB_DIR", "/home/loky/homedomotic-align"))
STATE_PATH = DIR / "th-calib-status.json"
LOG_PATH = DIR / "th-calib-wake.log"

REF = "0xf044d3fffe082194"
EXT = "0x8c73dafffe29facf"
FOUR = "0xb0c7defffe53f51e"
EPS_DONE = 0.1  # °C — écart sous lequel on considère corrigé
ROUND_TC = 1  # précision Z2M temperature_calibration

# Un seul travail à la fois ; les autres réveils sont reportés au prochain
busy_lock = threading.Lock()
busy_id: str | None = None
mobile_hist: list[float] = []  # dernières lectures Mobile (max 2)
names: dict[str, str] = {}
state: dict[str, Any] = {}
state_lock = threading.Lock()
api_key_cache = {"v": "", "ts": 0.0}


def now_iso() -> str:
    return datetime.now(TZ).strftime("%Y-%m-%d %H:%M:%S")


def log(msg: str) -> None:
    line = f"{now_iso()} {msg}"
    print(line, flush=True)
    try:
        with LOG_PATH.open("a", encoding="utf-8") as f:
            f.write(line + "\n")
    except OSError:
        pass


def psql(sql: str) -> str:
    return subprocess.check_output(
        [
            "sudo",
            "docker",
            "exec",
            "homedomotic-db-1",
            "psql",
            "-U",
            "homedomotic",
            "-d",
            "homedomotic",
            "-At",
            "-F",
            "|",
            "-c",
            sql,
        ],
        text=True,
    ).strip()


def api_key() -> str:
    if time.time() - api_key_cache["ts"] < 300 and api_key_cache["v"]:
        return api_key_cache["v"]
    v = subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-server-1", "printenv", "LOCAL_API_KEY"],
        text=True,
    ).strip()
    api_key_cache["v"] = v
    api_key_cache["ts"] = time.time()
    return v


def action(device_id: str, prop: str, value) -> None:
    req = urllib.request.Request(
        BASE + "/api/actions",
        data=json.dumps({"deviceId": device_id, "property": prop, "value": value}).encode(),
        method="POST",
        headers={"X-Local-Key": api_key(), "Content-Type": "application/json"},
    )
    with urllib.request.urlopen(req, timeout=20) as resp:
        resp.read()


def load_names() -> None:
    global names
    out = {}
    for line in psql(
        "SELECT id, coalesce(custom_name,name) FROM devices "
        "WHERE coalesce(custom_name,name) ILIKE 'TH %';"
    ).splitlines():
        i, n = line.split("|", 1)
        out[i] = n
    names = out


def default_sensor(did: str) -> dict[str, Any]:
    return {
        "id": did,
        "nom": names.get(did, did),
        "corrige": False,
        "en_attente": True,
        "ignore": did in (REF, EXT),
        "calib_temperature": None,
        "ecart_restant_c": None,
        "derniere_correction": None,
        "essais": 0,
        "dernier_essai": None,
        "dernier_resultat": None,
        "message": "En attente du prochain rapport.",
    }


def load_state() -> None:
    global state
    if STATE_PATH.exists():
        try:
            state = json.loads(STATE_PATH.read_text(encoding="utf-8"))
        except Exception:
            state = {}
    if "capteurs" not in state:
        state = {
            "mis_a_jour": now_iso(),
            "reference": "TH Mobile",
            "seuil_c": EPS_DONE,
            "occupe": None,
            "mobile_stable": False,
            "mobile_dernieres": [],
            "capteurs": {},
        }
    # ensure all known indoor TH present
    for did, nom in names.items():
        if did == EXT:
            continue
        cap = state["capteurs"].get(did) or default_sensor(did)
        cap["nom"] = nom
        cap["id"] = did
        if did == REF:
            cap["ignore"] = True
            cap["corrige"] = True
            cap["en_attente"] = False
            cap["message"] = "Référence (pas de calibration écrite)."
        state["capteurs"][did] = cap
    save_state()


def save_state() -> None:
    state["mis_a_jour"] = now_iso()
    state["occupe"] = busy_id
    state["mobile_stable"] = mobile_is_stable()
    state["mobile_dernieres"] = list(mobile_hist)
    tmp = STATE_PATH.with_suffix(".tmp")
    tmp.write_text(json.dumps(state, ensure_ascii=False, indent=2), encoding="utf-8")
    tmp.replace(STATE_PATH)


def mobile_is_stable() -> bool:
    if len(mobile_hist) < 2:
        return False
    return abs(mobile_hist[-1] - mobile_hist[-2]) < 0.05


def ensure_mobile_stable() -> tuple[bool, float | None]:
    """Deux lectures DB identiques de Mobile (sans commande Zigbee)."""
    a = read_device(REF)
    if not a:
        return False, None
    time.sleep(2.0)
    b = read_device(REF)
    if not b:
        return False, None
    ta, tb = float(a["t"]), float(b["t"])
    mobile_hist.clear()
    mobile_hist.extend([ta, tb])
    with state_lock:
        save_state()
    if abs(ta - tb) >= 0.05:
        log(f"Mobile instable {ta}→{tb}")
        return False, None
    return True, tb


def read_device(did: str) -> dict[str, float | str] | None:
    line = psql(
        f"""
SELECT coalesce((state->>'temperature_calibration')::float8,0),
       (state->>'temperature')::float8,
       to_char(updated_at AT TIME ZONE 'Europe/Berlin','HH24:MI:SS')
FROM devices WHERE id='{did}' LIMIT 1;
"""
    )
    if not line:
        return None
    tc, t, ts = line.split("|")
    return {"tc": float(tc), "t": float(t), "ts": ts}


def clear_server_temp_offset(did: str) -> None:
    """Retire uniquement temperatureC du capteur ; conserve 4en1 et les autres."""
    orow = psql(
        "SELECT id::text || '|||' || data::text FROM config_items "
        "WHERE kind='sensor_offsets' AND NOT deleted LIMIT 1;"
    )
    if not orow:
        return
    oid, oraw = orow.split("|||", 1)
    odoc = json.loads(oraw)
    offs = dict(odoc.get("offsets") or {})
    if did not in offs:
        return
    entry = dict(offs[did])
    # Keep humidityPercent if non-zero (shouldn't for TH); zero temperatureC
    entry["temperatureC"] = 0.0
    entry["note"] = (
        f"Offset T retiré après calib Z2M confirmée ({now_iso()}). "
        + str(entry.get("note") or "")
    ).strip()
    # If both T and HR are 0 and not FOUR, drop the entry entirely
    hr = float(entry.get("humidityPercent") or 0)
    if abs(hr) < 1e-9 and did != FOUR:
        offs.pop(did, None)
    else:
        offs[did] = entry
    odoc["offsets"] = offs
    payload = json.dumps(odoc).replace("'", "''")
    psql(
        f"UPDATE config_items SET data='{payload}'::jsonb, edited_at=now() WHERE id='{oid}';"
    )
    log(f"offset serveur T retiré pour {names.get(did, did)}")


def update_cap(did: str, **kwargs) -> None:
    with state_lock:
        cap = state["capteurs"].setdefault(did, default_sensor(did))
        cap.update(kwargs)
        cap["nom"] = names.get(did, cap.get("nom", did))
        save_state()


def try_calibrate(did: str, reported_t: float) -> None:
    global busy_id
    if did in (REF, EXT):
        return
    if not busy_lock.acquire(blocking=False):
        log(f"occupé — {names.get(did, did)} reporté au prochain réveil")
        update_cap(
            did,
            en_attente=True,
            message="Un autre capteur est en cours ; nouvel essai au prochain réveil.",
        )
        return
    busy_id = did
    try:
        with state_lock:
            save_state()
        nom = names.get(did, did)
        ok_m, ref_t = ensure_mobile_stable()
        if not ok_m or ref_t is None:
            log(f"{nom}: Mobile pas stable {mobile_hist}")
            update_cap(
                did,
                en_attente=True,
                message="Référence Mobile pas encore stable (2 lectures identiques requises).",
            )
            return

        cur = read_device(did)
        if not cur:
            update_cap(did, en_attente=True, message="Lecture impossible, nouvel essai au prochain réveil.")
            return

        # Prefer live MQTT reading for the waking sensor
        sens_t = float(reported_t)
        gap = sens_t - ref_t
        update_cap(
            did,
            ecart_restant_c=round(gap, 2),
            calib_temperature=cur["tc"],
        )

        if abs(gap) < EPS_DONE:
            log(f"{nom}: déjà aligné Δ={gap:+.2f} — offset T nettoyé si besoin")
            clear_server_temp_offset(did)
            update_cap(
                did,
                corrige=True,
                en_attente=False,
                ecart_restant_c=round(gap, 2),
                calib_temperature=cur["tc"],
                message=f"Corrigé (écart {gap:+.2f} °C < 0,1).",
                dernier_resultat="ok_deja",
            )
            return

        new_tc = round(float(cur["tc"]) + (ref_t - sens_t), ROUND_TC)
        essais = int((state["capteurs"].get(did) or {}).get("essais") or 0) + 1
        update_cap(
            did,
            essais=essais,
            dernier_essai=now_iso(),
            message=f"Écriture calibration {new_tc} en cours…",
            en_attente=True,
            corrige=False,
        )
        log(f"{nom}: raw={sens_t} ref={ref_t} Δ={gap:+.2f} → Tcal {cur['tc']}→{new_tc} essai#{essais}")

        try:
            action(did, "temperature_calibration", new_tc)
        except Exception as e:
            log(f"{nom}: échec action {e}")
            update_cap(
                did,
                dernier_resultat="echec_ecriture",
                message=f"Écriture échouée ({e}) — nouvel essai au prochain réveil. Offset serveur conservé.",
                en_attente=True,
                corrige=False,
            )
            return

        # Confirmer dans la fenêtre d'éveil (poll court)
        confirmed = False
        got_tc = float(cur["tc"])
        for i in range(12):
            time.sleep(2.5)
            again = read_device(did)
            if not again:
                continue
            got_tc = float(again["tc"])
            if abs(got_tc - new_tc) < 0.05:
                confirmed = True
                # raw may already have moved
                gap2 = float(again["t"]) - ref_t
                update_cap(did, ecart_restant_c=round(gap2, 2), calib_temperature=got_tc)
                break
            log(f"{nom}: attente confirm Tcal={got_tc} (want {new_tc}) try {i+1}/12")

        if not confirmed:
            log(f"{nom}: NON confirmé — offset serveur conservé")
            update_cap(
                did,
                corrige=False,
                en_attente=True,
                dernier_resultat="non_confirme",
                calib_temperature=got_tc,
                message="Calibration non confirmée — nouvel essai au prochain réveil. Offset serveur conservé.",
            )
            return

        # Confirmé → retirer offset serveur dans la même opération
        clear_server_temp_offset(did)
        again = read_device(did) or cur
        gap3 = float(again["t"]) - ref_t
        done = abs(gap3) < EPS_DONE
        update_cap(
            did,
            corrige=done,
            en_attente=not done,
            calib_temperature=float(again["tc"]),
            ecart_restant_c=round(gap3, 2),
            derniere_correction=now_iso(),
            dernier_resultat="ok" if done else "partiel",
            message=(
                f"Calibration {again['tc']} confirmée, offset serveur retiré."
                + ("" if done else f" Écart encore {gap3:+.2f} °C — nouvel essai au prochain réveil.")
            ),
        )
        log(f"{nom}: CONFIRMÉ Tcal={again['tc']} Δraw={gap3:+.2f} done={done}")
    finally:
        busy_id = None
        with state_lock:
            save_state()
        busy_lock.release()


def on_message(_client, _userdata, msg) -> None:
    topic = msg.topic or ""
    if not topic.startswith("zigbee2mqtt/") or topic.startswith("zigbee2mqtt/bridge"):
        return
    if topic.endswith("/availability") or topic.endswith("/set") or "/set" in topic:
        return
    mqtt_id = topic[len("zigbee2mqtt/") :]
    if "/" in mqtt_id:
        return
    try:
        payload = json.loads(msg.payload.decode())
    except Exception:
        return
    if "temperature" not in payload:
        return
    try:
        t = float(payload["temperature"])
    except (TypeError, ValueError):
        return

    # Resolve local id (= ieee / mqtt name for TH)
    did = mqtt_id if mqtt_id in names else None
    if did is None:
        for i, n in names.items():
            if n == mqtt_id or i == mqtt_id:
                did = i
                break
    if did is None:
        return
    if did == EXT:
        return

    retained = bool(getattr(msg, "retain", False))

    if did == REF:
        if retained and mobile_hist:
            return
        mobile_hist.append(t)
        if len(mobile_hist) > 2:
            del mobile_hist[:-2]
        with state_lock:
            save_state()
        log(f"Mobile lecture {t} hist={mobile_hist} stable={mobile_is_stable()} retain={retained}")
        return

    # Ignorer les retained : pas une vraie fenêtre d'éveil
    if retained:
        return

    threading.Thread(target=try_calibrate, args=(did, t), daemon=True).start()


def fr_page() -> str:
    with state_lock:
        snap = json.loads(json.dumps(state))
    rows = []
    corriges = []
    attente = []
    for cap in sorted(snap.get("capteurs", {}).values(), key=lambda c: c.get("nom") or ""):
        if cap.get("ignore") and cap.get("id") == REF:
            statut = "Référence"
        elif cap.get("corrige"):
            statut = "Corrigé"
            corriges.append(cap.get("nom"))
        else:
            statut = "En attente"
            attente.append(cap.get("nom"))
        ecart = cap.get("ecart_restant_c")
        ecart_s = "—" if ecart is None else f"{ecart:+.2f} °C".replace(".", ",")
        calib = cap.get("calib_temperature")
        calib_s = "—" if calib is None else f"{calib}".replace(".", ",")
        btn = ""
        if not cap.get("ignore") and not cap.get("corrige"):
            # URL relative : marche sous /calibration/ via nginx
            btn = (
                f" <form style=\"display:inline\" method=\"post\" "
                f"action=\"api/essayer/{cap.get('id')}\" "
                f"onsubmit=\"fetch(this.action,{{method:'POST'}}).then(()=>setTimeout(()=>location.reload(),2500));return false;\">"
                f"<button type=\"submit\">Essayer maintenant</button></form>"
            )
        rows.append(
            "<tr>"
            f"<td>{cap.get('nom')}</td>"
            f"<td>{statut}</td>"
            f"<td>{calib_s}</td>"
            f"<td>{ecart_s}</td>"
            f"<td>{cap.get('derniere_correction') or '—'}</td>"
            f"<td>{cap.get('essais') or 0}</td>"
            f"<td>{cap.get('message') or ''}{btn}</td>"
            "</tr>"
        )
    occ = snap.get("occupe")
    occ_s = names.get(occ, occ) if occ else "aucun"
    stable = "oui" if snap.get("mobile_stable") else "non"
    return f"""<!DOCTYPE html>
<html lang="fr"><head><meta charset="utf-8"/>
<meta http-equiv="refresh" content="10"/>
<title>Calibration des capteurs</title>
<style>
body{{font-family:system-ui,sans-serif;margin:1.5rem;background:#f7f4ef;color:#1a1a1a}}
h1{{font-size:1.4rem;margin:0 0 .4rem}}
.meta{{color:#555;margin-bottom:1rem}}
table{{border-collapse:collapse;width:100%;background:#fff}}
th,td{{border:1px solid #ddd;padding:.45rem .6rem;text-align:left;font-size:.95rem}}
th{{background:#efe8dc}}
.ok{{color:#0a7a32}} .wait{{color:#8a5a00}}
ul{{margin:.3rem 0 1rem 1.2rem}}
</style></head><body>
<h1>Calibration des thermomètres</h1>
<p class="meta">Mis à jour : {snap.get('mis_a_jour')} · Référence : TH Mobile · Mobile stable : {stable} · En cours : {occ_s}</p>
<p><strong class="ok">Corrigés :</strong> {", ".join(corriges) if corriges else "aucun"}</p>
<p><strong class="wait">En attente :</strong> {", ".join(attente) if attente else "aucun"}</p>
<table>
<thead><tr>
<th>Capteur</th><th>État</th><th>Calibration écrite</th>
<th>Écart restant</th><th>Dernière correction</th><th>Essais</th><th>Détail</th>
</tr></thead>
<tbody>{''.join(rows)}</tbody>
</table>
<p class="meta">Les offsets serveur restent en place tant que la calibration n’est pas confirmée. TH Ext et l’humidité ne sont pas touchés.</p>
</body></html>"""


class Handler(BaseHTTPRequestHandler):
    def log_message(self, fmt, *args):  # quieter
        return

    def _send(self, code: int, body: bytes, ctype: str) -> None:
        self.send_response(code)
        self.send_header("Content-Type", ctype)
        self.send_header("Content-Length", str(len(body)))
        self.end_headers()
        self.wfile.write(body)

    def do_GET(self):
        if self.path in ("/", "/index.html", "/statut"):
            self._send(200, fr_page().encode("utf-8"), "text/html; charset=utf-8")
            return
        if self.path in ("/api", "/api/statut", "/status.json"):
            with state_lock:
                body = json.dumps(state, ensure_ascii=False, indent=2).encode("utf-8")
            self._send(200, body, "application/json; charset=utf-8")
            return
        self.send_error(404)

    def do_POST(self):
        # Déclenchement manuel d'essai (sans falsifier le bus MQTT)
        if self.path.startswith("/api/essayer/"):
            did = self.path[len("/api/essayer/") :].strip("/")
            if did not in names or did in (REF, EXT):
                self._send(
                    400,
                    json.dumps({"ok": False, "erreur": "capteur inconnu"}).encode(),
                    "application/json; charset=utf-8",
                )
                return
            cur = read_device(did)
            if not cur:
                self._send(
                    500,
                    json.dumps({"ok": False, "erreur": "lecture impossible"}).encode(),
                    "application/json; charset=utf-8",
                )
                return
            log(f"essai manuel demandé pour {names.get(did, did)}")
            threading.Thread(
                target=try_calibrate, args=(did, float(cur["t"])), daemon=True
            ).start()
            self._send(
                202,
                json.dumps(
                    {
                        "ok": True,
                        "message": f"Essai lancé pour {names.get(did, did)}. Rafraîchir la page dans 30 s.",
                    },
                    ensure_ascii=False,
                ).encode(),
                "application/json; charset=utf-8",
            )
            return
        self.send_error(404)


def seed_mobile_from_db() -> None:
    """Amorce l'historique Mobile sans le solliciter (lecture seule)."""
    ref = read_device(REF)
    if not ref:
        return
    t = float(ref["t"])
    mobile_hist.clear()
    mobile_hist.append(t)
    log(f"Mobile amorce lecture seule {t}")


def db_poll_loop() -> None:
    """Filet de sécurité : détecte un réveil via updated_at si MQTT a raté le message."""
    last: dict[str, str] = {}
    # snapshot initial sans déclencher
    try:
        for line in psql(
            "SELECT id, to_char(updated_at AT TIME ZONE 'Europe/Berlin','YYYY-MM-DD HH24:MI:SS'), "
            "(state->>'temperature')::float8 "
            "FROM devices WHERE coalesce(custom_name,name) ILIKE 'TH %' "
            f"AND id NOT IN ('{EXT}','{REF}');"
        ).splitlines():
            did, ts, t = line.split("|")
            last[did] = ts
    except Exception as e:
        log(f"db poll init err {e}")
    while True:
        time.sleep(12)
        try:
            for line in psql(
                "SELECT id, to_char(updated_at AT TIME ZONE 'Europe/Berlin','YYYY-MM-DD HH24:MI:SS'), "
                "(state->>'temperature')::float8 "
                "FROM devices WHERE coalesce(custom_name,name) ILIKE 'TH %' "
                f"AND id NOT IN ('{EXT}','{REF}');"
            ).splitlines():
                did, ts, t = line.split("|")
                prev = last.get(did)
                last[did] = ts
                if prev and prev != ts:
                    log(f"db poll réveil {names.get(did, did)} maj={ts}")
                    threading.Thread(
                        target=try_calibrate, args=(did, float(t)), daemon=True
                    ).start()
        except Exception as e:
            log(f"db poll err {e}")


def main() -> None:
    DIR.mkdir(parents=True, exist_ok=True)
    load_names()
    load_state()
    seed_mobile_from_db()
    log(f"démarrage capteurs={list(names.values())}")

    httpd = ThreadingHTTPServer(("0.0.0.0", STATUS_PORT), Handler)
    threading.Thread(target=httpd.serve_forever, daemon=True).start()
    log(f"statut http://0.0.0.0:{STATUS_PORT}/  json /api/statut")

    if hasattr(mqtt, "CallbackAPIVersion"):
        client = mqtt.Client(
            mqtt.CallbackAPIVersion.VERSION2, client_id="th-calib-wake"
        )

        def on_connect(c, _u, _f, reason, _p=None):
            log(f"mqtt connect {reason}")
            c.subscribe("zigbee2mqtt/#")

    else:
        client = mqtt.Client(client_id="th-calib-wake")

        def on_connect(c, _u, _f, rc):  # noqa: ANN001
            log(f"mqtt connect rc={rc}")
            c.subscribe("zigbee2mqtt/#")

    client.on_message = on_message
    client.on_connect = on_connect
    client.connect(MQTT_HOST, MQTT_PORT, 60)

    def refresh():
        while True:
            time.sleep(300)
            try:
                load_names()
            except Exception as e:
                log(f"refresh names err {e}")

    threading.Thread(target=refresh, daemon=True).start()
    threading.Thread(target=db_poll_loop, daemon=True).start()
    client.loop_forever()


if __name__ == "__main__":
    main()
