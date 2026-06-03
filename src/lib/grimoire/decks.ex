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

  alias Grimoire.Decks.{
    Commander,
    CommanderValidationReport,
    Deck,
    Entry,
    PlaytestAdapter,
    PlaytestReadiness,
    PlaytestRequest,
    Report,
    Simulation
  }

  alias Grimoire.Decks.Import, as: DeckImport
  alias Grimoire.Decks.Playtest.SessionState, as: PlaytestSessionState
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
  Lists Commander decks that can be selected as AI opponent candidates.

  The active deck is excluded by default. The returned summaries avoid loading
  deck entries or raw card lists into the browser.
  """
  def list_playtest_opponent_candidates(%Scope{} = scope, active_deck_id, opts \\ []) do
    exclude_active? = Keyword.get(opts, :exclude_active?, true)
    active_deck_id = normalized_id_or_nil(active_deck_id)

    Deck
    |> where([deck], deck.user_id == ^scope.user.id)
    |> where([deck], deck.format == :commander)
    |> maybe_exclude_active_deck(active_deck_id, exclude_active?)
    |> order_by([deck], asc: fragment("lower(?)", deck.name), asc: deck.inserted_at)
    |> select([deck], %{
      id: deck.id,
      name: deck.name,
      format: deck.format,
      updated_at: deck.updated_at,
      inserted_at: deck.inserted_at
    })
    |> Repo.all()
  end

  @doc """
  Builds the scoped four-deck playtest request contract.

  This validates ownership, Commander format, exactly three opponent deck IDs,
  and duplicate-opponent rejection. Capability/readiness checks happen in later
  playtester adapter slices.
  """
  def build_playtest_request(%Scope{} = scope, human_deck_id, opponent_deck_ids, opts \\ [])
      when is_list(opponent_deck_ids) do
    with {:ok, human_deck_id} <- normalize_binary_id(human_deck_id),
         {:ok, opponent_deck_ids} <- normalize_opponent_deck_ids(opponent_deck_ids),
         :ok <- validate_opponent_deck_count(opponent_deck_ids),
         :ok <- reject_duplicate_opponent_decks(opponent_deck_ids),
         :ok <- reject_human_deck_as_opponent(human_deck_id, opponent_deck_ids),
         {:ok, decks_by_id} <-
           fetch_playtest_request_decks(scope, human_deck_id, opponent_deck_ids),
         :ok <- validate_playtest_request_formats(decks_by_id, human_deck_id, opponent_deck_ids) do
      {:ok,
       %PlaytestRequest{
         human_deck_id: human_deck_id,
         opponent_deck_ids: opponent_deck_ids,
         seed: Keyword.get(opts, :seed) || Ecto.UUID.generate(),
         policy_settings: Keyword.get(opts, :policy_settings, %{})
       }}
    else
      {:error, :invalid_id} -> {:error, :not_found}
      {:error, reason} -> {:error, reason}
    end
  end

  @doc """
  Builds deterministic, pure engine inputs for a validated four-deck playtest request.
  """
  def build_playtest_session(%Scope{} = scope, %PlaytestRequest{} = request, opts \\ []) do
    with {:ok, decks_by_id} <- fetch_playtest_session_decks(scope, request),
         :ok <-
           validate_playtest_request_formats(
             decks_by_id,
             request.human_deck_id,
             request.opponent_deck_ids
           ) do
      adapter_opts = playtest_adapter_opts(opts)
      {:ok, PlaytestAdapter.build(request, decks_by_id, adapter_opts)}
    end
  end

  @doc """
  Returns current fingerprints for every deck selected by a playtest request.
  """
  def current_playtest_deck_fingerprints(%Scope{} = scope, %PlaytestRequest{} = request) do
    with {:ok, decks_by_id} <- fetch_playtest_session_decks(scope, request),
         :ok <-
           validate_playtest_request_formats(
             decks_by_id,
             request.human_deck_id,
             request.opponent_deck_ids
           ) do
      {:ok,
       request
       |> ordered_playtest_request_decks(decks_by_id)
       |> PlaytestAdapter.deck_fingerprints()}
    end
  end

  @doc """
  Validates whether all selected Commander decks are ready for playtester startup.
  """
  def validate_playtest_readiness(%Scope{} = scope, %PlaytestRequest{} = request, opts \\ []) do
    with {:ok, decks_by_id} <- fetch_playtest_session_decks(scope, request),
         :ok <-
           validate_playtest_request_formats(
             decks_by_id,
             request.human_deck_id,
             request.opponent_deck_ids
           ) do
      adapter_opts = playtest_adapter_opts(opts)
      session = PlaytestAdapter.build(request, decks_by_id, adapter_opts)

      readiness_opts =
        adapter_opts
        |> Keyword.put_new_lazy(:catalog_ready?, fn -> Catalog.mtg_commander_catalog_ready?() end)

      {:ok,
       PlaytestReadiness.build(
         request,
         ordered_playtest_request_decks(request, decks_by_id),
         session,
         readiness_opts
       )}
    end
  end

  @doc """
  Starts an in-memory playtest session when the selected table is ready.
  """
  def start_playtest_session(%Scope{} = scope, %PlaytestRequest{} = request, opts \\ []) do
    with {:ok, %PlaytestReadiness{} = readiness} <-
           validate_playtest_readiness(scope, request, opts),
         :ok <- ensure_playtest_ready(readiness),
         {:ok, playtest_session} <- build_playtest_session(scope, request, opts) do
      PlaytestSessionState.new(playtest_session)
    end
  end

  defp playtest_adapter_opts(opts) do
    banlist_snapshot =
      Keyword.get_lazy(opts, :banlist_snapshot, fn ->
        Mtg.latest_banlist_snapshot("commander")
      end)

    banlist_entries =
      Keyword.get_lazy(opts, :banlist_entries, fn ->
        playtest_banlist_entries(banlist_snapshot)
      end)

    opts
    |> Keyword.put_new_lazy(:ruleset, fn -> Mtg.latest_ruleset() end)
    |> Keyword.put(:banlist_snapshot, banlist_snapshot)
    |> Keyword.put(:banlist_entries, banlist_entries)
  end

  defp playtest_banlist_entries(%Mtg.BanlistSnapshot{} = snapshot) do
    Mtg.list_banlist_entries(snapshot)
  end

  defp playtest_banlist_entries(_snapshot), do: []

  defp ensure_playtest_ready(%PlaytestReadiness{ready?: true}), do: :ok

  defp ensure_playtest_ready(%PlaytestReadiness{} = readiness) do
    {:error, {:playtest_not_ready, readiness}}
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
  Creates a deck and applies an optional completed deck-list import atomically.

  Blank import text behaves like `create_deck/2`. Nonblank import text is
  previewed against the empty deck and the deck is not persisted unless the
  import preview is complete.
  """
  def create_deck_with_import(%Scope{} = scope, deck_attrs, import_attrs) do
    import_attrs = create_import_attrs(import_attrs)

    if blank_import_text?(import_attrs.text) do
      create_deck(scope, deck_attrs)
    else
      Repo.transaction(fn ->
        create_deck_with_import_transaction!(scope, deck_attrs, import_attrs)
      end)
      |> normalize_create_import_transaction_result()
    end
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
        catalog_print_id = Changeset.get_field(changeset, :catalog_print_id)
        updated_at = DateTime.utc_now() |> DateTime.truncate(:second)
        conflict_set = [quantity: quantity, updated_at: updated_at]
        conflict_set = maybe_put_catalog_print_conflict(conflict_set, catalog_print_id)

        Repo.insert(changeset,
          on_conflict: [set: conflict_set],
          conflict_target: deck_entry_conflict_target(catalog_print_id),
          returning: true
        )
      else
        {:error, changeset}
      end
    end
  end

  defp maybe_put_catalog_print_conflict(conflict_set, nil), do: conflict_set

  defp maybe_put_catalog_print_conflict(conflict_set, catalog_print_id) do
    Keyword.put(conflict_set, :catalog_print_id, catalog_print_id)
  end

  defp deck_entry_conflict_target(nil) do
    {:unsafe_fragment, "(deck_id, section, oracle_card_id) WHERE catalog_print_id IS NULL"}
  end

  defp deck_entry_conflict_target(_catalog_print_id) do
    {:unsafe_fragment,
     "(deck_id, section, oracle_card_id, catalog_print_id) WHERE catalog_print_id IS NOT NULL"}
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
  Builds a non-mutating deck import preview for pasted or uploaded text.
  """
  def preview_import(%Scope{} = scope, %Deck{} = deck, attrs) do
    with :ok <- ensure_owned_deck(scope, deck),
         {:ok, %Deck{} = loaded_deck} <- fetch_deck_with_entries(scope, deck.id) do
      attrs = Map.new(attrs)
      mode = DeckImport.normalize_mode(Map.get(attrs, :mode) || Map.get(attrs, "mode"))
      text = Map.get(attrs, :text) || Map.get(attrs, "text") || ""
      parsed = DeckImport.parse_text(text)
      deck_fingerprint = deck_content_fingerprint(loaded_deck)

      {rows, resolution_issues} = resolve_import_rows(parsed)

      issues =
        parsed.issues
        |> Kernel.++(row_warning_issues(parsed.rows))
        |> Kernel.++(resolution_issues)
        |> Kernel.++(preview_integrity_issues(loaded_deck, rows))
        |> maybe_add_empty_preview_issue(parsed.rows)

      complete? = rows != [] and not Enum.any?(issues, &(&1.severity == :error))
      mutation_summary = import_mutation_summary(loaded_deck, rows, mode)

      preview = %DeckImport.Preview{
        mode: mode,
        source_text: parsed.source_text,
        source_hash: parsed.source_hash,
        deck_fingerprint: deck_fingerprint,
        rows: rows,
        issues: issues,
        mutation_summary: mutation_summary,
        complete?: complete?
      }

      {:ok, %{preview | apply_token: import_apply_token(preview)}}
    end
  end

  @doc """
  Applies a completed deck import preview in one scoped transaction.
  """
  def apply_import(%Scope{} = scope, %Deck{} = deck, %DeckImport.Preview{} = preview, opts \\ []) do
    mode = DeckImport.normalize_mode(Keyword.get(opts, :mode, preview.mode))

    with :ok <- ensure_owned_deck(scope, deck),
         :ok <- ensure_preview_complete(preview),
         :ok <- ensure_preview_mode(preview, mode) do
      Repo.transaction(fn -> apply_import_transaction!(scope, deck, preview) end)
      |> normalize_import_transaction_result()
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
    Repo.preload(deck, deck_import_preloads())
  end

  defp deck_import_preloads do
    [
      entries: {ordered_entry_preload_query(), [:oracle_card, :catalog_print]},
      commanders: {ordered_commander_preload_query(), [:oracle_card, :catalog_print]}
    ]
  end

  defp apply_import_transaction!(
         %Scope{} = scope,
         %Deck{} = deck,
         %DeckImport.Preview{} = preview
       ) do
    case fetch_deck_for_import_transaction(scope, deck.id) do
      {:ok, %Deck{} = current_deck} -> apply_import_to_current_deck!(current_deck, preview)
      {:error, :not_found} -> Repo.rollback(:not_found)
    end
  end

  defp apply_import_to_current_deck!(%Deck{} = current_deck, %DeckImport.Preview{} = preview) do
    if deck_content_fingerprint(current_deck) == preview.deck_fingerprint do
      apply_import_rows!(current_deck, preview)

      %{
        deck: current_deck |> Repo.preload(deck_import_preloads(), force: true),
        summary: preview.mutation_summary
      }
    else
      Repo.rollback(:stale_preview)
    end
  end

  defp normalize_import_transaction_result({:ok, result}), do: {:ok, result}
  defp normalize_import_transaction_result({:error, :stale_preview}), do: {:error, :stale_preview}
  defp normalize_import_transaction_result({:error, :not_found}), do: {:error, :not_found}
  defp normalize_import_transaction_result({:error, reason}), do: {:error, reason}

  defp create_deck_with_import_transaction!(%Scope{} = scope, deck_attrs, import_attrs) do
    case %Deck{} |> Deck.changeset(deck_attrs, scope) |> Repo.insert() do
      {:ok, %Deck{} = deck} -> preview_and_apply_new_deck_import!(scope, deck, import_attrs)
      {:error, %Changeset{} = changeset} -> Repo.rollback({:deck_changeset, changeset})
    end
  end

  defp preview_and_apply_new_deck_import!(%Scope{} = scope, %Deck{} = deck, import_attrs) do
    case preview_import(scope, deck, %{text: import_attrs.text, mode: import_attrs.mode}) do
      {:ok, %DeckImport.Preview{complete?: true} = preview} ->
        %{deck: applied_deck} = apply_import_transaction!(scope, deck, preview)
        applied_deck

      {:ok, %DeckImport.Preview{} = preview} ->
        Repo.rollback({:import_preview, preview})

      {:error, reason} ->
        Repo.rollback(reason)
    end
  end

  defp normalize_create_import_transaction_result({:ok, %Deck{} = deck}), do: {:ok, deck}

  defp normalize_create_import_transaction_result({:error, {:deck_changeset, changeset}}),
    do: {:error, changeset}

  defp normalize_create_import_transaction_result({:error, {:import_preview, preview}}),
    do: {:error, {:import_preview, preview}}

  defp normalize_create_import_transaction_result({:error, reason}), do: {:error, reason}

  defp create_import_attrs(attrs) do
    attrs = Map.new(attrs || %{})

    %{
      text: Map.get(attrs, :text) || Map.get(attrs, "text") || "",
      mode: Map.get(attrs, :mode) || Map.get(attrs, "mode") || "replace_all"
    }
  end

  defp blank_import_text?(text) when is_binary(text), do: String.trim(text) == ""
  defp blank_import_text?(_text), do: true

  defp resolve_import_rows(%DeckImport.ParsedText{rows: rows, issues: issues})
       when rows == [] do
    {[], Enum.filter(issues, &(&1.severity == :error))}
  end

  defp resolve_import_rows(%DeckImport.ParsedText{rows: rows, issues: issues}) do
    if Enum.any?(issues, &(&1.severity == :error)) do
      {[], []}
    else
      rows |> Catalog.resolve_mtg_import_cards() |> import_resolution_from_catalog(rows)
    end
  end

  defp import_resolution_from_catalog({:ok, resolutions}, rows) do
    resolved_rows =
      rows
      |> Enum.zip(resolutions)
      |> Enum.map(fn {row, resolution} -> resolved_import_line(row, resolution) end)

    {resolved_rows, resolution_issues(resolved_rows)}
  end

  defp import_resolution_from_catalog({:error, :catalog_not_synced}, _rows) do
    {[],
     [
       import_issue(
         :error,
         :catalog_not_synced,
         "The local MTG catalog must be synced before deck imports can be resolved."
       )
     ]}
  end

  defp resolved_import_line(%DeckImport.ParsedLine{} = row, resolution) do
    %DeckImport.ResolvedLine{
      line_number: row.line_number,
      raw_line: row.raw_line,
      section: row.section,
      quantity: row.quantity,
      name: row.name,
      set_code: row.set_code,
      collector_number: row.collector_number,
      role: row.role,
      status: resolution.status,
      oracle_card: resolution.oracle_card,
      catalog_print: resolution.catalog_print,
      warnings: row.warnings ++ resolution.warnings,
      candidates: resolution.candidates,
      message: resolution.message
    }
  end

  defp resolution_issues(rows) do
    Enum.flat_map(rows, fn
      %DeckImport.ResolvedLine{status: :resolved} ->
        []

      %DeckImport.ResolvedLine{status: :unresolved} = row ->
        [
          import_issue(:error, :unresolved_card, row.message || "Card could not be resolved.",
            line_number: row.line_number,
            raw_line: row.raw_line
          )
        ]

      %DeckImport.ResolvedLine{status: :ambiguous} = row ->
        [
          import_issue(
            :error,
            :ambiguous_card,
            row.message || "Card resolved to multiple local catalog candidates.",
            line_number: row.line_number,
            raw_line: row.raw_line,
            details: %{candidates: row.candidates}
          )
        ]
    end)
  end

  defp row_warning_issues(rows) do
    rows
    |> Enum.flat_map(fn row ->
      Enum.map(row.warnings, fn warning ->
        import_issue(:warning, warning, import_warning_message(warning),
          line_number: row.line_number,
          raw_line: row.raw_line
        )
      end)
    end)
  end

  defp preview_integrity_issues(%Deck{} = deck, rows) do
    []
    |> maybe_add_unsupported_commander_import(deck, rows)
    |> maybe_add_commander_entry_duplicate_issue(deck, rows)
  end

  defp maybe_add_unsupported_commander_import(issues, %Deck{format: :commander}, _rows),
    do: issues

  defp maybe_add_unsupported_commander_import(issues, %Deck{} = deck, rows) do
    if Enum.any?(rows, &(&1.section == :commander)) do
      [
        import_issue(
          :error,
          :commander_import_not_supported,
          "Commander headers can only be imported into Commander decks.",
          details: %{format: deck.format}
        )
        | issues
      ]
    else
      issues
    end
  end

  defp maybe_add_commander_entry_duplicate_issue(issues, %Deck{} = deck, rows) do
    entry_ids =
      rows
      |> import_entry_rows()
      |> Enum.map(& &1.oracle_card.id)
      |> MapSet.new()

    commander_ids =
      rows
      |> import_commander_rows()
      |> Enum.map(& &1.oracle_card.id)
      |> MapSet.new()

    current_entry_ids =
      deck.entries
      |> Enum.map(& &1.oracle_card_id)
      |> MapSet.new()

    current_commander_ids =
      deck.commanders
      |> Enum.map(& &1.oracle_card_id)
      |> MapSet.new()

    duplicate_ids =
      MapSet.union(entry_ids, current_entry_ids)
      |> MapSet.intersection(MapSet.union(commander_ids, current_commander_ids))

    if MapSet.size(duplicate_ids) > 0 do
      [
        import_issue(
          :error,
          :commander_entry_duplicate,
          "A card cannot be imported as both a commander and a deck entry.",
          details: %{oracle_card_ids: MapSet.to_list(duplicate_ids)}
        )
        | issues
      ]
    else
      issues
    end
  end

  defp maybe_add_empty_preview_issue(issues, parsed_rows) do
    if parsed_rows == [] and not Enum.any?(issues, &(&1.severity == :error)) do
      [
        import_issue(:error, :empty_import, "Paste or upload at least one deck-list card row.")
        | issues
      ]
    else
      issues
    end
  end

  defp import_mutation_summary(%Deck{} = deck, rows, mode) do
    entry_imports = grouped_import_entries(rows)
    commander_imports = unique_import_commanders(rows)
    touched_entry_sections = entry_imports |> Enum.map(& &1.section) |> MapSet.new()
    touched_sections = touched_import_sections(entry_imports, commander_imports)

    {entries_to_insert, entries_to_update, entries_to_delete, commanders_to_insert,
     commanders_to_delete} =
      case mode do
        :merge_add ->
          current_entry_keys =
            deck.entries |> Map.new(&{{&1.section, &1.oracle_card_id, &1.catalog_print_id}, &1})

          current_commander_ids = deck.commanders |> MapSet.new(& &1.oracle_card_id)

          {
            Enum.count(
              entry_imports,
              &(not Map.has_key?(
                  current_entry_keys,
                  {&1.section, &1.oracle_card_id, &1.catalog_print_id}
                ))
            ),
            Enum.count(
              entry_imports,
              &Map.has_key?(
                current_entry_keys,
                {&1.section, &1.oracle_card_id, &1.catalog_print_id}
              )
            ),
            0,
            Enum.count(
              commander_imports,
              &(not MapSet.member?(current_commander_ids, &1.oracle_card_id))
            ),
            0
          }

        :replace_touched_sections ->
          {
            length(entry_imports),
            0,
            Enum.count(deck.entries, &MapSet.member?(touched_entry_sections, &1.section)),
            length(commander_imports),
            if(commander_imports == [], do: 0, else: length(deck.commanders))
          }

        :replace_all ->
          {
            length(entry_imports),
            0,
            length(deck.entries),
            length(commander_imports),
            length(deck.commanders)
          }
      end

    %DeckImport.MutationSummary{
      entries_to_insert: entries_to_insert,
      entries_to_update: entries_to_update,
      entries_to_delete: entries_to_delete,
      commanders_to_insert: commanders_to_insert,
      commanders_to_delete: commanders_to_delete,
      touched_sections: touched_sections
    }
  end

  defp touched_import_sections(entry_imports, commander_imports) do
    entry_imports
    |> Enum.map(& &1.section)
    |> Kernel.++(if(commander_imports == [], do: [], else: [:commander]))
    |> MapSet.new()
  end

  defp import_entry_rows(rows) do
    Enum.filter(rows, &(&1.status == :resolved and DeckImport.entry_section?(&1.section)))
  end

  defp import_commander_rows(rows) do
    Enum.filter(rows, &(&1.status == :resolved and DeckImport.commander_section?(&1.section)))
  end

  defp grouped_import_entries(rows) do
    rows
    |> import_entry_rows()
    |> Enum.group_by(fn row ->
      {row.section, row.oracle_card.id, row.catalog_print && row.catalog_print.id}
    end)
    |> Enum.map(fn {{section, oracle_card_id, catalog_print_id}, grouped_rows} ->
      %{
        section: section,
        oracle_card_id: oracle_card_id,
        quantity: Enum.reduce(grouped_rows, 0, &(&1.quantity + &2)),
        catalog_print_id: catalog_print_id
      }
    end)
    |> Enum.sort_by(&{&1.section, &1.oracle_card_id, &1.catalog_print_id || ""})
  end

  defp unique_import_commanders(rows) do
    rows
    |> import_commander_rows()
    |> Enum.uniq_by(& &1.oracle_card.id)
    |> Enum.map(fn row ->
      %{
        oracle_card_id: row.oracle_card.id,
        catalog_print_id: row.catalog_print && row.catalog_print.id,
        role: row.role || "commander"
      }
    end)
  end

  defp ensure_preview_complete(%DeckImport.Preview{complete?: true}), do: :ok
  defp ensure_preview_complete(%DeckImport.Preview{}), do: {:error, :incomplete_preview}

  defp ensure_preview_mode(%DeckImport.Preview{mode: mode}, mode), do: :ok
  defp ensure_preview_mode(%DeckImport.Preview{}, _mode), do: {:error, :preview_mode_mismatch}

  defp fetch_deck_for_import_transaction(%Scope{} = scope, deck_id) do
    lock_import_child_tables!()

    scoped_deck_query(scope, deck_id)
    |> lock("FOR UPDATE")
    |> Repo.one()
    |> case do
      %Deck{} = deck -> {:ok, Repo.preload(deck, deck_import_preloads())}
      nil -> {:error, :not_found}
    end
  end

  defp lock_import_child_tables! do
    Repo.query!("LOCK TABLE deck_entries, deck_commanders IN SHARE ROW EXCLUSIVE MODE")
  end

  defp apply_import_rows!(%Deck{} = deck, %DeckImport.Preview{} = preview) do
    case preview.mode do
      :merge_add -> merge_import_rows!(deck, preview.rows)
      :replace_touched_sections -> replace_touched_import_rows!(deck, preview.rows)
      :replace_all -> replace_all_import_rows!(deck, preview.rows)
    end
  end

  defp merge_import_rows!(%Deck{} = deck, rows) do
    existing_entries =
      Map.new(deck.entries, &{{&1.section, &1.oracle_card_id, &1.catalog_print_id}, &1})

    existing_commander_ids = MapSet.new(deck.commanders, & &1.oracle_card_id)

    rows
    |> grouped_import_entries()
    |> Enum.each(fn import_entry ->
      case Map.get(
             existing_entries,
             {import_entry.section, import_entry.oracle_card_id, import_entry.catalog_print_id}
           ) do
        %Entry{} = entry ->
          update_import_entry_row!(
            entry,
            entry.quantity + import_entry.quantity,
            import_entry.catalog_print_id
          )

        nil ->
          insert_import_entries!(deck.id, [import_entry])
      end
    end)

    new_commanders =
      rows
      |> unique_import_commanders()
      |> Enum.reject(&MapSet.member?(existing_commander_ids, &1.oracle_card_id))

    insert_import_commanders!(deck.id, new_commanders, next_commander_position(deck.commanders))
  end

  defp replace_touched_import_rows!(%Deck{} = deck, rows) do
    entry_imports = grouped_import_entries(rows)
    commander_imports = unique_import_commanders(rows)
    touched_entry_sections = entry_imports |> Enum.map(& &1.section) |> Enum.uniq()

    unless touched_entry_sections == [] do
      Repo.delete_all(
        from(entry in Entry,
          where: entry.deck_id == ^deck.id and entry.section in ^touched_entry_sections
        )
      )
    end

    unless commander_imports == [] do
      Repo.delete_all(from(commander in Commander, where: commander.deck_id == ^deck.id))
    end

    insert_import_entries!(deck.id, entry_imports)
    insert_import_commanders!(deck.id, commander_imports, 0)
  end

  defp replace_all_import_rows!(%Deck{} = deck, rows) do
    Repo.delete_all(from(entry in Entry, where: entry.deck_id == ^deck.id))
    Repo.delete_all(from(commander in Commander, where: commander.deck_id == ^deck.id))

    insert_import_entries!(deck.id, grouped_import_entries(rows))
    insert_import_commanders!(deck.id, unique_import_commanders(rows), 0)
  end

  defp insert_import_entries!(_deck_id, []), do: :ok

  defp insert_import_entries!(deck_id, imports) do
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    rows =
      Enum.map(imports, fn import_entry ->
        %{
          id: Ecto.UUID.generate(),
          deck_id: deck_id,
          section: import_entry.section,
          oracle_card_id: import_entry.oracle_card_id,
          catalog_print_id: import_entry.catalog_print_id,
          quantity: import_entry.quantity,
          inserted_at: now,
          updated_at: now
        }
      end)

    Repo.insert_all(Entry, rows)
    :ok
  end

  defp insert_import_commanders!(_deck_id, [], _position), do: :ok

  defp insert_import_commanders!(deck_id, imports, start_position) do
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    rows =
      imports
      |> Enum.with_index(start_position)
      |> Enum.map(fn {import_commander, position} ->
        %{
          id: Ecto.UUID.generate(),
          deck_id: deck_id,
          oracle_card_id: import_commander.oracle_card_id,
          catalog_print_id: import_commander.catalog_print_id,
          commander_designation_id: Ecto.UUID.generate(),
          role: import_commander.role,
          position: position,
          inserted_at: now,
          updated_at: now
        }
      end)

    Repo.insert_all(Commander, rows)
    :ok
  end

  defp update_entry_quantity_row!(%Entry{} = entry, quantity) do
    entry
    |> Entry.changeset(%{quantity: quantity})
    |> Repo.update!()
  end

  defp update_import_entry_row!(%Entry{} = entry, quantity, nil) do
    update_entry_quantity_row!(entry, quantity)
  end

  defp update_import_entry_row!(%Entry{} = entry, quantity, catalog_print_id) do
    entry
    |> Entry.changeset(%{quantity: quantity, catalog_print_id: catalog_print_id})
    |> Repo.update!()
  end

  defp next_commander_position(commanders) do
    commanders
    |> Enum.map(& &1.position)
    |> Enum.reject(&is_nil/1)
    |> case do
      [] -> 0
      positions -> Enum.max(positions) + 1
    end
  end

  defp deck_content_fingerprint(%Deck{} = deck) do
    entries =
      deck.entries
      |> Enum.map(&{&1.section, &1.oracle_card_id, &1.catalog_print_id, &1.quantity})
      |> Enum.sort()

    commanders =
      deck.commanders
      |> Enum.map(
        &{&1.position, &1.role, &1.oracle_card_id, &1.catalog_print_id,
         &1.commander_designation_id}
      )
      |> Enum.sort()

    DeckImport.sha256(:erlang.term_to_binary({entries, commanders}))
  end

  defp import_apply_token(%DeckImport.Preview{} = preview) do
    DeckImport.sha256(
      :erlang.term_to_binary({
        preview.mode,
        preview.source_hash,
        preview.deck_fingerprint,
        preview.complete?,
        preview_rows_for_token(preview.rows),
        preview_issues_for_token(preview.issues)
      })
    )
  end

  defp preview_rows_for_token(rows) do
    Enum.map(rows, fn row ->
      {row.line_number, row.section, row.quantity, row.name, row.status,
       row.oracle_card && row.oracle_card.id, row.catalog_print && row.catalog_print.id}
    end)
  end

  defp preview_issues_for_token(issues) do
    Enum.map(issues, &{&1.severity, &1.code, &1.line_number, &1.message})
  end

  defp import_issue(severity, code, message, opts \\ []) do
    %DeckImport.Issue{
      severity: severity,
      code: code,
      message: message,
      line_number: Keyword.get(opts, :line_number),
      raw_line: Keyword.get(opts, :raw_line),
      details: Keyword.get(opts, :details, %{})
    }
  end

  defp import_warning_message(:set_without_collector),
    do: "Set code was ignored because no collector number was provided."

  defp import_warning_message(:multiple_prints_same_oracle),
    do: "Multiple local prints matched; the Oracle-card concept was imported."

  defp import_warning_message(:companion_as_sideboard),
    do: "Companion header was imported as sideboard because companion rules are not modeled here."

  defp import_warning_message(_warning), do: "Import line was accepted with a warning."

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

  defp maybe_exclude_active_deck(query, nil, _exclude_active?), do: query
  defp maybe_exclude_active_deck(query, _active_deck_id, false), do: query

  defp maybe_exclude_active_deck(query, active_deck_id, true) do
    where(query, [deck], deck.id != ^active_deck_id)
  end

  defp normalized_id_or_nil(id) do
    case normalize_binary_id(id) do
      {:ok, normalized_id} -> normalized_id
      {:error, :invalid_id} -> nil
    end
  end

  defp normalize_opponent_deck_ids(opponent_deck_ids) do
    Enum.reduce_while(opponent_deck_ids, {:ok, []}, fn id, {:ok, ids} ->
      case normalize_binary_id(id) do
        {:ok, normalized_id} -> {:cont, {:ok, ids ++ [normalized_id]}}
        {:error, :invalid_id} -> {:halt, {:error, :invalid_id}}
      end
    end)
  end

  defp validate_opponent_deck_count(opponent_deck_ids) do
    if length(opponent_deck_ids) == 3 do
      :ok
    else
      {:error, {:invalid_opponent_count, 3}}
    end
  end

  defp reject_duplicate_opponent_decks(opponent_deck_ids) do
    if length(Enum.uniq(opponent_deck_ids)) == length(opponent_deck_ids) do
      :ok
    else
      {:error, :duplicate_opponent_decks}
    end
  end

  defp reject_human_deck_as_opponent(human_deck_id, opponent_deck_ids) do
    if human_deck_id in opponent_deck_ids do
      {:error, :human_deck_selected_as_opponent}
    else
      :ok
    end
  end

  defp fetch_playtest_request_decks(%Scope{} = scope, human_deck_id, opponent_deck_ids) do
    requested_ids = [human_deck_id | opponent_deck_ids]

    decks =
      from(deck in Deck,
        where: deck.user_id == ^scope.user.id and deck.id in ^requested_ids
      )
      |> Repo.all()

    decks_by_id = Map.new(decks, &{&1.id, &1})

    case Enum.find(requested_ids, &(not Map.has_key?(decks_by_id, &1))) do
      nil -> {:ok, decks_by_id}
      missing_id -> {:error, {:deck_not_found, missing_id}}
    end
  end

  defp fetch_playtest_session_decks(%Scope{} = scope, %PlaytestRequest{} = request) do
    requested_ids = [request.human_deck_id | request.opponent_deck_ids]

    decks =
      from(deck in Deck,
        where: deck.user_id == ^scope.user.id and deck.id in ^requested_ids
      )
      |> Repo.all()
      |> Repo.preload(deck_import_preloads())

    decks_by_id = Map.new(decks, &{&1.id, &1})

    case Enum.find(requested_ids, &(not Map.has_key?(decks_by_id, &1))) do
      nil -> {:ok, decks_by_id}
      missing_id -> {:error, {:deck_not_found, missing_id}}
    end
  end

  defp ordered_playtest_request_decks(%PlaytestRequest{} = request, decks_by_id) do
    [request.human_deck_id | request.opponent_deck_ids]
    |> Enum.map(&Map.fetch!(decks_by_id, &1))
  end

  defp validate_playtest_request_formats(decks_by_id, human_deck_id, opponent_deck_ids) do
    [human_deck_id | opponent_deck_ids]
    |> Enum.find_value(:ok, fn deck_id ->
      case Map.fetch!(decks_by_id, deck_id) do
        %Deck{format: :commander} -> false
        %Deck{format: format} -> {:error, {:unsupported_playtest_format, deck_id, format}}
      end
    end)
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
      "catalog_print_id" =>
        Map.get(attrs, :catalog_print_id) || Map.get(attrs, "catalog_print_id"),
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
