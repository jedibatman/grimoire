defmodule Grimoire.RecognitionEvalTest do
  use Grimoire.DataCase, async: true

  alias Grimoire.Recognition.Eval

  defmodule FixtureRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts) do
      {:ok,
       %{
         "status" => "no_match",
         "failure_reason" => "pipeline_not_implemented",
         "message" =>
           "Runtime shell validated the image, but no recognition pipeline is implemented yet.",
         "confidence" => 0.0
       }}
    end

    @impl true
    def health(_opts), do: :ok
  end

  test "load_dataset/1 returns the curated smoke fixtures" do
    fixtures = Eval.load_dataset("smoke")

    assert [
             %{"id" => "clear-lightning-bolt"},
             %{"id" => "clear-lightning-strike"},
             %{"id" => "glare-lightning-bolt"}
           ] = fixtures

    assert Enum.map(fixtures, &get_in(&1, ["expected", "type"])) == ["match", "match", "no_match"]
  end

  test "evaluate_dataset/2 reports the current runtime mismatch against the future-looking corpus" do
    report = Eval.evaluate_dataset("smoke", adapter: FixtureRuntime)

    assert Enum.all?(report.results, &(&1.verdict == :fail))
    assert report.report =~ "Dataset: smoke"
    assert report.report =~ "expected match"
    assert report.report =~ "expected no_match/low_confidence"
    assert report.report =~ "pipeline_not_implemented"
  end

  test "render_report/2 prints verdicts and observed outcomes" do
    rendered =
      Eval.render_report("smoke", [
        %{
          id: "fixture-a",
          verdict: :pass,
          observed: "match/Lightning Bolt",
          details: "expected match/Lightning Bolt"
        },
        %{
          id: "fixture-b",
          verdict: :fail,
          observed: "runtime_failed",
          details: "Recognition runtime failed before returning a valid result."
        }
      ])

    assert rendered =~ "Recognition evaluation report"
    assert rendered =~ "- [PASS] fixture-a"
    assert rendered =~ "- [FAIL] fixture-b"
  end
end
