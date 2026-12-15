#!/usr/bin/env bash
# Daily backup of the Zagejmi PostgreSQL database. Installed by backup/install-host.sh as /usr/local/sbin/zagejmi-backup-db
# and run as root by the zagejmi-backup-db.timer; can also be run by hand: sudo zagejmi-backup-db
#
#   1. pg_dump -Fc from the "postgres" compose service into $BACKUP_DIR/daily/zagejmi-YYYY-MM-DD.dump (mode 600, the
#      directory 700 root), checked with pg_restore --list before it replaces anything.
#   2. The first dump of each ISO week is also kept as weekly/zagejmi-YYYY-Www.dump (hard link, no extra space).
#   3. Rotation: the newest $KEEP_DAILY daily and $KEEP_WEEKLY weekly dumps stay, older ones are deleted.
#   4. Off-server copy with restic (Hetzner Storage Box over SFTP), only when RESTIC_REPOSITORY is set; the repository
#      is encrypted with the key in RESTIC_PASSWORD_FILE. Also takes /opt/zagejmi/.env (PASSWORD_PEPPER!).
#
# Settings come from the environment (systemd: EnvironmentFile=/etc/zagejmi/backup.env, template backup.env.example).
# Any failure exits non-zero (the systemd unit shows as failed) and logs a warning: journalctl -t zagejmi-backup
set -Eeuo pipefail

ZAGEJMI_DIR=${ZAGEJMI_DIR:-/opt/zagejmi}
BACKUP_DIR=${BACKUP_DIR:-/var/backups/zagejmi}
KEEP_DAILY=${KEEP_DAILY:-14}
KEEP_WEEKLY=${KEEP_WEEKLY:-8}
DB_NAME=${DB_NAME:-zagejmi}
DB_USER=${DB_USER:-zagejmi}
RESTIC_REPOSITORY=${RESTIC_REPOSITORY:-}
# Only for tests: a fixed time instead of now (anything `date -d` understands).
BACKUP_NOW=${BACKUP_NOW:-now}

log() { echo "zagejmi-backup: $*"; }
on_error() {
    local rc=$?
    logger -t zagejmi-backup -p user.warning "Backup of the Zagejmi database FAILED (exit $rc, line $1); see journalctl -u zagejmi-backup-db" || true
    echo "zagejmi-backup: FAILED (exit $rc, line $1)" >&2
    exit "$rc"
}
trap 'on_error $LINENO' ERR

# Commands inside the database container. PG_CONTAINER (a plain container name) is for tests against a throwaway
# Postgres; normally it is the compose service of the production stack.
pg_exec() {
    if [ -n "${PG_CONTAINER:-}" ]; then
        docker exec -i "$PG_CONTAINER" "$@"
    else
        docker compose --project-directory "$ZAGEJMI_DIR" exec -T postgres "$@"
    fi
}

# keep_newest DIR N: deletes all but the N newest zagejmi-*.dump in DIR (names sort by date).
keep_newest() {
    local dir=$1 keep=$2
    find "$dir" -maxdepth 1 -type f -name 'zagejmi-*.dump' -printf '%f\n' | sort -r | tail -n +$((keep + 1)) |
        while read -r f; do
            rm -f -- "${dir:?}/$f"
            log "deleted old $dir/$f"
        done
}

[[ $KEEP_DAILY =~ ^[1-9][0-9]*$ && $KEEP_WEEKLY =~ ^[0-9]+$ ]] || { echo "KEEP_DAILY/KEEP_WEEKLY must be numbers." >&2; false; }

umask 077
install -d -m 700 "$BACKUP_DIR" "$BACKUP_DIR/daily" "$BACKUP_DIR/weekly"
exec 9> "$BACKUP_DIR/.lock"
flock -n 9 || { echo "Another backup is running." >&2; false; }

day=$(date -d "$BACKUP_NOW" +%F)
week=$(date -d "$BACKUP_NOW" +%G-W%V)
daily=$BACKUP_DIR/daily/zagejmi-$day.dump
weekly=$BACKUP_DIR/weekly/zagejmi-$week.dump
tmp=$BACKUP_DIR/daily/.zagejmi-$day.dump.partial
trap 'rm -f -- "$tmp"' EXIT

# 1. Dump and check it before it replaces today's file.
pg_exec pg_dump -U "$DB_USER" -d "$DB_NAME" -Fc > "$tmp"
[ -s "$tmp" ] || { echo "pg_dump wrote nothing." >&2; false; }
pg_exec pg_restore --list < "$tmp" > /dev/null
chmod 600 "$tmp"
mv -f -- "$tmp" "$daily"
log "dump OK: $daily ($(du -h "$daily" | cut -f1))"

# 2. Weekly copy.
if [ "$KEEP_WEEKLY" -gt 0 ] && [ ! -e "$weekly" ]; then
    ln -- "$daily" "$weekly" 2> /dev/null || cp -p -- "$daily" "$weekly"
    log "weekly copy: $weekly"
fi

# 3. Rotation.
keep_newest "$BACKUP_DIR/daily" "$KEEP_DAILY"
keep_newest "$BACKUP_DIR/weekly" "$KEEP_WEEKLY"

# 4. Off-server copy.
if [ -n "$RESTIC_REPOSITORY" ]; then
    [ -n "${RESTIC_PASSWORD_FILE:-}" ] && [ -r "$RESTIC_PASSWORD_FILE" ] ||
        { echo "RESTIC_REPOSITORY is set but RESTIC_PASSWORD_FILE is missing or unreadable." >&2; false; }
    export RESTIC_REPOSITORY RESTIC_PASSWORD_FILE
    paths=("$BACKUP_DIR/daily" "$BACKUP_DIR/weekly")
    [ -f "$ZAGEJMI_DIR/.env" ] && paths+=("$ZAGEJMI_DIR/.env")
    restic backup --quiet --host zagejmi --tag zagejmi-db "${paths[@]}"
    restic forget --quiet --host zagejmi --tag zagejmi-db --prune \
        --keep-daily "${RESTIC_KEEP_DAILY:-14}" --keep-weekly "${RESTIC_KEEP_WEEKLY:-8}" --keep-monthly "${RESTIC_KEEP_MONTHLY:-12}"
    log "off-server copy OK (restic)"
else
    log "off-server copy skipped: RESTIC_REPOSITORY is not set"
fi
log "done"
