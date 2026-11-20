namespace Grimoire.Server.Features.Catalog.Internal.Persistence;

/// <summary>
/// The DDL behind the catalog shape step (design Decision 3). <see cref="ExtensionsSql"/>
/// installs the two extensions in <c>public</c> unless the database already has them.
/// <see cref="CreatePhoenixShapeSql"/> is the six tables exactly as Phoenix's own
/// migrations leave them on PostgreSQL 16, taken from a schema dump of a database
/// those migrations built, without the optional <c>oban_jobs</c> foreign keys.
/// <see cref="ObanForeignKeysSql"/> adds those three keys, and
/// <see cref="TargetAdditionsSql"/> turns the Phoenix shape into v3. The step runs each
/// inside its own transaction and verifies the result against the manifest before it
/// commits, so a created or upgraded shape matches v3 exactly or nothing changes.
/// </summary>
internal static class CatalogShapeDdl
{
    public const string ExtensionsSql = """
        CREATE EXTENSION IF NOT EXISTS pg_trgm WITH SCHEMA public;
        CREATE EXTENSION IF NOT EXISTS fuzzystrmatch WITH SCHEMA public;
        """;

    public const string CreatePhoenixShapeSql = """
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
            selection character varying(255),
            CONSTRAINT catalog_imports_pkey PRIMARY KEY (id)
        );
        CREATE INDEX catalog_imports_game_provider_dataset_type_status_index ON public.catalog_imports USING btree (game, provider, dataset_type, status);
        CREATE INDEX catalog_imports_oban_job_id_index ON public.catalog_imports USING btree (oban_job_id);
        CREATE INDEX catalog_imports_selection_index ON public.catalog_imports USING btree (selection);
        CREATE INDEX catalog_imports_source_kind_index ON public.catalog_imports USING btree (source_kind);
        CREATE INDEX catalog_imports_started_at_index ON public.catalog_imports USING btree (started_at);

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
            updated_at timestamp(0) without time zone NOT NULL,
            CONSTRAINT catalog_sets_pkey PRIMARY KEY (code),
            CONSTRAINT catalog_sets_catalog_import_id_fkey FOREIGN KEY (catalog_import_id) REFERENCES public.catalog_imports(id) ON DELETE SET NULL
        );
        CREATE INDEX catalog_sets_catalog_import_id_index ON public.catalog_sets USING btree (catalog_import_id);
        CREATE INDEX catalog_sets_is_mainline_standard_release_index ON public.catalog_sets USING btree (is_mainline_standard_release);
        CREATE INDEX catalog_sets_is_standard_release_member_index ON public.catalog_sets USING btree (is_standard_release_member);
        CREATE INDEX catalog_sets_parent_set_code_index ON public.catalog_sets USING btree (parent_set_code);
        CREATE INDEX catalog_sets_standard_release_root_code_index ON public.catalog_sets USING btree (standard_release_root_code);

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
            updated_at timestamp(0) without time zone NOT NULL,
            CONSTRAINT catalog_oracle_cards_pkey PRIMARY KEY (id),
            CONSTRAINT catalog_oracle_cards_catalog_import_id_fkey FOREIGN KEY (catalog_import_id) REFERENCES public.catalog_imports(id) ON DELETE SET NULL
        );
        CREATE INDEX catalog_oracle_cards_catalog_import_id_index ON public.catalog_oracle_cards USING btree (catalog_import_id);
        CREATE INDEX catalog_oracle_cards_game_provider_name_index ON public.catalog_oracle_cards USING btree (game, provider, name);
        CREATE INDEX catalog_oracle_cards_search_text_trgm_idx ON public.catalog_oracle_cards USING gin (search_text public.gin_trgm_ops);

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
            is_etched_available boolean DEFAULT false NOT NULL,
            CONSTRAINT catalog_prints_pkey PRIMARY KEY (id),
            CONSTRAINT catalog_prints_catalog_import_id_fkey FOREIGN KEY (catalog_import_id) REFERENCES public.catalog_imports(id) ON DELETE SET NULL,
            CONSTRAINT catalog_prints_oracle_card_id_fkey FOREIGN KEY (oracle_card_id) REFERENCES public.catalog_oracle_cards(id) ON DELETE CASCADE
        );
        CREATE INDEX catalog_prints_catalog_import_id_index ON public.catalog_prints USING btree (catalog_import_id);
        CREATE INDEX catalog_prints_game_provider_oracle_card_id_index ON public.catalog_prints USING btree (game, provider, oracle_card_id);
        CREATE INDEX catalog_prints_game_provider_set_code_collector_number_index ON public.catalog_prints USING btree (game, provider, set_code, collector_number);
        CREATE INDEX catalog_prints_oracle_card_id_is_standard_family_print_index ON public.catalog_prints USING btree (oracle_card_id, is_standard_family_print);
        CREATE INDEX catalog_prints_oracle_card_id_variation_root_print_id_index ON public.catalog_prints USING btree (oracle_card_id, variation_root_print_id);
        CREATE INDEX catalog_prints_parent_set_code_index ON public.catalog_prints USING btree (parent_set_code);
        CREATE INDEX catalog_prints_standard_release_root_code_index ON public.catalog_prints USING btree (standard_release_root_code);
        CREATE INDEX catalog_prints_variation_of_print_id_index ON public.catalog_prints USING btree (variation_of_print_id);
        CREATE INDEX catalog_prints_variation_root_print_id_index ON public.catalog_prints USING btree (variation_root_print_id);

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
            updated_at timestamp(0) without time zone NOT NULL,
            CONSTRAINT catalog_pricing_refreshes_pkey PRIMARY KEY (id)
        );
        CREATE INDEX catalog_pricing_refreshes_game_provider_dataset_type_status_ind ON public.catalog_pricing_refreshes USING btree (game, provider, dataset_type, status);
        CREATE INDEX catalog_pricing_refreshes_oban_job_id_index ON public.catalog_pricing_refreshes USING btree (oban_job_id);
        CREATE INDEX catalog_pricing_refreshes_started_at_index ON public.catalog_pricing_refreshes USING btree (started_at);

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
            updated_at timestamp(0) without time zone NOT NULL,
            CONSTRAINT catalog_refresh_signal_evaluations_pkey PRIMARY KEY (id)
        );
        CREATE INDEX catalog_refresh_signal_evaluations_decision_index ON public.catalog_refresh_signal_evaluations USING btree (decision);
        CREATE INDEX catalog_refresh_signal_evaluations_evaluated_at_index ON public.catalog_refresh_signal_evaluations USING btree (evaluated_at);
        CREATE INDEX catalog_refresh_signal_evaluations_snapshot_job_id_index ON public.catalog_refresh_signal_evaluations USING btree (snapshot_job_id);
        """;

