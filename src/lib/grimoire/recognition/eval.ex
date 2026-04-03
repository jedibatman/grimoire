defmodule Grimoire.Recognition.Eval do
  @moduledoc """
  Deterministic fixture loading and hardening-report helpers for the recognition boundary.
  """

  alias Grimoire.Recognition
  alias Grimoire.Recognition.{Error, Result}

  @fixture_root Path.expand("../../../test/support/fixtures/recognition", __DIR__)
  @coverage_sections [
    match: "Match coverage",
    degraded: "Degraded coverage",
    ambiguous: "Ambiguous coverage",
    framing: "Framing coverage",
    runtime_failure: "Runtime-failure coverage",
    malformed_fixture: "Malformed-fixture coverage"
  ]

  @synthetic_runtime_seed_fallback "smoke/clear-lightning-bolt.png"
  @synthetic_match_oracle_id "10000000-0000-0000-0000-000000000001"

  defmodule SyntheticRuntimeAdapter do
    @moduledoc false
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, opts) do
      case Keyword.get(opts, :command) do
        "synthetic:runtime_unavailable" ->
          {:error, :runtime_unavailable}

        "synthetic:timeout" ->
          {:error, :timeout}

        "synthetic:runtime_failed" ->
          {:error, {:runtime_failed, 17}}

        "synthetic:invalid_json" ->
          {:error, {:invalid_response, :invalid_json}}

        _other ->
          {:error, {:invalid_response, :invalid_synthetic_runtime_case}}
      end
    end

    @impl true
    def health(_opts), do: :ok
  end

  @type fixture :: map()

  @type coverage_category ::
          :match
          | :degraded
          | :ambiguous
          | :framing
          | :runtime_failure
          | :malformed_fixture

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
          category: coverage_category(),
          verdict: :pass | :fail,
          observed: String.t(),
          details: String.t()
        }

  @type coverage_summary :: %{
          category: coverage_category(),
          label: String.t(),
          total: non_neg_integer(),
          passed: non_neg_integer(),
          failed: non_neg_integer()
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
          coverage: [coverage_summary()],
          passed: non_neg_integer(),
          failed: non_neg_integer(),
          success?: boolean(),
          report: String.t()
        }
  def evaluate_dataset(dataset, opts \\ []) do
    fixtures = load_dataset(dataset, opts)

    results =
      Enum.map(fixtures, &evaluate_fixture(&1, opts)) ++
        supplementary_results(dataset, fixtures, opts)

    total = length(results)
    passed = Enum.count(results, &(&1.verdict == :pass))
    failed = total - passed
    coverage = summarize_coverage(results)

    %{
      dataset: dataset,
      results: results,
      coverage: coverage,
      passed: passed,
      failed: failed,
      success?: failed == 0,
      report: render_report(dataset, results, coverage)
    }
  end

  @doc """
  Renders a human-readable hardening report.
  """
  @spec render_report(String.t(), [evaluation()]) :: String.t()
  def render_report(dataset, results) do
    render_report(dataset, results, summarize_coverage(results))
  end

  defp render_report(dataset, results, coverage) do
    total = length(results)
    passed = Enum.count(results, &(&1.verdict == :pass))
    failed = total - passed

    [
      [
        "Recognition evaluation report",
        "Dataset: #{dataset}",
        "Passed: #{passed}/#{total}",
        "Failed: #{failed}/#{total}"
      ]
      |> Enum.join("\n"),
      render_coverage_summary(coverage),
      render_sections(results, coverage)
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.join("\n\n")
  end

  defp supplementary_results("smoke", fixtures, opts) do
    evaluate_runtime_failure_cases(fixtures, opts) ++ evaluate_malformed_fixture_cases(opts)
  end

  defp supplementary_results(_dataset, _fixtures, _opts), do: []

  defp render_coverage_summary([]), do: nil

  defp render_coverage_summary(coverage) do
    [
      "Coverage summary",
      Enum.map_join(coverage, "\n", &format_coverage_summary/1)
    ]
    |> Enum.join("\n")
  end

  defp render_sections(_results, []), do: nil

  defp render_sections(results, coverage) do
    Enum.map_join(coverage, "\n\n", fn %{category: category, label: label} ->
      section_results = Enum.filter(results, &(&1.category == category))

      [
        label,
        Enum.map_join(section_results, "\n", &format_result_line/1)
      ]
      |> Enum.join("\n")
    end)
  end

  defp format_coverage_summary(%{label: label, passed: passed, total: total, failed: failed}) do
    "- #{label}: #{passed}/#{total} passed, #{failed} failed"
  end

  defp format_result_line(result) do
    marker = if result.verdict == :pass, do: "PASS", else: "FAIL"
    "- [#{marker}] #{result.id}: #{result.observed} — #{result.details}"
  end

  defp summarize_coverage(results) do
    Enum.flat_map(@coverage_sections, fn {category, label} ->
      section_results = Enum.filter(results, &(&1.category == category))

      if section_results == [] do
        []
      else
        total = length(section_results)
        passed = Enum.count(section_results, &(&1.verdict == :pass))

        [
          %{
            category: category,
            label: label,
            total: total,
            passed: passed,
            failed: total - passed
          }
        ]
      end
    end)
  end

  defp evaluate_fixture(fixture, opts) do
    case build_fixture_case(fixture, opts) do
      {:ok, prepared_fixture} -> run_fixture_case(prepared_fixture, opts)
      {:error, evaluation} -> evaluation
    end
  end

  defp build_fixture_case(fixture, opts) do
    fixture_id = fixture_id(fixture)

    with {:ok, expectation} <- normalize_expectation(fixture["expected"]),
         {:ok, path} <- normalize_fixture_path(fixture["path"], fixture_root(opts)) do
      {:ok,
       %{
         id: fixture_id,
         category: category_for_expectation(expectation),
         expectation: expectation,
         path: path,
         mime_type: fixture["mime_type"]
       }}
    else
      {:error, {observed, details}} ->
        {:error,
         %{
           id: fixture_id,
           category: :malformed_fixture,
           verdict: :fail,
           observed: observed,
           details: details
         }}
    end
  end

  defp run_fixture_case(
         %{id: fixture_id, category: category, expectation: expectation} = prepared,
         opts
       ) do
    case Recognition.recognize(
           %{
             image_path: prepared.path,
             mime_type: prepared.mime_type,
             source: "fixture"
           },
           opts
         ) do
      {:ok, %Result{} = result} -> compare_result(fixture_id, category, result, expectation)
      {:error, %Error{} = error} -> error_result(fixture_id, category, error, expectation)
    end
  end

  defp category_for_expectation(%{type: :match}), do: :match

  defp category_for_expectation(%{type: :no_match, failure_reason: "degraded_quality"}),
    do: :degraded

  defp category_for_expectation(%{type: :no_match, failure_reason: "ambiguous_match"}),
    do: :ambiguous

  defp category_for_expectation(%{type: :no_match, failure_reason: "framing_failure"}),
    do: :framing

  defp category_for_expectation(%{type: :no_match}), do: :malformed_fixture

  defp evaluate_runtime_failure_cases(fixtures, opts) do
    case runtime_failure_seed_path(fixtures, opts) do
      nil ->
        [
          %{
            id: "synthetic-runtime-seed",
            category: :runtime_failure,
            verdict: :fail,
            observed: "fixture_missing",
            details: "expected a valid smoke fixture path for synthetic runtime coverage"
          }
        ]

      seed_path ->
        Enum.map(runtime_failure_cases(), &evaluate_runtime_failure_case(&1, seed_path, opts))
    end
  end

  defp evaluate_runtime_failure_case(runtime_case, seed_path, opts) do
    runtime_opts =
      opts
      |> Keyword.put(:adapter, SyntheticRuntimeAdapter)
      |> Keyword.put(:command, runtime_case.command)

    case Recognition.recognize(
           %{image_path: seed_path, mime_type: "image/png", source: "synthetic_runtime_failure"},
           runtime_opts
         ) do
      {:error, %Error{} = error} ->
        compare_runtime_error(runtime_case.id, error, runtime_case.expected_observed)

      {:ok, %Result{} = result} ->
        %{
          id: runtime_case.id,
          category: :runtime_failure,
          verdict: :fail,
          observed: format_result(result),
          details:
            format_expected_observation(
              runtime_case.expected_observed,
              ["expected a runtime error but got a successful recognition result"]
            )
        }
    end
  end

  defp runtime_failure_seed_path(fixtures, opts) do
    Enum.find_value(fixtures, fn fixture ->
      case normalize_fixture_path(fixture["path"], fixture_root(opts)) do
        {:ok, path} -> path
        {:error, _reason} -> nil
      end
    end) || normalize_runtime_seed_fallback(opts)
  end

  defp normalize_runtime_seed_fallback(opts) do
    case normalize_fixture_path(@synthetic_runtime_seed_fallback, fixture_root(opts)) do
      {:ok, path} -> path
      {:error, _reason} -> nil
    end
  end

  defp runtime_failure_cases do
    [
      %{
        id: "synthetic-runtime-unavailable",
        command: "synthetic:runtime_unavailable",
        expected_observed: "runtime_unavailable"
      },
      %{id: "synthetic-timeout", command: "synthetic:timeout", expected_observed: "timeout"},
      %{
        id: "synthetic-runtime-failed",
        command: "synthetic:runtime_failed",
        expected_observed: "runtime_failed(exit_code=17)"
      },
      %{
        id: "synthetic-invalid-json",
        command: "synthetic:invalid_json",
        expected_observed: "invalid_response/invalid_json"
      }
    ]
  end

  defp compare_runtime_error(case_id, %Error{} = error, expected_observed) do
    observed = format_error(error)

    mismatches =
      if observed == expected_observed,
        do: [],
        else: ["observed error expected #{expected_observed} got #{observed}"]

    %{
      id: case_id,
      category: :runtime_failure,
      verdict: if(mismatches == [], do: :pass, else: :fail),
      observed: observed,
      details: format_expected_observation(expected_observed, mismatches)
    }
  end

  defp evaluate_malformed_fixture_cases(opts) do
    Enum.map(malformed_fixture_cases(), &evaluate_malformed_fixture_case(&1, opts))
  end

  defp evaluate_malformed_fixture_case(fixture_case, opts) do
    case build_fixture_case(fixture_case.fixture, opts) do
      {:error, %{observed: observed, details: details}} ->
        mismatches =
          [
            observed_mismatch(fixture_case.expected_observed, observed),
            detail_mismatch(fixture_case.expected_details, details)
          ]
          |> Enum.reject(&is_nil/1)

        %{
          id: fixture_case.id,
          category: :malformed_fixture,
          verdict: if(mismatches == [], do: :pass, else: :fail),
          observed: observed,
          details:
            format_expected_fixture_failure(
              fixture_case.expected_observed,
              fixture_case.expected_details,
              mismatches
            )
        }

      {:ok, prepared_fixture} ->
        %{
          id: fixture_case.id,
          category: :malformed_fixture,
          verdict: :fail,
          observed: "valid_fixture",
          details:
            format_expected_fixture_failure(
              fixture_case.expected_observed,
              fixture_case.expected_details,
              [
                "fixture unexpectedly passed validation as #{prepared_fixture.category} coverage"
              ]
            )
        }
    end
  end

  defp malformed_fixture_cases do
    [
      %{
        id: "synthetic-invalid-expectation",
        expected_observed: "invalid_expectation",
        expected_details: ~s(unknown expected.type "surprise"),
        fixture: %{
          "id" => "synthetic-invalid-expectation",
          "path" => @synthetic_runtime_seed_fallback,
          "mime_type" => "image/png",
          "expected" => %{"type" => "surprise"}
        }
      },
      %{
        id: "synthetic-missing-file",
        expected_observed: "fixture_missing",
        expected_details: "fixture file is missing: smoke/missing-fixture.png",
        fixture: %{
          "id" => "synthetic-missing-file",
          "path" => "smoke/missing-fixture.png",
          "mime_type" => "image/png",
          "expected" => %{
            "type" => "match",
            "oracle_card_id" => @synthetic_match_oracle_id
          }
        }
      }
    ]
  end

  defp observed_mismatch(expected, actual) when expected == actual, do: nil
  defp observed_mismatch(expected, actual), do: "observed expected #{expected} got #{actual}"

  defp detail_mismatch(expected, actual) when expected == actual, do: nil

  defp detail_mismatch(expected, actual),
    do: "detail expected #{inspect(expected)} got #{inspect(actual)}"

  defp format_expected_observation(expected_observed, []), do: "expected #{expected_observed}"

  defp format_expected_observation(expected_observed, mismatches) do
    "expected #{expected_observed}; mismatches: #{Enum.join(mismatches, "; ")}"
  end

  defp format_expected_fixture_failure(expected_observed, expected_details, []) do
    "expected #{expected_observed} with detail #{expected_details}"
  end

  defp format_expected_fixture_failure(expected_observed, expected_details, mismatches) do
    "expected #{expected_observed} with detail #{expected_details}; mismatches: #{Enum.join(mismatches, "; ")}"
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

  defp compare_result(fixture_id, category, %Result{} = result, expectation) do
    mismatches =
      case expectation.type do
        :match -> match_mismatches(result, expectation)
        :no_match -> no_match_mismatches(result, expectation)
      end

    %{
      id: fixture_id,
      category: category,
      verdict: if(mismatches == [], do: :pass, else: :fail),
      observed: format_result(result),
      details: format_details(expectation, mismatches)
    }
  end

  defp error_result(fixture_id, category, %Error{} = error, expectation) do
    %{
      id: fixture_id,
      category: category,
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
