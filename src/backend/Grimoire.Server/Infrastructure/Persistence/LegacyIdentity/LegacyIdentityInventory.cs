namespace Grimoire.Server.Infrastructure.Persistence.LegacyIdentity;

/// <summary>
/// Secret-free aggregate counts over the adopted identity tables. No email, hash,
/// salt, issuer, subject, claim, or provider name leaves the database; only counts do.
/// Password hashes are classed as null, bcrypt (<c>$2a$</c>, <c>$2b$</c>, or
/// <c>$2y$</c> with a cost of 04 to 31 and a 53-character body) by cost bucket, or
/// other.
/// </summary>
public sealed record LegacyIdentityInventory(
    long Users,
    long ConfirmedUsers,
    long Administrators,
    long FreeTierUsers,
    long PremiumTierUsers,
    long NullPasswords,
    long BcryptCost04To09,
    long BcryptCost10To11,
    long BcryptCost12,
    long BcryptCost13To31,
    long OtherPasswords,
    long ExternalIdentities,
    long DistinctProviders,
    long DuplicateCaseFoldedEmails,
    long DuplicateIssuerSubjects)
{
    internal const string UsersSql = """
        SELECT count(*),
               count(*) FILTER (WHERE classified.confirmed_at IS NOT NULL),
               count(*) FILTER (WHERE classified.is_admin),
               count(*) FILTER (WHERE classified.product_tier = 'free'),
               count(*) FILTER (WHERE classified.product_tier = 'premium'),
               count(*) FILTER (WHERE classified.hash_class = 'null'),
               count(*) FILTER (WHERE classified.bcrypt_cost BETWEEN 4 AND 9),
               count(*) FILTER (WHERE classified.bcrypt_cost BETWEEN 10 AND 11),
               count(*) FILTER (WHERE classified.bcrypt_cost = 12),
               count(*) FILTER (WHERE classified.bcrypt_cost BETWEEN 13 AND 31),
               count(*) FILTER (WHERE classified.hash_class = 'other'),
               (
                   SELECT count(*)
                   FROM (
                       SELECT 1
                       FROM public.users AS duplicate_user
                       GROUP BY pg_catalog.lower(duplicate_user.email::text)
                       HAVING count(*) > 1
                   ) AS duplicate_emails
               )
        FROM (
            SELECT user_value.confirmed_at,
                   user_value.is_admin,
                   user_value.product_tier::text AS product_tier,
                   CASE
                       WHEN user_value.hashed_password IS NULL THEN 'null'
                       WHEN user_value.hashed_password::text ~
                            '^\$2[aby]\$(0[4-9]|[12][0-9]|3[01])\$[./A-Za-z0-9]{53}$' THEN 'bcrypt'
                       ELSE 'other'
                   END AS hash_class,
                   CASE
                       WHEN user_value.hashed_password::text ~
                            '^\$2[aby]\$(0[4-9]|[12][0-9]|3[01])\$[./A-Za-z0-9]{53}$'
                       THEN pg_catalog.substr(user_value.hashed_password::text, 5, 2)::integer
                   END AS bcrypt_cost
            FROM public.users AS user_value
        ) AS classified
        """;

    internal const string ExternalIdentitiesSql = """
        SELECT count(*),
               count(DISTINCT identity_value.provider),
               (
                   SELECT count(*)
                   FROM (
                       SELECT 1
                       FROM public.external_identities AS duplicate_identity
                       GROUP BY duplicate_identity.issuer, duplicate_identity.subject
                       HAVING count(*) > 1
                   ) AS duplicate_subjects
               )
        FROM public.external_identities AS identity_value
        """;

    internal static IReadOnlyList<string> AllStatements { get; } = [UsersSql, ExternalIdentitiesSql];

    internal static async Task<LegacyIdentityInventory> ReadAsync(
        ReadOnlyStatementExecutor reader,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reader);

        var users = await reader.QuerySingleAsync(
            UsersSql,
            static row => Enumerable.Range(0, 12).Select(row.GetInt64).ToArray(),
            cancellationToken);
        var identities = await reader.QuerySingleAsync(
            ExternalIdentitiesSql,
            static row => Enumerable.Range(0, 3).Select(row.GetInt64).ToArray(),
            cancellationToken);

        return new LegacyIdentityInventory(
            users[0],
            users[1],
            users[2],
            users[3],
            users[4],
            users[5],
            users[6],
            users[7],
            users[8],
            users[9],
            users[10],
            identities[0],
            identities[1],
            users[11],
            identities[2]);
    }
}
