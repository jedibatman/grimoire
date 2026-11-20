-- The complete public schema that Phoenix's own migrations (src/priv/repo/migrations, through
-- 20260602170000) produce on PostgreSQL 16.14, captured from a disposable cluster where
-- `mix ecto.migrate` (MIX_ENV=dev, DATABASE_URL pointing at the database) ran as a
-- non-superuser role that owns the database, followed by the Ecto ledger rows that run wrote.
--
-- Regenerate it the same way: create a NOSUPERUSER login role and a database it owns on a
-- postgres:16.14-alpine cluster, run `mix ecto.migrate` as that role, then
--   pg_dump --schema-only --no-owner --no-privileges --no-comments <database>
--   pg_dump --data-only --inserts --table=public.schema_migrations <database>
-- drop the dump's psql meta-commands (\restrict and \unrestrict), and append the INSERTs.
-- Then restore users_product_tier_must_be_known to the migration's own `product_tier IN (...)`
-- text: PostgreSQL stores a reloaded dump of that IN list in a different form, which the adopted
-- identity shape (LegacyIdentityShape.v1.json, taken from the migrated database itself) refuses.
--
-- Plain DDL and data only: the loader runs it as the target migration role, so that role owns
-- every object, as it would own the canonical tables at cutover. The integration tests use it as
-- the Phoenix-migrated database the catalog shape step upgrades.
--
-- Coupling: an adoption run checks this file's identity tables (users and external_identities,
-- with the citext type of their email columns) against LegacyIdentityShape.v1.json before the
-- catalog step runs, so they must match that manifest exactly; regenerate the two together. The
-- catalog comparison also reuses the LegacyIdentity projection types (LegacyIdentityShapeProjection
-- and the LegacyIdentityShapeSnapshot canonical lines), so a change to those types changes how this
-- file's catalog tables compare with CatalogShape.v3.json.

--
-- PostgreSQL database dump
--


-- Dumped from database version 16.14
-- Dumped by pg_dump version 16.14

SET statement_timeout = 0;
SET lock_timeout = 0;
SET idle_in_transaction_session_timeout = 0;
SET client_encoding = 'UTF8';
SET standard_conforming_strings = on;
SELECT pg_catalog.set_config('search_path', '', false);
SET check_function_bodies = false;
SET xmloption = content;
SET client_min_messages = warning;
SET row_security = off;

--
-- Name: citext; Type: EXTENSION; Schema: -; Owner: -
--

CREATE EXTENSION IF NOT EXISTS citext WITH SCHEMA public;


--
-- Name: fuzzystrmatch; Type: EXTENSION; Schema: -; Owner: -
--

CREATE EXTENSION IF NOT EXISTS fuzzystrmatch WITH SCHEMA public;


--
-- Name: pg_trgm; Type: EXTENSION; Schema: -; Owner: -
--

CREATE EXTENSION IF NOT EXISTS pg_trgm WITH SCHEMA public;


--
-- Name: pgcrypto; Type: EXTENSION; Schema: -; Owner: -
--

CREATE EXTENSION IF NOT EXISTS pgcrypto WITH SCHEMA public;


--
-- Name: oban_job_state; Type: TYPE; Schema: public; Owner: -
--

CREATE TYPE public.oban_job_state AS ENUM (
    'available',
    'suspended',
    'scheduled',
    'executing',
    'retryable',
    'completed',
    'discarded',
    'cancelled'
);


SET default_tablespace = '';

SET default_table_access_method = heap;

--
-- Name: cards; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.cards (
    id uuid NOT NULL,
    game character varying(255) DEFAULT 'mtg'::character varying NOT NULL,
    name character varying(255) NOT NULL,
    set_code character varying(255),
    collector_number character varying(255),
    quantity integer DEFAULT 1 NOT NULL,
    condition character varying(255) DEFAULT 'near_mint'::character varying NOT NULL,
    notes character varying(255),
    user_id uuid NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL,
    catalog_print_id uuid,
    finish character varying(255) DEFAULT NULL::character varying NOT NULL
);


--
-- Name: catalog_imports; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.catalog_imports (
    id uuid NOT NULL,
    game character varying(255) NOT NULL,
    provider character varying(255) NOT NULL,
    dataset_type character varying(255) NOT NULL,
    download_uri character varying(255),
    source_updated_at timestamp(0) without time zone,
    size bigint,
    status character varying(255) NOT NULL,
    card_count integer,
    error_summary text,
    started_at timestamp(0) without time zone NOT NULL,
    finished_at timestamp(0) without time zone,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL,
    source_kind character varying(255) DEFAULT 'snapshot'::character varying NOT NULL,
    skipped_count integer DEFAULT 0 NOT NULL,
    warning_summary text,
    oracle_count integer,
    print_count integer,
    standard_family_print_count integer,
    set_count integer,
    sets_source_uri character varying(255),
    sets_updated_at timestamp(0) without time zone,
    sets_digest character varying(255),
    oban_job_id bigint,
    selection character varying(255)
);


--
-- Name: catalog_oracle_cards; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.catalog_oracle_cards (
    id uuid NOT NULL,
    game character varying(255) NOT NULL,
    provider character varying(255) NOT NULL,
    name character varying(255) NOT NULL,
    face_names character varying(255)[] DEFAULT ARRAY[]::character varying[] NOT NULL,
    search_text text NOT NULL,
    featured_print_id uuid,
    print_count integer DEFAULT 0 NOT NULL,
    standard_family_print_count integer DEFAULT 0 NOT NULL,
    payload jsonb NOT NULL,
    catalog_import_id uuid,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL
);


--
-- Name: catalog_pricing_refreshes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.catalog_pricing_refreshes (
    id uuid NOT NULL,
    game character varying(255) NOT NULL,
    provider character varying(255) NOT NULL,
    dataset_type character varying(255) NOT NULL,
    download_uri character varying(255),
    source_updated_at timestamp(0) without time zone,
    size bigint,
    status character varying(255) NOT NULL,
    matched_print_count integer,
    updated_print_count integer,
    missing_print_count integer,
    error_summary text,
    oban_job_id bigint,
    started_at timestamp(0) without time zone NOT NULL,
    finished_at timestamp(0) without time zone,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL
);


