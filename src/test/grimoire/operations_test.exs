defmodule Grimoire.OperationsTest do
  use Grimoire.DataCase
  use Oban.Testing, repo: Grimoire.Repo

  import Grimoire.CatalogFixtures

  alias Grimoire.Catalog
  alias Grimoire.Catalog.{Import, PricingRefresh, Print}
  alias Grimoire.Operations
  alias Grimoire.Operations.Workers.{CatalogRefreshWorker, PricingRefreshWorker}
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
    assert import.card_count == 4
    assert import.oracle_count == 3
    assert import.print_count == 4
    assert import.set_count == 9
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
    assert completed_summary.import_card_count == 4
    assert completed_summary.import_oracle_count == 3
    assert completed_summary.import_print_count == 4
    assert completed_summary.import_set_count == 9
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
    assert refresh.matched_print_count == 4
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
    assert completed_summary.pricing_refresh_matched_print_count == 4
    assert completed_summary.pricing_refresh_updated_print_count == 1
    assert completed_summary.pricing_refresh_missing_print_count == 0

    [recent_summary | _rest] = Operations.list_recent_pricing_job_summaries(limit: 1)
    assert recent_summary.id == completed_summary.id
  end

  test "get_pricing_job_summary/1 rejects malformed ids and missing jobs" do
    assert {:error, :invalid_job_id} = Operations.get_pricing_job_summary("not-a-job")
    assert {:error, :not_found} = Operations.get_pricing_job_summary(999_999)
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
