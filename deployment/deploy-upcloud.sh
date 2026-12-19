#!/bin/bash
set -eo pipefail

source "$(dirname "$0")/_env.sh"

VM_HOST="root@${UPCLOUD__HOST}"
VM_PATH="/root"

echo "=== Deploying SaksApp ==="
echo "Target: ${VM_HOST}:${VM_PATH}"

# 0. Build first. This script used to ship whatever saksappweb:latest happened to exist locally, which
# deployed an out-of-date image and left the backup retention fixes out of production.
echo "Building image..."
(cd "$(dirname "$0")/.." && docker compose build saksappweb)

# 1. Refuse to start if the VM cannot take the image. A deploy must never fill the disk.
MIN_FREE_MB="${MIN_FREE_MB:-1500}"
FREE_MB="$(ssh ${VM_HOST} "df -Pm ${VM_PATH} | awk 'NR==2 {print \$4}'")"
if [ "${FREE_MB:-0}" -lt "$MIN_FREE_MB" ]; then
    echo "Only ${FREE_MB} MB free on the VM (need ${MIN_FREE_MB}). Free disk space first." >&2
    exit 1
fi

# Stream the image instead of copying a tarball: no 300 MB intermediate file on either side.
echo "Transferring image to VM..."
docker save saksappweb:latest | gzip | ssh ${VM_HOST} "gunzip | docker load"

# 2. docker-compose.yml and Caddyfile are deliberately NOT copied. The working copies carry local-only edits for a
# shared proxy that must not reach this VM, and the committed versions have not changed since the VM's copies were
# installed. Set SYNC_PROXY_CONFIG=1 to ship the files as committed in HEAD (never the working tree).
if [ "${SYNC_PROXY_CONFIG:-0}" = "1" ]; then
    echo "Transferring docker-compose.yml and Caddyfile from HEAD..."
    for f in docker-compose.yml Caddyfile; do
        git -C "$(dirname "$0")/.." show "HEAD:$f" | ssh ${VM_HOST} "cat > ${VM_PATH}/$f"
    done
else
    echo "Leaving docker-compose.yml and Caddyfile on the VM untouched (SYNC_PROXY_CONFIG=1 to ship them from HEAD)."
fi

# 2b. Credentials are NOT synced by default: the VM keeps its own copy, and pushing a local directory over
# it can silently replace working secrets with a stub. Opt in with SYNC_AUTH=1; the prod directory must
# then hold both files the compose env_file entries need.
if [ "${SYNC_AUTH:-0}" = "1" ]; then
    for f in secret.env caddy.env; do
        if [ ! -r "$SAKSAPP_PROD_AUTH_DIR/$f" ]; then
            echo "SYNC_AUTH=1 but $SAKSAPP_PROD_AUTH_DIR/$f is missing; refusing to sync a partial set." >&2
            exit 1
        fi
    done
    echo "Syncing credentials from $SAKSAPP_PROD_AUTH_DIR ..."
    ssh ${VM_HOST} "mkdir -p ${VM_PATH}/auth"
    rsync -av "$SAKSAPP_PROD_AUTH_DIR/secret.env" "$SAKSAPP_PROD_AUTH_DIR/caddy.env" ${VM_HOST}:${VM_PATH}/auth/
else
    echo "Leaving credentials on the VM untouched (SYNC_AUTH=1 to push them)."
fi

# 3. Sync deployment folder (service file, helper scripts)
echo "Syncing deployment folder..."
rsync -av "$(dirname "$0")/" ${VM_HOST}:${VM_PATH}/deployment/

# 4. Install/update systemd service
echo "Installing systemd service..."
ssh ${VM_HOST} "cp ${VM_PATH}/deployment/saksapp.service /etc/systemd/system/ && systemctl daemon-reload && systemctl enable saksapp"

# 5. Stop service, load image, start service
echo "Restarting service..."
ssh ${VM_HOST} "systemctl stop saksapp || true"
ssh ${VM_HOST} "systemctl start saksapp"

# 6. Clean up. Every deploy used to leave the tarball behind AND turn the previous image into a
# dangling one — roughly 1 GB per deploy. That accumulation, not the backups, filled the 9.8 GB
# disk on 2026-09-08 and took the app down with SQLITE_READONLY on every write.
echo "Cleaning up deploy artefacts..."
ssh ${VM_HOST} "docker image prune -f"

echo "=== Deployment complete ==="
ssh ${VM_HOST} "systemctl status saksapp --no-pager"
echo ""
echo "Disk headroom on the VM:"
ssh ${VM_HOST} "df -h / | tail -1"