--
-- Name: catalog_prints; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.catalog_prints (
    id uuid NOT NULL,
    oracle_card_id uuid NOT NULL,
    game character varying(255) NOT NULL,
    provider character varying(255) NOT NULL,
    name character varying(255) NOT NULL,
    face_names character varying(255)[] DEFAULT ARRAY[]::character varying[] NOT NULL,
    set_code character varying(255) NOT NULL,
    set_name character varying(255) NOT NULL,
    collector_number character varying(255) NOT NULL,
    released_at date,
    set_type character varying(255),
    layout character varying(255),
    rarity character varying(255),
    scryfall_uri character varying(255),
    image_uri character varying(255),
    search_text text NOT NULL,
    is_standard_family_print boolean DEFAULT false NOT NULL,
    payload jsonb NOT NULL,
    catalog_import_id uuid,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL,
    parent_set_code character varying(255),
    icon_svg_uri character varying(255),
    standard_release_root_code character varying(255),
    is_variation boolean DEFAULT false NOT NULL,
    variation_of_print_id uuid,
    variation_root_print_id uuid,
    price_usd numeric,
    price_usd_foil numeric,
    price_usd_etched numeric,
    price_eur numeric,
    price_eur_foil numeric,
    price_tix numeric,
    is_nonfoil_available boolean DEFAULT false NOT NULL,
    is_foil_available boolean DEFAULT false NOT NULL,
    is_etched_available boolean DEFAULT false NOT NULL
);


--
-- Name: catalog_refresh_signal_evaluations; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.catalog_refresh_signal_evaluations (
    id uuid NOT NULL,
    decision character varying(255) NOT NULL,
    signal_keys character varying(255)[] DEFAULT ARRAY[]::character varying[] NOT NULL,
    reason_summary text NOT NULL,
    error_summary text,
    observed_bulk_updated_at timestamp(0) without time zone,
    observed_bulk_size bigint,
    observed_sets_updated_at timestamp(0) without time zone,
    observed_set_codes character varying(255)[] DEFAULT ARRAY[]::character varying[] NOT NULL,
    snapshot_job_id bigint,
    evaluated_at timestamp(0) without time zone NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL
);


--
-- Name: catalog_sets; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.catalog_sets (
    code character varying(255) NOT NULL,
    scryfall_id uuid NOT NULL,
    name character varying(255) NOT NULL,
    set_type character varying(255),
    released_at date,
    parent_set_code character varying(255),
    icon_svg_uri character varying(255),
    search_uri character varying(255),
    card_count integer,
    digital boolean DEFAULT false NOT NULL,
    standard_release_root_code character varying(255),
    is_mainline_standard_release boolean DEFAULT false NOT NULL,
    is_standard_release_member boolean DEFAULT false NOT NULL,
    catalog_import_id uuid,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL
);


--
-- Name: oauth_clients_scopes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.oauth_clients_scopes (
    id bigint NOT NULL,
    client_id uuid,
    scope_id uuid
);


--
-- Name: clients_scopes_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.clients_scopes_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: clients_scopes_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.clients_scopes_id_seq OWNED BY public.oauth_clients_scopes.id;


--
-- Name: collection_value_snapshot_positions; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.collection_value_snapshot_positions (
    id uuid NOT NULL,
    position_key character varying(255) NOT NULL,
    game character varying(255) NOT NULL,
    name character varying(255) NOT NULL,
    set_code character varying(255),
    collector_number character varying(255),
    catalog_print_id uuid,
    finish character varying(255) NOT NULL,
    condition character varying(255) NOT NULL,
    notes character varying(255),
    copy_count integer NOT NULL,
    valuation_status character varying(255) NOT NULL,
    unit_price_usd numeric,
    estimated_value_usd numeric,
    snapshot_id uuid NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL
);


--
-- Name: collection_value_snapshots; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.collection_value_snapshots (
    id uuid NOT NULL,
    snapshot_date date NOT NULL,
    capture_source character varying(255) DEFAULT 'system'::character varying NOT NULL,
    total_value_usd numeric DEFAULT 0 NOT NULL,
    total_copies integer DEFAULT 0 NOT NULL,
    unique_cards integer DEFAULT 0 NOT NULL,
    priced_groups integer DEFAULT 0 NOT NULL,
    missing_finish_groups integer DEFAULT 0 NOT NULL,
    missing_price_groups integer DEFAULT 0 NOT NULL,
    user_id uuid NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL
);


--
-- Name: deck_commanders; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.deck_commanders (
    id uuid NOT NULL,
    commander_designation_id uuid NOT NULL,
    role character varying(255) DEFAULT 'commander'::character varying NOT NULL,
    "position" integer NOT NULL,
    deck_id uuid NOT NULL,
    oracle_card_id uuid NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL,
    catalog_print_id uuid,
    CONSTRAINT deck_commanders_position_must_be_nonnegative CHECK (("position" >= 0)),
    CONSTRAINT deck_commanders_role_must_be_known CHECK (((role)::text = ANY ((ARRAY['commander'::character varying, 'partner'::character varying, 'background'::character varying, 'special'::character varying])::text[])))
);


--
-- Name: deck_entries; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.deck_entries (
    id uuid NOT NULL,
    section character varying(255) NOT NULL,
    quantity integer DEFAULT 1 NOT NULL,
    deck_id uuid NOT NULL,
    oracle_card_id uuid NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL,
    catalog_print_id uuid,
    CONSTRAINT deck_entries_quantity_must_be_positive CHECK ((quantity > 0)),
    CONSTRAINT deck_entries_section_must_be_known CHECK (((section)::text = ANY ((ARRAY['mainboard'::character varying, 'sideboard'::character varying, 'maybeboard'::character varying])::text[])))
);


--
-- Name: decks; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.decks (
    id uuid NOT NULL,
    name character varying(255) NOT NULL,
    format character varying(255) DEFAULT 'commander'::character varying NOT NULL,
    notes text,
    user_id uuid NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL
);


