#!/usr/bin/env bash
# Tests for backup-db.sh (daily pg_dump, weekly copy, rotation, restic, failures).
source "$(dirname "$0")/lib.sh"

backup() { bash "$BACKUP_SCRIPTS/backup-db.sh" > "$SANDBOX/out" 2>&1; echo $? > "$SANDBOX/rc"; }
rc() { cat "$SANDBOX/rc"; }
count() { find "$1" -maxdepth 1 -type f -name 'zagejmi-*.dump' | wc -l; }

test_daily_dump_is_private_and_checked() {
    BACKUP_NOW=2026-12-15 backup
    assert_eq "$(rc)" 0 "exit code"
    local f=$BACKUP_DIR/daily/zagejmi-2026-12-15.dump
    [ -f "$f" ] || fail "no daily dump"
    assert_eq "$(cat "$f")" "PGDMP fake dump" "dump content"
    assert_eq "$(stat -c %a "$f")" 600 "dump mode"
    assert_eq "$(stat -c %a "$BACKUP_DIR")" 700 "backup dir mode"
    assert_eq "$(stat -c %a "$BACKUP_DIR/daily")" 700 "daily dir mode"
    assert_called "exec -T postgres pg_dump -U zagejmi -d zagejmi -Fc"
    assert_called "--project-directory $ZAGEJMI_DIR"
    assert_called "pg_restore --list"
    assert_not_called "logger"
}

test_pg_container_override() {
    PG_CONTAINER=throwaway BACKUP_NOW=2026-12-15 backup
    assert_eq "$(rc)" 0 "exit code"
    assert_called "docker exec -i throwaway pg_dump"
    assert_not_called "docker compose"
}

test_weekly_once_per_iso_week() {
    BACKUP_NOW=2026-12-14 backup   # Monday, week 51
    BACKUP_NOW=2026-12-15 backup
    BACKUP_NOW=2026-12-21 backup   # next Monday, week 52
    assert_eq "$(count "$BACKUP_DIR/weekly")" 2 "weekly dumps"
    [ -f "$BACKUP_DIR/weekly/zagejmi-2026-W51.dump" ] || fail "no W51"
    [ -f "$BACKUP_DIR/weekly/zagejmi-2026-W52.dump" ] || fail "no W52"
    assert_eq "$(stat -c %a "$BACKUP_DIR/weekly/zagejmi-2026-W51.dump")" 600 "weekly mode"
}

test_rotation_keeps_newest() {
    local d
    for d in $(seq 0 29); do BACKUP_NOW="2026-11-01 +$d days" backup; done
    assert_eq "$(rc)" 0 "exit code"
    assert_eq "$(count "$BACKUP_DIR/daily")" 14 "daily dumps kept"
    assert_eq "$(count "$BACKUP_DIR/weekly")" 6 "weekly dumps (6 ISO weeks touched)"
    [ -f "$BACKUP_DIR/daily/zagejmi-2026-11-30.dump" ] || fail "newest daily deleted"
    [ -f "$BACKUP_DIR/daily/zagejmi-2026-11-17.dump" ] || fail "14th newest deleted"
    [ ! -f "$BACKUP_DIR/daily/zagejmi-2026-11-16.dump" ] || fail "15th newest kept"
    for d in $(seq 0 9); do BACKUP_NOW="2026-12-01 +$((d * 7)) days" backup; done
    assert_eq "$(count "$BACKUP_DIR/weekly")" 8 "weekly dumps kept"
    [ -f "$BACKUP_DIR/weekly/zagejmi-2027-W05.dump" ] || fail "newest weekly deleted"
}

test_rotation_settings() {
    local d
    for d in 1 2 3 4 5; do KEEP_DAILY=2 KEEP_WEEKLY=0 BACKUP_NOW="2026-12-0$d" backup; done
    assert_eq "$(count "$BACKUP_DIR/daily")" 2 "daily dumps kept"
    assert_eq "$(count "$BACKUP_DIR/weekly")" 0 "weekly dumps"
}

test_rotation_ignores_other_files() {
    mkdir -p "$BACKUP_DIR/daily"
    touch "$BACKUP_DIR/daily/keep-me.txt" "$BACKUP_DIR/daily/zagejmi-1999-01-01.dump.manual"
    local d
    for d in 1 2 3; do KEEP_DAILY=1 BACKUP_NOW="2026-12-0$d" backup; done
    [ -f "$BACKUP_DIR/daily/keep-me.txt" ] || fail "deleted an unrelated file"
    [ -f "$BACKUP_DIR/daily/zagejmi-1999-01-01.dump.manual" ] || fail "deleted a non-.dump file"
}

