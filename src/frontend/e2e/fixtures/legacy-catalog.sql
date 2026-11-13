-- A legacy catalog whose required shape matches LegacyCatalogShape.v1.json.
-- Mirrors the Ready variant of
-- tests/Grimoire.Server.IntegrationTests/Persistence/PostgreSqlFixture.cs: the same DDL,
-- indexes (including the pg_trgm GIN index), 29 Scryfall cards so a second page exists,
-- one featured print, and an other-source sentinel the catalog must never return.
-- psql variable: latest_set_count (positive = ready, 0 = not ready).

SET ROLE legacy_owner;

ALTER SCHEMA public OWNER TO legacy_owner;
CREATE EXTENSION pg_trgm;

CREATE TABLE public.schema_migrations (
    version bigint PRIMARY KEY,
    inserted_at timestamp(0) without time zone NOT NULL
);

CREATE TABLE public.fixture_sentinel (
    id integer PRIMARY KEY,
    marker text NOT NULL
);

INSERT INTO public.schema_migrations (version, inserted_at)
VALUES (20260326234500, TIMESTAMP '2026-03-26 23:45:00');

INSERT INTO public.fixture_sentinel (id, marker)
VALUES (1, 'must remain byte-for-byte stable');

ALTER DEFAULT PRIVILEGES FOR ROLE legacy_owner IN SCHEMA public
    REVOKE ALL ON TABLES FROM PUBLIC;

CREATE TABLE public.catalog_imports (
    id uuid PRIMARY KEY,
    game character varying(255) NOT NULL,
    provider character varying(255) NOT NULL,
    dataset_type character varying(255) NOT NULL,
    status character varying(255) NOT NULL,
    set_count integer NULL,
    finished_at timestamp(0) without time zone NULL,
    inserted_at timestamp(0) without time zone NOT NULL
);

CREATE INDEX catalog_imports_game_provider_dataset_type_status_index
    ON public.catalog_imports (game, provider, dataset_type, status);

CREATE TABLE public.catalog_oracle_cards (
    id uuid PRIMARY KEY,
    game character varying(255) NOT NULL,
    provider character varying(255) NOT NULL,
    name character varying(255) NOT NULL,
    face_names character varying(255)[] NOT NULL,
    search_text text NOT NULL,
    featured_print_id uuid NULL
);

CREATE TABLE public.catalog_prints (
    id uuid PRIMARY KEY,
    oracle_card_id uuid NOT NULL,
    set_code character varying(255) NOT NULL,
    set_name character varying(255) NOT NULL,
    collector_number character varying(255) NOT NULL,
    released_at date NULL,
    image_uri character varying(255) NULL,
    scryfall_uri character varying(255) NULL,
    CONSTRAINT catalog_prints_oracle_card_id_fkey
        FOREIGN KEY (oracle_card_id)
        REFERENCES public.catalog_oracle_cards(id)
        ON DELETE CASCADE
);

CREATE INDEX catalog_oracle_cards_game_provider_name_index
    ON public.catalog_oracle_cards (game, provider, name);

CREATE INDEX catalog_oracle_cards_search_text_trgm_index
    ON public.catalog_oracle_cards USING gin (search_text gin_trgm_ops);

INSERT INTO public.catalog_imports
    (id, game, provider, dataset_type, status, set_count, finished_at, inserted_at)
VALUES
    ('10000000-0000-0000-0000-000000000001', 'mtg', 'scryfall', 'default_cards', 'completed', 99,
        TIMESTAMP '2026-01-01 00:00:00', TIMESTAMP '2026-01-01 00:00:00'),
    ('10000000-0000-0000-0000-000000000002', 'mtg', 'scryfall', 'default_cards', 'completed',
        :latest_set_count,
        TIMESTAMP '2026-02-01 00:00:00', TIMESTAMP '2026-02-01 00:00:00'),
    ('10000000-0000-0000-0000-000000000003', 'mtg', 'other', 'default_cards', 'completed', 99,
        TIMESTAMP '2026-03-01 00:00:00', TIMESTAMP '2026-03-01 00:00:00');

INSERT INTO public.catalog_oracle_cards
    (id, game, provider, name, face_names, search_text, featured_print_id)
VALUES
    ('20000000-0000-0000-0000-000000000001', 'mtg', 'scryfall', 'Alpha Card',
        ARRAY['Alpha Card']::character varying(255)[], 'alpha card',
        '30000000-0000-0000-0000-000000000001'),
    ('20000000-0000-0000-0000-000000000002', 'mtg', 'scryfall', 'Alpha Card',
        ARRAY['Alpha Card']::character varying(255)[], 'alpha card', NULL),
    ('20000000-0000-0000-0000-000000000003', 'mtg', 'scryfall', 'Fire // Ice',
        ARRAY['Fire', 'Ice']::character varying(255)[], 'fire ice', NULL),
    ('20000000-0000-0000-0000-000000000004', 'mtg', 'scryfall', 'Percent % Mage',
        ARRAY['Percent % Mage']::character varying(255)[], 'percent % mage', NULL),
    ('20000000-0000-0000-0000-000000000005', 'mtg', 'scryfall', 'Under_score Adept',
        ARRAY['Under_score Adept']::character varying(255)[], 'under_score adept', NULL),
    ('20000000-0000-0000-0000-000000000006', 'mtg', 'scryfall', E'Back\\slash Familiar',
        ARRAY[E'Back\\slash Familiar']::character varying(255)[], E'back\\slash familiar', NULL),
    ('20000000-0000-0000-0000-000000000007', 'mtg', 'scryfall', 'Mismatched Feature',
        ARRAY['Mismatched Feature']::character varying(255)[], 'mismatched feature',
        '30000000-0000-0000-0000-000000000001');

INSERT INTO public.catalog_oracle_cards
    (id, game, provider, name, face_names, search_text, featured_print_id)
SELECT
    ('40000000-0000-0000-0000-' || lpad(n::text, 12, '0'))::uuid,
    'mtg',
    'scryfall',
    'Paged Card ' || lpad(n::text, 2, '0'),
    ARRAY['Paged Card ' || lpad(n::text, 2, '0')]::character varying(255)[],
    'paged card ' || lpad(n::text, 2, '0'),
    NULL
FROM generate_series(1, 22) AS n;

INSERT INTO public.catalog_oracle_cards
    (id, game, provider, name, face_names, search_text, featured_print_id)
VALUES
    ('50000000-0000-0000-0000-000000000001',
     'other-game', 'other-provider', 'Cross Source Sentinel',
     ARRAY['Cross Source Sentinel']::character varying(255)[],
     'cross source sentinel', NULL);

INSERT INTO public.catalog_prints
    (id, oracle_card_id, set_code, set_name, collector_number, released_at, image_uri, scryfall_uri)
VALUES
    ('30000000-0000-0000-0000-000000000001',
     '20000000-0000-0000-0000-000000000001',
     'tst', 'Test Set', '1', DATE '2026-01-15',
     'https://example.invalid/alpha.jpg', 'https://example.invalid/cards/alpha');

RESET ROLE;

REVOKE CREATE ON SCHEMA public FROM PUBLIC;
REVOKE ALL ON ALL TABLES IN SCHEMA public FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO legacy_reader;
GRANT SELECT ON TABLE public.catalog_imports TO legacy_reader;
GRANT SELECT ON TABLE public.catalog_oracle_cards TO legacy_reader;
GRANT SELECT ON TABLE public.catalog_prints TO legacy_reader;
