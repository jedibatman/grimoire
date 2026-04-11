defmodule Mix.Tasks.Recognition.Ml.PreparePartLocalization do
  @moduledoc """
  Prepares normalized artifact bundles for geometry-first part localization on
  the active recent-format cohort.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.{Manifest, PartLocalizer}

  @shortdoc "Prepares normalized inputs for part-localization work"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, invalid} =
      OptionParser.parse(args,
        strict: [
          captures: :string,
          labels: :string,
          output: :string,
          artifacts_dir: :string,
          limit: :integer,
          frame_family: :string,
          layout_family: :string,
          layout: :string
        ]
      )

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    Mix.Task.run("app.start")
    ML.ensure_workspace!()

    captures_path =
      Keyword.get(opts, :captures) || ML.workspace_path(["manifests", "reference_captures.jsonl"])

    labels_path =
      Keyword.get(opts, :labels) ||
        ML.workspace_path(["manifests", "reference_derived_labels.jsonl"])

    output_path =
      Keyword.get(opts, :output) ||
        ML.workspace_path(["reports", "part-localization-inputs.json"])

    artifacts_root =
      Keyword.get(opts, :artifacts_dir) ||
        ML.workspace_path(["reports", "part-localization-inputs"])

    scope = %{
      frame_family: Keyword.get(opts, :frame_family, PartLocalizer.active_scope().frame_family),
      layout_family:
        Keyword.get(opts, :layout_family, PartLocalizer.active_scope().layout_family),
      layout: Keyword.get(opts, :layout, PartLocalizer.active_scope().layout),
      canonical_card_frame: PartLocalizer.active_scope().canonical_card_frame
    }

    labels_by_capture_id =
      labels_path
      |> Manifest.read_rows!()
      |> Map.new(&{&1["capture_id"], &1})

    results =
      captures_path
      |> Manifest.read_rows!()
      |> Enum.filter(fn capture ->
        label = Map.get(labels_by_capture_id, capture["capture_id"])

        label &&
          File.regular?(ML.workspace_path([capture["image_path"]])) &&
          PartLocalizer.supported_scope?(capture, label,
            frame_family: scope.frame_family,
            layout_family: scope.layout_family,
            layout: scope.layout
          )
      end)
      |> maybe_take(Keyword.get(opts, :limit))
      |> Enum.map(fn capture ->
        label = Map.fetch!(labels_by_capture_id, capture["capture_id"])
        artifact_dir = Path.join(artifacts_root, capture["capture_id"])

        prepared =
          PartLocalizer.prepare_input!(
            ML.workspace_path([capture["image_path"]]),
            artifact_dir,
            frame_family: scope.frame_family,
            layout_family: scope.layout_family,
            layout: scope.layout
          )

        %{
          "capture_id" => capture["capture_id"],
          "image_path" => capture["image_path"],
          "released_at" => capture["released_at"],
          "frame_family" => capture["frame_family"],
          "canonical_card_frame" => capture["canonical_card_frame"],
          "layout_family" => label["layout_family"],
          "layout" => label["layout"],
          "normalized_image_path" => prepared.normalized_image_path,
          "landmarks_path" => prepared.landmarks_path,
          "localized_regions" => prepared.localized_regions,
          "localized_part_paths" => prepared.localized_part_paths,
          "planned_parts" => prepared.planned_parts,
          "status" => prepared.status
        }
      end)

    payload = %{
      generated_at: DateTime.utc_now() |> DateTime.truncate(:second) |> DateTime.to_iso8601(),
      active_scope: scope,
      total_selected: length(results),
      results: results
    }

    output_path
    |> Path.dirname()
    |> File.mkdir_p!()

    File.mkdir_p!(artifacts_root)
    File.write!(output_path, Jason.encode_to_iodata!(payload, pretty: true))

    Mix.shell().info(
      "Prepared #{payload.total_selected} part-localization inputs into #{artifacts_root}"
    )
  end

  defp maybe_take(rows, nil), do: rows
  defp maybe_take(rows, limit) when is_integer(limit) and limit > 0, do: Enum.take(rows, limit)
  defp maybe_take(rows, _limit), do: rows
end
