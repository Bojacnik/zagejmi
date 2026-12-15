#!/usr/bin/env bash
# Tests for restore-db.sh (check, restore into a side database, switch, failures).
source "$(dirname "$0")/lib.sh"

restore() { bash "$BACKUP_SCRIPTS/restore-db.sh" "$@" > "$SANDBOX/out" 2>&1; echo $? > "$SANDBOX/rc"; }
rc() { cat "$SANDBOX/rc"; }
dump() { printf 'PGDMP fake dump\n' > "$SANDBOX/x.dump"; echo "$SANDBOX/x.dump"; }

test_without_yes_only_checks() {
    restore "$(dump)"
    assert_eq "$(rc)" 0 "exit code"
    assert_called "pg_restore --list"
    assert_not_called "CREATE DATABASE"
    assert_not_called "RENAME"
    assert_not_called "stop api"
}

test_usage_errors() {
    restore
    assert_eq "$(rc)" 2 "no arguments"
    restore "$(dump)" --force
    assert_eq "$(rc)" 2 "unknown option"
    restore "$SANDBOX/nope.dump" --yes
    assert_eq "$(rc)" 1 "missing file"
    assert_not_called "docker"
}

test_restore_switches_and_restarts_app() {
    echo abc123 > "$ZAGEJMI_DIR/.deployed-tag"
    restore "$(dump)" --yes
    assert_eq "$(rc)" 0 "exit code"
    assert_called 'CREATE DATABASE "zagejmi_restore" OWNER "zagejmi"'
    assert_called "pg_restore -U zagejmi -d zagejmi_restore --exit-on-error"
    assert_called "compose --project-directory $ZAGEJMI_DIR stop api"
    assert_called 'ALTER DATABASE "zagejmi" RENAME TO "zagejmi_pre_restore_'
    assert_called 'ALTER DATABASE "zagejmi_restore" RENAME TO "zagejmi"'
    assert_called "compose --project-directory $ZAGEJMI_DIR start api"
    # The app is stopped only after the restore into the side database succeeded.
    local restored stopped
    restored=$(grep -n "d zagejmi_restore" "$SANDBOX/calls.log" | head -n 1 | cut -d: -f1)
    stopped=$(grep -n "stop api" "$SANDBOX/calls.log" | cut -d: -f1)
    [ "$restored" -lt "$stopped" ] || fail "app stopped before the restore"
    assert_not_called "logger"
}

test_bad_dump_changes_nothing() {
    touch "$SANDBOX/bad_dump"
    restore "$(dump)" --yes
    [ "$(rc)" != 0 ] || fail "exit code 0 for a bad dump"
    assert_called "logger -t zagejmi-backup -p user.warning"
    assert_not_called "CREATE DATABASE"
    assert_not_called "RENAME"
    assert_not_called "stop api"
}

test_failed_restore_drops_side_db_and_keeps_app() {
    touch "$SANDBOX/restore_fails"
    restore "$(dump)" --yes
    [ "$(rc)" != 0 ] || fail "exit code 0 after pg_restore failed"
    assert_called "logger -t zagejmi-backup -p user.warning"
    assert_not_called "RENAME"
    assert_not_called "stop api"
    [ "$(grep -c 'DROP DATABASE IF EXISTS "zagejmi_restore"' "$SANDBOX/calls.log")" = 2 ] || fail "side database not dropped"
    grep -q 'was not changed' "$SANDBOX/out" || fail "did not say the database is unchanged"
}

test_app_not_starting_after_switch_fails() {
    touch "$SANDBOX/start_fails"
    restore "$(dump)" --yes
    [ "$(rc)" != 0 ] || fail "exit code 0 although the app did not start"
    assert_called "logger -t zagejmi-backup -p user.warning"
    assert_called 'ALTER DATABASE "zagejmi_restore" RENAME TO "zagejmi"'
    # Only the DROP before CREATE; the restored database must not be dropped after the switch.
    assert_eq "$(grep -c 'DROP DATABASE IF EXISTS "zagejmi_restore"' "$SANDBOX/calls.log")" 1 "drops of zagejmi_restore"
    grep -q "app did not start" "$SANDBOX/out" || fail "did not say the app is down"
    ! grep -q "was not changed" "$SANDBOX/out" || fail "claimed the database was not changed"
}

test_pg_container_mode_leaves_compose_alone() {
    PG_CONTAINER=throwaway restore "$(dump)" --yes
    assert_eq "$(rc)" 0 "exit code"
    assert_called "docker exec -i throwaway pg_restore"
    assert_not_called "compose"
}

run_tests
