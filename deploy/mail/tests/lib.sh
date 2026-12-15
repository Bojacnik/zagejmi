#!/usr/bin/env bash
# Test helpers for the deploy/mail scripts. A sandbox is a temporary /opt/zagejmi look-alike with stub commands
# (docker, logger, runuser, timeout, systemctl) first on PATH; every stub call is appended to $SANDBOX/calls.log.
MAIL_DIR=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)

# make_sandbox: sets SANDBOX, ZAGEJMI_DIR, VUTREGBOT_ENV, VUTREGBOT_RELAY_FILE, STATE_FILE, FAIL_LIMIT and PATH.
# Knobs: $SANDBOX/health (the mail container health: healthy, unhealthy, or empty = no container),
#        $SANDBOX/ports_down (exists = TCP connections to the mail ports fail).
make_sandbox() {
    SANDBOX=$(mktemp -d)
    export SANDBOX
    export ZAGEJMI_DIR=$SANDBOX/opt
    export VUTREGBOT_ENV=$SANDBOX/etc/production.env
    export VUTREGBOT_RELAY_FILE=$SANDBOX/etc/smtp-relay.env
    export STATE_FILE=$SANDBOX/fails
    export FAIL_LIMIT=3
    mkdir -p "$ZAGEJMI_DIR/mail" "$SANDBOX/bin" "$SANDBOX/etc"
    : > "$SANDBOX/calls.log"
    echo healthy > "$SANDBOX/health"
    cat > "$SANDBOX/bin/docker" <<'STUB'
#!/usr/bin/env bash
echo "docker $*" >> "$SANDBOX/calls.log"
h=$(cat "$SANDBOX/health")
[ -n "$h" ] || exit 0
case " $* " in
    *" --format "*) echo "$h" ;;
    *) echo "zagejmi-mail-1  stalwart  mail  Up 2 minutes ($h)" ;;
esac
STUB
    cat > "$SANDBOX/bin/timeout" <<'STUB'
#!/usr/bin/env bash
echo "timeout $*" >> "$SANDBOX/calls.log"
shift
[ "$1" = docker ] && exec "$@"
[ ! -e "$SANDBOX/ports_down" ]
STUB
    for c in logger runuser systemctl sleep; do
        printf '#!/usr/bin/env bash\necho "%s $*" >> "$SANDBOX/calls.log"\n' "$c" > "$SANDBOX/bin/$c"
    done
    chmod +x "$SANDBOX"/bin/*
    export PATH=$SANDBOX/bin:$PATH
}

# Writes the app .env: our own server enabled and in use.
app_env_own() {
    printf '%s\n' DOMAIN=zagejmi.cz COMPOSE_PROFILES=mail MAIL_HOSTNAME=mx.zagejmi.cz SMTP_HOST=mx.zagejmi.cz \
        SMTP_PORT=465 MAIL_NOREPLY_PASSWORD_VUTREGBOT=vbsecret > "$ZAGEJMI_DIR/.env"
}

# Installs a stub switch-vutregbot-smtp.sh in the sandbox's mail/ (for check-mail.sh tests).
stub_vutregbot_switch() {
    printf '#!/usr/bin/env bash\necho "switch-vutregbot-smtp.sh $*" >> "$SANDBOX/calls.log"\n' \
        > "$ZAGEJMI_DIR/mail/switch-vutregbot-smtp.sh"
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
