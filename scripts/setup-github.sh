#!/usr/bin/env bash
# First-time GitHub setup for PC Control Center (Linux/macOS/Git Bash).
# Authentication is done by GitHub CLI (OAuth device/web flow); the token stays in the system keyring
# managed by gh. Nothing is written to this repository. Every step asks before changing anything remote.
set -euo pipefail
cd "$(dirname "$0")/.."

command -v git >/dev/null || { echo "git is required"; exit 1; }
command -v gh  >/dev/null || { echo "GitHub CLI is required: https://cli.github.com/"; exit 1; }

# 1-3. Authenticate and verify access
if ! gh auth status >/dev/null 2>&1; then
  echo "Signing in to GitHub (browser OAuth)…"
  gh auth login --web --git-protocol https --scopes "repo,workflow"
fi
user=$(gh api user --jq .login)
echo "Authenticated as: $user"
gh auth status 2>&1 | grep -qi "repo" || echo "Note: make sure the token has the 'repo' and 'workflow' scopes (gh auth refresh -s repo,workflow)."

# 4-5. Repository name and visibility
read -rp "Repository name [PC-Control-Center]: " name; name=${name:-PC-Control-Center}
read -rp "Visibility (private/public) [private]: " vis; vis=${vis:-private}
[[ "$vis" == "private" || "$vis" == "public" ]] || { echo "Invalid visibility"; exit 1; }

# 7-9. Local repository, README, .gitignore, first commit
[ -d .git ] || git init -b main
[ -f README.md ] || echo "# $name" > README.md
[ -f .gitignore ] || { echo "Missing .gitignore"; exit 1; }
if ! git rev-parse HEAD >/dev/null 2>&1; then
  git add -A && git commit -m "chore: initial commit"
fi

echo
echo "About to create github.com/$user/$name ($vis), set it as 'origin' and push branch $(git branch --show-current)."
read -rp "Proceed? (yes/no) " ok
[[ "$ok" == "yes" ]] || { echo "Cancelled. Nothing was created."; exit 0; }

# 6, 10, 11. Create repository, configure remote, first push
if git remote get-url origin >/dev/null 2>&1; then
  echo "Remote 'origin' already exists: $(git remote get-url origin)"
  git push -u origin "$(git branch --show-current)"
else
  gh repo create "$name" "--$vis" --source . --remote origin --push --description "Modular Android + Windows PC control platform"
fi
echo "Done: $(gh repo view "$user/$name" --json url --jq .url)"
echo "Next: Configure Plugins → Git & GitHub → repositoryPath on the agent to manage the repo from the app."
