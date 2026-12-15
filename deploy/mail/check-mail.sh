#!/usr/bin/env bash
# Warns when mail goes out through the backup relay (Brevo) or when our own mail server does not answer.
# Installed by install-host.sh as /usr/local/sbin/zagejmi-mail-check with a timer every 5 minutes. Runs as root.
# A warning goes to the journal (journalctl -t zagejmi-mail, priority "warning") and the unit then shows as failed in
# `systemctl --failed`, so monitoring that watches failed units sees it. Exit code 0 = everything on our own server.
# If our server stays down for 3 checks in a row (about 15 minutes), the zagejmi app is switched to the backup relay.
set -uo pipefail

APP_DIR=${ZAGEJMI_DIR:-/opt/zagejmi}
VUTREGBOT_ENV=${VUTREGBOT_ENV:-/etc/vutregbot/production.env}
VUTREGBOT_RELAY_FILE=${VUTREGBOT_RELAY_FILE:-/etc/vutregbot/smtp-relay.env}
# Root-owned copy installed by install-host.sh. Never run the one in $APP_DIR/mail: the deploy user can write there.
VUTREGBOT_SWITCH_BIN=${VUTREGBOT_SWITCH_BIN:-/usr/local/sbin/zagejmi-switch-vutregbot-smtp}
problems=0

warn() {
    echo "WARNING: $*" >&2
    logger -t zagejmi-mail -p user.warning -- "$*"
    problems=1
}

env_get() { sed -n "s/^$1=//p" "$2" 2> /dev/null | tail -n 1; }

mail_host=$(env_get MAIL_HOSTNAME "$APP_DIR/.env")

FAIL_LIMIT=${FAIL_LIMIT:-3}
state=${STATE_FILE:-/run/zagejmi-mail-check.fails}

# Our own mail server is not switched on yet (setup-mail.sh not run, no "mail" in COMPOSE_PROFILES): nothing to check.
case ",$(env_get COMPOSE_PROFILES "$APP_DIR/.env")," in
    *,mail,*) ;;
    *) rm -f "$state"; exit 0 ;;
esac

# 1. Does our own mail server answer? (container healthy, SMTP ports accept connections)
cd "$APP_DIR" || exit 1
down=0
if [ "$(timeout 30 docker compose ps --format '{{.Health}}' mail 2> /dev/null)" != healthy ]; then
    warn "The mail container is not healthy: mail is not being delivered by our own server."
    down=1
fi
# Port 25 only receives mail; the apps send through 465/587, so a port-25 problem warns but does not switch them.
for port in 25 465 587; do
    if ! timeout 5 bash -c "exec 3<>/dev/tcp/127.0.0.1/$port" 2> /dev/null; then
        warn "Mail server does not accept connections on port $port."
        [ "$port" = 25 ] || down=1
    fi
done

# Automatic failover of the zagejmi app: after FAIL_LIMIT checks in a row (5 minutes apart) with our server down, the
# app switches to the backup relay (switch-smtp.sh relay). Going back is manual (switch-smtp.sh own), so it cannot flap.
if [ "$down" = 1 ]; then
    fails=$(cat "$state" 2> /dev/null)
    [[ "$fails" =~ ^[0-9]+$ ]] || fails=0
    fails=$((fails + 1))
    echo "$fails" > "$state"
    cur=$(env_get SMTP_HOST "$APP_DIR/.env")
    # switch-smtp.sh rewrites .env before it recreates the app container; if that last part failed, .env already names
    # the relay while the app still sends through our dead server. The retry marker makes the next check try again.
    retry="$state.app-retry"
    [ -f "$retry" ] && cur=$mail_host
    if [ "$fails" -ge "$FAIL_LIMIT" ] && [ -n "$mail_host" ] && [ "$cur" = "$mail_host" ] && [ ! -f "$APP_DIR/.env.smtp-relay" ]; then
        warn "Our mail server is down, but we cannot switch the zagejmi app to the backup relay: no saved relay settings ($APP_DIR/.env.smtp-relay)."
    elif [ "$fails" -ge "$FAIL_LIMIT" ] && [ -n "$mail_host" ] && [ "$cur" = "$mail_host" ]; then
        warn "Our mail server has been down for $fails checks in a row: switching the zagejmi app to the BACKUP relay."
        if runuser -u deploy -- bash -c "cd $APP_DIR && bash mail/switch-smtp.sh relay"; then
            rm -f "$retry"
        else
            touch "$retry"
            warn "Automatic switch to the backup relay FAILED (will retry in 5 minutes). Switch by hand: bash mail/switch-smtp.sh relay"
        fi
    fi
    vb=$(env_get Accounts__Smtp__Host "$VUTREGBOT_ENV")
    if [ "$fails" -ge "$FAIL_LIMIT" ] && [ -n "$mail_host" ] && [ "$vb" = "$mail_host" ] && [ ! -f "$VUTREGBOT_RELAY_FILE" ]; then
        warn "Our mail server is down, but we cannot switch vutregbot to the backup relay: no saved relay settings ($VUTREGBOT_RELAY_FILE)."
    elif [ "$fails" -ge "$FAIL_LIMIT" ] && [ -n "$mail_host" ] && [ "$vb" = "$mail_host" ]; then
        warn "Our mail server has been down for $fails checks in a row: switching vutregbot to the BACKUP relay."
        "$VUTREGBOT_SWITCH_BIN" relay \
            || warn "Automatic switch of vutregbot FAILED. Switch by hand: zagejmi-switch-vutregbot-smtp relay"
    fi
else
    rm -f "$state"
fi

# 2. Is anything sending through the backup relay instead of our own server?
app_host=$(env_get SMTP_HOST "$APP_DIR/.env")
if [ -n "$mail_host" ] && [ "$app_host" != "$mail_host" ]; then
    warn "zagejmi app sends through the BACKUP relay ($app_host), not through $mail_host. Switch back: bash mail/switch-smtp.sh own"
fi
if [ -f "$VUTREGBOT_ENV" ]; then
    vb_host=$(env_get Accounts__Smtp__Host "$VUTREGBOT_ENV")
    if [ -n "$mail_host" ] && [ "$vb_host" != "$mail_host" ]; then
        warn "vutregbot sends through the BACKUP relay ($vb_host), not through $mail_host. Switch back: zagejmi-switch-vutregbot-smtp own"
    fi
fi

exit $problems
