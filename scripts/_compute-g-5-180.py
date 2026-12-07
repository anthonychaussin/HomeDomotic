#!/usr/bin/env python3
"""G from TH Cuisine @1.80 m vs TH Mobile @0.05 m after 2026-12-07 21:50 UTC (22:50 Berlin)."""
from __future__ import annotations

import argparse
import json
import math
import subprocess
from datetime import datetime, timezone, timedelta

FOUR = "0xb0c7defffe53f51e"
MOBILE = "0xf044d3fffe082194"
CUIS = "0x8c73dafffeb5c5a5"
DH = 1.75  # 1.80 - 0.05
DH_4C = 0.30  # 2.10 - 1.80 for check 4en1 vs Cuisine at almost same height
# Better check: 4en1@2.1 vs Mobile@0.05 → Δh=2.05; or 4en1 vs Cuisine Δh=0.3
DH_4M = 2.05  # 2.1 - 0.05
CUTOFF = datetime(2026, 12, 7, 21, 50, tzinfo=timezone.utc)  # 22:50 Berlin
SIGMA = 0.2
BERLIN = timezone(timedelta(hours=1))


def psql(sql: str) -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-db-1",
         "psql", "-U", "homedomotic", "-d", "homedomotic", "-At", "-F", "|", "-c", sql],
        text=True,
    )


def mean(xs):
    return sum(xs) / len(xs) if xs else None


def median(xs):
    s = sorted(xs)
    n = len(s)
    if not n:
        return None
    mid = n // 2
    return s[mid] if n % 2 else (s[mid - 1] + s[mid]) / 2


def stdev(xs):
    if len(xs) < 2:
        return None
    m = mean(xs)
    return math.sqrt(sum((x - m) ** 2 for x in xs) / (len(xs) - 1))


def offset_t() -> float:
    raw = psql("SELECT data::text FROM config_items WHERE kind='sensor_offsets' AND NOT deleted LIMIT 1;").strip()
    return float(json.loads(raw)["offsets"][FOUR]["temperatureC"])


def load_ev():
    ev = {FOUR: [], MOBILE: [], CUIS: []}
    for line in psql(f"""
    SELECT device_id, recorded_at, value::float8
    FROM metric_events
    WHERE property='temperature' AND device_id IN ('{FOUR}','{MOBILE}','{CUIS}')
      AND recorded_at >= '{CUTOFF.isoformat()}'
    ORDER BY recorded_at;
    """).splitlines():
        if not line.strip():
            continue
        did, ts, val = line.split("|")
        t = datetime.fromisoformat(ts.replace(" ", "T"))
        if t.tzinfo is None:
            t = t.replace(tzinfo=timezone.utc)
        ev[did].append((t, float(val)))
    return ev


def series(ev):
    last = {FOUR: None, MOBILE: None, CUIS: None}
    out = []
    merged = sorted([(t, d, v) for d in ev for t, v in ev[d]])
    for t, d, v in merged:
        last[d] = v
        if last[MOBILE] is not None and last[CUIS] is not None:
            out.append({"t": t, "m": last[MOBILE], "c": last[CUIS], "f": last[FOUR]})
    return out


def plateau(series, window_min=25, max_range=0.15):
    if not series:
        return []
    now = series[-1]["t"]
    cand = [p for p in series if p["t"] >= now - timedelta(minutes=window_min)]
    if len(cand) < 2:
        return cand
    # require at least 2 distinct Mobile samples in window if possible
    for start in range(len(cand)):
        sub = cand[start:]
        if len(sub) < 2:
            break
        dts = [p["c"] - p["m"] for p in sub]
        if max(dts) - min(dts) <= max_range:
            # also Mobile itself stable
            ms = [p["m"] for p in sub]
            cs = [p["c"] for p in sub]
            if max(ms) - min(ms) <= 0.15 and max(cs) - min(cs) <= 0.15:
                return sub
    return cand[-2:] if len(cand) >= 2 else cand


