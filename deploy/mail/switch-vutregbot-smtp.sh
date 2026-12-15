#!/usr/bin/env bash
# Switches where vutregbot (systemd service, /etc/vutregbot/production.env) sends its mail. Run as root, as the copy install-host.sh puts in /usr/local/sbin:
#   zagejmi-switch-vutregbot-smtp own     # our own mail server, noreply@vutregbot.<DOMAIN> on port 587 (STARTTLS)
#   zagejmi-switch-vutregbot-smtp relay   # the backup relay (Brevo), settings saved in /etc/vutregbot/smtp-relay.env
#   zagejmi-switch-vutregbot-smtp status
# Only the Accounts__Smtp__* lines change, then the service restarts. check-mail.sh calls "relay" automatically when
# our mail server stays down; going back is manual. Port 587, not 465: the app uses System.Net.Mail (STARTTLS only).
set -euo pipefail
umask 077

APP_DIR=${ZAGEJMI_DIR:-/opt/zagejmi}
ENV_FILE=${VUTREGBOT_ENV:-/etc/vutregbot/production.env}
RELAY_FILE=${VUTREGBOT_RELAY_FILE:-/etc/vutregbot/smtp-relay.env}
KEYS="Host Port Username Password FromAddress UseSsl"

env_get() { sed -n "s/^$1=//p" "${2:-$ENV_FILE}" | tail -n 1; }
app_get() { sed -n "s/^$1=//p" "$APP_DIR/.env" | tail -n 1; }
mail_host=$(app_get MAIL_HOSTNAME)
domain=$(app_get DOMAIN)

# Rewrites the given KEY=value lines (from stdin) in the env file, adding the ones that are missing. Keeps a private
# copy of the old file (<file>.bak-<time>) and swaps the new one in atomically with the same owner and mode.
apply() {
    python3 -c '
import os, shutil, sys, time
f = sys.argv[1]
new = dict(l.rstrip("\n").split("=", 1) for l in sys.stdin if "=" in l)
out, seen = [], set()
for l in open(f).read().splitlines():
    k = l.split("=", 1)[0]
    if k in new:
        out.append(f"{k}={new[k]}")
        seen.add(k)
    else:
        out.append(l)
out += [f"{k}={v}" for k, v in new.items() if k not in seen]
st = os.stat(f)
bak = f + time.strftime(".bak-%Y%m%d%H%M%S")
shutil.copyfile(f, bak)
os.chmod(bak, 0o600)
tmp = f + ".tmp"
with open(tmp, "w") as t:
    t.write("\n".join(out) + "\n")
    t.flush()
    os.fsync(t.fileno())
os.chown(tmp, st.st_uid, st.st_gid)
os.chmod(tmp, st.st_mode & 0o7777)
os.replace(tmp, f)
' "$ENV_FILE"
}

status() {
    h=$(env_get Accounts__Smtp__Host)
    echo "vutregbot SMTP: $h:$(env_get Accounts__Smtp__Port), from $(env_get Accounts__Smtp__FromAddress)"
    if [ "$h" = "$mail_host" ]; then
        echo "= our own mail server"
    else
        echo "= relay"
        echo "WARNING: vutregbot sends through the BACKUP relay. Back: zagejmi-switch-vutregbot-smtp own" >&2
    fi
}

case "${1:-}" in
    own)
        pw=$(app_get MAIL_NOREPLY_PASSWORD_VUTREGBOT)
        [ -n "$mail_host" ] && [ -n "$pw" ] || { echo "Mail server not set up (setup-mail.sh)." >&2; exit 1; }
        if [ "$(env_get Accounts__Smtp__Host)" != "$mail_host" ]; then
            # Only keys that are set: an empty value written back later could stop vutregbot from starting.
            for k in $KEYS; do
                v=$(env_get "Accounts__Smtp__$k")
                [ -z "$v" ] || printf 'Accounts__Smtp__%s=%s\n' "$k" "$v"
            done > "$RELAY_FILE"
        fi
        printf '%s\n' "Accounts__Smtp__Host=$mail_host" "Accounts__Smtp__Port=587" \
            "Accounts__Smtp__Username=noreply@vutregbot.$domain" "Accounts__Smtp__Password=$pw" \
            "Accounts__Smtp__FromAddress=noreply@vutregbot.$domain" "Accounts__Smtp__UseSsl=true" | apply
        ;;
    relay)
        [ -f "$RELAY_FILE" ] || { echo "No saved relay settings ($RELAY_FILE)." >&2; exit 1; }
        apply < "$RELAY_FILE"
        echo "WARNING: switching vutregbot to the BACKUP relay. Switch back with: zagejmi-switch-vutregbot-smtp own" >&2
        logger -t zagejmi-mail -p user.warning "vutregbot switched to the backup relay" 2> /dev/null || true
        ;;
    status)
        status
        exit 0
        ;;
    *)
        echo "Usage: zagejmi-switch-vutregbot-smtp own|relay|status" >&2
        exit 2
        ;;
esac

systemctl restart vutregbot
sleep 3
systemctl is-active --quiet vutregbot || { echo "vutregbot did not start; check journalctl -u vutregbot" >&2; exit 1; }
status
