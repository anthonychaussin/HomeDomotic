#!/usr/bin/env python3
"""Analyse nuit d'étalonnage (lecture seule) — à lancer demain matin.

Plan Anthony:
  1) TH Étalonnage toute la nuit à côté du 4en1 @ 210 cm → biais(4en1 − étalon)
  2) Gradient vertical = (T_étalon − biais_ajusté?  vs Cuisine @ 100 cm) / 1.1 m
     Plus précisément:
       biais_4en1 = mean(T_4en1 − T_étalon) sur nuit calme (même h=2.1 m)
       T_haut_ref = T_étalon   (référence SNZB à 2.1 m)  — ou T_4en1 − biais_4en1
       G = (T_haut_ref − T_Cuisine) / 1.1 m
  3) Si possible, biais Cuisine (nécessite co-loc Cuisine↔étalon — sinon N/A)

Contexte volume ouvert: séjour/cuisine + entrée ouverte + SDB porte ouverte/VMC.
G global et offsets Entrée/SDB restent propositionnels — NE CHANGE PAS la config.

Usage:
  python3 /tmp/_analyze-etalonnage-nuit.py
  python3 /tmp/_analyze-etalonnage-nuit.py --quiet-hours 0-5
"""
from __future__ import annotations

import argparse
import json
import math
import subprocess
from collections import defaultdict
from datetime import datetime, timezone, timedelta

BERLIN = timezone(timedelta(hours=1))
FOUR = "0xb0c7defffe53f51e"
CUIS = "0x8c73dafffeb5c5a5"
SALON = "0xf044d3fffe5d93e1"
SDB = "0xf044d3fffe5d5eb6"
ENT = "0xf044d3fffe5d937a"
DH_HAUT_CUISINE = 1.1  # 2.1 − 1.0


def psql(sql: str) -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-db-1",
         "psql", "-U", "homedomotic", "-d", "homedomotic", "-At", "-F", "|", "-c", sql],
        text=True,
    )


def mean(xs):
    xs = [x for x in xs if x is not None]
    return sum(xs) / len(xs) if xs else None


def stdev(xs):
    xs = [x for x in xs if x is not None]
    if len(xs) < 2:
        return None
    m = mean(xs)
    return math.sqrt(sum((x - m) ** 2 for x in xs) / (len(xs) - 1))


def find_etalon_id(heights: dict) -> str | None:
    # By custom name
    for line in psql(
        "SELECT id, coalesce(custom_name,name) FROM devices WHERE state ? 'temperature';"
    ).splitlines():
        if not line.strip():
            continue
        did, name = line.split("|", 1)
        low = name.lower()
        if "mobile" in low or "étalonnage" in low or "etalonnage" in low:
            return did
    # climate_policy hideFromHealth
    raw = psql(
        "SELECT data::text FROM config_items WHERE kind='climate_policy' AND NOT deleted LIMIT 1;"
    ).strip()
    if raw:
        doc = json.loads(raw)
        for did, row in (doc.get("ignoreTemperatureHumidity") or {}).items():
            if isinstance(row, dict) and row.get("hideFromHealth") is True:
                return did
    # height 2.1 and not FOUR
    for did, h in heights.items():
        if abs(h - 2.1) < 1e-6 and did != FOUR:
            return did
    return None


