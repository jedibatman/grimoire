defmodule Grimoire.Collection do
  @moduledoc """
  The Collection context.
  """

  import Ecto.Query, warn: false
  alias Grimoire.Accounts.Scope
  alias Grimoire.Catalog
  alias Grimoire.Collection.Card
  alias Grimoire.Repo

  @doc """
  Subscribes to scoped notifications about any card changes.

  The broadcasted messages match the pattern:

  - `{:created, %Card{}}`
  - `{:updated, %Card{}}`
  - `{:deleted, %Card{}}`

  """
  def subscribe_cards(%Scope{} = scope) do
    key = scope.user.id

    Phoenix.PubSub.subscribe(Grimoire.PubSub, "user:#{key}:cards")
  end

  defp broadcast_card(%Scope{} = scope, message) do
    key = scope.user.id

    Phoenix.PubSub.broadcast(Grimoire.PubSub, "user:#{key}:cards", message)
  end

  @doc """
  Returns the list of cards.

  ## Examples

      iex> list_cards(scope)
      [%Card{}, ...]

  """
  def list_cards(%Scope{} = scope) do
    from(card in Card,
      where: card.user_id == ^scope.user.id,
      order_by: [desc: card.updated_at, desc: card.inserted_at],
      preload: [:catalog_print]
    )
    |> Repo.all()
  end

  @doc """
  Gets a single card.

  Raises `Ecto.NoResultsError` if the Card does not exist.

  ## Examples

      iex> get_card!(scope, 123)
      %Card{}

      iex> get_card!(scope, 456)
      ** (Ecto.NoResultsError)

  """
  def get_card!(%Scope{} = scope, id) do
    from(card in Card,
      where: card.id == ^id and card.user_id == ^scope.user.id,
      preload: [:catalog_print]
    )
    |> Repo.one!()
  end

  @doc """
  Creates a card.

  ## Examples

      iex> create_card(scope, %{field: value})
      {:ok, %Card{}}

      iex> create_card(scope, %{field: bad_value})
      {:error, %Ecto.Changeset{}}

  """
  def create_card(%Scope{} = scope, attrs) do
    with {:ok, card = %Card{}} <-
           %Card{}
           |> card_changeset(attrs, scope)
           |> Repo.insert() do
      card = Repo.preload(card, :catalog_print)
      broadcast_card(scope, {:created, card})
      {:ok, card}
    end
  end

  @doc """
  Updates a card.

  ## Examples

      iex> update_card(scope, card, %{field: new_value})
      {:ok, %Card{}}

      iex> update_card(scope, card, %{field: bad_value})
      {:error, %Ecto.Changeset{}}

  """
  def update_card(%Scope{} = scope, %Card{} = card, attrs) do
    true = card.user_id == scope.user.id

    with {:ok, card = %Card{}} <-
           card
           |> card_changeset(attrs, scope)
           |> Repo.update() do
      card = Repo.preload(card, :catalog_print)
      broadcast_card(scope, {:updated, card})
      {:ok, card}
    end
  end

  @doc """
  Deletes a card.

  ## Examples

      iex> delete_card(scope, card)
      {:ok, %Card{}}

      iex> delete_card(scope, card)
      {:error, %Ecto.Changeset{}}

  """
  def delete_card(%Scope{} = scope, %Card{} = card) do
    true = card.user_id == scope.user.id

    with {:ok, card = %Card{}} <-
           Repo.delete(card) do
      broadcast_card(scope, {:deleted, card})
      {:ok, card}
    end
  end

  @doc """
  Returns an `%Ecto.Changeset{}` for tracking card changes.

  ## Examples

      iex> change_card(scope, card)
      %Ecto.Changeset{data: %Card{}}

  """
  def change_card(%Scope{} = scope, %Card{} = card, attrs \\ %{}) do
    true = card.user_id == scope.user.id

    card_changeset(card, attrs, scope)
  end

  defp card_changeset(%Card{} = card, attrs, %Scope{} = scope) do
    Card.changeset(card, attrs, scope, catalog_print_result: resolve_catalog_print(card, attrs))
  end

  defp resolve_catalog_print(%Card{} = card, attrs) do
    case requested_catalog_print_id(card, attrs) do
      nil ->
        :missing

      catalog_print_id ->
        case loaded_catalog_print(card, catalog_print_id) do
          nil -> Catalog.fetch_mtg_print(catalog_print_id)
          catalog_print -> {:ok, catalog_print}
        end
    end
  end

  defp requested_catalog_print_id(%Card{} = card, attrs) when is_map(attrs) do
    attrs
    |> Map.get("catalog_print_id", Map.get(attrs, :catalog_print_id, card.catalog_print_id))
    |> normalize_optional_value()
  end

  defp requested_catalog_print_id(%Card{} = card, attrs) when is_list(attrs) do
    attrs
    |> Enum.into(%{})
    |> requested_catalog_print_id(card)
  end

  defp requested_catalog_print_id(%Card{} = card, _attrs), do: card.catalog_print_id

  defp requested_catalog_print_id(attrs, %Card{} = card),
    do: requested_catalog_print_id(card, attrs)

  defp loaded_catalog_print(
         %Card{catalog_print_id: id, catalog_print: catalog_print},
         requested_id
       )
       when id == requested_id and is_struct(catalog_print) do
    catalog_print
  end

  defp loaded_catalog_print(_card, _requested_id), do: nil

  defp normalize_optional_value(nil), do: nil

  defp normalize_optional_value(value) when is_binary(value) do
    value
    |> String.trim()
    |> case do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_optional_value(value), do: value
end
