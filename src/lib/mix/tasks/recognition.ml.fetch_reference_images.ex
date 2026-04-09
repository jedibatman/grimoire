defmodule Mix.Tasks.Recognition.Ml.FetchReferenceImages do
  @moduledoc """
  Downloads Tier A reference images described by a bootstrap capture manifest.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.Manifest

  @shortdoc "Fetches reference images for a Tier A bootstrap manifest"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, _invalid} =
      OptionParser.parse(args,
        strict: [
          captures: :string,
          force: :boolean,
          limit: :integer
        ]
      )

    captures_path =
      Keyword.get(opts, :captures) || ML.workspace_path(["manifests", "reference_captures.jsonl"])

    force? = Keyword.get(opts, :force, false)
    limit = Keyword.get(opts, :limit)

    Application.ensure_all_started(:req)
    ML.ensure_workspace!()

    rows =
      captures_path
      |> Manifest.read_rows!()
      |> Enum.filter(&is_binary(Map.get(&1, "reference_image_uri")))
      |> maybe_take(limit)

    {downloaded, skipped} =
      Enum.reduce(rows, {0, 0}, fn row, {downloaded, skipped} ->
        destination = ML.workspace_path([row["image_path"]])

        if File.exists?(destination) and not force? do
          {downloaded, skipped + 1}
        else
          download_reference_image!(row["reference_image_uri"], destination)
          {downloaded + 1, skipped}
        end
      end)

    Mix.shell().info("Reference image fetch complete downloaded=#{downloaded} skipped=#{skipped}")
  end

  defp maybe_take(rows, nil), do: rows
  defp maybe_take(rows, limit) when is_integer(limit) and limit > 0, do: Enum.take(rows, limit)
  defp maybe_take(rows, _limit), do: rows

  defp download_reference_image!(uri, destination) do
    destination
    |> Path.dirname()
    |> File.mkdir_p!()

    response = Req.get!(url: uri, decode_body: false)

    case response.status do
      status when status in 200..299 ->
        File.write!(destination, response.body)

      status ->
        raise "failed to download #{uri}: HTTP #{status}"
    end
  end
end
