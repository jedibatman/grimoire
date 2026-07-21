defmodule Grimoire.Oauth.SigningCredentialInitializationTest do
  use Grimoire.DataCase, async: false

  import ExUnit.CaptureIO
  import Grimoire.OauthFixtures

  alias Boruta.Ecto.Client

  @moduletag timeout: 120_000

  test "seed reruns and fixture updates preserve a compliant signing identity" do
    run_seed()
    seeded = Repo.get!(Client, documentation_client_id())

    run_seed()
    reseeded = Repo.get!(Client, documentation_client_id())
    assert_same_signing_identity(seeded, reseeded)

    updated = oauth_client_fixture(%{id: seeded.id, name: "Updated test registration"})
    assert_same_signing_identity(reseeded, updated)
  end

  test "ordinary seed and fixture reconciliation refuse weak persisted state" do
    run_seed()
    persisted = Repo.get!(Client, documentation_client_id())
    weak_pair = rsa_pair(1024)
    replace_pair(persisted, weak_pair)

    assert_raise RuntimeError, ~r/require explicit local remediation/, fn -> run_seed() end

    assert_raise RuntimeError, ~r/signing credentials are noncompliant/, fn ->
      oauth_client_fixture(%{id: persisted.id})
    end

    unchanged = Repo.get!(Client, persisted.id)
    assert_same_signing_identity(weak_pair, unchanged)
  end

  test "fixture creation refuses non-RSA signing algorithms before persistence" do
    assert_raise RuntimeError, ~r/signing state is noncompliant/, fn ->
      oauth_client_fixture(%{userinfo_signed_response_alg: "HS512"})
    end

    assert Repo.aggregate(Client, :count) == 0
  end

  test "fixture reconciliation validates original state before desired overlays" do
    original = oauth_client_fixture(%{id: documentation_client_id()})

    assert_raise RuntimeError, ~r/signing credentials are noncompliant/, fn ->
      oauth_client_fixture(%{id: original.id, userinfo_signed_response_alg: "HS512"})
    end

    desired_refused = Repo.get!(Client, original.id)
    assert_same_signing_identity(original, desired_refused)
    assert is_nil(desired_refused.userinfo_signed_response_alg)

    update_client(original, id_token_signature_alg: "HS512")

    assert_raise RuntimeError, ~r/signing credentials are noncompliant/, fn ->
      oauth_client_fixture(%{id: original.id, id_token_signature_alg: "RS512"})
    end

    stale_algorithm = Repo.get!(Client, original.id)
    assert_same_pair(original, stale_algorithm)
    assert stale_algorithm.id_token_signature_alg == "HS512"

    update_client(original,
      id_token_signature_alg: "RS512",
      userinfo_signed_response_alg: "HS512"
    )

    assert_raise RuntimeError, ~r/signing credentials are noncompliant/, fn ->
      oauth_client_fixture(%{id: original.id, userinfo_signed_response_alg: "RS512"})
    end

    stale_userinfo = Repo.get!(Client, original.id)
    assert_same_pair(original, stale_userinfo)
    assert stale_userinfo.userinfo_signed_response_alg == "HS512"

    update_client(original,
      userinfo_signed_response_alg: nil,
      id_token_kid: "stale-test-key-id"
    )

    assert_raise RuntimeError, ~r/signing credentials are noncompliant/, fn ->
      oauth_client_fixture(%{id: original.id, id_token_kid: nil})
    end

    stale_kid = Repo.get!(Client, original.id)
    assert_same_pair(original, stale_kid)
    assert stale_kid.id_token_kid == "stale-test-key-id"
  end

  defp run_seed do
    seed_path = Path.expand("../../../priv/repo/seeds.exs", __DIR__)
    _output = capture_io(fn -> Code.eval_file(seed_path) end)
    :ok
  end

  defp documentation_client_id do
    Application.fetch_env!(:grimoire, :oidc_self_client_id)
  end

  defp replace_pair(client, pair) do
    {count, nil} =
      Repo.update_all(
        from(persisted in Client, where: persisted.id == ^client.id),
        [set: [public_key: pair.public_key, private_key: pair.private_key]],
        log: false
      )

    unless count == 1, do: flunk("failed to prepare disposable weak signing state")
    :ok
  end

  defp update_client(client, fields) do
    {count, nil} =
      Repo.update_all(
        from(persisted in Client, where: persisted.id == ^client.id),
        [set: fields],
        log: false
      )

    unless count == 1, do: flunk("failed to prepare disposable signing state")
    :ok
  end

  defp assert_same_signing_identity(left, right) do
    unless left.public_key == right.public_key and
             left.private_key == right.private_key and
             Map.get(left, :id_token_kid) == Map.get(right, :id_token_kid) do
      flunk("ordinary initialization changed the persisted signing identity")
    end
  end

  defp assert_same_pair(left, right) do
    unless left.public_key == right.public_key and left.private_key == right.private_key do
      flunk("fixture reconciliation changed persisted signing key material")
    end
  end

  defp rsa_pair(bits) do
    private_jwk = JOSE.JWK.generate_key({:rsa, bits, 65_537})
    public_jwk = JOSE.JWK.to_public(private_jwk)
    {_public_type, public_key} = JOSE.JWK.to_pem(public_jwk)
    {_private_type, private_key} = JOSE.JWK.to_pem(private_jwk)

    %{public_key: public_key, private_key: private_key}
  end
end
