defmodule Grimoire.Analytics do
  @moduledoc """
  Persisted collection value snapshots and analytics queries for premium surfaces.
  """

  import Ecto.Query, warn: false

  require Logger

  alias Decimal, as: D
  alias Grimoire.Accounts.Scope
  alias Grimoire.Analytics.{Snapshot, SnapshotPosition}
  alias Grimoire.Collection
  alias Grimoire.Collection.CardSummary
  alias Grimoire.Repo

  @telemetry_event [:grimoire, :analytics, :snapshot]
  @default_history_limit 30
  @default_breakdown_limit 5
  @default_operator_window_days 7
  @default_operator_recent_limit 6

  @doc """
  Captures or refreshes the authenticated user's snapshot for the given day.
  """
  def capture_current_day(%Scope{} = scope, opts \\ []) do
    snapshot_date = Keyword.get(opts, :snapshot_date, Date.utc_today())
    source = normalize_capture_source(Keyword.get(opts, :source, :system))
    summaries = Collection.list_cards(scope)
    stats = Collection.collection_stats_from_summaries(summaries)
    snapshot_attrs = snapshot_attrs(scope.user.id, snapshot_date, source, stats)

    try do
      case Repo.transaction(fn ->
             {outcome, snapshot} = capture_or_refresh_snapshot!(snapshot_attrs)
             replace_snapshot_positions!(snapshot, summaries)
             %{outcome: outcome, snapshot: snapshot}
           end) do
        {:ok, %{outcome: outcome} = result} ->
          emit_capture_event(outcome, source, snapshot_date)
          log_capture_outcome(outcome, source, snapshot_date)
          {:ok, result}

        {:error, reason} ->
          emit_capture_failure(source, snapshot_date, reason)
          {:error, reason}
      end
    rescue
      exception ->
        emit_capture_failure(source, snapshot_date, exception)
        {:error, exception}
    end
  end

  @doc """
  Lists recent snapshot headers for the authenticated user in chronological order.
  """
  def list_recent_history(%Scope{} = scope, opts \\ []) do
    limit = Keyword.get(opts, :limit, @default_history_limit)

    Snapshot
    |> where([snapshot], snapshot.user_id == ^scope.user.id)
    |> order_by([snapshot],
      desc: snapshot.snapshot_date,
      desc: snapshot.updated_at,
      desc: snapshot.id
    )
    |> limit(^limit)
    |> Repo.all()
    |> Enum.reverse()
  end

  @doc """
  Compares the latest persisted priced positions against the prior snapshot.
  """
  def compare_latest_positions(%Scope{} = scope, opts \\ []) do
    limit = Keyword.get(opts, :limit, @default_breakdown_limit)
    sort = Keyword.get(opts, :sort, :desc)

    case latest_and_prior_snapshots(scope) do
      {nil, _prior} ->
        []

      {%Snapshot{} = latest, prior} ->
        prior_positions_by_key =
          prior
          |> list_positions()
          |> Map.new(&{&1.position_key, &1})

        latest
        |> list_positions()
        |> Enum.filter(&priced_position?/1)
        |> Enum.map(&comparison_row(&1, latest, prior, prior_positions_by_key))
        |> sort_comparisons(sort)
        |> Enum.take(limit)
    end
  end

  @doc """
  Computes latest-snapshot concentration from persisted priced positions.
  """
  def concentration_breakdown(%Scope{} = scope, opts \\ []) do
    limit = Keyword.get(opts, :limit, @default_breakdown_limit)

    with %Snapshot{} = latest <- latest_snapshot(scope),
         false <- zero_decimal?(latest.total_value_usd) do
      latest
      |> list_positions()
      |> Enum.filter(&priced_position?/1)
      |> Enum.map(&concentration_row(&1, latest.total_value_usd, latest.snapshot_date))
      |> sort_concentration_rows()
      |> Enum.take(limit)
    else
      _other -> []
    end
  end

  @doc """
  Builds a bounded operator-facing usage summary from persisted analytics snapshots.
  """
  def operator_usage_summary(opts \\ []) do
    recent_limit = normalize_operator_recent_limit(Keyword.get(opts, :recent_limit))
    window_days = normalize_operator_window_days(Keyword.get(opts, :window_days))
    now = Keyword.get(opts, :now, DateTime.utc_now())
    window_started_at = DateTime.add(now, -window_days * 24 * 60 * 60, :second)

    recent_activity =
      Snapshot
      |> order_by([snapshot], desc: snapshot.updated_at, desc: snapshot.id)
      |> limit(^recent_limit)
      |> Repo.all()
      |> Enum.map(&operator_activity_row/1)

    summary =
      Snapshot
      |> where([snapshot], snapshot.updated_at >= ^window_started_at)
      |> select([snapshot], %{
        total_count: count(snapshot.id),
        active_user_count: count(snapshot.user_id, :distinct),
        last_seen_at: max(snapshot.updated_at)
      })
      |> Repo.one() || %{total_count: 0, active_user_count: 0, last_seen_at: nil}

    Map.merge(summary, %{
      window_days: window_days,
      recent_activity: recent_activity
    })
  end

  defp capture_or_refresh_snapshot!(attrs) do
    case fetch_snapshot_for_update(attrs.user_id, attrs.snapshot_date) do
      %Snapshot{} = snapshot ->
        case snapshot
             |> Snapshot.changeset(attrs)
             |> Repo.update() do
          {:ok, %Snapshot{} = snapshot} -> {:deduped, snapshot}
          {:error, %Ecto.Changeset{} = changeset} -> Repo.rollback(changeset)
        end

      nil ->
        case %Snapshot{}
             |> Snapshot.changeset(attrs)
             |> Repo.insert(
               on_conflict: [set: snapshot_upsert_fields(attrs)],
               conflict_target: [:user_id, :snapshot_date],
               returning: true
             ) do
          {:ok, %Snapshot{} = snapshot} -> {:captured, snapshot}
          {:error, %Ecto.Changeset{} = changeset} -> Repo.rollback(changeset)
        end
    end
  end

  defp replace_snapshot_positions!(%Snapshot{} = snapshot, summaries) do
    from(position in SnapshotPosition, where: position.snapshot_id == ^snapshot.id)
    |> Repo.delete_all()

    rows =
      summaries
      |> Enum.map(&snapshot_position_attrs(snapshot, &1))
      |> Enum.map(&validate_snapshot_position_attrs!/1)

    if rows != [] do
      {inserted_count, _rows} = Repo.insert_all(SnapshotPosition, rows)

      if inserted_count != length(rows) do
        Repo.rollback(:snapshot_position_insert_failed)
      end
    end
  end

  defp validate_snapshot_position_attrs!(attrs) do
    changeset = SnapshotPosition.changeset(%SnapshotPosition{}, attrs)

    if changeset.valid? do
      attrs
    else
      Repo.rollback(changeset)
    end
  end

  defp latest_and_prior_snapshots(%Scope{} = scope) do
    latest = latest_snapshot(scope)

    prior =
      case latest do
        %Snapshot{} = snapshot -> prior_snapshot(scope, snapshot.snapshot_date)
        nil -> nil
      end

    {latest, prior}
  end

  defp latest_snapshot(%Scope{} = scope) do
    Snapshot
    |> where([snapshot], snapshot.user_id == ^scope.user.id)
    |> order_by([snapshot],
      desc: snapshot.snapshot_date,
      desc: snapshot.updated_at,
      desc: snapshot.id
    )
    |> limit(1)
    |> Repo.one()
  end

  defp prior_snapshot(%Scope{} = scope, snapshot_date) do
    Snapshot
    |> where(
      [snapshot],
      snapshot.user_id == ^scope.user.id and snapshot.snapshot_date < ^snapshot_date
    )
    |> order_by([snapshot],
      desc: snapshot.snapshot_date,
      desc: snapshot.updated_at,
      desc: snapshot.id
    )
    |> limit(1)
    |> Repo.one()
  end

  defp fetch_snapshot_for_update(user_id, snapshot_date) do
    Snapshot
    |> where(
      [snapshot],
      snapshot.user_id == ^user_id and snapshot.snapshot_date == ^snapshot_date
    )
    |> lock("FOR UPDATE")
    |> Repo.one()
  end

  defp snapshot_upsert_fields(attrs) do
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    [
      capture_source: attrs.capture_source,
      total_value_usd: attrs.total_value_usd,
      total_copies: attrs.total_copies,
      unique_cards: attrs.unique_cards,
      priced_groups: attrs.priced_groups,
      missing_finish_groups: attrs.missing_finish_groups,
      missing_price_groups: attrs.missing_price_groups,
      updated_at: now
    ]
  end

  defp list_positions(nil), do: []

  defp list_positions(%Snapshot{} = snapshot) do
    SnapshotPosition
    |> where([position], position.snapshot_id == ^snapshot.id)
    |> order_by([position], desc: position.estimated_value_usd, asc: position.position_key)
    |> Repo.all()
  end

  defp snapshot_attrs(user_id, snapshot_date, capture_source, stats) do
    %{
      user_id: user_id,
      snapshot_date: snapshot_date,
      capture_source: capture_source,
      total_value_usd: stats.total_value_usd,
      total_copies: stats.total_copies,
      unique_cards: stats.unique_cards,
      priced_groups: stats.priced_groups,
      missing_finish_groups: stats.missing_finish_groups,
      missing_price_groups: stats.missing_price_groups
    }
  end

  defp snapshot_position_attrs(%Snapshot{} = snapshot, %CardSummary{} = summary) do
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    %{
      id: Ecto.UUID.generate(),
      position_key: position_key(summary),
      game: summary.game,
      name: summary.name,
      set_code: summary.set_code,
      collector_number: summary.collector_number,
      catalog_print_id: summary.catalog_print_id,
      finish: summary.finish,
      condition: summary.condition,
      notes: summary.notes,
      copy_count: summary.copy_count,
      valuation_status: summary.valuation_status || :missing_price,
      unit_price_usd: summary.unit_price_usd,
      estimated_value_usd: summary.estimated_value_usd,
      snapshot_id: snapshot.id,
      inserted_at: now
    }
  end

  defp position_key(%CardSummary{} = summary) do
    [
      "v1",
      summary.catalog_print_id || "manual",
      summary.game,
      normalize_identity_field(summary.name),
      normalize_identity_field(summary.set_code),
      normalize_identity_field(summary.collector_number),
      normalize_identity_field(summary.notes),
      summary.finish,
      summary.condition
    ]
    |> Enum.map_join("\u0000", &normalize_identity_field/1)
    |> then(&:crypto.hash(:sha256, &1))
    |> Base.encode16(case: :lower)
  end

  defp comparison_row(%SnapshotPosition{} = position, latest, prior, prior_positions_by_key) do
    prior_position = Map.get(prior_positions_by_key, position.position_key)

    previous_value =
      if priced_position?(prior_position), do: prior_position.estimated_value_usd, else: nil

    current_value = position.estimated_value_usd || D.new("0")

    %{
      position_key: position.position_key,
      snapshot_date: latest.snapshot_date,
      previous_snapshot_date: prior && prior.snapshot_date,
      game: position.game,
      name: position.name,
      set_code: position.set_code,
      collector_number: position.collector_number,
      catalog_print_id: position.catalog_print_id,
      finish: position.finish,
      condition: position.condition,
      notes: position.notes,
      copy_count: position.copy_count,
      unit_price_usd: position.unit_price_usd,
      current_value_usd: current_value,
      previous_value_usd: previous_value,
      delta_value_usd: delta_value(current_value, previous_value)
    }
  end

  defp concentration_row(%SnapshotPosition{} = position, total_value_usd, snapshot_date) do
    %{
      position_key: position.position_key,
      snapshot_date: snapshot_date,
      game: position.game,
      name: position.name,
      set_code: position.set_code,
      collector_number: position.collector_number,
      catalog_print_id: position.catalog_print_id,
      finish: position.finish,
      condition: position.condition,
      notes: position.notes,
      copy_count: position.copy_count,
      estimated_value_usd: position.estimated_value_usd,
      share_of_total: safe_div(position.estimated_value_usd, total_value_usd)
    }
  end

  defp sort_comparisons(rows, :asc) do
    Enum.sort(rows, &(compare_delta_rows(&1, &2) != :gt))
  end

  defp sort_comparisons(rows, _sort) do
    Enum.sort(rows, &(compare_delta_rows(&1, &2) != :lt))
  end

  defp sort_concentration_rows(rows) do
    Enum.sort(
      rows,
      &(compare_nullable_decimals(&1.estimated_value_usd, &2.estimated_value_usd) != :lt)
    )
  end

  defp compare_delta_rows(left, right) do
    case compare_nullable_decimals(left.delta_value_usd, right.delta_value_usd) do
      :eq -> compare_nullable_decimals(left.current_value_usd, right.current_value_usd)
      result -> result
    end
  end

  defp compare_nullable_decimals(nil, nil), do: :eq
  defp compare_nullable_decimals(nil, _value), do: :lt
  defp compare_nullable_decimals(_value, nil), do: :gt

  defp compare_nullable_decimals(%D{} = left, %D{} = right) do
    case D.compare(left, right) do
      :gt -> :gt
      :lt -> :lt
      :eq -> :eq
    end
  end

  defp delta_value(%D{} = current_value, nil), do: current_value

  defp delta_value(%D{} = current_value, %D{} = previous_value),
    do: D.sub(current_value, previous_value)

  defp safe_div(nil, _denominator), do: D.new("0")

  defp safe_div(%D{} = numerator, %D{} = denominator) do
    if zero_decimal?(denominator) do
      D.new("0")
    else
      D.div(numerator, denominator)
    end
  end

  defp zero_decimal?(nil), do: true
  defp zero_decimal?(%D{} = value), do: D.equal?(value, D.new("0"))

  defp priced_position?(%SnapshotPosition{valuation_status: :priced, estimated_value_usd: %D{}}),
    do: true

  defp priced_position?(_position), do: false

  defp operator_activity_row(%Snapshot{} = snapshot) do
    %{
      id: snapshot.id,
      source: :analytics_snapshot,
      occurred_at: snapshot.updated_at,
      snapshot_date: snapshot.snapshot_date,
      capture_source: snapshot.capture_source,
      total_copies: snapshot.total_copies,
      unique_cards: snapshot.unique_cards,
      priced_groups: snapshot.priced_groups,
      missing_price_groups: snapshot.missing_price_groups,
      total_value_usd: snapshot.total_value_usd
    }
  end

  defp normalize_operator_recent_limit(limit) when is_integer(limit) and limit > 0, do: limit
  defp normalize_operator_recent_limit(_limit), do: @default_operator_recent_limit

  defp normalize_operator_window_days(window_days)
       when is_integer(window_days) and window_days > 0,
       do: window_days

  defp normalize_operator_window_days(_window_days), do: @default_operator_window_days

  defp normalize_capture_source(source)
       when source in [
              :collection_create,
              :collection_update,
              :collection_delete,
              :analytics_page
            ],
       do: source

  defp normalize_capture_source(:system), do: :system

  defp normalize_capture_source(source) when is_binary(source) do
    case source do
      "collection_create" -> :collection_create
      "collection_update" -> :collection_update
      "collection_delete" -> :collection_delete
      "analytics_page" -> :analytics_page
      "system" -> :system
      _other -> :system
    end
  end

  defp normalize_capture_source(_source), do: :system

  defp normalize_identity_field(value) when is_atom(value), do: Atom.to_string(value)
  defp normalize_identity_field(value) when is_binary(value), do: String.trim(value)
  defp normalize_identity_field(nil), do: ""
  defp normalize_identity_field(value), do: to_string(value)

  defp emit_capture_event(outcome, source, snapshot_date) do
    :telemetry.execute(
      @telemetry_event,
      %{count: 1},
      telemetry_metadata(outcome, source, snapshot_date)
    )
  end

  defp emit_capture_failure(source, snapshot_date, reason) do
    :telemetry.execute(
      @telemetry_event,
      %{count: 1},
      telemetry_metadata(:failed, source, snapshot_date)
    )

    Logger.warning(
      "analytics snapshot failed result=failed source=#{source} snapshot_date=#{Date.to_iso8601(snapshot_date)} reason=#{format_failure_reason(reason)}"
    )
  end

  defp log_capture_outcome(outcome, source, snapshot_date) do
    Logger.info(
      "analytics snapshot #{outcome} source=#{source} snapshot_date=#{Date.to_iso8601(snapshot_date)}"
    )
  end

  defp telemetry_metadata(outcome, source, snapshot_date) do
    %{
      result: Atom.to_string(outcome),
      source: Atom.to_string(source),
      snapshot_date: Date.to_iso8601(snapshot_date)
    }
  end

  defp format_failure_reason(%Ecto.Changeset{} = changeset), do: inspect(changeset.errors)
  defp format_failure_reason(reason), do: inspect(reason)
end
