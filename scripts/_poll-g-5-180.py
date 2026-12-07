#!/usr/bin/env python3
"""Poll until Mobile and Cuisine each have 2 identical consecutive T events after 22:50 Berlin,
then compute/apply G=(T180-T5)/1.75 if coherent with 4en1 corrected.
"""
from __future__ import annotations

import json
import math
import subprocess
import time
from datetime import datetime, timezone, timedelta

FOUR = "0xb0c7defffe53f51e"
MOBILE = "0xf044d3fffe082194"
CUIS = "0x8c73dafffeb5c5a5"
DH = 1.75
DH_4M = 2.05  # 2.1 - 0.05
CUTOFF = datetime(2026, 12, 7, 21, 50, tzinfo=timezone.utc)
SIGMA = 0.2
BERLIN = timezone(timedelta(hours=1))
POLL_S = 20
MAX_WAIT_S = 90 * 60


def psql(sql: str) -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-db-1",
         "psql", "-U", "homedomotic", "-d", "homedomotic", "-At", "-F", "|", "-c", sql],
        text=True,
    )


def offset_t() -> float:
    raw = psql("SELECT data::text FROM config_items WHERE kind='sensor_offsets' AND NOT deleted LIMIT 1;").strip()
    return float(json.loads(raw)["offsets"][FOUR]["temperatureC"])


def events_after(did: str):
    out = []
    for line in psql(f"""
    SELECT recorded_at, value::float8
    FROM metric_events
    WHERE device_id='{did}' AND property='temperature'
      AND recorded_at >= '{CUTOFF.isoformat()}'
    ORDER BY recorded_at;
    """).splitlines():
        if not line.strip():
            continue
        ts, val = line.split("|")
        t = datetime.fromisoformat(ts.replace(" ", "T"))
        if t.tzinfo is None:
            t = t.replace(tzinfo=timezone.utc)
        out.append((t, float(val)))
    return out


def stable_pair(evs):
    """Two consecutive identical values (within 0.05 °C) after cutoff."""
    if len(evs) < 2:
        return None
    for i in range(1, len(evs)):
        t0, v0 = evs[i - 1]
        t1, v1 = evs[i]
        if abs(v0 - v1) < 0.05:
            return (t0, t1, v1)
    # also accept last two if equal
    t0, v0 = evs[-2]
    t1, v1 = evs[-1]
    if abs(v0 - v1) < 0.05:
        return (t0, t1, v1)
    return None


def live():
    d = {}
    for line in psql(f"""
    SELECT id, state->>'temperature',
           to_char(updated_at AT TIME ZONE 'Europe/Berlin','HH24:MI:SS')
    FROM devices WHERE id IN ('{FOUR}','{MOBILE}','{CUIS}');
    """).splitlines():
        if not line.strip():
            continue
        i, t, u = line.split("|")
        d[i] = (float(t) if t else None, u)
    return d


def ug(n, dh):
    return (math.sqrt(2) * SIGMA / math.sqrt(max(n, 1))) / dh


def apply_g(g: float):
    row = psql(
        "SELECT id::text || '|||' || data::text FROM config_items "
        "WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
    )
    hid, raw = row.split("|||", 1)
    doc = json.loads(raw)
    doc["gradientCPerM"] = float(g)
    payload = json.dumps(doc).replace("'", "''")
    psql(f"UPDATE config_items SET data='{payload}'::jsonb, edited_at=now() WHERE id='{hid}';")
    return float(psql(
        "SELECT data->>'gradientCPerM' FROM config_items WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
    ))


