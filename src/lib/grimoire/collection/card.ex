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
  @finishes [:unknown, :nonfoil, :foil, :etched]

  @type game :: unquote(Enum.reduce(@games, &{:|, [], [&1, &2]}))
  @type condition ::
          unquote(Enum.reduce(@conditions, &{:|, [], [&1, &2]}))
  @type finish :: unquote(Enum.reduce(@finishes, &{:|, [], [&1, &2]}))

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "cards" do
    field :game, Ecto.Enum, values: @games, default: :mtg
    field :name, :string
    field :set_code, :string
    field :collector_number, :string
    field :quantity, :integer
    field :finish, Ecto.Enum, values: @finishes, default: :unknown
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
      :finish,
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
    |> validate_required([:game, :quantity, :finish, :condition])
    |> validate_identity_requirements()
    |> validate_number(:quantity, greater_than: 0)
    |> validate_finish_requirements(card, catalog_print_result)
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

  defp validate_finish_requirements(changeset, card, catalog_print_result) do
    finish = get_field(changeset, :finish)

    cond do
      finish == :unknown and is_nil(card.id) ->
        add_error(changeset, :finish, "must be selected for new collection entries")

      finish == :unknown and card.finish == :unknown ->
        changeset

      finish == :unknown ->
        add_error(changeset, :finish, "must be selected for collection entries")

      get_field(changeset, :game) == :mtg ->
        validate_catalog_finish(changeset, card, catalog_print_result)

      true ->
        changeset
    end
  end

  defp validate_catalog_finish(changeset, card, catalog_print_result) do
    case get_field(changeset, :catalog_print_id) do
      nil ->
        changeset

      _catalog_print_id ->
        maybe_validate_catalog_finish(
          changeset,
          catalog_print_for_validation(card, catalog_print_result)
        )
    end
  end

  defp maybe_validate_catalog_finish(changeset, %CatalogPrint{} = catalog_print) do
    if finish_available_for_print?(catalog_print, get_field(changeset, :finish)) do
      changeset
    else
      add_error(changeset, :finish, "is not available for the selected print")
    end
  end

  defp maybe_validate_catalog_finish(changeset, _other), do: changeset

  defp catalog_print_for_validation(
         %__MODULE__{catalog_print: %CatalogPrint{} = catalog_print},
         :missing
       ),
       do: catalog_print

  defp catalog_print_for_validation(_card, {:ok, %CatalogPrint{} = catalog_print}),
    do: catalog_print

  defp catalog_print_for_validation(_card, _result), do: nil

  defp finish_available_for_print?(%CatalogPrint{} = catalog_print, :nonfoil),
    do: finish_availability_unknown?(catalog_print) or catalog_print.is_nonfoil_available

  defp finish_available_for_print?(%CatalogPrint{} = catalog_print, :foil),
    do: finish_availability_unknown?(catalog_print) or catalog_print.is_foil_available

  defp finish_available_for_print?(%CatalogPrint{} = catalog_print, :etched),
    do: finish_availability_unknown?(catalog_print) or catalog_print.is_etched_available

  defp finish_available_for_print?(_catalog_print, :unknown), do: true
  defp finish_available_for_print?(_catalog_print, _finish), do: false

  defp finish_availability_unknown?(%CatalogPrint{} = catalog_print) do
    not catalog_print.is_nonfoil_available and
      not catalog_print.is_foil_available and
      not catalog_print.is_etched_available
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
