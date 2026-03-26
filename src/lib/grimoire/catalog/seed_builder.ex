defmodule Grimoire.Catalog.SeedBuilder do
  @moduledoc """
  Generates the committed MTG development seed from a Scryfall `default_cards` snapshot.
  """

  alias Grimoire.Catalog.Scryfall

  @mtg "mtg"
  @dataset_type "default_cards"
  @standard_set_types MapSet.new(["core", "expansion"])

  @doc """
  Refreshes the committed MTG development seed from a cached or provided snapshot file.
  """
  def refresh_mtg_seed(opts \\ []) do
    from_file = Keyword.get(opts, :from_file)

    dataset =
      case from_file do
        nil -> Scryfall.fetch_bulk_dataset!(@dataset_type)
        path -> local_file_dataset!(path)
      end

    source_path = from_file || Scryfall.ensure_bulk_file!(dataset)
    cards = build_seed_cards(source_path)
    seed_body = Jason.encode_to_iodata!(cards)

    write_seed_files!(seed_body, dataset, length(cards))

    {:ok,
     %{
       card_count: length(cards),
       dataset_type: @dataset_type,
       source_download_uri: dataset["download_uri"],
       source_updated_at: dataset["updated_at"]
     }}
  end

  defp build_seed_cards(source_path) do
    source_path
    |> payload_stream()
    |> Jaxon.Stream.from_enumerable()
    |> Jaxon.Stream.query([:root, :all])
    |> Enum.reduce([], fn payload, acc ->
      if seed_candidate?(payload) do
        [payload | acc]
      else
        acc
      end
    end)
    |> Enum.reverse()
    |> Enum.sort_by(&sort_key/1, :desc)
  end

  defp seed_candidate?(payload) do
    MapSet.member?(@standard_set_types, Map.get(payload, "set_type")) and
      required_fields_present?(payload)
  end

  defp required_fields_present?(payload) do
    Enum.all?(~w(id oracle_id name set collector_number), fn field ->
      case Map.get(payload, field) do
        value when is_binary(value) -> String.trim(value) != ""
        _ -> false
      end
    end)
  end

  defp sort_key(payload) do
    {
      normalize_sort_value(payload["released_at"], "9999-12-31"),
      normalize_sort_value(payload["set"], "zzz"),
      normalize_sort_value(payload["collector_number"], "zzz"),
      normalize_sort_value(payload["name"], "zzz"),
      Map.fetch!(payload, "id")
    }
  end

  defp normalize_sort_value(nil, default), do: default
  defp normalize_sort_value(value, _default), do: value

  defp write_seed_files!(seed_body, dataset, card_count) do
    seed_path = Grimoire.Catalog.seed_file_path()
    manifest_path = Grimoire.Catalog.seed_manifest_path()
    seed_dir = Path.dirname(seed_path)

    File.mkdir_p!(seed_dir)

    temp_seed_path = seed_path <> ".tmp"
    temp_manifest_path = manifest_path <> ".tmp"

    File.write!(temp_seed_path, :zlib.gzip(seed_body))

    manifest =
      %{
        "game" => @mtg,
        "provider" => "scryfall",
        "dataset_type" => @dataset_type,
        "selection" => "standard_set_printings_full",
        "card_count" => card_count,
        "generated_at" =>
          DateTime.utc_now() |> DateTime.truncate(:second) |> DateTime.to_iso8601(),
        "source_download_uri" => dataset["download_uri"],
        "source_updated_at" => dataset["updated_at"]
      }
      |> Jason.encode_to_iodata!(pretty: true)

    File.write!(temp_manifest_path, manifest)
    File.rename!(temp_seed_path, seed_path)
    File.rename!(temp_manifest_path, manifest_path)
  end

  defp payload_stream(path) do
    if String.ends_with?(path, ".gz") do
      gzip_file_stream(path)
    else
      File.stream!(path, [], 64_000)
    end
  end

  defp gzip_file_stream(path) do
    gzip_executable =
      System.find_executable("gzip") ||
        raise "A `gzip` executable is required to read compressed seed source files."

    Stream.resource(
      fn ->
        Port.open(
          {:spawn_executable, gzip_executable},
          [:binary, :exit_status, args: ["-dc", path]]
        )
      end,
      fn port ->
        receive do
          {^port, {:data, data}} ->
            {[data], port}

          {^port, {:exit_status, 0}} ->
            {:halt, port}

          {^port, {:exit_status, status}} ->
            raise "gzip exited with status #{status} while reading #{path}"
        after
          30_000 ->
            raise "Timed out while reading gzip data from #{path}"
        end
      end,
      fn port ->
        if Port.info(port) != nil do
          Port.close(port)
        end
      end
    )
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
