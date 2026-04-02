defmodule GrimoireWeb.AdminLive.Show do
  @moduledoc """
  Detail view for one persisted operator job.
  """

  use GrimoireWeb, :live_view

  require Logger

  alias Grimoire.Operations

  @impl true
  def mount(%{"id" => id}, _session, socket) do
    case Operations.get_refresh_job_summary(id) do
      {:ok, job} ->
        {:ok, assign_job(socket, job)}

      {:error, _reason} ->
        {:ok,
         socket
         |> Phoenix.LiveView.put_flash(:error, "Refresh job not found.")
         |> Phoenix.LiveView.redirect(to: ~p"/admin")}
    end
  end

  @impl true
  def handle_event("retry_refresh_job", %{"id" => job_id}, socket) do
    {:noreply, apply_refresh_job_action(socket, :retry, job_id)}
  end

  def handle_event("cancel_refresh_job", %{"id" => job_id}, socket) do
    {:noreply, apply_refresh_job_action(socket, :cancel, job_id)}
  end

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div id={"admin-job-show-#{@job.id}"} class="mx-auto max-w-5xl space-y-8">
        <.header>
          {@job.operation_label} job ##{@job.id}
          <:subtitle>
            Queue, state, attempts, timestamps, linked audit truth, and safe controls for one persisted refresh job.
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
              Mode
            </p>
            <p class="mt-3 text-2xl font-semibold text-base-content">
              {job_mode_label(@job)}
            </p>
            <p class="mt-2 text-sm text-base-content/70">Domain: {@job.domain_label}</p>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-5 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
              {job_audit_outcome_title(@job)}
            </p>
            <p class="mt-3 text-2xl font-semibold text-base-content">
              {job_audit_outcome_copy(@job)}
            </p>
            <p class="mt-2 text-sm text-base-content/70">
              {job_audit_truth_copy(@job)}
            </p>
          </article>
        </section>

        <section
          id={"admin-job-controls-#{@job.id}"}
          class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
        >
          <div class="space-y-1">
            <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/55">
              Safe controls
            </p>
            <h2 class="text-lg font-semibold text-base-content">Retry or cancel with guardrails</h2>
          </div>
          <p class="mt-3 text-sm leading-6 text-base-content/72">
            Controls fail closed if the persisted job state changed since the page loaded. Buttons only appear when the current state is eligible right now.
          </p>

          <div class="mt-4 flex flex-wrap gap-3">
            <button
              :if={retry_action_available?(@job)}
              id={"admin-job-show-retry-#{@job.id}"}
              type="button"
              class="btn btn-outline"
              phx-click="retry_refresh_job"
              phx-value-id={@job.id}
              data-confirm={refresh_job_action_confirm_copy(:retry, @job)}
            >
              Retry job
            </button>
            <button
              :if={cancel_action_available?(@job)}
              id={"admin-job-show-cancel-#{@job.id}"}
              type="button"
              class="btn btn-outline btn-warning"
              phx-click="cancel_refresh_job"
              phx-value-id={@job.id}
              data-confirm={refresh_job_action_confirm_copy(:cancel, @job)}
            >
              Cancel job
            </button>
          </div>

          <p
            :if={!retry_action_available?(@job) and !cancel_action_available?(@job)}
            class="mt-4 text-sm leading-6 text-base-content/72"
          >
            No safe operator actions are available while this job is {String.downcase(
              @job.state_label
            )}.
          </p>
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

          <%= if pricing_job?(@job) do %>
            <article class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
              <h2 class="text-lg font-semibold text-base-content">Linked pricing refresh</h2>

              <%= if @job.pricing_refresh_id do %>
                <div class="mt-4 space-y-4">
                  <dl class="space-y-3 text-sm">
                    <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                      <dt class="text-base-content/60">Refresh id</dt>
                      <dd class="text-right font-mono text-base-content">
                        {@job.pricing_refresh_id}
                      </dd>
                    </div>
                    <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                      <dt class="text-base-content/60">Status</dt>
                      <dd class="text-right text-base-content">
                        {pricing_refresh_status_copy(@job.pricing_refresh_status)}
                      </dd>
                    </div>
                    <div class="flex items-start justify-between gap-4 border-b border-base-200 pb-3">
                      <dt class="text-base-content/60">Started</dt>
                      <dd class="text-right text-base-content">
                        {format_datetime(@job.pricing_refresh_started_at)}
                      </dd>
                    </div>
                    <div class="flex items-start justify-between gap-4">
                      <dt class="text-base-content/60">Finished</dt>
                      <dd class="text-right text-base-content">
                        {format_datetime(@job.pricing_refresh_finished_at)}
                      </dd>
                    </div>
                  </dl>

                  <div class="grid gap-4 sm:grid-cols-3">
                    <article class="rounded-2xl bg-base-200/60 p-4">
                      <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                        Matched prints
                      </p>
                      <p class="mt-2 text-2xl font-semibold text-base-content">
                        {count_copy(@job.pricing_refresh_matched_print_count)}
                      </p>
                    </article>
                    <article class="rounded-2xl bg-base-200/60 p-4">
                      <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                        Updated prints
                      </p>
                      <p class="mt-2 text-2xl font-semibold text-base-content">
                        {count_copy(@job.pricing_refresh_updated_print_count)}
                      </p>
                    </article>
                    <article class="rounded-2xl bg-base-200/60 p-4">
                      <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                        Missing prints
                      </p>
                      <p class="mt-2 text-2xl font-semibold text-base-content">
                        {count_copy(@job.pricing_refresh_missing_print_count)}
                      </p>
                    </article>
                  </div>

                  <p class="text-xs leading-5 text-base-content/60">
                    Matched, updated, missing, and failure details stay linked to the pricing refresh audit row instead of being inferred from Oban state alone.
                  </p>
                </div>
              <% else %>
                <div class="mt-4 rounded-2xl bg-base-200/70 p-4 text-sm text-base-content/72">
                  No linked pricing refresh row exists yet. That is expected for queued work that has not started yet.
                </div>
              <% end %>
            </article>
          <% else %>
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
          <% end %>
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

  defp assign_job(socket, job) do
    socket
    |> assign(:page_title, "Admin job #{job.id}")
    |> assign(:job, job)
    |> assign(:failure_details, failure_details(job))
  end

  defp apply_refresh_job_action(socket, action, job_id) do
    actor_id = current_scope_user_id(socket) || "unknown"

    case refresh_job_action(action, job_id) do
      {:ok, job} ->
        log_refresh_job_action(:info, actor_id, action, :success, job)

        socket
        |> assign_job(job)
        |> put_flash(:info, refresh_job_action_success_copy(action, job))

      {:error, {:action_not_allowed, ^action, job}} ->
        log_refresh_job_action(:warning, actor_id, action, :denied, job)

        socket
        |> assign_job(job)
        |> put_flash(:error, refresh_job_action_denied_copy(action, job))

      {:error, :not_found} ->
        log_refresh_job_missing(actor_id, action, job_id, :missing)

        socket
        |> put_flash(:error, refresh_job_action_missing_copy(action, job_id))
        |> redirect(to: ~p"/admin")

      {:error, :invalid_job_id} ->
        log_refresh_job_missing(actor_id, action, job_id, :invalid_job_id)

        socket
        |> put_flash(:error, refresh_job_action_missing_copy(action, job_id))
        |> redirect(to: ~p"/admin")
    end
  end

  defp current_scope_user_id(socket) do
    get_in(socket.assigns, [:current_scope, Access.key(:user), Access.key(:id)])
  end

  defp refresh_job_action(:retry, job_id), do: Operations.retry_refresh_job(job_id)
  defp refresh_job_action(:cancel, job_id), do: Operations.cancel_refresh_job(job_id)

  defp refresh_job_action_success_copy(:retry, job) do
    "Retried #{job.operation_label} job ##{job.id}. It is queued again."
  end

  defp refresh_job_action_success_copy(:cancel, job) do
    "Cancelled #{job.operation_label} job ##{job.id} before it started."
  end

  defp refresh_job_action_denied_copy(:retry, job) do
    "Retry is only available for retryable or discarded jobs. #{job.operation_label} job ##{job.id} is currently #{String.downcase(job.state_label)}."
  end

  defp refresh_job_action_denied_copy(:cancel, job) do
    "Cancel is only available for queued or scheduled jobs. #{job.operation_label} job ##{job.id} is currently #{String.downcase(job.state_label)}."
  end

  defp refresh_job_action_missing_copy(:retry, job_id) do
    "Retry could not be completed because refresh job ##{job_id} no longer exists."
  end

  defp refresh_job_action_missing_copy(:cancel, job_id) do
    "Cancel could not be completed because refresh job ##{job_id} no longer exists."
  end

  defp refresh_job_action_confirm_copy(:retry, job) do
    "Retry #{job.operation_label} job ##{job.id}?"
  end

  defp refresh_job_action_confirm_copy(:cancel, job) do
    "Cancel #{job.operation_label} job ##{job.id} before it runs?"
  end

  defp retry_action_available?(job), do: job.state in ["retryable", "discarded"]
  defp cancel_action_available?(job), do: job.state in ["available", "scheduled"]

  defp log_refresh_job_action(level, actor_id, action, outcome, job) do
    Logger.log(
      level,
      "admin refresh job action=#{action} outcome=#{outcome} actor_id=#{actor_id} job_id=#{job.id} operation=#{job.operation} state=#{job.state}"
    )
  end

  defp log_refresh_job_missing(actor_id, action, job_id, outcome) do
    Logger.warning(
      "admin refresh job action=#{action} outcome=#{outcome} actor_id=#{actor_id} job_id=#{job_id}"
    )
  end

  defp pricing_job?(job), do: job.operation == "pricing_refresh"

  defp job_mode_label(%{operation: "pricing_refresh"}), do: "Pricing"
  defp job_mode_label(%{source_kind: "seed"}), do: "Seed"
  defp job_mode_label(%{source_kind: "snapshot"}), do: "Snapshot"
  defp job_mode_label(_job), do: "Unknown"

  defp job_audit_outcome_title(job) do
    if pricing_job?(job), do: "Refresh outcome", else: "Import outcome"
  end

  defp job_audit_outcome_copy(job) do
    if pricing_job?(job) do
      pricing_refresh_status_copy(job.pricing_refresh_status)
    else
      import_status_copy(job.import_status)
    end
  end

  defp job_audit_truth_copy(job) do
    if pricing_job?(job) do
      "Linked pricing refresh rows stay the source of truth for pricing audit details."
    else
      "Linked import rows stay the source of truth for catalog audit details."
    end
  end

  defp format_datetime(nil), do: "—"

  defp format_datetime(%DateTime{} = datetime) do
    Calendar.strftime(datetime, "%Y-%m-%d %H:%M:%SZ")
  end

  defp import_status_copy(nil), do: "No linked import yet"
  defp import_status_copy(status), do: String.capitalize(status)

  defp pricing_refresh_status_copy(nil), do: "No audit row yet"
  defp pricing_refresh_status_copy(status), do: String.capitalize(status)

  defp count_copy(nil), do: "—"
  defp count_copy(value), do: to_string(value)

  defp failure_details(job) do
    {audit_title, audit_failure} = audit_failure_detail(job)
    job_failure = present_text(job.last_error)

    [
      maybe_failure_detail(audit_title, audit_failure),
      maybe_failure_detail(
        "Job execution failure",
        if(job_failure == audit_failure, do: nil, else: job_failure)
      )
    ]
    |> Enum.reject(&is_nil/1)
  end

  defp audit_failure_detail(job) do
    if pricing_job?(job) do
      {"Pricing refresh audit failure", present_text(job.pricing_refresh_error_summary)}
    else
      {"Import audit failure", present_text(job.import_error_summary)}
    end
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
