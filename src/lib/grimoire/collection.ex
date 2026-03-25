defmodule Grimoire.Collection do
  @moduledoc """
  The Collection context.
  """

  import Ecto.Query, warn: false
  alias Grimoire.Accounts.Scope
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
    Repo.all_by(Card, user_id: scope.user.id)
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
    Repo.get_by!(Card, id: id, user_id: scope.user.id)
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
           |> Card.changeset(attrs, scope)
           |> Repo.insert() do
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
           |> Card.changeset(attrs, scope)
           |> Repo.update() do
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

    Card.changeset(card, attrs, scope)
  end
end
