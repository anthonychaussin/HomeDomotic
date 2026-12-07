#!/usr/bin/env python3
"""Configure TH Mobile as calibration sensor after Zigbee pairing (Pi).

Usage:
  python3 /tmp/_configure-etalonnage.py              # auto-detect newest unpaired T/H
  python3 /tmp/_configure-etalonnage.py 0xDEADBEEF   # explicit ieee/id

Effects:
  - custom_name = "TH Mobile" (keep Anthony's name)
  - sensor_heights = 2.1 m (210 cm, same as Capteur Salon 4en1)
  - climate_policy ignore T/HR + hideFromHealth (no map/Evolution/averages/scenarios/Santé)
  - NO room assignment / plan pin created (metrics still recorded in DB)
Does NOT change gradientCPerM.
"""
from __future__ import annotations

import json
import subprocess
import sys
from datetime import datetime, timezone, timedelta

NAME = "TH Mobile"
HEIGHT_M = 2.1
FOUR = "0xb0c7defffe53f51e"
BERLIN = timezone(timedelta(hours=1))


def psql(sql: str) -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-db-1",
         "psql", "-U", "homedomotic", "-d", "homedomotic", "-At", "-c", sql],
        text=True,
    ).strip()


def api_key() -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-server-1", "printenv", "LOCAL_API_KEY"],
        text=True,
    ).strip()


def known_th_ids() -> set[str]:
    return {
        "0xb0c7defffe53f51e",  # Capteur Salon
        "0x8c73dafffeb5c5a5",  # TH Cuisine
        "0xf044d3fffe5d93e1",  # TH Salon
        "0xf044d3fffe5d5eb6",  # TH SDB
        "0xf044d3fffe5d937a",  # TH Entrée
        "0xf044d3fffe9bb790",  # TH chambre
        "0x8c73dafffe29fad1",  # TH Chambre 2
        "0x8c73dafffe29facf",  # TH Ext
    }


def detect_new_device() -> str | None:
    rows = psql(
        "SELECT id || '|' || coalesce(custom_name,'') || '|' || coalesce(name,'') || '|' || "
        "coalesce(zigbee_model,'') || '|' || to_char(updated_at AT TIME ZONE 'UTC','YYYY-MM-DD\"T\"HH24:MI:SS\"Z\"') "
        "FROM devices WHERE state ? 'temperature' ORDER BY updated_at DESC;"
    )
    known = known_th_ids()
    for line in rows.splitlines():
        if not line.strip():
            continue
        did, custom, name, model, _upd = line.split("|", 4)
        if did in known:
            continue
        if custom == NAME or "mobile" in custom.lower():
            return did
        # Prefer Sonoff TH-like newly appeared
        if "SNZB-02" in (model or "") or "temperature" in (name or "").lower() or not custom:
            # skip outdoor/named TH* (keep TH Mobile)
            if custom.startswith("TH ") and custom != NAME and "mobile" not in custom.lower():
                continue
            return did
    return None


def main() -> None:
    device_id = (sys.argv[1] if len(sys.argv) > 1 else "").strip() or detect_new_device()
    if not device_id:
        print("ERROR: aucun nouveau capteur T/H détecté. Passe l'id en argument.")
        sys.exit(2)
    print("device_id", device_id)

    # Rename
    psql(
        f"UPDATE devices SET custom_name='{NAME}' "
        f"WHERE id='{device_id}';"
    )
    print("renamed", NAME)

    # Heights
    raw = psql(
        "SELECT id::text || '|||' || data::text FROM config_items "
        "WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
    )
    hid, data_s = raw.split("|||", 1)
    hdoc = json.loads(data_s)
    hdoc.setdefault("heights", {})[device_id] = HEIGHT_M
    hdoc["heights"][FOUR] = hdoc["heights"].get(FOUR, 2.1)
    # do NOT change gradient
    payload = json.dumps(hdoc).replace("'", "''")
    psql(f"UPDATE config_items SET data='{payload}'::jsonb, edited_at=now() WHERE id='{hid}';")
    print("height_m", HEIGHT_M)

    # climate_policy: keep existing 4en1 exclusion, add etalon
    crow = psql(
        "SELECT id::text || '|||' || data::text FROM config_items "
        "WHERE kind='climate_policy' AND NOT deleted LIMIT 1;"
    )
    since = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    if crow:
        cid, craw = crow.split("|||", 1)
        cdoc = json.loads(craw)
    else:
        cid = None
        cdoc = {"ignoreTemperatureHumidity": {}}
    ignore = cdoc.setdefault("ignoreTemperatureHumidity", {})
    ignore[device_id] = {
        "since": since,
        "properties": ["temperature", "humidity"],
        "note": "TH Mobile — étalonnage hors carte/Évolution/moyennes/scénarios/Santé ; données DB OK",
        "hideFromHealth": True,
    }
    cpayload = json.dumps(cdoc).replace("'", "''")
    if cid:
        psql(f"UPDATE config_items SET data='{cpayload}'::jsonb, edited_at=now() WHERE id='{cid}';")
        print("climate_policy updated", cid)
    else:
        import uuid
        nid = str(uuid.uuid5(uuid.NAMESPACE_URL, "homedomotic/climate_policy"))
        psql(
            f"INSERT INTO config_items(id, kind, data, edited_at, deleted, origin) "
            f"VALUES ('{nid}', 'climate_policy', '{cpayload}'::jsonb, now(), false, 'local');"
        )
        print("climate_policy inserted", nid)

    # Ensure NO assignment
    assigns = psql(
        f"SELECT id::text FROM config_items WHERE kind='assignment' AND NOT deleted "
        f"AND data->>'deviceId'='{device_id}';"
    )
    if assigns:
        print("WARN: assignment(s) exist — soft-delete to keep off the plan")
        for aid in assigns.splitlines():
            if aid.strip():
                psql(f"UPDATE config_items SET deleted=true, edited_at=now() WHERE id='{aid.strip()}';")
                print("  deleted assignment", aid.strip())
    else:
        print("no assignment (good — hors carte)")

    # Verify
    print("--- verify ---")
    print("name:", psql(f"SELECT coalesce(custom_name,name) FROM devices WHERE id='{device_id}';"))
    print(
        "height:",
        psql(
            f"SELECT data->'heights'->>'{device_id}' FROM config_items "
            f"WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
        ),
    )
    print(
        "policy:",
        psql(
            f"SELECT (data->'ignoreTemperatureHumidity'->'{device_id}')::text "
            f"FROM config_items WHERE kind='climate_policy' AND NOT deleted LIMIT 1;"
        ),
    )
    print(
        "gradient unchanged:",
        psql(
            "SELECT data->>'gradientCPerM' FROM config_items "
            "WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
        ),
    )
    print("DONE", device_id, NAME, f"{int(HEIGHT_M*100)} cm", "hideFromHealth=true")
    print(
        f"Place-le toute la nuit à côté du Capteur Salon (4en1), même hauteur ~210 cm, "
        f"pas contre un mur chaud ni sous une lumière. since={since}"
    )


if __name__ == "__main__":
    main()
