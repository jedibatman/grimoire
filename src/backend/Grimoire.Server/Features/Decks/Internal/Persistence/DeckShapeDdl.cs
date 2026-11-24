namespace Grimoire.Server.Features.Decks.Internal.Persistence;

/// <summary>
/// The DDL behind the deck shape step: the three deck tables and the two banlist tables on
/// PostgreSQL 16. Keys are UUIDs, timestamps are <c>timestamp(0) without time zone</c> holding
/// UTC, and <c>character varying(255)</c> holds every short text. The step runs it inside its
/// own transaction and verifies the result against <c>DeckShape.v1.json</c> before it commits.
/// </summary>
internal static class DeckShapeDdl
{
    public const string CreateSql = """
        CREATE TABLE public.decks (
            id uuid NOT NULL,
            name character varying(255) NOT NULL,
            format character varying(255) DEFAULT 'commander'::character varying NOT NULL,
            notes text,
            user_id uuid NOT NULL,
            inserted_at timestamp(0) without time zone NOT NULL,
            updated_at timestamp(0) without time zone NOT NULL
        );

        CREATE TABLE public.deck_entries (
            id uuid NOT NULL,
            section character varying(255) NOT NULL,
            quantity integer DEFAULT 1 NOT NULL,
            deck_id uuid NOT NULL,
            oracle_card_id uuid NOT NULL,
            inserted_at timestamp(0) without time zone NOT NULL,
            updated_at timestamp(0) without time zone NOT NULL,
            catalog_print_id uuid,
            CONSTRAINT deck_entries_quantity_must_be_positive CHECK (quantity > 0),
            CONSTRAINT deck_entries_section_must_be_known CHECK (section IN ('mainboard', 'sideboard', 'maybeboard'))
        );

        CREATE TABLE public.deck_commanders (
            id uuid NOT NULL,
            commander_designation_id uuid NOT NULL,
            role character varying(255) DEFAULT 'commander'::character varying NOT NULL,
            position integer NOT NULL,
            deck_id uuid NOT NULL,
            oracle_card_id uuid NOT NULL,
            inserted_at timestamp(0) without time zone NOT NULL,
            updated_at timestamp(0) without time zone NOT NULL,
            catalog_print_id uuid,
            CONSTRAINT deck_commanders_position_must_be_nonnegative CHECK (position >= 0),
            CONSTRAINT deck_commanders_role_must_be_known CHECK (role IN ('commander', 'partner', 'background', 'special'))
        );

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
            CONSTRAINT mtg_banlist_snapshots_source_kind_must_be_known CHECK (source_kind IN ('url', 'file', 'manual')),
            CONSTRAINT mtg_banlist_snapshots_status_must_be_known CHECK (status IN ('started', 'completed', 'failed'))
        );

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
            CONSTRAINT mtg_banlist_entries_restriction_kind_must_be_known
                CHECK (restriction_kind IN ('banned', 'restricted', 'companion_only', 'category', 'unsupported_mechanic')),
            CONSTRAINT mtg_banlist_entries_resolution_status_must_be_known
                CHECK (resolution_status IN ('resolved', 'category', 'unresolved', 'ambiguous'))
        );

        ALTER TABLE ONLY public.decks ADD CONSTRAINT decks_pkey PRIMARY KEY (id);
        ALTER TABLE ONLY public.deck_entries ADD CONSTRAINT deck_entries_pkey PRIMARY KEY (id);
        ALTER TABLE ONLY public.deck_commanders ADD CONSTRAINT deck_commanders_pkey PRIMARY KEY (id);
        ALTER TABLE ONLY public.mtg_banlist_snapshots ADD CONSTRAINT mtg_banlist_snapshots_pkey PRIMARY KEY (id);
        ALTER TABLE ONLY public.mtg_banlist_entries ADD CONSTRAINT mtg_banlist_entries_pkey PRIMARY KEY (id);

        CREATE INDEX decks_user_id_index ON public.decks USING btree (user_id);
        CREATE INDEX decks_user_id_updated_at_index ON public.decks USING btree (user_id, updated_at);
        CREATE INDEX decks_user_id_name_index ON public.decks USING btree (user_id, name);

        CREATE INDEX deck_entries_deck_id_index ON public.deck_entries USING btree (deck_id);
        CREATE INDEX deck_entries_oracle_card_id_index ON public.deck_entries USING btree (oracle_card_id);
        CREATE INDEX deck_entries_catalog_print_id_index ON public.deck_entries USING btree (catalog_print_id);
        CREATE UNIQUE INDEX deck_entries_deck_id_section_oracle_card_id_index
            ON public.deck_entries USING btree (deck_id, section, oracle_card_id)
            WHERE (catalog_print_id IS NULL);
        CREATE UNIQUE INDEX deck_entries_exact_print_unique_index
            ON public.deck_entries USING btree (deck_id, section, oracle_card_id, catalog_print_id)
            WHERE (catalog_print_id IS NOT NULL);

        CREATE INDEX deck_commanders_deck_id_index ON public.deck_commanders USING btree (deck_id);
        CREATE INDEX deck_commanders_oracle_card_id_index ON public.deck_commanders USING btree (oracle_card_id);
        CREATE INDEX deck_commanders_catalog_print_id_index ON public.deck_commanders USING btree (catalog_print_id);
        CREATE UNIQUE INDEX deck_commanders_commander_designation_id_index
            ON public.deck_commanders USING btree (commander_designation_id);
        CREATE UNIQUE INDEX deck_commanders_deck_id_position_index ON public.deck_commanders USING btree (deck_id, position);
        CREATE UNIQUE INDEX deck_commanders_deck_id_oracle_card_id_index
            ON public.deck_commanders USING btree (deck_id, oracle_card_id);

        CREATE INDEX mtg_banlist_snapshots_format_index ON public.mtg_banlist_snapshots USING btree (format);
        CREATE INDEX mtg_banlist_snapshots_status_index ON public.mtg_banlist_snapshots USING btree (status);
        CREATE UNIQUE INDEX mtg_banlist_snapshots_format_source_sha256_index
            ON public.mtg_banlist_snapshots USING btree (format, source_sha256);

        CREATE INDEX mtg_banlist_entries_banlist_snapshot_id_index ON public.mtg_banlist_entries USING btree (banlist_snapshot_id);
        CREATE INDEX mtg_banlist_entries_format_normalized_name_index
            ON public.mtg_banlist_entries USING btree (format, normalized_name);
        CREATE INDEX mtg_banlist_entries_oracle_card_id_index ON public.mtg_banlist_entries USING btree (oracle_card_id);
        CREATE INDEX mtg_banlist_entries_resolution_status_index ON public.mtg_banlist_entries USING btree (resolution_status);

        ALTER TABLE ONLY public.decks
            ADD CONSTRAINT decks_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;

        ALTER TABLE ONLY public.deck_entries
            ADD CONSTRAINT deck_entries_deck_id_fkey FOREIGN KEY (deck_id) REFERENCES public.decks(id) ON DELETE CASCADE;
        ALTER TABLE ONLY public.deck_entries
            ADD CONSTRAINT deck_entries_oracle_card_id_fkey FOREIGN KEY (oracle_card_id)
                REFERENCES public.catalog_oracle_cards(id) ON DELETE CASCADE;
        ALTER TABLE ONLY public.deck_entries
            ADD CONSTRAINT deck_entries_catalog_print_id_fkey FOREIGN KEY (catalog_print_id)
                REFERENCES public.catalog_prints(id) ON DELETE SET NULL;

        ALTER TABLE ONLY public.deck_commanders
            ADD CONSTRAINT deck_commanders_deck_id_fkey FOREIGN KEY (deck_id) REFERENCES public.decks(id) ON DELETE CASCADE;
        ALTER TABLE ONLY public.deck_commanders
            ADD CONSTRAINT deck_commanders_oracle_card_id_fkey FOREIGN KEY (oracle_card_id)
                REFERENCES public.catalog_oracle_cards(id) ON DELETE CASCADE;
        ALTER TABLE ONLY public.deck_commanders
            ADD CONSTRAINT deck_commanders_catalog_print_id_fkey FOREIGN KEY (catalog_print_id)
                REFERENCES public.catalog_prints(id) ON DELETE SET NULL;

        ALTER TABLE ONLY public.mtg_banlist_entries
            ADD CONSTRAINT mtg_banlist_entries_banlist_snapshot_id_fkey FOREIGN KEY (banlist_snapshot_id)
                REFERENCES public.mtg_banlist_snapshots(id) ON DELETE CASCADE;
        ALTER TABLE ONLY public.mtg_banlist_entries
            ADD CONSTRAINT mtg_banlist_entries_oracle_card_id_fkey FOREIGN KEY (oracle_card_id)
                REFERENCES public.catalog_oracle_cards(id) ON DELETE SET NULL;
        """;
}
