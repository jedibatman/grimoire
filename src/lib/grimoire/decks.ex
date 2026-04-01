defmodule Grimoire.Decks do
  @moduledoc """
  The Decks context.
  """

  import Ecto.Query, warn: false

  alias Grimoire.Accounts.Scope
  alias Grimoire.Decks.Deck
  alias Grimoire.Repo

  @doc """
  Returns select options for supported deck formats.
  """
  def format_options do
    Deck.format_options()
  end

  @doc """
  Returns the decks owned by the authenticated user.
  """
  def list_decks(%Scope{} = scope) do
    from(deck in Deck,
      where: deck.user_id == ^scope.user.id,
      order_by: [
        desc: deck.updated_at,
        desc: deck.inserted_at,
        asc: fragment("lower(?)", deck.name)
      ]
    )
    |> Repo.all()
  end

  @doc """
  Fetches a single deck by id, scoped to the authenticated user.
  """
  def fetch_deck(%Scope{} = scope, id) do
    with {:ok, normalized_id} <- normalize_deck_id(id),
         %Deck{} = deck <- Repo.one(scoped_deck_query(scope, normalized_id)) do
      {:ok, deck}
    else
      {:error, :invalid_id} -> {:error, :not_found}
      nil -> {:error, :not_found}
    end
  end

  @doc """
  Gets a single deck by id, scoped to the authenticated user.

  Raises `Ecto.NoResultsError` when the deck is missing or outside the scope.
  """
  def get_deck!(%Scope{} = scope, id) do
    case fetch_deck(scope, id) do
      {:ok, %Deck{} = deck} -> deck
      {:error, :not_found} -> raise Ecto.NoResultsError, queryable: Deck
    end
  end

  @doc """
  Creates a deck owned by the authenticated user.
  """
  def create_deck(%Scope{} = scope, attrs) do
    %Deck{}
    |> Deck.changeset(attrs, scope)
    |> Repo.insert()
  end

  @doc """
  Updates a deck owned by the authenticated user.
  """
  def update_deck(%Scope{} = scope, %Deck{} = deck, attrs) do
    true = deck.user_id == scope.user.id

    deck
    |> Deck.changeset(attrs, scope)
    |> Repo.update()
  end

  @doc """
  Deletes a deck owned by the authenticated user.
  """
  def delete_deck(%Scope{} = scope, %Deck{} = deck) do
    true = deck.user_id == scope.user.id

    Repo.delete(deck)
  end

  @doc """
  Returns an `%Ecto.Changeset{}` for tracking deck changes.
  """
  def change_deck(%Scope{} = scope, %Deck{} = deck, attrs \\ %{}) do
    true = deck.user_id == scope.user.id or is_nil(deck.user_id)

    Deck.changeset(deck, attrs, scope)
  end

  defp scoped_deck_query(%Scope{} = scope, id) do
    from(deck in Deck, where: deck.id == ^id and deck.user_id == ^scope.user.id)
  end

  defp normalize_deck_id(id) do
    id
    |> normalize_optional_value()
    |> Ecto.UUID.cast()
    |> case do
      {:ok, normalized_id} -> {:ok, normalized_id}
      :error -> {:error, :invalid_id}
    end
  end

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
