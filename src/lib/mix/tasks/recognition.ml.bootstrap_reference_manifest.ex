defmodule Mix.Tasks.Recognition.Ml.BootstrapReferenceManifest do
  @moduledoc """
  Builds a Tier A bootstrap capture manifest from catalog-linked print images.
  """

  use Mix.Task

  import Ecto.Query

  alias Grimoire.Catalog.Print
  alias Grimoire.Recognition.ML
  alias Grimoire.Recognition.ML.Manifest
  alias Grimoire.Repo

  @shortdoc "Bootstraps a Tier A reference capture manifest from the catalog"

  @impl Mix.Task
  def run(args) do
    {opts, _argv, _invalid} =
      OptionParser.parse(args,
        strict: [
          output: :string,
          limit: :integer,
          set_code: :keep,
          oracle_card_id: :keep
        ]
      )

    Mix.Task.run("app.start")
    ML.ensure_workspace!()

    output_path =
      Keyword.get(opts, :output) || ML.workspace_path(["manifests", "reference_captures.jsonl"])

    rows =
      opts
      |> reference_query()
      |> Repo.all()
      |> Enum.map(&capture_row/1)

    Manifest.write_rows!(output_path, rows)
    report = Manifest.validate_file(:captures, output_path)

    if report.valid? do
      Mix.shell().info("Wrote Tier A bootstrap manifest to #{output_path}")
      Mix.shell().info("rows=#{report.row_count} digest=#{report.digest}")
    else
      Mix.raise("""
      Bootstrap reference manifest failed validation

      #{Enum.join(report.errors, "\n")}
      """)
    end
  end

  defp reference_query(opts) do
    set_codes = Keyword.get_values(opts, :set_code) |> Enum.map(&String.downcase/1)
    oracle_card_ids = Keyword.get_values(opts, :oracle_card_id)

    base_query =
      from(print in Print,
        where: print.game == "mtg" and not is_nil(print.image_uri),
        order_by: [asc: print.set_code, asc: print.collector_number, asc: print.id]
      )

    base_query
    |> maybe_filter_set_codes(set_codes)
    |> maybe_filter_oracle_card_ids(oracle_card_ids)
    |> maybe_limit(Keyword.get(opts, :limit))
  end

  defp maybe_filter_set_codes(query, []), do: query

  defp maybe_filter_set_codes(query, set_codes) do
    from(print in query, where: fragment("lower(?)", print.set_code) in ^set_codes)
  end

  defp maybe_filter_oracle_card_ids(query, []), do: query

  defp maybe_filter_oracle_card_ids(query, oracle_card_ids) do
    from(print in query, where: print.oracle_card_id in ^oracle_card_ids)
  end

  defp maybe_limit(query, nil), do: query

  defp maybe_limit(query, limit) when is_integer(limit) and limit > 0,
    do: from(print in query, limit: ^limit)

  defp maybe_limit(query, _limit), do: query

  defp capture_row(print) do
    %{
      "capture_id" => ML.stable_uuid("tier-a:#{print.id}"),
      "image_path" => reference_image_path(print),
      "source_tier" => "A",
      "source_kind" => "reference",
      "oracle_card_id" => print.oracle_card_id,
      "print_id" => print.id,
      "set_code" => print.set_code,
      "collector_number" => print.collector_number,
      "art_variant_key" => art_variant_key(print),
      "capture_device" => nil,
      "capture_context" => "unknown",
      "consent_scope" => "unknown",
      "created_at" => created_at(print),
      "reference_image_uri" => print.image_uri
    }
  end

  defp reference_image_path(print) do
    ext =
      print.image_uri
      |> URI.parse()
      |> Map.get(:path)
      |> Path.extname()
      |> case do
        "" -> ".jpg"
        value -> value
      end

    Path.join([
      "raw",
      "reference",
      String.downcase(print.set_code || "unknown"),
      "#{print.id}#{ext}"
    ])
  end

  defp art_variant_key(print) do
    payload = print.payload || %{}

    Map.get(payload, "illustration_id") ||
      get_in(payload, ["card_faces", Access.at(0), "illustration_id"]) ||
      print.variation_root_print_id ||
      "#{String.downcase(print.set_code || "unknown")}:#{print.collector_number}:#{print.id}"
  end

  defp created_at(%{inserted_at: %DateTime{} = inserted_at}),
    do: inserted_at |> DateTime.truncate(:second) |> DateTime.to_iso8601()

  defp created_at(_print),
    do: DateTime.utc_now() |> DateTime.truncate(:second) |> DateTime.to_iso8601()
end
