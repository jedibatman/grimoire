defmodule GrimoireWeb.AdminLiveTest.FailingInstrumentation do
  def operator_usage_summary(_opts \\ []), do: {:error, :forced_failure}
end

defmodule GrimoireWeb.AdminLiveTest do
  use GrimoireWeb.ConnCase, async: false
  use Oban.Testing, repo: Grimoire.Repo

  import Ecto.Query
  import ExUnit.CaptureLog
  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures
  import Phoenix.LiveViewTest

  alias Grimoire.Accounts
  alias Grimoire.Analytics
  alias Grimoire.Analytics.Snapshot
  alias Grimoire.Catalog.PricingRefresh
  alias Grimoire.Instrumentation
  alias Grimoire.Operations
  alias Grimoire.Operations.Workers.{CatalogRefreshWorker, PricingRefreshWorker}
  alias Grimoire.Repo
  alias Oban.Job

  setup do
    previous_admin_live_config = Application.get_env(:grimoire, GrimoireWeb.AdminLive.Index, [])

    on_exit(fn ->
      Application.put_env(:grimoire, GrimoireWeb.AdminLive.Index, previous_admin_live_config)
    end)

    :ok
  end

  test "admin users see the Admin navigation entry and can open the operator console", %{
    conn: conn
  } do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    {:ok, _cards_live, cards_html} = live(conn, ~p"/cards")

    assert cards_html =~ ~p"/admin"
    assert cards_html =~ "Admin"

    {:ok, admin_live, admin_html} = live(conn, ~p"/admin")

    assert admin_html =~ "Operator console"
    refute admin_html =~ "grid-cols"
    assert has_element?(admin_live, "#admin-section-refresh-health", "Cross-domain summaries")
    assert has_element?(admin_live, "#admin-refresh-health-card-card_data", "Snapshot refresh")
    assert has_element?(admin_live, "#admin-refresh-health-card-pricing", "Pricing refresh")
    assert admin_html =~ "No open failures."
    assert admin_html =~ "Idle"
    assert admin_html =~ "Price freshness"
    assert admin_html =~ "No successful pricing refresh has completed yet."
    assert admin_html =~ "No persisted pricing refresh jobs have been recorded yet."
    assert admin_html =~ "Catalog refresh jobs"
    assert admin_html =~ "Missing"
    assert admin_html =~ "Weekly cadence: @weekly"
    assert admin_html =~ "No successful snapshot refresh has completed yet."
    assert admin_html =~ "Queue snapshot refresh"
    assert admin_html =~ "Queue local snapshot import"
    assert admin_html =~ "Queue seed refresh"
    assert has_element?(admin_live, "#admin-card-data-smart-signals", "Recent bounded evidence")
    assert has_element?(admin_live, "#admin-card-data-smart-signals-empty-state")
    assert admin_html =~ "Daily cadence: @daily"

    assert admin_html =~
             "No smart-signal evaluations have been recorded yet. The daily worker and weekly snapshot cadence remain the current safety net."

    assert admin_html =~ "Capabilities and tiers"
    assert admin_html =~ "Load product access"

    assert admin_html =~
             "Load a user to inspect their current tier, capabilities, and internal admin state."

    assert admin_html =~ "Operator visibility"
    assert has_element?(admin_live, "#admin-usage-card-product-events", "Collection interactions")

    assert has_element?(
             admin_live,
             "#admin-usage-card-analytics-snapshots",
             "Daily value rows"
           )

    assert admin_html =~ "No daily analytics snapshot rows were refreshed in the last 7 days."
    assert admin_html =~ "No persisted catalog refresh jobs have been recorded yet."
    assert admin_html =~ "Complete a catalog refresh before queuing pricing-only work."
    assert has_element?(admin_live, "#pricing-refresh-enqueue[disabled]", "Queue pricing refresh")
  end

  test "admin console discards stale running refresh jobs before rendering", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)
    stale_activity_at = ~U[2026-04-04 00:00:00.000000Z]

    assert {:ok, stale_pricing_job} = Oban.insert(PricingRefreshWorker.new(%{}))

    transition_job!(stale_pricing_job, %{
      state: "executing",
      attempt: 1,
      scheduled_at: stale_activity_at,
      attempted_at: stale_activity_at
    })

    stale_refresh =
      pricing_refresh_fixture(%{
        status: "started",
        oban_job_id: stale_pricing_job.id,
        started_at: stale_activity_at,
        finished_at: nil
      })

    {:ok, admin_live, admin_html} = live(conn, ~p"/admin")

    assert has_element?(admin_live, "#admin-pricing-job-#{stale_pricing_job.id}", "Discarded")
    refute admin_html =~ "Running"

    stale_pricing_job = Repo.get!(Job, stale_pricing_job.id)
    assert stale_pricing_job.state == "discarded"
    assert [%{"error" => error_summary}] = stale_pricing_job.errors
    assert error_summary =~ "marked stale"

    stale_refresh = Repo.get!(PricingRefresh, stale_refresh.id)
    assert stale_refresh.status == "failed"
    assert stale_refresh.error_summary == error_summary
  end

  test "admins can look up a user and update product access from /admin", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    target_user = user_fixture()
    conn = log_in_user(conn, admin_user)

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    lookup_html =
      admin_live
      |> form("#product-access-lookup-form",
        product_access_lookup: %{email: "  #{String.upcase(target_user.email)}  "}
      )
      |> render_submit()

    assert lookup_html =~ "Loaded product access for #{target_user.email}."
    assert lookup_html =~ target_user.email

    assert lookup_html =~
             "Billing-backed tiers, plan history, and self-service checkout remain out of scope for this slice."

    assert lookup_html =~ "No premium-only capabilities enabled."
    assert lookup_html =~ "No internal admin access."

    update_html =
      admin_live
      |> form("#product-access-update-form",
        product_access: %{
          user_id: target_user.id,
          product_tier: "premium",
          is_admin: "true"
        }
      )
      |> render_submit()

    assert update_html =~ "Updated product access for #{target_user.email}."
    assert update_html =~ "Premium"
    assert update_html =~ "Analytics"
    assert update_html =~ "Internal admin access enabled."

    updated_user = Accounts.get_user!(target_user.id)
    assert updated_user.product_tier == :premium
    assert updated_user.is_admin
    assert updated_user.analytics_access
  end

  test "product access lookup validation stays inline and missing users fail closed", %{
    conn: conn
  } do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    invalid_html =
      admin_live
      |> form("#product-access-lookup-form", product_access_lookup: %{email: "   "})
      |> render_submit()

    assert invalid_html =~ "Enter a valid user email to inspect product access."
    assert invalid_html =~ "can&#39;t be blank"
    assert has_element?(admin_live, "#product-access-empty-state")

    missing_html =
      admin_live
      |> form("#product-access-lookup-form",
        product_access_lookup: %{email: "missing@example.com"}
      )
      |> render_submit()

    assert missing_html =~ "No user was found for missing@example.com."
    assert has_element?(admin_live, "#product-access-empty-state")
  end

  test "product access updates fail closed when the target user is missing", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    missing_target_html =
      render_submit(admin_live, "product_access_update", %{
        "product_access" => %{
          "product_tier" => "premium",
          "is_admin" => "true"
        }
      })

    assert missing_target_html =~ "Load a user before saving product access changes."
    assert has_element?(admin_live, "#product-access-empty-state")
  end

  test "product access updates reject invalid tiers and last-admin demotions", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    target_user = user_fixture()
    conn = log_in_user(conn, admin_user)

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    admin_live
    |> form("#product-access-lookup-form", product_access_lookup: %{email: target_user.email})
    |> render_submit()

    invalid_update_html =
      render_submit(admin_live, "product_access_update", %{
        "product_access" => %{
          "user_id" => target_user.id,
          "product_tier" => "enterprise",
          "is_admin" => "true"
        }
      })

    assert invalid_update_html =~ "Product access could not be updated."
    assert invalid_update_html =~ "is invalid"

    reloaded_target_user = Accounts.get_user!(target_user.id)
    assert reloaded_target_user.product_tier == :free
    refute reloaded_target_user.is_admin

    admin_live
    |> form("#product-access-lookup-form", product_access_lookup: %{email: admin_user.email})
    |> render_submit()

    last_admin_html =
      admin_live
      |> form("#product-access-update-form",
        product_access: %{
          user_id: admin_user.id,
          product_tier: "free",
          is_admin: "false"
        }
      )
      |> render_submit()

    assert last_admin_html =~ "Product access could not be updated."
    assert last_admin_html =~ "must leave at least one internal admin in the system"
    assert Accounts.get_user!(admin_user.id).is_admin
  end

  test "admins can enqueue a snapshot refresh from /admin and duplicate attempts reuse the queued job",
       %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    assert render_click(element(admin_live, "#catalog-snapshot-refresh-enqueue")) =~
             "Queued snapshot refresh job"

    assert_enqueued(
      worker: CatalogRefreshWorker,
      queue: :catalog_refresh,
      args: %{"source_kind" => "snapshot", "force" => false}
    )

    duplicate_html = render_click(element(admin_live, "#catalog-snapshot-refresh-enqueue"))
    assert duplicate_html =~ "already queued or running"
    assert Repo.aggregate(Job, :count, :id) == 1

    queued_html = render(admin_live)
    assert queued_html =~ "Snapshot refresh"
    assert queued_html =~ "Queued"
    assert queued_html =~ "No linked import yet"
  end

  test "admins can queue a local snapshot import from browser file-path inputs", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    submit_html =
      admin_live
      |> form("#catalog-snapshot-import-form",
        snapshot_import: %{
          from_file: default_cards_fixture_path(),
          sets_from_file: sets_fixture_path()
        }
      )
      |> render_submit()

    assert submit_html =~ "Queued local snapshot import job"

    assert_enqueued(
      worker: CatalogRefreshWorker,
      queue: :catalog_refresh,
      args: %{
        "source_kind" => "snapshot",
        "force" => false,
        "from_file" => Path.expand(default_cards_fixture_path()),
        "sets_from_file" => Path.expand(sets_fixture_path())
      }
    )
  end

  test "local snapshot import validation errors stay inline and fail closed", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    invalid_html =
      admin_live
      |> form("#catalog-snapshot-import-form",
        snapshot_import: %{
          from_file: "   ",
          sets_from_file: ""
        }
      )
      |> render_submit()

    assert invalid_html =~ "Local snapshot import could not be queued."
    assert invalid_html =~ "can&#39;t be blank"
    assert Repo.aggregate(Job, :count, :id) == 0
  end

  test "local snapshot import surfaces duplicate snapshot job reuse honestly", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    assert render_click(element(admin_live, "#catalog-snapshot-refresh-enqueue")) =~
             "Queued snapshot refresh job"

    duplicate_html =
      admin_live
      |> form("#catalog-snapshot-import-form",
        snapshot_import: %{
          from_file: default_cards_fixture_path(),
          sets_from_file: sets_fixture_path()
        }
      )
      |> render_submit()

    assert duplicate_html =~ "already queued or running"
    assert duplicate_html =~ "Local snapshot file paths were not applied."
    assert Repo.aggregate(Job, :count, :id) == 1
  end

  test "admins can queue a committed seed refresh from /admin", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    assert render_click(element(admin_live, "#catalog-seed-refresh-enqueue")) =~
             "Queued seed refresh job"

    assert_enqueued(
      worker: CatalogRefreshWorker,
      queue: :catalog_refresh,
      args: %{"source_kind" => "seed", "force" => false}
    )
  end

  test "admins can enqueue a pricing refresh from /admin once catalog data exists", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)
    synced_catalog_fixture()

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    assert render_click(element(admin_live, "#pricing-refresh-enqueue")) =~
             "Queued pricing refresh job"

    assert_enqueued(
      worker: PricingRefreshWorker,
      queue: :pricing_refresh,
      args: %{"force" => false}
    )

    queued_html = render(admin_live)
    assert queued_html =~ "Pricing refresh"
    assert queued_html =~ "Queued"
    assert queued_html =~ "No audit row yet"
    refute has_element?(admin_live, "#pricing-refresh-enqueue[disabled]", "Queue pricing refresh")
  end

  test "admins see the latest successful pricing refresh and recent pricing jobs", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)
    synced_catalog_fixture()

    assert {:ok, _job} =
             Operations.enqueue_mtg_pricing_refresh(
               from_file: pricing_cards_fixture_path(),
               force: true
             )

    assert %{success: 1} = Oban.drain_queue(queue: :pricing_refresh)

    {:ok, _admin_live, admin_html} = live(conn, ~p"/admin")

    assert admin_html =~ "Fresh"
    assert admin_html =~ "User-facing MTG value surfaces are inside the daily freshness window."
    assert admin_html =~ "Pricing refresh"
    assert admin_html =~ "Completed"
    assert admin_html =~ "1 updated"
    assert admin_html =~ "5 matched"
  end

  test "admins see snapshot freshness after a successful snapshot import", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    assert {:ok, _job} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot,
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path(),
               force: true
             )

    assert %{success: 1} = Oban.drain_queue(queue: :catalog_refresh)

    {:ok, _admin_live, admin_html} = live(conn, ~p"/admin")

    assert admin_html =~ "The broader MTG catalog is inside the weekly snapshot window."
    assert admin_html =~ "Snapshot refresh"
    assert admin_html =~ "Completed"
  end

  test "admins see recent smart-signal evaluations with linked snapshot job evidence", %{
    conn: conn
  } do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    queue_now = ~U[2026-04-10 10:00:00Z]
    reuse_now = ~U[2026-04-10 10:05:00Z]
    skip_now = ~U[2026-04-10 10:10:00Z]
    failed_now = ~U[2026-04-10 10:15:00Z]

    assert {:ok, queued_evaluation} =
             Operations.run_mtg_catalog_refresh_signals(
               now: queue_now,
               signal_evaluator: fn _opts ->
                 catalog_signal_evaluation_attrs(
                   "queue",
                   queue_now,
                   signal_keys: ["bulk_metadata_updated"],
                   reason_summary:
                     "Scryfall default_cards metadata changed since the latest successful snapshot import.",
                   observed_bulk_size: 2_048
                 )
               end
             )

    assert {:ok, reused_evaluation} =
             Operations.run_mtg_catalog_refresh_signals(
               now: reuse_now,
               signal_evaluator: fn _opts ->
                 catalog_signal_evaluation_attrs(
                   "queue",
                   reuse_now,
                   signal_keys: ["released_set_delta"],
                   reason_summary:
                     "Released /sets changed since the latest successful snapshot import.",
                   observed_set_codes: ["TDM"]
                 )
               end
             )

    assert {:ok, _skipped_evaluation} =
             Operations.run_mtg_catalog_refresh_signals(
               now: skip_now,
               signal_evaluator: fn _opts ->
                 catalog_signal_evaluation_attrs(
                   "skip",
                   skip_now,
                   signal_keys: [],
                   reason_summary: "No queue-worthy Scryfall signal changes were detected."
                 )
               end
             )

    assert {:ok, _failed_evaluation} =
             Operations.run_mtg_catalog_refresh_signals(
               now: failed_now,
               signal_evaluator: fn _opts ->
                 catalog_signal_evaluation_attrs(
                   "failed",
                   failed_now,
                   signal_keys: [],
                   reason_summary: "Smart-signal evaluation raised unexpectedly."
                 )
               end
             )

    {:ok, admin_live, admin_html} = live(conn, ~p"/admin")

    assert has_element?(admin_live, "#admin-card-data-smart-signals", "Recent bounded evidence")
    refute has_element?(admin_live, "#admin-card-data-smart-signals-degraded-state")
    assert has_element?(admin_live, "#admin-card-data-smart-signal-#{queued_evaluation.id}")
    assert has_element?(admin_live, "#admin-card-data-smart-signal-#{reused_evaluation.id}")
    assert admin_html =~ "default_cards metadata"
    assert admin_html =~ "released /sets"
    assert admin_html =~ "No queue-worthy signals"
    assert admin_html =~ "Queued plain snapshot work as Snapshot refresh job"
    assert admin_html =~ "Reused existing snapshot work with Snapshot refresh job"
    assert admin_html =~ "Skipped queueing new snapshot work."
    assert admin_html =~ "Failed closed and did not queue snapshot work."
    assert admin_html =~ ~p"/admin/jobs/#{queued_evaluation.snapshot_job_id}"
    assert queued_evaluation.snapshot_job_id == reused_evaluation.snapshot_job_id
  end

  test "smart-signal subsection degrades honestly when the loader raises", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)
    put_admin_live_catalog_signal_loader(fn _opts -> raise "forced smart-signal failure" end)

    {:ok, admin_live, admin_html} = live(conn, ~p"/admin")

    assert has_element?(admin_live, "#admin-card-data-smart-signals-degraded-state")

    assert admin_html =~
             "Smart-signal evidence could not be loaded. Do not trust this subsection until the seam recovers. Snapshot controls and refresh-job history remain usable."

    assert admin_html =~ "Queue snapshot refresh"
    assert admin_html =~ "No persisted catalog refresh jobs have been recorded yet."
    refute has_element?(admin_live, "#admin-card-data-smart-signals-empty-state")
  end

  test "smart-signal subsection degrades honestly when the loader times out", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)
    put_admin_live_catalog_signal_timeout(5)

    put_admin_live_catalog_signal_loader(fn _opts ->
      Process.sleep(25)
      []
    end)

    {:ok, admin_live, admin_html} = live(conn, ~p"/admin")

    assert has_element?(admin_live, "#admin-card-data-smart-signals-degraded-state")

    assert admin_html =~
             "Smart-signal evidence could not be loaded. Do not trust this subsection until the seam recovers. Snapshot controls and refresh-job history remain usable."

    assert admin_html =~ "Queue local snapshot import"
    refute has_element?(admin_live, "#admin-card-data-smart-signals-empty-state")
  end

  test "malformed smart-signal summaries fail closed without rendering invalid job links", %{
    conn: conn
  } do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    put_admin_live_catalog_signal_loader(fn _opts ->
      [
        %{
          id: "malformed-row",
          decision: "bogus",
          reason_summary: %{download_uri: "/tmp/private-default-cards.json"},
          signal_keys: ["bulk_metadata_updated", 123],
          observed_bulk_size: -1,
          observed_set_codes: ["/tmp/private-sets.json"],
          snapshot_job_id: "bogus",
          evaluated_at: "not-a-datetime"
        },
        %{
          id: "queue-without-job",
          decision: "queue",
          reason_summary:
            "Scryfall default_cards metadata changed since the latest successful snapshot import.",
          signal_keys: ["bulk_metadata_updated"],
          observed_bulk_updated_at: ~U[2026-04-10 11:00:00Z],
          observed_bulk_size: 2_048,
          snapshot_job_id: nil,
          evaluated_at: ~U[2026-04-10 11:00:00Z]
        },
        %{
          id: "reuse-without-job",
          decision: "reuse",
          reason_summary: "Released /sets changed since the latest successful snapshot import.",
          signal_keys: ["released_set_delta"],
          observed_sets_updated_at: ~U[2026-04-10 11:05:00Z],
          observed_set_codes: ["tdm"],
          snapshot_job_id: "-1",
          evaluated_at: ~U[2026-04-10 11:05:00Z]
        }
      ]
    end)

    {:ok, admin_live, admin_html} = live(conn, ~p"/admin")

    assert has_element?(admin_live, "#admin-card-data-smart-signal-malformed-row")

    assert has_element?(
             admin_live,
             "#admin-card-data-smart-signal-decision-malformed-row",
             "Unavailable"
           )

    assert admin_html =~ "Stored smart-signal evidence was malformed for this row."
    assert admin_html =~ "Queued plain snapshot work, but linked job evidence is unavailable."
    assert admin_html =~ "Reused existing snapshot work, but linked job evidence is unavailable."
    refute admin_html =~ "/tmp/private-default-cards.json"
    refute admin_html =~ "/tmp/private-sets.json"
    refute admin_html =~ "/admin/jobs/"
  end

  test "admins see cross-domain refresh health cards with latest success, failures, and queue state",
       %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    synced_catalog_fixture()

    pricing_success_finished_at = ~U[2026-04-09 12:00:00Z]

    pricing_refresh_fixture(%{
      source_updated_at: pricing_success_finished_at,
      started_at: pricing_success_finished_at,
      finished_at: pricing_success_finished_at
    })

    assert {:ok, _queued_catalog_job} = Operations.enqueue_mtg_catalog_refresh(:seed)

    assert {:ok, catalog_failure_job} =
             Oban.insert(CatalogRefreshWorker.new(%{"source_kind" => "snapshot"}))

    catalog_failure_time = ~U[2026-04-09 13:00:00.000000Z]

    Repo.get!(Job, catalog_failure_job.id)
    |> Ecto.Changeset.change(%{
      state: "retryable",
      attempt: 1,
      scheduled_at: catalog_failure_time,
      attempted_at: catalog_failure_time,
      errors: [
        %{
          "at" => "2026-04-09T13:00:00Z",
          "attempt" => 1,
          "error" => "Snapshot payload could not be decoded."
        }
      ]
    })
    |> Repo.update!()

    catalog_import_fixture(%{
      oban_job_id: catalog_failure_job.id,
      status: "failed",
      started_at: catalog_failure_time,
      finished_at: catalog_failure_time,
      error_summary: "Snapshot payload could not be decoded."
    })

    queued_pricing_path = pricing_cards_fixture_path()
    failed_pricing_path = pricing_cards_fixture_path()

    assert {:ok, _queued_pricing_job} =
             Operations.enqueue_mtg_pricing_refresh(from_file: queued_pricing_path)

    assert {:ok, failed_pricing_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => failed_pricing_path}))

    pricing_failure_time = ~U[2026-04-09 14:00:00.000000Z]

    Repo.get!(Job, failed_pricing_job.id)
    |> Ecto.Changeset.change(%{
      state: "retryable",
      attempt: 1,
      scheduled_at: pricing_failure_time,
      attempted_at: pricing_failure_time,
      errors: [
        %{
          "at" => "2026-04-09T14:00:00Z",
          "attempt" => 1,
          "error" => "Pricing refresh payload failed validation."
        }
      ]
    })
    |> Repo.update!()

    pricing_refresh_fixture(%{
      oban_job_id: failed_pricing_job.id,
      status: "failed",
      started_at: pricing_failure_time,
      finished_at: pricing_failure_time,
      error_summary: "Pricing refresh payload failed validation."
    })

    {:ok, admin_live, admin_html} = live(conn, ~p"/admin")

    assert has_element?(admin_live, "#admin-refresh-health-card-card_data", "Snapshot refresh")
    assert has_element?(admin_live, "#admin-refresh-health-card-pricing", "Pricing refresh")
    assert admin_html =~ "Latest successful snapshot refresh"
    assert admin_html =~ "Latest successful pricing refresh"
    assert admin_html =~ "1 open failure needs operator attention."
    assert admin_html =~ "1 queued"
    assert admin_html =~ "Snapshot payload could not be decoded."
    assert admin_html =~ "Pricing refresh payload failed validation."

    assert has_element?(
             admin_live,
             "#admin-refresh-health-failure-card_data-#{catalog_failure_job.id}"
           )

    assert has_element?(
             admin_live,
             "#admin-refresh-health-failure-pricing-#{failed_pricing_job.id}"
           )
  end

  test "admins see usage summaries and recent activity from product events and analytics snapshots",
       %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    product_user = user_fixture()
    analytics_user = user_fixture()
    product_scope = user_scope_fixture(product_user)
    analytics_scope = user_scope_fixture(analytics_user)
    conn = log_in_user(conn, admin_user)

    print =
      catalog_print_fixture(%{
        name: "Growth Spiral",
        set_code: "RNA",
        collector_number: "178",
        prices: %{
          "usd" => "2.50",
          "usd_foil" => "4.50",
          "usd_etched" => nil,
          "eur" => nil,
          "eur_foil" => nil,
          "tix" => nil
        }
      })

    mtg_card_fixture(analytics_scope, %{catalog_print: print, quantity: 2, notes: "usage"})
    card_fixture(product_scope, %{name: "Charmander", quantity: 1, notes: "usage"})
    clear_snapshots_for_user(product_scope)
    clear_snapshots_for_user(analytics_scope)

    assert {:ok, product_event} =
             Instrumentation.track_collection_card_created(product_scope,
               acquisition_context: :pack,
               surface: :card_form,
               device_class: :mobile,
               card_id: Ecto.UUID.generate(),
               catalog_print_id: Ecto.UUID.generate(),
               quantity: 1
             )

    assert {:ok, _value_event} =
             Instrumentation.track_value_surface_engaged(
               analytics_scope,
               :collection_overview,
               surface: :collection_index,
               device_class: :desktop
             )

    assert {:ok, %{snapshot: analytics_snapshot}} =
             Analytics.capture_current_day(analytics_scope,
               snapshot_date: Date.utc_today(),
               source: :analytics_page
             )

    assert {:ok, %{snapshot: _collection_snapshot}} =
             Analytics.capture_current_day(product_scope,
               snapshot_date: Date.add(Date.utc_today(), -1),
               source: :collection_update
             )

    {:ok, admin_live, admin_html} = live(conn, ~p"/admin")

    assert admin_html =~ "2 product events across 2 users in the last 7 days."
    assert admin_html =~ "2 daily snapshot rows refreshed across 2 users in the last 7 days."
    assert has_element?(admin_live, "#admin-usage-activity-product-event-#{product_event.id}")

    assert has_element?(
             admin_live,
             "#admin-usage-activity-analytics-snapshot-#{analytics_snapshot.id}"
           )

    refute has_element?(admin_live, "#admin-usage-activity-empty")
    assert admin_html =~ "Collection card saved"
    assert admin_html =~ "Card form • Pack • Mobile"
    assert admin_html =~ "Analytics snapshot refreshed"
    assert admin_html =~ "Analytics page • Snapshot date #{Date.to_iso8601(Date.utc_today())}"
    assert admin_html =~ "$5.00"
  end

  test "usage section degrades honestly when one telemetry seam fails closed", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    usage_user = user_fixture()
    usage_scope = user_scope_fixture(usage_user)
    conn = log_in_user(conn, admin_user)

    previous_config = Application.get_env(:grimoire, GrimoireWeb.AdminLive.Index, [])

    Application.put_env(
      :grimoire,
      GrimoireWeb.AdminLive.Index,
      Keyword.put(
        previous_config,
        :instrumentation_module,
        GrimoireWeb.AdminLiveTest.FailingInstrumentation
      )
    )

    on_exit(fn ->
      Application.put_env(:grimoire, GrimoireWeb.AdminLive.Index, previous_config)
    end)

    card_fixture(usage_scope, %{name: "Squirtle", quantity: 1, notes: "degraded"})

    assert {:ok, %{snapshot: snapshot}} =
             Analytics.capture_current_day(usage_scope,
               snapshot_date: Date.utc_today(),
               source: :analytics_page
             )

    {:ok, admin_live, admin_html} = live(conn, ~p"/admin")

    assert has_element?(admin_live, "#admin-usage-degraded-state")

    assert admin_html =~
             "Product events could not be loaded. The remaining usage data is still shown below."

    assert admin_html =~
             "Collection-interaction telemetry is unavailable right now. Inspect server logs before trusting this card."

    assert admin_html =~ "1 daily snapshot row refreshed across 1 user in the last 7 days."
    assert has_element?(admin_live, "#admin-usage-activity-analytics-snapshot-#{snapshot.id}")
  end

  test "admins can retry and cancel eligible refresh jobs from /admin", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    assert {:ok, retryable_catalog_job} =
             Oban.insert(CatalogRefreshWorker.new(%{"source_kind" => "snapshot"}))

    transition_job!(retryable_catalog_job, %{
      state: "retryable",
      attempt: 1,
      max_attempts: 1,
      scheduled_at: ~U[2026-04-09 16:00:00.000000Z],
      attempted_at: ~U[2026-04-09 16:00:00.000000Z],
      errors: [%{"attempt" => 1, "error" => "Snapshot payload failed validation."}]
    })

    assert {:ok, scheduled_pricing_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => pricing_cards_fixture_path()}))

    transition_job!(scheduled_pricing_job, %{
      state: "scheduled",
      scheduled_at: ~U[2026-04-09 16:05:00.000000Z]
    })

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    assert has_element?(admin_live, "#admin-refresh-job-retry-#{retryable_catalog_job.id}")
    assert has_element?(admin_live, "#admin-refresh-job-cancel-#{scheduled_pricing_job.id}")

    retry_html =
      render_click(element(admin_live, "#admin-refresh-job-retry-#{retryable_catalog_job.id}"))

    assert retry_html =~
             "Retried Snapshot refresh job ##{retryable_catalog_job.id}. It is queued again."

    refute has_element?(admin_live, "#admin-refresh-job-retry-#{retryable_catalog_job.id}")
    assert Repo.get!(Job, retryable_catalog_job.id).state == "available"

    cancel_html =
      render_click(element(admin_live, "#admin-refresh-job-cancel-#{scheduled_pricing_job.id}"))

    assert cancel_html =~
             "Cancelled Pricing refresh job ##{scheduled_pricing_job.id} before it started."

    refute has_element?(admin_live, "#admin-refresh-job-cancel-#{scheduled_pricing_job.id}")
    assert Repo.get!(Job, scheduled_pricing_job.id).state == "cancelled"
  end

  test "admin refresh job actions fail closed and log when state changed after page load", %{
    conn: conn
  } do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    assert {:ok, job} = Oban.insert(CatalogRefreshWorker.new(%{"source_kind" => "snapshot"}))

    transition_job!(job, %{
      state: "retryable",
      attempt: 1,
      max_attempts: 1,
      scheduled_at: ~U[2026-04-09 17:00:00.000000Z],
      attempted_at: ~U[2026-04-09 17:00:00.000000Z],
      errors: [%{"attempt" => 1, "error" => "Snapshot payload failed validation."}]
    })

    {:ok, admin_live, _admin_html} = live(conn, ~p"/admin")

    assert has_element?(admin_live, "#admin-refresh-job-retry-#{job.id}")

    transition_job!(job, %{
      state: "completed",
      completed_at: ~U[2026-04-09 17:05:00.000000Z]
    })

    log =
      capture_log(fn ->
        denied_html = render_click(element(admin_live, "#admin-refresh-job-retry-#{job.id}"))

        assert denied_html =~
                 "Retry is only available for retryable or discarded jobs. Snapshot refresh job ##{job.id} is currently completed."
      end)

    assert log =~ "admin refresh job action=retry outcome=denied"
    assert log =~ "actor_id=#{admin_user.id}"
    assert log =~ "job_id=#{job.id}"
    refute has_element?(admin_live, "#admin-refresh-job-retry-#{job.id}")
    assert Repo.get!(Job, job.id).state == "completed"
  end

  test "admins can inspect and control a pricing refresh job from /admin/jobs/:id", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    assert {:ok, job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => pricing_cards_fixture_path()}))

    transition_job!(job, %{
      state: "scheduled",
      scheduled_at: ~U[2026-04-09 18:00:00.000000Z]
    })

    {:ok, show_live, show_html} = live(conn, ~p"/admin/jobs/#{job.id}")

    assert show_html =~ "Pricing refresh"
    assert show_html =~ "Linked pricing refresh"
    assert show_html =~ "No linked pricing refresh row exists yet."
    assert has_element?(show_live, "#admin-job-show-cancel-#{job.id}")

    cancel_html = render_click(element(show_live, "#admin-job-show-cancel-#{job.id}"))

    assert cancel_html =~ "Cancelled Pricing refresh job ##{job.id} before it started."
    assert cancel_html =~ "No safe operator actions are available while this job is cancelled."
    assert Repo.get!(Job, job.id).state == "cancelled"
  end

  test "non-admin users do not see the Admin nav entry and are redirected away from /admin", %{
    conn: conn
  } do
    user = user_fixture()
    conn = log_in_user(conn, user)

    {:ok, _cards_live, cards_html} = live(conn, ~p"/cards")

    refute cards_html =~ ~p"/admin"

    assert {:error, redirect} = live(conn, ~p"/admin")

    case redirect do
      {:redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/cards"
        assert flash["error"] =~ "internal admin"

      {:live_redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/cards"
        assert flash["error"] =~ "internal admin"
    end
  end

  test "anonymous users are redirected to login when they try to open /admin", %{conn: conn} do
    assert {:error, redirect} = live(conn, ~p"/admin")

    case redirect do
      {:redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/users/log-in"
        assert flash["error"] == "You must log in to access this page."

      {:live_redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/users/log-in"
        assert flash["error"] == "You must log in to access this page."
    end
  end

  test "admins can inspect a real persisted catalog refresh job", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    assert {:ok, job} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot,
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path(),
               force: true
             )

    assert %{success: 1} = Oban.drain_queue(queue: :catalog_refresh)

    {:ok, _index_live, index_html} = live(conn, ~p"/admin")
    assert index_html =~ "Snapshot refresh"
    assert index_html =~ "Completed"
    assert index_html =~ ~p"/admin/jobs/#{job.id}"

    {:ok, _show_live, show_html} = live(conn, ~p"/admin/jobs/#{job.id}")

    assert show_html =~ "Snapshot refresh"
    assert show_html =~ "admin-job-show-#{job.id}"
    assert show_html =~ "Queue, state, attempts, timestamps"
    assert show_html =~ "catalog_refresh"
    assert show_html =~ "Completed"
    assert show_html =~ "Linked catalog import"
    assert show_html =~ "Cards source updated"
    assert show_html =~ "Sets source updated"
    assert show_html =~ "Cards source rows"
    assert show_html =~ "Oracle cards"
    assert show_html =~ "Prints"
    assert show_html =~ "Sets"
    assert show_html =~ "Skipped rows"
  end

  test "admins can inspect warning and failure detail for a catalog refresh job", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    assert {:ok, job} = Operations.enqueue_mtg_catalog_refresh(:snapshot, force: true)

    scheduled_at = ~U[2026-04-09 12:00:00.000000Z]
    attempted_at = ~U[2026-04-09 12:05:00.000000Z]
    source_updated_at = ~U[2026-04-08 09:00:00Z]
    sets_updated_at = ~U[2026-04-08 09:01:00Z]

    Repo.get!(Job, job.id)
    |> Ecto.Changeset.change(
      state: "retryable",
      attempt: 1,
      scheduled_at: scheduled_at,
      attempted_at: attempted_at,
      errors: [
        %{
          "at" => "2026-04-09T12:05:30Z",
          "attempt" => 1,
          "error" => "Worker process exited while importing the snapshot payload."
        }
      ]
    )
    |> Repo.update!()

    catalog_import_fixture(%{
      oban_job_id: job.id,
      status: "failed",
      source_updated_at: source_updated_at,
      sets_updated_at: sets_updated_at,
      started_at: attempted_at,
      finished_at: ~U[2026-04-09 12:06:00Z],
      card_count: 12,
      oracle_count: 10,
      print_count: 12,
      set_count: 4,
      skipped_count: 1,
      warning_summary: "Skipped one malformed card row while preserving the remaining import.",
      error_summary: "Bulk data payload could not be decoded after the malformed row."
    })

    {:ok, _show_live, show_html} = live(conn, ~p"/admin/jobs/#{job.id}")

    assert show_html =~ "Cards source updated"
    assert show_html =~ "Sets source updated"
    assert show_html =~ "2026-04-08 09:00:00Z"
    assert show_html =~ "2026-04-08 09:01:00Z"
    assert show_html =~ "Skipped rows"
    assert show_html =~ "Import warning summary"
    assert show_html =~ "Skipped one malformed card row while preserving the remaining import."
    assert show_html =~ "Failure details"
    assert show_html =~ "Import audit failure"
    assert show_html =~ "Bulk data payload could not be decoded after the malformed row."
    assert show_html =~ "Job execution failure"
    assert show_html =~ "Worker process exited while importing the snapshot payload."
  end

  test "missing job ids fail closed with redirect and flash", %{conn: conn} do
    admin_user = user_fixture(%{is_admin: true})
    conn = log_in_user(conn, admin_user)

    assert {:error, redirect} = live(conn, ~p"/admin/jobs/999999")

    case redirect do
      {:redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/admin"
        assert flash["error"] == "Refresh job not found."

      {:live_redirect, %{to: path, flash: flash}} ->
        assert path == ~p"/admin"
        assert flash["error"] == "Refresh job not found."
    end
  end

  defp clear_snapshots_for_user(scope) do
    from(snapshot in Snapshot, where: snapshot.user_id == ^scope.user.id)
    |> Repo.delete_all()
  end

  defp put_admin_live_config(key, value) do
    admin_live_config = Application.get_env(:grimoire, GrimoireWeb.AdminLive.Index, [])

    Application.put_env(
      :grimoire,
      GrimoireWeb.AdminLive.Index,
      Keyword.put(admin_live_config, key, value)
    )
  end

  defp put_admin_live_catalog_signal_loader(loader) when is_function(loader, 1) do
    put_admin_live_config(:catalog_signal_loader, loader)
  end

  defp put_admin_live_catalog_signal_timeout(timeout_ms) when is_integer(timeout_ms) do
    put_admin_live_config(:catalog_signal_load_timeout_ms, timeout_ms)
  end

  defp catalog_signal_evaluation_attrs(decision, now, overrides) do
    defaults = %{
      decision: decision,
      signal_keys: [],
      reason_summary: "No queue-worthy Scryfall signal changes were detected.",
      error_summary: nil,
      observed_bulk_updated_at: now,
      observed_bulk_size: 2_048,
      observed_sets_updated_at: now,
      observed_set_codes: [],
      evaluated_at: now,
      snapshot_job_id: nil
    }

    Enum.into(overrides, defaults)
  end

  defp transition_job!(job, attrs) do
    Job
    |> Repo.get!(job.id)
    |> Ecto.Changeset.change(attrs)
    |> Repo.update!()
  end
end
