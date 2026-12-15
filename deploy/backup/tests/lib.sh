#!/usr/bin/env bash
# Test helpers for the deploy/backup scripts (same pattern as deploy/mail/tests). A sandbox has stub commands (docker,
# logger, restic, sleep) first on PATH; every stub call is appended to $SANDBOX/calls.log.
BACKUP_SCRIPTS=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)

# make_sandbox: sets SANDBOX, ZAGEJMI_DIR, BACKUP_DIR and PATH.
# Knobs: $SANDBOX/dump_fails (pg_dump exits 1 after writing half a dump), $SANDBOX/dump_empty (pg_dump writes
#        nothing), $SANDBOX/bad_dump (pg_restore --list fails), $SANDBOX/restore_fails (pg_restore into a db fails),
#        $SANDBOX/restic_fails (restic exits 1), $SANDBOX/start_fails (docker compose start api fails).
make_sandbox() {
    SANDBOX=$(mktemp -d)
    export SANDBOX
    export ZAGEJMI_DIR=$SANDBOX/opt
    export BACKUP_DIR=$SANDBOX/backups
    unset RESTIC_REPOSITORY RESTIC_PASSWORD_FILE PG_CONTAINER KEEP_DAILY KEEP_WEEKLY BACKUP_NOW
    mkdir -p "$ZAGEJMI_DIR" "$SANDBOX/bin"
    echo "POSTGRES_PASSWORD=pgsecret" > "$ZAGEJMI_DIR/.env"
    : > "$SANDBOX/calls.log"
    cat > "$SANDBOX/bin/docker" <<'STUB'
#!/usr/bin/env bash
echo "docker $*" >> "$SANDBOX/calls.log"
case " $* " in
    *" pg_dump "*)
        [ -e "$SANDBOX/dump_empty" ] && exit 0
        printf 'PGDMP fake dump\n'
        [ -e "$SANDBOX/dump_fails" ] && exit 1
        exit 0 ;;
    *" pg_restore --list "*)
        cat > /dev/null
        [ ! -e "$SANDBOX/bad_dump" ] ;;
    *" pg_restore "*)
        cat > /dev/null
        [ ! -e "$SANDBOX/restore_fails" ] ;;
    *" start api "*) [ ! -e "$SANDBOX/start_fails" ] ;;
    *" psql "*" -c "*) ;;
    *" psql "*) cat >> "$SANDBOX/calls.log" ;;
esac
STUB
    cat > "$SANDBOX/bin/restic" <<'STUB'
#!/usr/bin/env bash
echo "restic $* repo=$RESTIC_REPOSITORY" >> "$SANDBOX/calls.log"
[ ! -e "$SANDBOX/restic_fails" ]
STUB
    for c in logger sleep; do
        printf '#!/usr/bin/env bash\necho "%s $*" >> "$SANDBOX/calls.log"\n' "$c" > "$SANDBOX/bin/$c"
    done
    chmod +x "$SANDBOX"/bin/*
    export PATH=$SANDBOX/bin:$PATH
}

fail() { echo "  FAIL: $*"; FAILED=1; }
assert_called() { grep -qF -- "$1" "$SANDBOX/calls.log" || fail "expected call matching '$1'"; }
assert_not_called() { ! grep -qF -- "$1" "$SANDBOX/calls.log" || fail "unexpected call matching '$1'"; }
assert_eq() { [ "$1" = "$2" ] || fail "${3:-value}: expected '$2', got '$1'"; }

# run_tests: runs every function named test_* in the calling file, each in its own sandbox and subshell.
run_tests() {
    local total=0 failed=0 t
    for t in $(declare -F | awk '{print $3}' | grep '^test_'); do
        total=$((total + 1))
        if ( FAILED=0; make_sandbox; "$t"; rc=$FAILED; rm -rf "$SANDBOX"; exit $rc ); then
            echo "PASS $t"
        else
            echo "FAIL $t"
            failed=$((failed + 1))
        fi
    done
    echo "$(basename "$0"): $((total - failed))/$total passed"
    [ "$failed" = 0 ]
}
