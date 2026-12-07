#!/usr/bin/env python3
"""Lift 4en1 climate exclusion from now (keep since→until window) + set T offset -0.4 °C.
Does NOT touch TH Mobile. Does NOT change gradient. Does NOT rewrite metric data.
"""
from __future__ import annotations

import json
import subprocess
import uuid
from datetime import datetime, timezone

FOUR = "0xb0c7defffe53f51e"
MOBILE = "0xf044d3fffe082194"
OFFSET_T = -0.4


def psql(sql: str) -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-db-1",
         "psql", "-U", "homedomotic", "-d", "homedomotic", "-At", "-c", sql],
        text=True,
    ).strip()


def main() -> None:
    until = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")
    print("until", until)

    # 1) climate_policy: set until on 4en1, keep Mobile untouched
    crow = psql(
        "SELECT id::text || '|||' || data::text FROM config_items "
        "WHERE kind='climate_policy' AND NOT deleted LIMIT 1;"
    )
    if not crow:
        raise SystemExit("climate_policy missing")
    cid, craw = crow.split("|||", 1)
    cdoc = json.loads(craw)
    ignore = cdoc.setdefault("ignoreTemperatureHumidity", {})
    if FOUR not in ignore:
        raise SystemExit("4en1 exclusion missing")
    four = dict(ignore[FOUR])
    four["until"] = until
    four["note"] = (
        "Capteur Salon 4en1 — T/HR exclus "
        f"{four.get('since','?')} → {until} ; réintégré ensuite avec offset T"
    )
    ignore[FOUR] = four
    # ensure Mobile still present
    if MOBILE not in ignore:
        print("WARN: TH Mobile missing from climate_policy")
    else:
        print("TH Mobile exclusion preserved", ignore[MOBILE].get("hideFromHealth"))
    payload = json.dumps(cdoc).replace("'", "''")
    psql(f"UPDATE config_items SET data='{payload}'::jsonb, edited_at=now() WHERE id='{cid}';")
    print("climate_policy updated", cid)

    # 2) sensor_offsets
    existing = psql(
        "SELECT id::text || '|||' || data::text FROM config_items "
        "WHERE kind='sensor_offsets' AND NOT deleted LIMIT 1;"
    )
    if existing:
        oid, oraw = existing.split("|||", 1)
        odoc = json.loads(oraw)
    else:
        oid = None
        odoc = {"offsets": {}}
    offsets = odoc.setdefault("offsets", {})
    offsets[FOUR] = {
        "temperatureC": OFFSET_T,
        "note": "provisoire vs SNZB-02P TH Mobile (2026-12-07) — à affiner après nuit calme",
    }
    # do not add humidity yet
    opayload = json.dumps(odoc).replace("'", "''")
    if oid:
        psql(f"UPDATE config_items SET data='{opayload}'::jsonb, edited_at=now() WHERE id='{oid}';")
        print("sensor_offsets updated", oid)
    else:
        nid = str(uuid.uuid5(uuid.NAMESPACE_URL, "homedomotic/sensor_offsets"))
        psql(
            f"INSERT INTO config_items(id, kind, data, edited_at, deleted, origin) "
            f"VALUES ('{nid}', 'sensor_offsets', '{opayload}'::jsonb, now(), false, 'local');"
        )
        print("sensor_offsets inserted", nid)

    print("--- verify ---")
    print("4en1 policy:", psql(
        f"SELECT (data->'ignoreTemperatureHumidity'->'{FOUR}')::text "
        f"FROM config_items WHERE id='{cid}';"
    ))
    print("Mobile policy:", psql(
        f"SELECT (data->'ignoreTemperatureHumidity'->'{MOBILE}')::text "
        f"FROM config_items WHERE kind='climate_policy' AND NOT deleted LIMIT 1;"
    ))
    print("offsets:", psql(
        "SELECT data::text FROM config_items WHERE kind='sensor_offsets' AND NOT deleted LIMIT 1;"
    ))
    print("gradient:", psql(
        "SELECT data->>'gradientCPerM' FROM config_items WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
    ))
    live = psql(
        f"SELECT coalesce(custom_name,name)||'|'||(state->>'temperature') "
        f"FROM devices WHERE id='{FOUR}';"
    )
    print("live raw 4en1:", live)
    if "|" in live:
        raw = float(live.split("|", 1)[1])
        print(f"expected display after offset+height: raw={raw:.2f} offset={OFFSET_T} "
              f"=> T_in={raw+OFFSET_T:.2f} ; at h=2.1 G=1 => T_corr={raw+OFFSET_T-1.0:.2f}")
    print("DONE")


if __name__ == "__main__":
    main()
