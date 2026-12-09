#!/usr/bin/env bash
# Repo rule: no long dashes (U+2014 em dash, U+2013 en dash) in any tracked or new text file.
set -euo pipefail
cd "$(dirname "$0")/.."

em=$'\xe2\x80\x94'
en=$'\xe2\x80\x93'
if git grep -n -I --untracked -F -e "$em" -e "$en" -- . ':!*.lock.json'; then
  echo "error: long dash found (use a hyphen, a colon, or rephrase)" >&2
  exit 1
fi
