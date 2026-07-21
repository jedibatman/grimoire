defmodule Grimoire.Oauth.SigningCredentialsTest do
  use ExUnit.Case, async: true

  alias Grimoire.Oauth.SigningCredentials

  setup_all do
    {:ok,
     strong_pair: rsa_pair(2048), other_strong_pair: rsa_pair(2048), weak_pair: rsa_pair(1024)}
  end

  test "generates a validated RSA-3072/e=65537 pair" do
    assert {:ok, pair} = SigningCredentials.generate_pair()

    assert {:ok,
            %{
              modulus_bits: 3072,
              public_exponent: 65_537,
              kid: kid
            }} =
             SigningCredentials.validate_pair(pair,
               algorithm: "RS512",
               generated: true
             )

    assert is_binary(kid)
    assert byte_size(kid) > 0
  end

  test "accepts a matching imported RSA pair at the minimum strength", %{strong_pair: pair} do
    assert {:ok, %{modulus_bits: 2048, public_exponent: 65_537}} =
             SigningCredentials.validate_pair(pair, algorithm: :RS512)
  end

  test "rejects an undersized RSA pair", %{weak_pair: pair} do
    assert {:error, :rsa_key_too_weak} = SigningCredentials.validate_pair(pair)
  end

  test "assesses a weak but otherwise valid pair without short-circuiting", %{weak_pair: pair} do
    assessment = SigningCredentials.assess_pair(pair, algorithm: "RS512")

    assert assessment.issues == [:rsa_key_too_weak]
    assert assessment.modulus_bits == 1024
    assert assessment.pair_matches
    assert assessment.algorithm_compatible
    assert assessment.self_test_passed
    assert assessment.kid_override_consistent
    assert assessment.kid_unique
  end

  test "rejects malformed public and private values", %{strong_pair: pair} do
    assert {:error, :public_key_malformed} =
             SigningCredentials.validate_pair(%{
               public_key: "not-a-pem",
               private_key: pair.private_key
             })

    assert {:error, :private_key_malformed} =
             SigningCredentials.validate_pair(%{
               public_key: pair.public_key,
               private_key: "not-a-pem"
             })
  end

  test "rejects non-RSA material in the public field", %{strong_pair: pair} do
    ec_private = JOSE.JWK.generate_key({:ec, "P-256"})
    {_type, ec_public_pem} = ec_private |> JOSE.JWK.to_public() |> JOSE.JWK.to_pem()

    assert {:error, :public_key_not_rsa} =
             SigningCredentials.validate_pair(%{
               public_key: ec_public_pem,
               private_key: pair.private_key
             })
  end

  test "rejects non-RSA material in the private field", %{strong_pair: pair} do
    ec_private = JOSE.JWK.generate_key({:ec, "P-256"})
    {_type, ec_private_pem} = JOSE.JWK.to_pem(ec_private)

    assert {:error, :private_key_not_rsa} =
             SigningCredentials.validate_pair(%{
               public_key: pair.public_key,
               private_key: ec_private_pem
             })
  end

  test "rejects private material stored in the public field", %{strong_pair: pair} do
    assert {:error, :public_key_contains_private_material} =
             SigningCredentials.validate_pair(%{
               public_key: pair.private_key,
               private_key: pair.private_key
             })
  end

  test "rejects mismatched public and private keys", %{
    strong_pair: public_pair,
    other_strong_pair: private_pair
  } do
    assert {:error, :key_pair_mismatch} =
             SigningCredentials.validate_pair(%{
               public_key: public_pair.public_key,
               private_key: private_pair.private_key
             })
  end

  test "rejects a parseable private key that cannot complete the RS512 self-test", %{
    strong_pair: pair
  } do
    broken_private_key = break_private_exponents(pair.private_key)

    assert {:error, :signing_self_test_failed} =
             SigningCredentials.validate_pair(%{
               public_key: pair.public_key,
               private_key: broken_private_key
             })
  end

  test "rejects a signing algorithm incompatible with RSA", %{strong_pair: pair} do
    assert {:error, :signing_algorithm_incompatible} =
             SigningCredentials.validate_pair(pair, algorithm: "HS512")
  end

  test "rejects a stale explicit kid override", %{strong_pair: pair} do
    assert {:error, :signing_key_id_mismatch} =
             SigningCredentials.validate_pair(pair,
               algorithm: "RS512",
               id_token_kid: "stale-override"
             )
  end

  test "accepts the exact Boruta-derived kid override", %{strong_pair: pair} do
    assert {:ok, %{kid: kid}} = SigningCredentials.validate_pair(pair)

    assert {:ok, %{kid: ^kid}} =
             SigningCredentials.validate_pair(pair, id_token_kid: kid)
  end

  test "rejects an effective kid already used by another client", %{strong_pair: pair} do
    assert {:ok, %{kid: kid}} = SigningCredentials.validate_pair(pair)

    assert {:error, :duplicate_key_id} =
             SigningCredentials.validate_pair(pair, known_kids: MapSet.new([kid]))
  end

  test "requires repository-generated pairs to use the exact target", %{strong_pair: pair} do
    assert {:error, :generated_key_parameters_invalid} =
             SigningCredentials.validate_pair(pair, generated: true)
  end

  test "client creation changesets reject incompatible ID-token and UserInfo algorithms", %{
    strong_pair: pair
  } do
    invalid_attributes = [
      %{id_token_signature_alg: "HS512"},
      %{id_token_signature_alg: "unknown"},
      %{id_token_signature_alg: nil},
      %{id_token_signature_alg: "RS512", userinfo_signed_response_alg: "HS512"},
      %{id_token_signature_alg: "RS512", userinfo_signed_response_alg: "unknown"}
    ]

    for attrs <- invalid_attributes do
      assert {:error, :signing_algorithm_incompatible} =
               SigningCredentials.client_changeset(attrs, pair)
    end
  end

  test "all public failures are fixed atom codes and contain no supplied key bytes", %{
    strong_pair: pair
  } do
    failures = [
      SigningCredentials.validate_pair(%{
        public_key: "invalid-public-value",
        private_key: pair.private_key
      }),
      SigningCredentials.validate_pair(%{
        public_key: pair.public_key,
        private_key: "invalid-private-value"
      }),
      SigningCredentials.validate_pair(pair, algorithm: "HS256"),
      SigningCredentials.validate_pair(pair, id_token_kid: "invalid-override")
    ]

    assert Enum.all?(failures, fn result ->
             match?({:error, error} when is_atom(error), result)
           end)

    rendered = inspect(failures)
    refute rendered =~ "BEGIN"
    refute rendered =~ "invalid-public-value"
    refute rendered =~ "invalid-private-value"
    refute rendered =~ "invalid-override"
  end

  defp rsa_pair(bits) do
    private_jwk = JOSE.JWK.generate_key({:rsa, bits, 65_537})
    public_jwk = JOSE.JWK.to_public(private_jwk)
    {_public_type, public_key} = JOSE.JWK.to_pem(public_jwk)
    {_private_type, private_key} = JOSE.JWK.to_pem(private_jwk)

    %{public_key: public_key, private_key: private_key}
  end

  defp break_private_exponents(private_key) do
    private_jwk = JOSE.JWK.from_pem(private_key)
    {_fields, private_map} = JOSE.JWK.to_map(private_jwk)
    invalid_exponent = Base.url_encode64(<<1>>, padding: false)

    broken_jwk =
      private_map
      |> Map.put("d", invalid_exponent)
      |> Map.put("dp", invalid_exponent)
      |> Map.put("dq", invalid_exponent)
      |> JOSE.JWK.from_map()

    {_type, broken_private_key} = JOSE.JWK.to_pem(broken_jwk)
    broken_private_key
  end
end
