-- Runs after tests/Fixtures/catalog/legacy-catalog.v2.sql: this harness's readiness and the
-- read-only reader's grants, mirroring the Ready variant of
-- tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs.
-- psql variable: latest_set_count (positive = ready, 0 = not ready).

UPDATE public.catalog_imports
SET set_count = :latest_set_count
WHERE id = '10000000-0000-0000-0000-000000000002';

RESET ROLE;

REVOKE CREATE ON SCHEMA public FROM PUBLIC;
REVOKE ALL ON ALL TABLES IN SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO legacy_reader;
GRANT SELECT ON TABLE public.catalog_imports TO legacy_reader;
GRANT SELECT ON TABLE public.catalog_oracle_cards TO legacy_reader;
GRANT SELECT ON TABLE public.catalog_prints TO legacy_reader;
GRANT SELECT ON TABLE public.catalog_sets TO legacy_reader;
GRANT EXECUTE ON FUNCTION
    public.similarity(text, text),
    public.word_similarity(text, text),
    public.levenshtein_less_equal(text, text, integer)
    TO legacy_reader;
