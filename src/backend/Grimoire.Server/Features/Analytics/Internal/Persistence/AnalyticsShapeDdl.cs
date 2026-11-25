namespace Grimoire.Server.Features.Analytics.Internal.Persistence;

/// <summary>
/// The DDL behind the analytics shape step: the daily snapshot header, its positions, and
/// the product events, on PostgreSQL 16. Keys are UUIDs, timestamps are
/// <c>timestamp(0) without time zone</c> holding UTC, <c>character varying(255)</c> holds
/// every short text, and money is unconstrained <c>numeric</c>, so a stored value keeps the
/// scale the valuation produced. Snapshots and events cascade from <c>users</c>; positions
/// cascade from their snapshot and keep no catalog reference, so a catalog replacement
/// never touches snapshot history. The unique position index is named at PostgreSQL's
/// 63-byte identifier limit, the name the server gives the longer
/// <c>…_snapshot_id_position_key_index</c>, so the DDL states the stored name instead of
/// relying on truncation. The step runs it inside its own transaction and verifies the
/// result against <c>AnalyticsShape.v1.json</c> before it commits.
/// </summary>
internal static class AnalyticsShapeDdl
{
    public const string CreateSql = """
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

        ALTER TABLE ONLY public.collection_value_snapshots
            ADD CONSTRAINT collection_value_snapshots_pkey PRIMARY KEY (id);
        ALTER TABLE ONLY public.collection_value_snapshot_positions
            ADD CONSTRAINT collection_value_snapshot_positions_pkey PRIMARY KEY (id);
        ALTER TABLE ONLY public.product_events ADD CONSTRAINT product_events_pkey PRIMARY KEY (id);

        CREATE UNIQUE INDEX collection_value_snapshots_user_id_snapshot_date_index
            ON public.collection_value_snapshots USING btree (user_id, snapshot_date);
        CREATE INDEX collection_value_snapshots_snapshot_date_index
            ON public.collection_value_snapshots USING btree (snapshot_date);

        CREATE INDEX collection_value_snapshot_positions_snapshot_id_index
            ON public.collection_value_snapshot_positions USING btree (snapshot_id);
        CREATE UNIQUE INDEX collection_value_snapshot_positions_snapshot_id_position_key_in
            ON public.collection_value_snapshot_positions USING btree (snapshot_id, position_key);

        CREATE INDEX product_events_user_id_index ON public.product_events USING btree (user_id);
        CREATE INDEX product_events_event_name_index ON public.product_events USING btree (event_name);
        CREATE INDEX product_events_surface_index ON public.product_events USING btree (surface);
        CREATE INDEX product_events_inserted_at_index ON public.product_events USING btree (inserted_at);
        CREATE INDEX product_events_user_id_inserted_at_index ON public.product_events USING btree (user_id, inserted_at);

        ALTER TABLE ONLY public.collection_value_snapshots
            ADD CONSTRAINT collection_value_snapshots_user_id_fkey FOREIGN KEY (user_id)
                REFERENCES public.users(id) ON DELETE CASCADE;
        ALTER TABLE ONLY public.collection_value_snapshot_positions
            ADD CONSTRAINT collection_value_snapshot_positions_snapshot_id_fkey FOREIGN KEY (snapshot_id)
                REFERENCES public.collection_value_snapshots(id) ON DELETE CASCADE;
        ALTER TABLE ONLY public.product_events
            ADD CONSTRAINT product_events_user_id_fkey FOREIGN KEY (user_id)
                REFERENCES public.users(id) ON DELETE CASCADE;
        """;
}
