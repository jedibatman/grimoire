defmodule Grimoire.ProductEventsTest do
  use Grimoire.DataCase, async: true

  import Grimoire.AccountsFixtures

  alias Grimoire.Instrumentation
  alias Grimoire.Instrumentation.ProductEvent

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
end
