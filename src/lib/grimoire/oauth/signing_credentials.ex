defmodule Grimoire.Oauth.SigningCredentials do
  @moduledoc """
  Owns generation and validation of OAuth/OIDC signing credentials.

  Boruta's default client changeset generates an undersized key. This module is
  the only repository-owned seam allowed to compose that changeset: it replaces
  the transient default with an explicitly generated, validated pair before the
  surrounding transaction can insert the client.

  Error results are fixed atoms. Callers must not inspect JOSE keys, PEM values,
  client changesets, or repository errors when reporting a failure.
  """

  alias Boruta.Ecto.Client
  alias Boruta.Oauth.Client.Crypto
  alias Ecto.Multi

  @generated_rsa_bits 3072
  @minimum_rsa_bits 2048
  @public_exponent 65_537
  @rsa_algorithms ~w(RS256 RS384 RS512)
  @rsa_public_members MapSet.new(~w(e kty n))
  @private_or_symmetric_members ~w(d p q dp dq qi oth k)
  @self_test_payload "grimoire-signing-credential-self-test-v1"
  @telemetry_operation :signing_credential_client_creation

  @type pair :: %{required(:public_key) => binary(), required(:private_key) => binary()}
  @type validation :: %{
          required(:modulus_bits) => pos_integer(),
          required(:public_exponent) => pos_integer(),
          required(:kid) => binary()
        }
  @type assessment_state :: boolean() | :not_required | :unknown
  @type assessment :: %{
          required(:algorithm_compatible) => boolean(),
          required(:generated_parameters_valid) => assessment_state(),
          required(:issues) => [error_code()],
          required(:kid_override_consistent) => assessment_state(),
          required(:kid_unique) => assessment_state(),
          required(:modulus_bits) => non_neg_integer() | nil,
          required(:pair_matches) => assessment_state(),
          required(:private_key_valid) => boolean(),
          required(:public_exponent_standard) => assessment_state(),
          required(:public_key_valid) => boolean(),
          required(:self_test_passed) => assessment_state(),
          required(:strength) => :below_minimum | :compliant | :unknown
        }

  @type error_code ::
          :client_changeset_failed
          | :client_creation_failed
          | :duplicate_key_id
          | :generated_key_parameters_invalid
          | :key_pair_mismatch
          | :private_key_malformed
          | :private_key_missing_private_material
          | :private_key_not_rsa
          | :public_key_contains_private_material
          | :public_key_malformed
          | :public_key_not_canonical
          | :public_key_not_rsa
          | :rsa_key_too_weak
          | :signing_algorithm_incompatible
          | :signing_credential_invalid
          | :signing_key_generation_failed
          | :signing_key_id_mismatch
          | :signing_self_test_failed

  @doc "Returns the repository generation target in bits."
  @spec generated_rsa_bits() :: pos_integer()
  def generated_rsa_bits, do: @generated_rsa_bits

  @doc "Returns the minimum accepted persisted RSA modulus size in bits."
  @spec minimum_rsa_bits() :: pos_integer()
  def minimum_rsa_bits, do: @minimum_rsa_bits

  @doc """
  Generates and validates a new RSA-3,072/e=65,537 signing pair.

  The returned PEM values exist only in memory until a caller passes them to a
  repository operation. Generation failures never include key material.
  """
  @spec generate_pair() :: {:ok, pair()} | {:error, error_code()}
  def generate_pair do
    private_jwk = JOSE.JWK.generate_key({:rsa, @generated_rsa_bits, @public_exponent})
    public_jwk = JOSE.JWK.to_public(private_jwk)

    {_public_type, public_key} = JOSE.JWK.to_pem(public_jwk)
    {_private_type, private_key} = JOSE.JWK.to_pem(private_jwk)
    pair = %{public_key: public_key, private_key: private_key}

    case validate_pair(pair, algorithm: "RS512", generated: true) do
      {:ok, _validation} -> {:ok, pair}
      {:error, _error} -> {:error, :signing_key_generation_failed}
    end
  rescue
    _error -> {:error, :signing_key_generation_failed}
  catch
    _kind, _reason -> {:error, :signing_key_generation_failed}
  end

  @doc """
  Parses a single canonical public RSA PEM value.

  Private RSA parameters and symmetric key material are rejected even when the
  underlying JOSE library can parse the supplied value.
  """
  @spec parse_public_key(binary()) :: {:ok, JOSE.JWK.t()} | {:error, error_code()}
  def parse_public_key(pem) when is_binary(pem) do
    with :ok <- ensure_single_pem_entry(pem, :public_key_malformed),
         {:ok, jwk} <- parse_pem(pem, :public_key_malformed),
         {:ok, jwk_map} <- jwk_map(jwk, :public_key_malformed),
         :ok <- ensure_public_rsa_map(jwk_map),
         {:ok, {_modulus, _exponent}} <- rsa_public_components(jwk, :public_key_not_rsa) do
      {:ok, jwk}
    end
  rescue
    _error -> {:error, :public_key_malformed}
  catch
    _kind, _reason -> {:error, :public_key_malformed}
  end

  def parse_public_key(_pem), do: {:error, :public_key_malformed}

  @doc "Parses a single private RSA PEM value and requires private key material."
  @spec parse_private_key(binary()) :: {:ok, JOSE.JWK.t()} | {:error, error_code()}
  def parse_private_key(pem) when is_binary(pem) do
    with :ok <- ensure_single_pem_entry(pem, :private_key_malformed),
         {:ok, jwk} <- parse_pem(pem, :private_key_malformed),
         {:ok, jwk_map} <- jwk_map(jwk, :private_key_malformed),
         :ok <- ensure_private_rsa_map(jwk_map),
         :ok <- ensure_rsa_private_record(jwk) do
      {:ok, jwk}
    end
  rescue
    _error -> {:error, :private_key_malformed}
  catch
    _kind, _reason -> {:error, :private_key_malformed}
  end

  def parse_private_key(_pem), do: {:error, :private_key_malformed}

  @doc """
  Assesses every independently reachable signing-pair invariant.

  Unlike `validate_pair/2`, assessment does not stop at the first issue. A weak
  but otherwise functional pair therefore still completes algorithm, RS512
  self-test, override, duplicate-id, and generated-parameter checks. The result
  contains only booleans, strength metadata, and fixed issue atoms; it never
  returns PEM, JWK parameters, or an effective key identifier.
  """
  @spec assess_pair(pair(), keyword()) :: assessment()
  def assess_pair(pair, opts \\ [])

  def assess_pair(pair, opts) when is_map(pair) and is_list(opts) do
    public_key = pair_value(pair, :public_key)
    private_key = pair_value(pair, :private_key)
    {public_jwk, public_issue} = assess_public_key(public_key)
    {private_jwk, private_issue} = assess_private_key(private_key)
    public_components = assessed_components(public_jwk, :public_key_not_rsa)
    private_components = assessed_components(private_jwk, :private_key_not_rsa)

    pair_matches = pair_matches(public_components, private_components)
    {modulus_bits, public_exponent} = assessed_public_parameters(public_components)
    strength = strength(modulus_bits)

    generated_parameters_valid =
      generated_parameters_valid(modulus_bits, public_exponent, opts)

    algorithm_compatible =
      ensure_rsa_algorithm(Keyword.get(opts, :algorithm, "RS512")) == :ok

    self_test_passed = assessed_self_test(private_jwk, public_jwk)
    derived_kid = assessed_kid(private_jwk, private_key)

    kid_override_consistent =
      assessed_kid_override(derived_kid, Keyword.get(opts, :id_token_kid))

    kid_unique = assessed_kid_uniqueness(derived_kid, Keyword.get(opts, :known_kids, []))

    issues =
      []
      |> append_issue(public_issue)
      |> append_issue(private_issue)
      |> append_failed(pair_matches, :key_pair_mismatch)
      |> append_failed(strength != :below_minimum, :rsa_key_too_weak)
      |> append_failed(generated_parameters_valid, :generated_key_parameters_invalid)
      |> append_failed(algorithm_compatible, :signing_algorithm_incompatible)
      |> append_failed(self_test_passed, :signing_self_test_failed)
      |> append_failed(kid_override_consistent, :signing_key_id_mismatch)
      |> append_failed(kid_unique, :duplicate_key_id)
      |> Enum.uniq()

    %{
      algorithm_compatible: algorithm_compatible,
      generated_parameters_valid: generated_parameters_valid,
      issues: issues,
      kid_override_consistent: kid_override_consistent,
      kid_unique: kid_unique,
      modulus_bits: modulus_bits,
      pair_matches: pair_matches,
      private_key_valid: not is_nil(private_jwk),
      public_exponent_standard: assessed_public_exponent(public_exponent),
      public_key_valid: not is_nil(public_jwk),
      self_test_passed: self_test_passed,
      strength: strength
    }
  rescue
    _error -> invalid_assessment()
  catch
    _kind, _reason -> invalid_assessment()
  end

  def assess_pair(_pair, _opts), do: invalid_assessment()

  @doc """
  Validates a signing pair without persisting or logging it.

  Options:

    * `:algorithm` - configured signing algorithm; defaults to `RS512`
    * `:id_token_kid` - optional Boruta override, which must equal the derived id
    * `:known_kids` - effective ids already present in the current population
    * `:generated` - when true, requires exactly RSA-3,072/e=65,537
  """
  @spec validate_pair(pair(), keyword()) :: {:ok, validation()} | {:error, error_code()}
  def validate_pair(pair, opts \\ [])

  def validate_pair(pair, opts) when is_map(pair) and is_list(opts) do
    assessment = assess_pair(pair, opts)

    case assessment do
      %{issues: [], modulus_bits: modulus_bits} ->
        private_key = pair_value(pair, :private_key)

        {:ok,
         %{
           modulus_bits: modulus_bits,
           public_exponent: assessed_exponent(pair),
           kid: Crypto.kid_from_private_key(private_key)
         }}

      %{issues: [issue | _issues]} ->
        {:error, issue}
    end
  rescue
    _error -> {:error, :signing_credential_invalid}
  catch
    _kind, _reason -> {:error, :signing_credential_invalid}
  end

  def validate_pair(_pair, _opts), do: {:error, :signing_credential_invalid}

  @doc "Validates separate public and private PEM values."
  @spec validate_pair(binary(), binary(), keyword()) ::
          {:ok, validation()} | {:error, error_code()}
  def validate_pair(public_key, private_key, opts) when is_list(opts) do
    validate_pair(%{public_key: public_key, private_key: private_key}, opts)
  end

  @doc """
  Applies an explicit validated pair through Boruta's key-pair changeset.

  This is the sole repository-owned call site for `Client.key_pair_changeset/2`.
  """
  @spec explicit_pair_changeset(Client.t() | Ecto.Changeset.t(), pair(), keyword()) ::
          {:ok, Ecto.Changeset.t()} | {:error, error_code()}
  def explicit_pair_changeset(client_or_changeset, pair, opts \\ []) do
    with {:ok, _validation} <- validate_pair(pair, opts) do
      attrs = %{
        public_key: pair_value(pair, :public_key),
        private_key: pair_value(pair, :private_key)
      }

      {:ok, Client.key_pair_changeset(client_or_changeset, attrs)}
    end
  rescue
    _error -> {:error, :client_changeset_failed}
  catch
    _kind, _reason -> {:error, :client_changeset_failed}
  end

  @doc """
  Builds a Boruta client changeset whose transient default pair is replaced by
  an explicit generated-strength pair before insertion.

  Call this only within the transaction that will insert the client. Prefer
  `create_client/1` for normal repository-owned provisioning.
  """
  @spec client_changeset(map(), pair()) ::
          {:ok, Ecto.Changeset.t()} | {:error, error_code()}
  def client_changeset(attrs, pair) when is_map(attrs) and is_map(pair) do
    id_token_algorithm = attr(attrs, :id_token_signature_alg, "RS512")
    userinfo_algorithm = attr(attrs, :userinfo_signed_response_alg, nil)

    validation_opts = [
      algorithm: id_token_algorithm,
      id_token_kid: attr(attrs, :id_token_kid, nil),
      generated: true
    ]

    with :ok <- ensure_rsa_algorithm(id_token_algorithm),
         :ok <- ensure_optional_rsa_algorithm(userinfo_algorithm),
         {:ok, _validation} <- validate_pair(pair, validation_opts),
         changeset <- Client.create_changeset(%Client{}, attrs),
         {:ok, changeset} <- explicit_pair_changeset(changeset, pair, validation_opts) do
      {:ok, changeset}
    end
  rescue
    _error -> {:error, :client_changeset_failed}
  catch
    _kind, _reason -> {:error, :client_changeset_failed}
  end

  def client_changeset(_attrs, _pair), do: {:error, :client_changeset_failed}

  @doc """
  Creates a Boruta client with an explicit strong pair in one transaction.

  Pair generation, Boruta changeset composition, strong-pair replacement, and
  insertion all execute inside one `Ecto.Multi` operation. Any failure rolls
  back and is reduced to the fixed `:client_creation_failed` result.

  The optional `:pair_generator` dependency is reserved for fault-injection
  tests. Its result traverses the same generated-strength validation and cannot
  bypass the explicit-pair checks. The optional `:telemetry_ref` accepts only
  an opaque reference and exists solely to correlate secret-free test evidence.
  """
  @spec create_client(map(), keyword()) ::
          {:ok, Client.t()} | {:error, :client_creation_failed}
  def create_client(attrs, opts \\ [])

  def create_client(attrs, opts) when is_map(attrs) and is_list(opts) do
    pair_generator = Keyword.get(opts, :pair_generator, &generate_pair/0)
    telemetry_options = telemetry_options(opts)

    multi =
      Multi.new()
      |> Multi.run(:client, fn repo, _changes ->
        with {:ok, pair} <- invoke_pair_generator(pair_generator),
             {:ok, changeset} <- client_changeset(attrs, pair),
             {:ok, client} <-
               repo.insert(changeset,
                 log: false,
                 telemetry_event: false,
                 telemetry_options: telemetry_options
               ) do
          {:ok, client}
        else
          _failure -> {:error, :client_creation_failed}
        end
      end)

    case Boruta.Config.repo().transaction(multi,
           log: false,
           telemetry_options: telemetry_options
         ) do
      {:ok, %{client: client}} -> {:ok, client}
      _failure -> {:error, :client_creation_failed}
    end
  rescue
    _error -> {:error, :client_creation_failed}
  catch
    _kind, _reason -> {:error, :client_creation_failed}
  end

  def create_client(_attrs, _opts), do: {:error, :client_creation_failed}

  defp telemetry_options(opts) do
    case Keyword.get(opts, :telemetry_ref) do
      reference when is_reference(reference) ->
        [grimoire_operation: @telemetry_operation, signing_credentials_test_ref: reference]

      _other ->
        [grimoire_operation: @telemetry_operation]
    end
  end

  defp pair_value(pair, key) do
    Map.get(pair, key, Map.get(pair, Atom.to_string(key)))
  end

  defp attr(attrs, key, default) do
    Map.get(attrs, key, Map.get(attrs, Atom.to_string(key), default))
  end

  defp assess_public_key(public_key) when is_binary(public_key) do
    case parse_public_key(public_key) do
      {:ok, jwk} -> {jwk, nil}
      {:error, issue} -> {nil, issue}
    end
  end

  defp assess_public_key(_public_key), do: {nil, :public_key_malformed}

  defp assess_private_key(private_key) when is_binary(private_key) do
    case parse_private_key(private_key) do
      {:ok, jwk} -> {jwk, nil}
      {:error, issue} -> {nil, issue}
    end
  end

  defp assess_private_key(_private_key), do: {nil, :private_key_malformed}

  defp assessed_components(nil, _error), do: nil

  defp assessed_components(jwk, error) do
    case rsa_public_components(jwk, error) do
      {:ok, components} -> components
      {:error, _issue} -> nil
    end
  end

  defp pair_matches({modulus, exponent}, {modulus, exponent}), do: true
  defp pair_matches({_public_n, _public_e}, {_private_n, _private_e}), do: false
  defp pair_matches(_public, _private), do: :unknown

  defp assessed_public_parameters({modulus, exponent}) do
    {integer_bit_length(modulus), exponent}
  end

  defp assessed_public_parameters(_components), do: {nil, nil}

  defp strength(nil), do: :unknown
  defp strength(bits) when bits < @minimum_rsa_bits, do: :below_minimum
  defp strength(_bits), do: :compliant

  defp generated_parameters_valid(bits, exponent, opts) do
    case Keyword.get(opts, :generated, false) do
      false -> :not_required
      true when is_nil(bits) or is_nil(exponent) -> :unknown
      true -> bits == @generated_rsa_bits and exponent == @public_exponent
      _other -> :unknown
    end
  end

  defp assessed_self_test(nil, _public_jwk), do: :unknown
  defp assessed_self_test(_private_jwk, nil), do: :unknown

  defp assessed_self_test(private_jwk, public_jwk) do
    signing_self_test(private_jwk, public_jwk) == :ok
  end

  defp assessed_kid(nil, _private_key), do: nil
  defp assessed_kid(_private_jwk, private_key), do: Crypto.kid_from_private_key(private_key)

  defp assessed_kid_override(nil, _override), do: :unknown
  defp assessed_kid_override(_derived_kid, nil), do: true
  defp assessed_kid_override(derived_kid, derived_kid), do: true
  defp assessed_kid_override(_derived_kid, _override), do: false

  defp assessed_kid_uniqueness(nil, _known_kids), do: :unknown

  defp assessed_kid_uniqueness(derived_kid, known_kids) do
    not Enum.member?(known_kids, derived_kid)
  end

  defp assessed_public_exponent(nil), do: :unknown
  defp assessed_public_exponent(@public_exponent), do: true
  defp assessed_public_exponent(_exponent), do: false

  defp assessed_exponent(pair) do
    with public_key when is_binary(public_key) <- pair_value(pair, :public_key),
         {:ok, public_jwk} <- parse_public_key(public_key),
         {:ok, {_modulus, exponent}} <-
           rsa_public_components(public_jwk, :public_key_not_rsa) do
      exponent
    else
      _failure -> raise "validated signing credential lost its public exponent"
    end
  end

  defp append_issue(issues, nil), do: issues
  defp append_issue(issues, issue) when is_atom(issue), do: issues ++ [issue]

  defp append_failed(issues, false, issue), do: issues ++ [issue]
  defp append_failed(issues, _passed_or_unknown, _issue), do: issues

  defp invalid_assessment do
    %{
      algorithm_compatible: false,
      generated_parameters_valid: :unknown,
      issues: [:signing_credential_invalid],
      kid_override_consistent: :unknown,
      kid_unique: :unknown,
      modulus_bits: nil,
      pair_matches: :unknown,
      private_key_valid: false,
      public_exponent_standard: :unknown,
      public_key_valid: false,
      self_test_passed: :unknown,
      strength: :unknown
    }
  end

  defp invoke_pair_generator(pair_generator) when is_function(pair_generator, 0) do
    pair_generator.()
  end

  defp invoke_pair_generator(_pair_generator), do: {:error, :client_creation_failed}

  defp ensure_single_pem_entry(pem, error) do
    case :public_key.pem_decode(pem) do
      [_entry] -> :ok
      _entries -> {:error, error}
    end
  end

  defp parse_pem(pem, error) do
    case JOSE.JWK.from_pem(pem) do
      %JOSE.JWK{} = jwk -> {:ok, jwk}
      _other -> {:error, error}
    end
  end

  defp jwk_map(jwk, error) do
    case JOSE.JWK.to_map(jwk) do
      {_fields, map} when is_map(map) -> {:ok, map}
      map when is_map(map) -> {:ok, map}
      _other -> {:error, error}
    end
  end

  defp ensure_public_rsa_map(jwk_map) do
    keys = jwk_map |> Map.keys() |> Enum.map(&to_string/1) |> MapSet.new()
    key_type = map_value(jwk_map, "kty")

    cond do
      Enum.any?(@private_or_symmetric_members, &map_has_key?(jwk_map, &1)) ->
        {:error, :public_key_contains_private_material}

      key_type != "RSA" ->
        {:error, :public_key_not_rsa}

      not MapSet.equal?(keys, @rsa_public_members) ->
        {:error, :public_key_not_canonical}

      true ->
        :ok
    end
  end

  defp ensure_private_rsa_map(jwk_map) do
    cond do
      map_value(jwk_map, "kty") != "RSA" ->
        {:error, :private_key_not_rsa}

      not map_has_key?(jwk_map, "d") ->
        {:error, :private_key_missing_private_material}

      true ->
        :ok
    end
  end

  defp ensure_rsa_private_record(jwk) do
    case jwk |> JOSE.JWK.to_key() |> unwrap_jose_key() do
      {:RSAPrivateKey, _version, _n, _e, _d, _p, _q, _dp, _dq, _qi, _other} -> :ok
      {:RSAPublicKey, _n, _e} -> {:error, :private_key_missing_private_material}
      _other -> {:error, :private_key_not_rsa}
    end
  end

  defp rsa_public_components(jwk, error) do
    case jwk |> JOSE.JWK.to_public_key() |> unwrap_jose_key() do
      {:RSAPublicKey, modulus, exponent}
      when is_integer(modulus) and modulus > 0 and is_integer(exponent) and exponent > 0 ->
        {:ok, {modulus, exponent}}

      _other ->
        {:error, error}
    end
  end

  defp unwrap_jose_key({fields, key}) when is_map(fields), do: key
  defp unwrap_jose_key(key), do: key

  defp ensure_rsa_algorithm(algorithm) when is_atom(algorithm) do
    algorithm |> Atom.to_string() |> ensure_rsa_algorithm()
  end

  defp ensure_rsa_algorithm(algorithm) when algorithm in @rsa_algorithms, do: :ok
  defp ensure_rsa_algorithm(_algorithm), do: {:error, :signing_algorithm_incompatible}

  defp ensure_optional_rsa_algorithm(nil), do: :ok
  defp ensure_optional_rsa_algorithm(algorithm), do: ensure_rsa_algorithm(algorithm)

  defp signing_self_test(private_jwk, public_jwk) do
    compact =
      private_jwk
      |> JOSE.JWS.sign(@self_test_payload, %{"alg" => "RS512"})
      |> JOSE.JWS.compact()
      |> compact_value()

    case JOSE.JWS.verify_strict(public_jwk, ["RS512"], compact) do
      {true, @self_test_payload, _jws} -> :ok
      _other -> {:error, :signing_self_test_failed}
    end
  rescue
    _error -> {:error, :signing_self_test_failed}
  catch
    _kind, _reason -> {:error, :signing_self_test_failed}
  end

  defp compact_value({_jws, compact}) when is_binary(compact), do: compact
  defp compact_value(compact) when is_binary(compact), do: compact
  defp compact_value(_other), do: nil

  defp map_has_key?(map, key),
    do: Map.has_key?(map, key) or Map.has_key?(map, String.to_atom(key))

  defp map_value(map, key), do: Map.get(map, key, Map.get(map, String.to_atom(key)))

  defp integer_bit_length(integer) when is_integer(integer) and integer > 0 do
    do_integer_bit_length(integer, 0)
  end

  defp do_integer_bit_length(0, bits), do: bits
  defp do_integer_bit_length(integer, bits), do: do_integer_bit_length(div(integer, 2), bits + 1)
end
