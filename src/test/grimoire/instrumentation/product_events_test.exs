defmodule Grimoire.ProductEventsTest do
  use Grimoire.DataCase, async: true

  import Ecto.Query
  import Grimoire.AccountsFixtures

  alias Grimoire.Instrumentation
  alias Grimoire.Instrumentation.ProductEvent
  alias Grimoire.Recognition.{Error, Result}
  alias Grimoire.Repo

  test "track_product_event persists normalized metadata and emits telemetry" do
    scope = user_scope_fixture()
    test_pid = self()
    handler_id = "product-event-test-#{System.unique_integer([:positive])}"

    :telemetry.attach(
      handler_id,
      [:grimoire, :product_event, :recorded],
      fn event, measurements, metadata, pid ->
        send(pid, {event, measurements, metadata})
      end,
      test_pid
    )

    on_exit(fn -> :telemetry.detach(handler_id) end)

    assert {:ok, %ProductEvent{} = event} =
             Instrumentation.track_product_event(scope, %{
               event_name: :value_surface_engaged,
               surface: :collection_index,
               device_class: "mobile",
               acquisition_context: "pack",
               value_intent: "highest_value_sort",
               metadata: %{sort: :value_desc, nested: %{surface: :cards}}
             })

    assert event.event_name == :value_surface_engaged
    assert event.surface == :collection_index
    assert event.device_class == :mobile
    assert event.acquisition_context == :pack
    assert event.value_intent == :highest_value_sort
    assert event.metadata == %{"sort" => "value_desc", "nested" => %{"surface" => "cards"}}

    assert_receive {[:grimoire, :product_event, :recorded], %{count: 1}, metadata}
    assert metadata.event_name == "value_surface_engaged"
    assert metadata.surface == "collection_index"
    assert metadata.device_class == "mobile"
    assert metadata.acquisition_context == "pack"
    assert metadata.value_intent == "highest_value_sort"

    event_id = event.id

    assert [%ProductEvent{id: ^event_id}] =
             Instrumentation.list_product_events(scope, limit: 1)
  end

  test "track_product_event rejects unknown event names" do
    scope = user_scope_fixture()

    assert {:error, changeset} =
             Instrumentation.track_product_event(scope, %{
               event_name: "not-a-real-event",
               surface: :collection_index,
               device_class: :desktop
             })

    assert "is invalid" in errors_on(changeset).event_name
  end

  test "track_collection_card_created normalizes save_mode metadata" do
    scope = user_scope_fixture()

    assert {:ok, %ProductEvent{} = continued_event} =
             Instrumentation.track_collection_card_created(scope,
               acquisition_context: :pack,
               device_class: :mobile,
               card_id: Ecto.UUID.generate(),
               catalog_print_id: Ecto.UUID.generate(),
               quantity: 2,
               save_mode: "save_and_add_another"
             )

    assert continued_event.metadata["save_mode"] == "save_and_add_another"
    assert continued_event.metadata["quantity"] == 2
    assert continued_event.metadata["condition_assist_used"] == false

    assert {:ok, %ProductEvent{} = defaulted_event} =
             Instrumentation.track_collection_card_created(scope,
               acquisition_context: :pack,
               device_class: :mobile,
               card_id: Ecto.UUID.generate(),
               catalog_print_id: Ecto.UUID.generate(),
               quantity: 1,
               save_mode: "forged-mode"
             )

    assert defaulted_event.metadata["save_mode"] == "save"
    assert defaulted_event.metadata["condition_assist_used"] == false
  end

  test "condition-assist usage metadata stays boolean-only for collection save events" do
    scope = user_scope_fixture()

    assert {:ok, %ProductEvent{} = created_event} =
             Instrumentation.track_collection_card_created(scope,
               acquisition_context: :pack,
               device_class: :mobile,
               card_id: Ecto.UUID.generate(),
               catalog_print_id: Ecto.UUID.generate(),
               quantity: 2,
               save_mode: :save,
               condition_assist_used: true
             )

    assert created_event.metadata["condition_assist_used"] == true
    assert is_boolean(created_event.metadata["condition_assist_used"])

    assert {:ok, %ProductEvent{} = malformed_created_event} =
             Instrumentation.track_collection_card_created(scope,
               acquisition_context: :pack,
               device_class: :mobile,
               card_id: Ecto.UUID.generate(),
               catalog_print_id: Ecto.UUID.generate(),
               quantity: 1,
               save_mode: :save,
               condition_assist_used: "tmp/condition_assist_card.jpg"
             )

    assert malformed_created_event.metadata["condition_assist_used"] == false
    assert is_boolean(malformed_created_event.metadata["condition_assist_used"])

    assert {:ok, %ProductEvent{} = maintenance_event} =
             Instrumentation.track_repeat_maintenance_saved(scope,
               acquisition_context: :manual,
               device_class: :desktop,
               card_id: Ecto.UUID.generate(),
               catalog_print_id: Ecto.UUID.generate(),
               quantity: 3,
               condition_assist_used: %{path: "/tmp/condition_assist_card.jpg"}
             )

    assert maintenance_event.metadata["condition_assist_used"] == false
    assert is_boolean(maintenance_event.metadata["condition_assist_used"])
    assert maintenance_event.metadata["quantity"] == 3
  end

  test "track_recognition_outcome persists redacted metadata across recognition outcomes" do
    scope = user_scope_fixture()
    oracle_card_id = Ecto.UUID.generate()

    assert {:ok, %ProductEvent{} = match_event} =
             Instrumentation.track_recognition_outcome(
               scope,
               {:match,
                %{
                  oracle_card_id: oracle_card_id,
                  confidence: 0.99,
                  image_path: "/tmp/leaked-upload.png",
                  stderr: "should not persist",
                  retention_mode: "retain_for_24_hours",
                  retained_artifact_id: Ecto.UUID.generate(),
                  storage_key: "2026/04/03/opaque-upload.jpg"
                }},
               surface: :catalog_index,
               device_class: :mobile,
               acquisition_context: :single_card
             )

    assert match_event.event_name == :recognition_match
    assert match_event.metadata == %{"oracle_card_id" => oracle_card_id, "confidence" => 0.99}
    refute_unbounded_recognition_metadata!(match_event.metadata)

    no_match_result = %Result{
      status: :no_match,
      oracle_card_id: oracle_card_id,
      name: "Lightning Bolt",
      confidence: 0.62,
      failure_reason: "ambiguous_match",
      message: "Recognition found multiple close matches.",
      raw: %{
        "status" => "no_match",
        "oracle_card_id" => oracle_card_id,
        "name" => "Lightning Bolt",
        "failure_reason" => "ambiguous_match",
        "confidence" => 0.62,
        "image_path" => "/tmp/leaked-upload.png",
        "temp_path" => "/tmp/leaked-upload.png",
        "retained_artifact_id" => Ecto.UUID.generate(),
        "storage_key" => "2026/04/03/opaque-upload.jpg"
      }
    }

    assert {:ok, %ProductEvent{} = no_match_event} =
             Instrumentation.track_recognition_outcome(
               scope,
               {:no_match, no_match_result},
               surface: :catalog_index,
               device_class: :mobile,
               acquisition_context: :single_card
             )

    assert no_match_event.event_name == :recognition_no_match

    assert no_match_event.metadata == %{
             "failure_reason" => "ambiguous_match",
             "oracle_card_id" => oracle_card_id,
             "confidence" => 0.62
           }

    refute_unbounded_recognition_metadata!(no_match_event.metadata)

    invalid_response_error = %Error{
      reason: :invalid_response,
      message: "Recognition runtime returned an invalid response.",
      details: %{
        reason: :invalid_json,
        stderr: "panic: should not persist",
        temp_path: "/tmp/leaked-upload.png",
        retention_mode: "retain_for_24_hours",
        storage_key: "2026/04/03/opaque-upload.jpg"
      }
    }

    assert {:ok, %ProductEvent{} = invalid_response_event} =
             Instrumentation.track_recognition_outcome(
               scope,
               {:error, invalid_response_error},
               surface: :catalog_index,
               device_class: :desktop,
               acquisition_context: :single_card
             )

    assert invalid_response_event.event_name == :recognition_error

    assert invalid_response_event.metadata == %{
             "error_reason" => "invalid_response",
             "detail_reason" => "invalid_json"
           }

    refute_unbounded_recognition_metadata!(invalid_response_event.metadata)

    runtime_failed_error = %Error{
      reason: :runtime_failed,
      message: "Recognition runtime failed before returning a valid result.",
      details: %{
        exit_code: 17,
        stderr: "panic: should not persist",
        image_path: "/tmp/leaked-upload.png",
        retained_artifact_id: Ecto.UUID.generate(),
        retention_path: "/recognition-retention/opaque-upload.jpg"
      }
    }

    assert {:ok, %ProductEvent{} = runtime_failed_event} =
             Instrumentation.track_recognition_outcome(
               scope,
               {:error, runtime_failed_error},
               surface: :catalog_index,
               device_class: :desktop,
               acquisition_context: :single_card
             )

    assert runtime_failed_event.event_name == :recognition_error

    assert runtime_failed_event.metadata == %{
             "error_reason" => "runtime_failed",
             "exit_code" => 17
           }

    refute_unbounded_recognition_metadata!(runtime_failed_event.metadata)

    runtime_failed_event_id = runtime_failed_event.id
    invalid_response_event_id = invalid_response_event.id

    assert events =
             Instrumentation.list_product_events(scope,
               event_name: :recognition_error,
               limit: 2
             )

    assert Enum.map(events, & &1.id) |> Enum.sort() ==
             Enum.sort([runtime_failed_event_id, invalid_response_event_id])
  end

  test "operator_usage_summary keeps bounded recognition metadata on recent activity rows" do
    now = ~U[2026-04-02 18:00:00Z]
    scope = user_scope_fixture()

    assert {:ok, %ProductEvent{} = recognition_event} =
             Instrumentation.track_recognition_outcome(
               scope,
               {:error,
                %Error{
                  reason: :invalid_response,
                  message: "Recognition runtime returned an invalid response.",
                  details: %{reason: :invalid_json, stderr: "nope"}
                }},
               surface: :catalog_index,
               device_class: :mobile,
               acquisition_context: :single_card
             )

    set_product_event_inserted_at(recognition_event, now)

    summary = Instrumentation.operator_usage_summary(now: now, window_days: 7, recent_limit: 1)

    assert [%{event_name: :recognition_error, metadata: metadata}] = summary.recent_activity
    assert metadata == %{"error_reason" => "invalid_response", "detail_reason" => "invalid_json"}
    refute_unbounded_recognition_metadata!(metadata)
  end

  test "operator_recognition_summary returns bounded counts and latest failure detail" do
    now = ~U[2026-04-02 18:00:00Z]
    outside_window_at = DateTime.add(now, -10 * 24 * 60 * 60, :second)
    match_at = DateTime.add(now, -4 * 60 * 60, :second)
    no_match_at = DateTime.add(now, -2 * 60 * 60, :second)
    latest_failure_at = DateTime.add(now, -30 * 60, :second)

    scope = user_scope_fixture()

    assert {:ok, %ProductEvent{} = outside_window_event} =
             Instrumentation.track_recognition_outcome(
               scope,
               {:match,
                %{
                  oracle_card_id: Ecto.UUID.generate(),
                  confidence: 0.93,
                  image_path: "/tmp/old.png"
                }},
               surface: :catalog_index,
               device_class: :desktop,
               acquisition_context: :single_card
             )

    assert {:ok, %ProductEvent{} = match_event} =
             Instrumentation.track_recognition_outcome(
               scope,
               {:match,
                %{
                  oracle_card_id: Ecto.UUID.generate(),
                  confidence: 0.99,
                  temp_path: "/tmp/match.png"
                }},
               surface: :catalog_index,
               device_class: :mobile,
               acquisition_context: :single_card
             )

    assert {:ok, %ProductEvent{} = no_match_event} =
             Instrumentation.track_recognition_outcome(
               scope,
               {:no_match,
                %Result{
                  status: :no_match,
                  confidence: 0.62,
                  failure_reason: "ambiguous_match",
                  raw: %{"temp_path" => "/tmp/no-match.png"}
                }},
               surface: :catalog_index,
               device_class: :mobile,
               acquisition_context: :single_card
             )

    assert {:ok, %ProductEvent{} = latest_failure_event} =
             Instrumentation.track_recognition_outcome(
               scope,
               {:error,
                %Error{
                  reason: :runtime_failed,
                  message: "Recognition runtime failed before returning a valid result.",
                  details: %{exit_code: 17, stderr: "panic: should not persist"}
                }},
               surface: :catalog_index,
               device_class: :desktop,
               acquisition_context: :single_card
             )

    set_product_event_inserted_at(outside_window_event, outside_window_at)
    set_product_event_inserted_at(match_event, match_at)
    set_product_event_inserted_at(no_match_event, no_match_at)
    set_product_event_inserted_at(latest_failure_event, latest_failure_at)

    summary = Instrumentation.operator_recognition_summary(now: now, window_days: 7)

    assert summary.source == :recognition
    assert summary.window_days == 7
    assert summary.attempt_count == 3
    assert summary.match_count == 1
    assert summary.failure_count == 2
    assert summary.last_seen_at == latest_failure_at

    assert summary.latest_failure == %{
             id: latest_failure_event.id,
             event_name: :recognition_error,
             occurred_at: latest_failure_at,
             surface: :catalog_index,
             device_class: :desktop,
             acquisition_context: :single_card,
             metadata: %{"error_reason" => "runtime_failed", "exit_code" => 17}
           }

    refute_unbounded_recognition_metadata!(summary.latest_failure.metadata)
  end

  test "operator_usage_summary returns bounded counts and recent activity" do
    now = ~U[2026-04-02 18:00:00Z]
    outside_window_at = DateTime.add(now, -10 * 24 * 60 * 60, :second)
    within_window_at = DateTime.add(now, -2 * 60 * 60, :second)
    latest_at = DateTime.add(now, -30 * 60, :second)

    scope = user_scope_fixture()
    other_scope = user_scope_fixture()

    assert {:ok, %ProductEvent{} = outside_window_event} =
             Instrumentation.track_add_context_selected(scope, :single_card,
               surface: :collection_index,
               device_class: :desktop
             )

    assert {:ok, %ProductEvent{} = within_window_event} =
             Instrumentation.track_collection_card_created(other_scope,
               acquisition_context: :pack,
               surface: :card_form,
               device_class: :mobile,
               card_id: Ecto.UUID.generate(),
               catalog_print_id: Ecto.UUID.generate(),
               quantity: 2
             )

    assert {:ok, %ProductEvent{} = latest_event} =
             Instrumentation.track_value_surface_engaged(scope, :highest_value_sort,
               surface: :card_show,
               device_class: :tablet
             )

    set_product_event_inserted_at(outside_window_event, outside_window_at)
    set_product_event_inserted_at(within_window_event, within_window_at)
    set_product_event_inserted_at(latest_event, latest_at)

    summary =
      Instrumentation.operator_usage_summary(now: now, window_days: 7, recent_limit: 2)

    assert summary.window_days == 7
    assert summary.total_count == 2
    assert summary.active_user_count == 2
    assert summary.last_seen_at == latest_at

    assert Enum.map(summary.recent_activity, & &1.id) == [latest_event.id, within_window_event.id]

    assert [latest_activity, within_window_activity] = summary.recent_activity

    assert latest_activity.source == :product_event
    assert latest_activity.event_name == :value_surface_engaged
    assert latest_activity.surface == :card_show
    assert latest_activity.value_intent == :highest_value_sort
    assert latest_activity.device_class == :tablet
    assert latest_activity.occurred_at == latest_at

    assert within_window_activity.source == :product_event
    assert within_window_activity.event_name == :collection_card_created
    assert within_window_activity.surface == :card_form
    assert within_window_activity.acquisition_context == :pack
    assert within_window_activity.device_class == :mobile
    assert within_window_activity.occurred_at == within_window_at
  end

  defp refute_unbounded_recognition_metadata!(metadata) when is_map(metadata) do
    refute Map.has_key?(metadata, "image_path")
    refute Map.has_key?(metadata, "temp_path")
    refute Map.has_key?(metadata, "stderr")
    refute Map.has_key?(metadata, "retention_mode")
    refute Map.has_key?(metadata, "retained_artifact_id")
    refute Map.has_key?(metadata, "storage_key")
    refute Map.has_key?(metadata, "retention_path")

    refute Enum.any?(Map.values(metadata), fn value ->
             is_binary(value) and
               (String.contains?(value, "/tmp/") or
                  String.contains?(String.downcase(value), "stderr") or
                  String.contains?(value, "/recognition-retention/") or
                  String.contains?(value, "opaque-upload"))
           end)
  end

  defp set_product_event_inserted_at(%ProductEvent{} = event, inserted_at) do
    from(product_event in ProductEvent, where: product_event.id == ^event.id)
    |> Repo.update_all(set: [inserted_at: inserted_at])
  end
end