--
-- Name: external_identities; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.external_identities (
    id uuid NOT NULL,
    provider character varying(255) NOT NULL,
    issuer character varying(255) NOT NULL,
    subject character varying(255) NOT NULL,
    email public.citext,
    email_verified boolean DEFAULT false NOT NULL,
    claims jsonb DEFAULT '{}'::jsonb NOT NULL,
    last_used_at timestamp(0) without time zone NOT NULL,
    user_id uuid NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL
);


--
-- Name: mtg_banlist_entries; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.mtg_banlist_entries (
    id uuid NOT NULL,
    banlist_snapshot_id uuid NOT NULL,
    format character varying(255) NOT NULL,
    source_name text NOT NULL,
    normalized_name text NOT NULL,
    restriction_kind character varying(255) NOT NULL,
    condition_text text,
    category character varying(255),
    oracle_card_id uuid,
    resolution_status character varying(255) NOT NULL,
    resolution_notes text,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL,
    CONSTRAINT mtg_banlist_entries_resolution_status_must_be_known CHECK (((resolution_status)::text = ANY ((ARRAY['resolved'::character varying, 'category'::character varying, 'unresolved'::character varying, 'ambiguous'::character varying])::text[]))),
    CONSTRAINT mtg_banlist_entries_restriction_kind_must_be_known CHECK (((restriction_kind)::text = ANY ((ARRAY['banned'::character varying, 'restricted'::character varying, 'companion_only'::character varying, 'category'::character varying, 'unsupported_mechanic'::character varying])::text[])))
);


--
-- Name: mtg_banlist_snapshots; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.mtg_banlist_snapshots (
    id uuid NOT NULL,
    format character varying(255) NOT NULL,
    source_kind character varying(255) NOT NULL,
    source_uri text NOT NULL,
    source_version character varying(255) NOT NULL,
    source_sha256 character varying(255) NOT NULL,
    effective_date date,
    status character varying(255) NOT NULL,
    entry_count integer DEFAULT 0 NOT NULL,
    unresolved_entry_count integer DEFAULT 0 NOT NULL,
    error_summary text,
    ingested_at timestamp(0) without time zone NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL,
    CONSTRAINT mtg_banlist_snapshots_source_kind_must_be_known CHECK (((source_kind)::text = ANY ((ARRAY['url'::character varying, 'file'::character varying, 'manual'::character varying])::text[]))),
    CONSTRAINT mtg_banlist_snapshots_status_must_be_known CHECK (((status)::text = ANY ((ARRAY['started'::character varying, 'completed'::character varying, 'failed'::character varying])::text[])))
);


--
-- Name: mtg_rule_entries; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.mtg_rule_entries (
    id uuid NOT NULL,
    ruleset_id uuid NOT NULL,
    number character varying(255) NOT NULL,
    parent_number character varying(255),
    title text,
    depth integer NOT NULL,
    order_index integer NOT NULL,
    entry_digest character varying(255) NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL
);


--
-- Name: mtg_rulesets; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.mtg_rulesets (
    id uuid NOT NULL,
    rules_version character varying(255) NOT NULL,
    effective_date date,
    source_kind character varying(255) NOT NULL,
    source_uri text NOT NULL,
    source_sha256 character varying(255) NOT NULL,
    parser_version character varying(255) NOT NULL,
    status character varying(255) NOT NULL,
    rule_count integer DEFAULT 0 NOT NULL,
    heading_count integer DEFAULT 0 NOT NULL,
    error_summary text,
    ingested_at timestamp(0) without time zone NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL,
    CONSTRAINT mtg_rulesets_source_kind_must_be_known CHECK (((source_kind)::text = ANY ((ARRAY['url'::character varying, 'file'::character varying])::text[]))),
    CONSTRAINT mtg_rulesets_status_must_be_known CHECK (((status)::text = ANY ((ARRAY['started'::character varying, 'completed'::character varying, 'failed'::character varying])::text[])))
);


--
-- Name: oauth_clients; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.oauth_clients (
    id uuid NOT NULL,
    name character varying(255) DEFAULT ''::character varying NOT NULL,
    secret character varying(255) NOT NULL,
    redirect_uris character varying(255)[] DEFAULT ARRAY[]::character varying[] NOT NULL,
    scope character varying(255),
    authorize_scope boolean DEFAULT false NOT NULL,
    supported_grant_types character varying(255)[] DEFAULT ARRAY['client_credentials'::text, 'password'::text, 'authorization_code'::text, 'refresh_token'::text, 'implicit'::text, 'revoke'::text, 'introspect'::text] NOT NULL,
    authorization_code_ttl integer NOT NULL,
    access_token_ttl integer NOT NULL,
    pkce boolean DEFAULT false NOT NULL,
    public_key text,
    private_key text NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL,
    id_token_ttl integer DEFAULT 3600,
    public_refresh_token boolean DEFAULT false NOT NULL,
    refresh_token_ttl integer DEFAULT 2592000 NOT NULL,
    public_revoke boolean DEFAULT false NOT NULL,
    id_token_signature_alg character varying(255) DEFAULT 'RS512'::character varying,
    confidential boolean DEFAULT false NOT NULL,
    jwt_public_key text,
    token_endpoint_auth_methods character varying(255)[] DEFAULT ARRAY['client_secret_basic'::character varying, 'client_secret_post'::character varying] NOT NULL,
    token_endpoint_jwt_auth_alg character varying(255) DEFAULT 'HS256'::character varying NOT NULL,
    userinfo_signed_response_alg character varying(255),
    jwks_uri character varying(255),
    id_token_kid character varying(255),
    metadata jsonb DEFAULT '{}'::jsonb NOT NULL,
    logo_uri character varying(255)
);


--
-- Name: oauth_scopes; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.oauth_scopes (
    id uuid NOT NULL,
    label character varying(255),
    name character varying(255) DEFAULT ''::character varying,
    public boolean DEFAULT false NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL
);


