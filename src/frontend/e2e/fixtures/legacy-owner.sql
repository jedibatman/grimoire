-- Runs before tests/Fixtures/catalog/legacy-catalog.v2.sql: the legacy owner creates the
-- catalog objects, as PostgreSqlFixture does in tests/Grimoire.Server.IntegrationTests.

SET ROLE legacy_owner;

ALTER SCHEMA public OWNER TO legacy_owner;
ALTER DEFAULT PRIVILEGES FOR ROLE legacy_owner IN SCHEMA public
    REVOKE ALL ON TABLES FROM PUBLIC;
