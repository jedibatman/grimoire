namespace Grimoire.Server.Features.Collection.Internal.Persistence;

/// <summary>
/// The DDL behind the collection shape step (design Decision 2): <c>public.cards</c>
/// exactly as Phoenix's migrations leave it on PostgreSQL 16, taken from a schema dump of a
/// database those migrations built. <c>finish</c> keeps the explicit
/// <c>DEFAULT NULL::character varying</c> the dump shows, so a created table projects the
/// same column default as an adopted one. The step runs it inside its own transaction and
/// verifies the result against the manifest before it commits.
/// </summary>
internal static class CollectionShapeDdl
{
    public const string CreateSql = """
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

        ALTER TABLE ONLY public.cards
            ADD CONSTRAINT cards_pkey PRIMARY KEY (id);

        CREATE INDEX cards_catalog_print_id_index ON public.cards USING btree (catalog_print_id);
        CREATE INDEX cards_user_id_index ON public.cards USING btree (user_id);
        CREATE INDEX cards_user_id_name_index ON public.cards USING btree (user_id, name);

        ALTER TABLE ONLY public.cards
            ADD CONSTRAINT cards_catalog_print_id_fkey FOREIGN KEY (catalog_print_id) REFERENCES public.catalog_prints(id) ON DELETE SET NULL;

        ALTER TABLE ONLY public.cards
            ADD CONSTRAINT cards_user_id_fkey FOREIGN KEY (user_id) REFERENCES public.users(id) ON DELETE CASCADE;
        """;

    /// <summary>The indexes the create adds, whose names no other relation may hold.</summary>
    public static IReadOnlyList<string> IndexNames { get; } =
    [
        "cards_pkey",
        "cards_catalog_print_id_index",
        "cards_user_id_index",
        "cards_user_id_name_index"
    ];
}
