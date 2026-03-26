defmodule Grimoire.Catalog do
  @moduledoc """
  Canonical trading-card catalog access, search, and import helpers.

  The first implementation supports MTG printings imported from Scryfall bulk data.
  """

  import Ecto.Query, warn: false

  alias Grimoire.Catalog.{Card, Import, Scryfall, SeedBuilder}
  alias Grimoire.Repo

  @mtg "mtg"
  @provider "scryfall"
  @dataset_type "default_cards"
  @page_size 20
  @token_similarity_threshold 0.55

  @doc """
  Returns true when the local catalog has a successful import for the given game.
  """
  def catalog_ready?(game \\ @mtg) do
    not is_nil(latest_successful_import(game))
  end

  @doc """
  Returns the latest successful catalog import for the given game, if present.
  """
  def latest_successful_import(game \\ @mtg, opts \\ []) do
    source_kind = Keyword.get(opts, :source_kind)

    Import
    |> where(
      [i],
      i.game == ^game and i.provider == ^@provider and i.dataset_type == ^@dataset_type
    )
    |> where([i], i.status == "completed")
    |> maybe_filter_source_kind(source_kind)
    |> order_by([i], desc: i.finished_at, desc: i.inserted_at)
    |> limit(1)
    |> Repo.one()
  end

  @doc """
  Fetches a single MTG catalog printing by Scryfall UUID.
  """
  def get_mtg_card!(id) do
    Repo.get_by!(Card, id: id, game: @mtg, provider: @provider)
  end

  @doc """
  Fetches a single MTG catalog printing by Scryfall UUID.
  """
  def fetch_mtg_card(id) do
    case Repo.get_by(Card, id: id, game: @mtg, provider: @provider) do
      nil -> {:error, :not_found}
      card -> {:ok, card}
    end
  end

  @doc """
  Returns related MTG printings for the same Oracle card.
  """
  def list_related_mtg_printings(%Card{} = card) do
    from(c in Card,
      where:
        c.game == ^@mtg and c.provider == ^@provider and c.oracle_id == ^card.oracle_id and
          c.id != ^card.id,
      order_by: [desc_nulls_last: c.released_at, asc: c.set_code, asc: c.collector_number]
    )
    |> Repo.all()
  end

  @doc """
  Searches the local MTG catalog.
  """
  def search_mtg_cards(params) when is_map(params) or is_list(params) do
    params = Enum.into(params, %{})

    with true <- catalog_ready?(),
         query when is_binary(query) and query != "" <-
           normalize_search(params["q"] || params[:q]) do
      page = parse_page(params["page"] || params[:page])
      set_code = normalize_optional_value(params["set_code"] || params[:set_code])

      collector_number =
        normalize_optional_value(params["collector_number"] || params[:collector_number])

      queryable =
        Card
        |> where([c], c.game == ^@mtg and c.provider == ^@provider)
        |> where([c], c.search_text != "")
        |> where(^search_predicate(query))
        |> maybe_filter_set_code(set_code)
        |> maybe_filter_collector_number(collector_number)

      total_entries = Repo.aggregate(queryable, :count, :id)

      entries =
        queryable
        |> order_by(^search_order(query))
        |> limit(^@page_size)
        |> offset(^(max(page - 1, 0) * @page_size))
        |> Repo.all()

      {:ok,
       %{
         entries: entries,
         page: page,
         page_size: @page_size,
         total_entries: total_entries,
         total_pages: max(div(total_entries + @page_size - 1, @page_size), 1)
       }}
    else
      false ->
        {:error, :catalog_not_synced}

      _blank ->
        {:ok, %{entries: [], page: 1, page_size: @page_size, total_entries: 0, total_pages: 1}}
    end
  end

  @doc """
  Imports or refreshes the local MTG catalog from Scryfall bulk data.
  """
  def sync_mtg(opts \\ []) do
    force? = Keyword.get(opts, :force, false)
    from_file = Keyword.get(opts, :from_file)

    dataset =
      case from_file do
        nil -> Scryfall.fetch_bulk_dataset!(@dataset_type)
        path -> local_file_dataset!(path)
      end

    latest_import = latest_successful_import(@mtg, source_kind: "snapshot")
    started_at = DateTime.utc_now() |> DateTime.truncate(:second)

    if from_file == nil and not force? and import_current?(latest_import, dataset) do
      {:ok,
       Repo.insert!(
         Import.changeset(%Import{}, skipped_import_attrs(dataset, started_at, "snapshot"))
       )}
    else
      import =
        Repo.insert!(
          Import.changeset(%Import{}, started_import_attrs(dataset, started_at, "snapshot"))
        )

      source_path = from_file || Scryfall.ensure_bulk_file!(dataset)

      case import_dataset(import, source_path) do
        {:ok, completed_import} ->
          {:ok, completed_import}

        {:error, reason} ->
          finished_at = DateTime.utc_now() |> DateTime.truncate(:second)

          Repo.update!(
            Import.changeset(import, %{
              status: "failed",
              finished_at: finished_at,
              error_summary: Exception.message(reason)
            })
          )

          {:error, reason}
      end
    end
  end

  @doc """
  Bootstraps the local MTG catalog from the committed development seed.
  """
  def bootstrap_mtg(opts \\ []) do
    force? = Keyword.get(opts, :force, false)

    if catalog_ready?() and not force? do
      {:ok, :noop}
    else
      started_at = DateTime.utc_now() |> DateTime.truncate(:second)
      dataset = seed_dataset!()

      import =
        Repo.insert!(
          Import.changeset(%Import{}, started_import_attrs(dataset, started_at, "seed"))
        )

      case import_dataset(import, seed_file_path()) do
        {:ok, completed_import} ->
          {:ok, completed_import}

        {:error, reason} ->
          finished_at = DateTime.utc_now() |> DateTime.truncate(:second)

          Repo.update!(
            Import.changeset(import, %{
              status: "failed",
              finished_at: finished_at,
              error_summary: Exception.message(reason)
            })
          )

          {:error, reason}
      end
    end
  end

  @doc """
  Regenerates the committed MTG development seed from a full `default_cards` snapshot.
  """
  def refresh_mtg_seed(opts \\ []) do
    SeedBuilder.refresh_mtg_seed(opts)
  end

  @doc """
  Runs an MTG catalog import from either the committed seed or the full snapshot path.
  """
  def import_mtg("seed", opts), do: import_mtg(:seed, opts)
  def import_mtg("snapshot", opts), do: import_mtg(:snapshot, opts)

  def import_mtg(:seed, opts) when is_list(opts) do
    case Keyword.get(opts, :from_file) do
      nil -> bootstrap_mtg(opts)
      _path -> {:error, :seed_from_file_not_supported}
    end
  end

  def import_mtg(:snapshot, opts) when is_list(opts), do: sync_mtg(opts)
  def import_mtg(_source, _opts), do: {:error, :invalid_source}

  @doc """
  Returns the committed MTG development seed path.
  """
  def seed_file_path do
    config_seed_path(
      :seed_file_path,
      Path.expand("../../priv/catalog/mtg/default_cards_seed.json.gz", __DIR__)
    )
  end

  @doc """
  Returns the committed MTG development seed manifest path.
  """
  def seed_manifest_path do
    config_seed_path(
      :seed_manifest_path,
      Path.expand("../../priv/catalog/mtg/default_cards_seed_manifest.json", __DIR__)
    )
  end

  defp search_predicate(query) do
    query_pattern = "%#{query}%"
    query_tokens = query_tokens(query)

    dynamic(
      [c],
      ilike(c.name, ^query_pattern) or
        fragment(
          "EXISTS (SELECT 1 FROM unnest(?) AS face_name WHERE lower(face_name) LIKE ?)",
          c.face_names,
          ^query_pattern
        ) or ^query_tokens_predicate(query_tokens)
    )
  end

  defp search_order(query) do
    prefix_pattern = query <> "%"
    substring_pattern = "%#{query}%"

    [
      asc:
        dynamic(
          [c],
          fragment(
            """
            CASE
              WHEN lower(?) = ? OR EXISTS (SELECT 1 FROM unnest(?) AS face_name WHERE lower(face_name) = ?) THEN 0
              WHEN lower(?) LIKE ? OR EXISTS (SELECT 1 FROM unnest(?) AS face_name WHERE lower(face_name) LIKE ?) THEN 1
              WHEN lower(?) LIKE ? OR EXISTS (SELECT 1 FROM unnest(?) AS face_name WHERE lower(face_name) LIKE ?) THEN 2
              ELSE 3
            END
            """,
            c.name,
            ^query,
            c.face_names,
            ^query,
            c.name,
            ^prefix_pattern,
            c.face_names,
            ^prefix_pattern,
            c.name,
            ^substring_pattern,
            c.face_names,
            ^substring_pattern
          )
        ),
      desc:
        dynamic(
          [c],
          fragment(
            """
            GREATEST(
              similarity(lower(?), ?),
              word_similarity(lower(?), ?),
              COALESCE(
                (
                  SELECT MAX(
                    GREATEST(
                      similarity(lower(face_name), ?),
                      word_similarity(lower(face_name), ?)
                    )
                  )
                  FROM unnest(?) AS face_name
                ),
                0
              )
            )
            """,
            c.name,
            ^query,
            c.name,
            ^query,
            ^query,
            ^query,
            c.face_names
          )
        ),
      desc_nulls_last: dynamic([c], c.released_at),
      asc: dynamic([c], c.name),
      asc: dynamic([c], c.set_code),
      asc: dynamic([c], c.collector_number)
    ]
  end

  defp maybe_filter_set_code(query, nil), do: query

  defp maybe_filter_set_code(query, set_code) do
    where(query, [c], c.set_code == ^String.upcase(set_code))
  end

  defp maybe_filter_collector_number(query, nil), do: query

  defp maybe_filter_collector_number(query, collector_number) do
    where(query, [c], c.collector_number == ^collector_number)
  end

  defp query_tokens(query) do
    query
    |> String.split(~r/\s+/, trim: true)
    |> Enum.map(&String.trim/1)
    |> Enum.reject(&(&1 == ""))
    |> Enum.uniq()
  end

  defp query_tokens_predicate([]), do: dynamic(false)

  defp query_tokens_predicate(tokens) do
    Enum.reduce(tokens, dynamic(true), fn token, dynamic_predicate ->
      token_pattern = "%#{token}%"
      levenshtein_threshold = token_levenshtein_threshold(token)

      token_match =
        dynamic(
          [c],
          fragment("lower(?) LIKE ?", c.name, ^token_pattern) or
            fragment(
              "word_similarity(lower(?), ?) >= ?",
              c.name,
              ^token,
              ^@token_similarity_threshold
            ) or
            fragment(
              "word_similarity(?, ?) >= ?",
              c.search_text,
              ^token,
              ^@token_similarity_threshold
            ) or
            fragment(
              """
              EXISTS (
                SELECT 1
                FROM regexp_split_to_table(?, ' +') AS search_token
                WHERE levenshtein_less_equal(search_token, ?, ?) <= ?
              )
              """,
              c.search_text,
              ^token,
              ^levenshtein_threshold,
              ^levenshtein_threshold
            ) or
            fragment(
              """
              EXISTS (
                SELECT 1
                FROM unnest(?) AS face_name
                WHERE lower(face_name) LIKE ?
                   OR word_similarity(lower(face_name), ?) >= ?
              )
              """,
              c.face_names,
              ^token_pattern,
              ^token,
              ^@token_similarity_threshold
            )
        )

      dynamic([c], ^dynamic_predicate and ^token_match)
    end)
  end

  defp token_levenshtein_threshold(token) do
    case String.length(token) do
      length when length <= 4 -> 1
      _ -> 2
    end
  end

  defp import_dataset(%Import{} = import, path) do
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    Repo.transaction(
      fn ->
        {card_count, skipped_count, skipped_reasons} =
          path
          |> payload_stream()
          |> Jaxon.Stream.query([:root, :all])
          |> Enum.reduce({[], 0, 0, %{}}, &reduce_import_payload(&1, &2, import, now))
          |> flush_remaining_rows()

        from(c in Card,
          where:
            c.game == ^@mtg and c.provider == ^@provider and
              (is_nil(c.catalog_import_id) or c.catalog_import_id != ^import.id)
        )
        |> Repo.delete_all()

        finished_at = DateTime.utc_now() |> DateTime.truncate(:second)

        completed_import =
          import
          |> Import.changeset(%{
            status: "completed",
            card_count: card_count,
            skipped_count: skipped_count,
            warning_summary: skipped_reason_summary(skipped_reasons),
            finished_at: finished_at
          })
          |> Repo.update!()

        completed_import
      end,
      timeout: :infinity
    )
    |> case do
      {:ok, completed_import} -> {:ok, completed_import}
      {:error, reason} -> {:error, reason}
    end
  rescue
    error -> {:error, error}
  end

  defp upsert_catalog_rows(rows) do
    Repo.insert_all(
      Card,
      rows,
      on_conflict:
        {:replace,
         [
           :game,
           :provider,
           :oracle_id,
           :name,
           :face_names,
           :set_code,
           :set_name,
           :collector_number,
           :released_at,
           :layout,
           :rarity,
           :scryfall_uri,
           :image_uri,
           :search_text,
           :payload,
           :catalog_import_id,
           :updated_at
         ]},
      conflict_target: [:id]
    )
  end

  defp catalog_row(payload, import, now) do
    case missing_required_fields(payload) do
      [] ->
        face_names = face_names(payload)
        name = payload["name"]
        set_code = payload["set"]
        collector_number = payload["collector_number"]

        {:ok,
         %{
           id: payload["id"],
           game: @mtg,
           provider: @provider,
           oracle_id: payload["oracle_id"],
           name: name,
           face_names: face_names,
           set_code: String.upcase(set_code),
           set_name: payload["set_name"] || set_code,
           collector_number: collector_number,
           released_at: parse_date(payload["released_at"]),
           layout: payload["layout"],
           rarity: payload["rarity"],
           scryfall_uri: payload["scryfall_uri"],
           image_uri: image_uri(payload),
           search_text: search_text(name, face_names),
           payload: payload,
           catalog_import_id: import.id,
           inserted_at: now,
           updated_at: now
         }}

      missing_fields ->
        {:skip, "missing " <> Enum.join(missing_fields, ", ")}
    end
  end

  defp face_names(%{"card_faces" => faces}) when is_list(faces) do
    faces
    |> Enum.map(&Map.get(&1, "name"))
    |> Enum.reject(&is_nil/1)
    |> Enum.uniq()
  end

  defp face_names(_payload), do: []

  defp image_uri(%{"image_uris" => %{"normal" => uri}}), do: uri

  defp image_uri(%{"card_faces" => faces}) when is_list(faces) do
    faces
    |> Enum.find_value(fn face ->
      get_in(face, ["image_uris", "normal"])
    end)
  end

  defp image_uri(_payload), do: nil

  defp search_text(name, face_names) do
    [name | face_names]
    |> Enum.join(" ")
    |> String.downcase()
    |> String.trim()
  end

  defp parse_date(nil), do: nil

  defp parse_date(value) when is_binary(value) do
    case Date.from_iso8601(value) do
      {:ok, date} -> date
      _ -> nil
    end
  end

  defp started_import_attrs(dataset, started_at, source_kind) do
    %{
      game: @mtg,
      provider: @provider,
      dataset_type: @dataset_type,
      source_kind: source_kind,
      download_uri: dataset["download_uri"],
      source_updated_at: parse_datetime(dataset["updated_at"]),
      size: dataset["size"],
      status: "started",
      started_at: started_at
    }
  end

  defp skipped_import_attrs(dataset, started_at, source_kind) do
    started_import_attrs(dataset, started_at, source_kind)
    |> Map.merge(%{status: "skipped", finished_at: started_at})
  end

  defp import_current?(nil, _dataset), do: false

  defp import_current?(%Import{} = import, dataset) do
    import.download_uri == dataset["download_uri"] and
      DateTime.compare(import.source_updated_at, parse_datetime(dataset["updated_at"])) == :eq and
      import.size == dataset["size"]
  end

  defp parse_datetime(nil), do: nil

  defp parse_datetime(value) do
    {:ok, datetime, _offset} = DateTime.from_iso8601(value)
    DateTime.truncate(datetime, :second)
  end

  defp local_file_dataset!(path) when is_binary(path) do
    expanded_path = Path.expand(path)

    if File.exists?(expanded_path) do
      %{
        "download_uri" => "file://" <> expanded_path,
        "updated_at" => file_mtime!(expanded_path),
        "size" => File.stat!(expanded_path).size
      }
    else
      raise "Catalog sync file was not found: #{expanded_path}"
    end
  end

  defp seed_dataset! do
    manifest =
      seed_manifest_path()
      |> File.read!()
      |> Jason.decode!()

    %{
      "download_uri" => manifest["source_download_uri"] || manifest["download_uri"],
      "updated_at" => manifest["source_updated_at"],
      "size" => File.stat!(seed_file_path()).size
    }
  end

  defp config_seed_path(key, default) do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(key, default)
  end

  defp payload_stream(path) do
    if String.ends_with?(path, ".gz") do
      gzip_file_stream(path)
    else
      File.stream!(path, [], 64_000)
    end
    |> Jaxon.Stream.from_enumerable()
  end

  defp gzip_file_stream(path) do
    gzip_executable =
      System.find_executable("gzip") ||
        raise "A `gzip` executable is required to import compressed catalog files."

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

  defp missing_required_fields(payload) do
    [
      required_field(payload, "id"),
      required_field(payload, "oracle_id"),
      required_field(payload, "name"),
      required_field(payload, "set"),
      required_field(payload, "collector_number")
    ]
    |> Enum.reject(&is_nil/1)
  end

  defp required_field(payload, field) do
    case Map.get(payload, field) do
      value when is_binary(value) and value != "" -> nil
      _ -> field
    end
  end

  defp flush_remaining_rows({rows, imported, skipped, reasons}) do
    rows = Enum.reverse(rows)

    if rows != [] do
      upsert_catalog_rows(rows)
    end

    {imported + length(rows), skipped, reasons}
  end

  defp reduce_import_payload(payload, {rows, imported, skipped, reasons}, import, now) do
    case catalog_row(payload, import, now) do
      {:ok, row} ->
        maybe_flush_import_rows([row | rows], imported, skipped, reasons)

      {:skip, reason} ->
        {rows, imported, skipped + 1, Map.update(reasons, reason, 1, &(&1 + 1))}
    end
  end

  defp maybe_flush_import_rows(rows, imported, skipped, reasons) when length(rows) >= 250 do
    upsert_catalog_rows(Enum.reverse(rows))
    {[], imported + 250, skipped, reasons}
  end

  defp maybe_flush_import_rows(rows, imported, skipped, reasons) do
    {rows, imported, skipped, reasons}
  end

  defp skipped_reason_summary(skipped_reasons) when map_size(skipped_reasons) == 0, do: nil

  defp skipped_reason_summary(skipped_reasons) do
    skipped_reasons
    |> Enum.sort_by(fn {reason, count} -> {-count, reason} end)
    |> Enum.map_join("; ", fn {reason, count} -> "#{count} #{reason}" end)
  end

  defp maybe_filter_source_kind(query, nil), do: query

  defp maybe_filter_source_kind(query, source_kind) do
    where(query, [i], i.source_kind == ^source_kind)
  end

  defp file_mtime!(path) do
    path
    |> File.stat!()
    |> Map.fetch!(:mtime)
    |> NaiveDateTime.from_erl!()
    |> DateTime.from_naive!("Etc/UTC")
    |> DateTime.to_iso8601()
  end

  defp normalize_search(nil), do: nil

  defp normalize_search(value) when is_binary(value) do
    value
    |> String.trim()
    |> String.downcase()
    |> case do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_optional_value(nil), do: nil

  defp normalize_optional_value(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      normalized -> normalized
    end
  end

  defp parse_page(nil), do: 1

  defp parse_page(value) when is_integer(value) and value > 0, do: value

  defp parse_page(value) when is_binary(value) do
    case Integer.parse(value) do
      {page, _} when page > 0 -> page
      _ -> 1
    end
  end

  defp parse_page(_value), do: 1
end
