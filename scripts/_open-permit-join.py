#!/usr/bin/env python3
"""Open Zigbee2MQTT permit_join for N seconds via HomeDomotic API. Default 300 (5 min).

ONLY run when Anthony says "go". Does not pair or configure anything.
"""
from __future__ import annotations

import json
import subprocess
import sys
import urllib.request

SECONDS = int(sys.argv[1]) if len(sys.argv) > 1 else 300
if SECONDS < 1 or SECONDS > 254:
    raise SystemExit("seconds must be 1..254")


def api_key() -> str:
    return subprocess.check_output(
        ["sudo", "docker", "exec", "homedomotic-server-1", "printenv", "LOCAL_API_KEY"],
        text=True,
    ).strip()


key = api_key()
req = urllib.request.Request(
    "http://127.0.0.1:8081/api/pair",
    data=json.dumps({"seconds": SECONDS}).encode(),
    headers={"Content-Type": "application/json", "X-Local-Key": key},
    method="POST",
)
with urllib.request.urlopen(req) as resp:
    print(f"permit_join opened for {SECONDS}s  HTTP {resp.status}")
print("Anthony: mets le capteur en mode appairage maintenant.")
