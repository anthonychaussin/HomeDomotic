#!/bin/bash
set -euo pipefail
DIR=/home/loky/homedomotic-align
cd "$DIR"
python3 -m venv "$DIR/venv"
"$DIR/venv/bin/pip" install -q paho-mqtt
chmod +x "$DIR/th-calib-wake.py"
sudo cp "$DIR/th-calib-wake.service" /etc/systemd/system/th-calib-wake.service
sudo systemctl daemon-reload
sudo systemctl enable th-calib-wake.service
sudo systemctl restart th-calib-wake.service
sleep 2
systemctl is-active th-calib-wake.service
curl -sS http://127.0.0.1:8095/api/statut | head -c 400
echo
echo "OK page http://192.168.1.110:8095/"
