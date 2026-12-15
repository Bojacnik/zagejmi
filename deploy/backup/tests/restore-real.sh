#!/usr/bin/env bash
# Real backup + restore test against a throwaway Postgres container (the production image), on a developer machine
# with Docker. Never touches the production stack. Run: bash deploy/backup/tests/restore-real.sh
#
#   1. Starts postgres (same image as deploy/compose.yaml) and fills it with test data.
#   2. Runs backup-db.sh against it; if restic is installed, also into a local restic repository.
#   3. Damages the data (deletes rows, adds a table), runs restore-db.sh --yes.
#   4. Checks the data is back, the extra table gone and the old database kept as zagejmi_pre_restore_*.
#   5. Restores the dump that came back out of restic, to show the off-server copy is usable.
set -euo pipefail

SCRIPTS=$(cd "$(dirname "$0")/.." && pwd)
IMAGE=$(sed -n 's/^ *image: *\(postgres:.*\)$/\1/p' "$SCRIPTS/../compose.yaml")
export PG_CONTAINER=zagejmi-backup-test-$$
WORK=$(mktemp -d)
export BACKUP_DIR=$WORK/backups ZAGEJMI_DIR=$WORK/opt
mkdir -p "$ZAGEJMI_DIR"
cleanup() { docker rm -f "$PG_CONTAINER" > /dev/null 2>&1 || true; rm -rf "$WORK"; }
trap cleanup EXIT

sql() { docker exec -i "$PG_CONTAINER" psql -X -q -t -A -v ON_ERROR_STOP=1 -U zagejmi -d "${2:-zagejmi}" -c "$1"; }
check() { if [ "$2" = "$3" ]; then echo "  ok: $1"; else echo "  FAIL: $1: expected '$3', got '$2'"; exit 1; fi; }

echo "==> Starting $IMAGE as $PG_CONTAINER"
docker run -d --name "$PG_CONTAINER" -e POSTGRES_DB=zagejmi -e POSTGRES_USER=zagejmi \
    -e POSTGRES_PASSWORD="$(openssl rand -hex 16)" "$IMAGE" > /dev/null
for _ in $(seq 1 60); do
    docker exec "$PG_CONTAINER" pg_isready -U zagejmi -d zagejmi > /dev/null 2>&1 && sql "SELECT 1" > /dev/null 2>&1 && break
    sleep 1
done

echo "==> Test data"
sql "CREATE TABLE users (id serial PRIMARY KEY, email text UNIQUE NOT NULL, created timestamptz DEFAULT now());
     CREATE TABLE orders (id serial PRIMARY KEY, user_id int REFERENCES users, price numeric(10,2), note text);
     INSERT INTO users (email) SELECT 'user' || i || '@example.com' FROM generate_series(1, 500) i;
     INSERT INTO orders (user_id, price, note) SELECT 1 + i % 500, i * 1.5, 'příliš žluťoučký kůň ' || i FROM generate_series(1, 2000) i;
     CREATE INDEX orders_user ON orders (user_id);"
before=$(sql "SELECT count(*) || '/' || sum(price) || '/' || md5(string_agg(note, ',' ORDER BY id)) FROM orders")

echo "==> Backup"
restic_repo=
if command -v restic > /dev/null; then
    restic_repo=$WORK/restic
    head -c 32 /dev/urandom | base64 > "$WORK/restic-pw"
    export RESTIC_PASSWORD_FILE=$WORK/restic-pw
    RESTIC_REPOSITORY=$restic_repo restic init --quiet > /dev/null
    export RESTIC_REPOSITORY=$restic_repo
else
    echo "  (restic not installed: off-server copy not tested)"
fi
bash "$SCRIPTS/backup-db.sh"
dump=$(ls "$BACKUP_DIR"/daily/zagejmi-*.dump)
check "dump mode" "$(stat -c %a "$dump")" 600
check "backup dir mode" "$(stat -c %a "$BACKUP_DIR")" 700

echo "==> Damage"
sql "DELETE FROM orders WHERE id % 3 = 0; UPDATE users SET email = 'x' || id; CREATE TABLE junk (x int);"

echo "==> Restore"
bash "$SCRIPTS/restore-db.sh" "$dump" --yes
check "orders back" "$(sql "SELECT count(*) || '/' || sum(price) || '/' || md5(string_agg(note, ',' ORDER BY id)) FROM orders")" "$before"
check "users back" "$(sql "SELECT count(*) FROM users WHERE email LIKE 'user%@example.com'")" 500
check "extra table gone" "$(sql "SELECT count(*) FROM pg_tables WHERE tablename = 'junk'")" 0
check "sequence restored" "$(sql "SELECT nextval('orders_id_seq')")" 2001
check "index restored" "$(sql "SELECT count(*) FROM pg_indexes WHERE indexname = 'orders_user'")" 1
check "owner" "$(sql "SELECT tableowner FROM pg_tables WHERE tablename = 'orders'")" zagejmi
check "old database kept" "$(sql "SELECT count(*) FROM pg_database WHERE datname LIKE 'zagejmi_pre_restore_%'" postgres)" 1
check "no side database left" "$(sql "SELECT count(*) FROM pg_database WHERE datname = 'zagejmi_restore'" postgres)" 0

echo "==> Broken dump is refused, database unchanged"
head -c 2000 "$dump" > "$WORK/broken.dump"
if bash "$SCRIPTS/restore-db.sh" "$WORK/broken.dump" --yes > "$WORK/out" 2>&1; then
    echo "  FAIL: restore of a truncated dump succeeded"; exit 1
fi
check "data after refused restore" "$(sql "SELECT count(*) FROM orders")" 2000

if [ -n "$restic_repo" ]; then
    echo "==> Restore from the restic copy"
    restic restore latest --quiet --target "$WORK/from-restic" > /dev/null
    sql "DELETE FROM orders"
    bash "$SCRIPTS/restore-db.sh" "$WORK/from-restic$dump" --yes > /dev/null
    check "orders back from restic" "$(sql "SELECT count(*) || '/' || sum(price) || '/' || md5(string_agg(note, ',' ORDER BY id)) FROM orders")" "$before"
fi
echo "REAL RESTORE TEST PASSED"