def map_preview(g: float, ot: float):
    hdoc = json.loads(psql(
        "SELECT data::text FROM config_items WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
    ).strip())
    href = float(hdoc["referenceHeightM"])
    names = [
        (FOUR, "Capteur Salon", 2.1),
        ("0xf044d3fffe5d937a", "TH Entrée", 1.8),
        ("0xf044d3fffe5d5eb6", "TH SDB", 1.6),
        ("0xf044d3fffe5d93e1", "TH Salon", 0.4),
        ("0xf044d3fffe9bb790", "TH chambre", 0.2),
        ("0x8c73dafffe29fad1", "TH Chambre 2", 0.3),
    ]
    live_t = {}
    for line in psql("SELECT id, state->>'temperature' FROM devices WHERE state ? 'temperature';").splitlines():
        if line.strip():
            i, t = line.split("|")
            if t:
                live_t[i] = float(t)
    print("=== CARTES T_corr (G=%.2f) ===" % g)
    for did, name, h in names:
        if did not in live_t:
            continue
        raw = live_t[did]
        tin = raw + (ot if did == FOUR else 0.0)
        print(f"  {name}: raw={raw:.2f} → {tin + g*(href-h):.2f} °C")


def main():
    ot = offset_t()
    print(f"poll start cutoff={CUTOFF.astimezone(BERLIN)} offset4en1={ot} poll={POLL_S}s")
    t0 = time.time()
    last_status = ""
    while time.time() - t0 < MAX_WAIT_S:
        em = events_after(MOBILE)
        ec = events_after(CUIS)
        e4 = events_after(FOUR)
        sm = stable_pair(em)
        sc = stable_pair(ec)
        lv = live()
        status = (
            f"M_events={len(em)} C_events={len(ec)} "
            f"M_stable={sm[2] if sm else None} C_stable={sc[2] if sc else None} "
            f"live M={lv.get(MOBILE)} C={lv.get(CUIS)} 4={lv.get(FOUR)}"
        )
        if status != last_status:
            print(datetime.now(BERLIN).strftime("%H:%M:%S"), status)
            if em:
                print("  Mobile last:", [(t.astimezone(BERLIN).strftime("%H:%M:%S"), v) for t, v in em[-4:]])
            if ec:
                print("  Cuisine last:", [(t.astimezone(BERLIN).strftime("%H:%M:%S"), v) for t, v in ec[-4:]])
            last_status = status

        if sm and sc:
            t_m, t_c = sm[2], sc[2]
            dt = t_c - t_m
            g = dt / DH
            # 4en1: use last live or last event after cutoff, else live state
            if e4:
                t4_raw = e4[-1][1]
            else:
                t4_raw = lv[FOUR][0]
            t4 = t4_raw + ot
            g_check = (t4 - t_m) / DH_4M
            u = ug(2, DH)
            print(f"\nSTABLE BOTH: Cuisine={t_c:.2f} Mobile={t_m:.2f} Δ={dt:+.2f}")
            print(f"G_primary={g:.3f} ±{u:.3f} °C/m")
            print(f"G_check (4en1{ot:+.1f}−Mobile)/2.05 = {g_check:.3f}")
            in_band = 0.8 <= g <= 1.8
            close = abs(g - g_check) <= max(0.5, u + ug(2, DH_4M))
            coherent = in_band and close and g > 0
            print(f"in_band={in_band} close={close} coherent={coherent}")
            if not coherent:
                print("RESULT:INCOHERENT")
                print(json.dumps({"g": g, "g_check": g_check, "t_m": t_m, "t_c": t_c, "coherent": False}))
                raise SystemExit(3)
            g_prop = round((g + g_check) / 2, 2)
            # Prefer primary if check Δh large uncertainty — actually average is fine
            # Anthony asked G from 180-5; use primary rounded, optionally blend
            g_apply = round(g, 2)
            # if check close, slight blend
            if abs(g - g_check) < 0.35:
                g_apply = round((g + g_check) / 2, 2)
            print(f"APPLY G={g_apply}")
            got = apply_g(g_apply)
            print(f"WRITTEN gradientCPerM={got}")
            map_preview(g_apply, ot)
            print("RESULT:OK", g_apply)
            print(json.dumps({"g": g_apply, "g_primary": g, "g_check": g_check, "t_m": t_m, "t_c": t_c, "coherent": True}))
            return

        time.sleep(POLL_S)

    print("RESULT:TIMEOUT")
    raise SystemExit(4)


if __name__ == "__main__":
    main()
