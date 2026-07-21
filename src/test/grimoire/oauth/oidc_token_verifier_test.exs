defmodule Grimoire.Oauth.OidcTokenVerifierTest do
  use ExUnit.Case, async: true

  alias Grimoire.OidcTokenVerifier

  setup_all do
    current_private = JOSE.JWK.generate_key({:rsa, 2048, 65_537})
    wrong_private = JOSE.JWK.generate_key({:rsa, 2048, 65_537})
    retired_private = JOSE.JWK.generate_key({:rsa, 1024, 65_537})
    access_token = Base.url_encode64(:crypto.strong_rand_bytes(32), padding: false)
    nonce = Base.url_encode64(:crypto.strong_rand_bytes(24), padding: false)
    now = System.system_time(:second)

    current_kid = Base.url_encode64(:crypto.strong_rand_bytes(18), padding: false)
    retired_kid = Base.url_encode64(:crypto.strong_rand_bytes(18), padding: false)

    claims = %{
      "iss" => "https://issuer.example.test",
      "aud" => "public-client",
      "iat" => now,
      "exp" => now + 300,
      "nonce" => nonce,
      "at_hash" => OidcTokenVerifier.access_token_hash(access_token)
    }

    expected = %{
      issuer: claims["iss"],
      audience: claims["aud"],
      nonce: nonce,
      access_token: access_token,
      now: now
    }

    {:ok,
     current_private: current_private,
     wrong_private: wrong_private,
     retired_private: retired_private,
     current_kid: current_kid,
     retired_kid: retired_kid,
     claims: claims,
     expected: expected,
     token: sign_token(current_private, claims, current_kid, "RS512"),
     keys: [public_jwk(current_private, current_kid)]}
  end

  test "accepts an algorithm-pinned token through one current public key", context do
    assert :ok =
             OidcTokenVerifier.verify_rs512(context.token, context.keys, context.expected)
  end

  test "accepts a public JWKS key with another valid positive RSA exponent" do
    private = JOSE.JWK.generate_key({:rsa, 2048, 3})
    kid = Base.url_encode64(:crypto.strong_rand_bytes(18), padding: false)

    assert :ok = OidcTokenVerifier.validate_public_jwks([public_jwk(private, kid)])
  end

  test "rejects a modified payload with a fixed error", context do
    token = replace_payload(context.token, Map.put(context.claims, "nonce", "changed"))

    assert {:error, :signature_invalid} =
             OidcTokenVerifier.verify_rs512(token, context.keys, context.expected)
  end

  test "rejects a modified signature with a fixed error", context do
    token = modify_signature(context.token)

    assert {:error, :signature_invalid} =
             OidcTokenVerifier.verify_rs512(token, context.keys, context.expected)
  end

  test "rejects alg none before key verification", context do
    token = unsigned_token(context.claims, context.current_kid)

    assert {:error, :algorithm_not_allowed} =
             OidcTokenVerifier.verify_rs512(token, context.keys, context.expected)
  end

  test "rejects a symmetric algorithm substitution", context do
    symmetric_key = JOSE.JWK.from_oct(:crypto.strong_rand_bytes(64))
    token = sign_token(symmetric_key, context.claims, context.current_kid, "HS512")

    assert {:error, :algorithm_not_allowed} =
             OidcTokenVerifier.verify_rs512(token, context.keys, context.expected)
  end

  test "rejects an unknown signing key", context do
    unknown_kid = Base.url_encode64(:crypto.strong_rand_bytes(18), padding: false)
    token = sign_token(context.current_private, context.claims, unknown_kid, "RS512")

    assert {:error, :signing_key_not_found} =
             OidcTokenVerifier.verify_rs512(token, context.keys, context.expected)
  end

  test "rejects a token through the wrong public key", context do
    wrong_keys = [public_jwk(context.wrong_private, context.current_kid)]

    assert {:error, :signature_invalid} =
             OidcTokenVerifier.verify_rs512(context.token, wrong_keys, context.expected)
  end

  test "rejects a malformed token with a fixed error", context do
    assert {:error, :malformed_token} =
             OidcTokenVerifier.verify_rs512("not-a-token", context.keys, context.expected)
  end

  test "rejects a token signed by a retired weak key absent from current JWKS", context do
    token =
      sign_token(context.retired_private, context.claims, context.retired_kid, "RS512")

    assert {:error, :signing_key_not_found} =
             OidcTokenVerifier.verify_rs512(token, context.keys, context.expected)
  end

  test "rejects ambiguous served key identifiers", context do
    keys = context.keys ++ context.keys

    assert {:error, :ambiguous_signing_key} =
             OidcTokenVerifier.verify_rs512(context.token, keys, context.expected)
  end

  test "rejects wrong and missing required claims with one fixed error", context do
    invalid_claim_sets = [
      Map.put(context.claims, "iss", "https://wrong-issuer.example.test"),
      Map.delete(context.claims, "iss"),
      Map.put(context.claims, "aud", "wrong-client"),
      Map.delete(context.claims, "aud"),
      context.claims
      |> Map.put("iat", context.expected.now - 120)
      |> Map.put("exp", context.expected.now - 1),
      Map.delete(context.claims, "exp"),
      Map.put(context.claims, "iat", context.expected.now + 1),
      Map.delete(context.claims, "iat"),
      Map.put(context.claims, "nonce", "wrong-nonce"),
      Map.delete(context.claims, "nonce"),
      Map.put(context.claims, "at_hash", "invalid"),
      Map.delete(context.claims, "at_hash")
    ]

    Enum.each(invalid_claim_sets, fn claims ->
      token =
        sign_token(
          context.current_private,
          claims,
          context.current_kid,
          "RS512"
        )

      assert {:error, :claims_invalid} =
               OidcTokenVerifier.verify_rs512(token, context.keys, context.expected)
    end)
  end

  defp sign_token(private_jwk, claims, kid, algorithm) do
    private_jwk
    |> JOSE.JWT.sign(%{"alg" => algorithm, "kid" => kid}, claims)
    |> JOSE.JWS.compact()
    |> elem(1)
  end

  defp public_jwk(private_jwk, kid) do
    {_fields, jwk} = private_jwk |> JOSE.JWK.to_public() |> JOSE.JWK.to_map()
    Map.put(jwk, "kid", kid)
  end

  defp replace_payload(token, claims) do
    [header, _payload, signature] = String.split(token, ".")
    payload = claims |> Jason.encode!() |> Base.url_encode64(padding: false)
    Enum.join([header, payload, signature], ".")
  end

  defp modify_signature(token) do
    [header, payload, signature] = String.split(token, ".")
    <<first, rest::binary>> = signature
    replacement = if first == ?A, do: "B", else: "A"
    Enum.join([header, payload, replacement <> rest], ".")
  end

  defp unsigned_token(claims, kid) do
    header = %{"alg" => "none", "kid" => kid, "typ" => "JWT"}

    encoded_header = header |> Jason.encode!() |> Base.url_encode64(padding: false)
    encoded_claims = claims |> Jason.encode!() |> Base.url_encode64(padding: false)
    encoded_header <> "." <> encoded_claims <> "."
  end
end
