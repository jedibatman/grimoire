defmodule GrimoireWeb.AdminLive.Index do
  @moduledoc """
  Domain-grouped browser operator console for internal admins.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.{Catalog, Localization, Operations}

  @recent_job_limit 8

  @impl true
  def mount(_params, _session, socket) do
    {:ok,
     socket
     |> assign(:page_title, "Admin")
     |> assign_console_state()}
  end

  @impl true
  def handle_event(
        "enqueue_pricing_refresh",
        _params,
        %{assigns: %{pricing_catalog_ready?: false}} = socket
      ) do
    {:noreply,
     socket
     |> put_flash(:error, "Complete a catalog refresh before queuing pricing-only work.")
     |> assign_console_state()}
  end

  def handle_event("enqueue_pricing_refresh", _params, socket) do
    case Operations.enqueue_mtg_pricing_refresh() do
      {:ok, job} ->
        message =
          if job.conflict? do
            "Pricing refresh job ##{job.id} is already queued or running."
          else
            "Queued pricing refresh job ##{job.id}."
          end

        {:noreply,
         socket
         |> put_flash(:info, message)
         |> assign_console_state()}

      {:error, _changeset} ->
        {:noreply,
         socket
         |> put_flash(:error, "Pricing refresh could not be queued right now.")
         |> assign_console_state()}
    end
  end

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div id="admin-console" class="mx-auto max-w-6xl space-y-8">
        <.header>
          Operator console
          <:subtitle>
            Domain-grouped internal controls for refresh work, product access, and operational visibility.
          </:subtitle>
          <:actions>
            <.button navigate={~p"/cards"} class="btn btn-ghost">
              Back to collection
            </.button>
          </:actions>
        </.header>

        <section class="grid gap-6 xl:grid-cols-2">
          <article
            id="admin-section-pricing"
            class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
          >
            <div class="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
              <div class="space-y-1">
                <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/55">
                  Pricing
                </p>
                <h2 class="text-xl font-semibold text-base-content">Price freshness</h2>
              </div>

              <div class="space-y-2 lg:max-w-xs lg:text-right">
                <.button
                  id="pricing-refresh-enqueue"
                  phx-click="enqueue_pricing_refresh"
                  phx-disable-with="Queueing..."
                  disabled={!@pricing_catalog_ready? or @pricing_error?}
                >
                  Queue pricing refresh
                </.button>
                <p class="text-xs leading-5 text-base-content/65">
                  {pricing_enqueue_copy(@pricing_catalog_ready?, @pricing_error?)}
                </p>
              </div>
            </div>

            <div
              :if={@pricing_error?}
              class="mt-4 rounded-2xl border border-error/30 bg-error/10 p-4 text-sm text-error"
            >
              Pricing freshness status could not be loaded. Retry the page or inspect the server logs before trusting the queue state.
            </div>

            <div :if={!@pricing_error?} class="mt-4 space-y-4">
              <div class="rounded-2xl bg-base-200/60 p-4">
                <div class="flex flex-wrap items-center gap-2">
                  <span class={freshness_badge_classes(@pricing_freshness.status)}>
                    {pricing_freshness_label(@pricing_freshness.status)}
                  </span>
                  <span class="text-xs font-medium uppercase tracking-[0.18em] text-base-content/55">
                    Daily cadence: {Operations.mtg_pricing_refresh_cron()}
                  </span>
                </div>
                <p class="mt-3 text-sm leading-6 text-base-content/72">
                  {pricing_status_copy(@pricing_freshness, @latest_pricing_attempt, @locale)}
                </p>
                <p
                  :if={@pricing_freshness.last_refreshed_at}
                  class="mt-2 text-xs text-base-content/60"
                >
                  Last successful or skipped refresh: {format_datetime(
                    @pricing_freshness.last_refreshed_at,
                    @locale
                  )}
                </p>
              </div>

              <div
                :if={@recent_pricing_jobs == []}
                class="rounded-2xl bg-base-200/70 p-4 text-sm text-base-content/72"
              >
                No persisted pricing refresh jobs have been recorded yet.
              </div>

              <div :if={@recent_pricing_jobs != []} class="overflow-x-auto">
                <table class="table table-zebra">
                  <thead>
                    <tr>
                      <th>Job</th>
                      <th>State</th>
                      <th>Refresh</th>
                      <th>Prints</th>
                      <th>Activity</th>
                    </tr>
                  </thead>
                  <tbody>
                    <tr :for={job <- @recent_pricing_jobs} id={"admin-pricing-job-#{job.id}"}>
                      <td>
                        <div class="font-medium text-base-content">{job.operation_label}</div>
                        <div class="text-xs text-base-content/60">Job #{job.id}</div>
                      </td>
                      <td>
                        <span class={state_badge_classes(job.state)}>{job.state_label}</span>
                      </td>
                      <td>{pricing_refresh_status_copy(job.pricing_refresh_status)}</td>
                      <td>{pricing_job_print_copy(job)}</td>
                      <td>{format_datetime(pricing_job_activity_at(job), @locale)}</td>
                    </tr>
                  </tbody>
                </table>
              </div>
            </div>
          </article>

          <article
            id="admin-section-card-data"
            class="rounded-3xl border border-primary/20 bg-base-100 p-6 shadow-sm"
          >
            <div class="space-y-1">
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-primary/80">
                Card data
              </p>
              <h2 class="text-xl font-semibold text-base-content">Catalog refresh jobs</h2>
            </div>
            <p class="mt-3 text-sm leading-6 text-base-content/72">
              The persisted Oban substrate is live now. Use the admin API or compatibility mix task to enqueue refresh work, then inspect queue, state, attempts, and linked catalog-import outcomes here.
            </p>

            <div
              :if={@card_data_error?}
              class="mt-4 rounded-2xl border border-error/30 bg-error/10 p-4 text-sm text-error"
            >
              Recent catalog refresh jobs could not be loaded. Retry the page or inspect the server logs before assuming the queue is empty.
            </div>

            <div
              :if={!@card_data_error? and @recent_jobs == []}
              class="mt-4 rounded-2xl bg-base-200/70 p-4 text-sm text-base-content/72"
            >
              No persisted catalog refresh jobs have been recorded yet.
            </div>

            <div :if={!@card_data_error? and @recent_jobs != []} class="mt-4 overflow-x-auto">
              <table class="table table-zebra">
                <thead>
                  <tr>
                    <th>Operation</th>
                    <th>Queue</th>
                    <th>State</th>
                    <th>Attempts</th>
                    <th>Import</th>
                    <th></th>
                  </tr>
                </thead>
                <tbody>
                  <tr :for={job <- @recent_jobs} id={"admin-job-#{job.id}"}>
                    <td>
                      <div class="font-medium text-base-content">{job.operation_label}</div>
                      <div class="text-xs text-base-content/60">Job #{job.id}</div>
                    </td>
                    <td>{job.queue}</td>
                    <td>
                      <span class={state_badge_classes(job.state)}>{job.state_label}</span>
                    </td>
                    <td>{job.attempt}/{job.max_attempts}</td>
                    <td>{import_status_copy(job.import_status)}</td>
                    <td class="text-right">
                      <.link navigate={~p"/admin/jobs/#{job.id}"} class="btn btn-sm btn-outline">
                        Inspect job
                      </.link>
                    </td>
                  </tr>
                </tbody>
              </table>
            </div>
          </article>

          <article
            id="admin-section-product-access"
            class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
          >
            <div class="space-y-1">
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/55">
                Product access
              </p>
              <h2 class="text-xl font-semibold text-base-content">Capabilities and tiers</h2>
            </div>
            <p class="mt-3 text-sm leading-6 text-base-content/72">
              In-app free versus premium access management arrives in S04. CLI promotion and analytics-grant tasks remain the compatibility path until then.
            </p>
          </article>

          <article
            id="admin-section-usage"
            class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
          >
            <div class="space-y-1">
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/55">
                Usage
              </p>
              <h2 class="text-xl font-semibold text-base-content">Operator visibility</h2>
            </div>
            <p class="mt-3 text-sm leading-6 text-base-content/72">
              Cross-domain health, usage analytics, and safe retry or cancel controls arrive in S05. This section stays explicit about that gap instead of pretending those controls already exist.
            </p>
          </article>
        </section>
      </div>
    </Layouts.app>
    """
  end

  defp assign_console_state(socket) do
    recent_jobs = load_recent_jobs()

    socket
    |> assign(:recent_jobs, recent_jobs)
    |> assign(:card_data_error?, recent_jobs == :error)
    |> assign_pricing_state(load_pricing_state())
  end

  defp assign_pricing_state(socket, :error) do
    socket
    |> assign(:pricing_error?, true)
    |> assign(:pricing_catalog_ready?, false)
    |> assign(:pricing_freshness, default_pricing_freshness())
    |> assign(:latest_pricing_attempt, nil)
    |> assign(:recent_pricing_jobs, [])
  end

  defp assign_pricing_state(socket, pricing_state) do
    socket
    |> assign(:pricing_error?, false)
    |> assign(:pricing_catalog_ready?, pricing_state.pricing_catalog_ready?)
    |> assign(:pricing_freshness, pricing_state.pricing_freshness)
    |> assign(:latest_pricing_attempt, pricing_state.latest_pricing_attempt)
    |> assign(:recent_pricing_jobs, pricing_state.recent_pricing_jobs)
  end

  defp load_recent_jobs do
    Operations.list_recent_job_summaries(limit: @recent_job_limit)
  rescue
    _error -> :error
  end

  defp load_pricing_state do
    %{
      pricing_catalog_ready?: Catalog.catalog_ready?(),
      pricing_freshness: Catalog.mtg_pricing_freshness(),
      latest_pricing_attempt: Catalog.latest_pricing_refresh(),
      recent_pricing_jobs: Operations.list_recent_pricing_job_summaries(limit: @recent_job_limit)
    }
  rescue
    _error -> :error
  end

  defp default_pricing_freshness do
    %{
      status: :missing,
      refresh_id: nil,
      refresh_status: nil,
      last_refreshed_at: nil,
      stale_at: nil,
      stale_after_seconds: nil,
      source_updated_at: nil
    }
  end

  defp pricing_enqueue_copy(_catalog_ready?, true),
    do: "Pricing freshness state is unavailable right now. Retry after the admin page reloads."

  defp pricing_enqueue_copy(true, false),
    do:
      "Queues the MTG pricing-only worker. If one is already queued or running, the existing persisted job is reused."

  defp pricing_enqueue_copy(false, false),
    do: "Complete a catalog refresh before queuing pricing-only work."

  defp pricing_freshness_label(:fresh), do: "Fresh"
  defp pricing_freshness_label(:stale), do: "Stale"
  defp pricing_freshness_label(:missing), do: "Missing"
  defp pricing_freshness_label(_status), do: "Unknown"

  defp pricing_status_copy(%{status: :fresh}, _latest_attempt, _locale) do
    "User-facing MTG value surfaces are inside the daily freshness window."
  end

  defp pricing_status_copy(
         %{status: :stale, last_refreshed_at: last_refreshed_at},
         _latest_attempt,
         locale
       ) do
    "User-facing MTG value surfaces are currently stale. The last successful pricing refresh finished #{format_datetime(last_refreshed_at, locale)}."
  end

  defp pricing_status_copy(%{status: :missing}, %{status: "failed"} = latest_attempt, locale) do
    "No successful pricing refresh has completed yet. The latest attempt failed #{format_datetime(pricing_attempt_finished_at(latest_attempt), locale)}."
  end

  defp pricing_status_copy(%{status: :missing}, _latest_attempt, _locale) do
    "No successful pricing refresh has completed yet."
  end

  defp pricing_refresh_status_copy(nil), do: "No audit row yet"
  defp pricing_refresh_status_copy(status), do: String.capitalize(status)

  defp pricing_job_print_copy(job) do
    updated = count_copy(job.pricing_refresh_updated_print_count)
    matched = count_copy(job.pricing_refresh_matched_print_count)
    missing = count_copy(job.pricing_refresh_missing_print_count)

    "#{updated} updated • #{matched} matched • #{missing} missing"
  end

  defp pricing_job_activity_at(job) do
    job.pricing_refresh_finished_at || job.pricing_refresh_started_at || job.completed_at ||
      job.attempted_at || job.inserted_at
  end

  defp pricing_attempt_finished_at(latest_attempt) do
    latest_attempt.finished_at || latest_attempt.started_at
  end

  defp format_datetime(nil, _locale), do: "—"

  defp format_datetime(%DateTime{} = datetime, locale),
    do: Localization.format_datetime(datetime, locale)

  defp import_status_copy(nil), do: "No linked import yet"
  defp import_status_copy(status), do: String.capitalize(status)

  defp count_copy(nil), do: "0"
  defp count_copy(value), do: to_string(value)

  defp freshness_badge_classes(:fresh), do: "badge badge-success badge-outline"
  defp freshness_badge_classes(:stale), do: "badge badge-warning badge-outline"
  defp freshness_badge_classes(:missing), do: "badge badge-ghost"
  defp freshness_badge_classes(_status), do: "badge badge-ghost"

  defp state_badge_classes("completed"), do: "badge badge-success badge-outline"
  defp state_badge_classes("available"), do: "badge badge-info badge-outline"
  defp state_badge_classes("scheduled"), do: "badge badge-info badge-outline"
  defp state_badge_classes("executing"), do: "badge badge-primary badge-outline"
  defp state_badge_classes("retryable"), do: "badge badge-warning badge-outline"
  defp state_badge_classes("cancelled"), do: "badge badge-warning badge-outline"
  defp state_badge_classes("discarded"), do: "badge badge-error badge-outline"
  defp state_badge_classes(_state), do: "badge badge-ghost"
end
