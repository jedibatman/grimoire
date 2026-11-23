namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// bcrypt vectors for one password at costs 4 and 12 under the <c>$2a$</c>, <c>$2b$</c>, and
/// <c>$2y$</c> prefixes. <c>$2y$</c> is the same algorithm under PHP's prefix, so those
/// vectors are the second <c>$2b$</c> pair relabelled.
/// </summary>
internal static class BcryptVectors
{
    public const string Password = "phoenix-vector-password";

    /// <summary>The first <c>Bcrypt.hash_pwd_salt(p, log_rounds: 12)</c> output.</summary>
    public const string Cost12 = "$2b$12$.wzO0ekKQ/EWyu1fGoF1SucNGlQNKZrImQYCLsQVMgf1lmLBWZHPS";

    /// <summary>The first <c>Bcrypt.hash_pwd_salt(p, log_rounds: 4)</c> output.</summary>
    public const string Cost4 = "$2b$04$TbKNhQzQrCSMh9NgWaIhH.0FaattVcjR2mxqxeJCjaLe9jIhSQU6O";

    /// <summary>Every prefix at costs 4 and 12, with its prefix and cost.</summary>
    public static TheoryData<string, string, int> All => new()
    {
        { "$2a$04$WOuJrEJG.ZbXEL/vVqNeAur3XCDAgLgPpJHaJHS4KksCbUEt1P5y.", "$2a$", 4 },
        { "$2a$12$sBBwSU5YFwQVfsMG4qfMEOE.uryka1WKCvMKUWu24QjOkneRwEExe", "$2a$", 12 },
        { Cost4, "$2b$", 4 },
        { Cost12, "$2b$", 12 },
        { "$2b$04$qrXz8Nb4Ltj5dgzNTGB53uS20IuMFHknfVYt8Tlzjf4K7eWGsoURi", "$2b$", 4 },
        { "$2b$12$2ODt/qEIgR3Vm9IIXF8uB.A617pBzeNVmOW9WNrvkh4e579Ns.Isy", "$2b$", 12 },
        { "$2y$04$qrXz8Nb4Ltj5dgzNTGB53uS20IuMFHknfVYt8Tlzjf4K7eWGsoURi", "$2y$", 4 },
        { "$2y$12$2ODt/qEIgR3Vm9IIXF8uB.A617pBzeNVmOW9WNrvkh4e579Ns.Isy", "$2y$", 12 }
    };
}
