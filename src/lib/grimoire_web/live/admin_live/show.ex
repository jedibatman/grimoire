defmodule GrimoireWeb.AdminLive.Show do
  @moduledoc """
  Detail view for one persisted operator job.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Operations

  @impl true
  def mount(%{"id" => id}, _session, socket) do
    case Operations.get_job_summary(id) do
      {:ok, job} ->
        {:ok,
         socket
         |> assign(:page_title, "Admin job #{job.id}")
         |> assign(:job, job)
         |> assign(:failure_details, failure_details(job))}

      {:error, _reason} ->
        {:ok,
         socket
         |> Phoenix.LiveView.put_flash(:error, "Refresh job not found.")
         |> Phoenix.LiveView.redirect(to: ~p"/admin")}
    end
  end

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div id={"admin-job-show-#{@job.id}"} class="mx-auto max-w-5xl space-y-8">
        <.header>
          {@job.operation_label} job ##{@job.id}
          <:subtitle>
            Queue, state, attempts, timestamps, and linked catalog-import truth for one persisted operator job.
          </:subtitle>
          <:actions>
            <.button navigate={~p"/admin"} class="btn btn-ghost">
              Back to admin console
            </.button>
          </:actions>
        </.header>

        <section class="grid gap-4 sm:grid-cols-2 xl:grid-cols-4">
          <article class="rounded-3xl border border-base-300 bg-base-100 p-5 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">State</p>
            <p class="mt-3 text-2xl font-semibold text-base-content">{@job.state_label}</p>
            <p class="mt-2 text-sm text-base-content/70">Queue: {@job.queue}</p>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-5 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
              Attempts
            </p>
            <p class="mt-3 text-2xl font-semibold text-base-content">
              {@job.attempt}/{@job.max_attempts}
            </p>
            <p class="mt-2 text-sm text-base-content/70">
              Worker retries stay in Oban state instead of hiding failures.
            </p>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-5 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
              Source
            </p>
            <p class="mt-3 text-2xl font-semibold text-base-content">
              {source_kind_label(@job.source_kind)}
            </p>
            <p class="mt-2 text-sm text-base-content/70">Domain: {@job.domain_label}</p>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-5 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
              Import outcome
            </p>
            <p class="mt-3 text-2xl font-semibold text-base-content">
              {import_status_copy(@job.import_status)}
            </p>
            <p class="mt-2 text-sm text-base-content/70">
              Linked import rows stay the source of truth for catalog audit details.
            </p>
          </article>
        </section>

        <section class="grid gap-6 xl:grid-cols-2">
          <article class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
            <h2 class="text-lg font-semibold text-base-content">Job lifecycle</h2>
            <dl class="mt-4 space-y-3 text-sm">
              <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                <dt class="text-base-content/60">Inserted</dt>
                <dd class="text-right text-base-content">{format_datetime(@job.inserted_at)}</dd>
              </div>
              <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                <dt class="text-base-content/60">Scheduled</dt>
                <dd class="text-right text-base-content">{format_datetime(@job.scheduled_at)}</dd>
              </div>
              <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                <dt class="text-base-content/60">Attempted</dt>
                <dd class="text-right text-base-content">{format_datetime(@job.attempted_at)}</dd>
              </div>
              <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                <dt class="text-base-content/60">Completed</dt>
                <dd class="text-right text-base-content">{format_datetime(@job.completed_at)}</dd>
              </div>
              <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                <dt class="text-base-content/60">Cancelled</dt>
                <dd class="text-right text-base-content">{format_datetime(@job.cancelled_at)}</dd>
              </div>
              <div class="flex items-start justify-between gap-4">
                <dt class="text-base-content/60">Discarded</dt>
                <dd class="text-right text-base-content">{format_datetime(@job.discarded_at)}</dd>
              </div>
            </dl>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
            <h2 class="text-lg font-semibold text-base-content">Linked catalog import</h2>

            <%= if @job.import_id do %>
              <div class="mt-4 space-y-4">
                <dl class="space-y-3 text-sm">
                  <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                    <dt class="text-base-content/60">Import id</dt>
                    <dd class="text-right font-mono text-base-content">{@job.import_id}</dd>
                  </div>
                  <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                    <dt class="text-base-content/60">Status</dt>
                    <dd class="text-right text-base-content">
                      {import_status_copy(@job.import_status)}
                    </dd>
                  </div>
                  <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                    <dt class="text-base-content/60">Started</dt>
                    <dd class="text-right text-base-content">
                      {format_datetime(@job.import_started_at)}
                    </dd>
                  </div>
                  <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                    <dt class="text-base-content/60">Finished</dt>
                    <dd class="text-right text-base-content">
                      {format_datetime(@job.import_finished_at)}
                    </dd>
                  </div>
                  <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                    <dt class="text-base-content/60">Cards source updated</dt>
                    <dd class="text-right text-base-content">
                      {format_datetime(@job.import_source_updated_at)}
                    </dd>
                  </div>
                  <div class="flex items-start justify-between gap-4">
                    <dt class="text-base-content/60">Sets source updated</dt>
                    <dd class="text-right text-base-content">
                      {format_datetime(@job.import_sets_updated_at)}
                    </dd>
                  </div>
                </dl>

                <div class="grid gap-4 sm:grid-cols-2 xl:grid-cols-3">
                  <article class="rounded-2xl bg-base-200/60 p-4">
                    <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                      Cards source rows
                    </p>
                    <p class="mt-2 text-2xl font-semibold text-base-content">
                      {count_copy(@job.import_card_count)}
                    </p>
                  </article>
                  <article class="rounded-2xl bg-base-200/60 p-4">
                    <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                      Oracle cards
                    </p>
                    <p class="mt-2 text-2xl font-semibold text-base-content">
                      {count_copy(@job.import_oracle_count)}
                    </p>
                  </article>
                  <article class="rounded-2xl bg-base-200/60 p-4">
                    <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                      Prints
                    </p>
                    <p class="mt-2 text-2xl font-semibold text-base-content">
                      {count_copy(@job.import_print_count)}
                    </p>
                  </article>
                  <article class="rounded-2xl bg-base-200/60 p-4">
                    <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                      Sets
                    </p>
                    <p class="mt-2 text-2xl font-semibold text-base-content">
                      {count_copy(@job.import_set_count)}
                    </p>
                  </article>
                  <article class="rounded-2xl bg-base-200/60 p-4 sm:col-span-2 xl:col-span-1">
                    <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                      Skipped rows
                    </p>
                    <p class="mt-2 text-2xl font-semibold text-base-content">
                      {count_copy(@job.import_skipped_count)}
                    </p>
                  </article>
                </div>

                <p class="text-xs leading-5 text-base-content/60">
                  Source timestamps, counts, warnings, and failures stay linked to the import audit row instead of being inferred from Oban state alone.
                </p>
              </div>
            <% else %>
              <div class="mt-4 rounded-2xl bg-base-200/70 p-4 text-sm text-base-content/72">
                No linked catalog import row exists yet. That is expected for queued work that has not started or seed no-op runs that completed without a fresh import audit row.
              </div>
            <% end %>
          </article>
        </section>

        <section
          :if={@failure_details != []}
          class="rounded-3xl border border-error/30 bg-error/10 p-6 shadow-sm"
        >
          <h2 class="text-lg font-semibold text-error">Failure details</h2>
          <div class="mt-4 grid gap-4 xl:grid-cols-2">
            <article
              :for={{title, detail} <- @failure_details}
              class="rounded-2xl border border-error/20 bg-base-100/80 p-4"
            >
              <h3 class="text-sm font-semibold uppercase tracking-[0.18em] text-error/90">
                {title}
              </h3>
              <p class="mt-3 whitespace-pre-wrap text-sm leading-6 text-error">{detail}</p>
            </article>
          </div>
        </section>

        <section
          :if={present_text(@job.import_warning_summary)}
          class="rounded-3xl border border-warning/30 bg-warning/10 p-6 shadow-sm"
        >
          <h2 class="text-lg font-semibold text-warning">Import warning summary</h2>
          <p class="mt-3 whitespace-pre-wrap text-sm leading-6 text-warning">
            {present_text(@job.import_warning_summary)}
          </p>
        </section>
      </div>
    </Layouts.app>
    """
  end

  defp format_datetime(nil), do: "—"

  defp format_datetime(%DateTime{} = datetime) do
    Calendar.strftime(datetime, "%Y-%m-%d %H:%M:%SZ")
  end

  defp source_kind_label("seed"), do: "Seed"
  defp source_kind_label("snapshot"), do: "Snapshot"
  defp source_kind_label(_), do: "Unknown"

  defp import_status_copy(nil), do: "No linked import yet"
  defp import_status_copy(status), do: String.capitalize(status)

  defp count_copy(nil), do: "—"
  defp count_copy(value), do: to_string(value)

  defp failure_details(job) do
    import_failure = present_text(job.import_error_summary)
    job_failure = present_text(job.last_error)

    [
      maybe_failure_detail("Import audit failure", import_failure),
      maybe_failure_detail(
        "Job execution failure",
        if(job_failure == import_failure, do: nil, else: job_failure)
      )
    ]
    |> Enum.reject(&is_nil/1)
  end

  defp maybe_failure_detail(_title, nil), do: nil
  defp maybe_failure_detail(title, detail), do: {title, detail}

  defp present_text(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      normalized -> normalized
    end
  end

  defp present_text(_value), do: nil
end
