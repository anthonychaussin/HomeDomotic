#!/usr/bin/env python3
"""Apply G from current live Mobile@5cm / Cuisine@180cm values (Anthony go)."""
import json
import subprocess

FOUR = "0xb0c7defffe53f51e"
MOBILE = "0xf044d3fffe082194"
CUIS = "0x8c73dafffeb5c5a5"
DH = 1.75
DH_4M = 2.05


def psql(sql: str) -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-db-1",
         "psql", "-U", "homedomotic", "-d", "homedomotic", "-At", "-F", "|", "-c", sql],
        text=True,
    ).strip()


def main():
    live = {}
    for line in psql(f"""
    SELECT id, coalesce(custom_name,name), state->>'temperature',
           to_char(updated_at AT TIME ZONE 'Europe/Berlin','HH24:MI:SS')
    FROM devices WHERE id IN ('{FOUR}','{MOBILE}','{CUIS}');
    """).splitlines():
        i, n, t, u = line.split("|")
        live[i] = (n, float(t), u)
        print(f"live {n}: {t} °C @ {u}")

    ot = float(json.loads(psql(
        "SELECT data::text FROM config_items WHERE kind='sensor_offsets' AND NOT deleted LIMIT 1;"
    ))["offsets"][FOUR]["temperatureC"])

    t_m = live[MOBILE][1]
    t_c = live[CUIS][1]
    t4 = live[FOUR][1] + ot
    g = (t_c - t_m) / DH
    g_check = (t4 - t_m) / DH_4M
    print(f"offset4en1={ot}")
    print(f"G_primary=(Cuisine-Mobile)/1.75=({t_c}-{t_m})/1.75={g:.4f}")
    print(f"G_check=(4en1corr-Mobile)/2.05=({t4:.2f}-{t_m})/2.05={g_check:.4f}")
    print(f"|G-Gcheck|={abs(g-g_check):.3f}")

    g_apply = round(g, 2)
    # Anthony authorized these values; primary is the calibration pair
    print(f"APPLY G={g_apply} (primary; check={g_check:.2f})")

    row = psql(
        "SELECT id::text || '|||' || data::text FROM config_items "
        "WHERE kind='sensor_heights' AND NOT deleted LIMIT 1;"
    )
    hid, raw = row.split("|||", 1)
    doc = json.loads(raw)
    old = doc.get("gradientCPerM")
    doc["gradientCPerM"] = g_apply
    # keep heights as calibration geometry until restore
    payload = json.dumps(doc).replace("'", "''")
    psql(f"UPDATE config_items SET data='{payload}'::jsonb, edited_at=now() WHERE id='{hid}';")
    print(f"gradientCPerM {old} → {g_apply}")

    href = float(doc["referenceHeightM"])
    print("\n=== CARTES (live, G nouveau ; Mobile/Cuisine exclus) ===")
    pins = [
        (FOUR, "Capteur Salon", 2.1, ot),
        ("0xf044d3fffe5d937a", "TH Entrée", 1.8, 0),
        ("0xf044d3fffe5d5eb6", "TH SDB", 1.6, 0),
        ("0xf044d3fffe5d93e1", "TH Salon", 0.4, 0),
        ("0xf044d3fffe9bb790", "TH chambre", 0.2, 0),
        ("0x8c73dafffe29fad1", "TH Chambre 2", 0.3, 0),
    ]
    for did, name, h, o in pins:
        line = psql(f"SELECT state->>'temperature' FROM devices WHERE id='{did}';")
        if not line:
            continue
        raw_t = float(line)
        tin = raw_t + o
        corr = tin + g_apply * (href - h)
        print(f"  {name}: raw={raw_t:.2f} → corr={corr:.2f} °C  (h={h}m)")

    print("\nREMINDER: remettre TH Cuisine à 100 cm en cuisine puis signaler pour restaurer hauteur + lever exclusion.")
    print("DONE", g_apply)


if __name__ == "__main__":
    main()
