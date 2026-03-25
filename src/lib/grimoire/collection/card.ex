defmodule Grimoire.Collection.Card do
  @moduledoc """
  A single owned collectible card in a user's collection.

  The initial schema is optimized for Magic: The Gathering without preventing
  future support for other trading card games.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Accounts.{Scope, User}

  @games [:mtg, :pokemon, :lorcana, :yugioh, :other]
  @conditions [:mint, :near_mint, :light_played, :moderately_played, :heavily_played, :damaged]

  @type game :: unquote(Enum.reduce(@games, &{:|, [], [&1, &2]}))
  @type condition ::
          unquote(Enum.reduce(@conditions, &{:|, [], [&1, &2]}))

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "cards" do
    field :game, Ecto.Enum, values: @games, default: :mtg
    field :name, :string
    field :set_code, :string
    field :collector_number, :string
    field :quantity, :integer
    field :condition, Ecto.Enum, values: @conditions, default: :near_mint
    field :notes, :string

    belongs_to :user, User

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds an card changeset scoped to the given authenticated user.
  """
  def changeset(card, attrs, %Scope{user: %User{id: user_id}}) do
    card
    |> cast(attrs, [:game, :name, :set_code, :collector_number, :quantity, :condition, :notes])
    |> validate_required([:game, :name, :quantity, :condition])
    |> validate_number(:quantity, greater_than: 0)
    |> update_change(:name, &normalize_string/1)
    |> update_change(:set_code, &normalize_set_code/1)
    |> update_change(:collector_number, &normalize_string/1)
    |> update_change(:notes, &normalize_optional_string/1)
    |> put_change(:user_id, user_id)
  end

  defp normalize_string(value) when is_binary(value), do: String.trim(value)
  defp normalize_string(value), do: value

  defp normalize_optional_string(value) when is_binary(value) do
    value
    |> String.trim()
    |> case do
      "" -> nil
      trimmed -> trimmed
    end
  end

  defp normalize_optional_string(value), do: value

  defp normalize_set_code(value) when is_binary(value) do
    value
    |> normalize_optional_string()
    |> case do
      nil -> nil
      set_code -> String.upcase(set_code)
    end
  end

  defp normalize_set_code(value), do: value
end