def ug(n_eff, dh):
    return (math.sqrt(2) * SIGMA / math.sqrt(max(n_eff, 1))) / dh


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--apply", action="store_true")
    ap.add_argument("--window-min", type=int, default=25)
    args = ap.parse_args()

    ot = offset_t()
    print("=== LIVE ===")
    print(psql(f"""
    SELECT coalesce(custom_name,name), state->>'temperature',
           to_char(updated_at AT TIME ZONE 'Europe/Berlin','HH24:MI:SS')
    FROM devices WHERE id IN ('{FOUR}','{MOBILE}','{CUIS}') ORDER BY 1;
    """))
    print("cutoff Berlin", CUTOFF.astimezone(BERLIN), "offset4en1", ot)

    hdoc = json.loads(psql(
        "SELECT data::text FROM config_items WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
    ).strip())
    print("heights M/C/4 G", hdoc["heights"].get(MOBILE), hdoc["heights"].get(CUIS),
          hdoc["heights"].get(FOUR), hdoc.get("gradientCPerM"))

    ev = load_ev()
    print(f"events after cutoff: M={len(ev[MOBILE])} C={len(ev[CUIS])} 4={len(ev[FOUR])}")
    print("=== events ===")
    for did, name in ((MOBILE, "Mobile"), (CUIS, "Cuisine"), (FOUR, "4en1")):
        for t, v in ev[did][-6:]:
            print(f"  {name} {t.astimezone(BERLIN).strftime('%H:%M:%S')} {v:.2f}")

    ser = series(ev)
    plate = plateau(ser, window_min=args.window_min)
    print(f"\naligned={len(ser)} plateau_n={len(plate)}")

    if len(plate) < 2:
        print("PAS DE PLATEAU — attendre events stables post-22:50 (Δ<0.1, 1-2 points)")
        raise SystemExit(2)

    # distinct times for Mobile in plateau
    m_times = sorted({p["t"] for p in plate})
    dts = [p["c"] - p["m"] for p in plate]
    gs = [d / DH for d in dts]
    bins = {int(p["t"].timestamp() // 180): p["c"] - p["m"] for p in plate}
    n_eff = len(bins)
    g_mean = mean(gs)
    g_med = median(gs)
    u = ug(n_eff, DH)
    print(f"ΔT (Cuisine180−Mobile5) mean={mean(dts):+.3f} med={median(dts):+.3f} σ={stdev(dts)}")
    print(f"G_primary=/1.75 mean={g_mean:+.3f} med={g_med:+.3f} u±{u:.3f} n_eff={n_eff}")
    print(f"last M={plate[-1]['m']:.2f} C={plate[-1]['c']:.2f} @ {plate[-1]['t'].astimezone(BERLIN).strftime('%H:%M:%S')}")

    # checks
    g4m = []
    g4c = []
    for p in plate:
        if p["f"] is None:
            continue
        t4 = p["f"] + ot
        g4m.append((t4 - p["m"]) / DH_4M)
        g4c.append((t4 - p["c"]) / max(abs(2.1 - 1.8), 0.01))
    if g4m:
        print(f"G_check 4en1corr−Mobile /2.05 = {mean(g4m):+.3f}")
    if g4c:
        print(f"G_check 4en1corr−Cuisine /0.30 = {mean(g4c):+.3f} (Δh petit, bruité)")

    # Coherence: primary in [0.8, 1.8] and within 0.5 of G_check 4en1-Mobile if available
    check = mean(g4m) if g4m else None
    tol = max(0.5, u + (ug(max(1, n_eff), DH_4M) if g4m else 0))
    in_band = g_mean is not None and 0.8 <= g_mean <= 1.8
    close = check is None or abs(g_mean - check) <= tol
    coherent = bool(in_band and close and g_mean > 0)
    print(f"in_band_1-1.6ish={in_band} |G-Gcheck|={abs(g_mean-check) if check is not None else None} tol={tol:.2f} coherent={coherent}")

    g_prop = round(((g_mean + check) / 2) if (check is not None and coherent) else g_mean, 2) if g_mean else None
    print(f"G proposé={g_prop}")

    # map preview (Cuisine/Mobile excluded from map but show 4en1 etc.)
    live = {}
    for line in psql(f"""
    SELECT id, state->>'temperature' FROM devices
    WHERE state ? 'temperature';
    """).splitlines():
        if line.strip():
            i, t = line.split("|")
            if t:
                live[i] = float(t)
    href = float(hdoc["referenceHeightM"])
    names = {
        FOUR: ("Capteur Salon", 2.1),
        "0xf044d3fffe5d937a": ("TH Entrée", 1.8),
        "0xf044d3fffe5d5eb6": ("TH SDB", 1.6),
        "0xf044d3fffe5d93e1": ("TH Salon", 0.4),
        "0xf044d3fffe9bb790": ("TH chambre", 0.2),
        "0x8c73dafffe29fad1": ("TH Chambre 2", 0.3),
    }
    print("\n=== Preview carte (live, hors Mobile/Cuisine étalonnage) ===")
    for did, (name, h) in names.items():
        if did not in live:
            continue
        raw = live[did]
        tin = raw + (ot if did == FOUR else 0)
        for g in (1.0, g_prop or 1.0):
            pass
        c1 = tin + 1.0 * (href - h)
        cg = tin + (g_prop or 1.0) * (href - h)
        print(f"  {name}: raw={raw:.2f} G1={c1:.2f} G{g_prop}={cg:.2f}")

    if not args.apply:
        if not coherent:
            raise SystemExit(3)
        print("(dry-run) ready to --apply")
        return

    if not coherent:
        print("REFUSE apply")
        raise SystemExit(3)
    hdoc["gradientCPerM"] = float(g_prop)
    hid = psql("SELECT id::text FROM config_items WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;")
    payload = json.dumps(hdoc).replace("'", "''")
    psql(f"UPDATE config_items SET data='{payload}'::jsonb, edited_at=now() WHERE id='{hid}';")
    print("APPLIED gradientCPerM=", g_prop)


if __name__ == "__main__":
    main()
