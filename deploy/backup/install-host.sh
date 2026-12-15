#!/usr/bin/env bash
# Sets up the daily database backup on the server. Run once (and again after changes to backup/) as root, from
# /opt/zagejmi:
#   bash backup/install-host.sh
#
#   1. Installs restic (off-server copy) if missing.
#   2. Copies backup-db.sh and restore-db.sh to /usr/local/sbin (root-owned: the timer never runs files from the
#      deploy-writable /opt/zagejmi) as zagejmi-backup-db and zagejmi-restore-db.
#   3. Creates /etc/zagejmi/backup.env from backup.env.example (if missing) and /var/backups/zagejmi (700 root).
#   4. Installs zagejmi-backup-db.service + .timer (daily around 03:30) and runs the first backup now.
set -euo pipefail

[ "$(id -u)" = 0 ] || { echo "Run as root." >&2; exit 1; }
cd "$(dirname "$0")/.."
[ -f .env ] || { echo "Run from /opt/zagejmi (no .env here)." >&2; exit 1; }

if ! command -v restic > /dev/null; then
    echo "==> Installing restic"
    apt-get update -q > /dev/null
    DEBIAN_FRONTEND=noninteractive apt-get install -yq restic > /dev/null
fi

echo "==> Installing the scripts"
install -m 755 -o root -g root backup/backup-db.sh /usr/local/sbin/zagejmi-backup-db
install -m 755 -o root -g root backup/restore-db.sh /usr/local/sbin/zagejmi-restore-db
install -d -m 700 -o root -g root /etc/zagejmi /var/backups/zagejmi
if [ ! -f /etc/zagejmi/backup.env ]; then
    install -m 600 -o root -g root backup/backup.env.example /etc/zagejmi/backup.env
    echo "Created /etc/zagejmi/backup.env (local backups only; set RESTIC_REPOSITORY for the off-server copy)."
fi

echo "==> Installing the systemd timer"
cat > /etc/systemd/system/zagejmi-backup-db.service <<'UNIT'
[Unit]
Description=Back up the Zagejmi database (pg_dump, rotation, off-server copy)
After=docker.service network-online.target
Wants=network-online.target

[Service]
Type=oneshot
EnvironmentFile=-/etc/zagejmi/backup.env
ExecStart=/usr/local/sbin/zagejmi-backup-db
Nice=10
IOSchedulingClass=idle
UNIT
cat > /etc/systemd/system/zagejmi-backup-db.timer <<'UNIT'
[Unit]
Description=Daily backup of the Zagejmi database

[Timer]
OnCalendar=*-*-* 03:30
RandomizedDelaySec=20min
Persistent=true

[Install]
WantedBy=timers.target
UNIT
systemctl daemon-reload
systemctl enable --now zagejmi-backup-db.timer > /dev/null

echo "==> First backup"
if systemctl start zagejmi-backup-db.service; then
    ls -l /var/backups/zagejmi/daily
    systemctl list-timers zagejmi-backup-db.timer --no-pager
else
    echo "The first backup failed: journalctl -u zagejmi-backup-db -n 50" >&2
    exit 1
fi
