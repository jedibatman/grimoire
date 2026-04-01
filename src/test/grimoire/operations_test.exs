defmodule Grimoire.OperationsTest do
  use Grimoire.DataCase
  use Oban.Testing, repo: Grimoire.Repo

  import Grimoire.CatalogFixtures

  alias Grimoire.Catalog.Import
  alias Grimoire.Operations
  alias Grimoire.Operations.Workers.CatalogRefreshWorker
  alias Oban.Job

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
