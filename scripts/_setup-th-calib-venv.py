#!/usr/bin/env python3
import subprocess
from pathlib import Path

root = Path("/home/loky/homedomotic-align")
venv = root / "venv"
if not (venv / "bin" / "python").exists():
    subprocess.check_call(["python3", "-m", "venv", str(venv)])
    print("venv created", flush=True)
else:
    print("venv exists", flush=True)
subprocess.check_call([str(venv / "bin" / "pip"), "install", "-q", "paho-mqtt"])
subprocess.check_call([str(venv / "bin" / "python"), "-c", "import paho.mqtt.client as c; print('paho OK')"])
