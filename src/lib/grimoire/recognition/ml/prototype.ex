defmodule Grimoire.Recognition.ML.Prototype do
  @moduledoc """
  Smoke evaluation helpers for the Tier A reference-image recognition prototype.
  """

  alias Grimoire.Recognition
  alias Grimoire.Recognition.{Error, Result}
  alias Grimoire.Recognition.ML.RuntimeManifest
  alias Grimoire.Recognition.Runtime.SystemAdapter

  @doc """
  Evaluates a runtime manifest through the Elixir recognition boundary.
  """
  @spec evaluate(String.t(), keyword()) :: map()
  def evaluate(manifest_path, opts \\ []) do
    cards =
      manifest_path
      |> RuntimeManifest.read_cards!()
      |> Enum.with_index()
      |> Enum.map(&resolve_card(manifest_path, &1))

    exact_limit = Keyword.get(opts, :limit)
    holdout_limit = Keyword.get(opts, :holdout_limit, exact_limit)

    exact_results =
      cards
      |> maybe_limit(exact_limit)
      |> Enum.map(&evaluate_exact_case(&1, manifest_path, opts))

    holdout_results =
      cards
      |> holdout_cases()
      |> maybe_limit(holdout_limit)
      |> evaluate_holdout_cases(cards, opts)

    exact_summary = summarize(exact_results)
    holdout_summary = summarize(holdout_results)

    %{
      manifest_path: manifest_path,
      exact_match: exact_summary,
      oracle_holdout: holdout_summary,
      report: render_report(manifest_path, exact_summary, holdout_summary),
      results: %{
        exact_match: exact_results,
        oracle_holdout: holdout_results
      }
    }
  end

  defp resolve_card(manifest_path, {card, index}) do
    resolved_image_path =
      case Path.type(card["image_path"]) do
        :absolute -> card["image_path"]
        _relative -> Path.expand(card["image_path"], Path.dirname(Path.expand(manifest_path)))
      end

    card
    |> Map.put("prototype_id", Map.get(card, "capture_id") || "prototype-#{index + 1}")
    |> Map.put("resolved_image_path", resolved_image_path)
  end

  defp evaluate_exact_case(card, manifest_path, opts) do
    run_case(card, manifest_path, :exact_match, card["oracle_card_id"], opts)
  end

  defp evaluate_holdout_cases([], _all_cards, _opts), do: []

  defp evaluate_holdout_cases(cases, all_cards, opts) do
    temp_dir =
      Path.join(
        System.tmp_dir!(),
        "grimoire-recognition-prototype-#{System.unique_integer([:positive])}"
      )

    File.mkdir_p!(temp_dir)

    try do
      Enum.map(cases, fn card ->
        holdout_cards =
          all_cards
          |> Enum.reject(&(prototype_id(&1) == prototype_id(card)))
          |> Enum.map(&absolute_manifest_card/1)

        manifest_path = Path.join(temp_dir, "#{prototype_id(card)}.json")
        RuntimeManifest.write_cards!(manifest_path, holdout_cards)
        run_case(card, manifest_path, :oracle_holdout, card["oracle_card_id"], opts)
      end)
    after
      File.rm_rf!(temp_dir)
    end
  end

  defp run_case(card, manifest_path, mode, expected_oracle_card_id, opts) do
    recognition_opts = runtime_opts(manifest_path, opts)

    case Recognition.recognize(
           %{
             image_path: card["resolved_image_path"],
             mime_type: mime_type_for(card["resolved_image_path"]),
             source: Atom.to_string(mode)
           },
           recognition_opts
         ) do
      {:ok, %Result{} = result} ->
        pass? = result.status == :match and result.oracle_card_id == expected_oracle_card_id

        %{
          mode: mode,
          capture_id: prototype_id(card),
          expected_oracle_card_id: expected_oracle_card_id,
          expected_name: card["name"],
          verdict: if(pass?, do: :pass, else: :fail),
          observed: observed_result(result),
          details: expected_details(result, card)
        }

      {:error, %Error{} = error} ->
        %{
          mode: mode,
          capture_id: prototype_id(card),
          expected_oracle_card_id: expected_oracle_card_id,
          expected_name: card["name"],
          verdict: :fail,
          observed: "error/#{error.reason}",
          details: error.message
        }
    end
  end

  defp runtime_opts(manifest_path, opts) do
    [
      adapter: Keyword.get(opts, :adapter, SystemAdapter),
      command: Keyword.get(opts, :command),
      timeout_ms: Keyword.get(opts, :timeout_ms),
      reference_manifest_path: manifest_path
    ]
    |> Enum.reject(fn {_key, value} -> is_nil(value) end)
  end

  defp holdout_cases(cards) do
    cards
    |> Enum.group_by(& &1["oracle_card_id"])
    |> Enum.flat_map(fn {_oracle_card_id, oracle_cards} ->
      if length(oracle_cards) > 1, do: oracle_cards, else: []
    end)
  end

  defp absolute_manifest_card(card) do
    card
    |> Map.drop(["resolved_image_path", "prototype_id"])
    |> Map.put("image_path", card["resolved_image_path"])
  end

  defp prototype_id(card),
    do: Map.get(card, "prototype_id") || Map.get(card, "capture_id") || "unknown"

  defp summarize(results) do
    total = length(results)
    passed = Enum.count(results, &(&1.verdict == :pass))

    %{
      total: total,
      passed: passed,
      failed: total - passed,
      success?: total > 0 and passed == total,
      sample_failures:
        results
        |> Enum.filter(&(&1.verdict == :fail))
        |> Enum.take(5)
    }
  end

  defp render_report(manifest_path, exact_summary, holdout_summary) do
    [
      "Recognition Tier A prototype report",
      "Manifest: #{manifest_path}",
      render_section("Exact self-match", exact_summary),
      render_section("Oracle holdout", holdout_summary)
    ]
    |> Enum.join("\n\n")
  end

  defp render_section(label, %{
         total: total,
         passed: passed,
         failed: failed,
         sample_failures: failures
       }) do
    [
      "#{label}: #{passed}/#{total} passed, #{failed} failed",
      render_failures(failures)
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.join("\n")
  end

  defp render_failures([]), do: nil

  defp render_failures(failures) do
    "Failures:\n" <>
      Enum.map_join(failures, "\n", fn failure ->
        "- #{failure.capture_id}: #{failure.observed} — #{failure.details}"
      end)
  end

  defp observed_result(%Result{status: :match} = result) do
    "match oracle=#{result.oracle_card_id} name=#{inspect(result.name)} confidence=#{format_confidence(result.confidence)}"
  end

  defp observed_result(%Result{status: :no_match} = result) do
    "no_match/#{result.failure_reason} oracle=#{result.oracle_card_id} name=#{inspect(result.name)} confidence=#{format_confidence(result.confidence)}"
  end

  defp expected_details(%Result{status: :match, oracle_card_id: oracle_card_id}, card) do
    if oracle_card_id == card["oracle_card_id"] do
      "expected oracle=#{card["oracle_card_id"]} name=#{inspect(card["name"])}"
    else
      "expected match oracle=#{card["oracle_card_id"]} name=#{inspect(card["name"])}"
    end
  end

  defp expected_details(%Result{} = _result, card) do
    "expected match oracle=#{card["oracle_card_id"]} name=#{inspect(card["name"])}"
  end

  defp format_confidence(nil), do: "n/a"
  defp format_confidence(value), do: :erlang.float_to_binary(value, decimals: 3)

  defp maybe_limit(cards, nil), do: cards
  defp maybe_limit(cards, limit) when is_integer(limit) and limit > 0, do: Enum.take(cards, limit)
  defp maybe_limit(cards, _limit), do: cards

  defp mime_type_for(path) do
    case String.downcase(Path.extname(path)) do
      ".png" -> "image/png"
      ".gif" -> "image/gif"
      ".webp" -> "image/webp"
      _other -> "image/jpeg"
    end
  end
end
