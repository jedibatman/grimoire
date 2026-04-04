defmodule GrimoireWeb.CatalogLiveTest do
  use GrimoireWeb.ConnCase

  import Grimoire.AccountsFixtures
  import Phoenix.LiveViewTest

  alias Grimoire.Catalog
  alias Grimoire.Catalog.{CatalogSet, Import, OracleCard, Print}
  alias Grimoire.Instrumentation
  alias Grimoire.Recognition.{RetainedArtifact, Retention, RetentionPolicy}
  alias Grimoire.Repo

  import Grimoire.CatalogFixtures

  defmodule MatchRecognitionRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts) do
      {:ok,
       %{
         "status" => "match",
         "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
         "name" => "Lightning Bolt",
         "confidence" => 0.99
       }}
    end

    @impl true
    def health(_opts), do: :ok
  end

  defmodule DegradedQualityRecognitionRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts) do
      {:ok,
       %{
         "status" => "no_match",
         "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
         "name" => "Lightning Bolt",
         "failure_reason" => "degraded_quality",
         "confidence" => 0.62,
         "message" =>
           "Best local reference was Lightning Bolt (score 0.620); best score 0.620 stayed below threshold 0.920."
       }}
    end

    @impl true
    def health(_opts), do: :ok
  end

  defmodule AmbiguousRecognitionRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts) do
      {:ok,
       %{
         "status" => "no_match",
         "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
         "name" => "Lightning Bolt",
         "failure_reason" => "ambiguous_match",
         "confidence" => 0.89,
         "message" =>
           "Lightning Bolt and Lightning Strike landed too close together to confirm a single card."
       }}
    end

    @impl true
    def health(_opts), do: :ok
  end

  defmodule FramingFailureRecognitionRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts) do
      {:ok,
       %{
         "status" => "no_match",
         "failure_reason" => "framing_failure",
         "confidence" => 0.31,
         "message" => "Recognition could not see the full card frame."
       }}
    end

    @impl true
    def health(_opts), do: :ok
  end

  defmodule RuntimeUnavailableRecognitionRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:error, :runtime_unavailable}

    @impl true
    def health(_opts), do: {:error, :runtime_unavailable}
  end

  defmodule TimeoutRecognitionRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:error, :timeout}

    @impl true
    def health(_opts), do: {:error, :timeout}
  end

  defmodule RuntimeFailedRecognitionRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:error, {:runtime_failed, 9}}

    @impl true
    def health(_opts), do: {:error, {:runtime_failed, 9}}
  end

  defmodule InvalidResponseRecognitionRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:ok, %{"status" => "no_match"}}

    @impl true
    def health(_opts), do: {:error, {:invalid_response, :invalid_health_payload}}
  end

  defmodule MissingLocalCardRecognitionRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts) do
      {:ok,
       %{
         "status" => "match",
         "oracle_card_id" => "ffffffff-ffff-ffff-ffff-ffffffffffff",
         "name" => "Ghost Card",
         "confidence" => 0.97
       }}
    end

    @impl true
    def health(_opts), do: :ok
  end

  defmodule RaisingRecognitionInstrumentation do
    def track_recognition_outcome(_scope, _outcome, _opts) do
      raise "tracking is unavailable"
    end
  end

  defmodule MalformedPolicySummaryRetention do
    def effective_policy do
      %{mode: "retain_forever", configured?: "yes", degraded?: false}
    end

    def retain_upload(_attrs), do: {:ok, :ephemeral}
    def record_artifact_outcome(_artifact, _outcome), do: {:ok, :ephemeral}
  end

  defmodule FailingCopyRetention do
    def effective_policy do
      %{
        mode: "retain_for_24_hours",
        configured?: true,
        retention_enabled?: true,
        degraded?: false
      }
    end

    def retain_upload(_attrs), do: {:error, {:copy_failed, "temporary retention is unavailable"}}
    def record_artifact_outcome(_artifact, _outcome), do: {:ok, :ephemeral}
  end

  setup do
    retention_root = temp_retention_root()
    previous_recognition_config = Application.get_env(:grimoire, Grimoire.Recognition, [])
    previous_retention_config = Application.get_env(:grimoire, Retention, [])

    previous_catalog_live_config =
      Application.get_env(:grimoire, GrimoireWeb.CatalogLive.Index, [])

    Application.put_env(
      :grimoire,
      Retention,
      previous_retention_config
      |> Keyword.put(:retention_root, retention_root)
      |> Keyword.put(:retention_window_seconds, 24 * 60 * 60)
    )

    Repo.delete_all(RetainedArtifact)
    Repo.delete_all(RetentionPolicy)
    Repo.delete_all(Print)
    Repo.delete_all(OracleCard)
    Repo.delete_all(CatalogSet)
    Repo.delete_all(Import)

    on_exit(fn ->
      Application.put_env(:grimoire, Grimoire.Recognition, previous_recognition_config)
      Application.put_env(:grimoire, Retention, previous_retention_config)
      Application.put_env(:grimoire, GrimoireWeb.CatalogLive.Index, previous_catalog_live_config)
      File.rm_rf(retention_root)
    end)

    %{retention_root: retention_root}
  end

  setup :register_and_log_in_user

  test "shows a not-synced state before any import has run", %{conn: conn} do
    {:ok, _live, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ "Catalog not ready yet"
    assert html =~ ~s(data-recognition-panel-state="hidden")
    refute html =~ "Stage one card photo"
    assert html =~ "docker compose --profile catalog run --rm catalog-bootstrap"
    assert html =~ "docker compose --profile catalog run --rm catalog-sync"
    assert html =~ "mix catalog.bootstrap mtg"
  end

  test "browses Oracle cards immediately when the catalog is ready", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, _live, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ "Browse cards"
    assert html =~ ~s(data-recognition-panel-state="available")
    assert html =~ ~s(data-recognition-upload-state="empty")
    assert html =~ ~s(data-recognition-coaching-state="idle")
    assert html =~ "Lightning Strike"
    assert html =~ "Lightning Bolt"
  end

  test "malformed retention summaries fail closed to ephemeral collector copy", %{conn: conn} do
    synced_catalog_fixture()
    put_catalog_live_retention(MalformedPolicySummaryRetention)

    {:ok, _live, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ ~s(data-recognition-retention-mode="ephemeral_only")

    assert html =~
             "Preview only. Nothing is saved, and recognition does not run until you explicitly continue."

    refute html =~ "may be retained for up to 24 hours"
  end

  test "default ephemeral recognition leaves no retained artifacts behind", %{
    conn: conn,
    retention_root: retention_root
  } do
    synced_catalog_fixture()
    put_recognition_adapter(DegradedQualityRecognitionRuntime)

    {:ok, live_view, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ ~s(data-recognition-retention-mode="ephemeral_only")

    assert html =~
             "Preview only. Nothing is saved, and recognition does not run until you explicitly continue."

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("glare-lightning-bolt.png")
      ])

    assert render_upload(upload, "glare-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)

    assert html =~ "Recognition needs a clearer photo"
    refute has_element?(live_view, "#catalog-recognition-retention-feedback")
    assert Repo.aggregate(RetainedArtifact, :count, :id) == 0
    assert retention_root_files(retention_root) == []
  end

  test "retention-enabled collector copy stays honest and retains no-match attempts", %{
    conn: conn
  } do
    synced_catalog_fixture()
    put_recognition_adapter(DegradedQualityRecognitionRuntime)
    assert {:ok, _policy} = Retention.update_policy(%{mode: "retain_for_24_hours"})

    {:ok, live_view, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ ~s(data-recognition-retention-mode="retain_for_24_hours")

    assert html =~
             "If you continue, the submitted recognition photo may be retained for up to 24 hours under the current admin policy."

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("glare-lightning-bolt.png")
      ])

    assert render_upload(upload, "glare-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)

    assert has_element?(
             live_view,
             "#catalog-recognition-retention-feedback[data-recognition-retention-feedback-state='retained']"
           )

    assert html =~
             "This submitted photo is temporarily retained for up to 24 hours under the current admin policy."

    assert [%RetainedArtifact{} = artifact] = Repo.all(RetainedArtifact)

    assert artifact.outcome_summary ==
             "no_match failure_reason=degraded_quality oracle_card_id=10000000-0000-0000-0000-000000000001 confidence=0.62"

    assert {:ok, retained_path} = Retention.artifact_path(artifact)
    assert File.exists?(retained_path)
    refute artifact.storage_key =~ "glare-lightning-bolt.png"
  end

  test "retention-enabled matches persist a bounded retained artifact before redirect", %{
    conn: conn
  } do
    synced_catalog_fixture()
    put_recognition_adapter(MatchRecognitionRuntime)
    assert {:ok, _policy} = Retention.update_policy(%{mode: "retain_for_24_hours"})

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("clear-lightning-bolt.png")
      ])

    assert render_upload(upload, "clear-lightning-bolt.png") =~ "Recognition photo staged"

    assert {:ok, _detail_live, detail_html} =
             live_view
             |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000001"
             )

    assert detail_html =~ "Recognized Lightning Bolt. Confirm the exact print before saving."
    assert [%RetainedArtifact{} = artifact] = Repo.all(RetainedArtifact)

    assert artifact.outcome_summary ==
             "match oracle_card_id=10000000-0000-0000-0000-000000000001 confidence=0.99"

    assert {:ok, retained_path} = Retention.artifact_path(artifact)
    assert File.exists?(retained_path)
  end

  test "retention-enabled runtime errors still retain a bounded artifact", %{conn: conn} do
    synced_catalog_fixture()
    put_recognition_adapter(RuntimeFailedRecognitionRuntime)
    assert {:ok, _policy} = Retention.update_policy(%{mode: "retain_for_24_hours"})

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("clear-lightning-bolt.png")
      ])

    assert render_upload(upload, "clear-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)

    assert html =~ "Recognition runtime failed before returning a valid result."

    assert has_element?(
             live_view,
             "#catalog-recognition-retention-feedback[data-recognition-retention-feedback-state='retained']"
           )

    assert [%RetainedArtifact{} = artifact] = Repo.all(RetainedArtifact)
    assert artifact.outcome_summary == "error reason=runtime_failed exit_code=9"

    assert {:ok, retained_path} = Retention.artifact_path(artifact)
    assert File.exists?(retained_path)
  end

  test "submit-time policy re-check updates stale collector copy after admin enables retention",
       %{
         conn: conn
       } do
    synced_catalog_fixture()
    put_recognition_adapter(DegradedQualityRecognitionRuntime)

    {:ok, live_view, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ ~s(data-recognition-retention-mode="ephemeral_only")
    assert {:ok, _policy} = Retention.update_policy(%{mode: "retain_for_24_hours"})

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("glare-lightning-bolt.png")
      ])

    assert render_upload(upload, "glare-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)

    assert html =~ ~s(data-recognition-retention-mode="retain_for_24_hours")

    assert has_element?(
             live_view,
             "#catalog-recognition-retention-feedback[data-recognition-retention-feedback-state='retained']"
           )

    assert Repo.aggregate(RetainedArtifact, :count, :id) == 1
  end

  test "retention copy failures stay fail-open and keep telemetry bounded", %{
    conn: conn,
    scope: scope,
    retention_root: retention_root
  } do
    synced_catalog_fixture()
    put_recognition_adapter(DegradedQualityRecognitionRuntime)
    put_catalog_live_retention(FailingCopyRetention)

    {:ok, live_view, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ ~s(data-recognition-retention-mode="retain_for_24_hours")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("glare-lightning-bolt.png")
      ])

    assert render_upload(upload, "glare-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)

    assert html =~ "Recognition needs a clearer photo"

    assert has_element?(
             live_view,
             "#catalog-recognition-retention-feedback[data-recognition-retention-feedback-state='ephemeral_fallback']"
           )

    assert html =~
             "Temporary 24-hour retention was unavailable for this attempt. Recognition continued without saving the photo."

    assert Repo.aggregate(RetainedArtifact, :count, :id) == 0
    assert retention_root_files(retention_root) == []

    assert [%{event_name: :recognition_no_match, metadata: metadata}] =
             Instrumentation.list_product_events(scope,
               event_name: :recognition_no_match,
               limit: 1
             )

    assert metadata == %{
             "failure_reason" => "degraded_quality",
             "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
             "confidence" => 0.62
           }

    refute Map.has_key?(metadata, "retention_mode")
    refute Map.has_key?(metadata, "retained_artifact_id")
  end

  test "hook payloads render bounded browser coaching states and clear malformed details",
       %{conn: conn} do
    synced_catalog_fixture()

    {:ok, live_view, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ ~s(data-recognition-coaching-state="idle")
    assert html =~ "Stage a photo to get browser coaching"

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("clear-lightning-bolt.png")
      ])

    assert render_upload(upload, "clear-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("#catalog-recognition-panel")
    |> render_hook("recognition-capture-feedback", %{
      "state" => "quality_risk",
      "warnings" => ["glare", "glare", "unknown", "low_detail"],
      "width" => "488",
      "height" => 680,
      "aspect_ratio" => "0.72",
      "ignored" => "value"
    })

    quality_html = render(live_view)

    assert has_element?(
             live_view,
             "#catalog-recognition-panel[data-recognition-coaching-state='quality_risk']"
           )

    assert quality_html =~ "Retake recommended before recognition"

    assert quality_html =~
             "The staged preview may be too reflective, dim, or soft for a dependable match."

    assert quality_html =~ "Preview check: 488 × 680 px · aspect 0.72"

    assert occurrence_count(
             quality_html,
             "Retake in softer light so glare does not wash out the card face."
           ) == 1

    assert quality_html =~
             "Move closer or steady the camera so the card text and frame stay sharp."

    refute quality_html =~ "ignored"

    live_view
    |> element("#catalog-recognition-panel")
    |> render_hook("recognition-capture-feedback", %{
      state: "framing_risk",
      warnings: ["tight_crop", "off_axis"],
      width: 488,
      height: 600
    })

    framing_html = render(live_view)

    assert has_element?(
             live_view,
             "#catalog-recognition-panel[data-recognition-coaching-state='framing_risk']"
           )

    assert framing_html =~ "Retake recommended to improve framing"

    assert framing_html =~
             "Recognition works best when the full card front fills the frame and stays square to the camera."

    assert framing_html =~ "Pull back until the full card frame is visible."
    assert framing_html =~ "Hold the camera square to the card front before you continue."
    assert framing_html =~ "Preview check: 488 × 600 px · aspect 0.81"

    live_view
    |> element("#catalog-recognition-panel")
    |> render_hook("recognition-capture-feedback", %{
      state: "ready",
      width: 488,
      height: 680
    })

    ready_html = render(live_view)

    assert has_element?(
             live_view,
             "#catalog-recognition-panel[data-recognition-coaching-state='ready']"
           )

    assert ready_html =~ "This photo looks ready for recognition"

    assert ready_html =~
             "This staged photo looks usable for a recognition attempt. Continue when the preview matches the card you want."

    assert ready_html =~ "Recognition still waits for your explicit submit."

    live_view
    |> element("#catalog-recognition-panel")
    |> render_hook("recognition-capture-feedback", %{
      state: "bogus",
      warnings: ["tight_crop", "tight_crop"],
      width: 0,
      extra: "ignored"
    })

    unavailable_html = render(live_view)

    assert has_element?(
             live_view,
             "#catalog-recognition-panel[data-recognition-coaching-state='analysis_unavailable']"
           )

    assert unavailable_html =~ "Browser capture coaching is unavailable"

    assert unavailable_html =~
             "This browser could not inspect the staged preview. You can still continue, but a fresh straight-on photo may help if recognition misses."

    refute unavailable_html =~ "Preview check:"
    refute unavailable_html =~ "Pull back until the full card frame is visible."
  end

  test "single-card browse stages one recognition photo across query patches and removes it without changing results",
       %{conn: conn} do
    synced_catalog_fixture()

    {:ok, live_view, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ ~s(data-recognition-panel-state="available")
    assert has_element?(live_view, "#catalog-recognition-panel")

    assert has_element?(
             live_view,
             "#catalog-recognition-panel[data-recognition-upload-state='empty']"
           )

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        upload_fixture("condition_assist_card.jpg", "image/jpeg")
      ])

    assert render_upload(upload, "condition_assist_card.jpg") =~ "Recognition photo staged"

    waiting_html = render(live_view)
    assert waiting_html =~ "Browser capture coaching is waiting on the staged preview"
    assert waiting_html =~ ~s(data-recognition-entry-valid="true")
    assert waiting_html =~ ~s(data-recognition-entry-done="true")
    assert waiting_html =~ ~s(data-recognition-preview-container="true")

    live_view
    |> element("#catalog-recognition-panel")
    |> render_hook("recognition-capture-feedback", %{
      state: "ready",
      width: 488,
      height: 680
    })

    staged_html = render(live_view)
    assert staged_html =~ "Recognition photo staged"
    assert staged_html =~ "Upload progress: 100%"
    assert staged_html =~ ~s(data-recognition-upload-state="staged")
    assert staged_html =~ ~s(data-recognition-coaching-state="ready")
    assert staged_html =~ "This photo looks ready for recognition"
    refute staged_html =~ "condition_assist_card.jpg"
    assert staged_html =~ "Lightning Strike"

    live_view
    |> form("#catalog-search-form", search: %{q: "lightning bolt"})
    |> render_change()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{q: "lightning bolt"}}")

    patched_html = render(live_view)
    assert patched_html =~ "Recognition photo staged"
    assert patched_html =~ "Upload progress: 100%"
    assert patched_html =~ ~s(data-recognition-coaching-state="ready")
    assert patched_html =~ "Lightning Bolt"
    refute patched_html =~ "condition_assist_card.jpg"

    live_view
    |> element("button[phx-click='remove-recognition-upload']", "Remove photo")
    |> render_click()

    removed_html = render(live_view)
    refute removed_html =~ "Recognition photo staged"
    refute removed_html =~ "Upload progress: 100%"
    refute removed_html =~ "This photo looks ready for recognition"
    refute removed_html =~ "Preview check:"
    assert removed_html =~ ~s(data-recognition-upload-state="empty")
    assert removed_html =~ ~s(data-recognition-coaching-state="idle")
    assert removed_html =~ "Lightning Bolt"
  end

  test "switching into pack add hides the recognition surface and clears any staged upload",
       %{conn: conn} do
    synced_catalog_fixture()

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        upload_fixture("condition_assist_card.jpg", "image/jpeg")
      ])

    assert render_upload(upload, "condition_assist_card.jpg") =~ "Recognition photo staged"

    live_view
    |> element("#catalog-recognition-panel")
    |> render_hook("recognition-capture-feedback", %{
      state: "quality_risk",
      warnings: ["glare"],
      width: 488,
      height: 680
    })

    assert render(live_view) =~ "Retake recommended before recognition"

    live_view
    |> element("button[phx-click='set_acquisition_context']", "Pack add")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack"}}")

    pack_html = render(live_view)
    assert pack_html =~ ~s(data-recognition-panel-state="hidden")
    refute pack_html =~ "Recognition photo staged"
    refute has_element?(live_view, "#catalog-recognition-panel")
    assert pack_html =~ "Opened set"

    live_view
    |> element("button[phx-click='set_acquisition_context']", "Single-card add")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{acquisition_context: "single_card"}}")

    single_card_html = render(live_view)
    assert single_card_html =~ ~s(data-recognition-panel-state="available")
    assert single_card_html =~ ~s(data-recognition-upload-state="empty")
    assert single_card_html =~ ~s(data-recognition-coaching-state="idle")
    refute single_card_html =~ "Recognition photo staged"
    refute single_card_html =~ "Retake recommended before recognition"
  end

  test "invalid recognition uploads stay inline and never become staged entries", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    invalid_upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        %{
          last_modified: 1_726_000_000_000,
          name: "notes.txt",
          content: "not an image",
          size: byte_size("not an image"),
          type: "text/plain"
        }
      ])

    assert {:error, [[_ref, :not_accepted]]} = render_upload(invalid_upload, "notes.txt")

    html = render(live_view)
    assert html =~ "Recognition photo must be a JPG, PNG, GIF, or WEBP image."
    refute html =~ "Recognition photo staged"
  end

  test "oversized recognition uploads surface inline size errors", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    oversized_upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        upload_fixture("condition_assist_card_oversize.jpg", "image/jpeg")
      ])

    assert {:error, [[_ref, :too_large]]} =
             render_upload(oversized_upload, "condition_assist_card_oversize.jpg")

    html = render(live_view)
    assert html =~ "Recognition photo must be 2 MB or smaller."
    refute html =~ "Recognition photo staged"
  end

  test "recognition requires a staged upload before it can continue", %{conn: conn} do
    synced_catalog_fixture()
    put_recognition_adapter(MatchRecognitionRuntime)

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)
    assert html =~ "Recognition requires an uploaded image."

    assert has_element?(
             live_view,
             "#catalog-recognition-feedback[data-recognition-feedback-state='error']"
           )

    refute html =~ "Search for Lightning Bolt"
  end

  test "high-confidence recognition redirects into the oracle confirmation flow", %{
    conn: conn,
    scope: scope
  } do
    synced_catalog_fixture()
    put_recognition_adapter(MatchRecognitionRuntime)

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("clear-lightning-bolt.png")
      ])

    assert render_upload(upload, "clear-lightning-bolt.png") =~ "Recognition photo staged"

    assert {:ok, _detail_live, detail_html} =
             live_view
             |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000001"
             )

    assert detail_html =~ "Recognized Lightning Bolt. Confirm the exact print before saving."
    assert detail_html =~ "Lightning Bolt"
    assert detail_html =~ "Add this print"

    assert [%{event_name: :recognition_match, metadata: metadata}] =
             Instrumentation.list_product_events(scope,
               event_name: :recognition_match,
               limit: 1
             )

    assert metadata == %{
             "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
             "confidence" => 0.99
           }
  end

  test "degraded-quality recognition stays on the index with failure-specific recovery guidance",
       %{
         conn: conn,
         scope: scope
       } do
    synced_catalog_fixture()
    put_recognition_adapter(DegradedQualityRecognitionRuntime)

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("glare-lightning-bolt.png")
      ])

    assert render_upload(upload, "glare-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("#catalog-recognition-panel")
    |> render_hook("recognition-capture-feedback", %{
      state: "quality_risk",
      warnings: ["glare"],
      width: 488,
      height: 680
    })

    assert has_element?(
             live_view,
             "#catalog-recognition-panel[data-recognition-coaching-state='quality_risk']"
           )

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)

    assert html =~
             "Best local reference was Lightning Bolt (score 0.620); best score 0.620 stayed below threshold 0.920."

    assert html =~ "Recognition needs a clearer photo"
    assert html =~ "Retry with a brighter, glare-free photo that fills the frame."
    assert html =~ "Use Search for Lightning Bolt if that looks like the right card."
    assert html =~ "Continue with manual add if you want to skip recognition entirely."
    assert html =~ ~s(data-recognition-upload-state=\"empty\")
    assert html =~ ~s(data-recognition-coaching-state=\"idle\")
    refute html =~ "Retake recommended before recognition"

    assert has_element?(
             live_view,
             "#catalog-recognition-feedback[data-recognition-feedback-state='no_match']"
           )

    assert has_element?(live_view, "a[data-phx-link='patch']", "Search for Lightning Bolt")

    assert [%{event_name: :recognition_no_match, metadata: metadata}] =
             Instrumentation.list_product_events(scope,
               event_name: :recognition_no_match,
               limit: 1
             )

    assert metadata == %{
             "failure_reason" => "degraded_quality",
             "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
             "confidence" => 0.62
           }

    live_view
    |> element("a[data-phx-link='patch']", "Search for Lightning Bolt")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{q: "Lightning Bolt"}}")
    assert render(live_view) =~ "Lightning Bolt"
  end

  test "staging a new upload clears stale recognition feedback before another submit", %{
    conn: conn
  } do
    synced_catalog_fixture()
    put_recognition_adapter(DegradedQualityRecognitionRuntime)

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    first_upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("glare-lightning-bolt.png")
      ])

    assert render_upload(first_upload, "glare-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    feedback_html = render(live_view)
    assert feedback_html =~ "Recognition needs a clearer photo"

    render_change(live_view, "stage-recognition-upload", %{})

    second_upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("clear-lightning-bolt.png")
      ])

    assert render_upload(second_upload, "clear-lightning-bolt.png") =~ "Recognition photo staged"

    restaged_html = render(live_view)

    assert restaged_html =~ ~s(data-recognition-upload-state="staged")
    assert restaged_html =~ ~s(data-recognition-coaching-state="idle")
    refute restaged_html =~ "Recognition needs a clearer photo"
    refute has_element?(live_view, "#catalog-recognition-feedback")
  end

  test "switching to pack add after a failed recognition clears stale feedback when the panel returns",
       %{conn: conn} do
    synced_catalog_fixture()
    put_recognition_adapter(DegradedQualityRecognitionRuntime)

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("glare-lightning-bolt.png")
      ])

    assert render_upload(upload, "glare-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    assert has_element?(
             live_view,
             "#catalog-recognition-feedback[data-recognition-feedback-state='no_match']"
           )

    live_view
    |> element("button[phx-click='set_acquisition_context']", "Pack add")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack"}}")
    refute has_element?(live_view, "#catalog-recognition-panel")

    live_view
    |> element("button[phx-click='set_acquisition_context']", "Single-card add")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{acquisition_context: "single_card"}}")

    recovered_html = render(live_view)
    assert recovered_html =~ ~s(data-recognition-coaching-state="idle")
    assert recovered_html =~ ~s(data-recognition-upload-state="empty")
    refute recovered_html =~ "Recognition needs a clearer photo"
    refute has_element?(live_view, "#catalog-recognition-feedback")
  end

  test "ambiguous recognition explains how to search or retry", %{conn: conn} do
    synced_catalog_fixture()
    put_recognition_adapter(AmbiguousRecognitionRuntime)

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("glare-lightning-bolt.png")
      ])

    assert render_upload(upload, "glare-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)

    assert html =~ "Recognition found more than one likely card"

    assert html =~
             "Lightning Bolt and Lightning Strike landed too close together to confirm a single card."

    assert html =~
             "Retry with the full card front square to the camera so recognition can separate similar cards."

    assert has_element?(live_view, "a[data-phx-link='patch']", "Search for Lightning Bolt")
  end

  test "framing-failure responses keep manual fallback honest", %{conn: conn} do
    synced_catalog_fixture()
    put_recognition_adapter(FramingFailureRecognitionRuntime)

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("glare-lightning-bolt.png")
      ])

    assert render_upload(upload, "glare-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)

    assert html =~ "Recognition needs the whole card in frame"
    assert html =~ "Recognition could not see the full card frame."
    assert html =~ "Retry with the entire card frame visible against a simple background."
    assert html =~ ~s(data-recognition-upload-state=\"empty\")
    assert has_element?(live_view, "a", "Manual add instead")
    refute html =~ "Search for"
  end

  test "recognition tracking failures never block no-match fallback actions", %{
    conn: conn,
    scope: scope
  } do
    synced_catalog_fixture()
    put_recognition_adapter(DegradedQualityRecognitionRuntime)
    put_catalog_live_instrumentation(RaisingRecognitionInstrumentation)

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("glare-lightning-bolt.png")
      ])

    assert render_upload(upload, "glare-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)

    assert html =~ "Retry with a brighter, glare-free photo that fills the frame."
    assert has_element?(live_view, "a[data-phx-link='patch']", "Search for Lightning Bolt")
    assert has_element?(live_view, "a", "Manual add instead")

    live_view
    |> element("a[data-phx-link='patch']", "Search for Lightning Bolt")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{q: "Lightning Bolt"}}")
    assert render(live_view) =~ "Lightning Bolt"
    assert [] == Instrumentation.list_product_events(scope, event_name: :recognition_no_match)
  end

  test "runtime degradation stays on the index with honest fallback copy", %{conn: conn} do
    synced_catalog_fixture()

    cases = [
      {RuntimeUnavailableRecognitionRuntime, "Recognition runtime is unavailable.",
       "Retry again later after the recognition service recovers."},
      {TimeoutRecognitionRuntime, "Recognition runtime timed out.",
       "Retry with a fresh photo in case the upload or runtime stalled."},
      {RuntimeFailedRecognitionRuntime,
       "Recognition runtime failed before returning a valid result.",
       "Retry once with a fresh photo."},
      {InvalidResponseRecognitionRuntime, "Recognition runtime returned an invalid response.",
       "Retry once with a fresh photo."}
    ]

    Enum.each(cases, fn {adapter, message, guidance} ->
      put_recognition_adapter(adapter)

      {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

      upload =
        file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
          recognition_upload_fixture("clear-lightning-bolt.png")
        ])

      assert render_upload(upload, "clear-lightning-bolt.png") =~ "Recognition photo staged"

      live_view
      |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
      |> render_click()

      html = render(live_view)

      assert html =~ message
      assert html =~ guidance
      assert html =~ "Continue with manual add if you want to skip recognition entirely."
      assert html =~ ~s(data-recognition-upload-state="empty")

      assert has_element?(
               live_view,
               "#catalog-recognition-feedback[data-recognition-feedback-state='error']"
             )

      refute html =~ "Search for Lightning Bolt"
    end)
  end

  test "match payloads whose oracle id is missing locally fail closed on the index", %{conn: conn} do
    synced_catalog_fixture()
    put_recognition_adapter(MissingLocalCardRecognitionRuntime)

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    upload =
      file_input(live_view, "#catalog-recognition-panel", :recognition_image, [
        recognition_upload_fixture("clear-lightning-bolt.png")
      ])

    assert render_upload(upload, "clear-lightning-bolt.png") =~ "Recognition photo staged"

    live_view
    |> element("button[phx-click='recognize-staged-card']", "Recognize staged photo")
    |> render_click()

    html = render(live_view)

    assert html =~ "Recognition found a card, but it is missing from the local catalog."

    assert html =~
             "Retry once with a fresh photo in case recognition locked onto the wrong reference."

    assert html =~ "Search the catalog manually to choose the correct local card."
    assert html =~ ~s(data-recognition-upload-state="empty")

    assert has_element?(
             live_view,
             "#catalog-recognition-feedback[data-recognition-feedback-state='error']"
           )

    refute html =~ "Search for Lightning Bolt"
  end

  test "searches Oracle cards and adds a catalog-backed MTG card from a selected print", %{
    conn: conn
  } do
    synced_catalog_fixture()

    {:ok, search_live, _html} = live(conn, ~p"/catalog/mtg/cards")

    search_live
    |> form("#catalog-search-form", search: %{q: "lightning bolt"})
    |> render_submit()

    assert_patch(search_live, ~p"/catalog/mtg/cards?#{%{q: "lightning bolt"}}")

    html = render(search_live)
    assert html =~ "Lightning Bolt"
    assert html =~ "2 total"
    assert html =~ "Colors"
    assert html =~ "Prints"

    assert {:ok, detail_live, detail_html} =
             search_live
             |> element("#catalog-0")
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000001?#{%{q: "lightning bolt"}}"
             )

    assert detail_html =~ "Oracle text"
    assert detail_html =~ "Lightning Bolt deals 3 damage to any target."
    assert detail_html =~ "Legality"
    assert detail_html =~ "Pioneer"
    assert detail_html =~ "Prints"
    assert detail_html =~ "Colors"
    assert detail_html =~ "Jumpstart"
    refute detail_html =~ "Featured gameplay print"
    refute detail_html =~ "Oracle card"
    refute detail_html =~ "Review this printing and add it to your collection."

    assert {:ok, print_live, print_html} =
             detail_live
             |> element("a.catalog-print-row", "Magic 2011")
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{q: "lightning bolt"}}"
             )

    assert print_html =~ "Magic 2011"
    assert print_html =~ "Add this print"
    refute print_html =~ "Print image"

    print_live
    |> element(
      "a[data-phx-link='patch'][href*='add_print=true'][href*='catalog_print_id=00000000-0000-0000-0000-000000000146']",
      "Add this print"
    )
    |> render_click()

    assert_patch(
      print_live,
      ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{q: "lightning bolt", add_print: "true", catalog_print_id: "00000000-0000-0000-0000-000000000146"}}"
    )

    form_html = render(print_live)
    assert form_html =~ "Catalog print"
    assert has_element?(print_live, "#add-print-modal")

    print_live
    |> form("#card-form",
      card: %{
        catalog_print_id: "00000000-0000-0000-0000-000000000146",
        quantity: 3,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "binder row 2"
      }
    )
    |> render_submit()

    assert_patch(
      print_live,
      ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{q: "lightning bolt"}}"
    )

    collection_html = render(print_live)
    assert collection_html =~ "Card created successfully"
    assert collection_html =~ "Lightning Bolt"
    refute has_element?(print_live, "#add-print-modal")
  end

  test "updates search results as the query changes", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, search_live, html} = live(conn, ~p"/catalog/mtg/cards")

    assert html =~ ~s(phx-debounce="650")

    search_live
    |> form("#catalog-search-form", search: %{q: "lighning bolt"})
    |> render_change()

    assert_patch(search_live, ~p"/catalog/mtg/cards?#{%{q: "lighning bolt"}}")
    assert render(search_live) =~ "Lightning Bolt"
  end

  test "search results hide art-series Oracle concepts and keep the gameplay card", %{conn: conn} do
    import = synced_catalog_fixture()

    catalog_oracle_card_fixture(%{
      catalog_import: import,
      id: "10000000-0000-0000-0000-000000000099",
      name: "Lightning Bolt",
      face_names: ["Lightning Bolt"],
      featured_print_id: "00000000-0000-0000-0000-000000000199",
      print_count: 1,
      standard_family_print_count: 1,
      payload: %{
        "name" => "Lightning Bolt",
        "layout" => "art_series",
        "set_type" => "art_series",
        "type_line" => "Card // Card"
      }
    })

    {:ok, search_live, _html} = live(conn, ~p"/catalog/mtg/cards")

    search_live
    |> form("#catalog-search-form", search: %{q: "lightning bolt"})
    |> render_change()

    assert_patch(search_live, ~p"/catalog/mtg/cards?#{%{q: "lightning bolt"}}")

    html = render(search_live)
    assert html =~ "Lightning Bolt"
    refute html =~ "Card // Card"
  end

  test "renders an Oracle-card detail page with grouped printings", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, _live, html} = live(conn, ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000001")

    assert html =~ "Lightning Bolt"
    assert html =~ "Oracle text"
    assert html =~ "Instant"
    assert html =~ "Prints"
    assert html =~ "Jumpstart"
    assert html =~ "Colors"
    refute html =~ "Standard-family"
    refute html =~ "Other printings"
  end

  test "concept detail offers add this print when the current print is already confirmed", %{
    conn: conn
  } do
    synced_catalog_fixture()

    oracle_card = Catalog.get_mtg_oracle_card!("10000000-0000-0000-0000-000000000001")

    {:ok, _live, html} = live(conn, ~p"/catalog/mtg/cards/#{oracle_card.id}")

    assert html =~ "Add this print"
    assert html =~ "Jumpstart"

    assert html =~
             ~s(href="/catalog/mtg/cards/#{oracle_card.id}?add_print=true&amp;catalog_print_id=#{oracle_card.featured_print_id}")
  end

  test "multi-face Oracle-card detail supports switching faces", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, live_view, html} =
      live(conn, ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000003")

    assert html =~ "Delver of Secrets"
    assert html =~ "Insectile Aberration"

    html =
      live_view
      |> element("#oracle-face-selector button", "Insectile Aberration")
      |> render_click()

    assert html =~ "Flying"
    assert html =~ "Creature — Human Insect"
  end

  test "rarity filters toggle cleanly when clicked twice", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, live_view, _html} = live(conn, ~p"/catalog/mtg/cards")

    live_view
    |> element("button[phx-click='toggle_filters']")
    |> render_click()

    assert has_element?(live_view, "#catalog-filter-panel")

    live_view
    |> element("button[phx-click='toggle_rarity']", "Common")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{rarities: ["common"]}}")

    live_view
    |> element("button[phx-click='toggle_rarity']", "Common")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards")
  end

  test "filter chips can be removed and clear filters resets the active filter state", %{
    conn: conn
  } do
    synced_catalog_fixture()

    {:ok, live_view, _html} =
      live(conn, ~p"/catalog/mtg/cards?#{%{sets: ["M11"], rarities: ["common"]}}")

    assert has_element?(live_view, "a", "Magic 2011")
    assert has_element?(live_view, "a", "Common")

    live_view
    |> element("a[data-phx-link='patch']", "Magic 2011")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards?#{%{rarities: ["common"]}}")

    live_view
    |> element("a[data-phx-link='patch']", "Clear filters")
    |> render_click()

    assert_patch(live_view, ~p"/catalog/mtg/cards")
  end

  test "print rows navigate to the dedicated print detail page", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, detail_live, _html} =
      live(conn, ~p"/catalog/mtg/cards/10000000-0000-0000-0000-000000000001")

    assert {:ok, _print_live, print_html} =
             detail_live
             |> element("a.catalog-print-row", "Magic 2011")
             |> render_click()
             |> follow_redirect(
               conn,
               ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146"
             )

    assert print_html =~ "Magic 2011"
    refute print_html =~ "Print image"
  end

  test "print detail keeps add this print copy and market prices visible during reidentification",
       %{
         conn: conn
       } do
    import = catalog_import_fixture(%{set_count: 1})

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "50000000-0000-0000-0000-000000000501",
        name: "Lightning Bolt",
        featured_print_id: "50000000-0000-0000-0000-000000000511"
      })

    catalog_set =
      catalog_set_fixture(%{
        catalog_import: import,
        code: "M11",
        name: "Magic 2011",
        set_type: "core",
        released_at: ~D[2010-07-16]
      })

    catalog_print =
      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: catalog_set,
        oracle_card: oracle_card,
        id: "50000000-0000-0000-0000-000000000511",
        set_code: "M11",
        set_name: "Magic 2011",
        collector_number: "146",
        released_at: ~D[2010-07-16],
        prices: %{
          "usd" => "1.23",
          "usd_foil" => "2.34",
          "usd_etched" => nil,
          "eur" => "1.10",
          "eur_foil" => "2.05",
          "tix" => "0.12"
        }
      })

    catalog_print_id = catalog_print.id
    return_to_card_id = Ecto.UUID.generate()

    {:ok, _live, html} =
      live(
        conn,
        ~p"/catalog/mtg/prints/#{catalog_print_id}?#{%{return_to: "show", return_to_card_id: return_to_card_id}}"
      )

    assert html =~ "Add this print"
    refute html =~ "Use this print"
    assert html =~ "Magic 2011"
    assert html =~ "Market prices"

    assert html =~
             ~s(href="/cards/#{return_to_card_id}/edit?catalog_print_id=#{catalog_print_id}&amp;return_to=show")
  end

  test "pack print detail forwards normalized return state into the add-card form", %{conn: conn} do
    synced_catalog_fixture()

    {:ok, detail_live, detail_html} =
      live(
        conn,
        ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{acquisition_context: "pack", sets: ["", "m11", "M11"], q: " lightning bolt "}}"
      )

    assert detail_html =~ "Add this pack card"

    detail_live
    |> element("a", "Add this pack card")
    |> render_click()

    assert_patch(
      detail_live,
      ~p"/catalog/mtg/prints/00000000-0000-0000-0000-000000000146?#{%{acquisition_context: "pack", sets: ["M11"], q: "lightning bolt", add_print: "true", catalog_print_id: "00000000-0000-0000-0000-000000000146"}}"
    )

    form_html = render(detail_live)
    assert form_html =~ "Catalog print"
    assert has_element?(detail_live, "#add-print-modal")
  end

  test "print detail shows a flavor-name line when the active print uses one", %{conn: conn} do
    import = catalog_import_fixture(%{set_count: 1})

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "30000000-0000-0000-0000-000000000451",
        name: "Acidic Slime",
        featured_print_id: "30000000-0000-0000-0000-000000000461"
      })

    catalog_set =
      catalog_set_fixture(%{
        catalog_import: import,
        code: "TMC",
        name: "Teenage Mutant Ninja Turtles x Magic",
        set_type: "memorabilia",
        released_at: ~D[2026-03-06]
      })

    catalog_print_fixture(%{
      catalog_import: import,
      catalog_set: catalog_set,
      oracle_card: oracle_card,
      id: "30000000-0000-0000-0000-000000000461",
      set_code: "TMC",
      set_name: "Teenage Mutant Ninja Turtles x Magic",
      collector_number: "48",
      rarity: "uncommon",
      released_at: ~D[2026-03-06],
      flavor_name: "Marauding Mutagen"
    })

    {:ok, _live, html} =
      live(conn, ~p"/catalog/mtg/prints/30000000-0000-0000-0000-000000000461")

    assert html =~ "Printed as Marauding Mutagen"
  end

  test "print detail localizes release dates and shows only the locale-selected market currency",
       %{
         conn: conn
       } do
    user = user_fixture(%{preferred_locale: "en-GB"})

    import = catalog_import_fixture(%{set_count: 1})

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "50000000-0000-0000-0000-000000000501",
        name: "Lightning Bolt",
        featured_print_id: "50000000-0000-0000-0000-000000000511"
      })

    catalog_set =
      catalog_set_fixture(%{
        catalog_import: import,
        code: "M11",
        name: "Magic 2011",
        set_type: "core",
        released_at: ~D[2010-07-16]
      })

    catalog_print_fixture(%{
      catalog_import: import,
      catalog_set: catalog_set,
      oracle_card: oracle_card,
      id: "50000000-0000-0000-0000-000000000511",
      set_code: "M11",
      set_name: "Magic 2011",
      collector_number: "146",
      released_at: ~D[2010-07-16],
      prices: %{
        "usd" => "1.23",
        "usd_foil" => "2.34",
        "usd_etched" => nil,
        "eur" => "1.10",
        "eur_foil" => "2.05",
        "tix" => "0.12"
      }
    })

    {:ok, _live, html} =
      conn
      |> log_in_user(user)
      |> live(~p"/catalog/mtg/prints/50000000-0000-0000-0000-000000000511")

    assert html =~ "16 Jul 2010"
    assert html =~ "€1.10"
    assert html =~ "Market prices"
    assert html =~ "border-t border-base-300"
    refute html =~ "US$1.23"
    refute html =~ "TIX"
  end

  test "detail pages group local print variations under a base print and note the variant detail",
       %{
         conn: conn
       } do
    import = catalog_import_fixture(%{set_count: 1})

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "30000000-0000-0000-0000-000000000401",
        name: "Diplomatic Relations",
        featured_print_id: "30000000-0000-0000-0000-000000000411"
      })

    catalog_set =
      catalog_set_fixture(%{
        catalog_import: import,
        code: "EOE",
        name: "Edge of Eternities",
        set_type: "expansion",
        released_at: ~D[2025-08-01]
      })

    base_print =
      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: catalog_set,
        oracle_card: oracle_card,
        id: "30000000-0000-0000-0000-000000000411",
        set_code: "EOE",
        set_name: "Edge of Eternities",
        collector_number: "177",
        rarity: "common",
        released_at: ~D[2025-08-01]
      })

    catalog_print_fixture(%{
      catalog_import: import,
      catalog_set: catalog_set,
      oracle_card: oracle_card,
      id: "30000000-0000-0000-0000-000000000412",
      set_code: "EOE",
      set_name: "Edge of Eternities",
      collector_number: "177†",
      rarity: "common",
      released_at: ~D[2026-03-21],
      is_variation: true,
      variation_of_print_id: base_print.id,
      variation_root_print_id: base_print.id
    })

    {:ok, _oracle_live, oracle_html} =
      live(conn, ~p"/catalog/mtg/cards/30000000-0000-0000-0000-000000000401")

    assert oracle_html =~ "Prints"
    assert oracle_html =~ "Variant"
    assert oracle_html =~ "177†"

    {:ok, _print_live, print_html} =
      live(conn, ~p"/catalog/mtg/prints/30000000-0000-0000-0000-000000000412")

    assert print_html =~ "This print is a variant of another local print."
    assert print_html =~ "177†"
    assert print_html =~ "Variant"
    assert print_html =~ "data-related=\"true\""
    assert print_html =~ "data-selected=\"true\""
  end

  defp occurrence_count(text, needle) do
    ~r/#{Regex.escape(needle)}/
    |> Regex.scan(text)
    |> length()
  end

  defp upload_fixture(filename, type) do
    path = Path.expand("../../support/fixtures/files/#{filename}", __DIR__)

    %{
      last_modified: 1_726_000_000_000,
      name: filename,
      content: File.read!(path),
      size: File.stat!(path).size,
      type: type
    }
  end

  defp recognition_upload_fixture(filename) do
    path = Path.expand("../../support/fixtures/recognition/smoke/#{filename}", __DIR__)

    %{
      last_modified: 1_726_000_000_000,
      name: filename,
      content: File.read!(path),
      size: File.stat!(path).size,
      type: "image/png"
    }
  end

  defp put_recognition_adapter(adapter) do
    recognition_config = Application.get_env(:grimoire, Grimoire.Recognition, [])

    Application.put_env(
      :grimoire,
      Grimoire.Recognition,
      Keyword.put(recognition_config, :adapter, adapter)
    )
  end

  defp put_catalog_live_instrumentation(module) do
    catalog_live_config = Application.get_env(:grimoire, GrimoireWeb.CatalogLive.Index, [])

    Application.put_env(
      :grimoire,
      GrimoireWeb.CatalogLive.Index,
      Keyword.put(catalog_live_config, :instrumentation_module, module)
    )
  end

  defp put_catalog_live_retention(module) do
    catalog_live_config = Application.get_env(:grimoire, GrimoireWeb.CatalogLive.Index, [])

    Application.put_env(
      :grimoire,
      GrimoireWeb.CatalogLive.Index,
      Keyword.put(catalog_live_config, :retention_module, module)
    )
  end

  defp retention_root_files(retention_root) do
    if File.dir?(retention_root) do
      retention_root
      |> Path.join("**/*")
      |> Path.wildcard()
      |> Enum.filter(&File.regular?/1)
    else
      []
    end
  end

  defp temp_retention_root do
    Path.join(
      System.tmp_dir!(),
      "grimoire-catalog-live-retention-root-#{System.unique_integer([:positive])}"
    )
  end
end
