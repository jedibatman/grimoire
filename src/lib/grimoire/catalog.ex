defmodule Grimoire.Catalog do
  @moduledoc """
  Canonical trading-card catalog access, search, and import helpers.

  The first implementation supports MTG Oracle cards and printings imported from
  Scryfall bulk data.
  """

  import Ecto.Query, warn: false

  alias Grimoire.Catalog.{
    CatalogSet,
    Dataset,
    Import,
    OracleCard,
    PricingRefresh,
    Print,
    Scryfall,
    SeedBuilder,
    SetFamily
  }

  alias Grimoire.Repo

  @mtg "mtg"
  @provider "scryfall"
  @dataset_type "default_cards"
  @full_catalog_selection "full_default_cards"
  @page_size 20
  @strong_query_similarity_threshold 0.72
  @weak_query_similarity_threshold 0.6
  @import_batch_size 250
  @pricing_refresh_update_fields [
    :price_usd,
    :price_usd_foil,
    :price_usd_etched,
    :price_eur,
    :price_eur_foil,
    :price_tix,
    :is_nonfoil_available,
    :is_foil_available,
    :is_etched_available,
    :payload,
    :updated_at
  ]
  @search_stop_words ~w(a an and for from in of on or the to with)

  @doc """
  Returns true when the local catalog has a successful import for the given game.
  """
  def catalog_ready?(game \\ @mtg) do
    case latest_successful_import(game) do
      %Import{set_count: set_count} when is_integer(set_count) and set_count > 0 -> true
      _ -> false
    end
  end

  @doc """
  Returns true when Commander validation can rely on a full local MTG card catalog.
  """
  def mtg_commander_catalog_ready? do
    case latest_successful_import(@mtg) do
      %Import{selection: @full_catalog_selection, set_count: set_count}
      when is_integer(set_count) and set_count > 0 ->
        true

      _ ->
        false
    end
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
  Returns the latest persisted pricing refresh attempt for the given game, if present.
  """
  def latest_pricing_refresh(game \\ @mtg) do
    PricingRefresh
    |> where(
      [refresh],
      refresh.game == ^game and refresh.provider == ^@provider and
        refresh.dataset_type == ^@dataset_type
    )
    |> order_by([refresh], desc: refresh.started_at, desc: refresh.inserted_at)
    |> limit(1)
    |> Repo.one()
  end

  @doc """
  Returns the latest successful or skipped pricing refresh for the given game, if present.
  """
  def latest_successful_pricing_refresh(game \\ @mtg) do
    PricingRefresh
    |> where(
      [refresh],
      refresh.game == ^game and refresh.provider == ^@provider and
        refresh.dataset_type == ^@dataset_type
    )
    |> where([refresh], refresh.status in ["completed", "skipped"])
    |> order_by([refresh], desc: refresh.finished_at, desc: refresh.inserted_at)
    |> limit(1)
    |> Repo.one()
  end

  @doc """
  Returns shared freshness metadata for MTG snapshot catalog surfaces based on the latest
  persisted successful snapshot import audit row.
  """
  def mtg_catalog_snapshot_freshness(opts \\ []) do
    import =
      Keyword.get_lazy(opts, :import, fn ->
        latest_successful_import(@mtg, source_kind: "snapshot")
      end)

    catalog_import_freshness(import, opts)
  end

  @doc """
  Classifies a persisted catalog import audit row as `:fresh`, `:stale`, or `:missing`.
  """
  def catalog_import_freshness(import, opts \\ []) do
    now =
      opts
      |> Keyword.get_lazy(:now, fn -> DateTime.utc_now() end)
      |> DateTime.truncate(:second)

    stale_after_seconds =
      Keyword.get(opts, :stale_after_seconds, catalog_snapshot_refresh_stale_after())

    last_refreshed_at = catalog_import_completed_at(import)
    stale_at = last_refreshed_at && DateTime.add(last_refreshed_at, stale_after_seconds, :second)

    %{
      status: catalog_freshness_status(last_refreshed_at, stale_at, now),
      last_refreshed_at: last_refreshed_at,
      stale_at: stale_at,
      stale_after_seconds: stale_after_seconds
    }
    |> Map.merge(catalog_import_record_fields(import))
  end

  @doc """
  Returns shared freshness metadata for MTG pricing surfaces based on the latest
  persisted successful pricing refresh audit row.
  """
  def mtg_pricing_freshness(opts \\ []) do
    refresh = Keyword.get_lazy(opts, :refresh, fn -> latest_successful_pricing_refresh(@mtg) end)
    pricing_refresh_freshness(refresh, opts)
  end

  @doc """
  Classifies a persisted pricing refresh audit row as `:fresh`, `:stale`, or `:missing`.
  """
  def pricing_refresh_freshness(refresh, opts \\ []) do
    now =
      opts
      |> Keyword.get_lazy(:now, fn -> DateTime.utc_now() end)
      |> DateTime.truncate(:second)

    stale_after_seconds = Keyword.get(opts, :stale_after_seconds, pricing_refresh_stale_after())
    last_refreshed_at = pricing_refresh_completed_at(refresh)
    stale_at = last_refreshed_at && DateTime.add(last_refreshed_at, stale_after_seconds, :second)

    %{
      status: pricing_freshness_status(last_refreshed_at, stale_at, now),
      refresh_id: refresh && refresh.id,
      refresh_status: refresh && refresh.status,
      last_refreshed_at: last_refreshed_at,
      stale_at: stale_at,
      stale_after_seconds: stale_after_seconds,
      source_updated_at: refresh && refresh.source_updated_at
    }
  end

  @doc """
  Fetches a single MTG Oracle card by Scryfall `oracle_id`.
  """
  def get_mtg_oracle_card!(id) do
    Repo.get_by!(OracleCard, id: id, game: @mtg, provider: @provider)
  end

  @doc """
  Fetches a single MTG Oracle card by Scryfall `oracle_id`.
  """
  def fetch_mtg_oracle_card(id) do
    case Repo.get_by(OracleCard, id: id, game: @mtg, provider: @provider) do
      nil -> {:error, :not_found}
      oracle_card -> {:ok, oracle_card}
    end
  end

  @doc """
  Fetches a single MTG print by Scryfall print UUID.
  """
  def get_mtg_print!(id) do
    Repo.get_by!(Print, id: id, game: @mtg, provider: @provider)
  end

  @doc """
  Fetches a single MTG print by Scryfall print UUID.
  """
  def fetch_mtg_print(id) do
    case Repo.get_by(Print, id: id, game: @mtg, provider: @provider) do
      nil -> {:error, :not_found}
      print -> {:ok, print}
    end
  end

  @doc """
  Lists all local MTG prints for an Oracle card in display order.
  """
  def list_mtg_oracle_card_prints(%OracleCard{} = oracle_card) do
    from(p in Print,
      where: p.game == ^@mtg and p.provider == ^@provider and p.oracle_card_id == ^oracle_card.id
    )
    |> Repo.all()
    |> Enum.sort_by(&print_display_sort_key/1)
  end

  @doc """
  Lists all local MTG prints for the given Oracle card, grouped into local print families.
  """
  def list_grouped_mtg_prints(%OracleCard{} = oracle_card) do
    oracle_card
    |> list_mtg_oracle_card_prints()
    |> group_prints()
  end

  @doc """
  Searches or browses the local MTG catalog and returns Oracle-card results.

  Empty queries and `*` both enter browse mode.
  """
  def search_mtg_oracle_cards(params) when is_map(params) or is_list(params) do
    if catalog_ready?() do
      params
      |> Enum.into(%{})
      |> parse_catalog_search_params()
      |> run_oracle_card_search()
    else
      {:error, :catalog_not_synced}
    end
  end

  @doc """
  Resolves parsed MTG deck-import rows to local Oracle cards.

  Resolution is exact and concept-level. Set/collector hints are honored when a
  row provides both values, but the print still has to match the imported card
  name or one of its face names. Ambiguous rows stay explicit instead of picking
  a first result.
  """
  def resolve_mtg_import_cards(rows) when is_list(rows) do
    if catalog_ready?() do
      {:ok, Enum.map(rows, &resolve_mtg_import_card/1)}
    else
      {:error, :catalog_not_synced}
    end
  end

  @doc """
  Returns the best local display print for an MTG Oracle card, optionally
  constrained by print-scoped filters such as set code and rarity.
  """
  def display_print_for_mtg_oracle_card(%OracleCard{} = oracle_card, opts \\ []) do
    set_codes = Keyword.get(opts, :set_codes, [])
    rarities = Keyword.get(opts, :rarities, [])

    oracle_card
    |> fetch_display_print_candidates(set_codes, rarities)
    |> choose_display_print(oracle_card, print_scope_filters_active?(set_codes, rarities))
  end

  @doc """
  Lists available MTG set filters scoped to sets with imported local prints.
  """
  def list_mtg_set_filter_options do
    from(p in Print,
      join: s in CatalogSet,
      on: s.code == p.set_code,
      where: p.game == ^@mtg and p.provider == ^@provider,
      distinct: [s.code],
      order_by: [desc: s.released_at, asc: s.name],
      select: %{
        code: s.code,
        name: s.name,
        icon_svg_uri: s.icon_svg_uri,
        released_at: s.released_at
      }
    )
    |> Repo.all()
  end

  @doc """
  Lists available MTG rarity filters scoped to imported local prints.
  """
  def list_mtg_rarity_filter_options do
    from(p in Print,
      where: p.game == ^@mtg and p.provider == ^@provider and not is_nil(p.rarity),
      distinct: [p.rarity],
      select: p.rarity
    )
    |> Repo.all()
    |> Enum.sort_by(&rarity_sort_key/1)
  end

  @doc """
  Lists available MTG top-level card-type filters derived from imported Oracle cards.
  """
  def list_mtg_card_type_filter_options do
    from(c in OracleCard,
      where: c.game == ^@mtg and c.provider == ^@provider,
      where:
        fragment("coalesce(?->>'layout', '') <> 'art_series'", c.payload) and
          fragment("coalesce(?->>'set_type', '') NOT IN ('art_series', 'memorabilia')", c.payload),
      select: fragment("?->>'type_line'", c.payload)
    )
    |> Repo.all()
    |> Enum.flat_map(&top_level_types_from_type_line/1)
    |> Enum.uniq()
    |> Enum.sort()
  end

  @doc """
  Imports or refreshes the local MTG catalog from Scryfall bulk data.
  """
  def sync_mtg(opts \\ []) do
    force? = Keyword.get(opts, :force, false)
    from_file = Keyword.get(opts, :from_file)
    sets_from_file = Keyword.get(opts, :sets_from_file)
    oban_job_id = Keyword.get(opts, :oban_job_id)
    started_at = DateTime.utc_now() |> DateTime.truncate(:second)

    cards_dataset = sync_cards_dataset(from_file)
    sets_dataset = sync_sets_dataset(from_file, sets_from_file)

    latest_import = latest_successful_import(@mtg, source_kind: "snapshot")

    maybe_sync_snapshot(
      latest_import,
      cards_dataset,
      sets_dataset,
      from_file,
      sets_from_file,
      force?,
      started_at,
      oban_job_id
    )
  end

  @doc """
  Refreshes MTG print pricing fields without running the broader catalog import path.
  """
  def refresh_mtg_pricing(opts \\ []) do
    force? = Keyword.get(opts, :force, false)
    from_file = Keyword.get(opts, :from_file)
    oban_job_id = Keyword.get(opts, :oban_job_id)
    started_at = DateTime.utc_now() |> DateTime.truncate(:second)

    with :ok <- ensure_catalog_pricing_refresh_ready(),
         {:ok, cards_dataset} <- fetch_pricing_dataset(from_file) do
      latest_refresh = latest_successful_pricing_refresh(@mtg)

      maybe_refresh_pricing(
        latest_refresh,
        cards_dataset,
        from_file,
        force?,
        started_at,
        oban_job_id
      )
    else
      {:error, reason} ->
        record_failed_pricing_refresh(started_at, oban_job_id, nil, reason)
        {:error, reason}
    end
  end

  @doc """
  Bootstraps the local MTG catalog from the committed development seed.
  """
  def bootstrap_mtg(opts \\ []) do
    force? = Keyword.get(opts, :force, false)
    oban_job_id = Keyword.get(opts, :oban_job_id)
    {cards_dataset, sets_dataset} = seed_datasets!()
    latest_import = latest_successful_import(@mtg)

    if not force? and bootstrap_current?(latest_import, cards_dataset, sets_dataset) do
      {:ok, :noop}
    else
      started_at = DateTime.utc_now() |> DateTime.truncate(:second)

      import =
        Repo.insert!(
          Import.changeset(
            %Import{},
            started_import_attrs(cards_dataset, sets_dataset, started_at, "seed", oban_job_id)
          )
        )

      case import_dataset(import, seed_file_path(), sets_seed_path()) do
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
  Returns the import selection token used for complete Scryfall `default_cards` imports.
  """
  def full_catalog_selection, do: @full_catalog_selection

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

  @doc """
  Returns the committed MTG sets seed path.
  """
  def sets_seed_path do
    config_seed_path(
      :sets_seed_path,
      Path.expand("../../priv/catalog/mtg/sets_seed.json", __DIR__)
    )
  end

  defp search_predicate(query) do
    query_pattern = "%#{query}%"
    query_tokens = query_tokens(query)
    required_matches = required_query_token_matches(query_tokens)

    dynamic(
      [c],
      ilike(c.name, ^query_pattern) or
        fragment(
          "EXISTS (SELECT 1 FROM unnest(?) AS face_name WHERE lower(face_name) LIKE ?)",
          c.face_names,
          ^query_pattern
        ) or ^query_token_coverage_predicate(query_tokens, required_matches)
    )
  end

  defp search_order(query) do
    query_tokens = query_tokens(query)
    required_matches = required_query_token_matches(query_tokens)

    [
      asc: search_rank_expr(query, query_tokens, required_matches),
      desc: name_token_prefix_score_expr(query_tokens),
      desc: face_token_prefix_score_expr(query_tokens),
      desc: query_token_coverage_count_expr(query_tokens),
      desc: strong_fuzzy_score_expr(query),
      desc: weak_fuzzy_score_expr(query),
      desc: dynamic([c], c.standard_family_print_count),
      desc: dynamic([c], c.print_count),
      asc: dynamic([c], c.name)
    ]
  end

  defp maybe_apply_search(query, nil), do: query

  defp maybe_apply_search(query, search_query) do
    where(query, ^search_predicate(search_query))
  end

  defp maybe_filter_print_scope(query, [], []), do: query

  defp maybe_filter_print_scope(query, set_codes, rarities) do
    matching_oracle_ids =
      Print
      |> where([p], p.game == ^@mtg and p.provider == ^@provider)
      |> maybe_filter_print_query_sets(set_codes)
      |> maybe_filter_print_query_rarities(rarities)
      |> distinct(true)
      |> select([p], p.oracle_card_id)

    where(query, [c], c.id in subquery(matching_oracle_ids))
  end

  defp maybe_filter_print_query_sets(query, []), do: query

  defp maybe_filter_print_query_sets(query, set_codes) do
    where(query, [p], p.set_code in ^set_codes)
  end

  defp maybe_filter_print_query_rarities(query, []), do: query

  defp maybe_filter_print_query_rarities(query, rarities) do
    where(query, [p], p.rarity in ^rarities)
  end

  defp print_scope_filters_active?(set_codes, rarities) do
    set_codes != [] or rarities != []
  end

  defp fetch_display_print_candidates(%OracleCard{} = oracle_card, set_codes, rarities) do
    [oracle_card.id]
    |> fetch_display_print_candidates(set_codes, rarities)
    |> Map.get(oracle_card.id, [])
  end

  defp fetch_display_print_candidates([], _set_codes, _rarities), do: %{}

  defp fetch_display_print_candidates(oracle_card_ids, set_codes, rarities) do
    Print
    |> where(
      [p],
      p.game == ^@mtg and p.provider == ^@provider and p.oracle_card_id in ^oracle_card_ids
    )
    |> maybe_filter_print_query_sets(set_codes)
    |> maybe_filter_print_query_rarities(rarities)
    |> Repo.all()
    |> Enum.sort_by(&print_display_sort_key/1)
    |> Enum.group_by(& &1.oracle_card_id)
  end

  defp attach_display_prints(entries, set_codes, rarities) do
    display_prints_by_oracle_id =
      fetch_display_print_candidates(Enum.map(entries, & &1.id), set_codes, rarities)

    filters_active? = print_scope_filters_active?(set_codes, rarities)

    Enum.map(entries, fn entry ->
      display_print =
        display_prints_by_oracle_id
        |> Map.get(entry.id, [])
        |> choose_display_print(entry, filters_active?)

      %{entry | display_print: display_print}
    end)
  end

  defp choose_display_print([], _oracle_card, _filters_active?), do: nil

  defp choose_display_print(prints, %OracleCard{} = oracle_card, false) do
    display_candidates = variation_family_representatives(prints)

    Enum.find(display_candidates, &(&1.id == oracle_card.featured_print_id)) ||
      List.first(display_candidates) ||
      List.first(prints)
  end

  defp choose_display_print(prints, _oracle_card, true) do
    prints
    |> variation_family_representatives()
    |> List.first()
  end

  defp maybe_filter_oracle_colors(query, []), do: query

  defp maybe_filter_oracle_colors(query, ["C"]) do
    where(
      query,
      [c],
      fragment(
        "jsonb_array_length(COALESCE(?->'color_identity', '[]'::jsonb)) = 0",
        c.payload
      )
    )
  end

  defp maybe_filter_oracle_colors(query, colors) do
    if Enum.member?(colors, "C") do
      where(query, false)
    else
      where(
        query,
        [c],
        fragment(
          "jsonb_exists_all(COALESCE((?->'color_identity'), '[]'::jsonb), ?)",
          c.payload,
          type(^colors, {:array, :string})
        )
      )
    end
  end

  defp maybe_filter_oracle_types(query, []), do: query

  defp maybe_filter_oracle_types(query, types) do
    predicate =
      Enum.reduce(types, dynamic(false), fn type, dynamic_predicate ->
        dynamic(
          [c],
          ^dynamic_predicate or
            fragment("lower(COALESCE(?->>'type_line', '')) LIKE ?", c.payload, ^"%#{type}%")
        )
      end)

    where(query, ^predicate)
  end

  defp catalog_order(nil), do: browse_order()
  defp catalog_order(query), do: search_order(query) ++ browse_order()

  defp browse_order do
    today = Date.to_iso8601(Date.utc_today())

    [
      asc:
        dynamic(
          [c],
          fragment(
            "CASE WHEN COALESCE(NULLIF(?->>'released_at', ''), '9999-12-31') <= ? THEN 0 ELSE 1 END",
            c.payload,
            ^today
          )
        ),
      desc:
        dynamic(
          [c],
          fragment("COALESCE(NULLIF(?->>'released_at', ''), '0001-01-01')", c.payload)
        ),
      asc: dynamic([c], c.name)
    ]
  end

  defp query_tokens(query) do
    query
    |> then(&Regex.scan(~r/[[:alnum:]]+/u, &1))
    |> List.flatten()
    |> Enum.map(&String.downcase/1)
    |> Enum.reject(&(&1 == "" or &1 in @search_stop_words))
    |> Enum.uniq()
  end

  defp required_query_token_matches([]), do: 0
  defp required_query_token_matches(tokens) when length(tokens) <= 2, do: length(tokens)
  defp required_query_token_matches(tokens), do: max(length(tokens) - 1, 2)

  defp query_token_coverage_predicate([], _required_matches), do: dynamic(false)

  defp query_token_coverage_predicate(tokens, required_matches) do
    dynamic(
      [c],
      fragment(
        """
        (
          SELECT count(*)::int
          FROM unnest(?) AS query_token
          WHERE
            EXISTS (
              SELECT 1
              FROM regexp_split_to_table(lower(?), '[^a-z0-9]+') AS search_token
              WHERE search_token <> ''
                AND (
                  search_token = query_token
                  OR search_token LIKE query_token || '%'
                  OR (
                    left(search_token, 1) = left(query_token, 1)
                    AND levenshtein_less_equal(
                      search_token,
                      query_token,
                      CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                    ) <= CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                  )
                )
            )
            OR EXISTS (
              SELECT 1
              FROM unnest(?) AS face_name,
                   regexp_split_to_table(lower(face_name), '[^a-z0-9]+') AS face_token
              WHERE face_token <> ''
                AND (
                  face_token = query_token
                  OR face_token LIKE query_token || '%'
                  OR (
                    left(face_token, 1) = left(query_token, 1)
                    AND levenshtein_less_equal(
                      face_token,
                      query_token,
                      CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                    ) <= CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                  )
                )
            )
        ) >= ?
        """,
        type(^tokens, {:array, :string}),
        c.search_text,
        c.face_names,
        ^required_matches
      )
    )
  end

  defp search_rank_expr(query, query_tokens, required_matches) do
    dynamic(
      [c],
      fragment(
        """
        CASE
          WHEN lower(?) = ? THEN 0
          WHEN EXISTS (SELECT 1 FROM unnest(?) AS face_name WHERE lower(face_name) = ?) THEN 1
          WHEN ? > 0 AND (
            SELECT count(*)::int
            FROM unnest(?) AS query_token
            WHERE EXISTS (
              SELECT 1
              FROM regexp_split_to_table(lower(?), '[^a-z0-9]+') AS name_token
              WHERE name_token <> ''
                AND (
                  name_token = query_token
                  OR name_token LIKE query_token || '%'
                  OR (
                    left(name_token, 1) = left(query_token, 1)
                    AND levenshtein_less_equal(
                      name_token,
                      query_token,
                      CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                    ) <= CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                  )
                )
            )
          ) >= ? THEN 2
          WHEN ? > 0 AND (
            SELECT count(*)::int
            FROM unnest(?) AS query_token
            WHERE EXISTS (
              SELECT 1
              FROM unnest(?) AS face_name,
                   regexp_split_to_table(lower(face_name), '[^a-z0-9]+') AS face_token
              WHERE face_token <> ''
                AND (
                  face_token = query_token
                  OR face_token LIKE query_token || '%'
                  OR (
                    left(face_token, 1) = left(query_token, 1)
                    AND levenshtein_less_equal(
                      face_token,
                      query_token,
                      CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                    ) <= CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                  )
                )
            )
          ) >= ? THEN 3
          WHEN ? > 0 AND (
            SELECT count(*)::int
            FROM unnest(?) AS query_token
            WHERE
              EXISTS (
                SELECT 1
                FROM regexp_split_to_table(lower(?), '[^a-z0-9]+') AS search_token
                WHERE search_token <> ''
                  AND (
                    search_token = query_token
                    OR search_token LIKE query_token || '%'
                    OR (
                      left(search_token, 1) = left(query_token, 1)
                      AND levenshtein_less_equal(
                        search_token,
                        query_token,
                        CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                      ) <= CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                    )
                  )
              )
              OR EXISTS (
                SELECT 1
                FROM unnest(?) AS face_name,
                     regexp_split_to_table(lower(face_name), '[^a-z0-9]+') AS face_token
                WHERE face_token <> ''
                  AND (
                    face_token = query_token
                    OR face_token LIKE query_token || '%'
                    OR (
                      left(face_token, 1) = left(query_token, 1)
                      AND levenshtein_less_equal(
                        face_token,
                        query_token,
                        CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                      ) <= CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                    )
                  )
              )
          ) >= ? THEN 4
          WHEN GREATEST(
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
          ) >= ? THEN 5
          WHEN GREATEST(
            similarity(lower(?), ?),
            word_similarity(?, ?),
            COALESCE(
              (
                SELECT MAX(word_similarity(lower(face_name), ?))
                FROM unnest(?) AS face_name
              ),
              0
            )
          ) >= ? THEN 6
          ELSE 7
        END
        """,
        c.name,
        ^query,
        c.face_names,
        ^query,
        ^length(query_tokens),
        type(^query_tokens, {:array, :string}),
        c.name,
        ^required_matches,
        ^length(query_tokens),
        type(^query_tokens, {:array, :string}),
        c.face_names,
        ^required_matches,
        ^length(query_tokens),
        type(^query_tokens, {:array, :string}),
        c.search_text,
        c.face_names,
        ^required_matches,
        c.name,
        ^query,
        c.name,
        ^query,
        ^query,
        ^query,
        c.face_names,
        ^@strong_query_similarity_threshold,
        c.name,
        ^query,
        c.search_text,
        ^query,
        ^query,
        c.face_names,
        ^@weak_query_similarity_threshold
      )
    )
  end

  defp strong_fuzzy_score_expr(query) do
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
    )
  end

  defp weak_fuzzy_score_expr(query) do
    dynamic(
      [c],
      fragment(
        """
        GREATEST(
          similarity(lower(?), ?),
          word_similarity(?, ?),
          COALESCE(
            (
              SELECT MAX(word_similarity(lower(face_name), ?))
              FROM unnest(?) AS face_name
            ),
            0
          )
        )
        """,
        c.name,
        ^query,
        c.search_text,
        ^query,
        ^query,
        c.face_names
      )
    )
  end

  defp name_token_prefix_score_expr([]), do: dynamic([c], 0)

  defp name_token_prefix_score_expr(tokens) do
    dynamic(
      [c],
      fragment(
        """
        (
          SELECT count(*)::int
          FROM unnest(?) AS query_token
          WHERE EXISTS (
            SELECT 1
            FROM regexp_split_to_table(lower(?), '[^a-z0-9]+') AS name_token
            WHERE name_token <> ''
              AND (
                name_token = query_token
                OR name_token LIKE query_token || '%'
                OR (
                  left(name_token, 1) = left(query_token, 1)
                  AND levenshtein_less_equal(
                    name_token,
                    query_token,
                    CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                  ) <= CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                )
              )
          )
        )
        """,
        type(^tokens, {:array, :string}),
        c.name
      )
    )
  end

  defp face_token_prefix_score_expr([]), do: dynamic([c], 0)

  defp face_token_prefix_score_expr(tokens) do
    dynamic(
      [c],
      fragment(
        """
        (
          SELECT count(*)::int
          FROM unnest(?) AS query_token
          WHERE EXISTS (
            SELECT 1
            FROM unnest(?) AS face_name,
                 regexp_split_to_table(lower(face_name), '[^a-z0-9]+') AS face_token
            WHERE face_token <> ''
              AND (
                face_token = query_token
                OR face_token LIKE query_token || '%'
                OR (
                  left(face_token, 1) = left(query_token, 1)
                  AND levenshtein_less_equal(
                    face_token,
                    query_token,
                    CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                  ) <= CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                )
              )
          )
        )
        """,
        type(^tokens, {:array, :string}),
        c.face_names
      )
    )
  end

  defp query_token_coverage_count_expr([]), do: dynamic([c], 0)

  defp query_token_coverage_count_expr(tokens) do
    dynamic(
      [c],
      fragment(
        """
        (
          SELECT count(*)::int
          FROM unnest(?) AS query_token
          WHERE
            EXISTS (
              SELECT 1
              FROM regexp_split_to_table(lower(?), '[^a-z0-9]+') AS search_token
              WHERE search_token <> ''
                AND (
                  search_token = query_token
                  OR search_token LIKE query_token || '%'
                  OR (
                    left(search_token, 1) = left(query_token, 1)
                    AND levenshtein_less_equal(
                      search_token,
                      query_token,
                      CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                    ) <= CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                  )
                )
            )
            OR EXISTS (
              SELECT 1
              FROM unnest(?) AS face_name,
                   regexp_split_to_table(lower(face_name), '[^a-z0-9]+') AS face_token
              WHERE face_token <> ''
                AND (
                  face_token = query_token
                  OR face_token LIKE query_token || '%'
                  OR (
                    left(face_token, 1) = left(query_token, 1)
                    AND levenshtein_less_equal(
                      face_token,
                      query_token,
                      CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                    ) <= CASE WHEN char_length(query_token) <= 4 THEN 1 ELSE 2 END
                  )
                )
            )
        )
        """,
        type(^tokens, {:array, :string}),
        c.search_text,
        c.face_names
      )
    )
  end

  defp import_dataset(%Import{} = import, path, sets_path) do
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    Repo.transaction(
      fn ->
        {resolved_sets, set_count} = import_set_rows(import, sets_path, now)
        oracle_builders = seed_oracle_builders(path, import.source_kind, resolved_sets)
        selected_oracle_ids = Map.keys(oracle_builders) |> MapSet.new()

        upsert_oracle_rows(Enum.map(Map.values(oracle_builders), &oracle_row(&1, import, now)))

        state =
          path
          |> Dataset.payload_stream()
          |> Enum.reduce(
            %{import_state() | oracle_builders: oracle_builders},
            &reduce_import_payload(&1, &2, selected_oracle_ids, resolved_sets, import, now)
          )
          |> flush_remaining_print_rows()

        normalize_import_variation_roots(import.id)

        oracle_rows =
          state.oracle_builders
          |> finalize_oracle_builders(import.id)
          |> Map.values()
          |> Enum.map(&oracle_row(&1, import, now))

        upsert_oracle_rows(oracle_rows)
        delete_stale_catalog_rows(import)

        finished_at = DateTime.utc_now() |> DateTime.truncate(:second)

        import
        |> Import.changeset(%{
          status: "completed",
          card_count: state.print_count,
          oracle_count: map_size(state.oracle_builders),
          print_count: state.print_count,
          standard_family_print_count: state.standard_family_print_count,
          set_count: set_count,
          skipped_count: state.skipped_count,
          warning_summary: skipped_reason_summary(state.skipped_reasons),
          finished_at: finished_at
        })
        |> Repo.update!()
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

  defp seed_oracle_builders(path, source_kind, set_rows_by_code) do
    path
    |> Dataset.payload_stream()
    |> Enum.reduce(%{}, fn payload, builders ->
      if Dataset.selection_candidate?(payload, source_kind, set_rows_by_code) do
        row = print_row(payload, set_rows_by_code, %Import{id: nil}, nil)
        Map.put_new(builders, row.oracle_card_id, new_oracle_builder(row, payload))
      else
        builders
      end
    end)
  end

  defp import_state do
    %{
      print_rows: [],
      print_count: 0,
      standard_family_print_count: 0,
      skipped_count: 0,
      skipped_reasons: %{},
      oracle_builders: %{}
    }
  end

  defp reduce_import_payload(payload, state, selected_oracle_ids, set_rows_by_code, import, now) do
    case Dataset.missing_required_fields(payload) do
      [] ->
        maybe_include_payload(payload, state, selected_oracle_ids, set_rows_by_code, import, now)

      missing_fields ->
        skip_import_payload(state, "missing " <> Enum.join(missing_fields, ", "))
    end
  end

  defp maybe_include_payload(payload, state, selected_oracle_ids, set_rows_by_code, import, now) do
    if MapSet.member?(selected_oracle_ids, payload["oracle_id"]) do
      row = print_row(payload, set_rows_by_code, import, now)

      state
      |> update_oracle_builder(row, payload)
      |> append_print_row(row)
    else
      state
    end
  end

  defp update_oracle_builder(state, row, payload) do
    oracle_id = row.oracle_card_id

    builder =
      state.oracle_builders
      |> Map.get(oracle_id, new_oracle_builder(row, payload))
      |> maybe_replace_featured_print(row, payload)
      |> increment_print_counts(row.is_standard_family_print)

    %{state | oracle_builders: Map.put(state.oracle_builders, oracle_id, builder)}
  end

  defp new_oracle_builder(row, payload) do
    %{
      id: row.oracle_card_id,
      name: row.name,
      face_names: row.face_names,
      search_text: row.search_text,
      featured_print_id: row.id,
      featured_payload: payload,
      featured_released_at: row.released_at,
      featured_standard_release_root_code: row.standard_release_root_code,
      featured_set_code: row.set_code,
      featured_collector_number: row.collector_number,
      featured_is_standard_family_print: row.is_standard_family_print,
      featured_is_special_print: special_print_payload?(payload, row),
      print_count: 0,
      standard_family_print_count: 0
    }
  end

  defp maybe_replace_featured_print(builder, row, payload) do
    if featured_print_preferred?(row, builder) do
      %{
        builder
        | name: row.name,
          face_names: row.face_names,
          search_text: row.search_text,
          featured_print_id: row.id,
          featured_payload: payload,
          featured_released_at: row.released_at,
          featured_standard_release_root_code: row.standard_release_root_code,
          featured_set_code: row.set_code,
          featured_collector_number: row.collector_number,
          featured_is_standard_family_print: row.is_standard_family_print,
          featured_is_special_print: special_print_payload?(payload, row)
      }
    else
      builder
    end
  end

  defp featured_print_preferred?(row, builder) do
    candidate =
      featured_sort_key(%{
        is_special_print: special_print_payload?(row.payload, row),
        is_standard_family_print: row.is_standard_family_print,
        released_at: row.released_at,
        standard_release_root_code: row.standard_release_root_code,
        set_code: row.set_code,
        collector_number: row.collector_number,
        id: row.id
      })

    current =
      featured_sort_key(%{
        is_special_print: builder.featured_is_special_print,
        is_standard_family_print: builder.featured_is_standard_family_print,
        released_at: builder.featured_released_at,
        standard_release_root_code: builder.featured_standard_release_root_code,
        set_code: builder.featured_set_code,
        collector_number: builder.featured_collector_number,
        id: builder.featured_print_id
      })

    candidate < current
  end

  defp featured_sort_key(row) do
    {
      if(row.is_special_print, do: 1, else: 0),
      if(row.is_standard_family_print, do: 0, else: 1),
      release_sort_bucket(row.released_at),
      -date_sort_value(row.released_at),
      normalize_sort_key(row.standard_release_root_code),
      normalize_sort_key(row.set_code),
      natural_sort_key(row.collector_number),
      normalize_sort_key(row.id)
    }
  end

  defp increment_print_counts(builder, is_standard_family_print) do
    %{
      builder
      | print_count: builder.print_count + 1,
        standard_family_print_count:
          builder.standard_family_print_count + if(is_standard_family_print, do: 1, else: 0)
    }
  end

  defp append_print_row(state, row) do
    state = %{state | print_rows: [row | state.print_rows]}

    if length(state.print_rows) >= @import_batch_size do
      flush_print_rows(state)
    else
      state
    end
  end

  defp flush_remaining_print_rows(state) do
    if state.print_rows == [] do
      state
    else
      flush_print_rows(state)
    end
  end

  defp flush_print_rows(state) do
    rows = Enum.reverse(state.print_rows)
    upsert_print_rows(rows)

    %{
      state
      | print_rows: [],
        print_count: state.print_count + length(rows),
        standard_family_print_count:
          state.standard_family_print_count +
            Enum.count(rows, & &1.is_standard_family_print)
    }
  end

  defp skip_import_payload(state, reason) do
    %{
      state
      | skipped_count: state.skipped_count + 1,
        skipped_reasons: Map.update(state.skipped_reasons, reason, 1, &(&1 + 1))
    }
  end

  defp finalize_oracle_builders(builders, import_id) do
    prints_by_oracle_id =
      from(p in Print,
        where: p.catalog_import_id == ^import_id,
        select:
          struct(p, [
            :id,
            :oracle_card_id,
            :name,
            :face_names,
            :search_text,
            :set_name,
            :set_code,
            :collector_number,
            :released_at,
            :set_type,
            :layout,
            :standard_release_root_code,
            :is_standard_family_print,
            :is_variation,
            :variation_of_print_id,
            :variation_root_print_id
          ])
      )
      |> Repo.all()
      |> Enum.group_by(& &1.oracle_card_id)

    featured_print_ids_to_load =
      Enum.reduce(builders, MapSet.new(), fn {oracle_id, builder}, ids ->
        case featured_family_print(Map.get(prints_by_oracle_id, oracle_id, [])) do
          %Print{id: featured_id} when featured_id != builder.featured_print_id ->
            MapSet.put(ids, featured_id)

          _ ->
            ids
        end
      end)

    featured_prints_by_id =
      featured_print_ids_to_load
      |> MapSet.to_list()
      |> load_prints_by_id()

    Enum.into(builders, %{}, fn {oracle_id, builder} ->
      featured_print =
        featured_print_for_oracle(
          builder,
          Map.get(prints_by_oracle_id, oracle_id, []),
          featured_prints_by_id
        )

      {oracle_id, replace_builder_featured_print(builder, featured_print)}
    end)
  end

  defp replace_builder_featured_print(builder, nil), do: builder

  defp replace_builder_featured_print(builder, %Print{} = print) do
    %{
      builder
      | name: print.name,
        face_names: print.face_names,
        search_text: print.search_text,
        featured_print_id: print.id,
        featured_payload: print.payload,
        featured_released_at: print.released_at,
        featured_standard_release_root_code: print.standard_release_root_code,
        featured_set_code: print.set_code,
        featured_collector_number: print.collector_number,
        featured_is_standard_family_print: print.is_standard_family_print,
        featured_is_special_print: special_print?(print)
    }
  end

  defp normalize_import_variation_roots(import_id) do
    variation_rows =
      from(p in Print,
        where: p.catalog_import_id == ^import_id,
        where: p.is_variation == true or not is_nil(p.variation_of_print_id),
        select: %{
          id: p.id,
          variation_of_print_id: p.variation_of_print_id,
          variation_root_print_id: p.variation_root_print_id
        }
      )
      |> Repo.all()

    updates =
      variation_rows
      |> normalize_variation_rows()
      |> Enum.filter(fn %{variation_root_print_id: root_id, resolved_root_id: resolved_root_id} ->
        root_id != resolved_root_id
      end)
      |> Enum.map(fn %{id: id, resolved_root_id: resolved_root_id} ->
        %{id: id, variation_root_print_id: resolved_root_id}
      end)

    upsert_variation_root_updates(updates)
    :ok
  end

  defp normalize_variation_rows([]), do: []

  defp normalize_variation_rows(rows) do
    parents_by_id = Map.new(rows, &{&1.id, &1.variation_of_print_id})

    {normalized_rows, _memo} =
      Enum.map_reduce(rows, %{}, fn row, memo ->
        {resolved_root_id, memo} =
          resolve_variation_root_id(row.id, parents_by_id, memo, MapSet.new())

        {Map.put(row, :resolved_root_id, resolved_root_id), memo}
      end)

    normalized_rows
  end

  defp resolve_variation_root_id(print_id, parents_by_id, memo, visited) do
    case memo do
      %{^print_id => root_id} ->
        {root_id, memo}

      _ ->
        parent_id = Map.get(parents_by_id, print_id)

        cond do
          is_nil(parent_id) ->
            {print_id, Map.put(memo, print_id, print_id)}

          MapSet.member?(visited, print_id) ->
            root_id = parent_id || print_id
            {root_id, Map.put(memo, print_id, root_id)}

          Map.has_key?(parents_by_id, parent_id) ->
            {root_id, memo} =
              resolve_variation_root_id(
                parent_id,
                parents_by_id,
                memo,
                MapSet.put(visited, print_id)
              )

            {root_id, Map.put(memo, print_id, root_id)}

          true ->
            {parent_id, Map.put(memo, print_id, parent_id)}
        end
    end
  end

  defp load_prints_by_id([]), do: %{}

  defp load_prints_by_id(ids) do
    from(p in Print, where: p.id in ^ids)
    |> Repo.all()
    |> Map.new(&{&1.id, &1})
  end

  defp featured_print_for_oracle(builder, prints, featured_prints_by_id) do
    case featured_family_print(prints) do
      nil ->
        nil

      %Print{id: featured_id} when featured_id == builder.featured_print_id ->
        nil

      %Print{id: featured_id} ->
        Map.get(featured_prints_by_id, featured_id)
    end
  end

  defp upsert_variation_root_updates([]), do: :ok

  defp upsert_variation_root_updates(updates) do
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    Enum.each(updates, fn %{id: id, variation_root_print_id: variation_root_print_id} ->
      from(print in Print, where: print.id == ^id)
      |> Repo.update_all(set: [variation_root_print_id: variation_root_print_id, updated_at: now])
    end)
  end

  defp upsert_print_rows([]), do: :ok

  defp upsert_print_rows(rows) do
    insert_rows_in_batches(Print, rows,
      on_conflict:
        {:replace,
         [
           :oracle_card_id,
           :game,
           :provider,
           :name,
           :face_names,
           :set_code,
           :set_name,
           :collector_number,
           :released_at,
           :set_type,
           :layout,
           :rarity,
           :price_usd,
           :price_usd_foil,
           :price_usd_etched,
           :price_eur,
           :price_eur_foil,
           :price_tix,
           :is_nonfoil_available,
           :is_foil_available,
           :is_etched_available,
           :scryfall_uri,
           :image_uri,
           :search_text,
           :parent_set_code,
           :icon_svg_uri,
           :standard_release_root_code,
           :is_standard_family_print,
           :is_variation,
           :variation_of_print_id,
           :variation_root_print_id,
           :payload,
           :catalog_import_id,
           :updated_at
         ]},
      conflict_target: [:id]
    )
  end

  defp upsert_oracle_rows([]), do: :ok

  defp upsert_oracle_rows(rows) do
    insert_rows_in_batches(OracleCard, rows,
      on_conflict:
        {:replace,
         [
           :game,
           :provider,
           :name,
           :face_names,
           :search_text,
           :featured_print_id,
           :print_count,
           :standard_family_print_count,
           :payload,
           :catalog_import_id,
           :updated_at
         ]},
      conflict_target: [:id]
    )
  end

  defp oracle_row(builder, import, now) do
    %{
      id: builder.id,
      game: @mtg,
      provider: @provider,
      name: builder.name,
      face_names: builder.face_names,
      search_text: builder.search_text,
      featured_print_id: builder.featured_print_id,
      print_count: builder.print_count,
      standard_family_print_count: builder.standard_family_print_count,
      payload: builder.featured_payload,
      catalog_import_id: import.id,
      inserted_at: now,
      updated_at: now
    }
  end

  defp print_row(payload, set_rows_by_code, import, now) do
    face_names = Dataset.face_names(payload)
    name = payload["name"]
    set_code = payload["set"] |> SetFamily.normalize_code()
    set_row = Map.get(set_rows_by_code, set_code, %{})

    %{
      id: payload["id"],
      oracle_card_id: payload["oracle_id"],
      game: @mtg,
      provider: @provider,
      name: name,
      face_names: face_names,
      set_code: set_code,
      set_name: set_row[:name] || payload["set_name"] || set_code,
      collector_number: payload["collector_number"],
      released_at: Dataset.parse_date(payload["released_at"]),
      set_type: set_row[:set_type] || payload["set_type"],
      layout: payload["layout"],
      rarity: payload["rarity"],
      price_usd: price_value(payload, "usd"),
      price_usd_foil: price_value(payload, "usd_foil"),
      price_usd_etched: price_value(payload, "usd_etched"),
      price_eur: price_value(payload, "eur"),
      price_eur_foil: price_value(payload, "eur_foil"),
      price_tix: price_value(payload, "tix"),
      is_nonfoil_available: finish_available?(payload, "nonfoil"),
      is_foil_available: finish_available?(payload, "foil"),
      is_etched_available: finish_available?(payload, "etched"),
      scryfall_uri: payload["scryfall_uri"],
      image_uri: Dataset.image_uri(payload),
      search_text: Dataset.search_text(name, face_names),
      parent_set_code: set_row[:parent_set_code],
      icon_svg_uri: set_row[:icon_svg_uri],
      standard_release_root_code: set_row[:standard_release_root_code],
      is_standard_family_print: set_row[:is_standard_release_member] || false,
      is_variation: variation?(payload),
      variation_of_print_id: variation_of_print_id(payload),
      variation_root_print_id: variation_root_print_id(payload),
      payload: payload,
      catalog_import_id: import.id,
      inserted_at: now,
      updated_at: now
    }
  end

  defp delete_stale_catalog_rows(%Import{} = import) do
    from(p in Print,
      where:
        p.game == ^@mtg and p.provider == ^@provider and
          (is_nil(p.catalog_import_id) or p.catalog_import_id != ^import.id)
    )
    |> Repo.delete_all()

    from(c in OracleCard,
      where:
        c.game == ^@mtg and c.provider == ^@provider and
          (is_nil(c.catalog_import_id) or c.catalog_import_id != ^import.id)
    )
    |> Repo.delete_all()

    from(s in CatalogSet,
      where: is_nil(s.catalog_import_id) or s.catalog_import_id != ^import.id
    )
    |> Repo.delete_all()
  end

  defp group_prints(prints) do
    {special_prints, normal_prints} =
      Enum.split_with(prints, &special_print?/1)

    %{
      print_families: build_print_families(normal_prints),
      special_prints: special_prints
    }
  end

  defp started_import_attrs(dataset, sets_dataset, started_at, source_kind, oban_job_id) do
    %{
      game: @mtg,
      provider: @provider,
      dataset_type: @dataset_type,
      source_kind: source_kind,
      selection: import_selection(source_kind, dataset),
      download_uri: dataset["download_uri"],
      source_updated_at: parse_datetime(dataset["updated_at"]),
      size: dataset["size"],
      sets_source_uri: sets_dataset["download_uri"],
      sets_updated_at: parse_datetime(sets_dataset["updated_at"]),
      sets_digest: sets_dataset["digest"],
      status: "started",
      oban_job_id: oban_job_id,
      started_at: started_at
    }
  end

  defp skipped_import_attrs(dataset, sets_dataset, started_at, source_kind, oban_job_id) do
    started_import_attrs(dataset, sets_dataset, started_at, source_kind, oban_job_id)
    |> Map.merge(%{
      status: "skipped",
      finished_at: started_at,
      set_count: 0,
      oracle_count: 0,
      print_count: 0,
      standard_family_print_count: 0,
      card_count: 0
    })
  end

  defp import_current?(nil, _dataset, _sets_dataset), do: false

  defp import_current?(%Import{} = import, dataset, sets_dataset) do
    import.download_uri == dataset["download_uri"] and
      DateTime.compare(import.source_updated_at, parse_datetime(dataset["updated_at"])) == :eq and
      import.size == dataset["size"] and import.sets_source_uri == sets_dataset["download_uri"] and
      import.sets_digest == sets_dataset["digest"] and
      import.selection == import_selection(import.source_kind, dataset)
  end

  defp bootstrap_current?(
         %Import{source_kind: "snapshot", selection: @full_catalog_selection},
         _cards_dataset,
         _sets_dataset
       ),
       do: true

  defp bootstrap_current?(%Import{source_kind: "seed"} = import, cards_dataset, sets_dataset) do
    import_current?(import, cards_dataset, sets_dataset)
  end

  defp bootstrap_current?(_, _cards_dataset, _sets_dataset), do: false

  defp parse_datetime(nil), do: nil

  defp parse_datetime(value) do
    {:ok, datetime, _offset} = DateTime.from_iso8601(value)
    DateTime.truncate(datetime, :second)
  end

  defp format_exception_reason(%_{} = exception), do: Exception.message(exception)
  defp format_exception_reason(reason) when is_binary(reason), do: reason
  defp format_exception_reason(reason), do: inspect(reason)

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

  defp seed_datasets! do
    manifest =
      seed_manifest_path()
      |> File.read!()
      |> Jason.decode!()

    cards_dataset = %{
      "download_uri" => manifest["source_download_uri"] || manifest["download_uri"],
      "updated_at" => manifest["source_updated_at"],
      "size" => File.stat!(seed_file_path()).size,
      "selection" => manifest["selection"]
    }

    sets_dataset = %{
      "download_uri" => manifest["sets_source_uri"] || "local://sets_seed.json",
      "updated_at" => manifest["sets_updated_at"] || manifest["generated_at"],
      "size" => File.stat!(sets_seed_path()).size,
      "digest" => manifest["sets_digest"] || file_digest!(sets_seed_path())
    }

    {cards_dataset, sets_dataset}
  end

  defp import_selection(source_kind, dataset) when source_kind in [:seed, "seed"] do
    dataset["selection"]
  end

  defp import_selection(source_kind, _dataset) when source_kind in [:snapshot, "snapshot"] do
    @full_catalog_selection
  end

  defp config_seed_path(key, default) do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(key, default)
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

  defp local_sets_dataset!(path) when is_binary(path) do
    expanded_path = Path.expand(path)

    if File.exists?(expanded_path) do
      %{
        "download_uri" => "file://" <> expanded_path,
        "updated_at" => file_mtime!(expanded_path),
        "size" => File.stat!(expanded_path).size,
        "digest" => file_digest!(expanded_path)
      }
    else
      raise "Catalog sets file was not found: #{expanded_path}"
    end
  end

  defp seed_sets_dataset! do
    seed_manifest_path()
    |> File.read!()
    |> Jason.decode!()
    |> then(fn manifest ->
      %{
        "download_uri" => manifest["sets_source_uri"] || "local://sets_seed.json",
        "updated_at" => manifest["sets_updated_at"] || manifest["generated_at"],
        "size" => File.stat!(sets_seed_path()).size,
        "digest" => manifest["sets_digest"] || file_digest!(sets_seed_path())
      }
    end)
  end

  defp import_set_rows(%Import{} = import, sets_path, now) do
    resolved_sets =
      sets_path
      |> SetFamily.load_set_rows!()
      |> SetFamily.resolve()

    rows =
      resolved_sets
      |> Map.values()
      |> Enum.map(&catalog_set_row(&1, import, now))

    upsert_set_rows(rows)
    {resolved_sets, map_size(resolved_sets)}
  end

  defp upsert_set_rows([]), do: :ok

  defp upsert_set_rows(rows) do
    insert_rows_in_batches(CatalogSet, rows,
      on_conflict:
        {:replace,
         [
           :scryfall_id,
           :name,
           :set_type,
           :released_at,
           :parent_set_code,
           :icon_svg_uri,
           :search_uri,
           :card_count,
           :digital,
           :standard_release_root_code,
           :is_mainline_standard_release,
           :is_standard_release_member,
           :catalog_import_id,
           :updated_at
         ]},
      conflict_target: [:code]
    )
  end

  defp catalog_set_row(row, import, now) do
    %{
      code: row.code,
      scryfall_id: row.scryfall_id,
      name: row.name,
      set_type: row.set_type,
      released_at: row.released_at,
      parent_set_code: row.parent_set_code,
      icon_svg_uri: row.icon_svg_uri,
      search_uri: row.search_uri,
      card_count: row.card_count,
      digital: row.digital,
      standard_release_root_code: row.standard_release_root_code,
      is_mainline_standard_release: row.is_mainline_standard_release,
      is_standard_release_member: row.is_standard_release_member,
      catalog_import_id: import.id,
      inserted_at: now,
      updated_at: now
    }
  end

  defp variation?(payload) do
    Map.get(payload, "variation", false) == true
  end

  defp price_value(payload, key) do
    payload
    |> Map.get("prices", %{})
    |> Map.get(key)
    |> parse_decimal()
  end

  defp finish_available?(payload, finish) do
    finishes = Map.get(payload, "finishes", [])

    cond do
      is_list(finishes) and finish in finishes ->
        true

      finish == "nonfoil" ->
        Map.get(payload, "nonfoil", false) == true

      finish == "foil" ->
        Map.get(payload, "foil", false) == true

      true ->
        Map.get(payload, finish, false) == true
    end
  end

  defp variation_of_print_id(payload) do
    payload
    |> Map.get("variation_of")
    |> normalize_optional_uuid()
  end

  defp variation_root_print_id(%Print{} = print) do
    print.variation_root_print_id || print.variation_of_print_id || print.id
  end

  defp variation_root_print_id(payload) when is_map(payload) and not is_struct(payload) do
    if variation?(payload) do
      variation_of_print_id(payload) || normalize_optional_uuid(payload["id"])
    else
      normalize_optional_uuid(payload["id"])
    end
  end

  defp normalize_optional_uuid(nil), do: nil
  defp normalize_optional_uuid(""), do: nil
  defp normalize_optional_uuid(value), do: value

  defp parse_decimal(nil), do: nil
  defp parse_decimal(""), do: nil
  defp parse_decimal(value), do: Decimal.new(to_string(value))

  defp print_display_sort_key(print) do
    {
      if(special_print?(print), do: 1, else: 0),
      if(print.is_standard_family_print, do: 0, else: 1),
      release_sort_bucket(print.released_at),
      -date_sort_value(print.released_at),
      normalize_sort_key(print.standard_release_root_code),
      normalize_sort_key(print.set_code),
      natural_sort_key(print.collector_number),
      normalize_sort_key(print.id)
    }
  end

  defp build_print_families([]), do: []

  defp build_print_families(prints) do
    sorted_prints = Enum.sort_by(prints, &print_display_sort_key/1)

    prints_by_root =
      Enum.group_by(sorted_prints, &variation_root_print_id/1)

    sorted_prints
    |> Enum.map(&variation_root_print_id/1)
    |> Enum.uniq()
    |> Enum.map(fn root_print_id ->
      family_prints =
        prints_by_root
        |> Map.get(root_print_id, [])
        |> Enum.sort_by(&print_display_sort_key/1)

      base_print = family_base_print(family_prints)

      %{
        root_print_id: root_print_id,
        base_print: base_print,
        variations: Enum.reject(family_prints, &(&1.id == base_print.id)),
        prints: family_prints
      }
    end)
  end

  defp variation_family_representatives([]), do: []

  defp variation_family_representatives(prints) do
    prints
    |> build_print_families()
    |> Enum.map(& &1.base_print)
    |> Enum.sort_by(&print_display_sort_key/1)
  end

  defp family_base_print([print | _rest] = family_prints) do
    Enum.find(family_prints, &(not &1.is_variation)) || print
  end

  defp family_base_print([]), do: nil

  defp featured_family_print([]), do: nil

  defp featured_family_print(prints) do
    prints
    |> variation_family_representatives()
    |> List.first()
  end

  defp special_print?(%Print{} = print), do: special_print_payload?(print.payload, print)

  defp special_print_payload?(payload, row) do
    payload = payload || %{}
    layout = Map.get(payload, "layout") || Map.get(row, :layout)
    set_type = Map.get(row, :set_type) || Map.get(payload, "set_type")
    set_name = Map.get(row, :set_name) || Map.get(payload, "set_name") || ""

    special_set_type?(set_type) or
      art_series_layout?(layout) or
      art_series_set_name?(set_name) or
      gameplay_metadata_missing_for_special_layout?(payload, layout)
  end

  defp release_sort_bucket(%Date{} = released_at) do
    if Date.compare(released_at, Date.utc_today()) == :gt, do: 1, else: 0
  end

  defp release_sort_bucket(_released_at), do: 1

  defp special_set_type?(set_type), do: set_type in ["memorabilia", "art_series"]

  defp art_series_layout?(layout), do: layout in ["art_series"]

  defp art_series_set_name?(set_name),
    do: String.contains?(String.downcase(set_name), "art series")

  defp gameplay_metadata_missing_for_special_layout?(payload, layout) do
    gameplay_metadata_missing?(payload) and layout in ["art_series", "token"]
  end

  defp gameplay_metadata_missing?(payload) do
    blank_string?(Map.get(payload, "type_line")) and
      blank_string?(Map.get(payload, "oracle_text")) and
      blank_string?(Map.get(payload, "mana_cost"))
  end

  defp normalize_catalog_query(value) do
    case normalize_search(value) do
      nil -> nil
      "*" -> nil
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_string_list(nil, _transform), do: []

  defp normalize_string_list(values, transform) when is_list(values) do
    values
    |> Enum.map(&normalize_optional_value/1)
    |> Enum.reject(&is_nil/1)
    |> Enum.map(transform)
    |> Enum.uniq()
  end

  defp normalize_string_list(value, transform) when is_binary(value) do
    normalize_string_list([value], transform)
  end

  defp normalize_string_list(_value, _transform), do: []

  defp exclude_special_oracle_cards(query) do
    where(
      query,
      [c],
      fragment("coalesce(?->>'layout', '') <> 'art_series'", c.payload) and
        fragment("coalesce(?->>'set_type', '') NOT IN ('art_series', 'memorabilia')", c.payload)
    )
  end

  defp parse_catalog_search_params(params) do
    %{
      page: parse_page(params["page"] || params[:page]),
      query: normalize_catalog_query(params["q"] || params[:q]),
      set_codes: normalize_string_list(params["sets"] || params[:sets], &String.upcase/1),
      rarities:
        normalize_string_list(params["rarities"] || params[:rarities], &String.downcase/1),
      colors: normalize_string_list(params["colors"] || params[:colors], &String.upcase/1),
      types: normalize_string_list(params["types"] || params[:types], &String.downcase/1)
    }
  end

  defp run_oracle_card_search(%{
         page: page,
         query: query,
         set_codes: set_codes,
         rarities: rarities,
         colors: colors,
         types: types
       }) do
    queryable =
      from(c in OracleCard, as: :oracle_card)
      |> where([c], c.game == ^@mtg and c.provider == ^@provider)
      |> where([c], c.search_text != "")
      |> exclude_special_oracle_cards()
      |> maybe_apply_search(query)
      |> maybe_filter_print_scope(set_codes, rarities)
      |> maybe_filter_oracle_colors(colors)
      |> maybe_filter_oracle_types(types)

    total_entries = Repo.aggregate(queryable, :count, :id)
    total_pages = max(div(total_entries + @page_size - 1, @page_size), 1)
    has_more = page < total_pages and total_entries > 0

    entries =
      queryable
      |> paged_oracle_entries(query, page)
      |> attach_display_prints(set_codes, rarities)

    {:ok,
     %{
       entries: entries,
       page: page,
       page_size: @page_size,
       total_entries: total_entries,
       total_pages: total_pages,
       has_more: has_more,
       next_page: if(has_more, do: page + 1, else: nil),
       mode: if(is_nil(query), do: :browse, else: :search)
     }}
  end

  defp resolve_mtg_import_card(row) do
    name = Map.get(row, :name) || Map.get(row, "name")
    set_code = Map.get(row, :set_code) || Map.get(row, "set_code")
    collector_number = Map.get(row, :collector_number) || Map.get(row, "collector_number")

    if present?(set_code) and present?(collector_number) do
      resolve_mtg_import_card_by_print(row, name, set_code, collector_number)
    else
      resolve_mtg_import_card_by_name(row, name, [])
    end
  end

  defp resolve_mtg_import_card_by_print(row, name, set_code, collector_number) do
    normalized_name = normalize_import_card_name(name)
    normalized_set_code = set_code |> to_string() |> String.trim() |> String.upcase()
    normalized_collector = normalize_import_collector_number(collector_number)

    prints =
      from(p in Print,
        where:
          p.game == ^@mtg and p.provider == ^@provider and
            fragment("upper(?)", p.set_code) == ^normalized_set_code and
            fragment("lower(?)", p.collector_number) == ^normalized_collector,
        preload: [:oracle_card]
      )
      |> Repo.all()
      |> Enum.reject(&special_print?/1)
      |> Enum.filter(&oracle_card_matches_import_name?(&1.oracle_card, normalized_name))

    case unique_oracle_cards_from_prints(prints) do
      [] ->
        import_resolution(row, :unresolved,
          message: "No local catalog card matched the imported name and print hint."
        )

      [oracle_card] ->
        warnings = if length(prints) > 1, do: [:multiple_prints_same_oracle], else: []

        import_resolution(row, :resolved,
          oracle_card: oracle_card,
          catalog_print: preferred_import_print(prints, oracle_card),
          warnings: warnings
        )

      oracle_cards ->
        import_resolution(row, :ambiguous,
          candidates: import_candidate_summaries(oracle_cards),
          message: "Multiple local catalog cards matched the imported print hint."
        )
    end
  end

  defp resolve_mtg_import_card_by_name(row, name, warnings) do
    normalized_name = normalize_import_card_name(name)

    oracle_cards =
      from(c in OracleCard,
        where: c.game == ^@mtg and c.provider == ^@provider,
        where:
          fragment("regexp_replace(lower(?), '\\s+', ' ', 'g')", c.name) == ^normalized_name or
            fragment(
              "EXISTS (SELECT 1 FROM unnest(?) AS face_name WHERE regexp_replace(lower(face_name), '\\s+', ' ', 'g') = ?)",
              c.face_names,
              ^normalized_name
            )
      )
      |> exclude_special_oracle_cards()
      |> Repo.all()
      |> Enum.uniq_by(& &1.id)

    case oracle_cards do
      [] ->
        import_resolution(row, :unresolved,
          warnings: warnings,
          message: "No local catalog card matched the imported card name."
        )

      [oracle_card] ->
        import_resolution(row, :resolved, oracle_card: oracle_card, warnings: warnings)

      oracle_cards ->
        import_resolution(row, :ambiguous,
          warnings: warnings,
          candidates: import_candidate_summaries(oracle_cards),
          message: "Multiple local catalog cards matched the imported card name."
        )
    end
  end

  defp import_resolution(row, status, opts) do
    %{
      line_number: Map.get(row, :line_number) || Map.get(row, "line_number"),
      raw_line: Map.get(row, :raw_line) || Map.get(row, "raw_line"),
      name: Map.get(row, :name) || Map.get(row, "name"),
      set_code: Map.get(row, :set_code) || Map.get(row, "set_code"),
      collector_number: Map.get(row, :collector_number) || Map.get(row, "collector_number"),
      status: status,
      oracle_card: Keyword.get(opts, :oracle_card),
      catalog_print: Keyword.get(opts, :catalog_print),
      warnings: Keyword.get(opts, :warnings, []),
      candidates: Keyword.get(opts, :candidates, []),
      message: Keyword.get(opts, :message)
    }
  end

  defp preferred_import_print(prints, oracle_card) do
    prints
    |> Enum.filter(&(&1.oracle_card_id == oracle_card.id))
    |> Enum.sort_by(&{&1.set_code || "", natural_sort_key(&1.collector_number), &1.id})
    |> List.first()
  end

  defp unique_oracle_cards_from_prints(prints) do
    prints
    |> Enum.map(& &1.oracle_card)
    |> Enum.reject(&is_nil/1)
    |> Enum.uniq_by(& &1.id)
  end

  defp import_candidate_summaries(oracle_cards) do
    Enum.map(oracle_cards, &%{id: &1.id, name: &1.name})
  end

  defp oracle_card_matches_import_name?(nil, _normalized_name), do: false

  defp oracle_card_matches_import_name?(oracle_card, normalized_name) do
    normalize_import_card_name(oracle_card.name) == normalized_name or
      Enum.any?(
        oracle_card.face_names || [],
        &(normalize_import_card_name(&1) == normalized_name)
      )
  end

  defp normalize_import_card_name(name) do
    name
    |> to_string()
    |> String.trim()
    |> String.downcase()
    |> String.replace(~r/\s+\/{1,2}\s+/u, " // ")
    |> String.replace(~r/\s+/, " ")
  end

  defp normalize_import_collector_number(value) do
    value
    |> to_string()
    |> String.trim()
    |> String.trim_leading("#")
    |> String.downcase()
  end

  defp present?(value) when is_binary(value), do: String.trim(value) != ""
  defp present?(nil), do: false
  defp present?(_value), do: true

  defp paged_oracle_entries(queryable, query, page) do
    queryable
    |> order_by(^catalog_order(query))
    |> limit(^@page_size)
    |> offset(^(max(page - 1, 0) * @page_size))
    |> Repo.all()
  end

  defp rarity_sort_key(rarity) do
    {
      case rarity do
        "common" -> 0
        "uncommon" -> 1
        "rare" -> 2
        "mythic" -> 3
        "special" -> 4
        _ -> 5
      end,
      rarity
    }
  end

  defp top_level_types_from_type_line(nil), do: []

  defp top_level_types_from_type_line(type_line) when is_binary(type_line) do
    type_line
    |> String.split(~r/\s+—\s+/, parts: 2)
    |> hd()
    |> String.split(~r/\s+/, trim: true)
    |> Enum.filter(&Regex.match?(~r/^[A-Z][a-z]+$/, &1))
  end

  defp top_level_types_from_type_line(_type_line), do: []

  defp blank_string?(nil), do: true
  defp blank_string?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank_string?(_value), do: false

  defp natural_sort_key(nil), do: [{1, ""}]

  defp natural_sort_key(value) when is_binary(value) do
    Regex.scan(~r/\d+|\D+/, value)
    |> List.flatten()
    |> Enum.map(fn token ->
      case Integer.parse(token) do
        {number, ""} -> {0, number}
        _ -> {1, token}
      end
    end)
  end

  defp date_sort_value(nil), do: 0
  defp date_sort_value(%Date{} = date), do: Date.to_gregorian_days(date)

  defp normalize_sort_key(nil), do: ""
  defp normalize_sort_key(value), do: value

  defp sync_cards_dataset(nil), do: Scryfall.fetch_bulk_dataset!(@dataset_type)
  defp sync_cards_dataset(path), do: local_file_dataset!(path)

  defp sync_sets_dataset(_from_file, path) when is_binary(path), do: local_sets_dataset!(path)
  defp sync_sets_dataset(nil, nil), do: Scryfall.fetch_sets!()
  defp sync_sets_dataset(_from_file, nil), do: seed_sets_dataset!()

  defp ensure_catalog_pricing_refresh_ready do
    if catalog_ready?() do
      :ok
    else
      {:error,
       RuntimeError.exception(
         "Catalog pricing refresh requires a completed catalog import before prices can be updated."
       )}
    end
  end

  defp fetch_pricing_dataset(from_file) do
    {:ok, sync_cards_dataset(from_file)}
  rescue
    error -> {:error, error}
  end

  defp maybe_refresh_pricing(
         latest_refresh,
         cards_dataset,
         from_file,
         force?,
         started_at,
         oban_job_id
       ) do
    if pricing_refresh_should_skip?(latest_refresh, cards_dataset, from_file, force?) do
      {:ok,
       Repo.insert!(
         PricingRefresh.changeset(
           %PricingRefresh{},
           skipped_pricing_refresh_attrs(cards_dataset, started_at, oban_job_id)
         )
       )}
    else
      run_pricing_refresh(cards_dataset, from_file, started_at, oban_job_id)
    end
  end

  defp pricing_refresh_should_skip?(latest_refresh, cards_dataset, from_file, force?) do
    from_file == nil and not force? and pricing_refresh_current?(latest_refresh, cards_dataset)
  end

  defp run_pricing_refresh(cards_dataset, from_file, started_at, oban_job_id) do
    refresh =
      Repo.insert!(
        PricingRefresh.changeset(
          %PricingRefresh{},
          started_pricing_refresh_attrs(cards_dataset, started_at, oban_job_id)
        )
      )

    try do
      source_path = from_file || Scryfall.ensure_bulk_file!(cards_dataset)

      case refresh_pricing_dataset(source_path) do
        {:ok, stats} ->
          finished_at = DateTime.utc_now() |> DateTime.truncate(:second)

          {:ok,
           Repo.update!(
             PricingRefresh.changeset(
               refresh,
               Map.merge(stats, %{status: "completed", finished_at: finished_at})
             )
           )}

        {:error, reason} ->
          fail_pricing_refresh(refresh, reason)
      end
    rescue
      error ->
        fail_pricing_refresh(refresh, error)
    end
  end

  defp fail_pricing_refresh(%PricingRefresh{} = refresh, reason) do
    finished_at = DateTime.utc_now() |> DateTime.truncate(:second)

    Repo.update!(
      PricingRefresh.changeset(refresh, %{
        status: "failed",
        finished_at: finished_at,
        error_summary: format_exception_reason(reason)
      })
    )

    {:error, reason}
  end

  defp record_failed_pricing_refresh(started_at, oban_job_id, cards_dataset, reason) do
    finished_at = DateTime.utc_now() |> DateTime.truncate(:second)

    Repo.insert!(
      PricingRefresh.changeset(
        %PricingRefresh{},
        failed_pricing_refresh_attrs(cards_dataset, started_at, finished_at, oban_job_id, reason)
      )
    )
  end

  defp refresh_pricing_dataset(source_path) do
    existing_print_count =
      Print
      |> where([p], p.game == ^@mtg and p.provider == ^@provider)
      |> Repo.aggregate(:count, :id)

    if existing_print_count == 0 do
      {:error,
       RuntimeError.exception(
         "Catalog pricing refresh requires imported local prints before prices can be updated."
       )}
    else
      now = DateTime.utc_now() |> DateTime.truncate(:second)

      source_path
      |> Dataset.payload_stream()
      |> Stream.chunk_every(@import_batch_size)
      |> Enum.reduce(
        %{matched_print_ids: MapSet.new(), updated_print_count: 0, rows: []},
        &apply_pricing_payload_chunk(&1, &2, now)
      )
      |> flush_pricing_refresh_rows()
      |> then(fn state ->
        matched_print_count = MapSet.size(state.matched_print_ids)

        {:ok,
         %{
           matched_print_count: matched_print_count,
           updated_print_count: state.updated_print_count,
           missing_print_count: max(existing_print_count - matched_print_count, 0)
         }}
      end)
    end
  rescue
    error -> {:error, error}
  end

  defp apply_pricing_payload_chunk(payloads, state, now) do
    existing_prints_by_id =
      payloads
      |> Enum.flat_map(fn
        %{"id" => id} when is_binary(id) -> [id]
        _payload -> []
      end)
      |> Enum.uniq()
      |> load_pricing_refresh_prints_by_id()

    Enum.reduce(payloads, state, &apply_pricing_payload(&1, &2, existing_prints_by_id, now))
  end

  defp load_pricing_refresh_prints_by_id([]), do: %{}

  defp load_pricing_refresh_prints_by_id(ids) do
    Print
    |> where([p], p.game == ^@mtg and p.provider == ^@provider and p.id in ^ids)
    |> Repo.all()
    |> Map.new(&{&1.id, &1})
  end

  defp apply_pricing_payload(%{"id" => print_id} = payload, state, existing_prints_by_id, now) do
    case Map.get(existing_prints_by_id, print_id) do
      %Print{} = print ->
        %{state | matched_print_ids: MapSet.put(state.matched_print_ids, print_id)}
        |> maybe_update_pricing_row(print, payload, now)

      nil ->
        state
    end
  end

  defp apply_pricing_payload(_payload, state, _existing_prints_by_id, _now), do: state

  defp maybe_update_pricing_row(state, %Print{} = print, payload, now) do
    row = pricing_refresh_row(print, payload, now)

    if pricing_row_changed?(print, row) do
      state
      |> Map.update!(:updated_print_count, &(&1 + 1))
      |> Map.update!(:rows, &[row | &1])
      |> maybe_flush_pricing_refresh_rows()
    else
      state
    end
  end

  defp maybe_flush_pricing_refresh_rows(%{rows: rows} = state) do
    if length(rows) >= @import_batch_size do
      flush_pricing_refresh_rows(state)
    else
      state
    end
  end

  defp flush_pricing_refresh_rows(%{rows: []} = state), do: state

  defp flush_pricing_refresh_rows(state) do
    rows = Enum.reverse(state.rows)

    insert_rows_in_batches(Print, rows,
      on_conflict: {:replace, @pricing_refresh_update_fields},
      conflict_target: [:id]
    )

    %{state | rows: []}
  end

  defp pricing_refresh_row(%Print{} = print, payload, now) do
    print
    |> Map.from_struct()
    |> Map.take(Print.__schema__(:fields))
    |> Map.merge(%{
      price_usd: price_value(payload, "usd"),
      price_usd_foil: price_value(payload, "usd_foil"),
      price_usd_etched: price_value(payload, "usd_etched"),
      price_eur: price_value(payload, "eur"),
      price_eur_foil: price_value(payload, "eur_foil"),
      price_tix: price_value(payload, "tix"),
      is_nonfoil_available: finish_available?(payload, "nonfoil"),
      is_foil_available: finish_available?(payload, "foil"),
      is_etched_available: finish_available?(payload, "etched"),
      payload: pricing_refresh_payload(print.payload, payload),
      updated_at: now
    })
  end

  defp pricing_row_changed?(%Print{} = print, row) do
    Enum.any?(Enum.reject(@pricing_refresh_update_fields, &(&1 == :updated_at)), fn field ->
      pricing_field_changed?(Map.get(print, field), Map.get(row, field))
    end)
  end

  defp pricing_field_changed?(%Decimal{} = left, %Decimal{} = right) do
    Decimal.compare(left, right) != :eq
  end

  defp pricing_field_changed?(left, right), do: left != right

  defp pricing_refresh_payload(existing_payload, payload) do
    Enum.reduce(
      ["prices", "finishes", "nonfoil", "foil", "etched"],
      existing_payload || %{},
      fn key, acc ->
        if Map.has_key?(payload, key) do
          Map.put(acc, key, Map.get(payload, key))
        else
          acc
        end
      end
    )
  end

  defp pricing_refresh_base_attrs(cards_dataset, started_at, oban_job_id) do
    %{
      game: @mtg,
      provider: @provider,
      dataset_type: @dataset_type,
      download_uri: cards_dataset && cards_dataset["download_uri"],
      source_updated_at: cards_dataset && parse_datetime(cards_dataset["updated_at"]),
      size: cards_dataset && cards_dataset["size"],
      oban_job_id: oban_job_id,
      started_at: started_at
    }
  end

  defp started_pricing_refresh_attrs(cards_dataset, started_at, oban_job_id) do
    pricing_refresh_base_attrs(cards_dataset, started_at, oban_job_id)
    |> Map.put(:status, "started")
  end

  defp skipped_pricing_refresh_attrs(cards_dataset, started_at, oban_job_id) do
    pricing_refresh_base_attrs(cards_dataset, started_at, oban_job_id)
    |> Map.merge(%{status: "skipped", finished_at: started_at})
  end

  defp failed_pricing_refresh_attrs(cards_dataset, started_at, finished_at, oban_job_id, reason) do
    pricing_refresh_base_attrs(cards_dataset, started_at, oban_job_id)
    |> Map.merge(%{
      status: "failed",
      finished_at: finished_at,
      error_summary: format_exception_reason(reason)
    })
  end

  defp pricing_refresh_current?(nil, _cards_dataset), do: false

  defp pricing_refresh_current?(%PricingRefresh{} = refresh, cards_dataset) do
    refresh.download_uri == cards_dataset["download_uri"] and
      pricing_refresh_source_updated_at_equal?(
        refresh.source_updated_at,
        cards_dataset["updated_at"]
      ) and
      refresh.size == cards_dataset["size"]
  end

  defp pricing_refresh_source_updated_at_equal?(%DateTime{} = source_updated_at, updated_at) do
    DateTime.compare(source_updated_at, parse_datetime(updated_at)) == :eq
  end

  defp pricing_refresh_source_updated_at_equal?(nil, nil), do: true
  defp pricing_refresh_source_updated_at_equal?(_source_updated_at, _updated_at), do: false

  defp catalog_import_record_fields(%Import{} = import) do
    %{
      import_id: import.id,
      import_status: import.status,
      source_kind: import.source_kind,
      source_updated_at: import.source_updated_at,
      sets_updated_at: import.sets_updated_at,
      oracle_count: import.oracle_count,
      print_count: import.print_count,
      set_count: import.set_count,
      warning_summary: import.warning_summary
    }
  end

  defp catalog_import_record_fields(_import) do
    %{
      import_id: nil,
      import_status: nil,
      source_kind: nil,
      source_updated_at: nil,
      sets_updated_at: nil,
      oracle_count: nil,
      print_count: nil,
      set_count: nil,
      warning_summary: nil
    }
  end

  defp catalog_import_completed_at(%Import{status: "completed"} = import) do
    import.finished_at || import.started_at || import.inserted_at
  end

  defp catalog_import_completed_at(_import), do: nil

  defp pricing_refresh_completed_at(%PricingRefresh{status: status} = refresh)
       when status in ["completed", "skipped"] do
    refresh.finished_at || refresh.started_at || refresh.inserted_at
  end

  defp pricing_refresh_completed_at(_refresh), do: nil

  defp catalog_freshness_status(nil, _stale_at, _now), do: :missing

  defp catalog_freshness_status(_last_refreshed_at, %DateTime{} = stale_at, %DateTime{} = now) do
    if DateTime.compare(now, stale_at) == :gt, do: :stale, else: :fresh
  end

  defp pricing_freshness_status(nil, _stale_at, _now), do: :missing

  defp pricing_freshness_status(_last_refreshed_at, %DateTime{} = stale_at, %DateTime{} = now) do
    if DateTime.compare(now, stale_at) == :gt, do: :stale, else: :fresh
  end

  defp catalog_snapshot_refresh_stale_after do
    Application.get_env(:grimoire, :catalog_snapshot_refresh, [])
    |> Keyword.get(:stale_after_seconds, 7 * 24 * 60 * 60)
  end

  defp pricing_refresh_stale_after do
    Application.get_env(:grimoire, :pricing_refresh, [])
    |> Keyword.get(:stale_after_seconds, 24 * 60 * 60)
  end

  defp maybe_sync_snapshot(
         latest_import,
         cards_dataset,
         sets_dataset,
         from_file,
         sets_from_file,
         force?,
         started_at,
         oban_job_id
       ) do
    if import_should_skip?(
         latest_import,
         cards_dataset,
         sets_dataset,
         from_file,
         sets_from_file,
         force?
       ) do
      {:ok,
       Repo.insert!(
         Import.changeset(
           %Import{},
           skipped_import_attrs(cards_dataset, sets_dataset, started_at, "snapshot", oban_job_id)
         )
       )}
    else
      run_snapshot_import(
        cards_dataset,
        sets_dataset,
        from_file,
        sets_from_file,
        started_at,
        oban_job_id
      )
    end
  end

  defp import_should_skip?(
         latest_import,
         cards_dataset,
         sets_dataset,
         from_file,
         sets_from_file,
         force?
       ) do
    from_file == nil and sets_from_file == nil and not force? and
      import_current?(latest_import, cards_dataset, sets_dataset)
  end

  defp run_snapshot_import(
         cards_dataset,
         sets_dataset,
         from_file,
         sets_from_file,
         started_at,
         oban_job_id
       ) do
    import =
      Repo.insert!(
        Import.changeset(
          %Import{},
          started_import_attrs(cards_dataset, sets_dataset, started_at, "snapshot", oban_job_id)
        )
      )

    {source_path, sets_source_path} =
      snapshot_source_paths(cards_dataset, sets_dataset, from_file, sets_from_file)

    case import_dataset(import, source_path, sets_source_path) do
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

  defp snapshot_source_paths(cards_dataset, sets_dataset, from_file, sets_from_file) do
    source_path = from_file || Scryfall.ensure_bulk_file!(cards_dataset)

    sets_source_path =
      cond do
        is_binary(sets_from_file) -> Path.expand(sets_from_file)
        from_file == nil -> Scryfall.ensure_sets_file!(sets_dataset)
        true -> sets_seed_path()
      end

    {source_path, sets_source_path}
  end

  defp insert_rows_in_batches(_schema, [], _opts), do: :ok

  defp insert_rows_in_batches(schema, rows, opts) do
    rows
    |> Enum.chunk_every(@import_batch_size)
    |> Enum.each(&Repo.insert_all(schema, &1, opts))
  end

  defp file_digest!(path) do
    path
    |> File.read!()
    |> then(&:crypto.hash(:sha256, &1))
    |> Base.encode16(case: :lower)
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
