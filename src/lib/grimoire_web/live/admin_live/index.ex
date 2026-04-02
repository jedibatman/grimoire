defmodule GrimoireWeb.AdminLive.Index do
  @moduledoc """
  Domain-grouped browser operator console for internal admins.
  """

  use GrimoireWeb, :live_view

  require Logger

  alias Ecto.Changeset
  alias Grimoire.Accounts
  alias Grimoire.Accounts.Scope
  alias Grimoire.{Catalog, Localization, Operations}
  alias Grimoire.Operations.JobSummary

  @recent_job_limit 8
  @refresh_health_failure_limit 2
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
    |> assign_refresh_health_state(load_refresh_health_state())
    |> assign_card_data_state(load_card_data_state())
    |> assign_pricing_state(load_pricing_state())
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
