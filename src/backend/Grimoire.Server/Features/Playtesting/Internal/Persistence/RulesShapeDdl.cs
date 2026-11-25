namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// The DDL behind the rules shape step: the two ruleset tables on PostgreSQL 16. Keys are
/// UUIDs, timestamps are <c>timestamp(0) without time zone</c> holding UTC, and
/// <c>character varying(255)</c> holds every short text. A ruleset row records provenance and
/// counts; an entry row records one rule's number, parent, heading title, depth, order, and
/// digest, never its body. The step runs it inside its own transaction and verifies the result
/// against <c>RulesShape.v1.json</c> before it commits.
/// </summary>
internal static class RulesShapeDdl
{
    public const string CreateSql = """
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
            CONSTRAINT mtg_rulesets_source_kind_must_be_known CHECK (source_kind IN ('url', 'file')),
            CONSTRAINT mtg_rulesets_status_must_be_known CHECK (status IN ('started', 'completed', 'failed'))
        );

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

        ALTER TABLE ONLY public.mtg_rulesets ADD CONSTRAINT mtg_rulesets_pkey PRIMARY KEY (id);
        ALTER TABLE ONLY public.mtg_rule_entries ADD CONSTRAINT mtg_rule_entries_pkey PRIMARY KEY (id);

        CREATE INDEX mtg_rulesets_rules_version_index ON public.mtg_rulesets USING btree (rules_version);
        CREATE INDEX mtg_rulesets_status_index ON public.mtg_rulesets USING btree (status);
        CREATE UNIQUE INDEX mtg_rulesets_source_sha256_parser_version_index
            ON public.mtg_rulesets USING btree (source_sha256, parser_version);

        CREATE INDEX mtg_rule_entries_ruleset_id_index ON public.mtg_rule_entries USING btree (ruleset_id);
        CREATE UNIQUE INDEX mtg_rule_entries_ruleset_id_number_index
            ON public.mtg_rule_entries USING btree (ruleset_id, number);
        CREATE INDEX mtg_rule_entries_number_index ON public.mtg_rule_entries USING btree (number);

        ALTER TABLE ONLY public.mtg_rule_entries
            ADD CONSTRAINT mtg_rule_entries_ruleset_id_fkey FOREIGN KEY (ruleset_id)
                REFERENCES public.mtg_rulesets(id) ON DELETE CASCADE;
        """;
}
