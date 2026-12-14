#!/usr/bin/env bash
set -euo pipefail
root="$(cd "$(dirname "$0")/../.." && pwd)"
tmp="$(mktemp --suffix=.mjs)"
trap 'rm -f "$tmp"' EXIT
npx --yes esbuild "$root/backend/ehot-room-ticket.index.ts" --bundle --format=esm '--external:npm:*' --outfile="$tmp" >/dev/null
sed -i 's#import { createClient } from "npm:@supabase/supabase-js@2";#const createClient = globalThis.fakeCreateClient;#' "$tmp"
EHOT_ISSUER_TEST_FILE="$tmp" node --test "$root/prototypes/room-relay/issuer.test.mjs"
