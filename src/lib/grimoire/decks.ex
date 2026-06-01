defmodule Grimoire.Decks do
  @moduledoc """
  The Decks context.
  """

  import Ecto.Query, warn: false

  alias Ecto.{Changeset, Multi}
  alias Grimoire.Accounts.Scope
  alias Grimoire.Catalog
  alias Grimoire.Catalog.Print, as: CatalogPrint
  alias Grimoire.Collection.Card
  alias Grimoire.Decks.{Commander, CommanderValidationReport, Deck, Entry, Report, Simulation}
  alias Grimoire.Mtg
  alias Grimoire.Repo

  @doc """
  Returns select options for supported deck formats.
  """
  def format_options do
    Deck.format_options()
  end

  @doc """
  Returns the supported deck-entry sections.
  """
  def entry_sections do
    Entry.sections()
  end

  @doc """
  Returns select options for supported deck-entry sections.
  """
  def entry_section_options do
    Entry.section_options()
  end

  @doc """
  Returns supported commander designation roles.
  """
  def commander_roles do
    [
      {"Commander", "commander"},
      {"Partner", "partner"},
      {"Background", "background"},
      {"Special", "special"}
    ]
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
    with {:ok, normalized_id} <- normalize_binary_id(id),
         %Deck{} = deck <- Repo.one(scoped_deck_query(scope, normalized_id)) do
      {:ok, deck}
    else
      {:error, :invalid_id} -> {:error, :not_found}
      nil -> {:error, :not_found}
    end
  end

  @doc """
  Fetches a single deck by id with Oracle-card entries preloaded,
  scoped to the authenticated user.
  """
  def fetch_deck_with_entries(%Scope{} = scope, id) do
    case fetch_deck(scope, id) do
      {:ok, %Deck{} = deck} -> {:ok, preload_deck_entries(deck)}
      {:error, :not_found} -> {:error, :not_found}
    end
  end

  @doc """
  Fetches a single deck by id with current-state ownership coverage and analytics,
  scoped to the authenticated user.
  """
  def fetch_deck_report(%Scope{} = scope, id) do
    case fetch_deck_with_entries(scope, id) do
      {:ok, %Deck{} = deck} ->
        {:ok,
         Report.build(deck,
           owned_quantities_by_oracle_id: load_owned_quantities_by_oracle_id(scope, deck),
           display_prints_by_oracle_id: load_display_prints_by_oracle_id(deck)
         )}

      {:error, :not_found} ->
        {:error, :not_found}
    end
  end

  @doc """
  Fetches a deterministic, mainboard-only simulation read model for a scoped deck.
  """
  def fetch_deck_simulation(%Scope{} = scope, id) do
    with {:ok, %Deck{} = deck} <- fetch_deck_with_entries(scope, id),
         {:ok, %Simulation{} = simulation} <- Simulation.build(deck) do
      {:ok, simulation}
    else
      {:error, :not_found} -> {:error, :not_found}
      {:error, :unavailable_input} -> {:error, :not_found}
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

  @doc """
  Inserts or updates a concept-level Oracle-card entry for a scoped deck.

  Duplicate adds for the same deck, section, and Oracle card are normalized into
  a deterministic quantity update.
  """
  def add_or_update_entry(%Scope{} = scope, %Deck{} = deck, attrs) do
    with :ok <- ensure_owned_deck(scope, deck) do
      changeset = deck_entry_changeset(deck, attrs)

      if changeset.valid? do
        quantity = Changeset.get_field(changeset, :quantity)
        updated_at = DateTime.utc_now() |> DateTime.truncate(:second)

        Repo.insert(changeset,
          on_conflict: [set: [quantity: quantity, updated_at: updated_at]],
          conflict_target: [:deck_id, :section, :oracle_card_id],
          returning: true
        )
      else
        {:error, changeset}
      end
    end
  end

  @doc """
  Updates the quantity for a scoped deck entry.

  Setting the quantity to `0` removes the entry.
  """
  def update_entry_quantity(%Scope{} = scope, %Deck{} = deck, entry_id, quantity) do
    with :ok <- ensure_owned_deck(scope, deck),
         {:ok, %Entry{} = entry} <- fetch_entry(scope, deck, entry_id) do
      persist_quantity_update(entry, quantity)
    end
  end

  @doc """
  Removes a scoped deck entry.
  """
  def remove_entry(%Scope{} = scope, %Deck{} = deck, entry_id) do
    with :ok <- ensure_owned_deck(scope, deck),
         {:ok, %Entry{} = entry} <- fetch_entry(scope, deck, entry_id) do
      Repo.delete(entry)
    end
  end

  @doc """
  Adds an explicit commander designation for a scoped deck.

  Commander-designated cards are removed from regular deck entries in the same
  transaction so construction data never duplicates command-zone cards.
  """
  def add_commander(%Scope{} = scope, %Deck{} = deck, attrs) do
    with :ok <- ensure_owned_deck(scope, deck) do
      attrs = Map.new(attrs)

      deck
      |> commander_attrs(attrs)
      |> insert_commander_with_entry_cleanup(deck)
    end
  end

  @doc """
  Removes an explicit commander designation from a scoped deck.
  """
  def remove_commander(%Scope{} = scope, %Deck{} = deck, commander_id) do
    with :ok <- ensure_owned_deck(scope, deck),
         {:ok, %Commander{} = commander} <- fetch_commander(scope, deck, commander_id) do
      Repo.delete(commander)
    end
  end

  @doc """
  Builds a Commander validation report for a scoped deck.
  """
  def validate_commander_deck(%Scope{} = scope, id) do
    case fetch_deck_with_entries(scope, id) do
      {:ok, %Deck{} = deck} ->
        {:ok,
         CommanderValidationReport.build(deck,
           banlist_snapshot: Mtg.latest_banlist_snapshot("commander"),
           catalog_ready?: Catalog.mtg_commander_catalog_ready?()
         )}

      {:error, :not_found} ->
        {:error, :not_found}
    end
  end

  defp preload_deck_entries(%Deck{} = deck) do
    Repo.preload(deck,
      entries: {ordered_entry_preload_query(), [:oracle_card]},
      commanders: {ordered_commander_preload_query(), [:oracle_card]}
    )
  end

  defp load_owned_quantities_by_oracle_id(%Scope{} = scope, %Deck{} = deck) do
    oracle_card_ids = deck.entries |> Enum.map(& &1.oracle_card_id) |> Enum.uniq()

    if oracle_card_ids == [] do
      %{}
    else
      from(card in Card,
        join: catalog_print in CatalogPrint,
        on: catalog_print.id == card.catalog_print_id,
        where:
          card.user_id == ^scope.user.id and catalog_print.oracle_card_id in ^oracle_card_ids,
        group_by: catalog_print.oracle_card_id,
        select: %{oracle_card_id: catalog_print.oracle_card_id, owned_quantity: count(card.id)}
      )
      |> Repo.all()
      |> Enum.reduce(%{}, fn %{oracle_card_id: oracle_card_id, owned_quantity: owned_quantity},
                             acc ->
        Map.update(acc, oracle_card_id, owned_quantity, &(&1 + owned_quantity))
      end)
    end
  end

  defp load_display_prints_by_oracle_id(%Deck{} = deck) do
    featured_print_ids =
      deck.entries
      |> Enum.map(& &1.oracle_card.featured_print_id)
      |> Enum.reject(&is_nil/1)
      |> Enum.uniq()

    if featured_print_ids == [] do
      %{}
    else
      prints_by_id =
        from(catalog_print in CatalogPrint, where: catalog_print.id in ^featured_print_ids)
        |> Repo.all()
        |> Map.new(&{&1.id, &1})

      Enum.reduce(deck.entries, %{}, fn entry, acc ->
        maybe_put_display_print(acc, entry, prints_by_id)
      end)
    end
  end

  defp maybe_put_display_print(
         acc,
         %Entry{oracle_card: %{featured_print_id: nil}},
         _prints_by_id
       ),
       do: acc

  defp maybe_put_display_print(acc, %Entry{} = entry, prints_by_id) do
    case Map.get(prints_by_id, entry.oracle_card.featured_print_id) do
      %CatalogPrint{} = catalog_print -> Map.put(acc, entry.oracle_card_id, catalog_print)
      nil -> acc
    end
  end

  defp persist_quantity_update(%Entry{} = entry, quantity) do
    case Ecto.Type.cast(:integer, quantity) do
      {:ok, 0} -> Repo.delete(entry)
      _ -> update_entry_quantity_row(entry, quantity)
    end
  end

  defp update_entry_quantity_row(%Entry{} = entry, quantity) do
    changeset = Entry.changeset(entry, %{quantity: quantity})

    if changeset.valid? do
      Repo.update(changeset)
    else
      {:error, changeset}
    end
  end

  defp ordered_entry_preload_query do
    from(entry in Entry,
      order_by: [asc: entry.section, asc: entry.inserted_at]
    )
  end

  defp deck_entry_changeset(%Deck{} = deck, attrs) do
    attrs
    |> Map.new()
    |> put_scoped_deck_id(deck.id)
    |> then(&Entry.changeset(%Entry{}, &1))
    |> reject_commander_entry(deck)
  end

  defp reject_commander_entry(%Ecto.Changeset{} = changeset, %Deck{} = deck) do
    if changeset.valid? and
         commander_oracle_id?(deck.id, Changeset.get_field(changeset, :oracle_card_id)) do
      Changeset.add_error(changeset, :oracle_card_id, "is already selected as a commander")
    else
      changeset
    end
  end

  defp put_scoped_deck_id(attrs, deck_id) do
    if Enum.all?(Map.keys(attrs), &is_binary/1) do
      Map.put(attrs, "deck_id", deck_id)
    else
      Map.put(attrs, :deck_id, deck_id)
    end
  end

  defp ensure_owned_deck(%Scope{} = scope, %Deck{user_id: user_id}) when user_id == scope.user.id,
    do: :ok

  defp ensure_owned_deck(%Scope{}, %Deck{}), do: {:error, :not_found}

  defp fetch_entry(%Scope{} = scope, %Deck{} = deck, entry_id) do
    with {:ok, normalized_id} <- normalize_binary_id(entry_id),
         %Entry{} = entry <- Repo.one(scoped_entry_query(scope, deck.id, normalized_id)) do
      {:ok, entry}
    else
      {:error, :invalid_id} -> {:error, :not_found}
      nil -> {:error, :not_found}
    end
  end

  defp fetch_commander(%Scope{} = scope, %Deck{} = deck, commander_id) do
    with {:ok, normalized_id} <- normalize_binary_id(commander_id),
         %Commander{} = commander <-
           Repo.one(scoped_commander_query(scope, deck.id, normalized_id)) do
      {:ok, commander}
    else
      {:error, :invalid_id} -> {:error, :not_found}
      nil -> {:error, :not_found}
    end
  end

  defp scoped_deck_query(%Scope{} = scope, id) do
    from(deck in Deck, where: deck.id == ^id and deck.user_id == ^scope.user.id)
  end

  defp scoped_entry_query(%Scope{} = scope, deck_id, entry_id) do
    from(entry in Entry,
      join: deck in Deck,
      on: deck.id == entry.deck_id,
      where:
        entry.id == ^entry_id and entry.deck_id == ^deck_id and deck.user_id == ^scope.user.id
    )
  end

  defp scoped_commander_query(%Scope{} = scope, deck_id, commander_id) do
    from(commander in Commander,
      join: deck in Deck,
      on: deck.id == commander.deck_id,
      where:
        commander.id == ^commander_id and commander.deck_id == ^deck_id and
          deck.user_id == ^scope.user.id
    )
  end

  defp ordered_commander_preload_query do
    from(commander in Commander, order_by: [asc: commander.position, asc: commander.inserted_at])
  end

  defp commander_position(%Deck{} = deck, attrs) do
    position = Map.get(attrs, :position) || Map.get(attrs, "position")

    case Ecto.Type.cast(:integer, position) do
      {:ok, position} when is_integer(position) and position >= 0 ->
        position

      _ ->
        from(commander in Commander,
          where: commander.deck_id == ^deck.id,
          select: max(commander.position)
        )
        |> Repo.one()
        |> case do
          nil -> 0
          position -> position + 1
        end
    end
  end

  defp commander_attrs(%Deck{} = deck, attrs) do
    %{
      "deck_id" => deck.id,
      "oracle_card_id" => Map.get(attrs, :oracle_card_id) || Map.get(attrs, "oracle_card_id"),
      "position" => commander_position(deck, attrs),
      "role" => Map.get(attrs, :role) || Map.get(attrs, "role") || "commander",
      "commander_designation_id" =>
        Map.get(attrs, :commander_designation_id) || Map.get(attrs, "commander_designation_id")
    }
  end

  defp insert_commander_with_entry_cleanup(commander_attrs, %Deck{} = deck) do
    Multi.new()
    |> Multi.insert(:commander, Commander.changeset(%Commander{}, commander_attrs))
    |> Multi.delete_all(:matching_entries, fn %{commander: commander} ->
      matching_deck_entries_query(deck.id, commander.oracle_card_id)
    end)
    |> Repo.transaction()
    |> case do
      {:ok, %{commander: commander}} -> {:ok, Repo.preload(commander, :oracle_card)}
      {:error, :commander, %Ecto.Changeset{} = changeset, _changes} -> {:error, changeset}
      {:error, _step, reason, _changes} -> {:error, reason}
    end
  end

  defp matching_deck_entries_query(deck_id, oracle_card_id) do
    from(entry in Entry,
      where: entry.deck_id == ^deck_id and entry.oracle_card_id == ^oracle_card_id
    )
  end

  defp commander_oracle_id?(deck_id, oracle_card_id) do
    from(commander in Commander,
      where: commander.deck_id == ^deck_id and commander.oracle_card_id == ^oracle_card_id,
      select: 1,
      limit: 1
    )
    |> Repo.exists?()
  end

  defp normalize_binary_id(id) do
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