--
-- Name: oauth_tokens; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.oauth_tokens (
    id uuid NOT NULL,
    type character varying(255),
    value character varying(255),
    refresh_token character varying(255),
    expires_at integer,
    redirect_uri character varying(255),
    state character varying(255),
    scope character varying(255) DEFAULT ''::character varying,
    revoked_at timestamp without time zone,
    code_challenge_hash character varying(255),
    code_challenge_method character varying(255),
    client_id uuid,
    sub character varying(255),
    inserted_at timestamp without time zone NOT NULL,
    updated_at timestamp without time zone NOT NULL,
    nonce character varying(255),
    previous_token character varying(255),
    refresh_token_revoked_at timestamp without time zone,
    previous_code character varying(255)
);


--
-- Name: oban_jobs; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.oban_jobs (
    id bigint NOT NULL,
    state public.oban_job_state DEFAULT 'available'::public.oban_job_state NOT NULL,
    queue text DEFAULT 'default'::text NOT NULL,
    worker text NOT NULL,
    args jsonb DEFAULT '{}'::jsonb NOT NULL,
    errors jsonb[] DEFAULT ARRAY[]::jsonb[] NOT NULL,
    attempt integer DEFAULT 0 NOT NULL,
    max_attempts integer DEFAULT 20 NOT NULL,
    inserted_at timestamp without time zone DEFAULT timezone('UTC'::text, now()) NOT NULL,
    scheduled_at timestamp without time zone DEFAULT timezone('UTC'::text, now()) NOT NULL,
    attempted_at timestamp without time zone,
    completed_at timestamp without time zone,
    attempted_by text[],
    discarded_at timestamp without time zone,
    priority integer DEFAULT 0 NOT NULL,
    tags text[] DEFAULT ARRAY[]::text[],
    meta jsonb DEFAULT '{}'::jsonb,
    cancelled_at timestamp without time zone,
    CONSTRAINT attempt_range CHECK (((attempt >= 0) AND (attempt <= max_attempts))),
    CONSTRAINT positive_max_attempts CHECK ((max_attempts > 0)),
    CONSTRAINT queue_length CHECK (((char_length(queue) > 0) AND (char_length(queue) < 128))),
    CONSTRAINT worker_length CHECK (((char_length(worker) > 0) AND (char_length(worker) < 128)))
);


--
-- Name: oban_jobs_id_seq; Type: SEQUENCE; Schema: public; Owner: -
--

CREATE SEQUENCE public.oban_jobs_id_seq
    START WITH 1
    INCREMENT BY 1
    NO MINVALUE
    NO MAXVALUE
    CACHE 1;


--
-- Name: oban_jobs_id_seq; Type: SEQUENCE OWNED BY; Schema: public; Owner: -
--

ALTER SEQUENCE public.oban_jobs_id_seq OWNED BY public.oban_jobs.id;


--
-- Name: oban_peers; Type: TABLE; Schema: public; Owner: -
--

CREATE UNLOGGED TABLE public.oban_peers (
    name text NOT NULL,
    node text NOT NULL,
    started_at timestamp without time zone NOT NULL,
    expires_at timestamp without time zone NOT NULL
);


--
-- Name: product_events; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.product_events (
    id uuid NOT NULL,
    event_name character varying(255) NOT NULL,
    surface character varying(255) NOT NULL,
    device_class character varying(255) DEFAULT 'unknown'::character varying NOT NULL,
    acquisition_context character varying(255),
    value_intent character varying(255),
    metadata jsonb DEFAULT '{}'::jsonb NOT NULL,
    user_id uuid NOT NULL,
    inserted_at timestamp(0) without time zone NOT NULL
);


--
-- Name: schema_migrations; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.schema_migrations (
    version bigint NOT NULL,
    inserted_at timestamp(0) without time zone
);


--
-- Name: users; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.users (
    id uuid NOT NULL,
    email public.citext NOT NULL,
    hashed_password character varying(255),
    confirmed_at timestamp(0) without time zone,
    inserted_at timestamp(0) without time zone NOT NULL,
    updated_at timestamp(0) without time zone NOT NULL,
    last_login_at timestamp(0) without time zone,
    is_admin boolean DEFAULT false NOT NULL,
    preferred_locale character varying(255),
    analytics_access boolean DEFAULT false NOT NULL,
    product_tier character varying(255) DEFAULT 'free'::character varying NOT NULL,
    CONSTRAINT users_product_tier_must_be_known CHECK (product_tier IN ('free', 'premium'))
);


--
-- Name: users_tokens; Type: TABLE; Schema: public; Owner: -
--

CREATE TABLE public.users_tokens (
    id uuid NOT NULL,
    user_id uuid NOT NULL,
    token bytea NOT NULL,
    context character varying(255) NOT NULL,
    sent_to character varying(255),
    authenticated_at timestamp(0) without time zone,
    inserted_at timestamp(0) without time zone NOT NULL
);


--
-- Name: oauth_clients_scopes id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_clients_scopes ALTER COLUMN id SET DEFAULT nextval('public.clients_scopes_id_seq'::regclass);


--
-- Name: oban_jobs id; Type: DEFAULT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oban_jobs ALTER COLUMN id SET DEFAULT nextval('public.oban_jobs_id_seq'::regclass);


--
-- Name: cards cards_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.cards
    ADD CONSTRAINT cards_pkey PRIMARY KEY (id);


--
-- Name: catalog_imports catalog_imports_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_imports
    ADD CONSTRAINT catalog_imports_pkey PRIMARY KEY (id);


--
-- Name: catalog_oracle_cards catalog_oracle_cards_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_oracle_cards
    ADD CONSTRAINT catalog_oracle_cards_pkey PRIMARY KEY (id);


--
-- Name: catalog_pricing_refreshes catalog_pricing_refreshes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_pricing_refreshes
    ADD CONSTRAINT catalog_pricing_refreshes_pkey PRIMARY KEY (id);


--
-- Name: catalog_prints catalog_prints_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_prints
    ADD CONSTRAINT catalog_prints_pkey PRIMARY KEY (id);


--
-- Name: catalog_refresh_signal_evaluations catalog_refresh_signal_evaluations_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_refresh_signal_evaluations
    ADD CONSTRAINT catalog_refresh_signal_evaluations_pkey PRIMARY KEY (id);


