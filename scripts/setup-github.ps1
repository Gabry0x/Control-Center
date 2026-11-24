# First-time GitHub setup for PC Control Center (Windows PowerShell 5.1+/7).
# Uses GitHub CLI OAuth; tokens are stored by gh in Windows Credential Manager, never in the repository.
$ErrorActionPreference = "Stop"
Set-Location (Join-Path $PSScriptRoot "..")

if (-not (Get-Command git -ErrorAction SilentlyContinue)) { throw "git is required (winget install Git.Git)" }
if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw "GitHub CLI is required (winget install GitHub.cli)" }

gh auth status 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) { gh auth login --web --git-protocol https --scopes "repo,workflow" }
$user = gh api user --jq .login
Write-Host "Authenticated as: $user"

$name = Read-Host "Repository name [PC-Control-Center]"; if (-not $name) { $name = "PC-Control-Center" }
$vis = Read-Host "Visibility (private/public) [private]"; if (-not $vis) { $vis = "private" }
if ($vis -notin @("private", "public")) { throw "Invalid visibility" }

if (-not (Test-Path .git)) { git init -b main }
if (-not (Test-Path README.md)) { "# $name" | Set-Content README.md }
git rev-parse HEAD 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) { git add -A; git commit -m "chore: initial commit" }

$branch = git branch --show-current
$ok = Read-Host "Create github.com/$user/$name ($vis), set 'origin' and push '$branch'? (yes/no)"
if ($ok -ne "yes") { Write-Host "Cancelled. Nothing was created."; exit 0 }

git remote get-url origin 2>$null | Out-Null
if ($LASTEXITCODE -eq 0) { git push -u origin $branch }
else { gh repo create $name "--$vis" --source . --remote origin --push --description "Modular Android + Windows PC control platform" }
Write-Host "Done: $(gh repo view "$user/$name" --json url --jq .url)"
