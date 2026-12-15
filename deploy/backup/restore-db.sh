#!/usr/bin/env bash
# Restores the Zagejmi database from a pg_dump -Fc file. Installed as /usr/local/sbin/zagejmi-restore-db; run as root:
#
#   sudo zagejmi-restore-db /var/backups/zagejmi/daily/zagejmi-2026-12-15.dump --yes
#
#   1. Checks the dump (pg_restore --list).
#   2. Restores it into a new database "zagejmi_restore"; the running app is not touched yet. If this fails, nothing
#      changes and the half-done zagejmi_restore is dropped.
#   3. Stops the app, renames the current database to zagejmi_pre_restore_<time> (kept, so the restore can be undone)
#      and zagejmi_restore to zagejmi, starts the app again.
#
# Without --yes it only checks the dump and says what it would do. Exits non-zero on any failure.
set -euo pipefail

ZAGEJMI_DIR=${ZAGEJMI_DIR:-/opt/zagejmi}
DB_NAME=${DB_NAME:-zagejmi}
DB_USER=${DB_USER:-zagejmi}

usage() { echo "usage: zagejmi-restore-db <file.dump> [--yes]" >&2; exit 2; }
dump=${1:-}
[ -n "$dump" ] || usage
confirm=${2:-}
[ -z "$confirm" ] || [ "$confirm" = --yes ] || usage
[ -f "$dump" ] && [ -r "$dump" ] || { echo "No such dump: $dump" >&2; exit 1; }

# Same as in backup-db.sh: PG_CONTAINER is a throwaway test container, otherwise the production compose service
# (and then the app is stopped around the switch).
pg_exec() {
    if [ -n "${PG_CONTAINER:-}" ]; then
        docker exec -i "$PG_CONTAINER" "$@"
    else
        docker compose --project-directory "$ZAGEJMI_DIR" exec -T postgres "$@"
    fi
}
psql_admin() { pg_exec psql -X -q -v ON_ERROR_STOP=1 -U "$DB_USER" -d postgres "$@"; }
app() {
    [ -z "${PG_CONTAINER:-}" ] || return 0
    IMAGE_TAG=$(cat "$ZAGEJMI_DIR/.deployed-tag" 2> /dev/null || echo production) \
        docker compose --project-directory "$ZAGEJMI_DIR" "$1" api
}

restore_db=${DB_NAME}_restore
old_db=${DB_NAME}_pre_restore_$(date +%Y%m%d%H%M%S)
app_stopped=
switched=
cleanup() {
    local rc=$?
    if [ "$rc" != 0 ]; then
        logger -t zagejmi-backup -p user.warning "Restore of the Zagejmi database from $dump FAILED (exit $rc)" || true
        [ -n "$switched" ] || psql_admin -c "DROP DATABASE IF EXISTS \"$restore_db\"" > /dev/null 2>&1 || true
        [ -n "$switched" ] || echo "Restore FAILED (exit $rc). The database \"$DB_NAME\" was not changed." >&2
    fi
    if [ -n "$app_stopped" ]; then app start || true; fi
    exit "$rc"
}
trap cleanup EXIT

echo "==> Checking $dump"
pg_exec pg_restore --list < "$dump" > /dev/null
echo "Dump OK ($(du -h "$dump" | cut -f1))."
if [ "$confirm" != --yes ]; then
    echo "Would restore it into \"$DB_NAME\" (the current one kept as \"${DB_NAME}_pre_restore_<time>\"). Add --yes to do it."
    exit 0
fi

echo "==> Restoring into \"$restore_db\""
psql_admin -c "DROP DATABASE IF EXISTS \"$restore_db\"" -c "CREATE DATABASE \"$restore_db\" OWNER \"$DB_USER\""
pg_exec pg_restore -U "$DB_USER" -d "$restore_db" --exit-on-error --no-owner --role="$DB_USER" < "$dump"

echo "==> Switching databases"
if [ -z "${PG_CONTAINER:-}" ]; then app stop; app_stopped=1; fi
psql_admin -c "SELECT pg_terminate_backend(pid) FROM pg_stat_activity WHERE datname = '$DB_NAME'" > /dev/null
sleep 2
# One transaction: either both renames happen or neither.
psql_admin -1 <<SQL
ALTER DATABASE "$DB_NAME" RENAME TO "$old_db";
ALTER DATABASE "$restore_db" RENAME TO "$DB_NAME";
SQL
switched=1
if [ -n "$app_stopped" ]; then
    app start || { echo "The database is restored, but the app did not start: docker compose up -d" >&2; exit 1; }
    app_stopped=
fi

echo "Restored. The previous database is kept as \"$old_db\"; once everything works, drop it:"
echo "  docker compose exec postgres dropdb -U $DB_USER $old_db"
