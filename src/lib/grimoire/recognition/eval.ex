defmodule Grimoire.Recognition.Eval do
  @moduledoc """
  Deterministic fixture loading and smoke-report helpers for the recognition boundary.
  """

  alias Grimoire.Recognition
  alias Grimoire.Recognition.{Error, Result}

  @fixture_root Path.expand("../../../test/support/fixtures/recognition", __DIR__)

  @type fixture :: map()

  @type expectation :: %{
          type: :match | :no_match,
          oracle_card_id: String.t() | nil,
          name: String.t() | nil,
          failure_reason: String.t() | nil,
          confidence_floor: float() | nil,
          confidence_ceiling: float() | nil
        }

  @type evaluation :: %{
          id: String.t(),
          verdict: :pass | :fail,
          observed: String.t(),
          details: String.t()
        }

  @doc """
  Loads one named dataset from the recognition fixture manifest.

  Accepts `:fixture_root` in `opts` to support focused tests with temporary manifests.
  """
  @spec load_dataset(String.t(), keyword()) :: [fixture()]
  def load_dataset(dataset, opts \\ []) when is_binary(dataset) do
    fixture_root(opts)
    |> Path.join("manifest.json")
    |> File.read!()
    |> Jason.decode!()
    |> get_in(["datasets", dataset])
    |> case do
      fixtures when is_list(fixtures) -> fixtures
      _ -> raise "Recognition dataset was not found: #{dataset}"
    end
  end

  @doc """
  Evaluates a named dataset through the configured recognition boundary.

  Accepts `:fixture_root` in `opts` to support focused tests with temporary manifests.
  """
  @spec evaluate_dataset(String.t(), keyword()) :: %{
          dataset: String.t(),
          results: [evaluation()],
          passed: non_neg_integer(),
          failed: non_neg_integer(),
          success?: boolean(),
          report: String.t()
        }
  def evaluate_dataset(dataset, opts \\ []) do
    fixtures = load_dataset(dataset, opts)

    results = Enum.map(fixtures, &evaluate_fixture(&1, opts))
    total = length(results)
    passed = Enum.count(results, &(&1.verdict == :pass))
    failed = total - passed

    %{
      dataset: dataset,
      results: results,
      passed: passed,
      failed: failed,
      success?: failed == 0,
      report: render_report(dataset, results)
    }
  end

  @doc """
  Renders a human-readable smoke report.
  """
  @spec render_report(String.t(), [evaluation()]) :: String.t()
  def render_report(dataset, results) do
    total = length(results)
    passed = Enum.count(results, &(&1.verdict == :pass))
    failed = total - passed

    [
      "Recognition evaluation report",
      "Dataset: #{dataset}",
      "Passed: #{passed}/#{total}",
      "Failed: #{failed}/#{total}",
      "",
      Enum.map_join(results, "\n", fn result ->
        marker = if result.verdict == :pass, do: "PASS", else: "FAIL"
        "- [#{marker}] #{result.id}: #{result.observed} — #{result.details}"
      end)
    ]
    |> Enum.join("\n")
  end

  defp evaluate_fixture(fixture, opts) do
    fixture_id = fixture_id(fixture)

    with {:ok, expectation} <- normalize_expectation(fixture["expected"]),
         {:ok, path} <- normalize_fixture_path(fixture["path"], fixture_root(opts)) do
      case Recognition.recognize(
             %{
               image_path: path,
               mime_type: fixture["mime_type"],
               source: "fixture"
             },
             opts
           ) do
        {:ok, %Result{} = result} -> compare_result(fixture_id, result, expectation)
        {:error, %Error{} = error} -> error_result(fixture_id, error, expectation)
      end
    else
      {:error, {observed, details}} ->
        %{id: fixture_id, verdict: :fail, observed: observed, details: details}
    end
  end

  defp fixture_root(opts), do: Keyword.get(opts, :fixture_root, @fixture_root)

  defp fixture_id(%{"id" => id}) when is_binary(id) and id != "", do: id
  defp fixture_id(_fixture), do: "(missing fixture id)"

  defp normalize_fixture_path(path, root) when is_binary(path) do
    trimmed = String.trim(path)

    cond do
      trimmed == "" ->
        {:error, {"invalid_fixture", "fixture path must be a non-empty string"}}

      Path.type(trimmed) != :relative ->
        {:error, {"invalid_fixture", "fixture path must be relative: #{inspect(path)}"}}

      String.starts_with?(trimmed, "../") ->
        {:error,
         {"invalid_fixture", "fixture path must stay inside the fixture root: #{inspect(path)}"}}

      true ->
        expanded = Path.expand(trimmed, root)

        if File.regular?(expanded) do
          {:ok, expanded}
        else
          {:error, {"fixture_missing", "fixture file is missing: #{trimmed}"}}
        end
    end
  end

  defp normalize_fixture_path(_path, _root),
    do: {:error, {"invalid_fixture", "fixture path must be a non-empty string"}}

  defp normalize_expectation(%{} = raw_expectation) do
    case required_string(raw_expectation, "type") do
      {:ok, "match"} -> normalize_match_expectation(raw_expectation)
      {:ok, "no_match"} -> normalize_no_match_expectation(raw_expectation)
      {:ok, other} -> {:error, {"invalid_expectation", "unknown expected.type #{inspect(other)}"}}
      {:error, message} -> {:error, {"invalid_expectation", message}}
    end
  end

  defp normalize_expectation(_raw_expectation),
    do: {:error, {"invalid_expectation", "expected must be an object"}}

  defp normalize_match_expectation(raw_expectation) do
    with {:ok, oracle_card_id} <-
           required_string(
             raw_expectation,
             "oracle_card_id",
             "match expectation requires oracle_card_id"
           ),
         {:ok, confidence_floor} <- optional_unit_interval(raw_expectation, "confidence_floor"),
         :ok <-
           reject_key(
             raw_expectation,
             "failure_reason",
             "match expectation must not set failure_reason"
           ),
         :ok <-
           reject_key(
             raw_expectation,
             "confidence_ceiling",
             "match expectation must not set confidence_ceiling"
           ) do
      {:ok,
       %{
         type: :match,
         oracle_card_id: oracle_card_id,
         name: optional_string(raw_expectation, "name"),
         failure_reason: nil,
         confidence_floor: confidence_floor,
         confidence_ceiling: nil
       }}
    else
      {:error, message} -> {:error, {"invalid_expectation", message}}
    end
  end

  defp normalize_no_match_expectation(raw_expectation) do
    with {:ok, failure_reason} <-
           required_string(
             raw_expectation,
             "failure_reason",
             "no_match expectation requires failure_reason"
           ),
         {:ok, confidence_ceiling} <-
           optional_unit_interval(raw_expectation, "confidence_ceiling"),
         :ok <-
           reject_key(
             raw_expectation,
             "confidence_floor",
             "no_match expectation must not set confidence_floor"
           ) do
      {:ok,
       %{
         type: :no_match,
         oracle_card_id: optional_string(raw_expectation, "oracle_card_id"),
         name: optional_string(raw_expectation, "name"),
         failure_reason: failure_reason,
         confidence_floor: nil,
         confidence_ceiling: confidence_ceiling
       }}
    else
      {:error, message} -> {:error, {"invalid_expectation", message}}
    end
  end

  defp required_string(map, key, message \\ nil) do
    case optional_string(map, key) do
      nil -> {:error, message || "expected.#{key} must be a non-empty string"}
      value -> {:ok, value}
    end
  end

  defp optional_string(map, key) do
    case Map.get(map, key) do
      value when is_binary(value) ->
        case String.trim(value) do
          "" -> nil
          normalized -> normalized
        end

      _other ->
        nil
    end
  end

  defp optional_unit_interval(map, key) do
    case Map.fetch(map, key) do
      :error ->
        {:ok, nil}

      {:ok, value} when is_integer(value) ->
        {:ok, value / 1}

      {:ok, value} when is_float(value) and value >= 0.0 and value <= 1.0 ->
        {:ok, value}

      {:ok, _value} ->
        {:error, "expected.#{key} must be a number between 0.0 and 1.0"}
    end
  end

  defp reject_key(map, key, message) do
    case Map.fetch(map, key) do
      :error ->
        :ok

      {:ok, nil} ->
        :ok

      {:ok, value} when is_binary(value) ->
        if String.trim(value) == "", do: :ok, else: {:error, message}

      {:ok, _value} ->
        {:error, message}
    end
  end

  defp compare_result(fixture_id, %Result{} = result, expectation) do
    mismatches =
      case expectation.type do
        :match -> match_mismatches(result, expectation)
        :no_match -> no_match_mismatches(result, expectation)
      end

    %{
      id: fixture_id,
      verdict: if(mismatches == [], do: :pass, else: :fail),
      observed: format_result(result),
      details: format_details(expectation, mismatches)
    }
  end

  defp error_result(fixture_id, %Error{} = error, expectation) do
    %{
      id: fixture_id,
      verdict: :fail,
      observed: format_error(error),
      details: "#{error.message}; expected #{format_expectation(expectation)}"
    }
  end

  defp format_details(expectation, []), do: "expected #{format_expectation(expectation)}"

  defp format_details(expectation, mismatches) do
    "expected #{format_expectation(expectation)}; mismatches: #{Enum.join(mismatches, "; ")}"
  end

  defp match_mismatches(result, expectation) do
    [
      status_mismatch(result.status, :match),
      exact_mismatch(
        "oracle_card_id",
        expectation.oracle_card_id,
        observed_oracle_card_id(result)
      ),
      optional_exact_mismatch("name", expectation.name, observed_name(result)),
      confidence_floor_mismatch(expectation.confidence_floor, result.confidence)
    ]
    |> Enum.reject(&is_nil/1)
  end

  defp no_match_mismatches(result, expectation) do
    [
      status_mismatch(result.status, :no_match),
      exact_mismatch("failure_reason", expectation.failure_reason, result.failure_reason),
      optional_exact_mismatch(
        "oracle_card_id",
        expectation.oracle_card_id,
        observed_oracle_card_id(result)
      ),
      optional_exact_mismatch("name", expectation.name, observed_name(result)),
      confidence_ceiling_mismatch(expectation.confidence_ceiling, result.confidence)
    ]
    |> Enum.reject(&is_nil/1)
  end

  defp status_mismatch(actual, expected) when actual == expected, do: nil

  defp status_mismatch(actual, expected),
    do: "status expected #{expected} got #{format_value(actual)}"

  defp exact_mismatch(_label, expected, actual) when expected == actual, do: nil

  defp exact_mismatch(label, expected, actual) do
    "#{label} expected #{format_value(expected)} got #{format_value(actual)}"
  end

  defp optional_exact_mismatch(_label, nil, _actual), do: nil

  defp optional_exact_mismatch(label, expected, actual),
    do: exact_mismatch(label, expected, actual)

  defp confidence_floor_mismatch(nil, _actual), do: nil

  defp confidence_floor_mismatch(expected, actual)
       when is_number(actual) and actual >= expected,
       do: nil

  defp confidence_floor_mismatch(expected, actual) do
    "confidence expected >= #{format_confidence(expected)} got #{format_optional_confidence(actual)}"
  end

  defp confidence_ceiling_mismatch(nil, _actual), do: nil

  defp confidence_ceiling_mismatch(expected, actual)
       when is_number(actual) and actual <= expected,
       do: nil

  defp confidence_ceiling_mismatch(expected, actual) do
    "confidence expected <= #{format_confidence(expected)} got #{format_optional_confidence(actual)}"
  end

  defp format_result(%Result{status: :match} = result) do
    [
      "match",
      observed_oracle_card_id(result) && "oracle=#{observed_oracle_card_id(result)}",
      observed_name(result) && "name=#{inspect(observed_name(result))}",
      "confidence=#{format_optional_confidence(result.confidence)}"
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.join(" ")
  end

  defp format_result(%Result{status: :no_match} = result) do
    [
      "no_match/#{result.failure_reason}",
      observed_oracle_card_id(result) && "oracle=#{observed_oracle_card_id(result)}",
      observed_name(result) && "name=#{inspect(observed_name(result))}",
      "confidence=#{format_optional_confidence(result.confidence)}"
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.join(" ")
  end

  defp format_expectation(%{type: :match} = expectation) do
    [
      "match",
      "oracle=#{expectation.oracle_card_id}",
      expectation.name && "name=#{inspect(expectation.name)}",
      expectation.confidence_floor &&
        "confidence>=#{format_confidence(expectation.confidence_floor)}"
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.join(" ")
  end

  defp format_expectation(%{type: :no_match} = expectation) do
    [
      "no_match/#{expectation.failure_reason}",
      expectation.oracle_card_id && "oracle=#{expectation.oracle_card_id}",
      expectation.name && "name=#{inspect(expectation.name)}",
      expectation.confidence_ceiling &&
        "confidence<=#{format_confidence(expectation.confidence_ceiling)}"
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.join(" ")
  end

  defp observed_oracle_card_id(%Result{oracle_card_id: oracle_card_id, raw: raw}) do
    oracle_card_id || Map.get(raw, "oracle_card_id")
  end

  defp observed_name(%Result{name: name, raw: raw}) do
    name || Map.get(raw, "name")
  end

  defp format_error(%Error{reason: :invalid_response, details: %{reason: reason}}),
    do: "invalid_response/#{reason}"

  defp format_error(%Error{reason: :runtime_failed, details: %{exit_code: exit_code}}),
    do: "runtime_failed(exit_code=#{exit_code})"

  defp format_error(%Error{reason: :invalid_request, details: %{field: field}}),
    do: "invalid_request/#{field}"

  defp format_error(%Error{reason: reason}), do: Atom.to_string(reason)

  defp format_optional_confidence(nil), do: "n/a"
  defp format_optional_confidence(value), do: format_confidence(value)

  defp format_confidence(value) when is_number(value) do
    :io_lib.format("~.3f", [value]) |> IO.iodata_to_binary()
  end

  defp format_value(nil), do: "nil"
  defp format_value(value) when is_binary(value), do: inspect(value)
  defp format_value(value) when is_atom(value), do: Atom.to_string(value)
  defp format_value(value) when is_number(value), do: format_confidence(value)
  defp format_value(value), do: inspect(value)
end
