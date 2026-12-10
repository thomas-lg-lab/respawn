#!/bin/sh
# The tests' command, in Playwright's image (compose.yml), which runs as root: installs, checks the
# types (Playwright runs the TypeScript without checking it), runs the suite, with any arguments
# given to Playwright, then gives what it wrote back to the owner of the checkout's e2e/, so that a
# Linux host can delete it without root. Exits with the first failure's status.
set -u
npm ci --no-audit --no-fund && npm run typecheck && npx playwright test "$@"
status=$?
owner=$(stat -c %u:%g /e2e)
chown -R "$owner" test-results playwright-report .auth 2> /dev/null || true
exit "$status"