--
-- Name: catalog_sets catalog_sets_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_sets
    ADD CONSTRAINT catalog_sets_pkey PRIMARY KEY (code);


--
-- Name: oauth_clients clients_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_clients
    ADD CONSTRAINT clients_pkey PRIMARY KEY (id);


--
-- Name: oauth_clients_scopes clients_scopes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_clients_scopes
    ADD CONSTRAINT clients_scopes_pkey PRIMARY KEY (id);


--
-- Name: collection_value_snapshot_positions collection_value_snapshot_positions_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.collection_value_snapshot_positions
    ADD CONSTRAINT collection_value_snapshot_positions_pkey PRIMARY KEY (id);


--
-- Name: collection_value_snapshots collection_value_snapshots_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.collection_value_snapshots
    ADD CONSTRAINT collection_value_snapshots_pkey PRIMARY KEY (id);


--
-- Name: deck_commanders deck_commanders_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.deck_commanders
    ADD CONSTRAINT deck_commanders_pkey PRIMARY KEY (id);


--
-- Name: deck_entries deck_entries_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.deck_entries
    ADD CONSTRAINT deck_entries_pkey PRIMARY KEY (id);


--
-- Name: decks decks_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decks
    ADD CONSTRAINT decks_pkey PRIMARY KEY (id);


--
-- Name: external_identities external_identities_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.external_identities
    ADD CONSTRAINT external_identities_pkey PRIMARY KEY (id);


--
-- Name: mtg_banlist_entries mtg_banlist_entries_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mtg_banlist_entries
    ADD CONSTRAINT mtg_banlist_entries_pkey PRIMARY KEY (id);


--
-- Name: mtg_banlist_snapshots mtg_banlist_snapshots_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mtg_banlist_snapshots
    ADD CONSTRAINT mtg_banlist_snapshots_pkey PRIMARY KEY (id);


--
-- Name: mtg_rule_entries mtg_rule_entries_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mtg_rule_entries
    ADD CONSTRAINT mtg_rule_entries_pkey PRIMARY KEY (id);


--
-- Name: mtg_rulesets mtg_rulesets_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mtg_rulesets
    ADD CONSTRAINT mtg_rulesets_pkey PRIMARY KEY (id);


--
-- Name: oban_jobs non_negative_priority; Type: CHECK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE public.oban_jobs
    ADD CONSTRAINT non_negative_priority CHECK ((priority >= 0)) NOT VALID;


--
-- Name: oban_jobs oban_jobs_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oban_jobs
    ADD CONSTRAINT oban_jobs_pkey PRIMARY KEY (id);


--
-- Name: oban_peers oban_peers_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oban_peers
    ADD CONSTRAINT oban_peers_pkey PRIMARY KEY (name);


--
-- Name: product_events product_events_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.product_events
    ADD CONSTRAINT product_events_pkey PRIMARY KEY (id);


--
-- Name: schema_migrations schema_migrations_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.schema_migrations
    ADD CONSTRAINT schema_migrations_pkey PRIMARY KEY (version);


--
-- Name: oauth_scopes scopes_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_scopes
    ADD CONSTRAINT scopes_pkey PRIMARY KEY (id);


--
-- Name: oauth_tokens tokens_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_tokens
    ADD CONSTRAINT tokens_pkey PRIMARY KEY (id);


--
-- Name: users users_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.users
    ADD CONSTRAINT users_pkey PRIMARY KEY (id);


--
-- Name: users_tokens users_tokens_pkey; Type: CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.users_tokens
    ADD CONSTRAINT users_tokens_pkey PRIMARY KEY (id);


--
-- Name: cards_catalog_print_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX cards_catalog_print_id_index ON public.cards USING btree (catalog_print_id);


--
-- Name: cards_user_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX cards_user_id_index ON public.cards USING btree (user_id);


--
-- Name: cards_user_id_name_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX cards_user_id_name_index ON public.cards USING btree (user_id, name);


--
-- Name: catalog_imports_game_provider_dataset_type_status_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_imports_game_provider_dataset_type_status_index ON public.catalog_imports USING btree (game, provider, dataset_type, status);


--
-- Name: catalog_imports_oban_job_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_imports_oban_job_id_index ON public.catalog_imports USING btree (oban_job_id);


--
-- Name: catalog_imports_selection_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_imports_selection_index ON public.catalog_imports USING btree (selection);


--
-- Name: catalog_imports_source_kind_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_imports_source_kind_index ON public.catalog_imports USING btree (source_kind);


--
-- Name: catalog_imports_started_at_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_imports_started_at_index ON public.catalog_imports USING btree (started_at);


--
-- Name: catalog_oracle_cards_catalog_import_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_oracle_cards_catalog_import_id_index ON public.catalog_oracle_cards USING btree (catalog_import_id);


--
-- Name: catalog_oracle_cards_game_provider_name_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_oracle_cards_game_provider_name_index ON public.catalog_oracle_cards USING btree (game, provider, name);


--
-- Name: catalog_oracle_cards_search_text_trgm_idx; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_oracle_cards_search_text_trgm_idx ON public.catalog_oracle_cards USING gin (search_text public.gin_trgm_ops);


--
-- Name: catalog_pricing_refreshes_game_provider_dataset_type_status_ind; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_pricing_refreshes_game_provider_dataset_type_status_ind ON public.catalog_pricing_refreshes USING btree (game, provider, dataset_type, status);


--
-- Name: catalog_pricing_refreshes_oban_job_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_pricing_refreshes_oban_job_id_index ON public.catalog_pricing_refreshes USING btree (oban_job_id);


--
-- Name: catalog_pricing_refreshes_started_at_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_pricing_refreshes_started_at_index ON public.catalog_pricing_refreshes USING btree (started_at);


--
-- Name: catalog_prints_catalog_import_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_prints_catalog_import_id_index ON public.catalog_prints USING btree (catalog_import_id);


--
-- Name: catalog_prints_game_provider_oracle_card_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_prints_game_provider_oracle_card_id_index ON public.catalog_prints USING btree (game, provider, oracle_card_id);


