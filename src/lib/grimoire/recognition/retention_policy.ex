defmodule Grimoire.Recognition.RetentionPolicy do
  @moduledoc """
  Singleton operator policy governing whether recognition uploads stay
  ephemeral or are retained for a bounded lifecycle.
  """

  use Ecto.Schema
  import Ecto.Changeset

  @modes [:ephemeral_only, :retain_for_24_hours]

  @type mode :: :ephemeral_only | :retain_for_24_hours

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "recognition_retention_policies" do
    field :singleton, :boolean, default: true
    field :mode, Ecto.Enum, values: @modes, default: :ephemeral_only

    timestamps(type: :utc_datetime)
  end

  @type t :: %__MODULE__{
          id: Ecto.UUID.t() | nil,
          singleton: boolean(),
          mode: mode(),
          inserted_at: DateTime.t() | nil,
          updated_at: DateTime.t() | nil
        }

  @doc """
  Builds a changeset for the global recognition retention policy row.
  """
  @spec changeset(t(), map()) :: Ecto.Changeset.t()
  def changeset(%__MODULE__{} = policy, attrs) when is_map(attrs) do
    policy
    |> cast(attrs, [:singleton, :mode])
    |> put_singleton_default()
    |> validate_required([:singleton, :mode])
    |> validate_inclusion(:singleton, [true])
    |> unique_constraint(:singleton)
  end

  @doc """
  Returns the accepted persisted policy modes as strings.
  """
  @spec mode_values() :: [String.t()]
  def mode_values do
    Enum.map(@modes, &Atom.to_string/1)
  end

  defp put_singleton_default(changeset) do
    case get_field(changeset, :singleton) do
      nil -> put_change(changeset, :singleton, true)
      _value -> changeset
    end
  end
end
