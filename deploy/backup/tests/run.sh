#!/usr/bin/env bash
# Runs all deploy/backup script tests with stubs: bash deploy/backup/tests/run.sh
# The real backup + restore against a throwaway Postgres container is separate: bash deploy/backup/tests/restore-real.sh
cd "$(dirname "$0")" || exit 1
rc=0
for f in *.test.sh; do bash "$f" || rc=1; done
[ "$rc" = 0 ] && echo "ALL PASSED" || echo "SOME FAILED"
exit $rc
