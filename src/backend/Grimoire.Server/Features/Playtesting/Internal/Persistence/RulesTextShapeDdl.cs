namespace Grimoire.Server.Features.Playtesting.Internal.Persistence;

/// <summary>
/// The DDL behind the rules text shape step: <c>mtg_rule_texts</c> on PostgreSQL 16, one row
/// per stored rule entry of a ruleset read from a local file. A row holds the rule's number,
/// its text, and its examples as a JSON array; rows are never updated, so there is no
/// <c>updated_at</c>. The foreign key needs <c>mtg_rulesets</c>, which the rules shape step
/// creates or verifies first. The step runs it inside its own transaction and verifies the
/// result against <c>RulesTextShape.v1.json</c> before it commits.
/// </summary>
internal static class RulesTextShapeDdl
{
    public const string CreateSql = """
        CREATE TABLE public.mtg_rule_texts (
            id uuid NOT NULL,
            ruleset_id uuid NOT NULL,
            number character varying(255) NOT NULL,
            body text NOT NULL,
            examples jsonb NOT NULL,
            inserted_at timestamp(0) without time zone NOT NULL,
            CONSTRAINT mtg_rule_texts_examples_must_be_array CHECK (jsonb_typeof(examples) = 'array')
        );

        ALTER TABLE ONLY public.mtg_rule_texts ADD CONSTRAINT mtg_rule_texts_pkey PRIMARY KEY (id);

        CREATE UNIQUE INDEX mtg_rule_texts_ruleset_id_number_index
            ON public.mtg_rule_texts USING btree (ruleset_id, number);

        ALTER TABLE ONLY public.mtg_rule_texts
            ADD CONSTRAINT mtg_rule_texts_ruleset_id_fkey FOREIGN KEY (ruleset_id)
                REFERENCES public.mtg_rulesets(id) ON DELETE CASCADE;
        """;
}
