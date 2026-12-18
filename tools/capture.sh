#!/usr/bin/env bash
# Screenshots of the local preview (default http://127.0.0.1:8081) via Playwright in Docker.
# Needs DebugUser__Password in ~/.config/saksapp/local/secret.env. Output defaults to
# ~/saksapp-data/captures, outside the repository, because the pages show local preview data.
set -euo pipefail
OUT="${OUT:-$HOME/saksapp-data/captures}"
SECRETS="${SAKSAPP_AUTH_DIR:-$HOME/.config/saksapp/local}/secret.env"
mkdir -p "$OUT"
DEBUG_PW="$(grep '^DebugUser__Password=' "$SECRETS" | cut -d= -f2-)"
export DEBUG_PW
exec docker run --rm --network host --user "$(id -u):$(id -g)" \
  -e DEBUG_PW -e BASE_URL -e WIDTH -e HOME=/tmp \
  -v "$OUT":/out -v "$(cd "$(dirname "$0")" && pwd)/capture.py":/capture.py:ro \
  mcr.microsoft.com/playwright/python:v1.52.0-noble \
  sh -c 'pip install -q --target /tmp/pk playwright==1.52.0 && PYTHONPATH=/tmp/pk python /capture.py'
