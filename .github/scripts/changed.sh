#!/usr/bin/env bash
# Usage: changed.sh <path>...   Writes changed=true|false to $GITHUB_OUTPUT.
# true when something under those paths changed since the last green CI run on this branch. Comparing with the last
# GREEN run (not the previous push) matters: a run that was cancelled or failed must not hide its changes.
# Whenever the base cannot be worked out, the answer is true.
set -uo pipefail
base=""
case "${GITHUB_EVENT_NAME:-}" in
  pull_request) base="${PR_BASE_SHA:-}" ;;
  push) base=$(gh api "repos/$GITHUB_REPOSITORY/actions/workflows/ci.yml/runs?branch=$GITHUB_REF_NAME&status=success&per_page=1" \
          --jq '.workflow_runs[0].head_sha // empty') || base="" ;;
esac
changed=true
if [ -n "$base" ] && git merge-base --is-ancestor "$base" HEAD 2>/dev/null; then
  git diff --quiet "$base" HEAD -- "$@" .github/workflows/ci.yml .github/scripts ':(exclude,glob)**/*.md' && changed=false
fi
echo "base=${base:-none} changed=$changed"
echo "changed=$changed" >> "$GITHUB_OUTPUT"