--
-- Name: catalog_prints_game_provider_set_code_collector_number_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_prints_game_provider_set_code_collector_number_index ON public.catalog_prints USING btree (game, provider, set_code, collector_number);


--
-- Name: catalog_prints_oracle_card_id_is_standard_family_print_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_prints_oracle_card_id_is_standard_family_print_index ON public.catalog_prints USING btree (oracle_card_id, is_standard_family_print);


--
-- Name: catalog_prints_oracle_card_id_variation_root_print_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_prints_oracle_card_id_variation_root_print_id_index ON public.catalog_prints USING btree (oracle_card_id, variation_root_print_id);


--
-- Name: catalog_prints_parent_set_code_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_prints_parent_set_code_index ON public.catalog_prints USING btree (parent_set_code);


--
-- Name: catalog_prints_standard_release_root_code_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_prints_standard_release_root_code_index ON public.catalog_prints USING btree (standard_release_root_code);


--
-- Name: catalog_prints_variation_of_print_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_prints_variation_of_print_id_index ON public.catalog_prints USING btree (variation_of_print_id);


--
-- Name: catalog_prints_variation_root_print_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_prints_variation_root_print_id_index ON public.catalog_prints USING btree (variation_root_print_id);


--
-- Name: catalog_refresh_signal_evaluations_decision_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_refresh_signal_evaluations_decision_index ON public.catalog_refresh_signal_evaluations USING btree (decision);


--
-- Name: catalog_refresh_signal_evaluations_evaluated_at_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_refresh_signal_evaluations_evaluated_at_index ON public.catalog_refresh_signal_evaluations USING btree (evaluated_at);


--
-- Name: catalog_refresh_signal_evaluations_snapshot_job_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_refresh_signal_evaluations_snapshot_job_id_index ON public.catalog_refresh_signal_evaluations USING btree (snapshot_job_id);


--
-- Name: catalog_sets_catalog_import_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_sets_catalog_import_id_index ON public.catalog_sets USING btree (catalog_import_id);


--
-- Name: catalog_sets_is_mainline_standard_release_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_sets_is_mainline_standard_release_index ON public.catalog_sets USING btree (is_mainline_standard_release);


--
-- Name: catalog_sets_is_standard_release_member_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_sets_is_standard_release_member_index ON public.catalog_sets USING btree (is_standard_release_member);


--
-- Name: catalog_sets_parent_set_code_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_sets_parent_set_code_index ON public.catalog_sets USING btree (parent_set_code);


--
-- Name: catalog_sets_standard_release_root_code_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX catalog_sets_standard_release_root_code_index ON public.catalog_sets USING btree (standard_release_root_code);


--
-- Name: collection_value_snapshot_positions_snapshot_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX collection_value_snapshot_positions_snapshot_id_index ON public.collection_value_snapshot_positions USING btree (snapshot_id);


--
-- Name: collection_value_snapshot_positions_snapshot_id_position_key_in; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX collection_value_snapshot_positions_snapshot_id_position_key_in ON public.collection_value_snapshot_positions USING btree (snapshot_id, position_key);


--
-- Name: collection_value_snapshots_snapshot_date_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX collection_value_snapshots_snapshot_date_index ON public.collection_value_snapshots USING btree (snapshot_date);


--
-- Name: collection_value_snapshots_user_id_snapshot_date_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX collection_value_snapshots_user_id_snapshot_date_index ON public.collection_value_snapshots USING btree (user_id, snapshot_date);


--
-- Name: deck_commanders_catalog_print_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX deck_commanders_catalog_print_id_index ON public.deck_commanders USING btree (catalog_print_id);


--
-- Name: deck_commanders_commander_designation_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX deck_commanders_commander_designation_id_index ON public.deck_commanders USING btree (commander_designation_id);


--
-- Name: deck_commanders_deck_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX deck_commanders_deck_id_index ON public.deck_commanders USING btree (deck_id);


--
-- Name: deck_commanders_deck_id_oracle_card_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX deck_commanders_deck_id_oracle_card_id_index ON public.deck_commanders USING btree (deck_id, oracle_card_id);


--
-- Name: deck_commanders_deck_id_position_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX deck_commanders_deck_id_position_index ON public.deck_commanders USING btree (deck_id, "position");


--
-- Name: deck_commanders_oracle_card_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX deck_commanders_oracle_card_id_index ON public.deck_commanders USING btree (oracle_card_id);


--
-- Name: deck_entries_catalog_print_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX deck_entries_catalog_print_id_index ON public.deck_entries USING btree (catalog_print_id);


--
-- Name: deck_entries_deck_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX deck_entries_deck_id_index ON public.deck_entries USING btree (deck_id);


--
-- Name: deck_entries_deck_id_section_oracle_card_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX deck_entries_deck_id_section_oracle_card_id_index ON public.deck_entries USING btree (deck_id, section, oracle_card_id) WHERE (catalog_print_id IS NULL);


--
-- Name: deck_entries_exact_print_unique_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX deck_entries_exact_print_unique_index ON public.deck_entries USING btree (deck_id, section, oracle_card_id, catalog_print_id) WHERE (catalog_print_id IS NOT NULL);


--
-- Name: deck_entries_oracle_card_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX deck_entries_oracle_card_id_index ON public.deck_entries USING btree (oracle_card_id);


--
-- Name: decks_user_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX decks_user_id_index ON public.decks USING btree (user_id);


--
-- Name: decks_user_id_name_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX decks_user_id_name_index ON public.decks USING btree (user_id, name);


--
-- Name: decks_user_id_updated_at_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX decks_user_id_updated_at_index ON public.decks USING btree (user_id, updated_at);


--
-- Name: external_identities_issuer_subject_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX external_identities_issuer_subject_index ON public.external_identities USING btree (issuer, subject);


--
-- Name: external_identities_user_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX external_identities_user_id_index ON public.external_identities USING btree (user_id);


--
-- Name: external_identities_user_id_provider_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX external_identities_user_id_provider_index ON public.external_identities USING btree (user_id, provider);


