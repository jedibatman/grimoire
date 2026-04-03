defmodule Grimoire.Instrumentation do
  @moduledoc """
  Internal product-event recording for collection maintenance and value surfaces.
  """

  import Ecto.Query, warn: false

  require Logger

  alias Grimoire.Accounts.Scope
  alias Grimoire.Instrumentation.ProductEvent
  alias Grimoire.Recognition.{Error, Result}
  alias Grimoire.Repo

  @default_operator_window_days 7
  @default_operator_recent_limit 6
  @recognition_summary_event_names [
    :recognition_match,
    :recognition_no_match,
    :recognition_error
  ]
  @recognition_failure_event_names [:recognition_no_match, :recognition_error]

  @doc """
  Persists a product event for the authenticated user scope.
  """
  def track_product_event(%Scope{} = scope, attrs) when is_map(attrs) do
    attrs =
      attrs
      |> Map.put(:user_id, scope.user.id)
      |> Map.update(:device_class, :unknown, &normalize_device_class/1)
      |> Map.update(:acquisition_context, nil, &normalize_acquisition_context/1)
      |> Map.update(:value_intent, nil, &normalize_value_intent/1)
      |> Map.update(:metadata, %{}, &normalize_metadata/1)

    %ProductEvent{}
    |> ProductEvent.changeset(attrs)
    |> Repo.insert()
    |> case do
      {:ok, %ProductEvent{} = event} ->
        :telemetry.execute(
          [:grimoire, :product_event, :recorded],
          %{count: 1},
          telemetry_metadata(event)
        )

        {:ok, event}

      {:error, %Ecto.Changeset{} = changeset} ->
        Logger.warning(
          "failed to record product event event_name=#{inspect(attrs[:event_name])} errors=#{inspect(changeset.errors)}"
        )

        {:error, changeset}
    end
  end

  @doc """
  Tracks that the user selected a collection add context.
  """
  def track_add_context_selected(%Scope{} = scope, acquisition_context, opts \\ []) do
    track_product_event(scope, %{
      event_name: :collection_add_context_selected,
      surface: Keyword.get(opts, :surface, :collection_index),
      acquisition_context: acquisition_context,
      device_class: Keyword.get(opts, :device_class, :unknown),
      metadata: Map.new(Keyword.get(opts, :metadata, []))
    })
  end

  @doc """
  Tracks that the user chose the set for a pack-add flow.
  """
  def track_pack_set_selected(%Scope{} = scope, opts \\ []) do
    track_product_event(scope, %{
      event_name: :pack_set_selected,
      surface: Keyword.get(opts, :surface, :catalog_index),
      acquisition_context: :pack,
      device_class: Keyword.get(opts, :device_class, :unknown),
      metadata:
        opts
        |> Keyword.take([:set_code])
        |> Map.new()
    })
  end

  @doc """
  Tracks a new collection save from an add flow.
  """
  def track_collection_card_created(%Scope{} = scope, opts \\ []) do
    track_product_event(scope, %{
      event_name: :collection_card_created,
      surface: Keyword.get(opts, :surface, :card_form),
      acquisition_context: Keyword.get(opts, :acquisition_context),
      device_class: Keyword.get(opts, :device_class, :unknown),
      metadata:
        opts
        |> Keyword.take([
          :card_id,
          :catalog_print_id,
          :quantity,
          :save_mode,
          :condition_assist_used
        ])
        |> Map.new()
        |> Map.update(:save_mode, :save, &normalize_save_mode/1)
        |> Map.update(:condition_assist_used, false, &normalize_condition_assist_used/1)
    })
  end

  @doc """
  Tracks a repeat-maintenance save on an existing grouped collection record.
  """
  def track_repeat_maintenance_saved(%Scope{} = scope, opts \\ []) do
    track_product_event(scope, %{
      event_name: :repeat_maintenance_saved,
      surface: Keyword.get(opts, :surface, :card_form),
      acquisition_context: Keyword.get(opts, :acquisition_context),
      device_class: Keyword.get(opts, :device_class, :unknown),
      metadata:
        opts
        |> Keyword.take([:card_id, :catalog_print_id, :quantity, :condition_assist_used])
        |> Map.new()
        |> Map.update(:condition_assist_used, false, &normalize_condition_assist_used/1)
    })
  end

  @doc """
  Tracks engagement with a value-bearing collection surface.
  """
  def track_value_surface_engaged(%Scope{} = scope, value_intent, opts \\ []) do
    track_product_event(scope, %{
      event_name: :value_surface_engaged,
      surface: Keyword.get(opts, :surface, :collection_index),
      value_intent: value_intent,
      acquisition_context: Keyword.get(opts, :acquisition_context),
      device_class: Keyword.get(opts, :device_class, :unknown),
      metadata: Map.new(Keyword.get(opts, :metadata, []))
    })
  end

  @doc """
  Tracks a bounded recognition outcome from the catalog recognition panel.
  """
  def track_recognition_outcome(scope, outcome, opts \\ [])

  def track_recognition_outcome(%Scope{} = scope, {:match, attrs}, opts) when is_map(attrs) do
    track_product_event(scope, %{
      event_name: :recognition_match,
      surface: Keyword.get(opts, :surface, :catalog_index),
      acquisition_context: Keyword.get(opts, :acquisition_context, :single_card) || :single_card,
      device_class: Keyword.get(opts, :device_class, :unknown),
      metadata: recognition_match_metadata(attrs)
    })
  end

  def track_recognition_outcome(%Scope{} = scope, {:no_match, %Result{} = result}, opts) do
    track_product_event(scope, %{
      event_name: :recognition_no_match,
      surface: Keyword.get(opts, :surface, :catalog_index),
      acquisition_context: Keyword.get(opts, :acquisition_context, :single_card) || :single_card,
      device_class: Keyword.get(opts, :device_class, :unknown),
      metadata: recognition_no_match_metadata(result)
    })
  end

  def track_recognition_outcome(%Scope{} = scope, {:error, error}, opts) do
    track_product_event(scope, %{
      event_name: :recognition_error,
      surface: Keyword.get(opts, :surface, :catalog_index),
      acquisition_context: Keyword.get(opts, :acquisition_context, :single_card) || :single_card,
      device_class: Keyword.get(opts, :device_class, :unknown),
      metadata: recognition_error_metadata(error)
    })
  end

  @doc """
  Returns a bounded operator-facing usage summary from persisted product events.
  """
  def operator_usage_summary(opts \\ []) do
    recent_limit = normalize_operator_recent_limit(Keyword.get(opts, :recent_limit))
    window_days = normalize_operator_window_days(Keyword.get(opts, :window_days))
    now = Keyword.get(opts, :now, DateTime.utc_now())
    window_started_at = DateTime.add(now, -window_days * 24 * 60 * 60, :second)

    recent_activity =
      ProductEvent
      |> order_by([event], desc: event.inserted_at, desc: event.id)
      |> limit(^recent_limit)
      |> Repo.all()
      |> Enum.map(&operator_activity_row/1)

    summary =
      ProductEvent
      |> where([event], event.inserted_at >= ^window_started_at)
      |> select([event], %{
        total_count: count(event.id),
        active_user_count: count(event.user_id, :distinct),
        last_seen_at: max(event.inserted_at)
      })
      |> Repo.one() || %{total_count: 0, active_user_count: 0, last_seen_at: nil}

    Map.merge(summary, %{
      window_days: window_days,
      recent_activity: recent_activity
    })
  end

  @doc """
  Returns a bounded operator-facing recognition summary from persisted product events.
  """
  def operator_recognition_summary(opts \\ []) do
    window_days = normalize_operator_window_days(Keyword.get(opts, :window_days))
    now = Keyword.get(opts, :now, DateTime.utc_now())
    window_started_at = DateTime.add(now, -window_days * 24 * 60 * 60, :second)

    grouped_counts =
      ProductEvent
      |> where(
        [event],
        event.inserted_at >= ^window_started_at and
          event.event_name in ^@recognition_summary_event_names
      )
      |> group_by([event], event.event_name)
      |> select([event], %{
        event_name: event.event_name,
        count: count(event.id),
        last_seen_at: max(event.inserted_at)
      })
      |> Repo.all()

    latest_failure =
      ProductEvent
      |> where(
        [event],
        event.inserted_at >= ^window_started_at and
          event.event_name in ^@recognition_failure_event_names
      )
      |> order_by([event], desc: event.inserted_at, desc: event.id)
      |> limit(1)
      |> Repo.one()
      |> case do
        %ProductEvent{} = event -> operator_recognition_failure_row(event)
        nil -> nil
      end

    %{
      source: :recognition,
      window_days: window_days,
      attempt_count: Enum.reduce(grouped_counts, 0, &(&1.count + &2)),
      match_count: grouped_count(grouped_counts, :recognition_match),
      failure_count:
        grouped_count(grouped_counts, :recognition_no_match) +
          grouped_count(grouped_counts, :recognition_error),
      last_seen_at:
        grouped_counts
        |> Enum.map(& &1.last_seen_at)
        |> latest_datetime(),
      latest_failure: latest_failure
    }
  end

  @doc """
  Returns recent product events for the authenticated user.
  """
  def list_product_events(%Scope{} = scope, opts \\ []) do
    limit = Keyword.get(opts, :limit, 50)
    event_name = Keyword.get(opts, :event_name)

    ProductEvent
    |> where([event], event.user_id == ^scope.user.id)
    |> maybe_filter_event_name(event_name)
    |> order_by([event], desc: event.inserted_at, desc: event.id)
    |> limit(^limit)
    |> Repo.all()
  end

  @doc """
  Reads the normalized device class from LiveView connect params.
  """
  def device_class_from_socket(socket) do
    if Phoenix.LiveView.connected?(socket) do
      socket
      |> Phoenix.LiveView.get_connect_params()
      |> device_class_from_connect_params()
    else
      :unknown
    end
  end

  @doc """
  Reads the normalized device class from a connect-param map.
  """
  def device_class_from_connect_params(params) when is_map(params) do
    params
    |> Map.get("device_class")
    |> normalize_device_class()
  end

  def device_class_from_connect_params(_params), do: :unknown

  @doc """
  Normalizes a device-class value for product events.
  """
  def normalize_device_class(value)

  def normalize_device_class(value) when value in [:mobile, "mobile"], do: :mobile
  def normalize_device_class(value) when value in [:tablet, "tablet"], do: :tablet
  def normalize_device_class(value) when value in [:desktop, "desktop"], do: :desktop
  def normalize_device_class(_value), do: :unknown

  @doc """
  Normalizes an acquisition context for product events.
  """
  def normalize_acquisition_context(value)

  def normalize_acquisition_context(value) when value in [:single_card, "single_card"],
    do: :single_card

  def normalize_acquisition_context(value) when value in [:pack, "pack"], do: :pack
  def normalize_acquisition_context(value) when value in [:manual, "manual"], do: :manual
  def normalize_acquisition_context(nil), do: nil
  def normalize_acquisition_context(""), do: nil
  def normalize_acquisition_context(_value), do: nil

  @doc """
  Normalizes a save mode for collection-card-created product events.
  """
  def normalize_save_mode(value)

  def normalize_save_mode(value) when value in [:save, "save"], do: :save

  def normalize_save_mode(value)
      when value in [:save_and_add_another, "save_and_add_another"],
      do: :save_and_add_another

  def normalize_save_mode(_value), do: :save

  defp normalize_condition_assist_used(value) when value in [true, "true"], do: true
  defp normalize_condition_assist_used(_value), do: false

  @doc """
  Normalizes a value intent for product events.
  """
  def normalize_value_intent(value)

  def normalize_value_intent(value) when value in [:collection_overview, "collection_overview"],
    do: :collection_overview

  def normalize_value_intent(value) when value in [:highest_value_sort, "highest_value_sort"],
    do: :highest_value_sort

  def normalize_value_intent(value) when value in [:card_detail, "card_detail"],
    do: :card_detail

  def normalize_value_intent(nil), do: nil
  def normalize_value_intent(""), do: nil
  def normalize_value_intent(_value), do: nil

  defp recognition_match_metadata(attrs) do
    %{}
    |> maybe_put_metadata(
      :oracle_card_id,
      Map.get(attrs, :oracle_card_id) || Map.get(attrs, "oracle_card_id")
    )
    |> maybe_put_metadata(
      :confidence,
      Map.get(attrs, :confidence) || Map.get(attrs, "confidence")
    )
  end

  defp recognition_no_match_metadata(%Result{} = result) do
    %{}
    |> maybe_put_metadata(:failure_reason, result.failure_reason)
    |> maybe_put_metadata(:oracle_card_id, result.oracle_card_id)
    |> maybe_put_metadata(:confidence, result.confidence)
  end

  defp recognition_error_metadata(%Error{} = error) do
    recognition_error_metadata(%{reason: error.reason, details: error.details})
  end

  defp recognition_error_metadata(%{reason: reason, details: details}) do
    %{}
    |> maybe_put_metadata(:error_reason, reason)
    |> maybe_put_metadata(:detail_reason, extract_recognition_detail_reason(details))
    |> maybe_put_metadata(:exit_code, extract_recognition_exit_code(details))
  end

  defp recognition_error_metadata(_error), do: %{}

  defp extract_recognition_detail_reason(details) when is_map(details) do
    Map.get(details, :reason) || Map.get(details, "reason")
  end

  defp extract_recognition_detail_reason(_details), do: nil

  defp extract_recognition_exit_code(details) when is_map(details) do
    Map.get(details, :exit_code) || Map.get(details, "exit_code")
  end

  defp extract_recognition_exit_code(_details), do: nil

  defp maybe_put_metadata(metadata, _key, nil), do: metadata
  defp maybe_put_metadata(metadata, key, value), do: Map.put(metadata, key, value)

  defp operator_activity_row(%ProductEvent{} = event) do
    %{
      id: event.id,
      source: :product_event,
      occurred_at: event.inserted_at,
      event_name: event.event_name,
      surface: event.surface,
      device_class: event.device_class,
      acquisition_context: event.acquisition_context,
      value_intent: event.value_intent,
      metadata: event.metadata
    }
  end

  defp operator_recognition_failure_row(%ProductEvent{} = event) do
    %{
      id: event.id,
      event_name: event.event_name,
      occurred_at: event.inserted_at,
      surface: event.surface,
      device_class: event.device_class,
      acquisition_context: event.acquisition_context,
      metadata: event.metadata
    }
  end

  defp grouped_count(grouped_counts, event_name) do
    Enum.find_value(grouped_counts, 0, fn
      %{event_name: ^event_name, count: count} -> count
      _group -> false
    end)
  end

  defp latest_datetime(datetimes) do
    Enum.reduce(datetimes, nil, fn
      %DateTime{} = datetime, nil ->
        datetime

      %DateTime{} = datetime, %DateTime{} = latest ->
        if DateTime.compare(datetime, latest) == :gt, do: datetime, else: latest

      _datetime, latest ->
        latest
    end)
  end

  defp normalize_operator_recent_limit(limit) when is_integer(limit) and limit > 0, do: limit
  defp normalize_operator_recent_limit(_limit), do: @default_operator_recent_limit

  defp normalize_operator_window_days(window_days)
       when is_integer(window_days) and window_days > 0,
       do: window_days

  defp normalize_operator_window_days(_window_days), do: @default_operator_window_days

  defp maybe_filter_event_name(query, nil), do: query

  defp maybe_filter_event_name(query, event_name) do
    where(query, [event], event.event_name == ^event_name)
  end

  defp telemetry_metadata(%ProductEvent{} = event) do
    %{
      event_name: event.event_name |> to_string(),
      surface: event.surface |> to_string(),
      device_class: event.device_class |> to_string(),
      acquisition_context: to_string_or_none(event.acquisition_context),
      value_intent: to_string_or_none(event.value_intent)
    }
  end

  defp normalize_metadata(metadata) when is_map(metadata) do
    metadata
    |> Enum.map(fn {key, value} -> {to_string(key), normalize_metadata_value(value)} end)
    |> Map.new()
  end

  defp normalize_metadata(_metadata), do: %{}

  defp normalize_metadata_value(value) when is_boolean(value), do: value

  defp normalize_metadata_value(value) when is_atom(value), do: Atom.to_string(value)

  defp normalize_metadata_value(value) when is_map(value), do: normalize_metadata(value)

  defp normalize_metadata_value(value) when is_list(value),
    do: Enum.map(value, &normalize_metadata_value/1)

  defp normalize_metadata_value(value), do: value

  defp to_string_or_none(nil), do: "none"
  defp to_string_or_none(value), do: to_string(value)
end
