defmodule Grimoire.Recognition.ML.Anatomy do
  @moduledoc """
  Anatomy-first metadata extraction and lookup over Tier A reference images.
  """

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.{Manifest, MetadataLookup, OCR}

  @doc """
  Extracts metadata from one card image using the current OCR region template.
  """
  def extract_metadata(image_path, opts \\ []) when is_binary(image_path) do
    layout_family = Keyword.get(opts, :layout_family, "single_face_physical")
    layout = Keyword.get(opts, :layout, "normal")

    regions = OCR.extract_regions(image_path, layout_family, layout)

    collector =
      MetadataLookup.parse_collector_strip(regions.collector_strip.normalized_text || "")

    %{
      layout_family: layout_family,
      layout: layout,
      title_text: regions.title.raw_text,
      title_text_normalized: MetadataLookup.normalize_title(regions.title.normalized_text),
      mana_cost_text: regions.mana_cost.raw_text,
      mana_cost_text_normalized: regions.mana_cost.normalized_text,
      type_line_text: regions.type_line.raw_text,
      type_line_text_normalized:
        MetadataLookup.normalize_type_line(regions.type_line.normalized_text),
      collector_strip_text: regions.collector_strip.raw_text,
      collector_number_text: collector.collector_number_text,
      set_code_text: collector.set_code_text,
      regions: regions
    }
  end

  @doc """
  Recognizes one card image by extracting metadata and searching the label
  corpus.
  """
  def recognize(image_path, label_rows, opts \\ [])
      when is_binary(image_path) and is_list(label_rows) do
    metadata = extract_metadata(image_path, opts)
    candidates = MetadataLookup.lookup(metadata, label_rows, opts)

    %{
      metadata: metadata,
      candidates: candidates,
      best_candidate: List.first(candidates)
    }
  end

  @doc """
  Evaluates the anatomy-first prototype over downloaded normal-layout Tier A
  images.
  """
  def evaluate(opts \\ []) do
    captures_path =
      Keyword.get(opts, :captures) || ML.workspace_path(["manifests", "reference_captures.jsonl"])

    labels_path =
      Keyword.get(opts, :labels) ||
        ML.workspace_path(["manifests", "reference_derived_labels.jsonl"])

    limit = Keyword.get(opts, :limit, 20)
    label_rows = MetadataLookup.load_label_rows!(labels_path)
    label_by_capture_id = Map.new(label_rows, &{&1["capture_id"], &1})

    rows =
      captures_path
      |> Manifest.read_rows!()
      |> Enum.filter(fn capture ->
        label = Map.get(label_by_capture_id, capture["capture_id"])

        ((File.regular?(ML.workspace_path([capture["image_path"]])) and
            label) &&
           label["layout_family"] == "single_face_physical") and
          label["layout"] == "normal"
      end)
      |> Enum.take(limit)

    results =
      Enum.map(rows, fn capture ->
        image_path = ML.workspace_path([capture["image_path"]])
        expected = Map.fetch!(label_by_capture_id, capture["capture_id"])
        recognition = recognize(image_path, label_rows)
        best = recognition.best_candidate

        title_exact? =
          recognition.metadata.title_text_normalized ==
            MetadataLookup.normalize_title(expected["title_text"])

        %{
          capture_id: capture["capture_id"],
          image_path: capture["image_path"],
          expected_oracle_card_id: expected["oracle_card_id"],
          expected_title_text: expected["title_text"],
          expected_type_line_text: expected["type_line_text"],
          extracted_title_text: recognition.metadata.title_text,
          extracted_title_text_normalized: recognition.metadata.title_text_normalized,
          extracted_type_line_text: recognition.metadata.type_line_text,
          extracted_collector_number_text: recognition.metadata.collector_number_text,
          title_exact?: title_exact?,
          verdict:
            if(best && best.oracle_card_id == expected["oracle_card_id"], do: :pass, else: :fail),
          best_candidate: best,
          top_candidates: recognition.candidates
        }
      end)

    summary = %{
      total: length(results),
      title_exact: Enum.count(results, & &1.title_exact?),
      lookup_passed: Enum.count(results, &(&1.verdict == :pass))
    }

    %{
      summary: summary,
      results: results,
      report: render_report(summary, results)
    }
  end

  defp render_report(summary, results) do
    [
      "Recognition anatomy-first prototype report",
      "Total: #{summary.total}",
      "Title exact: #{summary.title_exact}/#{summary.total}",
      "Lookup passed: #{summary.lookup_passed}/#{summary.total}",
      render_failures(results)
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.join("\n\n")
  end

  defp render_failures(results) do
    case failing_results(results) do
      [] ->
        nil

      failures ->
        "Failures:\n" <>
          Enum.map_join(failures, "\n", fn failure ->
            extracted =
              inspect(failure.extracted_title_text_normalized || failure.extracted_title_text)

            "- #{failure.capture_id}: extracted_title=#{extracted} expected=#{inspect(failure.expected_title_text)} best=#{best_candidate_summary(failure.best_candidate)}"
          end)
    end
  end

  defp failing_results(results) do
    results
    |> Enum.filter(&(&1.verdict == :fail))
    |> Enum.take(10)
  end

  defp best_candidate_summary(nil), do: "none"
  defp best_candidate_summary(candidate), do: "#{candidate.title_text} (#{candidate.score})"
end