def parse_heights():
    raw = psql(
        "SELECT data::text FROM config_items WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
    ).strip()
    doc = json.loads(raw)
    return (
        float(doc["referenceHeightM"]),
        float(doc["gradientCPerM"]),
        {k: float(v) for k, v in doc["heights"].items()},
    )


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("--quiet-hours", default="0-5", help="Berlin hours inclusive, e.g. 0-5")
    ap.add_argument("--since-hours", type=int, default=18, help="lookback window")
    args = ap.parse_args()
    h0, h1 = [int(x) for x in args.quiet_hours.split("-", 1)]

    href, g_cur, heights = parse_heights()
    etalon = find_etalon_id(heights)
    print("=== ÉTALONNAGE NUIT (lecture seule) ===")
    print(f"Europe/Berlin quiet hours {h0:02d}-{h1:02d}  lookback={args.since_hours}h")
    print(f"h_ref={href} m  G_code={g_cur} °C/m (NON modifié)")
    print(f"4en1={FOUR}  Cuisine={CUIS}  étalon={etalon}")
    if not etalon:
        print("ERROR: TH Mobile introuvable (nom / hideFromHealth / h=2.1).")
        raise SystemExit(2)

    ids = [FOUR, CUIS, etalon, SALON, SDB, ENT]
    id_sql = ",".join("'" + i + "'" for i in ids)
    names = {
        FOUR: "Capteur Salon 4en1",
        CUIS: "TH Cuisine",
        etalon: "TH Mobile",
        SALON: "TH Salon",
        SDB: "TH SDB",
        ENT: "TH Entrée",
    }

    by = defaultdict(dict)  # berlin bucket -> did -> T
    quiet = set()
    q = (
        "SELECT device_id, "
        "to_char(bucket_start AT TIME ZONE 'Europe/Berlin', 'YYYY-MM-DD HH24:MI'), "
        "EXTRACT(HOUR FROM bucket_start AT TIME ZONE 'Europe/Berlin')::int, "
        "last_value FROM metric_hourly "
        f"WHERE property='temperature' AND device_id IN ({id_sql}) "
        f"AND bucket_start >= now() - interval '{args.since_hours} hours' "
        "ORDER BY bucket_start;"
    )
    for line in psql(q).splitlines():
        if not line.strip():
            continue
        did, b, hr, val = line.split("|")
        by[b][did] = float(val)
        if h0 <= int(float(hr)) <= h1:
            quiet.add(b)

    print(f"\nQuiet buckets: {len(quiet)}")

    # 1) Bias 4en1 vs étalon (same height)
    bias_samples = []
    for b in sorted(quiet):
        if FOUR in by[b] and etalon in by[b]:
            bias_samples.append(by[b][FOUR] - by[b][etalon])
    print("\n=== 1) Biais 4en1 vs TH Mobile (même h ≈ 2.1 m) ===")
    if bias_samples:
        print(
            f"  mean(T_4en1 − T_étalon) = {mean(bias_samples):+.3f} °C  "
            f"σ={stdev(bias_samples):.3f}  n={len(bias_samples)}"
        )
        print("  → T_4en1_corrigé_biais = T_4en1 − ce biais  (ou utiliser T_étalon comme référence haute)")
    else:
        print("  PAS ASSEZ de paires nuit calme 4en1↔étalon")

    bias_4 = mean(bias_samples) if bias_samples else None

    # 2) Gradient étalon @2.1 vs Cuisine @1.0
    g_samples = []
    g_samples_debias4 = []
    for b in sorted(quiet):
        if etalon in by[b] and CUIS in by[b]:
            g_samples.append((by[b][etalon] - by[b][CUIS]) / DH_HAUT_CUISINE)
        if FOUR in by[b] and CUIS in by[b] and bias_4 is not None:
            t_haut = by[b][FOUR] - bias_4
            g_samples_debias4.append((t_haut - by[b][CUIS]) / DH_HAUT_CUISINE)

    print("\n=== 2) Gradient vertical (Δh = 1.1 m) ===")
    if g_samples:
        print(
            f"  G = (T_étalon − T_Cuisine)/1.1  mean={mean(g_samples):+.3f} °C/m  "
            f"σ={stdev(g_samples):.3f}  n={len(g_samples)}"
        )
    else:
        print("  PAS ASSEZ de paires étalon↔Cuisine (Cuisine doit rester à 100 cm)")
    if g_samples_debias4:
        print(
            f"  G via 4en1−biais = mean={mean(g_samples_debias4):+.3f} °C/m  "
            f"σ={stdev(g_samples_debias4):.3f}  n={len(g_samples_debias4)}"
        )
    print(f"  G_code actuel = {g_cur} °C/m — ne pas appliquer sans validation Anthony")

    # 3) Cuisine bias — only if we ever had co-loc (same hour near-equal heights) — usually N/A
    print("\n=== 3) Biais TH Cuisine ===")
    print("  Requiert co-localisation Cuisine↔étalon à même hauteur (pas fait cette nuit).")
    print("  N/A tant que Cuisine reste à 100 cm et étalon à 210 cm.")

    # Context open volume
    print("\n=== Contexte volume ouvert (Entrée / SDB+VMC) — nuit ===")
    for did in (ENT, SDB, SALON, CUIS, etalon, FOUR):
        ts = [by[b][did] for b in quiet if did in by[b]]
        h = heights.get(did)
        print(f"  {names.get(did, did)} h={h}m mean_raw={mean(ts)} n={len(ts)}")

    if ENT in heights and SDB in heights:
        diffs = [by[b][SDB] - by[b][ENT] for b in quiet if SDB in by[b] and ENT in by[b]]
        if diffs:
            print(f"  mean(T_SDB − T_Entrée)={mean(diffs):+.3f} °C (VMC/biais Entrée — voir analyse v2)")

    # Proposition (no apply)
    print("\n=== Proposition (CHIFFRES SEULEMENT — ne rien écrire en config) ===")
    if g_samples:
        g_prop = mean(g_samples)
        print(f"  G proposé ≈ {g_prop:.2f} °C/m  (réf. étalon↔Cuisine)")
    if bias_4 is not None:
        print(f"  Offset 4en1 ≈ {(-bias_4):+.2f} °C  si on garde le 4en1 comme source (T + offset)")
        print(f"  (biais mesuré 4en1−étalon = {bias_4:+.2f} °C)")
    print("  Offset Entrée : toujours estimé ~−0.8…−1.0 °C (analyse v2), à confirmer par co-loc.")
    print("\nDONE — aucune modification appliquée.")


if __name__ == "__main__":
    main()
