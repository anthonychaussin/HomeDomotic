#!/usr/bin/env python3
"""Importe les transitions contact Z2M (48 h) dans metric_events — one-shot recovery."""
from __future__ import annotations

import glob
import os
import re
import sys
from datetime import datetime, timedelta, timezone
from zoneinfo import ZoneInfo

try:
    import psycopg
except ImportError:
    import subprocess

    subprocess.check_call([sys.executable, "-m", "pip", "install", "--user", "psycopg[binary]"])
    import psycopg

BERLIN = ZoneInfo("Europe/Berlin")
IDS = {
    "0xa4c138277c9effff",
    "0xa4c13826790effff",
    "0xa4c13827dd39ffff",
    "0xa4c13827bcfeffff",
}
PAT = re.compile(
    r"\[([0-9-: ]+)\] info:.*topic 'zigbee2mqtt/(0xa4c138[0-9a-f]+)'.*\"contact\":(true|false)"
)


def parse_transitions(logdir: str, since: datetime):
    last: dict[str, bool] = {}
    out: list[tuple[datetime, str, bool]] = []
    files = sorted(glob.glob(os.path.join(logdir, "log*.log")))
    for path in files:
        with open(path, errors="replace") as f:
            for line in f:
                m = PAT.search(line)
                if not m:
                    continue
                ts_s, ieee, val_s = m.group(1), m.group(2), m.group(3)
                if ieee not in IDS:
                    continue
                local = datetime.strptime(ts_s, "%Y-%m-%d %H:%M:%S").replace(tzinfo=BERLIN)
                if local < since:
                    continue
                val = val_s == "true"
                prev = last.get(ieee)
                if prev is None or prev != val:
                    out.append((local.astimezone(timezone.utc), ieee, val))
                    last[ieee] = val
    return out


def main():
    dsn = os.environ.get("DATABASE_URL")
    if not dsn:
        # Lu depuis le conteneur / compose local
        pw = os.environ["DB_PASSWORD"]
        dsn = f"host=127.0.0.1 dbname=homedomotic user=homedomotic password={pw}"
    logdir = os.path.expanduser(
        os.environ.get("Z2M_LOG", "~/HomeDomotic/zigbee2mqtt/log/2026-11-28.14-55-03")
    )
    since = datetime.now(BERLIN) - timedelta(hours=48)
    rows = parse_transitions(logdir, since)
    print(f"{len(rows)} transitions depuis {since.isoformat()}")
    with psycopg.connect(dsn) as conn:
        with conn.cursor() as cur:
            for at, ieee, closed in rows:
                cur.execute(
                    """
                    insert into metric_events(device_id, property, value, recorded_at)
                    values (%s, 'contact', %s::jsonb, %s)
                    """,
                    (ieee, "true" if closed else "false", at),
                )
        conn.commit()
    print("OK insert")
    for at, ieee, closed in rows:
        if at.astimezone(BERLIN).date().isoformat() == "2026-12-06":
            print(at.astimezone(BERLIN).isoformat(), ieee, "fermée" if closed else "OUVERTE")


if __name__ == "__main__":
    main()
