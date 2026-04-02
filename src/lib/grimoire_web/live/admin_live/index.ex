defmodule GrimoireWeb.AdminLive.Index do
  @moduledoc """
  Domain-grouped browser operator console for internal admins.
  """

  use GrimoireWeb, :live_view

  alias Ecto.Changeset
  alias Grimoire.{Catalog, Localization, Operations}

  @recent_job_limit 8
  @snapshot_import_form_defaults %{"from_file" => "", "sets_from_file" => ""}

  @impl true
  def mount(_params, _session, socket) do
    {:ok,
     socket
     |> assign(:page_title, "Admin")
     |> assign_snapshot_import_form()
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
  def handle_event("enqueue_catalog_snapshot_refresh", _params, socket) do
    enqueue_catalog_refresh(socket, :snapshot, [], :snapshot_refresh)
  end

  def handle_event("enqueue_catalog_seed_refresh", _params, socket) do
    enqueue_catalog_refresh(socket, :seed, [], :seed_refresh)
  end

  def handle_event("enqueue_catalog_snapshot_import", %{"snapshot_import" => params}, socket) do
    snapshot_import_params = normalize_snapshot_import_params(params)

    socket
    |> assign(:snapshot_import_params, snapshot_import_params)
    |> enqueue_catalog_refresh(
      :snapshot,
      snapshot_import_opts(snapshot_import_params),
      :snapshot_import
    )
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
              Queue persisted broader-catalog work directly from the browser. Snapshot, local-file snapshot import, and committed-seed refresh all reuse the same operations seam and Oban job history.
            </p>

            <div
              :if={@card_data_error?}
              class="mt-4 rounded-2xl border border-error/30 bg-error/10 p-4 text-sm text-error"
            >
              Catalog refresh status could not be loaded. Retry the page or inspect the server logs before trusting the broader-catalog controls.
            </div>

            <div :if={!@card_data_error?} class="mt-4 space-y-4">
              <div class="rounded-2xl bg-base-200/60 p-4">
                <div class="flex flex-wrap items-center gap-2">
                  <span class={freshness_badge_classes(@catalog_snapshot_freshness.status)}>
                    {catalog_snapshot_freshness_label(@catalog_snapshot_freshness.status)}
                  </span>
                  <span class="text-xs font-medium uppercase tracking-[0.18em] text-base-content/55">
                    Weekly cadence: {Operations.mtg_catalog_snapshot_refresh_cron()}
                  </span>
                </div>
                <p class="mt-3 text-sm leading-6 text-base-content/72">
                  {catalog_snapshot_status_copy(
                    @catalog_snapshot_freshness,
                    @latest_snapshot_attempt,
                    @locale
                  )}
                </p>
                <p
                  :if={@catalog_snapshot_freshness.last_refreshed_at}
                  class="mt-2 text-xs text-base-content/60"
                >
                  Last successful snapshot refresh: {format_datetime(
                    @catalog_snapshot_freshness.last_refreshed_at,
                    @locale
                  )}
                </p>
              </div>

              <div class="grid gap-4 xl:grid-cols-3">
                <section class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-2">
                    <h3 class="text-sm font-semibold text-base-content">Queue snapshot refresh</h3>
                    <p class="text-sm leading-6 text-base-content/70">
                      Uses the cached upstream snapshot path. If the dataset is unchanged, the job records a skipped import instead of pretending new card data arrived.
                    </p>
                    <.button
                      id="catalog-snapshot-refresh-enqueue"
                      phx-click="enqueue_catalog_snapshot_refresh"
                      phx-disable-with="Queueing..."
                    >
                      Queue snapshot refresh
                    </.button>
                  </div>
                </section>

                <section class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-2">
                    <h3 class="text-sm font-semibold text-base-content">
                      Queue local snapshot import
                    </h3>
                    <p class="text-sm leading-6 text-base-content/70">
                      Validate server-local file paths in-browser, then enqueue the same persisted snapshot job. Leave the sets path blank to reuse the committed sets seed.
                    </p>
                  </div>

                  <.form
                    id="catalog-snapshot-import-form"
                    for={%{}}
                    as={:snapshot_import}
                    phx-submit="enqueue_catalog_snapshot_import"
                    class="mt-3 space-y-3"
                  >
                    <.input
                      id="catalog-snapshot-import-from-file"
                      name="snapshot_import[from_file]"
                      label="Cards snapshot file"
                      value={@snapshot_import_params["from_file"]}
                      errors={Map.get(@snapshot_import_errors, :from_file, [])}
                      placeholder="/path/to/default-cards.json.gz"
                    />
                    <.input
                      id="catalog-snapshot-import-sets-from-file"
                      name="snapshot_import[sets_from_file]"
                      label="Sets file (optional)"
                      value={@snapshot_import_params["sets_from_file"]}
                      errors={Map.get(@snapshot_import_errors, :sets_from_file, [])}
                      placeholder="/path/to/sets.json"
                    />
                    <p
                      :if={@snapshot_import_errors != %{}}
                      class="text-xs leading-5 text-error"
                    >
                      Local snapshot import could not be queued. Fix the highlighted file-path errors and try again.
                    </p>
                    <.button
                      id="catalog-snapshot-import-enqueue"
                      phx-disable-with="Queueing..."
                    >
                      Queue local snapshot import
                    </.button>
                  </.form>
                </section>

                <section class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-2">
                    <h3 class="text-sm font-semibold text-base-content">Queue seed refresh</h3>
                    <p class="text-sm leading-6 text-base-content/70">
                      Reimports the committed development seed into the local catalog. Duplicate incomplete seed jobs reuse the existing persisted job instead of stacking more work.
                    </p>
                    <.button
                      id="catalog-seed-refresh-enqueue"
                      phx-click="enqueue_catalog_seed_refresh"
                      phx-disable-with="Queueing..."
                    >
                      Queue seed refresh
                    </.button>
                  </div>
                </section>
              </div>

              <div
                :if={@recent_jobs == []}
                class="rounded-2xl bg-base-200/70 p-4 text-sm text-base-content/72"
              >
                No persisted catalog refresh jobs have been recorded yet.
              </div>

              <div :if={@recent_jobs != []} class="overflow-x-auto">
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
    socket
    |> assign_card_data_state(load_card_data_state())
    |> assign_pricing_state(load_pricing_state())
  end

  defp assign_card_data_state(socket, :error) do
    socket
    |> assign(:card_data_error?, true)
    |> assign(:recent_jobs, [])
    |> assign(:catalog_snapshot_freshness, default_catalog_snapshot_freshness())
    |> assign(:latest_snapshot_attempt, nil)
  end

  defp assign_card_data_state(socket, card_data_state) do
    socket
    |> assign(:card_data_error?, false)
    |> assign(:recent_jobs, card_data_state.recent_jobs)
    |> assign(:catalog_snapshot_freshness, card_data_state.catalog_snapshot_freshness)
    |> assign(:latest_snapshot_attempt, card_data_state.latest_snapshot_attempt)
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

  defp assign_snapshot_import_form(socket) do
    socket
    |> assign(:snapshot_import_params, @snapshot_import_form_defaults)
    |> assign(:snapshot_import_errors, %{})
  end

  defp load_card_data_state do
    recent_jobs = Operations.list_recent_job_summaries(limit: @recent_job_limit)

    %{
      recent_jobs: recent_jobs,
      catalog_snapshot_freshness: Operations.mtg_catalog_snapshot_freshness(),
      latest_snapshot_attempt: Enum.find(recent_jobs, &(&1.source_kind == "snapshot"))
    }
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

  defp enqueue_catalog_refresh(socket, source, opts, action) do
    case Operations.enqueue_mtg_catalog_refresh(source, opts) do
      {:ok, job} ->
        {:noreply,
         socket
         |> maybe_reset_catalog_action_form(action)
         |> put_flash(:info, catalog_refresh_message(job, action))
         |> assign_console_state()}

      {:error, %Changeset{} = changeset} ->
        {:noreply, handle_catalog_refresh_validation_error(socket, action, changeset)}
    end
  rescue
    _error ->
      {:noreply,
       socket
       |> put_flash(:error, catalog_refresh_failure_copy(action))
       |> assign_console_state()}
  end

  defp maybe_reset_catalog_action_form(socket, :snapshot_import),
    do: assign_snapshot_import_form(socket)

  defp maybe_reset_catalog_action_form(socket, _action), do: socket

  defp handle_catalog_refresh_validation_error(socket, :snapshot_import, changeset) do
    socket
    |> assign(:snapshot_import_errors, validation_errors(changeset))
    |> put_flash(:error, "Local snapshot import could not be queued.")
  end

  defp handle_catalog_refresh_validation_error(socket, action, changeset) do
    socket
    |> put_flash(:error, validation_failure_copy(action, changeset))
    |> assign_console_state()
  end

  defp validation_failure_copy(action, changeset) do
    "#{catalog_refresh_failure_copy(action)} #{format_changeset_errors(changeset)}"
  end

  defp validation_errors(changeset) do
    Changeset.traverse_errors(changeset, fn {message, _opts} -> message end)
  end

  defp format_changeset_errors(changeset) do
    changeset
    |> validation_errors()
    |> Enum.map_join(", ", fn {field, messages} -> "#{field} #{Enum.join(messages, ", ")}" end)
  end

  defp normalize_snapshot_import_params(params) do
    %{
      "from_file" => normalize_text_input(params["from_file"]),
      "sets_from_file" => normalize_text_input(params["sets_from_file"])
    }
  end

  defp snapshot_import_opts(params) do
    [from_file: params["from_file"]]
    |> maybe_put_catalog_refresh_opt(:sets_from_file, blank_to_nil(params["sets_from_file"]))
  end

  defp maybe_put_catalog_refresh_opt(opts, _key, nil), do: opts
  defp maybe_put_catalog_refresh_opt(opts, key, value), do: Keyword.put(opts, key, value)

  defp normalize_text_input(value) when is_binary(value), do: String.trim(value)
  defp normalize_text_input(_value), do: ""

  defp blank_to_nil(""), do: nil
  defp blank_to_nil(value), do: value

  defp catalog_refresh_message(job, :snapshot_refresh) do
    if job.conflict? do
      "Snapshot refresh job ##{job.id} is already queued or running."
    else
      "Queued snapshot refresh job ##{job.id}."
    end
  end

  defp catalog_refresh_message(job, :snapshot_import) do
    if job.conflict? do
      "Snapshot refresh job ##{job.id} is already queued or running. Local snapshot file paths were not applied."
    else
      "Queued local snapshot import job ##{job.id}."
    end
  end

  defp catalog_refresh_message(job, :seed_refresh) do
    if job.conflict? do
      "Seed refresh job ##{job.id} is already queued or running."
    else
      "Queued seed refresh job ##{job.id}."
    end
  end

  defp catalog_refresh_failure_copy(:snapshot_refresh),
    do: "Snapshot refresh could not be queued right now."

  defp catalog_refresh_failure_copy(:snapshot_import),
    do: "Local snapshot import could not be queued right now."

  defp catalog_refresh_failure_copy(:seed_refresh),
    do: "Seed refresh could not be queued right now."

  defp default_catalog_snapshot_freshness do
    %{
      status: :missing,
      import_id: nil,
      import_status: nil,
      source_kind: nil,
      last_refreshed_at: nil,
      stale_at: nil,
      stale_after_seconds: nil,
      source_updated_at: nil,
      sets_updated_at: nil,
      oracle_count: nil,
      print_count: nil,
      set_count: nil
    }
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

  defp catalog_snapshot_freshness_label(:fresh), do: "Fresh"
  defp catalog_snapshot_freshness_label(:stale), do: "Stale"
  defp catalog_snapshot_freshness_label(:missing), do: "Missing"
  defp catalog_snapshot_freshness_label(_status), do: "Unknown"

  defp pricing_freshness_label(:fresh), do: "Fresh"
  defp pricing_freshness_label(:stale), do: "Stale"
  defp pricing_freshness_label(:missing), do: "Missing"
  defp pricing_freshness_label(_status), do: "Unknown"

  defp catalog_snapshot_status_copy(%{status: :fresh}, _latest_attempt, _locale) do
    "The broader MTG catalog is inside the weekly snapshot window."
  end

  defp catalog_snapshot_status_copy(
         %{status: :stale, last_refreshed_at: last_refreshed_at},
         _latest_attempt,
         locale
       ) do
    "The broader MTG catalog snapshot is stale. The last successful snapshot refresh finished #{format_datetime(last_refreshed_at, locale)}."
  end

  defp catalog_snapshot_status_copy(%{status: :missing}, nil, _locale) do
    "No successful snapshot refresh has completed yet."
  end

  defp catalog_snapshot_status_copy(%{status: :missing}, latest_attempt, locale) do
    "No successful snapshot refresh has completed yet. The latest snapshot job is #{String.downcase(latest_attempt.state_label)}#{snapshot_attempt_time_copy(latest_attempt, locale)}"
  end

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

  defp snapshot_attempt_time_copy(job, locale) do
    case snapshot_job_activity_at(job) do
      nil -> "."
      activity_at -> " as of #{format_datetime(activity_at, locale)}."
    end
  end

  defp snapshot_job_activity_at(job) do
    job.completed_at || job.discarded_at || job.cancelled_at || job.attempted_at ||
      job.scheduled_at || job.inserted_at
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
