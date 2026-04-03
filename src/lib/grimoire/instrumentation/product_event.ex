defmodule Grimoire.Instrumentation.ProductEvent do
  @moduledoc """
  Persisted internal product events for collection-maintenance behavior.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Accounts.User

  @event_names [
    :collection_add_context_selected,
    :pack_set_selected,
    :collection_card_created,
    :repeat_maintenance_saved,
    :value_surface_engaged,
    :recognition_match,
    :recognition_no_match,
    :recognition_error
  ]

  @surfaces [:collection_index, :catalog_index, :catalog_show, :card_form, :card_show]
  @device_classes [:mobile, :tablet, :desktop, :unknown]
  @acquisition_contexts [:single_card, :pack, :manual]
  @value_intents [:collection_overview, :highest_value_sort, :card_detail]

  @type event_name :: unquote(Enum.reduce(@event_names, &{:|, [], [&1, &2]}))
  @type surface :: unquote(Enum.reduce(@surfaces, &{:|, [], [&1, &2]}))
  @type device_class :: unquote(Enum.reduce(@device_classes, &{:|, [], [&1, &2]}))
  @type acquisition_context :: unquote(Enum.reduce(@acquisition_contexts, &{:|, [], [&1, &2]}))
  @type value_intent :: unquote(Enum.reduce(@value_intents, &{:|, [], [&1, &2]}))

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "product_events" do
    field :event_name, Ecto.Enum, values: @event_names
    field :surface, Ecto.Enum, values: @surfaces
    field :device_class, Ecto.Enum, values: @device_classes, default: :unknown
    field :acquisition_context, Ecto.Enum, values: @acquisition_contexts
    field :value_intent, Ecto.Enum, values: @value_intents
    field :metadata, :map, default: %{}

    belongs_to :user, User

    timestamps(type: :utc_datetime, updated_at: false)
  end

  @doc """
  Builds a changeset for a persisted product event.
  """
  def changeset(product_event, attrs) do
    product_event
    |> cast(attrs, [
      :event_name,
      :surface,
      :device_class,
      :acquisition_context,
      :value_intent,
      :metadata,
      :user_id
    ])
    |> put_default_metadata()
    |> validate_required([:event_name, :surface, :device_class, :user_id])
    |> validate_metadata_map()
    |> foreign_key_constraint(:user_id)
  end

  defp put_default_metadata(changeset) do
    case get_field(changeset, :metadata) do
      nil -> put_change(changeset, :metadata, %{})
      _metadata -> changeset
    end
  end

  defp validate_metadata_map(changeset) do
    case get_field(changeset, :metadata) do
      metadata when is_map(metadata) -> changeset
      _other -> add_error(changeset, :metadata, "must be a map")
    end
  end
end
