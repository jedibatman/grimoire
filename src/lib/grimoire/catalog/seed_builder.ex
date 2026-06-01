defmodule Grimoire.Catalog.SeedBuilder do
  @moduledoc """
  Generates the committed MTG development seed from a Scryfall `default_cards` snapshot.
  """

  alias Grimoire.Catalog.{Dataset, Scryfall, SetFamily}
  alias Grimoire.Catalog.Symbology

  @mtg "mtg"
  @dataset_type "default_cards"
  @full_catalog_selection "full_default_cards"

  @doc """
  Refreshes the committed MTG development seed from a cached or provided snapshot file.
  """
  def refresh_mtg_seed(opts \\ []) do
    from_file = Keyword.get(opts, :from_file)

    cards_dataset =
      case from_file do
        nil -> Scryfall.fetch_bulk_dataset!(@dataset_type)
        path -> local_file_dataset!(path)
      end

    sets_dataset = Scryfall.fetch_sets!()
    symbology = Scryfall.fetch_symbology!()
    source_path = from_file || Scryfall.ensure_bulk_file!(cards_dataset)
    resolved_sets = sets_dataset["rows"] |> Enum.map(& &1) |> SetFamily.resolve()

    %{
      cards: cards,
      oracle_count: oracle_count,
      standard_family_print_count: standard_family_print_count
    } = build_seed_cards(source_path, resolved_sets)

    seed_body = Jason.encode_to_iodata!(cards)

    write_seed_files!(
      seed_body,
      sets_dataset["rows"],
      symbology,
      cards_dataset,
      sets_dataset,
      oracle_count,
      length(cards),
      standard_family_print_count
    )

    {:ok,
     %{
       oracle_count: oracle_count,
       print_count: length(cards),
       standard_family_print_count: standard_family_print_count,
       set_count: length(sets_dataset["rows"]),
       symbol_count: length(symbology),
       dataset_type: @dataset_type,
       source_download_uri: cards_dataset["download_uri"],
       source_updated_at: cards_dataset["updated_at"],
       sets_source_uri: sets_dataset["download_uri"],
       sets_updated_at: sets_dataset["updated_at"]
     }}
  end

  defp build_seed_cards(source_path, resolved_sets) do
    selected_oracle_ids = Dataset.selected_oracle_ids(source_path, :seed, resolved_sets)

    source_path
    |> Dataset.payload_stream()
    |> Enum.reduce({[], 0}, fn payload, {acc, standard_family_print_count} ->
      cond do
        not Dataset.payload_valid?(payload) ->
          {acc, standard_family_print_count}

        MapSet.member?(selected_oracle_ids, payload["oracle_id"]) ->
          {[payload | acc],
           next_standard_family_print_count(standard_family_print_count, payload, resolved_sets)}

        true ->
          {acc, standard_family_print_count}
      end
    end)
    |> then(fn {cards, standard_family_print_count} ->
      %{
        cards: Enum.sort_by(cards, &sort_key/1, :desc),
        oracle_count: MapSet.size(selected_oracle_ids),
        standard_family_print_count: standard_family_print_count
      }
    end)
  end

  defp sort_key(payload) do
    {
      normalize_sort_value(payload["released_at"], "9999-12-31"),
      normalize_sort_value(payload["set_type"], "zzz"),
      normalize_sort_value(payload["set"], "zzz"),
      normalize_sort_value(payload["collector_number"], "zzz"),
      normalize_sort_value(payload["name"], "zzz"),
      Map.fetch!(payload, "id")
    }
  end

  defp normalize_sort_value(nil, default), do: default
  defp normalize_sort_value(value, _default), do: value

  defp next_standard_family_print_count(standard_family_print_count, payload, resolved_sets) do
    if Dataset.standard_family_print?(payload, resolved_sets) do
      standard_family_print_count + 1
    else
      standard_family_print_count
    end
  end

  defp write_seed_files!(
         seed_body,
         set_rows,
         symbology,
         cards_dataset,
         sets_dataset,
         oracle_count,
         print_count,
         standard_family_print_count
       ) do
    seed_path = Grimoire.Catalog.seed_file_path()
    manifest_path = Grimoire.Catalog.seed_manifest_path()
    sets_seed_path = Grimoire.Catalog.sets_seed_path()
    symbology_seed_path = Symbology.seed_path()
    seed_dir = Path.dirname(seed_path)

    File.mkdir_p!(seed_dir)

    temp_seed_path = seed_path <> ".tmp"
    temp_manifest_path = manifest_path <> ".tmp"
    temp_sets_path = sets_seed_path <> ".tmp"
    temp_symbology_path = symbology_seed_path <> ".tmp"

    File.write!(temp_seed_path, :zlib.gzip(seed_body))
    File.write!(temp_sets_path, Jason.encode_to_iodata!(set_rows, pretty: true))
    File.write!(temp_symbology_path, Jason.encode_to_iodata!(symbology, pretty: true))

    manifest =
      %{
        "game" => @mtg,
        "provider" => "scryfall",
        "dataset_type" => @dataset_type,
        "selection" => @full_catalog_selection,
        "oracle_count" => oracle_count,
        "print_count" => print_count,
        "standard_family_print_count" => standard_family_print_count,
        "set_count" => length(set_rows),
        "symbol_count" => length(symbology),
        "generated_at" =>
          DateTime.utc_now() |> DateTime.truncate(:second) |> DateTime.to_iso8601(),
        "source_download_uri" => cards_dataset["download_uri"],
        "source_updated_at" => cards_dataset["updated_at"],
        "sets_source_uri" => sets_dataset["download_uri"],
        "sets_updated_at" => sets_dataset["updated_at"],
        "sets_digest" => sets_dataset["digest"],
        "symbology_source_uri" => "https://api.scryfall.com/symbology"
      }
      |> Jason.encode_to_iodata!(pretty: true)

    File.write!(temp_manifest_path, manifest)
    File.rename!(temp_seed_path, seed_path)
    File.rename!(temp_sets_path, sets_seed_path)
    File.rename!(temp_symbology_path, symbology_seed_path)
    File.rename!(temp_manifest_path, manifest_path)

    Symbology.reload!()
  end

  defp local_file_dataset!(path) when is_binary(path) do
    expanded_path = Path.expand(path)

    if File.exists?(expanded_path) do
      %{
        "download_uri" => source_download_uri_for_path(expanded_path),
        "updated_at" => file_mtime!(expanded_path)
      }
    else
      raise "Catalog seed source file was not found: #{expanded_path}"
    end
  end

  defp source_download_uri_for_path(path) do
    basename = Path.basename(path)

    case Regex.run(~r/^default-cards-(.+)\.json(?:\.gz)?$/, basename) do
      [_, timestamp] ->
        "https://data.scryfall.io/default-cards/default-cards-#{timestamp}.json"

      _no_match ->
        "local://" <> basename
    end
  end

  defp file_mtime!(path) do
    path
    |> File.stat!()
    |> Map.fetch!(:mtime)
    |> NaiveDateTime.from_erl!()
    |> DateTime.from_naive!("Etc/UTC")
    |> DateTime.to_iso8601()
  end
end
