defmodule Grimoire.RecognitionEvalTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.Eval

  @bolt_oracle_id "10000000-0000-0000-0000-000000000001"
  @strike_oracle_id "10000000-0000-0000-0000-000000000002"
  @delver_oracle_id "10000000-0000-0000-0000-000000000003"

  defmodule FixtureRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(request, _opts) do
      case Path.basename(request.image_path) do
        "clear-lightning-bolt.png" ->
          {:ok,
           %{
             "status" => "match",
             "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
             "name" => "Lightning Bolt",
             "confidence" => 1.0
           }}

        "clear-lightning-strike.png" ->
          {:ok,
           %{
             "status" => "match",
             "oracle_card_id" => "10000000-0000-0000-0000-000000000002",
             "name" => "Lightning Strike",
             "confidence" => 1.0
           }}

        "clear-delver-of-secrets.png" ->
          {:ok,
           %{
             "status" => "match",
             "oracle_card_id" => "10000000-0000-0000-0000-000000000003",
             "name" => "Delver of Secrets",
             "confidence" => 1.0
           }}

        "glare-lightning-bolt.png" ->
          {:ok,
           %{
             "status" => "no_match",
             "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
             "name" => "Lightning Bolt",
             "failure_reason" => "degraded_quality",
             "confidence" => 0.62,
             "message" =>
               "Best local reference was Lightning Bolt (score 0.620); best score 0.620 stayed below threshold 0.920."
           }}

        "ambiguous-lightning-bolt-strike.png" ->
          {:ok,
           %{
             "status" => "no_match",
             "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
             "name" => "Lightning Bolt",
             "failure_reason" => "ambiguous_match",
             "confidence" => 0.8293,
             "message" =>
               "Best local reference was Lightning Bolt (score 0.829); best score 0.829 stayed below threshold 0.920; runner-up Lightning Strike was too close at margin 0.017 (required 0.050)."
           }}

        "cropped-lightning-bolt.png" ->
          {:ok,
           %{
             "status" => "no_match",
             "failure_reason" => "framing_failure",
             "confidence" => 0.0,
             "message" =>
               "Image aspect ratio 0.813 does not look like a full card frame (expected about 0.718)."
           }}
      end
    end

    @impl true
    def health(_opts), do: :ok
  end

  defmodule ErrorRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(request, _opts) do
      case Path.basename(request.image_path) do
        "runtime-unavailable.png" -> {:error, :runtime_unavailable}
        "invalid-json.png" -> {:error, {:invalid_response, :invalid_json}}
        "malformed-envelope.png" -> {:ok, %{"status" => "no_match"}}
      end
    end

    @impl true
    def health(_opts), do: :ok
  end

  defmodule NeverCalledRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: raise("runtime should not be called for invalid fixtures")

    @impl true
    def health(_opts), do: :ok
  end

  setup do
    tmp_dir =
      Path.join(
        System.tmp_dir!(),
        "grimoire-recognition-eval-#{System.unique_integer([:positive])}"
      )

    File.mkdir_p!(tmp_dir)
    on_exit(fn -> File.rm_rf(tmp_dir) end)

    {:ok, tmp_dir: tmp_dir}
  end

  test "load_dataset/1 returns the curated smoke fixtures with explicit failure taxonomy" do
    fixtures = Eval.load_dataset("smoke")

    assert [
             %{
               "id" => "clear-lightning-bolt",
               "expected" => %{
                 "type" => "match",
                 "oracle_card_id" => @bolt_oracle_id,
                 "name" => "Lightning Bolt",
                 "confidence_floor" => 0.92
               }
             },
             %{
               "id" => "clear-lightning-strike",
               "expected" => %{
                 "type" => "match",
                 "oracle_card_id" => @strike_oracle_id,
                 "name" => "Lightning Strike",
                 "confidence_floor" => 0.92
               }
             },
             %{
               "id" => "clear-delver-of-secrets",
               "expected" => %{
                 "type" => "match",
                 "oracle_card_id" => @delver_oracle_id,
                 "name" => "Delver of Secrets",
                 "confidence_floor" => 0.92
               }
             },
             %{
               "id" => "glare-lightning-bolt",
               "expected" => %{
                 "type" => "no_match",
                 "oracle_card_id" => @bolt_oracle_id,
                 "name" => "Lightning Bolt",
                 "failure_reason" => "degraded_quality",
                 "confidence_ceiling" => 0.92
               }
             },
             %{
               "id" => "ambiguous-lightning-bolt-strike",
               "expected" => %{
                 "type" => "no_match",
                 "oracle_card_id" => @bolt_oracle_id,
                 "name" => "Lightning Bolt",
                 "failure_reason" => "ambiguous_match",
                 "confidence_ceiling" => 0.92
               }
             },
             %{
               "id" => "cropped-lightning-bolt",
               "expected" => %{
                 "type" => "no_match",
                 "failure_reason" => "framing_failure",
                 "confidence_ceiling" => framing_confidence_ceiling
               }
             }
           ] = fixtures

    assert framing_confidence_ceiling in [0.0, -0.0]
  end

  test "evaluate_dataset/2 turns smoke into a categorized hardening coverage report" do
    report = Eval.evaluate_dataset("smoke", adapter: FixtureRuntime)

    assert report.success?
    assert report.passed == 12
    assert report.failed == 0
    assert Enum.all?(report.results, &(&1.verdict == :pass))

    assert report.coverage == [
             %{category: :match, label: "Match coverage", total: 3, passed: 3, failed: 0},
             %{category: :degraded, label: "Degraded coverage", total: 1, passed: 1, failed: 0},
             %{category: :ambiguous, label: "Ambiguous coverage", total: 1, passed: 1, failed: 0},
             %{category: :framing, label: "Framing coverage", total: 1, passed: 1, failed: 0},
             %{
               category: :runtime_failure,
               label: "Runtime-failure coverage",
               total: 4,
               passed: 4,
               failed: 0
             },
             %{
               category: :malformed_fixture,
               label: "Malformed-fixture coverage",
               total: 2,
               passed: 2,
               failed: 0
             }
           ]

    assert report.report =~ "Recognition evaluation report"
    assert report.report =~ "Dataset: smoke"
    assert report.report =~ "Passed: 12/12"
    assert report.report =~ "Failed: 0/12"
    assert report.report =~ "Coverage summary"
    assert report.report =~ "- Match coverage: 3/3 passed, 0 failed"
    assert report.report =~ "- Degraded coverage: 1/1 passed, 0 failed"
    assert report.report =~ "- Ambiguous coverage: 1/1 passed, 0 failed"
    assert report.report =~ "- Runtime-failure coverage: 4/4 passed, 0 failed"
    assert report.report =~ "- Malformed-fixture coverage: 2/2 passed, 0 failed"

    assert report.report =~ "\nMatch coverage\n"
    assert report.report =~ "\nRuntime-failure coverage\n"
    assert report.report =~ "\nMalformed-fixture coverage\n"

    assert report.report =~
             ~s(clear-lightning-bolt: match oracle=#{@bolt_oracle_id} name="Lightning Bolt" confidence=1.000)

    assert report.report =~
             ~s(expected match oracle=#{@bolt_oracle_id} name="Lightning Bolt" confidence>=0.920)

    assert report.report =~
             ~s(glare-lightning-bolt: no_match/degraded_quality oracle=#{@bolt_oracle_id} name="Lightning Bolt" confidence=0.620)

    assert report.report =~
             ~s(expected no_match/degraded_quality oracle=#{@bolt_oracle_id} name="Lightning Bolt" confidence<=0.920)

    assert report.report =~
             ~s(ambiguous-lightning-bolt-strike: no_match/ambiguous_match oracle=#{@bolt_oracle_id} name="Lightning Bolt" confidence=0.829)

    assert report.report =~
             ~s(expected no_match/ambiguous_match oracle=#{@bolt_oracle_id} name="Lightning Bolt" confidence<=0.920)

    assert report.report =~
             ~s(cropped-lightning-bolt: no_match/framing_failure confidence=0.000)

    assert report.report =~ ~s(expected no_match/framing_failure confidence<=0.000)

    assert report.report =~
             "synthetic-runtime-unavailable: runtime_unavailable — expected runtime_unavailable"

    assert report.report =~ "synthetic-timeout: timeout — expected timeout"

    assert report.report =~
             "synthetic-runtime-failed: runtime_failed(exit_code=17) — expected runtime_failed(exit_code=17)"

    assert report.report =~
             "synthetic-invalid-json: invalid_response/invalid_json — expected invalid_response/invalid_json"

    assert report.report =~
             "synthetic-invalid-expectation: invalid_expectation — expected invalid_expectation with detail unknown expected.type \"surprise\""

    assert report.report =~
             "synthetic-missing-file: fixture_missing — expected fixture_missing with detail fixture file is missing: smoke/missing-fixture.png"
  end

  test "evaluate_dataset/2 surfaces runtime and invalid-envelope failures without crashing", %{
    tmp_dir: tmp_dir
  } do
    fixture_root =
      build_fixture_root!(
        tmp_dir,
        %{
          "errors" => [
            fixture("runtime-unavailable", "smoke/runtime-unavailable.png", %{
              "type" => "match",
              "oracle_card_id" => @bolt_oracle_id,
              "name" => "Lightning Bolt",
              "confidence_floor" => 0.92
            }),
            fixture("invalid-json", "smoke/invalid-json.png", %{
              "type" => "match",
              "oracle_card_id" => @bolt_oracle_id,
              "name" => "Lightning Bolt",
              "confidence_floor" => 0.92
            }),
            fixture("malformed-envelope", "smoke/malformed-envelope.png", %{
              "type" => "no_match",
              "failure_reason" => "degraded_quality"
            })
          ]
        },
        [
          "smoke/runtime-unavailable.png",
          "smoke/invalid-json.png",
          "smoke/malformed-envelope.png"
        ]
      )

    report = Eval.evaluate_dataset("errors", fixture_root: fixture_root, adapter: ErrorRuntime)

    assert report.success? == false
    assert report.passed == 0
    assert report.failed == 3

    assert report.report =~
             ~s(runtime-unavailable: runtime_unavailable — Recognition runtime is unavailable.; expected match)

    assert report.report =~ ~s(invalid-json: invalid_response/invalid_json)
    assert report.report =~ ~s(malformed-envelope: invalid_response/invalid_no_match_payload)
  end

  test "evaluate_dataset/2 fails malformed expectations and missing files explicitly", %{
    tmp_dir: tmp_dir
  } do
    fixture_root =
      build_fixture_root!(
        tmp_dir,
        %{
          "broken" => [
            fixture("unknown-type", "smoke/existing.png", %{"type" => "surprise"}),
            fixture("missing-oracle", "smoke/existing.png", %{
              "type" => "match",
              "name" => "Lightning Bolt"
            }),
            fixture("missing-failure-reason", "smoke/existing.png", %{"type" => "no_match"}),
            fixture("missing-file", "smoke/missing.png", %{
              "type" => "match",
              "oracle_card_id" => @bolt_oracle_id,
              "confidence_floor" => 0.92
            })
          ]
        },
        ["smoke/existing.png"]
      )

    report =
      Eval.evaluate_dataset("broken", fixture_root: fixture_root, adapter: NeverCalledRuntime)

    assert report.success? == false
    assert report.passed == 0
    assert report.failed == 4
    assert Enum.all?(report.results, &(&1.verdict == :fail))

    assert report.coverage == [
             %{
               category: :malformed_fixture,
               label: "Malformed-fixture coverage",
               total: 4,
               passed: 0,
               failed: 4
             }
           ]

    assert report.report =~
             ~s(unknown-type: invalid_expectation — unknown expected.type "surprise")

    assert report.report =~
             ~s(missing-oracle: invalid_expectation — match expectation requires oracle_card_id)

    assert report.report =~
             ~s(missing-failure-reason: invalid_expectation — no_match expectation requires failure_reason)

    assert report.report =~
             ~s(missing-file: fixture_missing — fixture file is missing: smoke/missing.png)
  end

  test "render_report/2 prints grouped coverage totals and result sections" do
    rendered =
      Eval.render_report("demo", [
        %{
          id: "fixture-a",
          category: :match,
          verdict: :pass,
          observed: ~s(match oracle=#{@bolt_oracle_id} name="Lightning Bolt" confidence=1.000),
          details:
            ~s(expected match oracle=#{@bolt_oracle_id} name="Lightning Bolt" confidence>=0.920)
        },
        %{
          id: "fixture-b",
          category: :runtime_failure,
          verdict: :fail,
          observed: "runtime_failed(exit_code=17)",
          details:
            "expected timeout; mismatches: observed error expected timeout got runtime_failed(exit_code=17)"
        }
      ])

    assert rendered =~ "Recognition evaluation report"
    assert rendered =~ "Passed: 1/2"
    assert rendered =~ "Failed: 1/2"
    assert rendered =~ "Coverage summary"
    assert rendered =~ "- Match coverage: 1/1 passed, 0 failed"
    assert rendered =~ "- Runtime-failure coverage: 0/1 passed, 1 failed"
    assert rendered =~ "\nMatch coverage\n"
    assert rendered =~ "\nRuntime-failure coverage\n"
    assert rendered =~ "- [PASS] fixture-a"
    assert rendered =~ "- [FAIL] fixture-b"
  end

  defp fixture(id, path, expected) do
    %{
      "id" => id,
      "path" => path,
      "mime_type" => "image/png",
      "expected" => expected
    }
  end

  defp build_fixture_root!(tmp_dir, datasets, existing_paths) do
    Enum.each(existing_paths, fn relative_path ->
      full_path = Path.join(tmp_dir, relative_path)
      File.mkdir_p!(Path.dirname(full_path))
      File.write!(full_path, "fixture")
    end)

    File.write!(
      Path.join(tmp_dir, "manifest.json"),
      Jason.encode_to_iodata!(%{"datasets" => datasets}, pretty: true)
    )

    tmp_dir
  end
end
