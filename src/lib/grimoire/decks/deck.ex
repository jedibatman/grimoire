defmodule Grimoire.Decks.Deck do
  @moduledoc """
  A persisted MTG deck owned by a single authenticated user.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Accounts.{Scope, User}
  alias Grimoire.Decks.{Commander, Entry}

  @formats [
    :commander,
    :standard,
    :pioneer,
    :modern,
    :legacy,
    :vintage,
    :pauper,
    :explorer,
    :historic,
    :timeless,
    :alchemy,
    :brawl,
    :oathbreaker
  ]

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "decks" do
    field :name, :string
    field :format, Ecto.Enum, values: @formats, default: :commander
    field :notes, :string

    belongs_to :user, User
    has_many :entries, Entry
    has_many :commanders, Commander

    timestamps(type: :utc_datetime)
  end

  @doc """
  Returns the deck formats supported by the current metadata shell.
  """
  def formats, do: @formats

  @doc """
  Returns select options for deck format inputs.
  """
  def format_options do
    Enum.map(@formats, &{format_label(&1), &1})
  end

  @doc """
  Builds a deck changeset scoped to the authenticated user.
  """
  def changeset(deck, attrs, %Scope{user: %User{id: user_id}}) do
    attrs
    |> Map.new()
    |> put_scoped_user_id(user_id)
    |> then(&changeset(deck, &1))
  end

  @doc """
  Builds an unscoped deck changeset.
  """
  def changeset(deck, attrs) do
    deck
    |> cast(attrs, [:name, :format, :notes, :user_id])
    |> update_change(:name, &normalize_required_string/1)
    |> update_change(:notes, &normalize_optional_string/1)
    |> validate_required([:name, :format, :user_id])
    |> validate_length(:name, max: 120)
    |> validate_length(:notes, max: 1_000)
    |> foreign_key_constraint(:user_id)
  end

  defp format_label(:oathbreaker), do: "Oathbreaker"

  defp format_label(format) when is_atom(format) do
    format
    |> Atom.to_string()
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp normalize_required_string(value) when is_binary(value), do: String.trim(value)
  defp normalize_required_string(value), do: value

  defp put_scoped_user_id(attrs, user_id) do
    if Enum.all?(Map.keys(attrs), &is_binary/1) do
      Map.put(attrs, "user_id", user_id)
    else
      Map.put(attrs, :user_id, user_id)
    end
  end

  defp normalize_optional_string(value) when is_binary(value) do
    value
    |> String.trim()
    |> case do
      "" -> nil
      trimmed -> trimmed
    end
  end

  defp normalize_optional_string(value), do: value
end
