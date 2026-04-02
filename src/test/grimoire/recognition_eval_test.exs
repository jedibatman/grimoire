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

  test "load_dataset/1 returns smoke fixtures from the manifest" do
    fixtures = Eval.load_dataset("smoke")

    assert [%{"id" => "clear-lightning-bolt"}, %{"id" => "glare-lightning-bolt"}] = fixtures
  end

  test "evaluate_dataset/2 reports passing baseline no-match envelopes" do
    report = Eval.evaluate_dataset("smoke", adapter: FixtureRuntime)

    assert Enum.all?(report.results, &(&1.verdict == :pass))
    assert report.report =~ "Dataset: smoke"
    assert report.report =~ "PASS"
    assert report.report =~ "pipeline_not_implemented"
  end

  test "render_report/2 prints verdicts and observed outcomes" do
    rendered =
      Eval.render_report("smoke", [
        %{
          id: "fixture-a",
          verdict: :pass,
          observed: "no_match/pipeline_not_implemented",
          details: "expected no_match/pipeline_not_implemented"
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
