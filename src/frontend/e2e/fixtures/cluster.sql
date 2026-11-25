-- Roles and databases for the disposable release-mode browser stack.
-- Mirrors the role attributes and database grants in
-- tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs.
-- psql variables: migrator_password, web_password.
-- Each server's catalog state comes from its own database alone: `migrate` creates the
-- catalog shape, and e2e/support/stack.ts runs the state's fixture SQL as the migration role.

CREATE ROLE e2e_migrator LOGIN PASSWORD :'migrator_password'
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE e2e_web LOGIN PASSWORD :'web_password'
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;

-- One platform database per server: the marker and the shape-version record are per database.
CREATE DATABASE grimoire_e2e_absent OWNER e2e_migrator;
CREATE DATABASE grimoire_e2e_available OWNER e2e_migrator;
CREATE DATABASE grimoire_e2e_incompatible OWNER e2e_migrator;
CREATE DATABASE grimoire_e2e_not_ready OWNER e2e_migrator;
CREATE DATABASE grimoire_e2e_accounts OWNER e2e_migrator;
CREATE DATABASE grimoire_e2e_rate_limited OWNER e2e_migrator;
CREATE DATABASE grimoire_e2e_providers OWNER e2e_migrator;
CREATE DATABASE grimoire_e2e_playtest OWNER e2e_migrator;
CREATE DATABASE grimoire_e2e_playtest_restart OWNER e2e_migrator;
REVOKE ALL ON DATABASE grimoire_e2e_absent FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_e2e_available FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_e2e_incompatible FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_e2e_not_ready FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_e2e_accounts FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_e2e_rate_limited FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_e2e_providers FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_e2e_playtest FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_e2e_playtest_restart FROM PUBLIC;
GRANT CONNECT ON DATABASE grimoire_e2e_absent TO e2e_web;
GRANT CONNECT ON DATABASE grimoire_e2e_available TO e2e_web;
GRANT CONNECT ON DATABASE grimoire_e2e_incompatible TO e2e_web;
GRANT CONNECT ON DATABASE grimoire_e2e_not_ready TO e2e_web;
GRANT CONNECT ON DATABASE grimoire_e2e_accounts TO e2e_web;
GRANT CONNECT ON DATABASE grimoire_e2e_rate_limited TO e2e_web;
GRANT CONNECT ON DATABASE grimoire_e2e_providers TO e2e_web;
GRANT CONNECT ON DATABASE grimoire_e2e_playtest TO e2e_web;
GRANT CONNECT ON DATABASE grimoire_e2e_playtest_restart TO e2e_web;
