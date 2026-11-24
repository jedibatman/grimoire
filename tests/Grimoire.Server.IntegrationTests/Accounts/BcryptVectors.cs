namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// bcrypt vectors for one password at costs 4 and 12 under the <c>$2a$</c>, <c>$2b$</c>, and
/// <c>$2y$</c> prefixes. <c>$2y$</c> is the same algorithm under PHP's prefix, so those
/// vectors are the second <c>$2b$</c> pair relabelled.
/// </summary>
internal static class BcryptVectors
{
    /// <summary>The password every vector hashes. The vectors were made with Apache <c>htpasswd -B</c>, an independent bcrypt implementation.</summary>
    public const string Password = "bcrypt-vector-password";

    /// <summary>A <c>$2b$</c> hash of <see cref="Password"/> at cost 12.</summary>
    public const string Cost12 = "$2b$12$/vU/bIAVafNlyg9.H.dV8ugx9CqHeN5MgFHD2MzcEgOgK9jnpPn1G";

    /// <summary>A <c>$2b$</c> hash of <see cref="Password"/> at cost 4.</summary>
    public const string Cost4 = "$2b$04$HwLI2dTU6J0VCPAxXT2TYOBfnpN1sruwl6OPA4SrA5yxnwFrbvK8u";

    /// <summary>Every prefix at costs 4 and 12, with its prefix and cost.</summary>
    public static TheoryData<string, string, int> All => new()
    {
        { "$2a$04$/VgZf0RFEik3WFgdeDgleuqhKHB2NOhPBxSIMQs8DYRFgmbnfIafu", "$2a$", 4 },
        { "$2a$12$I8PumsAhZeR/g0SE32AP4uEDsSJNGnlXhakGWwmsCqRyEd4jW6.7q", "$2a$", 12 },
        { Cost4, "$2b$", 4 },
        { Cost12, "$2b$", 12 },
        { "$2b$04$w0nGGLskxeKmXIHTe9KVSusntufs2VkeOs3EQGn/c5ZF1NY89bFi6", "$2b$", 4 },
        { "$2b$12$cy3vFLqpkJQv6tPH6MdSEu317cpR/qA.6yix7PBKu2yA1KZrOt6di", "$2b$", 12 },
        { "$2y$04$w0nGGLskxeKmXIHTe9KVSusntufs2VkeOs3EQGn/c5ZF1NY89bFi6", "$2y$", 4 },
        { "$2y$12$cy3vFLqpkJQv6tPH6MdSEu317cpR/qA.6yix7PBKu2yA1KZrOt6di", "$2y$", 12 }
    };
}
