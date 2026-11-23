#!/usr/bin/env bash
# Task 2.5 spike driver for the collection differential's Phoenix reference side
# (openspec/changes/archive/2026-11-23-migrate-collection/ design Decision 13).
#
# Creates a labelled disposable postgres:16.14-alpine container with a non-superuser role that
# owns the parity database, migrates it with MIX_ENV=test, runs reference.exs, writes the JSON
# records under .tmp/collection-parity/, and always removes the container on exit. Passwords are
# random per run and never written to disk. Run from the repository root:
#
#   scripts/target/collection-parity/spike.sh [--mode endpoint|controller]
set -euo pipefail

container=grimoire-collection-parity-db
label=grimoire.lane=collection-parity
image=postgres:16.14-alpine
database=grimoire_collection_parity
role=phoenix_migrator
port="${COLLECTION_PARITY_PORT:-55472}"
out_dir=.tmp/collection-parity
mise_exec=(mise exec elixir@1.19.5-otp-28 erlang@28.4.2 --)

mode=endpoint
while (($#)); do
  case "$1" in
    --mode)
      mode="${2:?--mode needs endpoint or controller}"
      shift 2
      ;;
    *)
      echo "Unknown argument: $1" >&2
      exit 2
      ;;
  esac
done

case "$mode" in
  endpoint | controller) ;;
  *)
    echo "--mode must be endpoint or controller" >&2
    exit 2
    ;;
esac

if [[ ! -f mix.exs || ! -f scripts/target/collection-parity/reference.exs ]]; then
  echo "Run from the repository root." >&2
  exit 2
fi

if docker container inspect "$container" >/dev/null 2>&1; then
  echo "Refusing: $container already exists. Inspect it, then remove it with: docker rm -fv $container" >&2
  exit 1
fi

admin_pw="$(openssl rand -hex 24)"
owner_pw="$(openssl rand -hex 24)"

cleanup() {
  docker rm -fv "$container" >/dev/null 2>&1 || true
}
trap cleanup EXIT

docker run -d --name "$container" --label "$label" \
  -e POSTGRES_USER=postgres -e POSTGRES_PASSWORD="$admin_pw" -e POSTGRES_DB="$database" \
  -p "127.0.0.1:$port:5432" "$image" >/dev/null

# The image's init server listens only on the socket, so a TCP probe passes only once the real
# server is up.
ready=0
for _ in $(seq 1 60); do
  if docker exec "$container" pg_isready -q -h 127.0.0.1 -U postgres -d "$database"; then
    ready=1
    break
  fi
  sleep 1
done
if ((ready == 0)); then
  echo "PostgreSQL did not become ready in 60 seconds." >&2
  exit 1
fi

docker exec -i "$container" psql -q -v ON_ERROR_STOP=1 -U postgres -d "$database" -v pw="$owner_pw" <<SQL
CREATE ROLE $role LOGIN PASSWORD :'pw' NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
ALTER DATABASE $database OWNER TO $role;
ALTER SCHEMA public OWNER TO $role;
SQL

export MIX_ENV=test
unset PHX_SERVER
database_url="ecto://$role:$owner_pw@127.0.0.1:$port/$database"

"${mise_exec[@]}" sh -c 'mix deps.compile && mix compile'
DATABASE_URL="$database_url" "${mise_exec[@]}" mix ecto.migrate

mkdir -p "$out_dir"
log="$out_dir/reference.$mode.log"
records="$out_dir/reference.$mode.jsonl"
status=0
DATABASE_URL="$database_url" "${mise_exec[@]}" mix run --no-start \
  scripts/target/collection-parity/reference.exs --mode "$mode" | tee "$log" || status=$?
grep '^{' "$log" >"$records" || true
echo "Wrote $records (full output in $log); reference exit status $status." >&2
exit "$status"
