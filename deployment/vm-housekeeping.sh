#!/bin/bash
# Idempotent housekeeping for the small production VM. Run it on the VM as root:
#   ssh root@$UPCLOUD__HOST 'bash -s' < deployment/vm-housekeeping.sh
# See SPEC.md, "Resource budget".
set -euo pipefail

# Services a headless container host does not need. Each one holds memory and some poll or log.
for unit in ModemManager udisks2 fwupd upower multipathd multipathd.socket acpid acpid.socket acpid.path; do
    if systemctl list-unit-files "$unit*" --no-legend 2>/dev/null | grep -q .; then
        systemctl disable --now "$unit" 2>/dev/null || true
    fi
done

# Cap the systemd journal.
mkdir -p /etc/systemd/journald.conf.d
cat > /etc/systemd/journald.conf.d/size.conf <<'CONF'
[Journal]
SystemMaxUse=50M
RuntimeMaxUse=20M
CONF
systemctl restart systemd-journald

# Rotate syslog/auth.log by size, not only weekly. Ubuntu's own /etc/logrotate.d/rsyslog already
# covers these files, and a second block for the same files makes logrotate reject the config, so
# add `maxsize` to the existing one. When the disk fills, rsyslog loops on write errors and burns
# CPU; keeping the logs small makes that much less likely.
if ! grep -q '^\s*maxsize' /etc/logrotate.d/rsyslog; then
    sed -i '0,/^\s*rotate /s//    maxsize 10M\n    rotate /' /etc/logrotate.d/rsyslog
fi
# Validate with the main config: it carries the `su root syslog` line the drop-in relies on.
logrotate -d /etc/logrotate.conf >/dev/null 2>&1 || { echo 'logrotate config check failed' >&2; exit 1; }
systemctl restart rsyslog

# Package and image leftovers.
apt-get clean
docker image prune -f >/dev/null

echo "Done."
free -m | sed -n 1,2p
df -h / | tail -1