--
-- Name: mtg_banlist_entries_banlist_snapshot_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX mtg_banlist_entries_banlist_snapshot_id_index ON public.mtg_banlist_entries USING btree (banlist_snapshot_id);


--
-- Name: mtg_banlist_entries_format_normalized_name_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX mtg_banlist_entries_format_normalized_name_index ON public.mtg_banlist_entries USING btree (format, normalized_name);


--
-- Name: mtg_banlist_entries_oracle_card_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX mtg_banlist_entries_oracle_card_id_index ON public.mtg_banlist_entries USING btree (oracle_card_id);


--
-- Name: mtg_banlist_entries_resolution_status_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX mtg_banlist_entries_resolution_status_index ON public.mtg_banlist_entries USING btree (resolution_status);


--
-- Name: mtg_banlist_snapshots_format_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX mtg_banlist_snapshots_format_index ON public.mtg_banlist_snapshots USING btree (format);


--
-- Name: mtg_banlist_snapshots_format_source_sha256_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX mtg_banlist_snapshots_format_source_sha256_index ON public.mtg_banlist_snapshots USING btree (format, source_sha256);


--
-- Name: mtg_banlist_snapshots_status_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX mtg_banlist_snapshots_status_index ON public.mtg_banlist_snapshots USING btree (status);


--
-- Name: mtg_rule_entries_number_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX mtg_rule_entries_number_index ON public.mtg_rule_entries USING btree (number);


--
-- Name: mtg_rule_entries_ruleset_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX mtg_rule_entries_ruleset_id_index ON public.mtg_rule_entries USING btree (ruleset_id);


--
-- Name: mtg_rule_entries_ruleset_id_number_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX mtg_rule_entries_ruleset_id_number_index ON public.mtg_rule_entries USING btree (ruleset_id, number);


--
-- Name: mtg_rulesets_rules_version_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX mtg_rulesets_rules_version_index ON public.mtg_rulesets USING btree (rules_version);


--
-- Name: mtg_rulesets_source_sha256_parser_version_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX mtg_rulesets_source_sha256_parser_version_index ON public.mtg_rulesets USING btree (source_sha256, parser_version);


--
-- Name: mtg_rulesets_status_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX mtg_rulesets_status_index ON public.mtg_rulesets USING btree (status);


--
-- Name: oauth_clients_id_secret_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX oauth_clients_id_secret_index ON public.oauth_clients USING btree (id, secret);


--
-- Name: oauth_scopes_name_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX oauth_scopes_name_index ON public.oauth_scopes USING btree (name);


--
-- Name: oauth_tokens_client_id_refresh_token_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX oauth_tokens_client_id_refresh_token_index ON public.oauth_tokens USING btree (client_id, refresh_token);


--
-- Name: oauth_tokens_client_id_value_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX oauth_tokens_client_id_value_index ON public.oauth_tokens USING btree (client_id, value);


--
-- Name: oauth_tokens_value_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX oauth_tokens_value_index ON public.oauth_tokens USING btree (value);


--
-- Name: oban_jobs_args_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX oban_jobs_args_index ON public.oban_jobs USING gin (args);


--
-- Name: oban_jobs_meta_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX oban_jobs_meta_index ON public.oban_jobs USING gin (meta);


--
-- Name: oban_jobs_state_queue_priority_scheduled_at_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX oban_jobs_state_queue_priority_scheduled_at_id_index ON public.oban_jobs USING btree (state, queue, priority, scheduled_at, id);


--
-- Name: product_events_event_name_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX product_events_event_name_index ON public.product_events USING btree (event_name);


--
-- Name: product_events_inserted_at_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX product_events_inserted_at_index ON public.product_events USING btree (inserted_at);


--
-- Name: product_events_surface_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX product_events_surface_index ON public.product_events USING btree (surface);


--
-- Name: product_events_user_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX product_events_user_id_index ON public.product_events USING btree (user_id);


--
-- Name: product_events_user_id_inserted_at_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX product_events_user_id_inserted_at_index ON public.product_events USING btree (user_id, inserted_at);


--
-- Name: users_email_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX users_email_index ON public.users USING btree (email);


--
-- Name: users_is_admin_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX users_is_admin_index ON public.users USING btree (is_admin);


--
-- Name: users_tokens_context_token_index; Type: INDEX; Schema: public; Owner: -
--

CREATE UNIQUE INDEX users_tokens_context_token_index ON public.users_tokens USING btree (context, token);


--
-- Name: users_tokens_user_id_index; Type: INDEX; Schema: public; Owner: -
--

CREATE INDEX users_tokens_user_id_index ON public.users_tokens USING btree (user_id);


--
-- Name: cards cards_catalog_print_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.cards
    ADD CONSTRAINT cards_catalog_print_id_fkey FOREIGN KEY (catalog_print_id) REFERENCES public.catalog_prints(id) ON DELETE SET NULL;


--
-- Name: cards cards_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.cards
    ADD CONSTRAINT cards_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: catalog_imports catalog_imports_oban_job_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_imports
    ADD CONSTRAINT catalog_imports_oban_job_id_fkey FOREIGN KEY (oban_job_id) REFERENCES public.oban_jobs(id) ON DELETE SET NULL;


--
-- Name: catalog_oracle_cards catalog_oracle_cards_catalog_import_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_oracle_cards
    ADD CONSTRAINT catalog_oracle_cards_catalog_import_id_fkey FOREIGN KEY (catalog_import_id) REFERENCES public.catalog_imports(id) ON DELETE SET NULL;


--
-- Name: catalog_pricing_refreshes catalog_pricing_refreshes_oban_job_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_pricing_refreshes
    ADD CONSTRAINT catalog_pricing_refreshes_oban_job_id_fkey FOREIGN KEY (oban_job_id) REFERENCES public.oban_jobs(id) ON DELETE SET NULL;


--
-- Name: catalog_prints catalog_prints_catalog_import_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_prints
    ADD CONSTRAINT catalog_prints_catalog_import_id_fkey FOREIGN KEY (catalog_import_id) REFERENCES public.catalog_imports(id) ON DELETE SET NULL;


