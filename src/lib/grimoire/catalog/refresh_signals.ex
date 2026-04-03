defmodule Grimoire.Catalog.RefreshSignals do
  @moduledoc """
  Conservatively evaluates whether broader MTG snapshot work should be considered.

  The signal family is intentionally tiny and fail-closed:

  * Scryfall `default_cards` metadata may trigger work when it differs from the
    latest successful snapshot baseline.
  * Released Standard-family `/sets` deltas may trigger work when they differ
    from the current local `catalog_sets` state.
  * Missing baselines, malformed upstream responses, and irrelevant `/sets`
    drift never become an implicit refresh recommendation.
  """

  import Ecto.Query, warn: false

  alias Grimoire.Catalog
  alias Grimoire.Catalog.{CatalogSet, Import, Scryfall, SetFamily}
  alias Grimoire.Repo

  @dataset_type "default_cards"
  @bulk_signal_key "bulk_metadata_updated"
  @sets_signal_key "released_standard_family_delta"
  @max_reason_length 280
  @max_error_length 500
  @max_observed_set_codes 64
  @reason_no_baseline "No successful snapshot baseline is available for smart signals yet."
  @reason_incomplete_baseline "Latest snapshot baseline is missing Scryfall comparison metadata."
  @reason_no_change "No queue-worthy Scryfall signal changes were detected."
  @reason_bulk_change "Scryfall default_cards metadata changed since the latest successful snapshot import."
  @reason_bulk_fetch_failed "Smart-signal evaluation failed while fetching Scryfall bulk metadata."
  @reason_bulk_malformed "Scryfall bulk metadata was missing required default_cards fields."
  @reason_sets_fetch_failed "Smart-signal evaluation failed while fetching Scryfall set metadata."

  @type evaluation_result :: %{
          decision: String.t(),
          signal_keys: [String.t()],
          reason_summary: String.t(),
          error_summary: String.t() | nil,
          observed_bulk_updated_at: DateTime.t() | nil,
          observed_bulk_size: integer() | nil,
          observed_sets_updated_at: DateTime.t() | nil,
          observed_set_codes: [String.t()],
          evaluated_at: DateTime.t(),
          snapshot_job_id: nil
        }

  @doc """
  Evaluates conservative Scryfall-first signals for the MTG snapshot refresh seam.

  This function only returns a bounded decision payload. It does not enqueue or
  reuse any jobs on its own.
  """
  @spec evaluate(keyword()) :: evaluation_result()
  def evaluate(opts \\ []) do
    now =
      opts
      |> Keyword.get_lazy(:now, fn -> DateTime.utc_now() end)
      |> DateTime.truncate(:second)

    today = Keyword.get(opts, :today, DateTime.to_date(now))

    opts
    |> snapshot_baseline()
    |> evaluate_from_baseline(opts, today, now)
  end

  defp evaluate_from_baseline(nil, _opts, _today, now) do
    skip_result(now, @reason_no_baseline)
  end

  defp evaluate_from_baseline(%Import{} = baseline_import, opts, today, now) do
    if baseline_comparable?(baseline_import) do
      evaluate_with_baseline(baseline_import, opts, today, now)
    else
      skip_result(now, @reason_incomplete_baseline)
    end
  end

  defp evaluate_with_baseline(baseline_import, opts, today, now) do
    local_sets = local_sets(opts)

    case fetch_bulk_metadata(opts) do
      {:ok, bulk_metadata} ->
        evaluate_with_remote_sets(baseline_import, local_sets, bulk_metadata, opts, today, now)

      {:error, attrs} ->
        failure_result(now, attrs)
    end
  end

  defp evaluate_with_remote_sets(baseline_import, local_sets, bulk_metadata, opts, today, now) do
    case fetch_remote_sets(opts) do
      {:ok, remote_sets} ->
        {:ok, evaluation} =
          evaluate_changes(
            baseline_import,
            local_sets,
            bulk_metadata,
            remote_sets,
            today,
            now
          )

        evaluation

      {:error, attrs} ->
        attrs
        |> Map.merge(observed_bulk_attrs(bulk_metadata))
        |> then(&failure_result(now, &1))
    end
  end

  defp snapshot_baseline(opts) do
    Keyword.get_lazy(opts, :baseline_import, fn ->
      Catalog.latest_successful_import("mtg", source_kind: "snapshot")
    end)
  end

  defp local_sets(opts) do
    Keyword.get_lazy(opts, :local_sets, fn ->
      Repo.all(from(set in CatalogSet))
    end)
  end

  defp fetch_bulk_metadata(opts) do
    bulk_fetcher = Keyword.get(opts, :bulk_fetcher, &default_bulk_fetcher/0)

    case safe_fetch(bulk_fetcher) do
      {:ok, dataset} ->
        normalize_bulk_dataset(dataset)

      {:error, error_summary} ->
        {:error, %{reason_summary: @reason_bulk_fetch_failed, error_summary: error_summary}}
    end
  end

  defp fetch_remote_sets(opts) do
    sets_fetcher = Keyword.get(opts, :sets_fetcher, &default_sets_fetcher/0)

    case safe_fetch(sets_fetcher) do
      {:ok, dataset} ->
        normalize_sets_dataset(dataset)

      {:error, error_summary} ->
        {:error, %{reason_summary: @reason_sets_fetch_failed, error_summary: error_summary}}
    end
  end

  defp evaluate_changes(baseline_import, local_sets, bulk_metadata, remote_sets, today, now) do
    delta_set_codes = released_standard_family_delta_codes(remote_sets.rows, local_sets, today)

    signal_keys =
      []
      |> maybe_add_signal_key(bulk_changed?(baseline_import, bulk_metadata), @bulk_signal_key)
      |> maybe_add_signal_key(delta_set_codes != [], @sets_signal_key)

    case signal_keys do
      [] ->
        {:ok,
         skip_result(now, @reason_no_change)
         |> Map.merge(%{
           observed_bulk_updated_at: bulk_metadata.updated_at,
           observed_bulk_size: bulk_metadata.size,
           observed_sets_updated_at: remote_sets.updated_at,
           observed_set_codes: []
         })}

      signal_keys ->
        {:ok,
         %{
           decision: "queue",
           signal_keys: signal_keys,
           reason_summary: queue_reason_summary(signal_keys, delta_set_codes),
           error_summary: nil,
           observed_bulk_updated_at: bulk_metadata.updated_at,
           observed_bulk_size: bulk_metadata.size,
           observed_sets_updated_at: remote_sets.updated_at,
           observed_set_codes: Enum.take(delta_set_codes, @max_observed_set_codes),
           evaluated_at: now,
           snapshot_job_id: nil
         }}
    end
  end

  defp default_bulk_fetcher do
    Scryfall.fetch_bulk_dataset!(@dataset_type)
  end

  defp default_sets_fetcher do
    Scryfall.fetch_sets!()
  end

  defp safe_fetch(fetcher) when is_function(fetcher, 0) do
    {:ok, fetcher.()}
  rescue
    error -> {:error, truncate_error(Exception.message(error))}
  end

  defp normalize_bulk_dataset(dataset) when is_map(dataset) do
    missing_fields =
      []
      |> maybe_append_missing_field(
        present_string?(field_value(dataset, "download_uri")),
        "download_uri"
      )
      |> maybe_append_missing_field(
        datetime_string?(field_value(dataset, "updated_at")),
        "updated_at"
      )
      |> maybe_append_missing_field(is_integer(field_value(dataset, "size")), "size")

    if missing_fields == [] do
      {:ok,
       %{
         download_uri: field_value(dataset, "download_uri"),
         updated_at: parse_datetime!(field_value(dataset, "updated_at")),
         size: field_value(dataset, "size")
       }}
    else
      {:error,
       %{
         reason_summary: @reason_bulk_malformed,
         error_summary:
           truncate_error("Missing required fields: #{Enum.join(missing_fields, ", ")}")
       }}
    end
  end

  defp normalize_bulk_dataset(_dataset) do
    {:error,
     %{
       reason_summary: @reason_bulk_malformed,
       error_summary: truncate_error("Missing required fields: download_uri, updated_at, size")
     }}
  end

  defp normalize_sets_dataset(dataset) do
    rows = extract_rows(dataset)

    if is_list(rows) do
      normalized_rows =
        rows
        |> SetFamily.normalize_rows()
        |> Enum.filter(&well_formed_remote_set_row?/1)
        |> SetFamily.resolve()
        |> Map.values()
        |> Enum.sort_by(& &1.code)

      {:ok,
       %{
         rows: normalized_rows,
         updated_at: dataset_updated_at(dataset)
       }}
    else
      {:error,
       %{
         reason_summary: @reason_sets_fetch_failed,
         error_summary: truncate_error("Scryfall /sets payload did not contain a list of rows.")
       }}
    end
  end

  defp extract_rows(%{"rows" => rows}) when is_list(rows), do: rows
  defp extract_rows(%{rows: rows}) when is_list(rows), do: rows
  defp extract_rows(%{"data" => rows}) when is_list(rows), do: rows
  defp extract_rows(%{data: rows}) when is_list(rows), do: rows
  defp extract_rows(rows) when is_list(rows), do: rows
  defp extract_rows(_dataset), do: :error

  defp dataset_updated_at(dataset) when is_map(dataset) do
    dataset
    |> field_value("updated_at")
    |> safe_parse_datetime()
  end

  defp dataset_updated_at(_dataset), do: nil

  defp released_standard_family_delta_codes(remote_rows, local_sets, today) do
    local_sets_by_code = local_sets_by_code(local_sets)

    remote_rows
    |> Enum.filter(&released_standard_family_row?(&1, today))
    |> Enum.reduce([], fn remote_row, delta_codes ->
      if released_standard_family_delta_for_row?(
           remote_row,
           Map.get(local_sets_by_code, remote_row.code)
         ) do
        [remote_row.code | delta_codes]
      else
        delta_codes
      end
    end)
    |> Enum.uniq()
    |> Enum.sort()
  end

  defp local_sets_by_code(local_sets) when is_list(local_sets) do
    Enum.reduce(local_sets, %{}, fn local_set, acc ->
      case normalize_local_set(local_set) do
        nil -> acc
        normalized -> Map.put(acc, normalized.code, normalized)
      end
    end)
  end

  defp normalize_local_set(local_set) when is_map(local_set) do
    code = field_value(local_set, "code")

    if present_string?(code) do
      %{
        code: String.upcase(code),
        released_at: field_value(local_set, "released_at"),
        set_type: field_value(local_set, "set_type"),
        parent_set_code: normalize_code(field_value(local_set, "parent_set_code")),
        standard_release_root_code:
          normalize_code(field_value(local_set, "standard_release_root_code")),
        is_mainline_standard_release:
          field_value(local_set, "is_mainline_standard_release") == true,
        is_standard_release_member: field_value(local_set, "is_standard_release_member") == true
      }
    end
  end

  defp normalize_local_set(_local_set), do: nil

  defp released_standard_family_row?(row, today) do
    row.is_standard_release_member == true and is_struct(row.released_at, Date) and
      Date.compare(row.released_at, today) != :gt
  end

  defp released_standard_family_delta_for_row?(_remote_row, nil), do: true

  defp released_standard_family_delta_for_row?(remote_row, local_row) do
    remote_row.released_at != local_row.released_at or
      remote_row.set_type != local_row.set_type or
      remote_row.parent_set_code != local_row.parent_set_code or
      remote_row.standard_release_root_code != local_row.standard_release_root_code or
      remote_row.is_mainline_standard_release != local_row.is_mainline_standard_release or
      remote_row.is_standard_release_member != local_row.is_standard_release_member
  end

  defp bulk_changed?(baseline_import, bulk_metadata) do
    baseline_import.download_uri != bulk_metadata.download_uri or
      DateTime.compare(baseline_import.source_updated_at, bulk_metadata.updated_at) != :eq or
      baseline_import.size != bulk_metadata.size
  end

  defp baseline_comparable?(%Import{} = import) do
    present_string?(import.download_uri) and is_struct(import.source_updated_at, DateTime) and
      is_integer(import.size)
  end

  defp queue_reason_summary(signal_keys, delta_set_codes) do
    summary =
      case signal_keys do
        [@bulk_signal_key] ->
          @reason_bulk_change

        [@sets_signal_key] ->
          released_sets_reason(delta_set_codes)

        [@bulk_signal_key, @sets_signal_key] ->
          @reason_bulk_change <> " " <> released_sets_reason(delta_set_codes)
      end

    truncate_reason(summary)
  end

  defp released_sets_reason([]) do
    "Released Standard-family set metadata changed."
  end

  defp released_sets_reason(delta_set_codes) do
    displayed_codes = delta_set_codes |> Enum.take(5) |> Enum.join(", ")
    hidden_count = max(length(delta_set_codes) - 5, 0)

    base = "Released Standard-family set metadata changed for #{displayed_codes}"

    if hidden_count > 0 do
      base <> ", and #{hidden_count} more set codes."
    else
      base <> "."
    end
    |> truncate_reason()
  end

  defp skip_result(now, reason_summary) do
    %{
      decision: "skip",
      signal_keys: [],
      reason_summary: truncate_reason(reason_summary),
      error_summary: nil,
      observed_bulk_updated_at: nil,
      observed_bulk_size: nil,
      observed_sets_updated_at: nil,
      observed_set_codes: [],
      evaluated_at: now,
      snapshot_job_id: nil
    }
  end

  defp failure_result(now, attrs) do
    %{
      decision: "failed",
      signal_keys: [],
      reason_summary: truncate_reason(attrs.reason_summary),
      error_summary: truncate_error(attrs.error_summary),
      observed_bulk_updated_at: Map.get(attrs, :observed_bulk_updated_at),
      observed_bulk_size: Map.get(attrs, :observed_bulk_size),
      observed_sets_updated_at: Map.get(attrs, :observed_sets_updated_at),
      observed_set_codes: [],
      evaluated_at: now,
      snapshot_job_id: nil
    }
  end

  defp observed_bulk_attrs(bulk_metadata) do
    %{
      observed_bulk_updated_at: bulk_metadata.updated_at,
      observed_bulk_size: bulk_metadata.size
    }
  end

  defp maybe_add_signal_key(signal_keys, true, signal_key), do: signal_keys ++ [signal_key]
  defp maybe_add_signal_key(signal_keys, false, _signal_key), do: signal_keys

  defp maybe_append_missing_field(missing_fields, true, _field), do: missing_fields
  defp maybe_append_missing_field(missing_fields, false, field), do: missing_fields ++ [field]

  defp well_formed_remote_set_row?(row) do
    present_string?(row.code) and present_string?(row.set_type) and
      (is_nil(row.parent_set_code) or present_string?(row.parent_set_code)) and
      (is_nil(row.released_at) or is_struct(row.released_at, Date))
  end

  defp field_value(data, key) when is_map(data) and is_binary(key) do
    atom_key = String.to_existing_atom(key)

    case Map.fetch(data, key) do
      {:ok, value} -> value
      :error -> Map.get(data, atom_key)
    end
  rescue
    ArgumentError ->
      Map.get(data, key)
  end

  defp normalize_code(nil), do: nil
  defp normalize_code(code) when is_binary(code), do: String.upcase(code)
  defp normalize_code(_code), do: nil

  defp present_string?(value), do: is_binary(value) and String.trim(value) != ""

  defp datetime_string?(value) do
    match?(%DateTime{}, safe_parse_datetime(value))
  end

  defp parse_datetime!(value) do
    case safe_parse_datetime(value) do
      %DateTime{} = datetime -> datetime
      nil -> raise ArgumentError, "invalid datetime"
    end
  end

  defp safe_parse_datetime(%DateTime{} = datetime), do: DateTime.truncate(datetime, :second)

  defp safe_parse_datetime(value) when is_binary(value) do
    case DateTime.from_iso8601(value) do
      {:ok, datetime, _offset} -> DateTime.truncate(datetime, :second)
      _ -> nil
    end
  end

  defp safe_parse_datetime(_value), do: nil

  defp truncate_reason(nil), do: nil

  defp truncate_reason(reason) do
    truncate_text(reason, @max_reason_length)
  end

  defp truncate_error(nil), do: nil

  defp truncate_error(error) do
    truncate_text(error, @max_error_length)
  end

  defp truncate_text(text, max) when is_binary(text) do
    if String.length(text) <= max do
      text
    else
      String.slice(text, 0, max - 1) <> "…"
    end
  end
end
