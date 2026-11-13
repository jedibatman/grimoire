using Grimoire.Server.Infrastructure.Persistence;

namespace Grimoire.Server.Tests;

public sealed class ReadOnlyCommandPolicyTests
{
    [Theory]
    [InlineData("SELECT 1")]
    [InlineData("  select c.id FROM public.catalog_oracle_cards AS c")]
    [InlineData("SHOW transaction_read_only")]
    [InlineData("-- leading comment\nSELECT 1")]
    [InlineData("/* outer /* nested */ still comment */ SELECT 1")]
    [InlineData("(SELECT 1)")]
    [InlineData("SELECT c.name FROM t AS c WHERE c.search_text ILIKE $1 ESCAPE '\\'")]
    [InlineData("SELECT 'delete; update into' AS text")]
    [InlineData("SELECT \"update\" FROM t")]
    [InlineData("SELECT $tag$ DELETE FROM t; $tag$")]
    [InlineData("SELECT E'it\\'s; delete'")]
    [InlineData("SELECT updated_at, inserted_at FROM t")]
    public void ReadsAreAllowed(string sql)
    {
        Assert.True(ReadOnlyCommandPolicy.IsRead(sql));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("INSERT INTO t VALUES (1)")]
    [InlineData("UPDATE t SET name = 'x'")]
    [InlineData("DELETE FROM t")]
    [InlineData("MERGE INTO t USING s ON true WHEN MATCHED THEN DELETE")]
    [InlineData("TRUNCATE t")]
    [InlineData("ALTER TABLE t ADD COLUMN x text")]
    [InlineData("CREATE TABLE IF NOT EXISTS \"__EFMigrationsHistory\" (id text)")]
    [InlineData("DROP TABLE t")]
    [InlineData("LOCK TABLE t IN ACCESS EXCLUSIVE MODE")]
    [InlineData("WITH gone AS (DELETE FROM t RETURNING id) SELECT count(*) FROM gone")]
    [InlineData("WITH rows AS (SELECT 1) SELECT * FROM rows")]
    [InlineData("SELECT * INTO copy_of_t FROM t")]
    [InlineData("SELECT * FROM t FOR UPDATE")]
    [InlineData("SELECT 1; DELETE FROM t")]
    [InlineData("SELECT 1;")]
    [InlineData("/* DELETE */ DELETE FROM t")]
    [InlineData("-- SELECT\nDELETE FROM t")]
    [InlineData("SELECT 'unterminated")]
    [InlineData("SELECT 1 /* unterminated")]
    [InlineData("SELECT $tag$ unterminated")]
    public void NonReadsAreRefused(string? sql)
    {
        Assert.False(ReadOnlyCommandPolicy.IsRead(sql));
    }
}