    /// <summary>
    /// The three Phoenix audit keys to <c>public.oban_jobs</c>, added on the create path only
    /// when that table exists. Phoenix-migrated databases already carry them.
    /// </summary>
    public const string ObanForeignKeysSql = """
        ALTER TABLE public.catalog_imports
            ADD CONSTRAINT catalog_imports_oban_job_id_fkey FOREIGN KEY (oban_job_id) REFERENCES public.oban_jobs(id) ON DELETE SET NULL;
        ALTER TABLE public.catalog_pricing_refreshes
            ADD CONSTRAINT catalog_pricing_refreshes_oban_job_id_fkey FOREIGN KEY (oban_job_id) REFERENCES public.oban_jobs(id) ON DELETE SET NULL;
        ALTER TABLE public.catalog_refresh_signal_evaluations
            ADD CONSTRAINT catalog_refresh_signal_evaluations_snapshot_job_id_fkey FOREIGN KEY (snapshot_job_id) REFERENCES public.oban_jobs(id) ON DELETE SET NULL;
        """;

    /// <summary>
    /// Everything v3 adds to the Phoenix shape: the target job links to
    /// <c>grimoire_operations.jobs</c>, each with its own index. Read indexes that later
    /// evidence admits (design Decision 13) belong here too, on both paths.
    /// </summary>
    public const string TargetAdditionsSql = """
        ALTER TABLE public.catalog_imports
            ADD COLUMN target_job_id bigint,
            ADD CONSTRAINT catalog_imports_target_job_id_fkey FOREIGN KEY (target_job_id) REFERENCES grimoire_operations.jobs(id) ON DELETE SET NULL;
        CREATE INDEX catalog_imports_target_job_id_index ON public.catalog_imports USING btree (target_job_id);
        ALTER TABLE public.catalog_pricing_refreshes
            ADD COLUMN target_job_id bigint,
            ADD CONSTRAINT catalog_pricing_refreshes_target_job_id_fkey FOREIGN KEY (target_job_id) REFERENCES grimoire_operations.jobs(id) ON DELETE SET NULL;
        CREATE INDEX catalog_pricing_refreshes_target_job_id_index ON public.catalog_pricing_refreshes USING btree (target_job_id);
        ALTER TABLE public.catalog_refresh_signal_evaluations
            ADD COLUMN target_snapshot_job_id bigint,
            ADD CONSTRAINT catalog_refresh_signal_evaluations_target_snapshot_job_id_fkey FOREIGN KEY (target_snapshot_job_id) REFERENCES grimoire_operations.jobs(id) ON DELETE SET NULL;
        CREATE INDEX catalog_refresh_signal_evaluations_target_snapshot_job_id_index ON public.catalog_refresh_signal_evaluations USING btree (target_snapshot_job_id);
        """;
}
