defmodule GrimoireWeb.AdminLive.Index do
  @moduledoc """
  Domain-grouped browser operator console for internal admins.
  """

  use GrimoireWeb, :live_view

  require Logger

  alias Ecto.Changeset
  alias Grimoire.Accounts
  alias Grimoire.Accounts.Scope
  alias Grimoire.{Analytics, Catalog, Instrumentation, Localization, Operations}
  alias Grimoire.Operations.JobSummary
  alias Grimoire.Recognition.Retention

  @recent_job_limit 8
  @recent_signal_evaluation_limit 8
  @recent_retained_artifact_limit 8
  @refresh_health_failure_limit 2
  @catalog_signal_load_timeout_ms 250
  @usage_summary_window_days 7
  @usage_recent_activity_limit 8
  @snapshot_import_form_defaults %{"from_file" => "", "sets_from_file" => ""}
  @product_access_lookup_form_defaults %{"email" => ""}

  @impl true
  def mount(_params, _session, socket) do
    {:ok,
     socket
     |> assign(:page_title, "Admin")
     |> assign_snapshot_import_form()
     |> assign_product_access_state()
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

  def handle_event("product_access_lookup", %{"product_access_lookup" => params}, socket) do
    lookup_changeset = product_access_lookup_changeset(params, :validate)
    email = Ecto.Changeset.get_field(lookup_changeset, :email)

    with {:ok, socket, _admin_user} <- ensure_product_access_admin(socket, :lookup),
         :ok <- if(lookup_changeset.valid?, do: :ok, else: {:invalid, lookup_changeset}),
         %Accounts.User{} = user <- Accounts.get_user_by_email(email) do
      {:noreply,
       socket
       |> assign_product_access_lookup_form(
         product_access_lookup_changeset(%{"email" => user.email})
       )
       |> assign_product_access_subject(user)
       |> put_flash(:info, "Loaded product access for #{user.email}.")}
    else
      {:error, socket} ->
        {:noreply, socket}

      {:invalid, lookup_changeset} ->
        {:noreply,
         socket
         |> assign_product_access_lookup_form(lookup_changeset)
         |> clear_product_access_subject()
         |> put_flash(:error, "Enter a valid user email to inspect product access.")}

      nil ->
        {:noreply,
         socket
         |> assign_product_access_lookup_form(lookup_changeset)
         |> clear_product_access_subject()
         |> put_flash(:error, "No user was found for #{email}.")}
    end
  end

  def handle_event("product_access_update", %{"product_access" => params}, socket) do
    with {:ok, socket, admin_user} <- ensure_product_access_admin(socket, :update),
         {:ok, target_user} <- fetch_product_access_target(params["user_id"]) do
      handle_product_access_update_result(
        socket,
        admin_user,
        target_user,
        Accounts.update_user_product_access(target_user, params)
      )
    else
      {:error, socket} ->
        {:noreply, socket}

      :missing_target ->
        {:noreply,
         socket
         |> clear_product_access_subject()
         |> put_flash(:error, "Load a user before saving product access changes.")}
    end
  end

  def handle_event(
        "validate_recognition_retention_policy",
        %{"recognition_retention_policy" => params},
        socket
      ) do
    {:noreply,
     socket
     |> assign_recognition_retention_form(
       recognition_retention_policy_changeset(params, :validate)
     )}
  end

  def handle_event(
        "update_recognition_retention_policy",
        %{"recognition_retention_policy" => params},
        socket
      ) do
    retention_params = normalize_recognition_retention_params(params)
    actor_id = current_scope_user_id(socket) || "anonymous"

    case load_current_admin(socket) do
      {:ok, %Accounts.User{} = _admin_user} ->
        case update_recognition_retention_policy(retention_params) do
          {:ok, policy} ->
            log_recognition_retention_policy_update(:info, actor_id, :success, policy.mode)

            {:noreply,
             socket
             |> put_flash(
               :info,
               recognition_retention_policy_updated_copy(policy.mode)
             )
             |> assign_console_state()}

          {:error, %Changeset{} = changeset} ->
            attempted_mode = Changeset.get_field(changeset, :mode) || retention_params["mode"]

            log_recognition_retention_policy_update(:warning, actor_id, :failed, attempted_mode)

            {:noreply,
             socket
             |> assign_recognition_retention_form(Map.put(changeset, :action, :validate))
             |> put_flash(
               :error,
               "Recognition retention policy could not be updated. Fix the highlighted field and try again."
             )}
        end

      {:error, reason} ->
        log_recognition_retention_policy_denied(actor_id, reason)

        {:noreply,
         socket
         |> put_flash(:error, recognition_retention_policy_denied_copy(reason))
         |> redirect(to: recognition_retention_policy_denied_path(reason))}
    end
  end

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
            id="admin-section-refresh-health"
            class="rounded-3xl border border-secondary/20 bg-base-100 p-6 shadow-sm xl:col-span-2"
          >
            <div class="space-y-1">
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-secondary/80">
                Refresh health
              </p>
              <h2 class="text-xl font-semibold text-base-content">Cross-domain summaries</h2>
            </div>
            <p class="mt-3 text-sm leading-6 text-base-content/72">
              One bounded operator summary for snapshot catalog work and pricing refresh work. Latest successful refreshes, open failures, and live queue state stay grouped by domain instead of making operators infer health from separate tables.
            </p>

            <div
              :if={@refresh_health_error?}
              class="mt-4 rounded-2xl border border-error/30 bg-error/10 p-4 text-sm text-error"
            >
              Cross-domain refresh health could not be loaded. Retry the page or inspect the server logs before trusting refresh status.
            </div>

            <div :if={!@refresh_health_error?} class="mt-4 grid gap-4 xl:grid-cols-2">
              <article
                :for={summary <- @refresh_health_summaries}
                id={"admin-refresh-health-card-#{summary.domain}"}
                class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm"
              >
                <div class="flex flex-col gap-3 lg:flex-row lg:items-start lg:justify-between">
                  <div class="space-y-1">
                    <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                      {summary.domain_label}
                    </p>
                    <h3 class="text-lg font-semibold text-base-content">{summary.refresh_label}</h3>
                  </div>
                  <span class={freshness_badge_classes(summary.freshness_status)}>
                    {refresh_health_freshness_label(summary.freshness_status)}
                  </span>
                </div>

                <dl class="mt-4 grid gap-3 lg:grid-cols-3">
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                      Latest success
                    </dt>
                    <dd class="mt-2 text-sm leading-6 text-base-content/80">
                      {refresh_health_success_copy(summary, @locale)}
                    </dd>
                  </div>
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                      Open failures
                    </dt>
                    <dd class="mt-2 text-sm leading-6 text-base-content/80">
                      {refresh_health_failure_copy(summary)}
                    </dd>
                  </div>
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                      Queue state
                    </dt>
                    <dd class="mt-2 text-sm leading-6 text-base-content/80">
                      {refresh_health_queue_copy(summary.queue_state)}
                    </dd>
                  </div>
                </dl>

                <ul
                  :if={summary.open_failures != []}
                  class="mt-4 space-y-2 text-sm leading-6 text-base-content/74"
                >
                  <li
                    :for={failure <- summary.open_failures}
                    id={"admin-refresh-health-failure-#{summary.domain}-#{failure.id}"}
                    class="rounded-2xl bg-base-200/45 p-3"
                  >
                    <div class="flex flex-wrap items-center gap-2">
                      <span class={state_badge_classes(failure.state)}>{failure.state_label}</span>
                      <span class="font-medium text-base-content">{failure.operation_label}</span>
                      <span class="text-xs text-base-content/60">Job #{failure.id}</span>
                    </div>
                    <p class="mt-2 text-xs leading-5 text-base-content/70">
                      {refresh_health_failure_detail_copy(failure, @locale)}
                    </p>
                  </li>
                  <li
                    :if={summary.open_failure_count > Enum.count(summary.open_failures)}
                    class="text-xs text-base-content/60"
                  >
                    + {summary.open_failure_count - Enum.count(summary.open_failures)} more open {failure_word(
                      summary.open_failure_count - Enum.count(summary.open_failures)
                    )} not shown.
                  </li>
                </ul>
              </article>
            </div>
          </article>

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
                      <th class="text-right">Actions</th>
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
                      <td class="text-right">
                        <div class="flex flex-wrap justify-end gap-2">
                          <.link navigate={~p"/admin/jobs/#{job.id}"} class="btn btn-sm btn-outline">
                            Inspect job
                          </.link>
                          <button
                            :if={retry_action_available?(job)}
                            id={"admin-refresh-job-retry-#{job.id}"}
                            type="button"
                            class="btn btn-sm btn-outline"
                            phx-click="retry_refresh_job"
                            phx-value-id={job.id}
                            data-confirm={refresh_job_action_confirm_copy(:retry, job)}
                          >
                            Retry job
                          </button>
                          <button
                            :if={cancel_action_available?(job)}
                            id={"admin-refresh-job-cancel-#{job.id}"}
                            type="button"
                            class="btn btn-sm btn-outline btn-warning"
                            phx-click="cancel_refresh_job"
                            phx-value-id={job.id}
                            data-confirm={refresh_job_action_confirm_copy(:cancel, job)}
                          >
                            Cancel job
                          </button>
                        </div>
                      </td>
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

              <section
                id="admin-card-data-smart-signals"
                class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm"
              >
                <div class="space-y-1">
                  <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                    Smart signals
                  </p>
                  <h3 class="text-lg font-semibold text-base-content">Recent bounded evidence</h3>
                </div>
                <p class="mt-2 text-sm leading-6 text-base-content/70">
                  Renders persisted daily smart-signal evaluations only. `/admin` never evaluates Scryfall signals on mount, and the weekly snapshot plus daily pricing cadences remain the safety net.
                </p>

                <div
                  :if={@catalog_signal_degraded?}
                  id="admin-card-data-smart-signals-degraded-state"
                  class="mt-4 rounded-2xl border border-warning/30 bg-warning/10 p-4 text-sm text-warning"
                >
                  Smart-signal evidence could not be loaded. Do not trust this subsection until the seam recovers. Snapshot controls and refresh-job history remain usable.
                </div>

                <div :if={!@catalog_signal_degraded?} class="mt-4 space-y-4">
                  <div class="rounded-2xl bg-base-200/60 p-4">
                    <div class="flex flex-wrap items-center gap-2">
                      <span class="badge badge-secondary badge-outline">
                        Daily cadence: {Operations.mtg_catalog_signal_cron()}
                      </span>
                      <span class="text-xs font-medium uppercase tracking-[0.18em] text-base-content/55">
                        Existing snapshot path only
                      </span>
                    </div>
                    <p class="mt-3 text-sm leading-6 text-base-content/72">
                      Conservative Scryfall-first evaluations can queue, reuse, skip, or fail closed against the existing snapshot-refresh seam, and this console only renders the newest persisted evidence rows.
                    </p>
                  </div>

                  <div
                    :if={@recent_catalog_signal_evaluations == []}
                    id="admin-card-data-smart-signals-empty-state"
                    class="rounded-2xl bg-base-200/70 p-4 text-sm leading-6 text-base-content/72"
                  >
                    No smart-signal evaluations have been recorded yet. The daily worker and weekly snapshot cadence remain the current safety net.
                  </div>

                  <ul :if={@recent_catalog_signal_evaluations != []} class="space-y-3">
                    <li
                      :for={evaluation <- @recent_catalog_signal_evaluations}
                      id={"admin-card-data-smart-signal-#{evaluation.id}"}
                      class="rounded-2xl bg-base-200/50 p-4"
                    >
                      <div class="flex flex-col gap-3 lg:flex-row lg:items-start lg:justify-between">
                        <div class="space-y-2">
                          <div class="flex flex-wrap items-center gap-2">
                            <span
                              id={"admin-card-data-smart-signal-decision-#{evaluation.id}"}
                              class={catalog_signal_decision_badge_classes(evaluation.decision)}
                            >
                              {catalog_signal_decision_label(evaluation.decision)}
                            </span>
                            <span class="text-xs font-medium uppercase tracking-[0.18em] text-base-content/55">
                              {catalog_signal_signal_keys_copy(evaluation)}
                            </span>
                          </div>
                          <p class="text-sm leading-6 text-base-content/78">
                            {evaluation.reason_summary}
                          </p>
                        </div>
                        <p class="text-xs text-base-content/60">
                          {catalog_signal_evaluated_at_copy(evaluation, @locale)}
                        </p>
                      </div>

                      <dl class="mt-4 grid gap-3 lg:grid-cols-2">
                        <div class="rounded-2xl bg-base-100/80 p-3">
                          <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                            Observed default_cards
                          </dt>
                          <dd class="mt-2 text-sm leading-6 text-base-content/78">
                            {catalog_signal_observed_bulk_copy(evaluation, @locale)}
                          </dd>
                        </div>
                        <div class="rounded-2xl bg-base-100/80 p-3">
                          <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                            Observed released sets
                          </dt>
                          <dd class="mt-2 text-sm leading-6 text-base-content/78">
                            {catalog_signal_observed_sets_copy(evaluation, @locale)}
                          </dd>
                        </div>
                      </dl>

                      <div class="mt-4 flex flex-wrap items-center gap-3">
                        <p class="text-sm leading-6 text-base-content/72">
                          {catalog_signal_linked_job_copy(evaluation, @locale)}
                        </p>
                        <.link
                          :if={catalog_signal_linked_job_id(evaluation)}
                          navigate={~p"/admin/jobs/#{catalog_signal_linked_job_id(evaluation)}"}
                          class="btn btn-sm btn-outline"
                        >
                          Inspect linked job
                        </.link>
                      </div>
                    </li>
                  </ul>
                </div>
              </section>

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
                      <th class="text-right">Actions</th>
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
                        <div class="flex flex-wrap justify-end gap-2">
                          <.link navigate={~p"/admin/jobs/#{job.id}"} class="btn btn-sm btn-outline">
                            Inspect job
                          </.link>
                          <button
                            :if={retry_action_available?(job)}
                            id={"admin-refresh-job-retry-#{job.id}"}
                            type="button"
                            class="btn btn-sm btn-outline"
                            phx-click="retry_refresh_job"
                            phx-value-id={job.id}
                            data-confirm={refresh_job_action_confirm_copy(:retry, job)}
                          >
                            Retry job
                          </button>
                          <button
                            :if={cancel_action_available?(job)}
                            id={"admin-refresh-job-cancel-#{job.id}"}
                            type="button"
                            class="btn btn-sm btn-outline btn-warning"
                            phx-click="cancel_refresh_job"
                            phx-value-id={job.id}
                            data-confirm={refresh_job_action_confirm_copy(:cancel, job)}
                          >
                            Cancel job
                          </button>
                        </div>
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
              Look up a user by email to inspect their persisted tier, derived capabilities, and internal admin state, then apply today&#39;s free-versus-premium and admin updates from the browser.
            </p>

            <div class="mt-4 grid gap-4 xl:grid-cols-[minmax(0,18rem)_minmax(0,1fr)]">
              <section class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
                <div class="space-y-2">
                  <h3 class="text-sm font-semibold text-base-content">Lookup user</h3>
                  <p class="text-sm leading-6 text-base-content/70">
                    Search by canonical email. The lookup normalizes whitespace and casing before loading the account.
                  </p>
                </div>

                <.form
                  id="product-access-lookup-form"
                  for={@product_access_lookup_form}
                  phx-submit="product_access_lookup"
                  class="mt-3 space-y-3"
                >
                  <.input
                    field={@product_access_lookup_form[:email]}
                    id="product-access-lookup-email"
                    type="email"
                    label="User email"
                    autocomplete="off"
                  />
                  <.button
                    id="product-access-lookup-submit"
                    phx-disable-with="Loading..."
                  >
                    Load product access
                  </.button>
                </.form>
              </section>

              <section class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
                <div
                  :if={is_nil(@product_access_subject)}
                  id="product-access-empty-state"
                  class="rounded-2xl bg-base-200/70 p-4 text-sm leading-6 text-base-content/72"
                >
                  Load a user to inspect their current tier, capabilities, and internal admin state.
                </div>

                <div
                  :if={@product_access_subject}
                  id={"product-access-user-#{@product_access_subject.id}"}
                  class="space-y-4"
                >
                  <div class="flex flex-col gap-3 lg:flex-row lg:items-start lg:justify-between">
                    <div class="space-y-1">
                      <h3 class="text-sm font-semibold text-base-content">
                        {@product_access_subject.email}
                      </h3>
                      <p class="text-xs leading-5 text-base-content/62">
                        Current browser-managed access. Billing-backed tiers, plan history, and self-service checkout remain out of scope for this slice.
                      </p>
                    </div>

                    <div class="flex flex-wrap gap-2">
                      <span class={product_tier_badge_classes(@product_access_subject.product_tier)}>
                        {product_tier_label(@product_access_subject.product_tier)}
                      </span>
                      <span class={admin_state_badge_classes(@product_access_subject.is_admin)}>
                        {admin_state_label(@product_access_subject.is_admin)}
                      </span>
                    </div>
                  </div>

                  <dl class="grid gap-3 sm:grid-cols-3">
                    <div class="rounded-2xl bg-base-200/60 p-3">
                      <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">Tier</dt>
                      <dd class="mt-2 text-sm font-medium text-base-content">
                        {product_tier_label(@product_access_subject.product_tier)}
                      </dd>
                    </div>
                    <div class="rounded-2xl bg-base-200/60 p-3">
                      <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                        Capabilities
                      </dt>
                      <dd class="mt-2 text-sm font-medium text-base-content">
                        {product_capabilities_copy(@product_access_subject)}
                      </dd>
                    </div>
                    <div class="rounded-2xl bg-base-200/60 p-3">
                      <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                        Internal admin
                      </dt>
                      <dd class="mt-2 text-sm font-medium text-base-content">
                        {admin_state_copy(@product_access_subject.is_admin)}
                      </dd>
                    </div>
                  </dl>

                  <.form
                    id="product-access-update-form"
                    for={@product_access_form}
                    phx-submit="product_access_update"
                    class="space-y-3"
                  >
                    <input
                      type="hidden"
                      name="product_access[user_id]"
                      value={@product_access_subject.id}
                    />
                    <div class="grid gap-4 lg:grid-cols-2">
                      <.input
                        field={@product_access_form[:product_tier]}
                        id="product-access-tier"
                        type="select"
                        label="Product tier"
                        options={product_tier_options()}
                      />
                      <.input
                        field={@product_access_form[:is_admin]}
                        id="product-access-admin-state"
                        type="select"
                        label="Internal admin"
                        options={admin_state_options()}
                      />
                    </div>
                    <p class="text-xs leading-5 text-base-content/65">
                      Today&#39;s browser workflow manages the persisted free-versus-premium split plus internal admin access. CLI tasks remain a recovery surface while billing-backed plans stay intentionally out of scope.
                    </p>
                    <.button id="product-access-save" phx-disable-with="Saving...">
                      Save product access
                    </.button>
                  </.form>
                </div>
              </section>
            </div>
          </article>

          <article
            id="admin-section-recognition-retention"
            class="rounded-3xl border border-accent/20 bg-base-100 p-6 shadow-sm xl:col-span-2"
          >
            <div class="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
              <div class="space-y-1">
                <p class="text-xs font-semibold uppercase tracking-[0.2em] text-accent/80">
                  Recognition retention
                </p>
                <h2 class="text-xl font-semibold text-base-content">
                  Ephemeral default with a bounded 24-hour exception
                </h2>
              </div>

              <span
                id="admin-recognition-retention-policy-badge"
                class={
                  recognition_retention_policy_badge_classes(
                    @recognition_retention_policy,
                    @recognition_retention_degraded?
                  )
                }
              >
                {recognition_retention_policy_badge_label(
                  @recognition_retention_policy,
                  @recognition_retention_degraded?
                )}
              </span>
            </div>

            <p class="mt-3 text-sm leading-6 text-base-content/72">
              {recognition_retention_intro_copy(
                @recognition_retention_policy,
                @recognition_retention_degraded?
              )}
            </p>

            <div
              :if={@recognition_retention_degraded?}
              id="admin-recognition-retention-degraded-state"
              class="mt-4 rounded-2xl border border-warning/30 bg-warning/10 p-4 text-sm text-warning"
            >
              Recognition retention status could not be loaded. This section fails closed to the ephemeral default until the retention seam recovers. Retry the page and inspect the server logs before trusting or changing this policy.
            </div>

            <div :if={!@recognition_retention_degraded?} class="mt-4 space-y-4">
              <section class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
                <div class="grid gap-4 xl:grid-cols-[minmax(0,1fr)_minmax(0,18rem)]">
                  <div class="space-y-2">
                    <h3 class="text-sm font-semibold text-base-content">Operator policy</h3>
                    <p class="text-sm leading-6 text-base-content/70">
                      {recognition_retention_policy_copy(@recognition_retention_policy)}
                    </p>
                    <p class="text-xs leading-5 text-base-content/60">
                      /admin exposes metadata-only inspectability. Operators can review uploader, file metadata, outcome summaries, and purge status here, but the console never previews or downloads retained image bytes.
                    </p>
                  </div>

                  <.form
                    id="recognition-retention-policy-form"
                    for={@recognition_retention_form}
                    phx-change="validate_recognition_retention_policy"
                    phx-submit="update_recognition_retention_policy"
                    class="space-y-3"
                  >
                    <.input
                      field={@recognition_retention_form[:mode]}
                      id="recognition-retention-policy-mode"
                      type="select"
                      label="Retention mode"
                      options={recognition_retention_policy_options()}
                    />
                    <p class="text-xs leading-5 text-base-content/65">
                      Keep recognition ephemeral by default unless operators need a temporary 24-hour exception for investigation.
                    </p>
                    <.button id="recognition-retention-policy-save" phx-disable-with="Saving...">
                      Save retention policy
                    </.button>
                  </.form>
                </div>
              </section>

              <section class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
                <div class="space-y-1">
                  <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                    Recent retained artifacts
                  </p>
                  <h3 class="text-lg font-semibold text-base-content">
                    Metadata-only inspectability
                  </h3>
                </div>
                <p class="mt-2 text-sm leading-6 text-base-content/70">
                  Rows stay recent and bounded so /admin remains an operator console, not a retained-artifact browser.
                </p>

                <div
                  :if={@recent_retained_artifacts == []}
                  id="admin-retained-artifacts-empty-state"
                  class="mt-4 rounded-2xl bg-base-200/70 p-4 text-sm leading-6 text-base-content/72"
                >
                  {recognition_retained_artifacts_empty_copy(@recognition_retention_policy)}
                </div>

                <div :if={@recent_retained_artifacts != []} class="mt-4 overflow-x-auto">
                  <table class="table table-zebra">
                    <thead>
                      <tr>
                        <th>Uploader</th>
                        <th>File</th>
                        <th>Status</th>
                        <th>Lifecycle</th>
                        <th>Outcome</th>
                        <th>Purge status</th>
                      </tr>
                    </thead>
                    <tbody>
                      <tr
                        :for={artifact <- @recent_retained_artifacts}
                        id={"admin-retained-artifact-#{artifact.id}"}
                      >
                        <td>
                          <div class="font-medium text-base-content">
                            {recognition_retained_artifact_uploader_copy(artifact)}
                          </div>
                        </td>
                        <td>
                          <div class="font-medium text-base-content">
                            {recognition_retained_artifact_filename_copy(artifact)}
                          </div>
                          <div class="text-xs text-base-content/60">
                            {recognition_retained_artifact_file_copy(artifact)}
                          </div>
                        </td>
                        <td>
                          <span
                            id={"admin-retained-artifact-status-#{artifact.id}"}
                            class={recognition_retained_artifact_status_badge_classes(artifact)}
                          >
                            {recognition_retained_artifact_status_label(artifact)}
                          </span>
                        </td>
                        <td>
                          <dl class="space-y-1 text-xs leading-5 text-base-content/70">
                            <div>
                              <dt class="font-medium text-base-content/80">Retained</dt>
                              <dd>
                                {recognition_retained_artifact_timestamp_copy(
                                  artifact.retained_at,
                                  @locale
                                )}
                              </dd>
                            </div>
                            <div>
                              <dt class="font-medium text-base-content/80">Expires</dt>
                              <dd>
                                {recognition_retained_artifact_timestamp_copy(
                                  artifact.expires_at,
                                  @locale
                                )}
                              </dd>
                            </div>
                            <div>
                              <dt class="font-medium text-base-content/80">Purged</dt>
                              <dd>
                                {recognition_retained_artifact_timestamp_copy(
                                  artifact.purged_at,
                                  @locale
                                )}
                              </dd>
                            </div>
                          </dl>
                        </td>
                        <td class="text-sm leading-6 text-base-content/72">
                          {recognition_retained_artifact_outcome_copy(artifact)}
                        </td>
                        <td class="text-sm leading-6 text-base-content/72">
                          {recognition_retained_artifact_purge_copy(artifact)}
                        </td>
                      </tr>
                    </tbody>
                  </table>
                </div>
              </section>
            </div>
          </article>

          <article
            id="admin-section-usage"
            class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm xl:col-span-2"
          >
            <div class="space-y-1">
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/55">
                Usage
              </p>
              <h2 class="text-xl font-semibold text-base-content">Operator visibility</h2>
            </div>
            <p class="mt-3 text-sm leading-6 text-base-content/72">
              Reuses persisted product events and analytics snapshot rows so operators can see which collection-maintenance and premium-analytics surfaces are actually getting exercised.
            </p>

            <div
              :if={@usage_degraded?}
              id="admin-usage-degraded-state"
              class="mt-4 rounded-2xl border border-warning/30 bg-warning/10 p-4 text-sm text-warning"
            >
              {usage_degraded_copy(@usage_error_sources)}
            </div>

            <div class="mt-4 grid gap-4 xl:grid-cols-3">
              <article
                id="admin-usage-card-product-events"
                class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm"
              >
                <div class="flex flex-wrap items-center justify-between gap-2">
                  <div>
                    <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                      Product events
                    </p>
                    <h3 class="text-lg font-semibold text-base-content">Collection interactions</h3>
                  </div>
                  <span class={usage_status_badge_classes(@product_events_usage.status)}>
                    {usage_status_label(@product_events_usage.status)}
                  </span>
                </div>

                <dl class="mt-4 grid gap-3 sm:grid-cols-3">
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                      Recent window
                    </dt>
                    <dd class="mt-2 text-sm font-medium text-base-content">
                      {usage_count_copy(@product_events_usage, :total_count)}
                    </dd>
                  </div>
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">Users</dt>
                    <dd class="mt-2 text-sm font-medium text-base-content">
                      {usage_count_copy(@product_events_usage, :active_user_count)}
                    </dd>
                  </div>
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                      Latest activity
                    </dt>
                    <dd class="mt-2 text-sm font-medium text-base-content">
                      {usage_last_seen_copy(@product_events_usage, @locale)}
                    </dd>
                  </div>
                </dl>

                <p class="mt-4 text-sm leading-6 text-base-content/72">
                  {product_events_usage_copy(@product_events_usage)}
                </p>
              </article>

              <article
                id="admin-usage-card-analytics-snapshots"
                class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm"
              >
                <div class="flex flex-wrap items-center justify-between gap-2">
                  <div>
                    <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                      Analytics snapshots
                    </p>
                    <h3 class="text-lg font-semibold text-base-content">Daily value rows</h3>
                  </div>
                  <span class={usage_status_badge_classes(@analytics_snapshots_usage.status)}>
                    {usage_status_label(@analytics_snapshots_usage.status)}
                  </span>
                </div>

                <dl class="mt-4 grid gap-3 sm:grid-cols-3">
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                      Recent window
                    </dt>
                    <dd class="mt-2 text-sm font-medium text-base-content">
                      {usage_count_copy(@analytics_snapshots_usage, :total_count)}
                    </dd>
                  </div>
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">Users</dt>
                    <dd class="mt-2 text-sm font-medium text-base-content">
                      {usage_count_copy(@analytics_snapshots_usage, :active_user_count)}
                    </dd>
                  </div>
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                      Latest activity
                    </dt>
                    <dd class="mt-2 text-sm font-medium text-base-content">
                      {usage_last_seen_copy(@analytics_snapshots_usage, @locale)}
                    </dd>
                  </div>
                </dl>

                <p class="mt-4 text-sm leading-6 text-base-content/72">
                  {analytics_snapshots_usage_copy(@analytics_snapshots_usage)}
                </p>
              </article>

              <article
                id="admin-usage-card-recognition"
                class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm"
              >
                <div class="flex flex-wrap items-center justify-between gap-2">
                  <div>
                    <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                      Recognition
                    </p>
                    <h3 class="text-lg font-semibold text-base-content">Attempt visibility</h3>
                  </div>
                  <span class={usage_status_badge_classes(@recognition_usage.status)}>
                    {usage_status_label(@recognition_usage.status)}
                  </span>
                </div>

                <dl class="mt-4 grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                      Attempts
                    </dt>
                    <dd class="mt-2 text-sm font-medium text-base-content">
                      {usage_count_copy(@recognition_usage, :attempt_count)}
                    </dd>
                  </div>
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">Matches</dt>
                    <dd class="mt-2 text-sm font-medium text-base-content">
                      {usage_count_copy(@recognition_usage, :match_count)}
                    </dd>
                  </div>
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">Failures</dt>
                    <dd class="mt-2 text-sm font-medium text-base-content">
                      {usage_count_copy(@recognition_usage, :failure_count)}
                    </dd>
                  </div>
                  <div class="rounded-2xl bg-base-200/60 p-3">
                    <dt class="text-xs uppercase tracking-[0.18em] text-base-content/55">
                      Latest attempt
                    </dt>
                    <dd class="mt-2 text-sm font-medium text-base-content">
                      {usage_last_seen_copy(@recognition_usage, @locale)}
                    </dd>
                  </div>
                </dl>

                <p class="mt-4 text-sm leading-6 text-base-content/72">
                  {recognition_usage_copy(@recognition_usage)}
                </p>

                <div
                  id="admin-recognition-latest-failure"
                  class="mt-4 rounded-2xl bg-base-200/60 p-3 text-sm leading-6 text-base-content/78"
                >
                  <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                    Latest failure
                  </p>
                  <p class="mt-2">{recognition_latest_failure_copy(@recognition_usage, @locale)}</p>
                </div>
              </article>
            </div>

            <section class="mt-4 rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
              <div class="space-y-1">
                <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/55">
                  Recent activity
                </p>
                <h3 class="text-lg font-semibold text-base-content">Bounded activity feed</h3>
              </div>
              <p class="mt-2 text-sm leading-6 text-base-content/70">
                Shows the newest persisted product events and analytics snapshot refreshes without inventing a second admin-only event stream.
              </p>

              <div
                :if={@recent_usage_activity == []}
                id="admin-usage-activity-empty"
                class="mt-4 rounded-2xl bg-base-200/70 p-4 text-sm leading-6 text-base-content/72"
              >
                No product events or analytics snapshots have been recorded yet.
              </div>

              <ul :if={@recent_usage_activity != []} class="mt-4 space-y-3">
                <li
                  :for={activity <- @recent_usage_activity}
                  id={usage_activity_id(activity)}
                  class="rounded-2xl bg-base-200/50 p-4"
                >
                  <div class="flex flex-col gap-2 lg:flex-row lg:items-start lg:justify-between">
                    <div class="space-y-2">
                      <div class="flex flex-wrap items-center gap-2">
                        <span class={usage_activity_badge_classes(activity.source)}>
                          {usage_activity_source_label(activity.source)}
                        </span>
                        <span class="font-medium text-base-content">
                          {usage_activity_title(activity)}
                        </span>
                      </div>
                      <p class="text-sm leading-6 text-base-content/72">
                        {usage_activity_detail(activity, @locale)}
                      </p>
                    </div>
                    <p class="text-xs text-base-content/60">
                      {format_datetime(activity.occurred_at, @locale)}
                    </p>
                  </div>
                </li>
              </ul>
            </section>
          </article>
        </section>
      </div>
    </Layouts.app>
    """
  end

  defp assign_console_state(socket) do
    socket
    |> assign_refresh_health_state(load_refresh_health_state())
    |> assign_card_data_state(load_card_data_state())
    |> assign_pricing_state(load_pricing_state())
    |> assign_recognition_retention_state(load_recognition_retention_state())
    |> assign_usage_state(load_usage_state())
  end

  defp assign_refresh_health_state(socket, :error) do
    socket
    |> assign(:refresh_health_error?, true)
    |> assign(:refresh_health_summaries, [])
  end

  defp assign_refresh_health_state(socket, refresh_health_summaries) do
    socket
    |> assign(:refresh_health_error?, false)
    |> assign(:refresh_health_summaries, refresh_health_summaries)
  end

  defp assign_card_data_state(socket, :error) do
    socket
    |> assign(:card_data_error?, true)
    |> assign(:recent_jobs, [])
    |> assign(:catalog_snapshot_freshness, default_catalog_snapshot_freshness())
    |> assign(:latest_snapshot_attempt, nil)
    |> assign(:catalog_signal_degraded?, true)
    |> assign(:recent_catalog_signal_evaluations, [])
  end

  defp assign_card_data_state(socket, card_data_state) do
    socket
    |> assign(:card_data_error?, false)
    |> assign(:recent_jobs, card_data_state.recent_jobs)
    |> assign(:catalog_snapshot_freshness, card_data_state.catalog_snapshot_freshness)
    |> assign(:latest_snapshot_attempt, card_data_state.latest_snapshot_attempt)
    |> assign(:catalog_signal_degraded?, card_data_state.catalog_signal_state.degraded?)
    |> assign(
      :recent_catalog_signal_evaluations,
      card_data_state.catalog_signal_state.recent_evaluations
    )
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

  defp assign_recognition_retention_state(socket, retention_state) do
    socket
    |> assign(:recognition_retention_policy, retention_state.policy_summary)
    |> assign(:recognition_retention_degraded?, retention_state.degraded?)
    |> assign(
      :recognition_retention_form,
      to_form(retention_state.policy_changeset, as: :recognition_retention_policy)
    )
    |> assign(:recent_retained_artifacts, retention_state.recent_artifacts)
  end

  defp assign_usage_state(socket, usage_state) do
    socket
    |> assign(:product_events_usage, usage_state.product_events)
    |> assign(:recognition_usage, usage_state.recognition)
    |> assign(:analytics_snapshots_usage, usage_state.analytics_snapshots)
    |> assign(:recent_usage_activity, usage_state.recent_activity)
    |> assign(:usage_degraded?, usage_state.degraded?)
    |> assign(:usage_error_sources, usage_state.error_sources)
  end

  defp assign_snapshot_import_form(socket) do
    socket
    |> assign(:snapshot_import_params, @snapshot_import_form_defaults)
    |> assign(:snapshot_import_errors, %{})
  end

  defp assign_product_access_state(socket) do
    socket
    |> assign_product_access_lookup_form()
    |> clear_product_access_subject()
  end

  defp assign_product_access_lookup_form(
         socket,
         changeset \\ product_access_lookup_changeset(@product_access_lookup_form_defaults)
       ) do
    assign(socket, :product_access_lookup_form, to_form(changeset, as: :product_access_lookup))
  end

  defp assign_product_access_subject(socket, %Accounts.User{} = user, changeset \\ nil) do
    changeset = changeset || Accounts.change_user_product_access(user)

    socket
    |> assign(:product_access_subject, user)
    |> assign(:product_access_form, to_form(changeset, as: :product_access))
  end

  defp clear_product_access_subject(socket) do
    socket
    |> assign(:product_access_subject, nil)
    |> assign(:product_access_form, nil)
  end

  defp product_access_lookup_changeset(attrs, action \\ nil) do
    changeset =
      {%{}, %{email: :string}}
      |> Changeset.cast(attrs, [:email])
      |> Changeset.update_change(:email, &normalize_email_input/1)
      |> Changeset.validate_required([:email])
      |> Changeset.validate_format(:email, ~r/^[^@,;\s]+@[^@,;\s]+$/,
        message: "must have the @ sign and no spaces"
      )
      |> Changeset.validate_length(:email, max: 160)

    if action do
      Map.put(changeset, :action, action)
    else
      changeset
    end
  end

  defp normalize_email_input(value) when is_binary(value) do
    value
    |> String.trim()
    |> String.downcase()
  end

  defp normalize_email_input(_value), do: ""

  defp fetch_product_access_target(user_id) when is_binary(user_id) do
    case Accounts.get_user(user_id) do
      %Accounts.User{} = user -> {:ok, user}
      _ -> :missing_target
    end
  end

  defp fetch_product_access_target(_user_id), do: :missing_target

  defp ensure_product_access_admin(socket, action) do
    case load_current_admin(socket) do
      {:ok, %Accounts.User{} = admin_user} ->
        {:ok, maybe_refresh_current_scope(socket, admin_user), admin_user}

      {:error, reason} ->
        log_product_access_denied(action, current_scope_user_id(socket), reason)

        destination =
          case reason do
            :unauthenticated -> ~p"/users/log-in"
            :forbidden -> ~p"/cards"
          end

        message =
          case reason do
            :unauthenticated -> "You must log in to access this page."
            :forbidden -> "You must be an internal admin to manage product access."
          end

        {:error,
         socket
         |> clear_product_access_subject()
         |> put_flash(:error, message)
         |> redirect(to: destination)}
    end
  end

  defp load_current_admin(socket) do
    case current_scope_user_id(socket) do
      nil ->
        {:error, :unauthenticated}

      user_id ->
        case Accounts.get_user(user_id) do
          %Accounts.User{is_admin: true} = user -> {:ok, user}
          %Accounts.User{} -> {:error, :forbidden}
          nil -> {:error, :unauthenticated}
        end
    end
  end

  defp current_scope_user_id(socket) do
    get_in(socket.assigns, [:current_scope, Access.key(:user), Access.key(:id)])
  end

  defp maybe_refresh_current_scope(socket, %Accounts.User{} = user) do
    assign(socket, :current_scope, Scope.for_user(user))
  end

  defp handle_product_access_update_result(
         socket,
         %Accounts.User{} = admin_user,
         _target_user,
         {:ok, %Accounts.User{} = updated_user}
       ) do
    Logger.info(
      "admin product access updated actor_id=#{admin_user.id} target_user_id=#{updated_user.id} product_tier=#{updated_user.product_tier} is_admin=#{updated_user.is_admin}"
    )

    socket =
      socket
      |> assign_product_access_lookup_form(
        product_access_lookup_changeset(%{"email" => updated_user.email})
      )
      |> assign_product_access_subject(updated_user)
      |> maybe_refresh_current_scope(updated_user)

    if updated_user.id == admin_user.id and not updated_user.is_admin do
      {:noreply,
       socket
       |> put_flash(
         :info,
         "Updated product access for #{updated_user.email}. Your admin access was removed, so the admin console is closing."
       )
       |> redirect(to: ~p"/cards")}
    else
      {:noreply,
       socket
       |> put_flash(:info, "Updated product access for #{updated_user.email}.")}
    end
  end

  defp handle_product_access_update_result(
         socket,
         _admin_user,
         %Accounts.User{} = target_user,
         {:error, %Changeset{} = changeset}
       ) do
    {:noreply,
     socket
     |> assign_product_access_subject(target_user, Map.put(changeset, :action, :validate))
     |> put_flash(
       :error,
       "Product access could not be updated. Fix the highlighted fields and try again."
     )}
  end

  defp log_product_access_denied(action, nil, reason) do
    Logger.warning(
      "admin product access denied action=#{action} reason=#{reason} user_id=anonymous"
    )
  end

  defp log_product_access_denied(action, user_id, reason) do
    Logger.warning(
      "admin product access denied action=#{action} reason=#{reason} user_id=#{user_id}"
    )
  end

  defp load_refresh_health_state do
    Operations.list_refresh_domain_summaries(failure_limit: @refresh_health_failure_limit)
  rescue
    _error -> :error
  end

  defp load_card_data_state do
    recent_jobs = Operations.list_recent_job_summaries(limit: @recent_job_limit)

    %{
      recent_jobs: recent_jobs,
      catalog_snapshot_freshness: Operations.mtg_catalog_snapshot_freshness(),
      latest_snapshot_attempt: Enum.find(recent_jobs, &(&1.source_kind == "snapshot")),
      catalog_signal_state: load_catalog_signal_state()
    }
  rescue
    _error -> :error
  end

  defp load_catalog_signal_state do
    case safe_list_catalog_signal_evaluation_summaries() do
      {:ok, summaries} ->
        %{
          recent_evaluations: Enum.map(summaries, &normalize_catalog_signal_summary/1),
          degraded?: false
        }

      {:error, reason} ->
        log_catalog_signal_load_failure(reason)
        default_catalog_signal_state(:error)
    end
  end

  defp safe_list_catalog_signal_evaluation_summaries do
    loader = catalog_signal_loader()

    if is_function(loader, 1) do
      task =
        Task.async(fn ->
          try do
            {:ok, loader.(limit: @recent_signal_evaluation_limit)}
          rescue
            error -> {:error, {:raised, Exception.message(error)}}
          catch
            kind, reason -> {:error, {:crashed, kind, reason}}
          end
        end)

      case Task.yield(task, catalog_signal_load_timeout_ms()) || Task.shutdown(task, :brutal_kill) do
        {:ok, {:ok, summaries}} when is_list(summaries) -> {:ok, summaries}
        {:ok, {:ok, other}} -> {:error, {:unexpected_return, other}}
        {:ok, {:error, reason}} -> {:error, reason}
        {:exit, reason} -> {:error, {:task_exit, reason}}
        nil -> {:error, :timeout}
      end
    else
      {:error, :invalid_loader}
    end
  end

  defp default_catalog_signal_state(status) do
    %{
      recent_evaluations: [],
      degraded?: status == :error
    }
  end

  defp normalize_catalog_signal_summary(summary) when is_map(summary) do
    linked_snapshot_job_id = normalize_catalog_signal_linked_job_id(summary)

    linked_snapshot_job =
      normalize_catalog_signal_linked_job(summary_field(summary, :snapshot_job))

    linked_snapshot_job =
      if linked_snapshot_job && linked_snapshot_job_id &&
           linked_snapshot_job.id == linked_snapshot_job_id do
        linked_snapshot_job
      else
        nil
      end

    %{
      id: normalize_catalog_signal_summary_id(summary_field(summary, :id)),
      decision: normalize_catalog_signal_decision(summary_field(summary, :decision)),
      reason_summary:
        normalize_catalog_signal_reason(
          summary_field(summary, :reason_summary),
          normalize_catalog_signal_decision(summary_field(summary, :decision))
        ),
      signal_keys: normalize_catalog_signal_keys(summary_field(summary, :signal_keys)),
      observed_bulk_updated_at:
        normalize_catalog_signal_datetime(summary_field(summary, :observed_bulk_updated_at)),
      observed_bulk_size:
        normalize_catalog_signal_non_negative_integer(summary_field(summary, :observed_bulk_size)),
      observed_sets_updated_at:
        normalize_catalog_signal_datetime(summary_field(summary, :observed_sets_updated_at)),
      observed_set_codes:
        normalize_catalog_signal_set_codes(summary_field(summary, :observed_set_codes)),
      evaluated_at: normalize_catalog_signal_datetime(summary_field(summary, :evaluated_at)),
      linked_snapshot_job_id: linked_snapshot_job_id,
      linked_snapshot_job_label: linked_snapshot_job && linked_snapshot_job.operation_label,
      linked_snapshot_job_state_label: linked_snapshot_job && linked_snapshot_job.state_label,
      linked_snapshot_job_activity_at: linked_snapshot_job && linked_snapshot_job.activity_at
    }
  end

  defp normalize_catalog_signal_summary(_summary) do
    %{
      id: unavailable_catalog_signal_id(),
      decision: :unavailable,
      reason_summary: "Stored smart-signal evidence was malformed for this row.",
      signal_keys: [],
      observed_bulk_updated_at: nil,
      observed_bulk_size: nil,
      observed_sets_updated_at: nil,
      observed_set_codes: [],
      evaluated_at: nil,
      linked_snapshot_job_id: nil,
      linked_snapshot_job_label: nil,
      linked_snapshot_job_state_label: nil,
      linked_snapshot_job_activity_at: nil
    }
  end

  defp summary_field(summary, field) when is_atom(field) do
    cond do
      Map.has_key?(summary, field) -> Map.get(summary, field)
      Map.has_key?(summary, Atom.to_string(field)) -> Map.get(summary, Atom.to_string(field))
      true -> nil
    end
  end

  defp normalize_catalog_signal_summary_id(value) when is_integer(value) and value > 0,
    do: Integer.to_string(value)

  defp normalize_catalog_signal_summary_id(value) when is_binary(value) do
    value
    |> String.trim()
    |> case do
      "" -> unavailable_catalog_signal_id()
      trimmed -> Regex.replace(~r/[^a-zA-Z0-9_-]+/, trimmed, "-")
    end
  end

  defp normalize_catalog_signal_summary_id(_value), do: unavailable_catalog_signal_id()

  defp unavailable_catalog_signal_id do
    "catalog-signal-unavailable-#{System.unique_integer([:positive])}"
  end

  defp normalize_catalog_signal_decision("queue"), do: :queue
  defp normalize_catalog_signal_decision("reuse"), do: :reuse
  defp normalize_catalog_signal_decision("skip"), do: :skip
  defp normalize_catalog_signal_decision("failed"), do: :failed
  defp normalize_catalog_signal_decision(:queue), do: :queue
  defp normalize_catalog_signal_decision(:reuse), do: :reuse
  defp normalize_catalog_signal_decision(:skip), do: :skip
  defp normalize_catalog_signal_decision(:failed), do: :failed
  defp normalize_catalog_signal_decision(_value), do: :unavailable

  defp normalize_catalog_signal_reason(value, _decision) when is_binary(value) do
    case String.trim(value) do
      "" -> "Operator-safe reason text was unavailable for this evaluation."
      reason_summary -> truncate_copy(reason_summary, 280)
    end
  end

  defp normalize_catalog_signal_reason(_value, :unavailable),
    do: "Stored smart-signal evidence was malformed for this row."

  defp normalize_catalog_signal_reason(_value, _decision),
    do: "Operator-safe reason text was unavailable for this evaluation."

  defp normalize_catalog_signal_keys(values) when is_list(values) do
    values
    |> Enum.filter(&is_binary/1)
    |> Enum.map(&String.trim/1)
    |> Enum.reject(&(&1 == ""))
    |> Enum.uniq()
    |> Enum.take(4)
  end

  defp normalize_catalog_signal_keys(_values), do: []

  defp normalize_catalog_signal_set_codes(values) when is_list(values) do
    values
    |> Enum.filter(&is_binary/1)
    |> Enum.map(&String.trim/1)
    |> Enum.reject(&(&1 == ""))
    |> Enum.map(&String.upcase/1)
    |> Enum.uniq()
    |> Enum.take(5)
  end

  defp normalize_catalog_signal_set_codes(_values), do: []

  defp normalize_catalog_signal_datetime(%DateTime{} = value), do: value
  defp normalize_catalog_signal_datetime(_value), do: nil

  defp normalize_catalog_signal_non_negative_integer(value)
       when is_integer(value) and value >= 0,
       do: value

  defp normalize_catalog_signal_non_negative_integer(_value), do: nil

  defp normalize_catalog_signal_linked_job_id(summary) when is_map(summary) do
    linked_job_id =
      summary_field(summary, :snapshot_job_id) ||
        summary
        |> summary_field(:snapshot_job)
        |> normalize_catalog_signal_linked_job()
        |> then(fn
          %{id: id} -> id
          _other -> nil
        end)

    normalize_catalog_signal_positive_integer(linked_job_id)
  end

  defp normalize_catalog_signal_linked_job_id(_summary), do: nil

  defp normalize_catalog_signal_linked_job(%JobSummary{} = snapshot_job) do
    %{
      id: snapshot_job.id,
      operation_label:
        normalize_catalog_signal_text(snapshot_job.operation_label, "Snapshot refresh"),
      state_label: normalize_catalog_signal_text(snapshot_job.state_label, nil),
      activity_at: JobSummary.activity_at(snapshot_job)
    }
  end

  defp normalize_catalog_signal_linked_job(snapshot_job) when is_map(snapshot_job) do
    %{
      id: normalize_catalog_signal_positive_integer(summary_field(snapshot_job, :id)),
      operation_label:
        normalize_catalog_signal_text(
          summary_field(snapshot_job, :operation_label),
          "Snapshot refresh"
        ),
      state_label: normalize_catalog_signal_text(summary_field(snapshot_job, :state_label), nil),
      activity_at:
        snapshot_job
        |> summary_field(:activity_at)
        |> normalize_catalog_signal_datetime()
    }
  end

  defp normalize_catalog_signal_linked_job(_snapshot_job), do: nil

  defp normalize_catalog_signal_positive_integer(value) when is_integer(value) and value > 0,
    do: value

  defp normalize_catalog_signal_positive_integer(value) when is_binary(value) do
    case Integer.parse(String.trim(value)) do
      {normalized_value, ""} when normalized_value > 0 -> normalized_value
      _other -> nil
    end
  end

  defp normalize_catalog_signal_positive_integer(_value), do: nil

  defp normalize_catalog_signal_text(value, default) when is_binary(value) do
    case String.trim(value) do
      "" -> default
      trimmed -> truncate_copy(trimmed, 80)
    end
  end

  defp normalize_catalog_signal_text(_value, default), do: default

  defp log_catalog_signal_load_failure(reason) do
    Logger.warning("admin catalog signal load failed reason=#{inspect(reason)}")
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

  defp load_recognition_retention_state do
    case safe_fetch_recognition_retention_summary() do
      {:ok, %{policy_summary: policy_summary, recent_artifacts: recent_artifacts}} ->
        %{
          policy_summary: policy_summary,
          policy_changeset:
            recognition_retention_policy_changeset(%{"mode" => policy_summary.mode}),
          recent_artifacts: recent_artifacts,
          degraded?: false
        }

      {:error, reason} ->
        log_recognition_retention_load_failure(reason)
        default_recognition_retention_state(:error)
    end
  end

  defp safe_fetch_recognition_retention_summary do
    case retention_module().fetch_admin_summary(limit: @recent_retained_artifact_limit) do
      {:ok, %{policy_summary: policy_summary, recent_artifacts: recent_artifacts}}
      when is_list(recent_artifacts) ->
        {:ok,
         %{
           policy_summary: Retention.normalize_policy_summary(policy_summary),
           recent_artifacts: recent_artifacts
         }}

      {:error, reason} ->
        {:error, reason}

      other ->
        {:error, {:unexpected_return, other}}
    end
  rescue
    error ->
      {:error, {:raised, Exception.message(error)}}
  catch
    kind, reason ->
      {:error, {:crashed, kind, reason}}
  end

  defp default_recognition_retention_state(status) do
    degraded? = status == :error
    policy_summary = Map.put(Retention.normalize_policy_summary(nil), :degraded?, degraded?)

    %{
      policy_summary: policy_summary,
      policy_changeset: recognition_retention_policy_changeset(%{"mode" => policy_summary.mode}),
      recent_artifacts: [],
      degraded?: degraded?
    }
  end

  defp recognition_retention_policy_changeset(attrs) do
    recognition_retention_policy_changeset(attrs, nil)
  end

  defp recognition_retention_policy_changeset(attrs, action) do
    changeset = Retention.change_policy(attrs)

    if action do
      Map.put(changeset, :action, action)
    else
      changeset
    end
  end

  defp assign_recognition_retention_form(socket, %Changeset{} = changeset) do
    assign(
      socket,
      :recognition_retention_form,
      to_form(changeset, as: :recognition_retention_policy)
    )
  end

  defp normalize_recognition_retention_params(params) do
    %{"mode" => normalize_text_input(params["mode"])}
  end

  defp update_recognition_retention_policy(params) do
    case retention_module().update_policy(params) do
      {:ok, policy} -> {:ok, policy}
      {:error, %Changeset{} = changeset} -> {:error, changeset}
      _other -> {:error, recognition_retention_policy_save_error_changeset(params)}
    end
  rescue
    _error ->
      {:error, recognition_retention_policy_save_error_changeset(params)}
  catch
    _kind, _reason ->
      {:error, recognition_retention_policy_save_error_changeset(params)}
  end

  defp recognition_retention_policy_save_error_changeset(params) do
    params
    |> recognition_retention_policy_changeset(:validate)
    |> Changeset.add_error(:mode, "could not be updated right now")
  end

  defp log_recognition_retention_load_failure(reason) do
    Logger.warning("admin recognition retention load failed reason=#{inspect(reason)}")
  end

  defp log_recognition_retention_policy_update(level, actor_id, outcome, mode) do
    Logger.log(
      level,
      "admin recognition retention update actor_id=#{actor_id} outcome=#{outcome} mode=#{mode || "unknown"}"
    )
  end

  defp log_recognition_retention_policy_denied(actor_id, reason) do
    Logger.warning(
      "admin recognition retention update actor_id=#{actor_id} outcome=denied reason=#{reason}"
    )
  end

  defp recognition_retention_policy_denied_copy(:unauthenticated),
    do: "You must log in to access this page."

  defp recognition_retention_policy_denied_copy(:forbidden),
    do: "You must be an internal admin to manage recognition retention."

  defp recognition_retention_policy_denied_copy(_reason),
    do: "You must be an internal admin to manage recognition retention."

  defp recognition_retention_policy_denied_path(:unauthenticated), do: ~p"/users/log-in"
  defp recognition_retention_policy_denied_path(_reason), do: ~p"/cards"

  defp recognition_retention_policy_updated_copy(:retain_for_24_hours),
    do: "Recognition retention now keeps submitted uploads for up to 24 hours."

  defp recognition_retention_policy_updated_copy("retain_for_24_hours"),
    do: "Recognition retention now keeps submitted uploads for up to 24 hours."

  defp recognition_retention_policy_updated_copy(_mode),
    do: "Recognition retention now stays ephemeral by default."

  defp load_usage_state do
    product_events =
      load_usage_summary(:product_events, fn ->
        instrumentation_module().operator_usage_summary(
          window_days: @usage_summary_window_days,
          recent_limit: @usage_recent_activity_limit
        )
      end)

    recognition =
      load_usage_summary(:recognition, fn ->
        instrumentation_module().operator_recognition_summary(
          window_days: @usage_summary_window_days
        )
      end)

    analytics_snapshots =
      load_usage_summary(:analytics_snapshots, fn ->
        analytics_module().operator_usage_summary(
          window_days: @usage_summary_window_days,
          recent_limit: @usage_recent_activity_limit
        )
      end)

    %{
      product_events: product_events,
      recognition: recognition,
      analytics_snapshots: analytics_snapshots,
      recent_activity:
        [product_events.recent_activity, analytics_snapshots.recent_activity]
        |> List.flatten()
        |> Enum.sort_by(&usage_activity_sort_key/1, :desc)
        |> Enum.take(@usage_recent_activity_limit),
      degraded?:
        Enum.any?([product_events, recognition, analytics_snapshots], &(&1.status == :error)),
      error_sources:
        [
          usage_error_source(product_events),
          usage_error_source(recognition),
          usage_error_source(analytics_snapshots)
        ]
        |> Enum.reject(&is_nil/1)
    }
  end

  defp load_usage_summary(:product_events, loader) do
    case loader.() do
      %{recent_activity: recent_activity} = summary when is_list(recent_activity) ->
        default_product_events_usage()
        |> Map.merge(summary)
        |> Map.put(:status, :ok)

      {:error, reason} ->
        log_usage_load_failure(:product_events, reason)
        default_product_events_usage(:error)

      other ->
        log_usage_load_failure(:product_events, {:unexpected_return, other})
        default_product_events_usage(:error)
    end
  rescue
    error ->
      log_usage_load_failure(:product_events, error)
      default_product_events_usage(:error)
  end

  defp load_usage_summary(:analytics_snapshots, loader) do
    case loader.() do
      %{recent_activity: recent_activity} = summary when is_list(recent_activity) ->
        default_analytics_snapshots_usage()
        |> Map.merge(summary)
        |> Map.put(:status, :ok)

      {:error, reason} ->
        log_usage_load_failure(:analytics_snapshots, reason)
        default_analytics_snapshots_usage(:error)

      other ->
        log_usage_load_failure(:analytics_snapshots, {:unexpected_return, other})
        default_analytics_snapshots_usage(:error)
    end
  rescue
    error ->
      log_usage_load_failure(:analytics_snapshots, error)
      default_analytics_snapshots_usage(:error)
  end

  defp load_usage_summary(:recognition, loader) do
    case loader.() do
      %{latest_failure: latest_failure} = summary when is_map(summary) ->
        if is_nil(latest_failure) or is_map(latest_failure) do
          default_recognition_usage()
          |> Map.merge(summary)
          |> Map.put(:status, :ok)
        else
          log_usage_load_failure(:recognition, {:unexpected_latest_failure, latest_failure})
          default_recognition_usage(:error)
        end

      {:error, reason} ->
        log_usage_load_failure(:recognition, reason)
        default_recognition_usage(:error)

      other ->
        log_usage_load_failure(:recognition, {:unexpected_return, other})
        default_recognition_usage(:error)
    end
  rescue
    error ->
      log_usage_load_failure(:recognition, error)
      default_recognition_usage(:error)
  end

  defp default_product_events_usage(status \\ :ok) do
    %{
      source: :product_events,
      status: status,
      window_days: @usage_summary_window_days,
      total_count: 0,
      active_user_count: 0,
      last_seen_at: nil,
      recent_activity: []
    }
  end

  defp default_recognition_usage(status \\ :ok) do
    %{
      source: :recognition,
      status: status,
      window_days: @usage_summary_window_days,
      attempt_count: 0,
      match_count: 0,
      failure_count: 0,
      last_seen_at: nil,
      latest_failure: nil
    }
  end

  defp default_analytics_snapshots_usage(status \\ :ok) do
    %{
      source: :analytics_snapshots,
      status: status,
      window_days: @usage_summary_window_days,
      total_count: 0,
      active_user_count: 0,
      last_seen_at: nil,
      recent_activity: []
    }
  end

  defp usage_activity_sort_key(%{occurred_at: %DateTime{} = occurred_at}),
    do: DateTime.to_unix(occurred_at, :microsecond)

  defp usage_activity_sort_key(_activity), do: 0

  defp usage_error_source(%{status: :error, source: source}), do: source
  defp usage_error_source(_summary), do: nil

  defp log_usage_load_failure(source, reason) do
    Logger.warning("admin usage load failed source=#{source} reason=#{inspect(reason)}")
  end

  defp apply_refresh_job_action(socket, action, job_id) do
    actor_id = current_scope_user_id(socket) || "unknown"

    case refresh_job_action(action, job_id) do
      {:ok, job} ->
        log_refresh_job_action(:info, actor_id, action, :success, job)

        socket
        |> put_flash(:info, refresh_job_action_success_copy(action, job))
        |> assign_console_state()

      {:error, {:action_not_allowed, ^action, job}} ->
        log_refresh_job_action(:warning, actor_id, action, :denied, job)

        socket
        |> put_flash(:error, refresh_job_action_denied_copy(action, job))
        |> assign_console_state()

      {:error, :not_found} ->
        log_refresh_job_missing(actor_id, action, job_id, :missing)

        socket
        |> put_flash(:error, refresh_job_action_missing_copy(action, job_id))
        |> assign_console_state()

      {:error, :invalid_job_id} ->
        log_refresh_job_missing(actor_id, action, job_id, :invalid_job_id)

        socket
        |> put_flash(:error, refresh_job_action_missing_copy(action, job_id))
        |> assign_console_state()
    end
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

  defp product_tier_options do
    [
      {"Free", :free},
      {"Premium", :premium}
    ]
  end

  defp admin_state_options do
    [
      {"Standard user", false},
      {"Internal admin", true}
    ]
  end

  defp product_tier_label(:premium), do: "Premium"
  defp product_tier_label(:free), do: "Free"
  defp product_tier_label(_tier), do: "Free"

  defp admin_state_label(true), do: "Admin"
  defp admin_state_label(false), do: "Standard user"

  defp admin_state_copy(true), do: "Internal admin access enabled."
  defp admin_state_copy(false), do: "No internal admin access."

  defp product_capabilities_copy(subject) do
    case Accounts.product_access(subject).capabilities do
      [] -> "No premium-only capabilities enabled."
      capabilities -> Enum.map_join(capabilities, ", ", &product_capability_label/1)
    end
  end

  defp product_capability_label(:analytics), do: "Analytics"
  defp product_capability_label(capability), do: capability |> to_string() |> String.capitalize()

  defp product_tier_badge_classes(:premium), do: "badge badge-primary badge-outline"
  defp product_tier_badge_classes(:free), do: "badge badge-ghost"
  defp product_tier_badge_classes(_tier), do: "badge badge-ghost"

  defp admin_state_badge_classes(true), do: "badge badge-secondary badge-outline"
  defp admin_state_badge_classes(false), do: "badge badge-ghost"

  defp recognition_retention_policy_options do
    [
      {"Ephemeral only (default)", "ephemeral_only"},
      {"Retain submitted uploads for 24 hours", "retain_for_24_hours"}
    ]
  end

  defp recognition_retention_policy_badge_classes(_policy_summary, true),
    do: "badge badge-warning badge-outline"

  defp recognition_retention_policy_badge_classes(%{mode: "retain_for_24_hours"}, false),
    do: "badge badge-secondary badge-outline"

  defp recognition_retention_policy_badge_classes(_policy_summary, false),
    do: "badge badge-ghost"

  defp recognition_retention_policy_badge_label(_policy_summary, true), do: "Degraded"

  defp recognition_retention_policy_badge_label(%{mode: "retain_for_24_hours"}, false),
    do: "24-hour exception active"

  defp recognition_retention_policy_badge_label(_policy_summary, false), do: "Ephemeral default"

  defp recognition_retention_intro_copy(_policy_summary, true) do
    "Recognition retention failed closed to the ephemeral default for this page load. Retry before trusting policy state or retained-artifact status below."
  end

  defp recognition_retention_intro_copy(%{mode: "retain_for_24_hours"}, false) do
    "Recognition stays local until an operator submits the upload. After submit, the active 24-hour exception copies bytes into the app-owned retention root, exposes only bounded metadata here, and purges bytes asynchronously after expiry."
  end

  defp recognition_retention_intro_copy(_policy_summary, false) do
    "Recognition is ephemeral by default. New submissions are not retained unless an internal admin explicitly enables the bounded 24-hour exception, and this console never serves retained image bytes."
  end

  defp recognition_retention_policy_copy(%{mode: "retain_for_24_hours"}) do
    "The persisted 24-hour exception is active. Submitted uploads are copied before recognition runs, listed below as metadata-only rows, and purged asynchronously after expiry."
  end

  defp recognition_retention_policy_copy(%{configured?: false}) do
    "No persisted retention override exists yet. Recognition stays ephemeral by default, so new submissions leave no retained image bytes or metadata rows behind."
  end

  defp recognition_retention_policy_copy(_policy_summary) do
    "The persisted policy is ephemeral only. New submissions are not retained, and any rows shown below are historical metadata from an earlier temporary exception."
  end

  defp recognition_retained_artifacts_empty_copy(%{mode: "retain_for_24_hours"}) do
    "The 24-hour exception is active, but no recognition uploads have been retained yet. Submitted attempts will appear here as metadata-only rows when they occur."
  end

  defp recognition_retained_artifacts_empty_copy(_policy_summary) do
    "Ephemeral default is active. No retained recognition artifacts are currently inspectable because new submissions are not being kept."
  end

  defp recognition_retained_artifact_uploader_copy(%{uploader_email: uploader_email})
       when is_binary(uploader_email),
       do: uploader_email

  defp recognition_retained_artifact_uploader_copy(_artifact), do: "Uploader unavailable"

  defp recognition_retained_artifact_filename_copy(%{filename: filename})
       when is_binary(filename),
       do: filename

  defp recognition_retained_artifact_filename_copy(_artifact), do: "Filename unavailable"

  defp recognition_retained_artifact_file_copy(artifact) do
    [
      artifact[:content_type] || "Content type unavailable",
      recognition_retained_artifact_byte_size_copy(artifact[:byte_size])
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.join(" • ")
  end

  defp recognition_retained_artifact_byte_size_copy(byte_size)
       when is_integer(byte_size) and byte_size == 1,
       do: "1 byte"

  defp recognition_retained_artifact_byte_size_copy(byte_size)
       when is_integer(byte_size) and byte_size > 1,
       do: "#{byte_size} bytes"

  defp recognition_retained_artifact_byte_size_copy(_byte_size), do: "Size unavailable"

  defp recognition_retained_artifact_status_badge_classes(%{status: :retained}),
    do: "badge badge-info badge-outline"

  defp recognition_retained_artifact_status_badge_classes(%{status: :expired}),
    do: "badge badge-warning badge-outline"

  defp recognition_retained_artifact_status_badge_classes(%{status: :purged}),
    do: "badge badge-success badge-outline"

  defp recognition_retained_artifact_status_badge_classes(%{status: :purge_failed}),
    do: "badge badge-error badge-outline"

  defp recognition_retained_artifact_status_badge_classes(_artifact), do: "badge badge-ghost"

  defp recognition_retained_artifact_status_label(%{status: :retained}), do: "Retained"
  defp recognition_retained_artifact_status_label(%{status: :expired}), do: "Expired"
  defp recognition_retained_artifact_status_label(%{status: :purged}), do: "Purged"
  defp recognition_retained_artifact_status_label(%{status: :purge_failed}), do: "Purge failed"
  defp recognition_retained_artifact_status_label(_artifact), do: "Unknown"

  defp recognition_retained_artifact_timestamp_copy(nil, _locale), do: "Not recorded"

  defp recognition_retained_artifact_timestamp_copy(%DateTime{} = timestamp, locale),
    do: format_datetime(timestamp, locale)

  defp recognition_retained_artifact_outcome_copy(%{outcome_summary: outcome_summary})
       when is_binary(outcome_summary),
       do: outcome_summary

  defp recognition_retained_artifact_outcome_copy(_artifact), do: "Not recorded yet."

  defp recognition_retained_artifact_purge_copy(%{purge_error_summary: purge_error_summary})
       when is_binary(purge_error_summary),
       do: purge_error_summary

  defp recognition_retained_artifact_purge_copy(%{purged_at: %DateTime{}}),
    do: "Purged without a recorded failure."

  defp recognition_retained_artifact_purge_copy(_artifact), do: "No purge failure recorded."

  defp usage_degraded_copy([]) do
    "Usage telemetry is degraded right now. Retry the page or inspect the server logs before trusting usage counts."
  end

  defp usage_degraded_copy(error_sources) do
    "#{Enum.map_join(error_sources, " and ", &usage_source_label/1)} could not be loaded. The remaining usage data is still shown below."
  end

  defp usage_source_label(:product_events), do: "Product events"
  defp usage_source_label(:recognition), do: "Recognition visibility"
  defp usage_source_label(:analytics_snapshots), do: "Analytics snapshots"

  defp usage_status_badge_classes(:ok), do: "badge badge-success badge-outline"
  defp usage_status_badge_classes(:error), do: "badge badge-warning badge-outline"
  defp usage_status_badge_classes(_status), do: "badge badge-ghost"

  defp usage_status_label(:ok), do: "Available"
  defp usage_status_label(:error), do: "Unavailable"
  defp usage_status_label(_status), do: "Unknown"

  defp usage_count_copy(%{status: :error}, _field), do: "—"
  defp usage_count_copy(summary, field), do: summary |> Map.get(field, 0) |> to_string()

  defp usage_last_seen_copy(%{status: :error}, _locale), do: "Unavailable"
  defp usage_last_seen_copy(%{last_seen_at: nil}, _locale), do: "No recent activity"

  defp usage_last_seen_copy(%{last_seen_at: %DateTime{} = last_seen_at}, locale),
    do: format_datetime(last_seen_at, locale)

  defp product_events_usage_copy(%{status: :error}) do
    "Collection-interaction telemetry is unavailable right now. Inspect server logs before trusting this card."
  end

  defp product_events_usage_copy(%{total_count: 0, window_days: window_days}) do
    "No product events were recorded in the last #{window_days} days."
  end

  defp product_events_usage_copy(%{
         total_count: total_count,
         active_user_count: active_user_count,
         window_days: window_days
       }) do
    "#{total_count} #{usage_word(total_count, "product event")} across #{active_user_count} #{usage_word(active_user_count, "user")} in the last #{window_days} days."
  end

  defp analytics_snapshots_usage_copy(%{status: :error}) do
    "Persisted analytics snapshot telemetry is unavailable right now. Inspect server logs before trusting this card."
  end

  defp analytics_snapshots_usage_copy(%{total_count: 0, window_days: window_days}) do
    "No daily analytics snapshot rows were refreshed in the last #{window_days} days."
  end

  defp analytics_snapshots_usage_copy(%{
         total_count: total_count,
         active_user_count: active_user_count,
         window_days: window_days
       }) do
    "#{total_count} daily #{usage_word(total_count, "snapshot row")} refreshed across #{active_user_count} #{usage_word(active_user_count, "user")} in the last #{window_days} days."
  end

  defp recognition_usage_copy(%{status: :error}) do
    "Recognition attempt visibility is unavailable right now. Inspect server logs before trusting this card."
  end

  defp recognition_usage_copy(%{attempt_count: 0, window_days: window_days}) do
    "No recognition attempts were recorded in the last #{window_days} days."
  end

  defp recognition_usage_copy(%{
         attempt_count: attempt_count,
         match_count: match_count,
         failure_count: failure_count,
         window_days: window_days
       }) do
    "Recorded #{attempt_count} recognition #{usage_word(attempt_count, "attempt")} in the last #{window_days} days: #{match_count} #{match_word(match_count)} and #{failure_count} #{failure_word(failure_count)}."
  end

  defp recognition_latest_failure_copy(%{status: :error}, _locale) do
    "Recognition attempt visibility is unavailable right now."
  end

  defp recognition_latest_failure_copy(
         %{latest_failure: nil, attempt_count: 0, window_days: window_days},
         _locale
       ) do
    "No recognition attempts were recorded in the last #{window_days} days."
  end

  defp recognition_latest_failure_copy(%{latest_failure: nil, window_days: window_days}, _locale) do
    "No recognition failures were recorded in the last #{window_days} days."
  end

  defp recognition_latest_failure_copy(%{latest_failure: latest_failure}, locale) do
    context_copy =
      case recognition_failure_context_copy(latest_failure) do
        nil -> ""
        context -> " from #{context}"
      end

    detail_copy =
      case recognition_failure_extra_detail_copy(latest_failure) do
        nil -> "."
        detail -> ". #{detail}."
      end

    "#{recognition_failure_title(latest_failure)} at #{format_datetime(latest_failure.occurred_at, locale)}#{context_copy}#{detail_copy}"
  end

  defp usage_activity_id(%{source: :product_event, id: id}),
    do: "admin-usage-activity-product-event-#{id}"

  defp usage_activity_id(%{source: :analytics_snapshot, id: id}),
    do: "admin-usage-activity-analytics-snapshot-#{id}"

  defp usage_activity_badge_classes(:product_event), do: "badge badge-primary badge-outline"

  defp usage_activity_badge_classes(:analytics_snapshot),
    do: "badge badge-secondary badge-outline"

  defp usage_activity_badge_classes(_source), do: "badge badge-ghost"

  defp usage_activity_source_label(:product_event), do: "Product event"
  defp usage_activity_source_label(:analytics_snapshot), do: "Analytics snapshot"
  defp usage_activity_source_label(_source), do: "Usage activity"

  defp usage_activity_title(%{source: :product_event, event_name: event_name}),
    do: product_event_label(event_name)

  defp usage_activity_title(%{source: :analytics_snapshot}), do: "Analytics snapshot refreshed"
  defp usage_activity_title(_activity), do: "Usage activity"

  defp usage_activity_detail(
         %{source: :product_event, event_name: event_name} = activity,
         _locale
       )
       when event_name in [:recognition_match, :recognition_no_match, :recognition_error] do
    activity
    |> recognition_activity_segments()
    |> Enum.reject(&is_nil/1)
    |> case do
      [] -> "Recognition activity recorded."
      segments -> Enum.join(segments, " • ")
    end
  end

  defp usage_activity_detail(%{source: :product_event} = activity, _locale) do
    [
      usage_surface_label(activity.surface),
      usage_acquisition_context_label(activity.acquisition_context),
      usage_value_intent_label(activity.value_intent),
      usage_device_class_label(activity.device_class)
    ]
    |> Enum.reject(&is_nil/1)
    |> case do
      [] -> "Collection interaction recorded."
      segments -> Enum.join(segments, " • ")
    end
  end

  defp usage_activity_detail(%{source: :analytics_snapshot} = activity, locale) do
    [
      analytics_capture_source_label(activity.capture_source),
      activity.snapshot_date && "Snapshot date #{Date.to_iso8601(activity.snapshot_date)}",
      "#{activity.unique_cards} #{usage_word(activity.unique_cards, "unique card")}",
      "#{activity.priced_groups} #{usage_word(activity.priced_groups, "priced group")}",
      activity.missing_price_groups > 0 &&
        "#{activity.missing_price_groups} #{usage_word(activity.missing_price_groups, "missing price group")}",
      format_usage_total_value(activity.total_value_usd, locale)
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.join(" • ")
  end

  defp usage_activity_detail(_activity, _locale), do: "Usage activity recorded."

  defp recognition_activity_segments(
         %{event_name: :recognition_match, metadata: metadata} = activity
       ) do
    recognition_context_segments(activity) ++ [recognition_confidence_label(metadata)]
  end

  defp recognition_activity_segments(
         %{event_name: :recognition_no_match, metadata: metadata} = activity
       ) do
    recognition_context_segments(activity) ++
      [
        recognition_failure_reason_label(Map.get(metadata, "failure_reason")),
        recognition_confidence_label(metadata)
      ]
  end

  defp recognition_activity_segments(
         %{event_name: :recognition_error, metadata: metadata} = activity
       ) do
    recognition_context_segments(activity) ++
      [
        recognition_error_reason_label(Map.get(metadata, "error_reason")),
        recognition_detail_reason_label(Map.get(metadata, "detail_reason")),
        recognition_exit_code_label(metadata)
      ]
  end

  defp recognition_activity_segments(_activity), do: []

  defp recognition_context_segments(activity) do
    [
      usage_surface_label(activity.surface),
      usage_acquisition_context_label(activity.acquisition_context),
      usage_device_class_label(activity.device_class)
    ]
  end

  defp recognition_failure_title(%{event_name: :recognition_no_match, metadata: metadata}) do
    recognition_failure_reason_label(Map.get(metadata, "failure_reason")) ||
      "Recognition no match"
  end

  defp recognition_failure_title(%{event_name: :recognition_error, metadata: metadata}) do
    recognition_error_reason_label(Map.get(metadata, "error_reason")) || "Recognition error"
  end

  defp recognition_failure_title(_latest_failure), do: "Recognition failure"

  defp recognition_failure_context_copy(latest_failure) do
    latest_failure
    |> recognition_context_segments()
    |> Enum.reject(&is_nil/1)
    |> case do
      [] -> nil
      segments -> Enum.join(segments, " • ")
    end
  end

  defp recognition_failure_extra_detail_copy(%{
         event_name: :recognition_no_match,
         metadata: metadata
       }) do
    [recognition_confidence_label(metadata)]
    |> Enum.reject(&is_nil/1)
    |> case do
      [] -> nil
      segments -> Enum.join(segments, " • ")
    end
  end

  defp recognition_failure_extra_detail_copy(%{
         event_name: :recognition_error,
         metadata: metadata
       }) do
    [
      recognition_detail_reason_label(Map.get(metadata, "detail_reason")),
      recognition_exit_code_label(metadata)
    ]
    |> Enum.reject(&is_nil/1)
    |> case do
      [] -> nil
      segments -> Enum.join(segments, " • ")
    end
  end

  defp recognition_failure_extra_detail_copy(_latest_failure), do: nil

  defp recognition_confidence_label(metadata) when is_map(metadata) do
    case Map.get(metadata, "confidence") do
      value when is_integer(value) or is_float(value) ->
        "Confidence #{format_confidence(value)}"

      _other ->
        nil
    end
  end

  defp recognition_confidence_label(_metadata), do: nil

  defp recognition_exit_code_label(metadata) when is_map(metadata) do
    case Map.get(metadata, "exit_code") do
      value when is_integer(value) -> "Exit code #{value}"
      _other -> nil
    end
  end

  defp recognition_exit_code_label(_metadata), do: nil

  defp recognition_failure_reason_label("degraded_quality"), do: "Degraded quality"
  defp recognition_failure_reason_label("ambiguous_match"), do: "Ambiguous match"
  defp recognition_failure_reason_label("framing_failure"), do: "Framing failure"
  defp recognition_failure_reason_label("low_confidence"), do: "Degraded quality"

  defp recognition_failure_reason_label(reason) when is_binary(reason),
    do: humanize_reason(reason)

  defp recognition_failure_reason_label(_reason), do: nil

  defp recognition_error_reason_label("runtime_unavailable"), do: "Runtime unavailable"
  defp recognition_error_reason_label("timeout"), do: "Timed out"
  defp recognition_error_reason_label("invalid_response"), do: "Invalid response"
  defp recognition_error_reason_label("runtime_failed"), do: "Runtime failed"
  defp recognition_error_reason_label("catalog_oracle_card_not_found"), do: "Missing local card"

  defp recognition_error_reason_label(reason) when is_binary(reason),
    do: humanize_reason(reason)

  defp recognition_error_reason_label(_reason), do: nil

  defp recognition_detail_reason_label("invalid_json"), do: "Invalid JSON"
  defp recognition_detail_reason_label("invalid_health_payload"), do: "Invalid health payload"

  defp recognition_detail_reason_label(reason) when is_binary(reason),
    do: humanize_reason(reason)

  defp recognition_detail_reason_label(_reason), do: nil

  defp format_confidence(value) when is_integer(value), do: format_confidence(value / 1)

  defp format_confidence(value) when is_float(value),
    do: :erlang.float_to_binary(value, decimals: 2)

  defp humanize_reason(reason) do
    reason
    |> String.replace("_", " ")
    |> String.split(" ", trim: true)
    |> Enum.map_join(" ", &humanize_reason_segment/1)
  end

  defp humanize_reason_segment("json"), do: "JSON"
  defp humanize_reason_segment(segment), do: String.capitalize(segment)

  defp product_event_label(:collection_add_context_selected), do: "Add context selected"
  defp product_event_label(:pack_set_selected), do: "Pack set selected"
  defp product_event_label(:collection_card_created), do: "Collection card saved"
  defp product_event_label(:repeat_maintenance_saved), do: "Repeat maintenance saved"
  defp product_event_label(:value_surface_engaged), do: "Value surface engaged"
  defp product_event_label(:recognition_match), do: "Recognition matched"
  defp product_event_label(:recognition_no_match), do: "Recognition no match"
  defp product_event_label(:recognition_error), do: "Recognition failed"
  defp product_event_label(_event_name), do: "Collection interaction"

  defp usage_surface_label(:collection_index), do: "Collection index"
  defp usage_surface_label(:catalog_index), do: "Catalog index"
  defp usage_surface_label(:catalog_show), do: "Catalog detail"
  defp usage_surface_label(:card_form), do: "Card form"
  defp usage_surface_label(:card_show), do: "Card detail"
  defp usage_surface_label(_surface), do: nil

  defp usage_acquisition_context_label(:single_card), do: "Single card"
  defp usage_acquisition_context_label(:pack), do: "Pack"
  defp usage_acquisition_context_label(:manual), do: "Manual"
  defp usage_acquisition_context_label(_acquisition_context), do: nil

  defp usage_value_intent_label(:collection_overview), do: "Collection overview"
  defp usage_value_intent_label(:highest_value_sort), do: "Highest-value sort"
  defp usage_value_intent_label(:card_detail), do: "Card detail"
  defp usage_value_intent_label(_value_intent), do: nil

  defp usage_device_class_label(:mobile), do: "Mobile"
  defp usage_device_class_label(:tablet), do: "Tablet"
  defp usage_device_class_label(:desktop), do: "Desktop"
  defp usage_device_class_label(_device_class), do: nil

  defp analytics_capture_source_label(:collection_create), do: "Collection create"
  defp analytics_capture_source_label(:collection_update), do: "Collection update"
  defp analytics_capture_source_label(:collection_delete), do: "Collection delete"
  defp analytics_capture_source_label(:analytics_page), do: "Analytics page"
  defp analytics_capture_source_label(:system), do: "System"
  defp analytics_capture_source_label(_capture_source), do: "Unknown source"

  defp format_usage_total_value(nil, _locale), do: "No value captured"

  defp format_usage_total_value(value, locale),
    do: Localization.format_currency(value, :usd, locale)

  defp usage_word(1, singular), do: singular
  defp usage_word(_count, singular), do: singular <> "s"

  defp retention_module do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(:retention_module, Retention)
  end

  defp instrumentation_module do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(:instrumentation_module, Instrumentation)
  end

  defp analytics_module do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(:analytics_module, Analytics)
  end

  defp catalog_signal_loader do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(
      :catalog_signal_loader,
      &Operations.list_recent_catalog_signal_evaluation_summaries/1
    )
  end

  defp catalog_signal_load_timeout_ms do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(:catalog_signal_load_timeout_ms, @catalog_signal_load_timeout_ms)
  end

  defp refresh_health_freshness_label(:fresh), do: "Fresh"
  defp refresh_health_freshness_label(:stale), do: "Stale"
  defp refresh_health_freshness_label(:missing), do: "Missing"
  defp refresh_health_freshness_label(_status), do: "Unknown"

  defp refresh_health_success_copy(summary, locale) do
    case summary.latest_success_at do
      %DateTime{} = latest_success_at ->
        status_copy =
          case summary.latest_success_record_status do
            "skipped" -> " recorded a skipped run "
            _ -> " completed "
          end

        source_copy =
          case summary.latest_success_source_updated_at do
            %DateTime{} = source_updated_at ->
              " using source data updated #{format_datetime(source_updated_at, locale)}."

            _ ->
              "."
          end

        "Latest successful #{String.downcase(summary.refresh_label)}#{status_copy}#{format_datetime(latest_success_at, locale)}#{source_copy}"

      _ ->
        "No successful #{String.downcase(summary.refresh_label)} has completed yet."
    end
  end

  defp refresh_health_failure_copy(%{open_failure_count: 0}), do: "No open failures."

  defp refresh_health_failure_copy(%{open_failure_count: 1}),
    do: "1 open failure needs operator attention."

  defp refresh_health_failure_copy(%{open_failure_count: open_failure_count}) do
    "#{open_failure_count} open failures need operator attention."
  end

  defp refresh_health_queue_copy(%{active_count: 0}), do: "Idle"

  defp refresh_health_queue_copy(queue_state) do
    [
      queue_state.queued_count > 0 && "#{queue_state.queued_count} queued",
      queue_state.scheduled_count > 0 && "#{queue_state.scheduled_count} scheduled",
      queue_state.running_count > 0 && "#{queue_state.running_count} running"
    ]
    |> Enum.reject(&is_nil/1)
    |> Enum.join(" • ")
  end

  defp refresh_health_failure_detail_copy(failure, locale) do
    detail_segments = [
      "#{failure.operation_label} is #{String.downcase(failure.state_label)}",
      JobSummary.activity_at(failure) &&
        "as of #{format_datetime(JobSummary.activity_at(failure), locale)}",
      JobSummary.error_summary(failure) && truncate_copy(JobSummary.error_summary(failure), 140)
    ]

    detail_segments
    |> Enum.reject(&is_nil/1)
    |> Enum.join(". ")
    |> Kernel.<>(".")
  end

  defp failure_word(1), do: "failure"
  defp failure_word(_count), do: "failures"

  defp match_word(1), do: "match"
  defp match_word(_count), do: "matches"

  defp truncate_copy(nil, _max_length), do: nil

  defp truncate_copy(copy, max_length) when is_binary(copy) and max_length > 3 do
    normalized_copy = String.trim(copy)

    if String.length(normalized_copy) > max_length do
      String.slice(normalized_copy, 0, max_length - 1) <> "…"
    else
      normalized_copy
    end
  end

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

  defp catalog_signal_decision_badge_classes(:queue), do: "badge badge-info badge-outline"

  defp catalog_signal_decision_badge_classes(:reuse), do: "badge badge-secondary badge-outline"

  defp catalog_signal_decision_badge_classes(:skip), do: "badge badge-ghost"

  defp catalog_signal_decision_badge_classes(:failed), do: "badge badge-error badge-outline"

  defp catalog_signal_decision_badge_classes(:unavailable),
    do: "badge badge-warning badge-outline"

  defp catalog_signal_decision_badge_classes(_decision), do: "badge badge-ghost"

  defp catalog_signal_decision_label(:queue), do: "Queued"
  defp catalog_signal_decision_label(:reuse), do: "Reused"
  defp catalog_signal_decision_label(:skip), do: "Skipped"
  defp catalog_signal_decision_label(:failed), do: "Failed"
  defp catalog_signal_decision_label(:unavailable), do: "Unavailable"
  defp catalog_signal_decision_label(_decision), do: "Unknown"

  defp catalog_signal_signal_keys_copy(%{decision: :unavailable}), do: "Signal keys unavailable"

  defp catalog_signal_signal_keys_copy(%{signal_keys: []}), do: "No queue-worthy signals"

  defp catalog_signal_signal_keys_copy(%{signal_keys: signal_keys}) do
    Enum.map_join(signal_keys, " • ", &catalog_signal_signal_key_label/1)
  end

  defp catalog_signal_signal_key_label("bulk_metadata_updated"), do: "default_cards metadata"

  defp catalog_signal_signal_key_label("released_standard_family_delta"),
    do: "released Standard-family /sets"

  defp catalog_signal_signal_key_label(signal_key) when is_binary(signal_key),
    do: humanize_reason(signal_key)

  defp catalog_signal_signal_key_label(_signal_key), do: "signal"

  defp catalog_signal_evaluated_at_copy(%{evaluated_at: %DateTime{} = evaluated_at}, locale),
    do: "Evaluated #{format_datetime(evaluated_at, locale)}"

  defp catalog_signal_evaluated_at_copy(_evaluation, _locale), do: "Evaluation time unavailable"

  defp catalog_signal_observed_bulk_copy(evaluation, locale) do
    [
      evaluation.observed_bulk_updated_at &&
        "Updated #{format_datetime(evaluation.observed_bulk_updated_at, locale)}",
      evaluation.observed_bulk_size &&
        catalog_signal_byte_size_copy(evaluation.observed_bulk_size)
    ]
    |> Enum.reject(&is_nil/1)
    |> case do
      [] -> "No bulk metadata was recorded."
      segments -> Enum.join(segments, " • ")
    end
  end

  defp catalog_signal_observed_sets_copy(%{observed_set_codes: set_codes} = evaluation, locale) do
    [
      set_codes != [] && "Delta #{Enum.join(set_codes, ", ")}",
      evaluation.observed_sets_updated_at &&
        "Checked #{format_datetime(evaluation.observed_sets_updated_at, locale)}"
    ]
    |> Enum.reject(&is_nil/1)
    |> case do
      [] ->
        "No released Standard-family delta was recorded."

      [_single_segment] = segments when set_codes == [] ->
        Enum.join(segments, " • ") <> " • No released Standard-family delta recorded."

      segments ->
        Enum.join(segments, " • ")
    end
  end

  defp catalog_signal_linked_job_copy(%{decision: :queue} = evaluation, locale) do
    case catalog_signal_linked_job_id(evaluation) do
      nil ->
        "Queued plain snapshot work, but linked job evidence is unavailable."

      job_id ->
        "Queued plain snapshot work as #{catalog_signal_linked_job_title(evaluation, job_id, locale)}."
    end
  end

  defp catalog_signal_linked_job_copy(%{decision: :reuse} = evaluation, locale) do
    case catalog_signal_linked_job_id(evaluation) do
      nil ->
        "Reused existing snapshot work, but linked job evidence is unavailable."

      job_id ->
        "Reused existing snapshot work with #{catalog_signal_linked_job_title(evaluation, job_id, locale)}."
    end
  end

  defp catalog_signal_linked_job_copy(%{decision: :skip}, _locale),
    do: "Skipped queueing new snapshot work."

  defp catalog_signal_linked_job_copy(%{decision: :failed}, _locale),
    do: "Failed closed and did not queue snapshot work."

  defp catalog_signal_linked_job_copy(%{decision: :unavailable}, _locale),
    do: "This row was treated as unavailable because the stored evidence was malformed."

  defp catalog_signal_linked_job_copy(_evaluation, _locale),
    do: "Linked snapshot-job evidence is unavailable."

  defp catalog_signal_linked_job_id(%{linked_snapshot_job_id: linked_snapshot_job_id})
       when is_integer(linked_snapshot_job_id) and linked_snapshot_job_id > 0,
       do: linked_snapshot_job_id

  defp catalog_signal_linked_job_id(_evaluation), do: nil

  defp catalog_signal_linked_job_title(evaluation, job_id, locale) do
    label = evaluation.linked_snapshot_job_label || "Snapshot refresh"

    state_copy =
      case evaluation.linked_snapshot_job_state_label do
        state_label when is_binary(state_label) -> " job ##{job_id} (#{state_label})"
        _other -> " job ##{job_id}"
      end

    time_copy =
      case evaluation.linked_snapshot_job_activity_at do
        %DateTime{} = activity_at -> " as of #{format_datetime(activity_at, locale)}"
        _other -> ""
      end

    "#{label}#{state_copy}#{time_copy}"
  end

  defp catalog_signal_byte_size_copy(1), do: "1 byte"

  defp catalog_signal_byte_size_copy(byte_size) when is_integer(byte_size) and byte_size >= 0,
    do: "#{byte_size} bytes"

  defp catalog_signal_byte_size_copy(_byte_size), do: "Size unavailable"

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