--
-- Name: catalog_prints catalog_prints_oracle_card_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_prints
    ADD CONSTRAINT catalog_prints_oracle_card_id_fkey FOREIGN KEY (oracle_card_id) REFERENCES public.catalog_oracle_cards(id) ON DELETE CASCADE;


--
-- Name: catalog_refresh_signal_evaluations catalog_refresh_signal_evaluations_snapshot_job_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_refresh_signal_evaluations
    ADD CONSTRAINT catalog_refresh_signal_evaluations_snapshot_job_id_fkey FOREIGN KEY (snapshot_job_id) REFERENCES public.oban_jobs(id) ON DELETE SET NULL;


--
-- Name: catalog_sets catalog_sets_catalog_import_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.catalog_sets
    ADD CONSTRAINT catalog_sets_catalog_import_id_fkey FOREIGN KEY (catalog_import_id) REFERENCES public.catalog_imports(id) ON DELETE SET NULL;


--
-- Name: collection_value_snapshot_positions collection_value_snapshot_positions_snapshot_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.collection_value_snapshot_positions
    ADD CONSTRAINT collection_value_snapshot_positions_snapshot_id_fkey FOREIGN KEY (snapshot_id) REFERENCES public.collection_value_snapshots(id) ON DELETE CASCADE;


--
-- Name: collection_value_snapshots collection_value_snapshots_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.collection_value_snapshots
    ADD CONSTRAINT collection_value_snapshots_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: deck_commanders deck_commanders_catalog_print_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.deck_commanders
    ADD CONSTRAINT deck_commanders_catalog_print_id_fkey FOREIGN KEY (catalog_print_id) REFERENCES public.catalog_prints(id) ON DELETE SET NULL;


--
-- Name: deck_commanders deck_commanders_deck_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.deck_commanders
    ADD CONSTRAINT deck_commanders_deck_id_fkey FOREIGN KEY (deck_id) REFERENCES public.decks(id) ON DELETE CASCADE;


--
-- Name: deck_commanders deck_commanders_oracle_card_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.deck_commanders
    ADD CONSTRAINT deck_commanders_oracle_card_id_fkey FOREIGN KEY (oracle_card_id) REFERENCES public.catalog_oracle_cards(id) ON DELETE CASCADE;


--
-- Name: deck_entries deck_entries_catalog_print_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.deck_entries
    ADD CONSTRAINT deck_entries_catalog_print_id_fkey FOREIGN KEY (catalog_print_id) REFERENCES public.catalog_prints(id) ON DELETE SET NULL;


--
-- Name: deck_entries deck_entries_deck_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.deck_entries
    ADD CONSTRAINT deck_entries_deck_id_fkey FOREIGN KEY (deck_id) REFERENCES public.decks(id) ON DELETE CASCADE;


--
-- Name: deck_entries deck_entries_oracle_card_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.deck_entries
    ADD CONSTRAINT deck_entries_oracle_card_id_fkey FOREIGN KEY (oracle_card_id) REFERENCES public.catalog_oracle_cards(id) ON DELETE CASCADE;


--
-- Name: decks decks_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.decks
    ADD CONSTRAINT decks_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: external_identities external_identities_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.external_identities
    ADD CONSTRAINT external_identities_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: mtg_banlist_entries mtg_banlist_entries_banlist_snapshot_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mtg_banlist_entries
    ADD CONSTRAINT mtg_banlist_entries_banlist_snapshot_id_fkey FOREIGN KEY (banlist_snapshot_id) REFERENCES public.mtg_banlist_snapshots(id) ON DELETE CASCADE;


--
-- Name: mtg_banlist_entries mtg_banlist_entries_oracle_card_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mtg_banlist_entries
    ADD CONSTRAINT mtg_banlist_entries_oracle_card_id_fkey FOREIGN KEY (oracle_card_id) REFERENCES public.catalog_oracle_cards(id) ON DELETE SET NULL;


--
-- Name: mtg_rule_entries mtg_rule_entries_ruleset_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.mtg_rule_entries
    ADD CONSTRAINT mtg_rule_entries_ruleset_id_fkey FOREIGN KEY (ruleset_id) REFERENCES public.mtg_rulesets(id) ON DELETE CASCADE;


--
-- Name: oauth_clients_scopes oauth_clients_scopes_client_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_clients_scopes
    ADD CONSTRAINT oauth_clients_scopes_client_id_fkey FOREIGN KEY (client_id) REFERENCES public.oauth_clients(id) ON DELETE CASCADE;


--
-- Name: oauth_clients_scopes oauth_clients_scopes_scope_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_clients_scopes
    ADD CONSTRAINT oauth_clients_scopes_scope_id_fkey FOREIGN KEY (scope_id) REFERENCES public.oauth_scopes(id) ON DELETE CASCADE;


--
-- Name: oauth_tokens oauth_tokens_client_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.oauth_tokens
    ADD CONSTRAINT oauth_tokens_client_id_fkey FOREIGN KEY (client_id) REFERENCES public.oauth_clients(id) ON DELETE SET NULL;


--
-- Name: product_events product_events_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.product_events
    ADD CONSTRAINT product_events_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- Name: users_tokens users_tokens_user_id_fkey; Type: FK CONSTRAINT; Schema: public; Owner: -
--

ALTER TABLE ONLY public.users_tokens
    ADD CONSTRAINT users_tokens_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;


--
-- PostgreSQL database dump complete
--



-- The Ecto ledger.

INSERT INTO public.schema_migrations VALUES (20260325211806, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212055, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212056, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212057, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212058, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212059, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212100, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212101, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212102, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212103, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212104, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212105, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212106, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212107, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212108, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212109, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212237, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212238, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260325212239, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260326000100, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260326170000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260326200000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260326211500, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260326230000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260326234500, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260330103000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260330200000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260331090000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260331193000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260401000000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260401001000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260401002000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260401003000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260402083000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260402083500, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260402153000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260601120000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260601121000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260601122000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260601123000, '2026-11-20 16:10:51');
INSERT INTO public.schema_migrations VALUES (20260602170000, '2026-11-20 16:10:51');
