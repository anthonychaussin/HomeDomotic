#!/usr/bin/env python3
"""Mark 4en1 T offset as definitive; set TH Mobile height to 0.10 m. No G change yet."""
import json
import subprocess

FOUR = "0xb0c7defffe53f51e"
MOBILE = "0xf044d3fffe082194"
CUIS = "0x8c73dafffeb5c5a5"


def psql(sql: str) -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-db-1",
         "psql", "-U", "homedomotic", "-d", "homedomotic", "-At", "-c", sql],
        text=True,
    ).strip()


# 1) sensor_offsets note definitive
row = psql(
    "SELECT id::text || '|||' || data::text FROM config_items "
    "WHERE kind='sensor_offsets' AND NOT deleted LIMIT 1;"
)
oid, raw = row.split("|||", 1)
odoc = json.loads(raw)
off = odoc.setdefault("offsets", {}).setdefault(FOUR, {})
off["temperatureC"] = -0.4
off["note"] = (
    "Définitif : biais Capteur Salon 4en1 vs SNZB-02P (TH Mobile co-loc 210 cm) = +0,4 °C "
    "→ offset température −0,4 °C (confirmé Anthony 2026-12-07)."
)
payload = json.dumps(odoc).replace("'", "''")
psql(f"UPDATE config_items SET data='{payload}'::jsonb, edited_at=now() WHERE id='{oid}';")
print("offset note updated", oid)

# 2) TH Mobile height 10 cm; keep Cuisine 100 cm; 4en1 210 cm
hrow = psql(
    "SELECT id::text || '|||' || data::text FROM config_items "
    "WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
)
hid, hraw = hrow.split("|||", 1)
hdoc = json.loads(hraw)
heights = hdoc.setdefault("heights", {})
print("before Mobile h=", heights.get(MOBILE), "Cuisine=", heights.get(CUIS), "G=", hdoc.get("gradientCPerM"))
heights[MOBILE] = 0.10
heights[CUIS] = heights.get(CUIS, 1.0)
heights[FOUR] = heights.get(FOUR, 2.1)
# do NOT change gradient yet
hpayload = json.dumps(hdoc).replace("'", "''")
psql(f"UPDATE config_items SET data='{hpayload}'::jsonb, edited_at=now() WHERE id='{hid}';")
print("Mobile height set to 0.10 m; G unchanged =", hdoc.get("gradientCPerM"))

# 3) confirm Mobile still calibration / hideFromHealth
craw = psql(
    "SELECT data::text FROM config_items WHERE kind='climate_policy' AND NOT deleted LIMIT 1;"
)
cdoc = json.loads(craw)
mob = cdoc.get("ignoreTemperatureHumidity", {}).get(MOBILE)
print("Mobile climate:", json.dumps(mob, ensure_ascii=False))
assert mob and mob.get("hideFromHealth") is True
print("assign Mobile count", psql(
    f"SELECT count(*) FROM config_items WHERE kind='assignment' AND NOT deleted "
    f"AND data->>'deviceId'='{MOBILE}';"
))
print("DONE")
