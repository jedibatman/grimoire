defmodule Grimoire.OidcTokenVerifier do
  @moduledoc """
  Pure test support for validating Grimoire's public JWKS and issued ID tokens.

  The verifier deliberately pins RS512, selects exactly one served key by
  `kid`, and reduces every failure to a fixed atom. It never returns or logs a
  compact token, key parameter, or key identifier.
  """

  import Bitwise, only: [bsr: 2]

  @minimum_rsa_bits 2048
  @forbidden_public_members ~w(d p q dp dq qi oth k private_key secret pem)

  @type verification_error ::
          :algorithm_not_allowed
          | :ambiguous_signing_key
          | :claims_invalid
          | :malformed_token
          | :signing_key_invalid
          | :signing_key_not_found
          | :signature_invalid
          | :verification_context_invalid
          | :verification_failed

  @type jwks_error ::
          :duplicate_signing_key
          | :jwks_contains_private_material
          | :jwks_invalid
          | :rsa_key_too_weak

  @doc """
  Requires a non-empty, public-only RSA JWKS with unique key identifiers.

  Every key must be at least RSA-2,048 and use a positive RSA exponent. An
  optional `alg` member, when present, must be `RS512`.
  """
  @spec validate_public_jwks([map()]) :: :ok | {:error, jwks_error()}
  def validate_public_jwks(keys) when is_list(keys) and keys != [] do
    with {:ok, kids} <- validate_public_keys(keys),
         true <- MapSet.size(MapSet.new(kids)) == length(kids) do
      :ok
    else
      false -> {:error, :duplicate_signing_key}
      {:error, error} -> {:error, error}
    end
  rescue
    _error -> {:error, :jwks_invalid}
  catch
    _kind, _reason -> {:error, :jwks_invalid}
  end

  def validate_public_jwks(_keys), do: {:error, :jwks_invalid}

  @doc """
  Verifies an ID token against exactly one current public JWKS entry.

  The expected context must contain `:issuer`, `:audience`, `:nonce`, and
  `:access_token`. An optional integer `:now` and non-negative
  `:clock_skew_seconds` make time validation deterministic in focused tests.
  """
  @spec verify_rs512(binary(), [map()], map()) :: :ok | {:error, verification_error()}
  def verify_rs512(token, keys, expected)
      when is_binary(token) and is_list(keys) and is_map(expected) do
    with {:ok, encoded_header, encoded_payload, encoded_signature} <- compact_segments(token),
         {:ok, header} <- decode_json_segment(encoded_header),
         :ok <- require_rs512(header),
         :ok <- validate_payload_segment(encoded_payload),
         :ok <- validate_signature_segment(encoded_signature),
         {:ok, key_map} <- select_current_key(keys, Map.get(header, "kid")),
         {:ok, public_jwk} <- verification_key(key_map),
         {:ok, claims} <- verify_signature(public_jwk, token),
         {:ok, context} <- verification_context(expected) do
      validate_claims(claims, context)
    end
  rescue
    _error -> {:error, :verification_failed}
  catch
    _kind, _reason -> {:error, :verification_failed}
  end

  def verify_rs512(_token, _keys, _expected), do: {:error, :verification_context_invalid}

  @doc "Returns the OIDC `at_hash` value for an RS512-signed ID token."
  @spec access_token_hash(binary()) :: binary()
  def access_token_hash(access_token) when is_binary(access_token) do
    access_token
    |> then(&:crypto.hash(:sha512, &1))
    |> binary_part(0, 32)
    |> Base.url_encode64(padding: false)
  end

  defp validate_public_keys(keys) do
    Enum.reduce_while(keys, {:ok, []}, fn key, {:ok, kids} ->
      case validate_public_key(key) do
        {:ok, kid, _jwk} -> {:cont, {:ok, [kid | kids]}}
        {:error, error} -> {:halt, {:error, error}}
      end
    end)
  end

  defp validate_public_key(key) when is_map(key) do
    with true <- Enum.all?(Map.keys(key), &is_binary/1),
         :ok <- reject_private_members(key),
         "RSA" <- Map.get(key, "kty"),
         kid when is_binary(kid) and kid != "" <- Map.get(key, "kid"),
         n when is_binary(n) and n != "" <- Map.get(key, "n"),
         e when is_binary(e) and e != "" <- Map.get(key, "e"),
         true <- Map.get(key, "alg") in [nil, "RS512"],
         {:ok, modulus} <- decode_unsigned(n),
         {:ok, exponent} <- decode_unsigned(e),
         true <- valid_rsa_exponent?(exponent, modulus),
         true <- integer_bit_length(modulus) >= @minimum_rsa_bits,
         %JOSE.JWK{} = jwk <- JOSE.JWK.from_map(key) do
      {:ok, kid, jwk}
    else
      false -> {:error, :jwks_invalid}
      {:error, :jwks_contains_private_material} = error -> error
      _other -> {:error, :jwks_invalid}
    end
  rescue
    _error -> {:error, :jwks_invalid}
  catch
    _kind, _reason -> {:error, :jwks_invalid}
  end

  defp validate_public_key(_key), do: {:error, :jwks_invalid}

  defp reject_private_members(key) do
    if Enum.any?(@forbidden_public_members, &Map.has_key?(key, &1)) do
      {:error, :jwks_contains_private_material}
    else
      :ok
    end
  end

  defp compact_segments(token) do
    case String.split(token, ".", trim: false) do
      [header, payload, signature] when header != "" and payload != "" ->
        {:ok, header, payload, signature}

      _other ->
        {:error, :malformed_token}
    end
  end

  defp decode_json_segment(segment) do
    with {:ok, decoded} <- Base.url_decode64(segment, padding: false),
         {:ok, value} when is_map(value) <- Jason.decode(decoded) do
      {:ok, value}
    else
      _failure -> {:error, :malformed_token}
    end
  end

  defp require_rs512(%{"alg" => "RS512", "kid" => kid}) when is_binary(kid) and kid != "",
    do: :ok

  defp require_rs512(%{"alg" => "RS512"}), do: {:error, :malformed_token}
  defp require_rs512(%{"alg" => _other}), do: {:error, :algorithm_not_allowed}
  defp require_rs512(_header), do: {:error, :malformed_token}

  defp validate_payload_segment(payload) do
    case decode_json_segment(payload) do
      {:ok, _claims} -> :ok
      {:error, _reason} -> {:error, :malformed_token}
    end
  end

  defp validate_signature_segment("") do
    {:error, :malformed_token}
  end

  defp validate_signature_segment(signature) do
    case Base.url_decode64(signature, padding: false) do
      {:ok, decoded} when byte_size(decoded) > 0 -> :ok
      _failure -> {:error, :malformed_token}
    end
  end

  defp select_current_key(keys, kid) do
    case Enum.filter(keys, &(is_map(&1) and Map.get(&1, "kid") == kid)) do
      [] -> {:error, :signing_key_not_found}
      [key] -> {:ok, key}
      _keys -> {:error, :ambiguous_signing_key}
    end
  end

  defp verification_key(key_map) do
    case validate_public_key(key_map) do
      {:ok, _kid, jwk} -> {:ok, jwk}
      {:error, _reason} -> {:error, :signing_key_invalid}
    end
  end

  defp verify_signature(public_jwk, token) do
    case JOSE.JWT.verify_strict(public_jwk, ["RS512"], token) do
      {true, %JOSE.JWT{fields: claims}, _jws} when is_map(claims) -> {:ok, claims}
      _failure -> {:error, :signature_invalid}
    end
  rescue
    _error -> {:error, :signature_invalid}
  catch
    _kind, _reason -> {:error, :signature_invalid}
  end

  defp verification_context(expected) do
    with issuer when is_binary(issuer) and issuer != "" <- Map.get(expected, :issuer),
         audience when is_binary(audience) and audience != "" <- Map.get(expected, :audience),
         nonce when is_binary(nonce) and nonce != "" <- Map.get(expected, :nonce),
         access_token when is_binary(access_token) and access_token != "" <-
           Map.get(expected, :access_token),
         now when is_integer(now) <- Map.get(expected, :now, System.system_time(:second)),
         skew when is_integer(skew) and skew >= 0 <-
           Map.get(expected, :clock_skew_seconds, 0) do
      {:ok,
       %{
         issuer: issuer,
         audience: audience,
         nonce: nonce,
         access_token_hash: access_token_hash(access_token),
         now: now,
         skew: skew
       }}
    else
      _failure -> {:error, :verification_context_invalid}
    end
  end

  defp validate_claims(claims, context) do
    if identity_claims_valid?(claims, context) and temporal_claims_valid?(claims, context) do
      :ok
    else
      {:error, :claims_invalid}
    end
  end

  defp identity_claims_valid?(claims, context) do
    Map.get(claims, "iss") == context.issuer and
      audience_matches?(Map.get(claims, "aud"), context.audience) and
      Map.get(claims, "nonce") == context.nonce and
      Map.get(claims, "at_hash") == context.access_token_hash
  end

  defp temporal_claims_valid?(claims, context) do
    iat = Map.get(claims, "iat")
    exp = Map.get(claims, "exp")

    is_integer(iat) and iat > 0 and iat <= context.now + context.skew and
      is_integer(exp) and exp > context.now - context.skew and exp > iat
  end

  defp audience_matches?(audience, expected) when is_binary(audience), do: audience == expected

  defp audience_matches?(audience, expected) when is_list(audience),
    do: expected in audience

  defp audience_matches?(_audience, _expected), do: false

  defp decode_unsigned(encoded) do
    case Base.url_decode64(encoded, padding: false) do
      {:ok, binary} when byte_size(binary) > 0 -> {:ok, :binary.decode_unsigned(binary)}
      _failure -> {:error, :jwks_invalid}
    end
  end

  defp valid_rsa_exponent?(exponent, modulus)
       when is_integer(exponent) and is_integer(modulus),
       do: exponent >= 3 and exponent < modulus and rem(exponent, 2) == 1

  defp valid_rsa_exponent?(_exponent, _modulus), do: false

  defp integer_bit_length(integer) when is_integer(integer) and integer > 0,
    do: integer_bit_length(integer, 0)

  defp integer_bit_length(_integer), do: 0

  defp integer_bit_length(0, bits), do: bits
  defp integer_bit_length(integer, bits), do: integer_bit_length(bsr(integer, 1), bits + 1)
end
