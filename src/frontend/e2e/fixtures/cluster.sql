-- Roles and databases for the disposable release-mode browser stack.
-- Mirrors the role attributes and database grants in
-- tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs.
-- psql variables: migrator_password, web_password.
-- Each server's catalog state comes from its own target database alone: `migrate` creates the
-- catalog shape, and e2e/support/stack.ts runs the state's fixture SQL as the migration role.

CREATE ROLE target_migrator LOGIN PASSWORD :'migrator_password'
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE target_web LOGIN PASSWORD :'web_password'
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;

-- One target platform database per server: the marker and the shape-version record are per database.
CREATE DATABASE grimoire_target_absent OWNER target_migrator;
CREATE DATABASE grimoire_target_available OWNER target_migrator;
CREATE DATABASE grimoire_target_incompatible OWNER target_migrator;
CREATE DATABASE grimoire_target_not_ready OWNER target_migrator;
CREATE DATABASE grimoire_target_accounts OWNER target_migrator;
CREATE DATABASE grimoire_target_rate_limited OWNER target_migrator;
CREATE DATABASE grimoire_target_providers OWNER target_migrator;
REVOKE ALL ON DATABASE grimoire_target_absent FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_target_available FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_target_incompatible FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_target_not_ready FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_target_accounts FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_target_rate_limited FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_target_providers FROM PUBLIC;
GRANT CONNECT ON DATABASE grimoire_target_absent TO target_web;
GRANT CONNECT ON DATABASE grimoire_target_available TO target_web;
GRANT CONNECT ON DATABASE grimoire_target_incompatible TO target_web;
GRANT CONNECT ON DATABASE grimoire_target_not_ready TO target_web;
GRANT CONNECT ON DATABASE grimoire_target_accounts TO target_web;
GRANT CONNECT ON DATABASE grimoire_target_rate_limited TO target_web;
GRANT CONNECT ON DATABASE grimoire_target_providers TO target_web;
