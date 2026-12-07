#!/usr/bin/env python3
"""Read-only: humidity gap Capteur Salon 4en1 vs TH Mobile (same place)."""
import math
import subprocess
from datetime import datetime, timezone, timedelta

FOUR = "0xb0c7defffe53f51e"
MOBILE = "0xf044d3fffe082194"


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


print("=== live HR ===")
print(psql(f"""
SELECT coalesce(custom_name,name), state->>'humidity', state->>'temperature',
       to_char(updated_at AT TIME ZONE 'Europe/Berlin','HH24:MI:SS')
FROM devices WHERE id IN ('{FOUR}','{MOBILE}');
"""))

# events since mobile
ev = {FOUR: [], MOBILE: []}
for line in psql(f"""
SELECT device_id, recorded_at, value::float8
FROM metric_events
WHERE property='humidity' AND device_id IN ('{FOUR}','{MOBILE}')
  AND recorded_at >= (
    SELECT min(recorded_at) FROM metric_events
    WHERE device_id='{MOBILE}' AND property='humidity'
  )
ORDER BY recorded_at;
""").splitlines():
    if not line.strip():
        continue
    did, ts, val = line.split("|")
    t = datetime.fromisoformat(ts.replace(" ", "T"))
    if t.tzinfo is None:
        t = t.replace(tzinfo=timezone.utc)
    ev[did].append((t, float(val)))

print(f"events Mobile={len(ev[MOBILE])} 4en1={len(ev[FOUR])}")

# forward-fill series
last_f = last_m = None
series = []
merged = sorted([(t, FOUR, v) for t, v in ev[FOUR]] + [(t, MOBILE, v) for t, v in ev[MOBILE]])
for t, did, v in merged:
    if did == FOUR:
        last_f = v
    else:
        last_m = v
    if last_f is not None and last_m is not None:
        series.append(last_f - last_m)  # 4en1 - Mobile

if series:
    # after Mobile humidity settled (skip first 2 min of chaos)
    settled = series[max(0, len(series) // 4) :]
    m, med = mean(settled), median(settled)
    print(f"ΔHR (4en1−Mobile) n={len(settled)} mean={m:+.2f} med={med:+.2f} range=[{min(settled):+.1f},{max(settled):+.1f}]")
    print(f"Proposed humidity offset for 4en1 (to align with Mobile): {(-m):+.1f} %  (NOT applied)")
    if abs(m) < 2:
        print("Verdict: écart HR faible (<2 pts) — pas d'offset HR recommandé pour l'instant.")
    else:
        print(f"Verdict: écart HR net (~{m:+.1f} pts) — offset HR proposé {(-m):+.1f} à valider.")
else:
    # live only
    live = {}
    for line in psql(f"SELECT id, state->>'humidity' FROM devices WHERE id IN ('{FOUR}','{MOBILE}');").splitlines():
        if line.strip():
            i, h = line.split("|")
            live[i] = float(h)
    if FOUR in live and MOBILE in live:
        d = live[FOUR] - live[MOBILE]
        print(f"LIVE only ΔHR={d:+.2f} → offset proposé {(-d):+.1f} % (NOT applied)")
