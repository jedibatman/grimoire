defmodule Grimoire.RecognitionRetentionTest do
  use Grimoire.DataCase
  use Oban.Testing, repo: Grimoire.Repo

  import Ecto.Query
  import Grimoire.AccountsFixtures

  alias Grimoire.Recognition
  alias Grimoire.Recognition.{RetainedArtifact, Retention, RetentionPolicy}
  alias Grimoire.Recognition.Workers.ArtifactPurgeWorker
  alias Grimoire.Repo
  alias Oban.Job

  @purge_worker ArtifactPurgeWorker |> Module.split() |> Enum.join(".")

  setup do
    retention_root = temp_retention_root()
    previous_config = Application.get_env(:grimoire, Retention, [])

    Application.put_env(
      :grimoire,
      Retention,
      previous_config
      |> Keyword.put(:retention_root, retention_root)
      |> Keyword.put(:retention_window_seconds, 24 * 60 * 60)
    )

    on_exit(fn ->
      Application.put_env(:grimoire, Retention, previous_config)
      File.rm_rf(retention_root)
    end)

    %{retention_root: retention_root}
  end

  test "effective_policy/0 fails closed to the ephemeral default when no policy row exists" do
    assert {:ok, summary} = Retention.fetch_policy_summary()
    assert summary.mode == "ephemeral_only"
    assert summary.configured? == false
    assert summary.retention_enabled? == false
    assert summary.degraded? == false

    assert Retention.effective_policy().mode == "ephemeral_only"
    assert Repo.aggregate(RetentionPolicy, :count, :id) == 0
  end

  test "update_policy/1 upserts the singleton row and rejects unknown policy modes" do
    assert {:ok, %RetentionPolicy{} = policy} =
             Retention.update_policy(%{mode: "retain_for_24_hours"})

    assert policy.mode == :retain_for_24_hours
    assert Repo.aggregate(RetentionPolicy, :count, :id) == 1

    assert {:ok, %RetentionPolicy{} = updated_policy} =
             Retention.update_policy(%{mode: "ephemeral_only"})

    assert updated_policy.mode == :ephemeral_only
    assert Repo.aggregate(RetentionPolicy, :count, :id) == 1

    assert {:error, changeset} = Retention.update_policy(%{mode: "forever"})
    assert "is invalid" in errors_on(changeset).mode
  end

  test "runtime.exs applies validated retention-root overrides and rejects blank or unsafe roots" do
    configured_root = temp_retention_root()

    runtime_config =
      with_runtime_env(
        %{"GRIMOIRE_RECOGNITION_RETENTION_DIR" => configured_root},
        &retention_runtime_config!/0
      )

    assert runtime_config[:retention_root] == Path.expand(configured_root)

    invalid_cases = [
      {%{"GRIMOIRE_RECOGNITION_RETENTION_DIR" => "   "}, ~r/GRIMOIRE_RECOGNITION_RETENTION_DIR/},
      {%{"GRIMOIRE_RECOGNITION_RETENTION_DIR" => "/"}, ~r/GRIMOIRE_RECOGNITION_RETENTION_DIR/}
    ]

    Enum.each(invalid_cases, fn {env_overrides, message_pattern} ->
      assert_raise RuntimeError, message_pattern, fn ->
        with_runtime_env(env_overrides, &retention_runtime_config!/0)
      end
    end)
  end

  test "retain_upload/1 stays ephemeral by default and persists nothing" do
    user = user_fixture()
    source_path = temp_image_path()

    assert {:ok, :ephemeral} =
             Retention.retain_upload(%{
               uploader_id: user.id,
               source_path: source_path,
               filename: "capture.jpg",
               content_type: "image/jpeg"
             })

    assert Repo.aggregate(RetainedArtifact, :count, :id) == 0
    assert Repo.aggregate(Job, :count, :id) == 0
  end

  test "retain_upload/1 copies bytes into the app-owned root and schedules an async purge job", %{
    retention_root: retention_root
  } do
    user = user_fixture()
    source_path = temp_image_path()

    assert {:ok, _policy} = Retention.update_policy(%{mode: "retain_for_24_hours"})

    assert {:ok, %RetainedArtifact{} = artifact} =
             Retention.retain_upload(%{
               uploader_id: user.id,
               source_path: source_path,
               filename: "capture.jpg",
               content_type: "image/jpeg"
             })

    assert artifact.filename == "capture.jpg"
    assert artifact.content_type == "image/jpeg"
    assert artifact.byte_size == byte_size(File.read!(source_path))
    assert %DateTime{} = artifact.retained_at
    assert %DateTime{} = artifact.expires_at
    assert is_nil(artifact.purged_at)
    assert is_nil(artifact.outcome_summary)
    assert is_nil(artifact.purge_error_summary)
    refute artifact.storage_key =~ "/tmp/"
    refute artifact.storage_key =~ Path.basename(source_path)
    refute artifact.storage_key =~ "capture.jpg"

    assert {:ok, retained_path} = Retention.artifact_path(artifact)
    assert File.read!(retained_path) == File.read!(source_path)
    assert String.starts_with?(retained_path, Path.expand(retention_root) <> "/")

    assert_enqueued(
      worker: ArtifactPurgeWorker,
      queue: :recognition_retention,
      args: %{"artifact_id" => artifact.id},
      scheduled_at: {artifact.expires_at, delta: 1}
    )
  end

  test "retain_upload/1 rejects missing source files and invalid content types" do
    user = user_fixture()

    missing_path =
      Path.join(System.tmp_dir!(), "missing-#{System.unique_integer([:positive])}.jpg")

    assert {:ok, _policy} = Retention.update_policy(%{mode: "retain_for_24_hours"})

    assert {:error, changeset} =
             Retention.retain_upload(%{
               uploader_id: user.id,
               source_path: missing_path,
               filename: "capture.jpg",
               content_type: "image/jpeg"
             })

    assert "is unavailable" in errors_on(changeset).source_path

    source_path = temp_image_path()

    assert {:error, changeset} =
             Retention.retain_upload(%{
               uploader_id: user.id,
               source_path: source_path,
               filename: "capture.jpg",
               content_type: "text/plain"
             })

    assert "is invalid" in errors_on(changeset).content_type
  end

  test "record_artifact_outcome/2 stores a bounded redacted summary and rejects malformed payloads" do
    user = user_fixture()
    artifact = retained_artifact_fixture!(user)

    error = %Recognition.Error{
      reason: :invalid_response,
      message: "Recognition runtime returned an invalid response.",
      details: %{reason: :invalid_json, stderr: "panic", temp_path: "/tmp/leaked.png"}
    }

    assert {:ok, %RetainedArtifact{} = updated_artifact} =
             Retention.record_artifact_outcome(artifact, {:error, error})

    assert updated_artifact.outcome_summary ==
             "error reason=invalid_response detail_reason=invalid_json"

    refute updated_artifact.outcome_summary =~ "/tmp/"
    refute updated_artifact.outcome_summary =~ "panic"

    assert {:error, changeset} = Retention.record_artifact_outcome(updated_artifact, :bogus)

    assert "must describe a bounded recognition outcome" in errors_on(changeset).outcome_summary
  end

  test "ArtifactPurgeWorker purges expired retained files asynchronously and keeps the row inspectable" do
    user = user_fixture()
    artifact = retained_artifact_fixture!(user)

    assert {:ok, retained_path} = Retention.artifact_path(artifact)
    assert File.exists?(retained_path)

    assert %{success: 1, failure: 0, cancelled: 0} =
             Oban.drain_queue(
               queue: :recognition_retention,
               with_scheduled: DateTime.add(artifact.expires_at, 1, :second)
             )

    refute File.exists?(retained_path)

    artifact = Repo.get!(RetainedArtifact, artifact.id)
    assert %DateTime{} = artifact.purged_at
    assert is_nil(artifact.purge_error_summary)

    assert %Job{} =
             job =
             Repo.one!(from job in Job, where: job.worker == ^@purge_worker, limit: 1)

    assert job.state == "completed"
    assert job.completed_at
  end

  test "ArtifactPurgeWorker treats already-missing files as purged" do
    user = user_fixture()
    artifact = retained_artifact_fixture!(user)

    assert {:ok, retained_path} = Retention.artifact_path(artifact)
    assert :ok = File.rm(retained_path)

    assert %{success: 1, failure: 0, cancelled: 0} =
             Oban.drain_queue(
               queue: :recognition_retention,
               with_scheduled: DateTime.add(artifact.expires_at, 1, :second)
             )

    artifact = Repo.get!(RetainedArtifact, artifact.id)
    assert %DateTime{} = artifact.purged_at
    assert is_nil(artifact.purge_error_summary)
  end

  test "ArtifactPurgeWorker records bounded purge failures without deleting the metadata row" do
    user = user_fixture()
    artifact = retained_artifact_fixture!(user)

    assert {:ok, retained_path} = Retention.artifact_path(artifact)
    assert :ok = File.rm(retained_path)
    assert :ok = File.mkdir_p(retained_path)

    assert %{success: 0, failure: 1, cancelled: 0} =
             Oban.drain_queue(
               queue: :recognition_retention,
               with_scheduled: DateTime.add(artifact.expires_at, 1, :second)
             )

    artifact = Repo.get!(RetainedArtifact, artifact.id)
    assert is_nil(artifact.purged_at)
    assert is_binary(artifact.purge_error_summary)
    assert String.starts_with?(artifact.purge_error_summary, "purge failed:")
    refute artifact.purge_error_summary =~ retained_path
    refute artifact.purge_error_summary =~ "/tmp/"

    assert %Job{} =
             job =
             Repo.one!(from job in Job, where: job.worker == ^@purge_worker, limit: 1)

    assert job.state == "retryable"
    assert job.errors != []
  end

  test "ArtifactPurgeWorker cancels malformed job args" do
    assert {:ok, enqueued_job} = Oban.insert(ArtifactPurgeWorker.new(%{"artifact_id" => "bogus"}))

    assert %{success: 0, failure: 0, cancelled: 1} =
             Oban.drain_queue(queue: :recognition_retention)

    assert Repo.get!(Job, enqueued_job.id).state == "cancelled"
  end

  defp retained_artifact_fixture!(user) do
    source_path = temp_image_path()

    assert {:ok, _policy} = Retention.update_policy(%{mode: "retain_for_24_hours"})

    assert {:ok, %RetainedArtifact{} = artifact} =
             Retention.retain_upload(%{
               uploader_id: user.id,
               source_path: source_path,
               filename: "capture.jpg",
               content_type: "image/jpeg"
             })

    artifact
  end

  defp retention_runtime_config! do
    "src/config/runtime.exs"
    |> Config.Reader.read!(env: :test)
    |> Keyword.get(:grimoire, [])
    |> Keyword.get(Retention, [])
  end

  defp with_runtime_env(overrides, fun) do
    keys = Map.keys(overrides)
    previous_env = Map.new(keys, &{&1, System.get_env(&1)})

    try do
      Enum.each(overrides, fn {key, value} -> System.put_env(key, value) end)
      fun.()
    after
      Enum.each(previous_env, fn
        {key, nil} -> System.delete_env(key)
        {key, value} -> System.put_env(key, value)
      end)
    end
  end

  defp temp_image_path do
    dir = Path.join(System.tmp_dir!(), "grimoire-recognition-retention-tests")
    File.mkdir_p!(dir)

    path = Path.join(dir, "capture-#{System.unique_integer([:positive])}.jpg")
    File.write!(path, "fixture-image-#{System.unique_integer([:positive])}")
    path
  end

  defp temp_retention_root do
    Path.join(
      System.tmp_dir!(),
      "grimoire-recognition-retention-root-#{System.unique_integer([:positive])}"
    )
  end
end
