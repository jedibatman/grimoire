defmodule Grimoire.Oauth.SigningCredentialGateTest do
  use Grimoire.DataCase, async: false

  import Grimoire.OauthFixtures

  alias Boruta.Ecto.Client
  alias Grimoire.Oauth.SigningCredentialGate

  @moduletag timeout: 120_000

  test "allows empty and compliant stores" do
    assert :ok = SigningCredentialGate.check(Repo)

    _client = oauth_client_fixture(%{id: documentation_client_id()})

    assert :ok = SigningCredentialGate.check(Repo)
    assert {:ok, pid} = SigningCredentialGate.start_link(repo: Repo, name: nil)
    assert :ok = GenServer.stop(pid)
  end

  test "refuses startup with fixed remediation guidance for a weak pair" do
    client = oauth_client_fixture(%{id: documentation_client_id()})
    weak_pair = rsa_pair(1024)

    {count, nil} =
      Repo.update_all(
        from(persisted in Client, where: persisted.id == ^client.id),
        [set: [public_key: weak_pair.public_key, private_key: weak_pair.private_key]],
        log: false
      )

    unless count == 1, do: flunk("failed to prepare disposable weak signing state")

    assert {:error, :signing_credential_startup_refused} = SigningCredentialGate.check(Repo)

    previous_trap_exit = Process.flag(:trap_exit, true)

    result = SigningCredentialGate.start_link(repo: Repo, name: nil)

    Process.flag(:trap_exit, previous_trap_exit)

    assert {:error, {:signing_credential_startup_refused, message}} = result

    assert message == SigningCredentialGate.remediation_message()
    refute message =~ "BEGIN"
    refute message =~ "postgres://"
  end

  test "places the gate immediately after Repo and before provider-capable children" do
    source =
      "../../../lib/grimoire/application.ex"
      |> Path.expand(__DIR__)
      |> File.read!()

    assert source =~
             ~r/Grimoire\.Repo,\s*\{Grimoire\.Oauth\.SigningCredentialGate, \[\]\},\s*\{Oban,/

    assert index!(source, "SigningCredentialGate") < index!(source, "Phoenix.PubSub")
    assert index!(source, "SigningCredentialGate") < index!(source, "GrimoireWeb.Endpoint")
  end

  defp documentation_client_id do
    Application.fetch_env!(:grimoire, :oidc_self_client_id)
  end

  defp rsa_pair(bits) do
    private_jwk = JOSE.JWK.generate_key({:rsa, bits, 65_537})
    public_jwk = JOSE.JWK.to_public(private_jwk)
    {_public_type, public_key} = JOSE.JWK.to_pem(public_jwk)
    {_private_type, private_key} = JOSE.JWK.to_pem(private_jwk)

    %{public_key: public_key, private_key: private_key}
  end

  defp index!(source, pattern) do
    case :binary.match(source, pattern) do
      {index, _length} -> index
      :nomatch -> flunk("expected application child was not found")
    end
  end
end
