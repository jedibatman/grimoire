defmodule Grimoire.OperationsTest do
  use Grimoire.DataCase
  use Oban.Testing, repo: Grimoire.Repo

  import Grimoire.CatalogFixtures

  alias Grimoire.Catalog
  alias Grimoire.Catalog.{Import, PricingRefresh, Print, RefreshSignalEvaluation}
  alias Grimoire.Operations
  alias Grimoire.Operations.JobSummary

  alias Grimoire.Operations.Workers.{
    CatalogRefreshWorker,
    CatalogSignalWorker,
    PricingRefreshWorker
  }

  alias Oban.Job
  alias Oban.Plugins.Cron

  test "enqueue_mtg_catalog_refresh/2 persists a unique catalog refresh job without running it inline" do
    expanded_cards_path = Path.expand(default_cards_fixture_path())
    expanded_sets_path = Path.expand(sets_fixture_path())

    assert {:ok, first_job} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot,
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path(),
               force: true
             )

    assert first_job.state == "available"
    refute first_job.conflict?

    assert_enqueued(
      worker: CatalogRefreshWorker,
      queue: :catalog_refresh,
      args: %{
        "source_kind" => "snapshot",
        "force" => true,
        "from_file" => expanded_cards_path,
        "sets_from_file" => expanded_sets_path
      }
    )

    assert Repo.aggregate(Import, :count, :id) == 0

    assert {:ok, second_job} =
             Operations.enqueue_mtg_catalog_refresh("snapshot",
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path()
             )

    assert second_job.conflict?
    assert second_job.id == first_job.id
    assert Repo.aggregate(Job, :count, :id) == 1
  end

  test "drain_queue completes a snapshot refresh and links the catalog import to the Oban job" do
    assert {:ok, enqueued_job} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot,
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path(),
               force: true
             )

    assert %{success: 1, failure: 0, cancelled: 0} = Oban.drain_queue(queue: :catalog_refresh)

    job = Repo.get!(Job, enqueued_job.id)

    assert job.state == "completed"
    assert job.attempt == 1
    assert job.completed_at

    import =
      Repo.one!(
        from import in Import,
          where: import.oban_job_id == ^job.id,
          order_by: [desc: import.inserted_at],
          limit: 1
      )

    assert import.status == "completed"
    assert import.source_kind == "snapshot"
    assert import.selection == Catalog.full_catalog_selection()
    assert import.card_count == 5
    assert import.oracle_count == 4
    assert import.print_count == 5
    assert import.set_count == 10
    assert import.oban_job_id == job.id
  end

  test "drain_queue preserves retryable job state and failed import audit data on import errors" do
    invalid_cards_path = temp_fixture_path!("not-json")

    assert {:ok, enqueued_job} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot,
               from_file: invalid_cards_path,
               sets_from_file: sets_fixture_path(),
               force: true
             )

    assert %{success: 0, failure: 1} = Oban.drain_queue(queue: :catalog_refresh)

    job = Repo.get!(Job, enqueued_job.id)

    assert job.state == "retryable"
    assert job.attempt == 1
    assert job.attempted_at
    assert job.scheduled_at
    assert job.errors != []

    import =
      Repo.one!(
        from import in Import,
          where: import.oban_job_id == ^job.id,
          order_by: [desc: import.inserted_at],
          limit: 1
      )

    assert import.status == "failed"
    assert import.error_summary
    assert import.oban_job_id == job.id
  end

  test "malformed worker args cancel the job without calling the catalog import path" do
    assert {:ok, enqueued_job} =
             Oban.insert(CatalogRefreshWorker.new(%{"source_kind" => "bogus"}))

    assert %{success: 0, cancelled: 1} = Oban.drain_queue(queue: :catalog_refresh)

    job = Repo.get!(Job, enqueued_job.id)

    assert job.state == "cancelled"
    assert Repo.aggregate(Import, :count, :id) == 0
  end

  test "enqueue_mtg_catalog_refresh/2 rejects unsupported sources and bad file paths" do
    assert {:error, changeset} = Operations.enqueue_mtg_catalog_refresh(:pokemon)
    assert "is invalid" in errors_on(changeset).source_kind

    assert {:error, changeset} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot, from_file: "   ")

    assert "can't be blank" in errors_on(changeset).from_file

    assert {:error, changeset} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot, from_file: "missing-file.json")

    assert "must point to an existing file" in errors_on(changeset).from_file
  end

  test "seed refresh jobs can noop cleanly without creating an extra audit row" do
    with_seed_fixture(fn ->
      assert {:ok, first_job} = Operations.enqueue_mtg_catalog_refresh(:seed, force: true)
      assert %{success: 1} = Oban.drain_queue(queue: :catalog_refresh)
      assert Repo.get!(Job, first_job.id).state == "completed"
      assert Repo.aggregate(Import, :count, :id) == 1

      assert {:ok, second_job} = Operations.enqueue_mtg_catalog_refresh(:seed)
      assert %{success: 1} = Oban.drain_queue(queue: :catalog_refresh)
      assert Repo.get!(Job, second_job.id).state == "completed"
      assert Repo.aggregate(Import, :count, :id) == 1
    end)
  end

  test "job summaries normalize queue state, conflict status, and linked import outcomes" do
    assert {:ok, enqueued_job} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot,
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path(),
               force: true
             )

    queued_summary = Operations.summarize_job(enqueued_job)

    assert queued_summary.domain == "card_data"
    assert queued_summary.operation == "catalog_refresh"
    assert queued_summary.operation_label == "Snapshot refresh"
    assert queued_summary.queue == "catalog_refresh"
    assert queued_summary.state == "available"
    assert queued_summary.state_label == "Queued"
    refute queued_summary.conflict
    assert queued_summary.import_status == nil

    assert {:ok, duplicate_job} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot,
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path()
             )

    duplicate_summary = Operations.summarize_job(duplicate_job)
    assert duplicate_summary.conflict
    assert duplicate_summary.id == queued_summary.id

    assert %{success: 1} = Oban.drain_queue(queue: :catalog_refresh)

    {:ok, completed_summary} = Operations.get_job_summary(enqueued_job.id)

    assert completed_summary.state == "completed"
    assert completed_summary.state_label == "Completed"
    assert completed_summary.import_status == "completed"
    assert completed_summary.import_card_count == 5
    assert completed_summary.import_oracle_count == 4
    assert completed_summary.import_print_count == 5
    assert completed_summary.import_set_count == 10
    assert completed_summary.import_skipped_count == 0
    assert %DateTime{} = completed_summary.import_source_updated_at
    assert %DateTime{} = completed_summary.import_sets_updated_at

    [recent_summary | _rest] = Operations.list_recent_job_summaries(limit: 1)
    assert recent_summary.id == completed_summary.id
  end

  test "get_job_summary/1 rejects malformed ids and missing jobs" do
    assert {:error, :invalid_job_id} = Operations.get_job_summary("not-a-job")
    assert {:error, :not_found} = Operations.get_job_summary(999_999)
  end

  test "mtg_catalog_snapshot_refresh_crontab/0 exposes the configured weekly snapshot cadence" do
    assert Operations.mtg_catalog_snapshot_refresh_cron() == "@weekly"

    assert Operations.mtg_catalog_snapshot_refresh_crontab() == [
             {"@weekly", CatalogRefreshWorker, args: %{source_kind: "snapshot"}}
           ]

    assert {:ok, _expression} = Cron.parse(Operations.mtg_catalog_snapshot_refresh_cron())
    assert :ok = Cron.validate(crontab: Operations.mtg_catalog_snapshot_refresh_crontab())
  end

  test "mtg_catalog_snapshot_freshness/1 exposes the latest successful snapshot import metadata" do
    now = ~U[2026-04-09 12:00:00Z]
    snapshot_finished_at = DateTime.add(now, -(6 * 24 * 60 * 60), :second)
    seed_finished_at = DateTime.add(now, -3_600, :second)

    snapshot_import =
      catalog_import_fixture(%{
        source_kind: "snapshot",
        source_updated_at: snapshot_finished_at,
        sets_updated_at: snapshot_finished_at,
        oracle_count: 3,
        print_count: 4,
        set_count: 9,
        started_at: snapshot_finished_at,
        finished_at: snapshot_finished_at
      })

    catalog_import_fixture(%{
      source_kind: "seed",
      source_updated_at: seed_finished_at,
      sets_updated_at: seed_finished_at,
      oracle_count: 99,
      print_count: 99,
      set_count: 99,
      started_at: seed_finished_at,
      finished_at: seed_finished_at
    })

    freshness = Operations.mtg_catalog_snapshot_freshness(now: now)

    assert freshness.status == :fresh
    assert freshness.import_id == snapshot_import.id
    assert freshness.import_status == "completed"
    assert freshness.source_kind == "snapshot"
    assert freshness.last_refreshed_at == snapshot_finished_at
    assert freshness.stale_at == DateTime.add(snapshot_finished_at, 7 * 24 * 60 * 60, :second)
    assert freshness.stale_after_seconds == 7 * 24 * 60 * 60
    assert freshness.source_updated_at == snapshot_finished_at
    assert freshness.sets_updated_at == snapshot_finished_at
    assert freshness.oracle_count == 3
    assert freshness.print_count == 4
    assert freshness.set_count == 9
  end

  test "mtg_catalog_snapshot_freshness/1 stays missing without a successful snapshot import" do
    recent_time = ~U[2026-04-09 11:00:00Z]

    catalog_import_fixture(%{
      source_kind: "seed",
      source_updated_at: recent_time,
      sets_updated_at: recent_time,
      started_at: recent_time,
      finished_at: recent_time
    })

    catalog_import_fixture(%{
      source_kind: "snapshot",
      status: "failed",
      source_updated_at: recent_time,
      sets_updated_at: recent_time,
      started_at: recent_time,
      finished_at: recent_time
    })

    assert %{status: :missing} =
             freshness = Operations.mtg_catalog_snapshot_freshness(now: recent_time)

    assert freshness.import_id == nil
    assert freshness.import_status == nil
    assert freshness.source_kind == nil
    assert freshness.last_refreshed_at == nil
    assert freshness.source_updated_at == nil
  end

  test "run_mtg_catalog_refresh_signals/1 persists a skipped evaluation when no snapshot baseline exists" do
    now = ~U[2026-04-10 09:00:00Z]

    assert {:ok, evaluation} = Operations.run_mtg_catalog_refresh_signals(now: now)

    assert evaluation.decision == "skip"
    assert evaluation.snapshot_job_id == nil
    assert evaluation.reason_summary =~ "No successful snapshot baseline"
    assert Repo.aggregate(Job, :count, :id) == 0

    [summary] = Operations.list_recent_catalog_signal_evaluation_summaries(limit: 1)
    assert summary.id == evaluation.id
    assert summary.decision == "skip"
    assert summary.snapshot_job == nil
  end

  test "run_mtg_catalog_refresh_signals/1 queues plain snapshot work and records linked job evidence" do
    now = ~U[2026-04-10 10:00:00Z]

    assert {:ok, evaluation} =
             Operations.run_mtg_catalog_refresh_signals(
               now: now,
               signal_evaluator: fn _opts -> queue_signal_evaluation_attrs(now) end
             )

    assert evaluation.decision == "queue"
    assert is_integer(evaluation.snapshot_job_id)

    snapshot_job = Repo.get!(Job, evaluation.snapshot_job_id)
    assert snapshot_job.queue == "catalog_refresh"
    assert snapshot_job.state == "available"
    assert snapshot_job.args["source_kind"] == "snapshot"
    refute Map.has_key?(snapshot_job.args, "from_file")
    refute Map.has_key?(snapshot_job.args, "sets_from_file")

    [summary] = Operations.list_recent_catalog_signal_evaluation_summaries(limit: 1)
    assert summary.id == evaluation.id
    assert summary.snapshot_job_id == snapshot_job.id
    assert summary.snapshot_job.id == snapshot_job.id
    assert summary.snapshot_job.operation_label == "Snapshot refresh"
    assert summary.snapshot_job.state == "available"
  end

  test "run_mtg_catalog_refresh_signals/1 records reuse without rewriting existing snapshot job args" do
    now = ~U[2026-04-10 11:00:00Z]
    expanded_cards_path = Path.expand(default_cards_fixture_path())
    expanded_sets_path = Path.expand(sets_fixture_path())

    assert {:ok, existing_job} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot,
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path(),
               force: true
             )

    assert {:ok, evaluation} =
             Operations.run_mtg_catalog_refresh_signals(
               now: now,
               signal_evaluator: fn _opts -> queue_signal_evaluation_attrs(now) end
             )

    assert evaluation.decision == "reuse"
    assert evaluation.snapshot_job_id == existing_job.id
    assert Repo.aggregate(Job, :count, :id) == 1

    reused_job = Repo.get!(Job, existing_job.id)

    assert reused_job.args == %{
             "source_kind" => "snapshot",
             "force" => true,
             "from_file" => expanded_cards_path,
             "sets_from_file" => expanded_sets_path
           }
  end

  test "run_mtg_catalog_refresh_signals/1 persists failed evaluations when the evaluator raises" do
    now = ~U[2026-04-10 12:00:00Z]

    assert {:ok, evaluation} =
             Operations.run_mtg_catalog_refresh_signals(
               now: now,
               signal_evaluator: fn _opts -> raise "signal boom" end
             )

    assert evaluation.decision == "failed"
    assert evaluation.snapshot_job_id == nil
    assert evaluation.reason_summary == "Smart-signal evaluation raised unexpectedly."
    assert evaluation.error_summary == "signal boom"
    assert Repo.aggregate(Job, :count, :id) == 0
  end

  test "run_mtg_catalog_refresh_signals/1 rejects malformed evaluation results before queueing snapshot work" do
    now = ~U[2026-04-10 13:00:00Z]

    assert {:ok, evaluation} =
             Operations.run_mtg_catalog_refresh_signals(
               now: now,
               signal_evaluator: fn _opts -> %{decision: "queue", reason_summary: 123} end
             )

    assert evaluation.decision == "failed"
    assert evaluation.snapshot_job_id == nil
    assert evaluation.reason_summary == "Smart-signal evaluation returned an invalid result."
    assert evaluation.error_summary == "reason_summary must be a non-empty string"
    assert Repo.aggregate(Job, :count, :id) == 0
  end

  test "RefreshSignalEvaluation changeset rejects invalid decisions and missing linked snapshot jobs" do
    now = ~U[2026-04-10 14:00:00Z]

    assert {:error, changeset} =
             %RefreshSignalEvaluation{}
             |> RefreshSignalEvaluation.changeset(%{
               decision: "bogus",
               reason_summary: "bad decision",
               evaluated_at: now
             })
             |> Repo.insert()

    assert "is invalid" in errors_on(changeset).decision

    assert {:error, changeset} =
             %RefreshSignalEvaluation{}
             |> RefreshSignalEvaluation.changeset(%{
               decision: "queue",
               reason_summary: "queue-worthy drift",
               evaluated_at: now
             })
             |> Repo.insert()

    assert "can't be blank" in errors_on(changeset).snapshot_job_id
  end

  test "mtg_catalog_signal_crontab/0 exposes the configured daily smart-signal cadence" do
    assert Operations.mtg_catalog_signal_cron() == "@daily"
    assert Operations.mtg_catalog_signal_crontab() == [{"@daily", CatalogSignalWorker}]
    assert {:ok, _expression} = Cron.parse(Operations.mtg_catalog_signal_cron())
    assert :ok = Cron.validate(crontab: Operations.mtg_catalog_signal_crontab())
  end

  test "CatalogSignalWorker drains directly in test mode and persists linked evaluation evidence" do
    now = ~U[2026-04-10 15:00:00Z]

    with_catalog_signal_evaluator(fn _opts -> queue_signal_evaluation_attrs(now) end, fn ->
      assert {:ok, enqueued_job} = Oban.insert(CatalogSignalWorker.new(%{}))

      assert %{success: 1, failure: 0, cancelled: 0} = Oban.drain_queue(queue: :catalog_signal)

      assert Repo.get!(Job, enqueued_job.id).state == "completed"

      evaluation =
        Repo.one!(
          from evaluation in RefreshSignalEvaluation,
            order_by: [desc: evaluation.inserted_at],
            limit: 1
        )

      assert evaluation.decision == "queue"
      assert is_integer(evaluation.snapshot_job_id)

      snapshot_job = Repo.get!(Job, evaluation.snapshot_job_id)
      assert snapshot_job.queue == "catalog_refresh"
      assert snapshot_job.args["source_kind"] == "snapshot"
      refute Map.has_key?(snapshot_job.args, "from_file")
      refute Map.has_key?(snapshot_job.args, "sets_from_file")
    end)
  end

  test "CatalogSignalWorker cancels malformed job args" do
    assert {:ok, enqueued_job} = Oban.insert(CatalogSignalWorker.new(%{"mode" => "bogus"}))

    assert %{success: 0, failure: 0, cancelled: 1} = Oban.drain_queue(queue: :catalog_signal)

    assert Repo.get!(Job, enqueued_job.id).state == "cancelled"
    assert Repo.aggregate(RefreshSignalEvaluation, :count, :id) == 0
  end

  test "mtg_pricing_refresh_crontab/0 exposes the configured daily pricing cadence" do
    assert Operations.mtg_pricing_refresh_cron() == "@daily"
    assert Operations.mtg_pricing_refresh_crontab() == [{"@daily", PricingRefreshWorker}]
    assert {:ok, _expression} = Cron.parse(Operations.mtg_pricing_refresh_cron())
  end

  test "enqueue_mtg_pricing_refresh/1 persists a unique pricing refresh job without running it inline" do
    pricing_fixture_path = pricing_fixture_path!()
    synced_catalog_fixture()

    assert {:ok, first_job} =
             Operations.enqueue_mtg_pricing_refresh(from_file: pricing_fixture_path, force: true)

    assert first_job.state == "available"
    refute first_job.conflict?

    assert_enqueued(
      worker: PricingRefreshWorker,
      queue: :pricing_refresh,
      args: %{"force" => true, "from_file" => pricing_fixture_path}
    )

    assert Repo.aggregate(PricingRefresh, :count, :id) == 0

    assert {:ok, second_job} =
             Operations.enqueue_mtg_pricing_refresh(from_file: pricing_fixture_path)

    assert second_job.conflict?
    assert second_job.id == first_job.id
    assert Repo.aggregate(Job, :count, :id) == 1
  end

  test "drain_queue completes a pricing refresh and updates print pricing without creating a new catalog import" do
    synced_catalog_fixture()
    pricing_fixture_path = pricing_fixture_path!()

    assert {:ok, enqueued_job} =
             Operations.enqueue_mtg_pricing_refresh(from_file: pricing_fixture_path, force: true)

    assert %{success: 1, failure: 0, cancelled: 0} = Oban.drain_queue(queue: :pricing_refresh)

    job = Repo.get!(Job, enqueued_job.id)

    assert job.state == "completed"
    assert job.attempt == 1
    assert job.completed_at

    refresh =
      Repo.one!(
        from refresh in PricingRefresh,
          where: refresh.oban_job_id == ^job.id,
          order_by: [desc: refresh.inserted_at],
          limit: 1
      )

    assert refresh.status == "completed"
    assert refresh.matched_print_count == 5
    assert refresh.updated_print_count == 1
    assert refresh.missing_print_count == 0
    assert refresh.oban_job_id == job.id
    assert Catalog.latest_pricing_refresh().id == refresh.id
    assert Catalog.latest_successful_pricing_refresh().id == refresh.id

    assert Repo.aggregate(Import, :count, :id) == 1

    assert %Print{} = print = Repo.get!(Print, "00000000-0000-0000-0000-000000000146")
    assert Decimal.new("3.21") == print.price_usd
    assert Decimal.new("6.54") == print.price_usd_foil
    assert Decimal.new("2.75") == print.price_eur
    assert Decimal.new("0.44") == print.price_tix
    assert print.is_nonfoil_available
    assert print.is_foil_available
    refute print.is_etched_available
    assert get_in(print.payload, ["prices", "usd"]) == "3.21"
  end

  test "drain_queue prices source chunks and reports local prints missing from the source" do
    synced_catalog_fixture()
    pricing_fixture_path = partial_pricing_fixture_path!()

    assert {:ok, enqueued_job} =
             Operations.enqueue_mtg_pricing_refresh(from_file: pricing_fixture_path, force: true)

    assert %{success: 1, failure: 0, cancelled: 0} = Oban.drain_queue(queue: :pricing_refresh)

    job = Repo.get!(Job, enqueued_job.id)

    refresh =
      Repo.one!(
        from refresh in PricingRefresh,
          where: refresh.oban_job_id == ^job.id,
          order_by: [desc: refresh.inserted_at],
          limit: 1
      )

    assert refresh.status == "completed"
    assert refresh.matched_print_count == 4
    assert refresh.updated_print_count == 1
    assert refresh.missing_print_count == 1

    assert %Print{} = print = Repo.get!(Print, "00000000-0000-0000-0000-000000000146")
    assert Decimal.new("4.56") == print.price_usd
    assert get_in(print.payload, ["prices", "usd"]) == "4.56"

    refute Repo.get(Print, "11111111-1111-1111-1111-111111111111")
  end

  test "drain_queue preserves retryable pricing job state and failed refresh audit data on source errors" do
    synced_catalog_fixture()
    invalid_cards_path = temp_fixture_path!("not-json")

    assert {:ok, enqueued_job} =
             Operations.enqueue_mtg_pricing_refresh(from_file: invalid_cards_path, force: true)

    assert %{success: 0, failure: 1} = Oban.drain_queue(queue: :pricing_refresh)

    job = Repo.get!(Job, enqueued_job.id)

    assert job.state == "retryable"
    assert job.attempt == 1
    assert job.attempted_at
    assert job.scheduled_at
    assert job.errors != []

    refresh =
      Repo.one!(
        from refresh in PricingRefresh,
          where: refresh.oban_job_id == ^job.id,
          order_by: [desc: refresh.inserted_at],
          limit: 1
      )

    assert refresh.status == "failed"
    assert refresh.error_summary
    assert refresh.oban_job_id == job.id
  end

  test "malformed pricing worker args cancel the job without creating refresh audit state" do
    assert {:ok, enqueued_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => "missing-file.json"}))

    assert %{success: 0, cancelled: 1} = Oban.drain_queue(queue: :pricing_refresh)

    job = Repo.get!(Job, enqueued_job.id)

    assert job.state == "cancelled"
    assert Repo.aggregate(PricingRefresh, :count, :id) == 0
  end

  test "discard_stale_refresh_jobs/1 discards orphaned executing pricing refresh jobs and fails linked audit rows" do
    now = ~U[2026-06-01 12:00:00.000000Z]
    stale_activity_at = ~U[2026-06-01 09:00:00.000000Z]
    recent_activity_at = ~U[2026-06-01 11:30:00.000000Z]
    stale_source_path = temp_fixture_path!("[]")
    recent_source_path = temp_fixture_path!("[]")

    assert {:ok, stale_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => stale_source_path}))

    transition_job!(stale_job, %{
      state: "executing",
      attempt: 1,
      scheduled_at: stale_activity_at,
      attempted_at: stale_activity_at
    })

    stale_refresh =
      pricing_refresh_fixture(%{
        status: "started",
        oban_job_id: stale_job.id,
        started_at: stale_activity_at,
        finished_at: nil
      })

    assert {:ok, recent_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => recent_source_path}))

    transition_job!(recent_job, %{
      state: "executing",
      attempt: 1,
      scheduled_at: recent_activity_at,
      attempted_at: recent_activity_at
    })

    assert {:ok, %{discarded_count: 1, job_ids: [stale_job.id]}} ==
             Operations.discard_stale_refresh_jobs(now: now, stale_after_seconds: 60 * 60)

    stale_job = Repo.get!(Job, stale_job.id)
    assert stale_job.state == "discarded"
    assert DateTime.compare(stale_job.discarded_at, now) == :eq
    assert [%{"error" => error_summary}] = stale_job.errors
    assert error_summary =~ "marked stale"

    stale_refresh = Repo.get!(PricingRefresh, stale_refresh.id)
    assert stale_refresh.status == "failed"
    assert stale_refresh.finished_at == DateTime.truncate(now, :second)
    assert stale_refresh.error_summary == error_summary

    assert Repo.get!(Job, recent_job.id).state == "executing"
  end

  test "pricing job summaries normalize queue state and linked refresh outcomes" do
    synced_catalog_fixture()
    pricing_fixture_path = pricing_fixture_path!()

    assert {:ok, enqueued_job} =
             Operations.enqueue_mtg_pricing_refresh(from_file: pricing_fixture_path, force: true)

    queued_summary = Operations.summarize_pricing_job(enqueued_job)

    assert queued_summary.domain == "pricing"
    assert queued_summary.domain_label == "Pricing"
    assert queued_summary.operation == "pricing_refresh"
    assert queued_summary.operation_label == "Pricing refresh"
    assert queued_summary.queue == "pricing_refresh"
    assert queued_summary.state == "available"
    assert queued_summary.state_label == "Queued"
    refute queued_summary.conflict
    assert queued_summary.pricing_refresh_status == nil

    assert %{success: 1} = Oban.drain_queue(queue: :pricing_refresh)

    {:ok, completed_summary} = Operations.get_pricing_job_summary(enqueued_job.id)

    assert completed_summary.state == "completed"
    assert completed_summary.state_label == "Completed"
    assert completed_summary.pricing_refresh_status == "completed"
    assert completed_summary.pricing_refresh_matched_print_count == 5
    assert completed_summary.pricing_refresh_updated_print_count == 1
    assert completed_summary.pricing_refresh_missing_print_count == 0

    [recent_summary | _rest] = Operations.list_recent_pricing_job_summaries(limit: 1)
    assert recent_summary.id == completed_summary.id
  end

  test "list_refresh_domain_summaries/1 returns bounded operator summaries across pricing and card data" do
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

    queued_pricing_path = pricing_fixture_path!()
    first_failed_pricing_path = pricing_fixture_path!()
    second_failed_pricing_path = pricing_fixture_path!()

    assert {:ok, _queued_pricing_job} =
             Operations.enqueue_mtg_pricing_refresh(from_file: queued_pricing_path)

    assert {:ok, first_failed_pricing_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => first_failed_pricing_path}))

    assert {:ok, second_failed_pricing_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => second_failed_pricing_path}))

    first_pricing_failure_time = ~U[2026-04-09 14:00:00.000000Z]
    second_pricing_failure_time = ~U[2026-04-09 15:00:00.000000Z]

    Repo.get!(Job, first_failed_pricing_job.id)
    |> Ecto.Changeset.change(%{
      state: "retryable",
      attempt: 1,
      scheduled_at: first_pricing_failure_time,
      attempted_at: first_pricing_failure_time,
      errors: [
        %{
          "at" => "2026-04-09T14:00:00Z",
          "attempt" => 1,
          "error" => "Pricing source one failed validation."
        }
      ]
    })
    |> Repo.update!()

    Repo.get!(Job, second_failed_pricing_job.id)
    |> Ecto.Changeset.change(%{
      state: "retryable",
      attempt: 1,
      scheduled_at: second_pricing_failure_time,
      attempted_at: second_pricing_failure_time,
      errors: [
        %{
          "at" => "2026-04-09T15:00:00Z",
          "attempt" => 1,
          "error" => "Pricing source two failed validation."
        }
      ]
    })
    |> Repo.update!()

    pricing_refresh_fixture(%{
      oban_job_id: first_failed_pricing_job.id,
      status: "failed",
      started_at: first_pricing_failure_time,
      finished_at: first_pricing_failure_time,
      error_summary: "Pricing source one failed validation."
    })

    pricing_refresh_fixture(%{
      oban_job_id: second_failed_pricing_job.id,
      status: "failed",
      started_at: second_pricing_failure_time,
      finished_at: second_pricing_failure_time,
      error_summary: "Pricing source two failed validation."
    })

    [card_data_summary, pricing_summary] =
      Operations.list_refresh_domain_summaries(
        failure_limit: 1,
        now: ~U[2026-04-09 16:00:00Z]
      )

    assert card_data_summary.domain == "card_data"
    assert card_data_summary.domain_label == "Card Data"
    assert card_data_summary.refresh_label == "Snapshot refresh"
    assert card_data_summary.freshness_status == :fresh
    assert %DateTime{} = card_data_summary.latest_success_at
    assert card_data_summary.open_failure_count == 1
    assert card_data_summary.queue_state.queued_count == 1
    assert card_data_summary.queue_state.active_count == 1
    assert length(card_data_summary.open_failures) == 1

    [card_data_failure] = card_data_summary.open_failures
    assert JobSummary.open_failure?(card_data_failure)

    assert DateTime.compare(JobSummary.activity_at(card_data_failure), catalog_failure_time) ==
             :eq

    assert JobSummary.error_summary(card_data_failure) == "Snapshot payload could not be decoded."

    assert pricing_summary.domain == "pricing"
    assert pricing_summary.domain_label == "Pricing"
    assert pricing_summary.refresh_label == "Pricing refresh"
    assert pricing_summary.freshness_status == :fresh
    assert pricing_summary.latest_success_at == pricing_success_finished_at
    assert pricing_summary.latest_success_record_status == "completed"
    assert pricing_summary.open_failure_count == 2
    assert pricing_summary.queue_state.queued_count == 1
    assert pricing_summary.queue_state.active_count == 1
    assert length(pricing_summary.open_failures) == 1

    [pricing_failure] = pricing_summary.open_failures
    assert JobSummary.open_failure?(pricing_failure)

    assert JobSummary.error_summary(pricing_failure) in [
             "Pricing source one failed validation.",
             "Pricing source two failed validation."
           ]
  end

  test "get_refresh_job_summary/1 fetches both catalog and pricing refresh jobs" do
    assert {:ok, catalog_job} =
             Operations.enqueue_mtg_catalog_refresh(:snapshot,
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path()
             )

    assert {:ok, pricing_job} =
             Operations.enqueue_mtg_pricing_refresh(from_file: pricing_fixture_path!())

    assert {:ok, catalog_summary} = Operations.get_refresh_job_summary(catalog_job.id)
    assert {:ok, pricing_summary} = Operations.get_refresh_job_summary(pricing_job.id)

    assert catalog_summary.operation == "catalog_refresh"
    assert catalog_summary.operation_label == "Snapshot refresh"
    assert pricing_summary.operation == "pricing_refresh"
    assert pricing_summary.operation_label == "Pricing refresh"
  end

  test "retry_refresh_job/1 requeues retryable and discarded refresh jobs" do
    assert {:ok, retryable_catalog_job} =
             Oban.insert(CatalogRefreshWorker.new(%{"source_kind" => "snapshot"}))

    retryable_at = ~U[2026-04-09 16:00:00.000000Z]

    transition_job!(retryable_catalog_job, %{
      state: "retryable",
      attempt: 1,
      max_attempts: 1,
      scheduled_at: retryable_at,
      attempted_at: retryable_at,
      errors: [%{"attempt" => 1, "error" => "Snapshot payload failed validation."}]
    })

    assert {:ok, discarded_pricing_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => pricing_fixture_path!()}))

    discarded_at = ~U[2026-04-09 17:00:00.000000Z]

    transition_job!(discarded_pricing_job, %{
      state: "discarded",
      attempt: 3,
      max_attempts: 3,
      scheduled_at: discarded_at,
      attempted_at: discarded_at,
      discarded_at: discarded_at,
      errors: [%{"attempt" => 3, "error" => "Pricing source failed validation."}]
    })

    assert {:ok, retried_catalog_summary} = Operations.retry_refresh_job(retryable_catalog_job.id)
    assert {:ok, retried_pricing_summary} = Operations.retry_refresh_job(discarded_pricing_job.id)

    assert retried_catalog_summary.state == "available"
    assert retried_catalog_summary.state_label == "Queued"
    assert is_nil(retried_catalog_summary.discarded_at)

    assert retried_pricing_summary.state == "available"
    assert retried_pricing_summary.state_label == "Queued"
    assert is_nil(retried_pricing_summary.discarded_at)

    assert Repo.get!(Job, retryable_catalog_job.id).max_attempts == 2
    assert Repo.get!(Job, discarded_pricing_job.id).max_attempts == 4
  end

  test "retry_refresh_job/1 fails closed when a refresh job becomes ineligible or disappears" do
    assert {:ok, job} = Oban.insert(CatalogRefreshWorker.new(%{"source_kind" => "snapshot"}))

    transition_job!(job, %{
      state: "retryable",
      attempt: 1,
      max_attempts: 1,
      scheduled_at: ~U[2026-04-09 18:00:00.000000Z],
      attempted_at: ~U[2026-04-09 18:00:00.000000Z],
      errors: [%{"attempt" => 1, "error" => "Snapshot payload failed validation."}]
    })

    transition_job!(job, %{
      state: "completed",
      completed_at: ~U[2026-04-09 18:05:00.000000Z]
    })

    assert {:error, {:action_not_allowed, :retry, summary}} = Operations.retry_refresh_job(job.id)
    assert summary.id == job.id
    assert summary.state == "completed"
    assert summary.state_label == "Completed"

    assert {:ok, deleted_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => pricing_fixture_path!()}))

    Repo.delete!(Repo.get!(Job, deleted_job.id))

    assert {:error, :not_found} = Operations.retry_refresh_job(deleted_job.id)
  end

  test "cancel_refresh_job/1 cancels available and scheduled refresh jobs" do
    assert {:ok, available_catalog_job} =
             Oban.insert(CatalogRefreshWorker.new(%{"source_kind" => "seed"}))

    assert {:ok, scheduled_pricing_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => pricing_fixture_path!()}))

    scheduled_at = ~U[2026-04-09 19:00:00.000000Z]

    transition_job!(scheduled_pricing_job, %{
      state: "scheduled",
      scheduled_at: scheduled_at
    })

    assert {:ok, cancelled_catalog_summary} =
             Operations.cancel_refresh_job(available_catalog_job.id)

    assert {:ok, cancelled_pricing_summary} =
             Operations.cancel_refresh_job(scheduled_pricing_job.id)

    assert cancelled_catalog_summary.state == "cancelled"
    assert cancelled_catalog_summary.state_label == "Cancelled"
    assert %DateTime{} = cancelled_catalog_summary.cancelled_at

    assert cancelled_pricing_summary.state == "cancelled"
    assert cancelled_pricing_summary.state_label == "Cancelled"
    assert %DateTime{} = cancelled_pricing_summary.cancelled_at
  end

  test "cancel_refresh_job/1 fails closed when a refresh job becomes ineligible or disappears" do
    assert {:ok, job} = Oban.insert(CatalogRefreshWorker.new(%{"source_kind" => "snapshot"}))

    transition_job!(job, %{
      state: "executing",
      attempted_at: ~U[2026-04-09 20:00:00.000000Z]
    })

    assert {:error, {:action_not_allowed, :cancel, summary}} =
             Operations.cancel_refresh_job(job.id)

    assert summary.id == job.id
    assert summary.state == "executing"
    assert summary.state_label == "Running"

    assert {:ok, deleted_job} =
             Oban.insert(PricingRefreshWorker.new(%{"from_file" => pricing_fixture_path!()}))

    Repo.delete!(Repo.get!(Job, deleted_job.id))

    assert {:error, :not_found} = Operations.cancel_refresh_job(deleted_job.id)
  end

  test "get_pricing_job_summary/1 rejects malformed ids and missing jobs" do
    assert {:error, :invalid_job_id} = Operations.get_pricing_job_summary("not-a-job")
    assert {:error, :not_found} = Operations.get_pricing_job_summary(999_999)
  end

  defp transition_job!(job, attrs) do
    Job
    |> Repo.get!(job.id)
    |> Ecto.Changeset.change(attrs)
    |> Repo.update!()
  end

  defp with_catalog_signal_evaluator(evaluator, fun)
       when is_function(evaluator, 1) and is_function(fun, 0) do
    previous_config = Application.get_env(:grimoire, :catalog_signal, [])

    Application.put_env(
      :grimoire,
      :catalog_signal,
      Keyword.put(previous_config, :evaluator, evaluator)
    )

    try do
      fun.()
    after
      Application.put_env(:grimoire, :catalog_signal, previous_config)
    end
  end

  defp queue_signal_evaluation_attrs(now) do
    %{
      decision: "queue",
      signal_keys: ["bulk_metadata_updated"],
      reason_summary:
        "Scryfall default_cards metadata changed since the latest successful snapshot import.",
      error_summary: nil,
      observed_bulk_updated_at: now,
      observed_bulk_size: 2_048,
      observed_sets_updated_at: now,
      observed_set_codes: ["TDM"],
      evaluated_at: now,
      snapshot_job_id: nil
    }
  end

  defp pricing_fixture_path! do
    priced_cards =
      default_cards_fixture_path()
      |> File.read!()
      |> Jason.decode!()
      |> Enum.map(fn
        %{"id" => "00000000-0000-0000-0000-000000000146"} = card ->
          Map.merge(card, %{
            "prices" => %{
              "usd" => "3.21",
              "usd_foil" => "6.54",
              "usd_etched" => nil,
              "eur" => "2.75",
              "eur_foil" => "5.90",
              "tix" => "0.44"
            },
            "finishes" => ["nonfoil", "foil"],
            "nonfoil" => true,
            "foil" => true,
            "etched" => false
          })

        card ->
          card
      end)

    temp_fixture_path!(Jason.encode!(priced_cards))
  end

  defp partial_pricing_fixture_path! do
    priced_cards =
      default_cards_fixture_path()
      |> File.read!()
      |> Jason.decode!()
      |> Enum.reject(&(&1["id"] == "00000000-0000-0000-0000-000000000399"))
      |> Enum.map(fn
        %{"id" => "00000000-0000-0000-0000-000000000146"} = card ->
          Map.merge(card, %{
            "prices" => %{
              "usd" => "4.56",
              "usd_foil" => nil,
              "usd_etched" => nil,
              "eur" => nil,
              "eur_foil" => nil,
              "tix" => nil
            },
            "finishes" => ["nonfoil"],
            "nonfoil" => true,
            "foil" => false,
            "etched" => false
          })

        card ->
          card
      end)
      |> Kernel.++([
        %{
          "id" => "11111111-1111-1111-1111-111111111111",
          "prices" => %{"usd" => "9.99"},
          "finishes" => ["nonfoil"],
          "nonfoil" => true
        }
      ])

    temp_fixture_path!(Jason.encode!(priced_cards))
  end

  defp temp_fixture_path!(contents) do
    path =
      Path.join(
        System.tmp_dir!(),
        "grimoire-operations-test-#{System.unique_integer([:positive])}.json"
      )

    File.write!(path, contents)
    path
  end
end
