#!/usr/bin/env bash
# Runs the full suite against a new disposable PostgreSQL server on a random local port.
set -euo pipefail
repo_root=$(cd "$(dirname "$0")/../.." && pwd)
compose_file="$repo_root/tests/CargoHub.AccessLog.Tests/compose.audit-tests.yml"
project_name="cargohub-audit77-${RANDOM}-$$"
results_dir="$repo_root/TestResults/audit77"
if command -v dotnet >/dev/null 2>&1; then
  dotnet_bin=$(command -v dotnet)
elif [[ -x "$HOME/.dotnet/dotnet" ]]; then
  dotnet_bin="$HOME/.dotnet/dotnet"
else
  echo 'Install the .NET 10 SDK before running these tests.' >&2
  exit 1
fi
docker info >/dev/null
cleanup() { docker compose -p "$project_name" -f "$compose_file" down --remove-orphans; }
trap cleanup EXIT
docker compose -p "$project_name" -f "$compose_file" up -d --wait
pg_address=$(docker compose -p "$project_name" -f "$compose_file" port postgres 5432)
pg_port=${pg_address##*:}
mkdir -p "$results_dir"
cd "$repo_root"
CARGOHUB_TEST_ADMIN_CONNECTION="Host=127.0.0.1;Port=$pg_port;Database=postgres;Username=postgres;Password=audit-tests-only" \
CARGOHUB_AUDIT_EVIDENCE_DIRECTORY="$results_dir/system" \
"$dotnet_bin" test tests/CargoHub.AccessLog.Tests/CargoHub.AccessLog.Tests.csproj \
  --logger 'trx;LogFileName=audit77.trx' --results-directory "$results_dir" "$@"
