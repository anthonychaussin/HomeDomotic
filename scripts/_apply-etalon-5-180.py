#!/usr/bin/env python3
"""Temp calibration geometry: TH Mobile 5 cm, TH Cuisine 180 cm; exclude Cuisine from maps."""
import json
import subprocess
from datetime import datetime, timezone

MOBILE = "0xf044d3fffe082194"
CUIS = "0x8c73dafffeb5c5a5"
FOUR = "0xb0c7defffe53f51e"
CUIS_NORMAL_H = 1.0  # restore when Anthony signals
SINCE = datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ")


def psql(sql: str) -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-db-1",
         "psql", "-U", "homedomotic", "-d", "homedomotic", "-At", "-c", sql],
        text=True,
    ).strip()


# 1) heights
hrow = psql(
    "SELECT id::text || '|||' || data::text FROM config_items "
    "WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
)
hid, hraw = hrow.split("|||", 1)
hdoc = json.loads(hraw)
heights = hdoc.setdefault("heights", {})
print("before", {k: heights.get(k) for k in (MOBILE, CUIS, FOUR)}, "G=", hdoc.get("gradientCPerM"))
heights[MOBILE] = 0.05
heights[CUIS] = 1.80
# store restore hint in a sidecar note file via config? use climate note instead
# keep gradient unchanged
payload = json.dumps(hdoc).replace("'", "''")
psql(f"UPDATE config_items SET data='{payload}'::jsonb, edited_at=now() WHERE id='{hid}';")
print("heights Mobile=0.05 Cuisine=1.80 (temp; normal Cuisine=1.0)")

# 2) climate_policy: exclude Cuisine T/HR like Mobile (no hideFromHealth — keep Santé)
crow = psql(
    "SELECT id::text || '|||' || data::text FROM config_items "
    "WHERE kind='climate_policy' AND NOT deleted LIMIT 1;"
)
cid, craw = crow.split("|||", 1)
cdoc = json.loads(craw)
ignore = cdoc.setdefault("ignoreTemperatureHumidity", {})
ignore[CUIS] = {
    "since": SINCE,
    "properties": ["temperature", "humidity"],
    "note": (
        f"TEMP étalonnage vertical 180 cm (depuis {SINCE}) — hors carte/Évolution/moyennes/scénarios. "
        f"Restaurer hauteur 100 cm + lever exclusion quand Anthony remet en cuisine."
    ),
}
# Mobile stays
assert ignore.get(MOBILE, {}).get("hideFromHealth") is True
cpayload = json.dumps(cdoc).replace("'", "''")
psql(f"UPDATE config_items SET data='{cpayload}'::jsonb, edited_at=now() WHERE id='{cid}';")
print("Cuisine excluded from maps since", SINCE)
print("Mobile still hideFromHealth", ignore[MOBILE].get("hideFromHealth"))
print("G unchanged", hdoc.get("gradientCPerM"))
print("RESTORE_CUISINE_HEIGHT_M", CUIS_NORMAL_H)
print("DONE")
