#!/usr/bin/env bash
# Phoenix side of the collection differential and the EXPLAIN context timing (migrate-collection
# Tasks 4.1 and 4.3, design Decision 13).
#
# Creates a labelled disposable postgres:16.14-alpine container limited to 2 CPUs and 2 GiB, with
# a non-superuser role that owns the parity database. As that role it migrates (MIX_ENV=test),
# seeds the committed MTG catalog offline (`mix catalog.bootstrap mtg`, MIX_ENV=dev in a scratch
# build, as catalog-parity does), runs reference.exs over the corpus, and times Phoenix's
# grouped-list statement on the synthetic owner. Records go under .tmp/collection-parity/run/.
# The container is removed on exit unless --keep is given. Passwords are random per run and never
# written to a file, though they appear in the docker and psql arguments while the run is live.
# Run from the repository root:
#
#   scripts/target/collection-parity/reference.sh [--keep] [--skip-explain]
set -euo pipefail

container=grimoire-collection-parity-db
label=grimoire.lane=collection-parity
image=postgres:16.14-alpine
database=grimoire_collection_parity
role=phoenix_migrator
port="${COLLECTION_PARITY_PORT:-55472}"
out_dir=.tmp/collection-parity/run
dev_build=.tmp/collection-parity/_build_dev
mise_exec=(mise exec elixir@1.19.5-otp-28 erlang@28.4.2 --)

keep=0
explain=1
while (($#)); do
  case "$1" in
    --keep) keep=1 ;;
    --skip-explain) explain=0 ;;
    *)
      echo "Unknown argument: $1" >&2
      exit 2
      ;;
  esac
  shift
done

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
  if ((keep == 0)); then
    docker rm -fv "$container" >/dev/null 2>&1 || true
  else
    echo "Kept $container; remove it with: docker rm -fv $container" >&2
  fi
}
trap cleanup EXIT

docker run -d --name "$container" --label "$label" --cpus 2 --memory 2g --memory-swap 2g \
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

unset PHX_SERVER
database_url="ecto://$role:$owner_pw@127.0.0.1:$port/$database"
mkdir -p "$out_dir"

# Migrate with the test build, the build reference.exs runs on.
MIX_ENV=test "${mise_exec[@]}" sh -c 'mix deps.compile && mix compile'
MIX_ENV=test DATABASE_URL="$database_url" "${mise_exec[@]}" mix ecto.migrate

# Seed with a scratch dev build: `mix catalog.bootstrap` starts the application, and the test
# config would start the SQL sandbox pool. SCRYFALL_API_BASE_URL points at a closed port, so no
# network fetch can succeed.
MIX_ENV=dev MIX_BUILD_PATH="$dev_build" GRIMOIRE_CODE_RELOADER=false "${mise_exec[@]}" sh -c 'mix deps.compile && mix compile'
MIX_ENV=dev MIX_BUILD_PATH="$dev_build" GRIMOIRE_CODE_RELOADER=false DATABASE_URL="$database_url" \
  SCRYFALL_API_BASE_URL=http://127.0.0.1:9 "${mise_exec[@]}" mix catalog.bootstrap mtg
docker exec "$container" psql -q -v ON_ERROR_STOP=1 -U postgres -d "$database" -c 'ANALYZE;'

corpus_digest="$(node --input-type=module -e "import { corpusDigest, loadCorpus } from './scripts/target/collection-parity/lib/corpus.mjs'; console.log(corpusDigest(loadCorpus()))")"
MIX_ENV=test DATABASE_URL="$database_url" "${mise_exec[@]}" mix run --no-start \
  scripts/target/collection-parity/reference.exs \
  --corpus scripts/target/collection-parity/corpus.json --corpus-digest "$corpus_digest" \
  --out "$out_dir/reference.jsonl"

if ((explain == 1)); then
  MIX_ENV=test DATABASE_URL="$database_url" "${mise_exec[@]}" mix run --no-start \
    scripts/target/collection-parity/reference.exs \
    --explain --fixture scripts/target/collection-parity/fixture.sql --runs 7 --out "$out_dir/explain.json"
fi

if ((explain == 1)); then
  echo "Wrote $out_dir/reference.jsonl and $out_dir/explain.json." >&2
else
  echo "Wrote $out_dir/reference.jsonl." >&2
fi
