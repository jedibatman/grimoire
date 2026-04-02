defmodule GrimoireWeb.AdminLive.Index do
  @moduledoc """
  Domain-grouped browser operator console for internal admins.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Operations

  @recent_job_limit 8

  @impl true
  def mount(_params, _session, socket) do
    recent_jobs = load_recent_jobs()

    {:ok,
     socket
     |> assign(:page_title, "Admin")
     |> assign(:recent_jobs, recent_jobs)
     |> assign(:card_data_error?, recent_jobs == :error)}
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
            <div class="space-y-1">
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/55">
                Pricing
              </p>
              <h2 class="text-xl font-semibold text-base-content">Price freshness</h2>
            </div>
            <p class="mt-3 text-sm leading-6 text-base-content/72">
              Daily price refresh controls and user-visible staleness signals arrive in S02. This section stays intentionally read-only until those refresh paths exist.
            </p>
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

  defp load_recent_jobs do
    Operations.list_recent_job_summaries(limit: @recent_job_limit)
  rescue
    _error -> :error
  end

  defp import_status_copy(nil), do: "No linked import yet"
  defp import_status_copy(status), do: String.capitalize(status)

  defp state_badge_classes("completed"), do: "badge badge-success badge-outline"
  defp state_badge_classes("available"), do: "badge badge-info badge-outline"
  defp state_badge_classes("scheduled"), do: "badge badge-info badge-outline"
  defp state_badge_classes("executing"), do: "badge badge-primary badge-outline"
  defp state_badge_classes("retryable"), do: "badge badge-warning badge-outline"
  defp state_badge_classes("cancelled"), do: "badge badge-warning badge-outline"
  defp state_badge_classes("discarded"), do: "badge badge-error badge-outline"
  defp state_badge_classes(_state), do: "badge badge-ghost"
end
