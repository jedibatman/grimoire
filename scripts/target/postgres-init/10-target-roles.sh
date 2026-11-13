#!/bin/sh
# First-boot setup for the disposable target database (compose.target.yml).
# The postgres image runs this once, only when the data volume is empty.
#
# Creates the migration and web login roles, the grimoire_target database owned
# by the migrator, and the grimoire_platform schema owned by the migrator. Table
# privileges for the web role are granted by `migrate` mode (Target:Platform:WebRole),
# never here, so they always match the migrated schema.
set -eu

: "${GRIMOIRE_TARGET_MIGRATOR_PASSWORD:?required}"
: "${GRIMOIRE_TARGET_WEB_PASSWORD:?required}"

psql -v ON_ERROR_STOP=1 \
  --username "$POSTGRES_USER" \
  --dbname "$POSTGRES_DB" \
  -v migrator_password="$GRIMOIRE_TARGET_MIGRATOR_PASSWORD" \
  -v web_password="$GRIMOIRE_TARGET_WEB_PASSWORD" <<'SQL'
CREATE ROLE grimoire_migrator LOGIN PASSWORD :'migrator_password'
  NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE grimoire_web LOGIN PASSWORD :'web_password'
  NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE DATABASE grimoire_target OWNER grimoire_migrator;
REVOKE ALL ON DATABASE grimoire_target FROM PUBLIC;
GRANT CONNECT ON DATABASE grimoire_target TO grimoire_web;
SQL

psql -v ON_ERROR_STOP=1 \
  --username "$POSTGRES_USER" \
  --dbname grimoire_target <<'SQL'
REVOKE ALL ON SCHEMA public FROM PUBLIC;
CREATE SCHEMA grimoire_platform AUTHORIZATION grimoire_migrator;
SQL
