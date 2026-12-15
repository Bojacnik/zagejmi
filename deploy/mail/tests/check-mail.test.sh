#!/usr/bin/env bash
# Tests for check-mail.sh (failover of zagejmi and vutregbot to the backup relay).
source "$(dirname "$0")/lib.sh"

check() { bash "$MAIL_DIR/check-mail.sh" > "$SANDBOX/out" 2>&1; echo $? > "$SANDBOX/rc"; }
rc() { cat "$SANDBOX/rc"; }

test_unhealthy_counts_as_down() {
    app_env_own; stub_vutregbot_switch; echo SMTP_HOST=smtp-relay.brevo.com > "$ZAGEJMI_DIR/.env.smtp-relay"
    echo unhealthy > "$SANDBOX/health"; echo 2 > "$STATE_FILE"
    check
    assert_called "runuser -u deploy -- bash -c cd $ZAGEJMI_DIR && bash mail/switch-smtp.sh relay"
    assert_eq "$(rc)" 1 "exit code"
}

test_mail_profile_disabled_is_silent() {
    printf '%s\n' DOMAIN=zagejmi.cz SMTP_HOST=smtp-relay.brevo.com > "$ZAGEJMI_DIR/.env"
    : > "$SANDBOX/health"; touch "$SANDBOX/ports_down"; echo 5 > "$STATE_FILE"
    check
    assert_eq "$(rc)" 0 "exit code"
    assert_not_called logger
    assert_not_called runuser
    [ ! -e "$STATE_FILE" ] || fail "fail counter not cleared"
}

test_failover_needs_relay_file() {
    app_env_own; stub_vutregbot_switch
    touch "$SANDBOX/ports_down"; echo 2 > "$STATE_FILE"
    cp "$ZAGEJMI_DIR/.env" "$SANDBOX/env.before"
    check
    assert_not_called runuser
    cmp -s "$ZAGEJMI_DIR/.env" "$SANDBOX/env.before" || fail ".env changed"
    assert_called "cannot switch the zagejmi app to the backup relay"
}

test_no_second_switch_when_already_on_relay() {
    app_env_own; stub_vutregbot_switch
    sed -i 's/^SMTP_HOST=.*/SMTP_HOST=smtp-relay.brevo.com/' "$ZAGEJMI_DIR/.env"
    echo SMTP_HOST=smtp-relay.brevo.com > "$ZAGEJMI_DIR/.env.smtp-relay"
    touch "$SANDBOX/ports_down"; echo 5 > "$STATE_FILE"
    check
    assert_not_called runuser
    assert_not_called "cannot switch"
}

test_recovery_clears_counter() {
    app_env_own; stub_vutregbot_switch; echo 2 > "$STATE_FILE"
    check
    assert_eq "$(rc)" 0 "exit code"
    [ ! -e "$STATE_FILE" ] || fail "fail counter not cleared"
}

test_failover_switches_vutregbot_too() {
    app_env_own; stub_vutregbot_switch; echo SMTP_HOST=smtp-relay.brevo.com > "$ZAGEJMI_DIR/.env.smtp-relay"
    echo Accounts__Smtp__Host=mx.zagejmi.cz > "$VUTREGBOT_ENV"
    echo Accounts__Smtp__Host=smtp-relay.brevo.com > "$VUTREGBOT_RELAY_FILE"
    touch "$SANDBOX/ports_down"; echo 2 > "$STATE_FILE"
    check
    assert_called "switch-vutregbot-smtp.sh relay"
}

test_below_limit_does_not_switch() {
    app_env_own; stub_vutregbot_switch; echo SMTP_HOST=smtp-relay.brevo.com > "$ZAGEJMI_DIR/.env.smtp-relay"
    touch "$SANDBOX/ports_down"; echo 1 > "$STATE_FILE"
    check
    assert_not_called runuser
    assert_eq "$(cat "$STATE_FILE")" 2 "fail counter"
}

test_vutregbot_failover_needs_relay_file() {
    app_env_own; stub_vutregbot_switch; echo SMTP_HOST=smtp-relay.brevo.com > "$ZAGEJMI_DIR/.env.smtp-relay"
    echo Accounts__Smtp__Host=mx.zagejmi.cz > "$VUTREGBOT_ENV"
    touch "$SANDBOX/ports_down"; echo 2 > "$STATE_FILE"
    check
    assert_not_called "switch-vutregbot-smtp.sh relay"
    assert_called "cannot switch vutregbot to the backup relay"
}

run_tests
