-- Roles and databases for the disposable release-mode browser stack.
-- Mirrors the role attributes and database grants in
-- tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs.
-- psql variables: migrator_password, web_password, reader_password.
-- The reader's schema, table (including catalog_sets), and function grants are per database,
-- in legacy-grants.sql, applied after tests/Fixtures/catalog/legacy-catalog.v2.sql.

CREATE ROLE target_migrator LOGIN PASSWORD :'migrator_password'
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE target_web LOGIN PASSWORD :'web_password'
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE legacy_owner NOLOGIN
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;
CREATE ROLE legacy_reader LOGIN PASSWORD :'reader_password'
    NOSUPERUSER NOCREATEDB NOCREATEROLE NOREPLICATION NOBYPASSRLS;

-- One target platform database per server: the verification record is a singleton.
CREATE DATABASE grimoire_target_absent OWNER target_migrator;
CREATE DATABASE grimoire_target_available OWNER target_migrator;
CREATE DATABASE grimoire_target_not_ready OWNER target_migrator;
CREATE DATABASE grimoire_target_accounts OWNER target_migrator;
CREATE DATABASE grimoire_target_rate_limited OWNER target_migrator;
REVOKE ALL ON DATABASE grimoire_target_absent FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_target_available FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_target_not_ready FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_target_accounts FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_target_rate_limited FROM PUBLIC;
GRANT CONNECT ON DATABASE grimoire_target_absent TO target_web;
GRANT CONNECT ON DATABASE grimoire_target_available TO target_web;
GRANT CONNECT ON DATABASE grimoire_target_not_ready TO target_web;
GRANT CONNECT ON DATABASE grimoire_target_accounts TO target_web;
GRANT CONNECT ON DATABASE grimoire_target_rate_limited TO target_web;

CREATE DATABASE grimoire_legacy_ready OWNER legacy_owner;
CREATE DATABASE grimoire_legacy_not_ready OWNER legacy_owner;
REVOKE ALL ON DATABASE grimoire_legacy_ready FROM PUBLIC;
REVOKE ALL ON DATABASE grimoire_legacy_not_ready FROM PUBLIC;
GRANT CONNECT ON DATABASE grimoire_legacy_ready TO legacy_reader;
GRANT CONNECT ON DATABASE grimoire_legacy_not_ready TO legacy_reader;
ALTER ROLE legacy_reader IN DATABASE grimoire_legacy_ready
    SET default_transaction_read_only = on;
ALTER ROLE legacy_reader IN DATABASE grimoire_legacy_not_ready
    SET default_transaction_read_only = on;
