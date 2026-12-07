#!/usr/bin/env python3
"""Set definitive humidity offset +8 on Capteur Salon 4en1 (sensor_offsets)."""
import json
import subprocess

FOUR = "0xb0c7defffe53f51e"


def psql(sql: str) -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-db-1",
         "psql", "-U", "homedomotic", "-d", "homedomotic", "-At", "-c", sql],
        text=True,
    ).strip()


row = psql(
    "SELECT id::text || '|||' || data::text FROM config_items "
    "WHERE kind='sensor_offsets' AND NOT deleted LIMIT 1;"
)
oid, raw = row.split("|||", 1)
doc = json.loads(raw)
off = doc.setdefault("offsets", {}).setdefault(FOUR, {})
raw_h = psql(f"SELECT state->>'humidity' FROM devices WHERE id='{FOUR}';")
raw_t = psql(f"SELECT state->>'temperature' FROM devices WHERE id='{FOUR}';")
print("BEFORE raw HR", raw_h, "raw T", raw_t)

off["temperatureC"] = float(off.get("temperatureC", -0.4))
off["humidityPercent"] = 8.0
off["note"] = (
    "Définitif : biais Capteur Salon 4en1 vs SNZB-02P — "
    "offset T −0,4 °C et offset HR +8 points % (confirmés Anthony 2026-12-07)."
)
payload = json.dumps(doc).replace("'", "''")
psql(f"UPDATE config_items SET data='{payload}'::jsonb, edited_at=now() WHERE id='{oid}';")
print("UPDATED", oid)
print(psql(f"SELECT (data->'offsets'->'{FOUR}')::text FROM config_items WHERE id='{oid}';"))

rh = float(raw_h) if raw_h else None
if rh is not None:
    after = max(0.0, min(100.0, rh + 8.0))
    print(f"DISPLAY HR before={rh:.2f}%  after_offset={after:.2f}%  (clamp 0-100)")
# with height corr: dew-point path — approximate display on map after T offset + height
print("DONE")
