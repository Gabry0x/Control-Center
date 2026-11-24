#!/usr/bin/env bash
# Runs every test that can run without Windows or the Android SDK.
set -euo pipefail
cd "$(dirname "$0")/.."
(cd windows-agent && dotnet test)
(cd android && ./gradlew -PcoreOnly :core:test)
