namespace Grimoire.Server.IntegrationTests.Accounts;

/// <summary>
/// bcrypt vectors produced by the pinned Phoenix dependency, <c>bcrypt_elixir</c> 3.3.2
/// (see <c>mix.lock</c>), through a read-only evaluation that edits no Phoenix file and
/// starts neither the Phoenix application, Ecto, nor a database. From the repository
/// root, after compiling only that dependency:
/// <code>
/// mix deps.get --only dev
/// mix deps.compile comeonin elixir_make bcrypt_elixir
/// elixir -pa _build/dev/lib/comeonin/ebin -pa _build/dev/lib/bcrypt_elixir/ebin -e \
///   'p = "phoenix-vector-password"; for r &lt;- [4, 12], do: IO.puts(Bcrypt.Base.hash_password(p, Bcrypt.Base.gen_salt(r, true))); for r &lt;- [4, 12], do: IO.puts(Bcrypt.hash_pwd_salt(p, log_rounds: r))'
/// </code>
/// <c>Bcrypt.hash_pwd_salt</c> is the call Phoenix's <c>User.password_changeset</c> makes
/// (cost 12 outside tests) and emits <c>$2b$</c>; <c>gen_salt(r, true)</c> emits the legacy
/// <c>$2a$</c> prefix. <c>$2y$</c> is the same algorithm under PHP's prefix, so those
/// vectors are the second <c>$2b$</c> pair relabelled. <c>git status</c> showed no change
/// afterwards; only the ignored <c>deps/</c> and <c>_build/</c> directories were written.
/// </summary>
internal static class PhoenixBcryptVectors
{
    public const string Password = "phoenix-vector-password";

    /// <summary>The first <c>Bcrypt.hash_pwd_salt(p, log_rounds: 12)</c> output: what Phoenix stores.</summary>
    public const string PhoenixCost12 = "$2b$12$.wzO0ekKQ/EWyu1fGoF1SucNGlQNKZrImQYCLsQVMgf1lmLBWZHPS";

    /// <summary>The first <c>Bcrypt.hash_pwd_salt(p, log_rounds: 4)</c> output.</summary>
    public const string PhoenixCost4 = "$2b$04$TbKNhQzQrCSMh9NgWaIhH.0FaattVcjR2mxqxeJCjaLe9jIhSQU6O";

    /// <summary>Every prefix at costs 4 and 12, with its prefix and cost.</summary>
    public static TheoryData<string, string, int> All => new()
    {
        { "$2a$04$WOuJrEJG.ZbXEL/vVqNeAur3XCDAgLgPpJHaJHS4KksCbUEt1P5y.", "$2a$", 4 },
        { "$2a$12$sBBwSU5YFwQVfsMG4qfMEOE.uryka1WKCvMKUWu24QjOkneRwEExe", "$2a$", 12 },
        { PhoenixCost4, "$2b$", 4 },
        { PhoenixCost12, "$2b$", 12 },
        { "$2b$04$qrXz8Nb4Ltj5dgzNTGB53uS20IuMFHknfVYt8Tlzjf4K7eWGsoURi", "$2b$", 4 },
        { "$2b$12$2ODt/qEIgR3Vm9IIXF8uB.A617pBzeNVmOW9WNrvkh4e579Ns.Isy", "$2b$", 12 },
        { "$2y$04$qrXz8Nb4Ltj5dgzNTGB53uS20IuMFHknfVYt8Tlzjf4K7eWGsoURi", "$2y$", 4 },
        { "$2y$12$2ODt/qEIgR3Vm9IIXF8uB.A617pBzeNVmOW9WNrvkh4e579Ns.Isy", "$2y$", 12 }
    };
}
