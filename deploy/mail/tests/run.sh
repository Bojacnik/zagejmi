#!/usr/bin/env bash
# Runs all deploy/mail script tests: bash deploy/mail/tests/run.sh
cd "$(dirname "$0")" || exit 1
rc=0
for f in *.test.sh; do bash "$f" || rc=1; done
[ "$rc" = 0 ] && echo "ALL PASSED" || echo "SOME FAILED"
exit $rc
