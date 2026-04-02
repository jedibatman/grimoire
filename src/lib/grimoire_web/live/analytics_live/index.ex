defmodule GrimoireWeb.AnalyticsLive.Index do
  @moduledoc """
  Premium analytics dashboard backed by persisted daily collection snapshots.
  """

  use GrimoireWeb, :live_view

  require Logger

  alias Decimal, as: D
  alias Grimoire.{Catalog, Instrumentation, Localization}

  @history_limit 30
  @movement_limit 5
  @movement_query_limit 15
  @concentration_limit 5

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-8">
        <.header>
          Premium analytics
          <:subtitle>
            Snapshot-backed collection history, movers, losers, and concentration for entitled accounts.
          </:subtitle>
          <:actions>
            <.button navigate={~p"/cards"} class="btn btn-ghost">
              Back to collection
            </.button>
          </:actions>
        </.header>

        <section id="analytics-overview" class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <article class="rounded-3xl border border-amber-300/60 bg-base-100 p-6 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/60">
              Latest value
            </p>
            <p class="mt-3 text-3xl font-semibold text-primary">
              {format_usd(@latest_snapshot && @latest_snapshot.total_value_usd, @locale)}
            </p>
            <p class="mt-2 text-sm text-base-content/70">
              {latest_snapshot_copy(@latest_snapshot, @locale)}
            </p>
            <p class="mt-1 text-sm text-base-content/70">
              {pricing_freshness_copy(@pricing_freshness, @locale)}
            </p>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/60">
              Snapshot window
            </p>
            <p class="mt-3 text-3xl font-semibold text-base-content">{@history_count}</p>
            <p class="mt-2 text-sm text-base-content/70">
              Showing the most recent persisted daily snapshots.
            </p>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/60">
              Pricing coverage
            </p>
            <p class="mt-3 text-3xl font-semibold text-base-content">
              {latest_snapshot_metric(@latest_snapshot, :priced_groups)}
            </p>
            <p class="mt-2 text-sm text-base-content/70">
              Priced groups in the latest snapshot.
            </p>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/60">
              Today&apos;s snapshot
            </p>
            <p class="mt-3 text-2xl font-semibold text-base-content">
              {snapshot_status_label(@snapshot_status)}
            </p>
            <p class="mt-2 text-sm text-base-content/70">
              {snapshot_status_copy(@snapshot_status)}
            </p>
          </article>
        </section>

        <section
          id="analytics-history"
          class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
        >
          <div class="space-y-1">
            <p class="text-lg font-semibold text-base-content">Recent daily value</p>
            <p class="text-sm text-base-content/70">
              Bounded server-side history from persisted daily collection snapshots.
            </p>
          </div>

          <div
            :if={@history_rows == []}
            class="mt-6 rounded-2xl bg-base-200/70 p-5 text-sm text-base-content/75"
          >
            No snapshots are available yet.
          </div>

          <div :if={@history_rows != []} class="mt-6 overflow-x-auto">
            <table class="table table-zebra">
              <thead>
                <tr>
                  <th>Snapshot</th>
                  <th>Total value</th>
                  <th>Total copies</th>
                  <th>Unique cards</th>
                  <th>Missing pricing</th>
                </tr>
              </thead>
              <tbody>
                <tr :for={snapshot <- @history_rows} id={"snapshot-#{snapshot.id}"}>
                  <td>
                    <div class="font-medium text-base-content">
                      {format_snapshot_date(snapshot.snapshot_date, @locale)}
                    </div>
                  </td>
                  <td>{format_usd(snapshot.total_value_usd, @locale)}</td>
                  <td>{snapshot.total_copies}</td>
                  <td>{snapshot.unique_cards}</td>
                  <td>
                    {snapshot.missing_finish_groups + snapshot.missing_price_groups}
                  </td>
                </tr>
              </tbody>
            </table>
          </div>
        </section>

        <section class="grid gap-6 xl:grid-cols-2">
          <article class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
            <div class="space-y-1">
              <p class="text-lg font-semibold text-base-content">Top movers</p>
              <p class="text-sm text-base-content/70">
                Biggest priced gains across the latest two stable daily snapshots.
              </p>
            </div>

            <%= if @movers == [] do %>
              <div class="mt-6 rounded-2xl bg-base-200/70 p-5 text-sm text-base-content/75">
                {movement_empty_message(@comparison_window_ready?)}
              </div>
            <% else %>
              <div class="mt-6 overflow-x-auto">
                <table class="table table-zebra">
                  <thead>
                    <tr>
                      <th>Position</th>
                      <th>Change</th>
                      <th>Current value</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr :for={row <- @movers} id={"mover-#{row.position_key}"}>
                      <td>
                        <div class="font-medium text-base-content">{row.name}</div>
                        <div class="text-xs text-base-content/60">
                          {movement_detail_label(row, @locale)}
                        </div>
                      </td>
                      <td>
                        <span class={delta_badge_classes(row.delta_value_usd)}>
                          {format_delta(row.delta_value_usd, @locale)}
                        </span>
                      </td>
                      <td>{format_usd(row.current_value_usd, @locale)}</td>
                    </tr>
                  </tbody>
                </table>
              </div>
            <% end %>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
            <div class="space-y-1">
              <p class="text-lg font-semibold text-base-content">Top losers</p>
              <p class="text-sm text-base-content/70">
                Biggest priced drops without fabricating deltas from unpriced rows.
              </p>
            </div>

            <%= if @losers == [] do %>
              <div class="mt-6 rounded-2xl bg-base-200/70 p-5 text-sm text-base-content/75">
                {movement_empty_message(@comparison_window_ready?)}
              </div>
            <% else %>
              <div class="mt-6 overflow-x-auto">
                <table class="table table-zebra">
                  <thead>
                    <tr>
                      <th>Position</th>
                      <th>Change</th>
                      <th>Current value</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr :for={row <- @losers} id={"loser-#{row.position_key}"}>
                      <td>
                        <div class="font-medium text-base-content">{row.name}</div>
                        <div class="text-xs text-base-content/60">
                          {movement_detail_label(row, @locale)}
                        </div>
                      </td>
                      <td>
                        <span class={delta_badge_classes(row.delta_value_usd)}>
                          {format_delta(row.delta_value_usd, @locale)}
                        </span>
                      </td>
                      <td>{format_usd(row.current_value_usd, @locale)}</td>
                    </tr>
                  </tbody>
                </table>
              </div>
            <% end %>
          </article>
        </section>

        <section
          id="analytics-concentration"
          class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
        >
          <div class="space-y-1">
            <p class="text-lg font-semibold text-base-content">Concentration</p>
            <p class="text-sm text-base-content/70">
              Top current positions by share of latest priced collection value.
            </p>
          </div>

          <%= if @concentration == [] do %>
            <div class="mt-6 rounded-2xl bg-base-200/70 p-5 text-sm text-base-content/75">
              {concentration_empty_message(@latest_snapshot)}
            </div>
          <% else %>
            <div class="mt-6 overflow-x-auto">
              <table class="table table-zebra">
                <thead>
                  <tr>
                    <th>Position</th>
                    <th>Share of total</th>
                    <th>Current value</th>
                  </tr>
                </thead>
                <tbody>
                  <tr :for={row <- @concentration} id={"concentration-#{row.position_key}"}>
                    <td>
                      <div class="font-medium text-base-content">{row.name}</div>
                      <div class="text-xs text-base-content/60">
                        {concentration_detail_label(row)}
                      </div>
                    </td>
                    <td>{format_percent(row.share_of_total)}</td>
                    <td>{format_usd(row.estimated_value_usd, @locale)}</td>
                  </tr>
                </tbody>
              </table>
            </div>
          <% end %>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(_params, _session, socket) do
    device_class = Instrumentation.device_class_from_socket(socket)

    socket =
      socket
      |> assign(:page_title, "Premium analytics")
      |> assign(:device_class, device_class)

    case mount_analytics(socket.assigns.current_scope) do
      {:ok, analytics_assigns} ->
        {:ok, assign(socket, analytics_assigns)}

      {:redirect, flash_kind, message} ->
        {:ok, socket |> put_flash(flash_kind, message) |> redirect(to: ~p"/cards")}
    end
  end

  defp mount_analytics(%{user: %{analytics_access: true}} = scope) do
    case load_analytics(scope) do
      {:ok, analytics_assigns} ->
        {:ok, analytics_assigns}

      {:error, stage, reason} ->
        log_load_failure(scope, stage, reason)
        {:redirect, :error, load_failure_message()}
    end
  end

  defp mount_analytics(%{user: user}) do
    Logger.warning("analytics page denied user_id=#{user.id} reason=missing_access")

    {:redirect, :error,
     "Premium analytics are not enabled for your account yet. Ask an operator to grant analytics access."}
  end

  defp load_analytics(scope) do
    analytics = analytics_module()

    try do
      with {:ok, snapshot_status} <- ensure_current_day_snapshot(analytics, scope) do
        history = analytics.list_recent_history(scope, limit: @history_limit) |> normalize_list()
        latest_snapshot = List.last(history)

        {:ok,
         %{
           snapshot_status: snapshot_status,
           history: history,
           history_rows: Enum.reverse(history),
           history_count: length(history),
           latest_snapshot: latest_snapshot,
           pricing_freshness: Catalog.mtg_pricing_freshness(),
           comparison_window_ready?: length(history) >= 2,
           movers: movement_rows(analytics, scope, history, :desc, &positive_decimal?/1),
           losers: movement_rows(analytics, scope, history, :asc, &negative_decimal?/1),
           concentration: concentration_rows(analytics, scope, latest_snapshot)
         }}
      end
    rescue
      exception -> {:error, :query, exception}
    end
  end

  defp ensure_current_day_snapshot(analytics, %{user: user} = scope) do
    today = Date.utc_today()
    latest_snapshot_date = latest_snapshot_date(analytics.list_recent_history(scope, limit: 1))

    case latest_snapshot_date do
      ^today ->
        {:ok, :present}

      _other ->
        Logger.warning(
          "analytics page snapshot status=missing user_id=#{user.id} snapshot_date=#{Date.to_iso8601(today)} action=capture"
        )

        case analytics.capture_current_day(scope, source: :analytics_page) do
          {:ok, %{outcome: outcome}} -> {:ok, outcome}
          {:error, reason} -> {:error, :capture, reason}
        end
    end
  end

  defp movement_rows(analytics, scope, history, sort, filter_fun) do
    if length(history) < 2 do
      []
    else
      analytics.compare_latest_positions(scope, sort: sort, limit: @movement_query_limit)
      |> normalize_list()
      |> Enum.filter(fn row ->
        comparable_row?(row) and filter_fun.(row.delta_value_usd)
      end)
      |> Enum.take(@movement_limit)
    end
  end

  defp concentration_rows(_analytics, _scope, nil), do: []

  defp concentration_rows(analytics, scope, latest_snapshot) do
    if positive_decimal?(latest_snapshot.total_value_usd) do
      analytics.concentration_breakdown(scope, limit: @concentration_limit)
      |> normalize_list()
    else
      []
    end
  end

  defp analytics_module do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(:analytics_module, Grimoire.Analytics)
  end

  defp latest_snapshot_date([%{snapshot_date: %Date{} = snapshot_date} | _rest]),
    do: snapshot_date

  defp latest_snapshot_date(_other), do: nil

  defp normalize_list(list) when is_list(list), do: list
  defp normalize_list(_other), do: []

  defp comparable_row?(%{previous_snapshot_date: %Date{} = _date, delta_value_usd: %D{}}),
    do: true

  defp comparable_row?(_row), do: false

  defp format_snapshot_date(nil, _locale), do: "—"

  defp format_snapshot_date(snapshot_date, locale),
    do: Localization.format_date(snapshot_date, locale)

  defp format_usd(nil, _locale), do: "—"
  defp format_usd(value, locale), do: Localization.format_currency(value, :usd, locale)

  defp format_delta(nil, _locale), do: "—"

  defp format_delta(%D{} = value, locale) do
    cond do
      positive_decimal?(value) -> "+" <> Localization.format_currency(value, :usd, locale)
      negative_decimal?(value) -> "-" <> Localization.format_currency(D.abs(value), :usd, locale)
      true -> Localization.format_currency(value, :usd, locale)
    end
  end

  defp format_percent(nil), do: "0%"

  defp format_percent(%D{} = value) do
    value
    |> D.mult(D.new("100"))
    |> D.round(1)
    |> D.to_string(:normal)
    |> Kernel.<>("%")
  end

  defp latest_snapshot_copy(nil, _locale),
    do: "A current-day snapshot will appear after your first analytics load."

  defp latest_snapshot_copy(%{priced_groups: 0} = snapshot, locale) do
    "Latest snapshot from #{Localization.format_date(snapshot.snapshot_date, locale)}. No priced groups were captured in that snapshot."
  end

  defp latest_snapshot_copy(snapshot, locale) do
    "Latest snapshot from #{Localization.format_date(snapshot.snapshot_date, locale)}."
  end

  defp pricing_freshness_copy(%{status: :fresh, last_refreshed_at: last_refreshed_at}, locale) do
    "MTG prices refreshed #{Localization.format_datetime(last_refreshed_at, locale)}."
  end

  defp pricing_freshness_copy(%{status: :stale, last_refreshed_at: last_refreshed_at}, locale) do
    "MTG prices last refreshed #{Localization.format_datetime(last_refreshed_at, locale)} and may be stale."
  end

  defp pricing_freshness_copy(_freshness, _locale) do
    "No successful pricing refresh has completed yet."
  end

  defp latest_snapshot_metric(nil, _field), do: 0
  defp latest_snapshot_metric(snapshot, field), do: Map.get(snapshot, field, 0)

  defp movement_detail_label(row, locale) do
    [
      printing_label(row),
      detail_finish_condition_label(row),
      "Compared to #{Localization.format_date(row.previous_snapshot_date, locale)}"
    ]
    |> Enum.reject(&blank_value?/1)
    |> Enum.join(" • ")
  end

  defp concentration_detail_label(row) do
    [printing_label(row), detail_finish_condition_label(row)]
    |> Enum.reject(&blank_value?/1)
    |> Enum.join(" • ")
  end

  defp printing_label(row) do
    [Map.get(row, :set_code), Map.get(row, :collector_number)]
    |> Enum.reject(&blank_value?/1)
    |> case do
      [] -> "—"
      parts -> Enum.join(parts, " • ")
    end
  end

  defp detail_finish_condition_label(row) do
    [format_finish(Map.get(row, :finish)), format_condition(Map.get(row, :condition))]
    |> Enum.reject(&blank_value?/1)
    |> case do
      [] -> nil
      parts -> Enum.join(parts, " • ")
    end
  end

  defp format_finish(value) when is_atom(value),
    do: value |> Atom.to_string() |> String.capitalize()

  defp format_finish(_value), do: nil

  defp format_condition(value) when is_atom(value) do
    value
    |> Atom.to_string()
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp format_condition(_value), do: nil

  defp blank_value?(value), do: is_nil(value) or value == ""

  defp snapshot_status_label(:captured), do: "Captured now"
  defp snapshot_status_label(:deduped), do: "Refreshed now"
  defp snapshot_status_label(:present), do: "Already current"
  defp snapshot_status_label(_other), do: "Ready"

  defp snapshot_status_copy(:captured),
    do: "Today was missing, so analytics captured a fresh snapshot on page load."

  defp snapshot_status_copy(:deduped),
    do: "Today already existed, so analytics refreshed the same daily snapshot in place."

  defp snapshot_status_copy(:present),
    do: "A current-day snapshot was already available before this page rendered."

  defp snapshot_status_copy(_other),
    do: "Analytics are reading from persisted daily snapshot rows."

  defp movement_empty_message(true),
    do: "No priced positions changed between your latest two snapshots yet."

  defp movement_empty_message(false),
    do: "Need at least two daily snapshots before movers and losers can stabilize."

  defp concentration_empty_message(nil),
    do: "Add cards and revisit analytics to build a persisted concentration view."

  defp concentration_empty_message(_snapshot),
    do: "Add priced positions to see concentration share instead of an empty state."

  defp delta_badge_classes(%D{} = value) do
    [
      "inline-flex rounded-full px-3 py-1 text-xs font-semibold",
      cond do
        positive_decimal?(value) -> "bg-success/15 text-success"
        negative_decimal?(value) -> "bg-error/15 text-error"
        true -> "bg-base-200 text-base-content/70"
      end
    ]
  end

  defp delta_badge_classes(_value),
    do:
      "inline-flex rounded-full bg-base-200 px-3 py-1 text-xs font-semibold text-base-content/70"

  defp positive_decimal?(%D{} = value), do: D.compare(value, D.new("0")) == :gt
  defp positive_decimal?(_value), do: false

  defp negative_decimal?(%D{} = value), do: D.compare(value, D.new("0")) == :lt
  defp negative_decimal?(_value), do: false

  defp load_failure_message do
    "Premium analytics could not be loaded right now. Please try again from your collection page."
  end

  defp log_load_failure(%{user: user}, stage, reason) do
    Logger.warning(
      "analytics page load failed user_id=#{user.id} stage=#{stage} reason=#{inspect(reason)}"
    )
  end
end
