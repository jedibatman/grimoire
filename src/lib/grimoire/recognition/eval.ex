defmodule Grimoire.Recognition.Eval do
  @moduledoc """
  Deterministic fixture loading and smoke-report helpers for the recognition boundary.
  """

  alias Grimoire.Recognition
  alias Grimoire.Recognition.Result

  @fixture_root Path.expand("../../../test/support/fixtures/recognition", __DIR__)

  @type fixture :: %{
          id: String.t(),
          path: String.t(),
          mime_type: String.t() | nil,
          expected: %{
            type: String.t(),
            failure_reason: String.t() | nil
          }
        }

  @type evaluation :: %{
          id: String.t(),
          verdict: :pass | :fail,
          observed: String.t(),
          details: String.t()
        }

  @doc """
  Loads one named dataset from the recognition fixture manifest.
  """
  @spec load_dataset(String.t()) :: [fixture()]
  def load_dataset(dataset) when is_binary(dataset) do
    @fixture_root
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
  """
  @spec evaluate_dataset(String.t(), keyword()) :: %{
          dataset: String.t(),
          results: [evaluation()],
          report: String.t()
        }
  def evaluate_dataset(dataset, opts \\ []) do
    fixtures = load_dataset(dataset)

    results =
      Enum.map(fixtures, fn fixture ->
        evaluate_fixture(fixture, opts)
      end)

    %{
      dataset: dataset,
      results: results,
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

    [
      "Recognition evaluation report",
      "Dataset: #{dataset}",
      "Passed: #{passed}/#{total}",
      "",
      Enum.map_join(results, "\n", fn result ->
        marker = if result.verdict == :pass, do: "PASS", else: "FAIL"
        "- [#{marker}] #{result.id}: #{result.observed} — #{result.details}"
      end)
    ]
    |> List.flatten()
    |> Enum.join("\n")
  end

  defp evaluate_fixture(fixture, opts) do
    path = Path.join(@fixture_root, fixture["path"])
    mime_type = fixture["mime_type"]
    expected_type = get_in(fixture, ["expected", "type"])
    expected_reason = get_in(fixture, ["expected", "failure_reason"])

    result =
      Recognition.recognize(
        %{
          image_path: path,
          mime_type: mime_type,
          source: "fixture"
        },
        opts
      )

    case result do
      {:ok, %Result{status: :no_match, failure_reason: failure_reason}}
      when expected_type == "no_match" ->
        verdict = if failure_reason == expected_reason, do: :pass, else: :fail

        %{
          id: fixture["id"],
          verdict: verdict,
          observed: "no_match/#{failure_reason}",
          details: "expected no_match/#{expected_reason}"
        }

      {:ok, %Result{status: status}} ->
        %{
          id: fixture["id"],
          verdict: :fail,
          observed: to_string(status),
          details: "expected #{expected_type}"
        }

      {:error, error} ->
        %{
          id: fixture["id"],
          verdict: :fail,
          observed: error.reason |> to_string(),
          details: error.message
        }
    end
  end
end
