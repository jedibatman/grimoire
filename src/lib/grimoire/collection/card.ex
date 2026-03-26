defmodule Grimoire.Collection.Card do
  @moduledoc """
  A single owned collectible card in a user's collection.

  The initial schema is optimized for Magic: The Gathering without preventing
  future support for other trading card games.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Accounts.{Scope, User}
  alias Grimoire.Catalog.Print, as: CatalogPrint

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

    belongs_to :catalog_print, CatalogPrint
    belongs_to :user, User

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a card changeset scoped to the given authenticated user.
  """
  def changeset(card, attrs, %Scope{user: %User{id: user_id}}, opts \\ []) do
    catalog_print_result = Keyword.get(opts, :catalog_print_result, :missing)

    card
    |> cast(attrs, [
      :catalog_print_id,
      :game,
      :name,
      :set_code,
      :collector_number,
      :quantity,
      :condition,
      :notes
    ])
    |> update_change(:catalog_print_id, &normalize_optional_string/1)
    |> update_change(:name, &normalize_string/1)
    |> update_change(:set_code, &normalize_set_code/1)
    |> update_change(:collector_number, &normalize_string/1)
    |> update_change(:notes, &normalize_optional_string/1)
    |> put_change(:user_id, user_id)
    |> apply_catalog_identity(catalog_print_result)
    |> validate_required([:game, :quantity, :condition])
    |> validate_identity_requirements()
    |> validate_number(:quantity, greater_than: 0)
    |> foreign_key_constraint(:catalog_print_id)
  end

  defp apply_catalog_identity(changeset, {:ok, %CatalogPrint{} = catalog_print}) do
    changeset
    |> put_change(:catalog_print_id, catalog_print.id)
    |> put_change(:game, :mtg)
    |> put_change(:name, catalog_print.name)
    |> put_change(:set_code, catalog_print.set_code)
    |> put_change(:collector_number, catalog_print.collector_number)
  end

  defp apply_catalog_identity(changeset, {:error, :not_found}) do
    add_error(changeset, :catalog_print_id, "does not reference a known catalog print")
  end

  defp apply_catalog_identity(changeset, _result), do: changeset

  defp validate_identity_requirements(changeset) do
    case get_field(changeset, :game) do
      :mtg ->
        changeset
        |> validate_required([:name, :set_code, :collector_number])
        |> require_catalog_identity()

      _other_game ->
        validate_required(changeset, [:name])
    end
  end

  defp require_catalog_identity(changeset) do
    case get_field(changeset, :catalog_print_id) do
      nil ->
        add_error(
          changeset,
          :catalog_print_id,
          "must reference a catalog print for Magic entries"
        )

      "" ->
        add_error(
          changeset,
          :catalog_print_id,
          "must reference a catalog print for Magic entries"
        )

      _value ->
        changeset
    end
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
