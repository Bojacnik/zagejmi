#!/usr/bin/env bash
# Tests for switch-vutregbot-smtp.sh (vutregbot SMTP: our own server or the backup relay).
source "$(dirname "$0")/lib.sh"

vb_env_relay() {
    printf '%s\n' ASPNETCORE_URLS=http://127.0.0.1:5000 Accounts__Smtp__Host=smtp-relay.brevo.com Accounts__Smtp__Port=587 \
        Accounts__Smtp__Username=brevo-user Accounts__Smtp__Password=brevo-pw \
        Accounts__Smtp__FromAddress=noreply@vutregbot.zagejmi.cz Accounts__Smtp__UseSsl=true Other=keep > "$VUTREGBOT_ENV"
    chmod 600 "$VUTREGBOT_ENV"
}
switch() { bash "$MAIL_DIR/switch-vutregbot-smtp.sh" "$@" > "$SANDBOX/out" 2>&1; echo $? > "$SANDBOX/rc"; }
get() { sed -n "s/^$1=//p" "${2:-$VUTREGBOT_ENV}"; }

test_own_saves_relay_then_applies_own() {
    app_env_own; vb_env_relay
    switch own
    assert_eq "$(cat "$SANDBOX/rc")" 0 "exit code"
    assert_eq "$(get Accounts__Smtp__Host "$VUTREGBOT_RELAY_FILE")" smtp-relay.brevo.com "saved relay host"
    assert_eq "$(get Accounts__Smtp__Password "$VUTREGBOT_RELAY_FILE")" brevo-pw "saved relay password"
    assert_eq "$(get Accounts__Smtp__Host)" mx.zagejmi.cz host
    assert_eq "$(get Accounts__Smtp__Port)" 587 port
    assert_eq "$(get Accounts__Smtp__Username)" noreply@vutregbot.zagejmi.cz username
    assert_eq "$(get Accounts__Smtp__Password)" vbsecret password
    assert_eq "$(get Accounts__Smtp__UseSsl)" true UseSsl
    assert_called "systemctl restart vutregbot"
}

test_own_twice_keeps_relay_file() {
    app_env_own; vb_env_relay
    switch own; switch own
    assert_eq "$(get Accounts__Smtp__Host "$VUTREGBOT_RELAY_FILE")" smtp-relay.brevo.com "saved relay host"
}

test_relay_restores_values_and_restarts() {
    app_env_own; vb_env_relay
    switch own; : > "$SANDBOX/calls.log"
    switch relay
    assert_eq "$(cat "$SANDBOX/rc")" 0 "exit code"
    assert_eq "$(get Accounts__Smtp__Host)" smtp-relay.brevo.com host
    assert_eq "$(get Accounts__Smtp__Password)" brevo-pw password
    assert_eq "$(get Other)" keep "unrelated line"
    assert_eq "$(get ASPNETCORE_URLS)" http://127.0.0.1:5000 "unrelated line"
    assert_called "systemctl restart vutregbot"
}

test_relay_without_saved_file_fails_and_changes_nothing() {
    app_env_own; vb_env_relay; cp "$VUTREGBOT_ENV" "$SANDBOX/before"
    switch relay
    assert_eq "$(cat "$SANDBOX/rc")" 1 "exit code"
    cmp -s "$VUTREGBOT_ENV" "$SANDBOX/before" || fail "production.env changed"
    assert_not_called "systemctl restart"
}

test_own_without_password_fails() {
    app_env_own; sed -i '/^MAIL_NOREPLY_PASSWORD_VUTREGBOT=/d' "$ZAGEJMI_DIR/.env"
    vb_env_relay; cp "$VUTREGBOT_ENV" "$SANDBOX/before"
    switch own
    assert_eq "$(cat "$SANDBOX/rc")" 1 "exit code"
    cmp -s "$VUTREGBOT_ENV" "$SANDBOX/before" || fail "production.env changed"
}

test_files_stay_private() {
    app_env_own; vb_env_relay
    switch own
    assert_eq "$(stat -c %a "$VUTREGBOT_RELAY_FILE")" 600 "smtp-relay.env mode"
    assert_eq "$(stat -c %a "$VUTREGBOT_ENV")" 600 "production.env mode"
}

test_status_does_not_print_password() {
    app_env_own; vb_env_relay
    switch own; switch status
    ! grep -q vbsecret "$SANDBOX/out" || fail "status printed the password"
    grep -q "= our own mail server" "$SANDBOX/out" || fail "status did not say own server"
}

test_rewrite_keeps_a_private_backup() {
    app_env_own; vb_env_relay; cp "$VUTREGBOT_ENV" "$SANDBOX/before"
    switch own
    bak=$(ls "$VUTREGBOT_ENV".bak-* 2> /dev/null | head -n 1)
    [ -n "$bak" ] || { fail "no backup of production.env"; return; }
    cmp -s "$bak" "$SANDBOX/before" || fail "backup differs from the original"
    assert_eq "$(stat -c %a "$bak")" 600 "backup mode"
    [ -z "$(ls "$SANDBOX/etc" | grep -v -e '^production.env' -e '^smtp-relay.env$')" ] || fail "temp file left behind"
}

test_relay_does_not_write_empty_keys() {
    app_env_own; vb_env_relay; sed -i '/^Accounts__Smtp__UseSsl=/d' "$VUTREGBOT_ENV"
    switch own; switch relay
    ! grep -qx 'Accounts__Smtp__UseSsl=' "$VUTREGBOT_ENV" || fail "empty UseSsl written back"
    ! grep -qx 'Accounts__Smtp__UseSsl=' "$VUTREGBOT_RELAY_FILE" || fail "empty UseSsl saved"
}

run_tests