test_dump_failure_is_loud_and_keeps_old_backups() {
    BACKUP_NOW=2026-12-14 backup
    : > "$SANDBOX/calls.log"; touch "$SANDBOX/dump_fails"
    BACKUP_NOW=2026-12-15 backup
    [ "$(rc)" != 0 ] || fail "exit code 0 after pg_dump failed"
    assert_called "logger -t zagejmi-backup -p user.warning"
    [ ! -e "$BACKUP_DIR/daily/zagejmi-2026-12-15.dump" ] || fail "kept a broken dump"
    [ -z "$(find "$BACKUP_DIR" -name '*.partial')" ] || fail "left a partial file"
    [ -f "$BACKUP_DIR/daily/zagejmi-2026-12-14.dump" ] || fail "lost yesterday's dump"
    assert_not_called "restic"
}

test_failed_check_does_not_replace_todays_dump() {
    BACKUP_NOW=2026-12-15 backup
    cp "$BACKUP_DIR/daily/zagejmi-2026-12-15.dump" "$SANDBOX/before"
    touch "$SANDBOX/bad_dump"
    BACKUP_NOW=2026-12-15 backup
    [ "$(rc)" != 0 ] || fail "exit code 0 after pg_restore --list failed"
    assert_called "logger -t zagejmi-backup"
    cmp -s "$BACKUP_DIR/daily/zagejmi-2026-12-15.dump" "$SANDBOX/before" || fail "good dump replaced"
}

test_empty_dump_fails() {
    touch "$SANDBOX/dump_empty"
    BACKUP_NOW=2026-12-15 backup
    [ "$(rc)" != 0 ] || fail "exit code 0 for an empty dump"
    assert_called "logger -t zagejmi-backup"
    [ ! -e "$BACKUP_DIR/daily/zagejmi-2026-12-15.dump" ] || fail "kept an empty dump"
}

test_no_restic_without_repository() {
    BACKUP_NOW=2026-12-15 backup
    assert_eq "$(rc)" 0 "exit code"
    assert_not_called "restic"
    grep -q "off-server copy skipped" "$SANDBOX/out" || fail "did not say the off-server copy was skipped"
}

test_restic_backup_and_forget() {
    echo "resticsecret" > "$SANDBOX/pw"
    RESTIC_REPOSITORY=sftp:storagebox:zagejmi-restic RESTIC_PASSWORD_FILE=$SANDBOX/pw BACKUP_NOW=2026-12-15 backup
    assert_eq "$(rc)" 0 "exit code"
    assert_called "restic backup --quiet --host zagejmi --tag zagejmi-db $BACKUP_DIR/daily $BACKUP_DIR/weekly $ZAGEJMI_DIR/.env repo=sftp:storagebox:zagejmi-restic"
    assert_called "restic forget --quiet --host zagejmi --tag zagejmi-db --prune --keep-daily 14 --keep-weekly 8 --keep-monthly 12"
    ! grep -q resticsecret "$SANDBOX/out" "$SANDBOX/calls.log" || fail "printed the restic password"
    ! grep -q pgsecret "$SANDBOX/out" "$SANDBOX/calls.log" || fail "printed the database password"
}

test_restic_failure_is_loud() {
    echo "resticsecret" > "$SANDBOX/pw"; touch "$SANDBOX/restic_fails"
    RESTIC_REPOSITORY=sftp:storagebox:x RESTIC_PASSWORD_FILE=$SANDBOX/pw BACKUP_NOW=2026-12-15 backup
    [ "$(rc)" != 0 ] || fail "exit code 0 after restic failed"
    assert_called "logger -t zagejmi-backup -p user.warning"
    [ -f "$BACKUP_DIR/daily/zagejmi-2026-12-15.dump" ] || fail "local dump missing"
}

test_restic_without_password_file_fails() {
    RESTIC_REPOSITORY=sftp:storagebox:x RESTIC_PASSWORD_FILE=$SANDBOX/missing BACKUP_NOW=2026-12-15 backup
    [ "$(rc)" != 0 ] || fail "exit code 0 without a password file"
    assert_called "logger -t zagejmi-backup"
    assert_not_called "restic backup"
}

test_bad_keep_setting_fails() {
    KEEP_DAILY=abc BACKUP_NOW=2026-12-15 backup
    [ "$(rc)" != 0 ] || fail "exit code 0 for KEEP_DAILY=abc"
    assert_called "logger -t zagejmi-backup"
}

test_concurrent_run_fails() {
    mkdir -p "$BACKUP_DIR"
    exec 8> "$BACKUP_DIR/.lock"; flock 8
    BACKUP_NOW=2026-12-15 backup
    [ "$(rc)" != 0 ] || fail "exit code 0 while another backup holds the lock"
    assert_not_called "pg_dump"
}

run_tests
