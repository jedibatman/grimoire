defmodule Grimoire.Oauth.SigningCredentialAudit do
  @moduledoc """
  Performs a secret-free audit of persisted OAuth/OIDC signing credentials.

  The caller owns the database transaction. This module neither opens nor
  changes a transaction, which lets the no-start audit and offline rotation use
  the same query-only seam with their respective read-only and write locks.
  """

  import Ecto.Query, warn: false

  alias Boruta.Ecto.Client
  alias Boruta.Ecto.Scope
  alias Boruta.Ecto.Token
  alias Boruta.Oauth.Client.Crypto
  alias Grimoire.Oauth.SigningCredentials
  alias Grimoire.Repo

  @minimum_rsa_bits 2048
  @rsa_algorithms ~w(RS256 RS384 RS512)

  @issue_codes [
    :duplicate_key_id,
    :key_pair_mismatch,
    :private_key_malformed,
    :private_key_missing_private_material,
    :private_key_not_rsa,
    :public_key_contains_private_material,
    :public_key_malformed,
    :public_key_not_canonical,
    :public_key_not_rsa,
    :rsa_key_too_weak,
    :signing_algorithm_incompatible,
    :signing_credential_invalid,
    :signing_key_id_mismatch,
    :signing_key_id_unresolvable,
    :signing_self_test_failed
  ]

  @strength_buckets [
    :rsa_1024,
    :rsa_2048,
    :rsa_3072,
    :rsa_other_below_minimum,
    :rsa_other_accepted,
    :unknown
  ]

  @type status :: :pass | :fail
  @type report :: %{
          required(:status) => status(),
          required(:client_count) => non_neg_integer(),
          required(:compliant_client_count) => non_neg_integer(),
          required(:noncompliant_client_count) => non_neg_integer(),
          required(:expected_seeded_client_present?) => boolean(),
          required(:unexpected_client_count) => non_neg_integer(),
          required(:scope_count) => non_neg_integer(),
          required(:expected_scope_count) => non_neg_integer(),
          required(:present_expected_scope_count) => non_neg_integer(),
          required(:unexpected_scope_count) => non_neg_integer(),
          required(:expected_scopes_exact?) => boolean(),
          required(:expected_client_scope_count) => non_neg_integer(),
          required(:expected_client_scope_join_row_count) => non_neg_integer(),
          required(:expected_client_scopes_exact?) => boolean(),
          required(:oauth_token_count) => non_neg_integer(),
          required(:oauth_token_type_counts) => %{
            required(:access_token) => non_neg_integer(),
            required(:authorization_code) => non_neg_integer(),
            required(:refresh_bearing) => non_neg_integer(),
            required(:other) => non_neg_integer()
          },
          required(:tokens) => %{
            required(:total) => non_neg_integer(),
            required(:access) => non_neg_integer(),
            required(:code) => non_neg_integer(),
            required(:refresh_bearing) => non_neg_integer()
          },
          required(:strength_buckets) => %{required(atom()) => non_neg_integer()},
          required(:issue_counts) => %{required(atom()) => non_neg_integer()},
          required(:all_pairs_valid?) => boolean(),
          required(:all_algorithms_compatible?) => boolean(),
          required(:all_keys_minimum_strength?) => boolean(),
          required(:all_key_ids_consistent?) => boolean(),
          required(:key_ids_unique?) => boolean()
        }

  @doc """
  Audits every persisted client using the caller's active transaction.

  Results contain only fixed atoms, booleans, and aggregate counts. Client
  identifiers, key identifiers, key material, token values, and database
  details never leave this seam.
  """
  @spec audit_in_transaction(module()) ::
          {:ok, report()} | {:error, :transaction_required | :audit_query_failed, report()}
  def audit_in_transaction(repo \\ Repo) do
    if repo.in_transaction?() do
      audit(repo)
    else
      {:error, :transaction_required, empty_report()}
    end
  rescue
    _error -> {:error, :audit_query_failed, empty_report()}
  catch
    _kind, _reason -> {:error, :audit_query_failed, empty_report()}
  end

  defp audit(repo) do
    expected_client_id = Application.get_env(:grimoire, :oidc_self_client_id)

    expected_scopes =
      :grimoire
      |> Application.get_env(:initial_oauth_scopes, [])
      |> Enum.filter(&is_binary/1)
      |> MapSet.new()

    clients =
      repo.all(
        from(client in Client,
          select: {
            client.id,
            client.public_key,
            client.private_key,
            client.id_token_signature_alg,
            client.id_token_kid,
            client.userinfo_signed_response_alg
          }
        ),
        log: false,
        telemetry_event: false
      )

    analyses = Enum.map(clients, &analyze_client/1)
    analyses = mark_duplicate_key_ids(analyses)
    scope_inventory = scope_inventory(repo, expected_client_id, expected_scopes)
    token_inventory = token_inventory(repo)

    report =
      build_report(
        clients,
        analyses,
        expected_client_id,
        expected_scopes,
        scope_inventory,
        token_inventory
      )

    if report.status == :pass do
      {:ok, report}
    else
      {:error, :noncompliant_signing_credentials, report}
    end
  end

  defp analyze_client(
         {_id, public_key, private_key, id_token_algorithm, id_token_kid, userinfo_algorithm}
       ) do
    pair = %{public_key: public_key, private_key: private_key}

    assessment =
      SigningCredentials.assess_pair(pair,
        algorithm: id_token_algorithm,
        id_token_kid: id_token_kid
      )

    derived_key_id =
      if assessment.private_key_valid, do: derived_key_id(private_key), else: nil

    effective_key_id = effective_key_id(derived_key_id, id_token_kid)
    assessment_issues = normalize_assessment_issues(assessment.issues)

    supplementary_issues =
      []
      |> maybe_add_issue(
        not rsa_algorithm_compatible?(id_token_algorithm),
        :signing_algorithm_incompatible
      )
      |> maybe_add_issue(
        not is_nil(userinfo_algorithm) and
          not rsa_algorithm_compatible?(userinfo_algorithm),
        :signing_algorithm_incompatible
      )
      |> maybe_add_issue(is_nil(effective_key_id), :signing_key_id_unresolvable)

    %{
      jwks_key_id: derived_key_id,
      issues: Enum.uniq(assessment_issues ++ supplementary_issues),
      strength_bucket: strength_bucket(assessment.modulus_bits)
    }
  end

  defp mark_duplicate_key_ids(analyses) do
    key_id_counts =
      analyses
      |> Enum.map(& &1.jwks_key_id)
      |> Enum.reject(&is_nil/1)
      |> Enum.frequencies()

    Enum.map(analyses, fn analysis ->
      if is_binary(analysis.jwks_key_id) and
           Map.get(key_id_counts, analysis.jwks_key_id, 0) > 1 do
        %{analysis | issues: Enum.uniq([:duplicate_key_id | analysis.issues])}
      else
        analysis
      end
    end)
  end

  defp scope_inventory(repo, expected_client_id, expected_scopes) do
    scope_names =
      repo.all(from(scope in Scope, select: scope.name),
        log: false,
        telemetry_event: false
      )

    scope_set = MapSet.new(scope_names)

    expected_client_scope_names =
      repo.all(
        from(client in Client,
          join: scope in assoc(client, :authorized_scopes),
          where: client.id == ^expected_client_id,
          select: scope.name
        ),
        log: false,
        telemetry_event: false
      )

    expected_client_scope_set = MapSet.new(expected_client_scope_names)
    expected_client_scope_join_row_count = length(expected_client_scope_names)

    %{
      scope_count: MapSet.size(scope_set),
      present_expected_scope_count: MapSet.size(MapSet.intersection(scope_set, expected_scopes)),
      unexpected_scope_count: MapSet.size(MapSet.difference(scope_set, expected_scopes)),
      expected_scopes_exact?: MapSet.equal?(scope_set, expected_scopes),
      expected_client_scope_count: MapSet.size(expected_client_scope_set),
      expected_client_scope_join_row_count: expected_client_scope_join_row_count,
      expected_client_scopes_exact?:
        MapSet.equal?(expected_client_scope_set, expected_scopes) and
          expected_client_scope_join_row_count == MapSet.size(expected_scopes)
    }
  end

  defp token_inventory(repo) do
    type_counts =
      repo.all(
        from(token in Token,
          group_by: token.type,
          select: {token.type, count(token.id)}
        ),
        log: false,
        telemetry_event: false
      )

    access_token_count = count_type(type_counts, "access_token")
    authorization_code_count = count_type(type_counts, "code")
    total = Enum.reduce(type_counts, 0, fn {_type, count}, sum -> sum + count end)

    refresh_bearing_count =
      repo.one(
        from(token in Token,
          where: not is_nil(token.refresh_token) and token.refresh_token != "",
          select: count(token.id)
        ),
        log: false,
        telemetry_event: false
      )

    %{
      oauth_token_count: total,
      oauth_token_type_counts: %{
        access_token: access_token_count,
        authorization_code: authorization_code_count,
        refresh_bearing: refresh_bearing_count,
        other: total - access_token_count - authorization_code_count
      },
      tokens: %{
        total: total,
        access: access_token_count,
        code: authorization_code_count,
        refresh_bearing: refresh_bearing_count
      }
    }
  end

  defp build_report(
         clients,
         analyses,
         expected_client_id,
         expected_scopes,
         scope_inventory,
         token_inventory
       ) do
    client_count = length(clients)
    compliant_client_count = Enum.count(analyses, &(&1.issues == []))
    noncompliant_client_count = client_count - compliant_client_count

    expected_client_count =
      Enum.count(clients, fn {id, _, _, _, _, _} -> id == expected_client_id end)

    issue_counts = count_values(analyses, :issues, @issue_codes)
    strength_buckets = count_values(analyses, :strength_bucket, @strength_buckets)

    Map.merge(
      %{
        status: if(noncompliant_client_count == 0, do: :pass, else: :fail),
        client_count: client_count,
        compliant_client_count: compliant_client_count,
        noncompliant_client_count: noncompliant_client_count,
        expected_seeded_client_present?: expected_client_count == 1,
        unexpected_client_count: client_count - expected_client_count,
        expected_scope_count: MapSet.size(expected_scopes),
        strength_buckets: strength_buckets,
        issue_counts: issue_counts,
        all_pairs_valid?: all_pairs_valid?(analyses),
        all_algorithms_compatible?: issue_counts.signing_algorithm_incompatible == 0,
        all_keys_minimum_strength?: all_keys_minimum_strength?(analyses),
        all_key_ids_consistent?:
          issue_counts.signing_key_id_mismatch == 0 and
            issue_counts.signing_key_id_unresolvable == 0,
        key_ids_unique?: issue_counts.duplicate_key_id == 0
      },
      Map.merge(scope_inventory, token_inventory)
    )
  end

  defp empty_report do
    Map.merge(
      %{
        status: :fail,
        client_count: 0,
        compliant_client_count: 0,
        noncompliant_client_count: 0,
        expected_seeded_client_present?: false,
        unexpected_client_count: 0,
        scope_count: 0,
        expected_scope_count: 0,
        present_expected_scope_count: 0,
        unexpected_scope_count: 0,
        expected_scopes_exact?: false,
        expected_client_scope_count: 0,
        expected_client_scope_join_row_count: 0,
        expected_client_scopes_exact?: false,
        oauth_token_count: 0,
        oauth_token_type_counts: %{
          access_token: 0,
          authorization_code: 0,
          refresh_bearing: 0,
          other: 0
        },
        tokens: %{total: 0, access: 0, code: 0, refresh_bearing: 0},
        all_pairs_valid?: false,
        all_algorithms_compatible?: false,
        all_keys_minimum_strength?: false,
        all_key_ids_consistent?: false,
        key_ids_unique?: false
      },
      %{
        issue_counts: zero_counts(@issue_codes),
        strength_buckets: zero_counts(@strength_buckets)
      }
    )
  end

  defp all_pairs_valid?(analyses) do
    pair_issue_codes =
      @issue_codes --
        [
          :duplicate_key_id,
          :rsa_key_too_weak,
          :signing_algorithm_incompatible,
          :signing_key_id_mismatch,
          :signing_key_id_unresolvable
        ]

    Enum.all?(analyses, fn analysis ->
      Enum.all?(analysis.issues, &(&1 not in pair_issue_codes))
    end)
  end

  defp all_keys_minimum_strength?(analyses) do
    Enum.all?(analyses, fn analysis ->
      analysis.strength_bucket in [:rsa_2048, :rsa_3072, :rsa_other_accepted]
    end)
  end

  defp count_values(analyses, field, keys) when field == :issues do
    Enum.reduce(analyses, zero_counts(keys), fn analysis, counts ->
      Enum.reduce(analysis.issues, counts, fn issue, issue_counts ->
        Map.update!(issue_counts, issue, &(&1 + 1))
      end)
    end)
  end

  defp count_values(analyses, :strength_bucket, keys) do
    Enum.reduce(analyses, zero_counts(keys), fn analysis, counts ->
      Map.update!(counts, analysis.strength_bucket, &(&1 + 1))
    end)
  end

  defp zero_counts(keys), do: Map.new(keys, &{&1, 0})

  defp count_type(type_counts, expected_type) do
    case List.keyfind(type_counts, expected_type, 0) do
      {^expected_type, count} -> count
      nil -> 0
    end
  end

  defp maybe_add_issue(issues, true, issue), do: [issue | issues]
  defp maybe_add_issue(issues, false, _issue), do: issues

  defp effective_key_id(derived_key_id, nil), do: derived_key_id

  defp effective_key_id(derived_key_id, key_id)
       when is_binary(derived_key_id) and is_binary(key_id) and key_id == derived_key_id,
       do: derived_key_id

  defp effective_key_id(_derived_key_id, _key_id), do: nil

  defp derived_key_id(private_key) when is_binary(private_key) do
    case Crypto.kid_from_private_key(private_key) do
      key_id when is_binary(key_id) and key_id != "" -> key_id
      _other -> nil
    end
  rescue
    _error -> nil
  catch
    _kind, _reason -> nil
  end

  defp derived_key_id(_private_key), do: nil

  defp strength_bucket(1024), do: :rsa_1024
  defp strength_bucket(2048), do: :rsa_2048
  defp strength_bucket(3072), do: :rsa_3072

  defp strength_bucket(bits)
       when is_integer(bits) and bits > 0 and bits < @minimum_rsa_bits,
       do: :rsa_other_below_minimum

  defp strength_bucket(bits)
       when is_integer(bits) and bits >= @minimum_rsa_bits,
       do: :rsa_other_accepted

  defp strength_bucket(_bits), do: :unknown

  defp normalize_assessment_issues(issues) when is_list(issues) do
    issues
    |> Enum.map(fn
      issue when issue in @issue_codes -> issue
      _issue -> :signing_credential_invalid
    end)
    |> Enum.uniq()
  end

  defp normalize_assessment_issues(_issues), do: [:signing_credential_invalid]

  defp rsa_algorithm_compatible?(algorithm), do: algorithm in @rsa_algorithms
end
