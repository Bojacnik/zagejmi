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

test_failed_switch_is_retried() {
    app_env_own; stub_vutregbot_switch; echo SMTP_HOST=smtp-relay.brevo.com > "$ZAGEJMI_DIR/.env.smtp-relay"
    # switch-smtp.sh relay rewrote .env, then failed to recreate the app container
    printf '#!/usr/bin/env bash\necho "runuser $*" >> "$SANDBOX/calls.log"\nsed -i "s/^SMTP_HOST=.*/SMTP_HOST=smtp-relay.brevo.com/" "$ZAGEJMI_DIR/.env"\n[ ! -e "$SANDBOX/runuser_fail" ]\n' > "$SANDBOX/bin/runuser"
    touch "$SANDBOX/runuser_fail" "$SANDBOX/ports_down"; echo 2 > "$STATE_FILE"
    check
    assert_called "FAILED"
    rm "$SANDBOX/runuser_fail"; : > "$SANDBOX/calls.log"
    check
    assert_called "switch-smtp.sh relay"
    : > "$SANDBOX/calls.log"
    check
    assert_not_called runuser
}

test_docker_check_cannot_hang() {
    app_env_own; stub_vutregbot_switch
    check
    assert_called "timeout 30 docker compose ps"
    grep -q '^TimeoutStartSec=' <(sed -n '/zagejmi-mail-check.service/,/^EOF/p' "$MAIL_DIR/install-host.sh") \
        || fail "zagejmi-mail-check.service has no TimeoutStartSec"
}

test_vutregbot_switch_never_runs_from_deploy_dir() {
    app_env_own; stub_vutregbot_switch; echo SMTP_HOST=smtp-relay.brevo.com > "$ZAGEJMI_DIR/.env.smtp-relay"
    echo Accounts__Smtp__Host=mx.zagejmi.cz > "$VUTREGBOT_ENV"
    echo Accounts__Smtp__Host=smtp-relay.brevo.com > "$VUTREGBOT_RELAY_FILE"
    touch "$SANDBOX/ports_down"; echo 2 > "$STATE_FILE"
    check
    assert_not_called DECOY
    assert_called "switch-vutregbot-smtp.sh relay"
}

test_install_host_puts_vutregbot_switch_in_root_path() {
    grep -q 'install -m 755 mail/switch-vutregbot-smtp.sh /usr/local/sbin/zagejmi-switch-vutregbot-smtp' \
        "$MAIL_DIR/install-host.sh" || fail "install-host.sh does not install the vutregbot switch to /usr/local/sbin"
}

test_port_25_alone_does_not_fail_over() {
    app_env_own; stub_vutregbot_switch; echo SMTP_HOST=smtp-relay.brevo.com > "$ZAGEJMI_DIR/.env.smtp-relay"
    echo 25 > "$SANDBOX/ports_down"; echo 2 > "$STATE_FILE"
    check
    assert_called "port 25"
    assert_not_called runuser
    assert_eq "$(rc)" 1 "exit code"
}

test_garbage_state_file_counts_from_zero() {
    app_env_own; stub_vutregbot_switch; echo SMTP_HOST=smtp-relay.brevo.com > "$ZAGEJMI_DIR/.env.smtp-relay"
    touch "$SANDBOX/ports_down"; echo garbage > "$STATE_FILE"
    check
    assert_eq "$(cat "$STATE_FILE")" 1 "fail counter"
    assert_not_called runuser
}

test_relay_warning_names_no_missing_backup() {
    app_env_own; stub_vutregbot_switch
    echo Accounts__Smtp__Host=smtp-relay.brevo.com > "$VUTREGBOT_ENV"
    check
    assert_called "vutregbot sends through the BACKUP relay"
    assert_not_called ".bak-"
}

run_tests
