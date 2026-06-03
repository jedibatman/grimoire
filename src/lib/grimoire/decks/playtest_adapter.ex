defmodule Grimoire.Decks.PlaytestAdapter do
  @moduledoc """
  Converts selected persisted decks into deterministic pure playtest inputs.

  This module is the Decks boundary between owned Ecto records and the pure MTG
  rules engine. It must not expose Ecto schemas in the returned session.
  """

  alias Grimoire.Catalog.OracleCard
  alias Grimoire.Decks.{Commander, Deck, Entry, PlaytestRequest, PlaytestSession}
  alias Grimoire.Mtg.CardSnapshotAdapter

  alias Grimoire.Mtg.Rules.{
    CapabilityBundle,
    CatalogCardSnapshot,
    RulesetManifest,
    SnapshotBundle
  }

  @ai_policy_version "playtester-ai-policy-v1"
  @capability_version "initial-capabilities-v1"
  @catalog_version "deck-playtest-catalog-v1"
  @deterministic_built_at ~U[1970-01-01 00:00:00Z]

  @doc """
  Builds a pure playtest session from a validated request and loaded decks.
  """
  def build(%PlaytestRequest{} = request, decks_by_id, opts \\ []) when is_map(decks_by_id) do
    ordered_decks = ordered_request_decks(request, decks_by_id)
    ai_policy_version = Keyword.get(opts, :ai_policy_version, @ai_policy_version)
    snapshots = catalog_snapshots(ordered_decks)

    snapshot_bundle = %SnapshotBundle{
      ruleset: ruleset_manifest(Keyword.get(opts, :ruleset)),
      banlist:
        banlist_manifest(
          Keyword.get(opts, :banlist_snapshot),
          Keyword.get(opts, :banlist_entries, [])
        ),
      catalog: catalog_manifest(snapshots),
      capabilities:
        CapabilityBundle.build(snapshots,
          version: @capability_version,
          initial_capabilities?: true,
          built_at: @deterministic_built_at
        )
    }

    seats =
      ordered_decks
      |> Enum.with_index()
      |> Enum.map(fn {deck, index} -> seat(deck, index, ai_policy_version) end)

    deck_fingerprints = deck_fingerprints(ordered_decks)

    %PlaytestSession{
      request: request,
      snapshot_bundle: snapshot_bundle,
      seats: seats,
      deck_fingerprints: deck_fingerprints,
      fingerprint:
        session_fingerprint(request, deck_fingerprints, snapshot_bundle, ai_policy_version),
      ai_policy_version: ai_policy_version
    }
  end

  @doc """
  Returns deterministic fingerprints for the currently loaded selected decks.
  """
  def deck_fingerprints(decks) when is_list(decks) do
    decks
    |> Enum.map(&{&1.id, deck_fingerprint(&1)})
    |> Map.new()
  end

  defp ordered_request_decks(%PlaytestRequest{} = request, decks_by_id) do
    [request.human_deck_id | request.opponent_deck_ids]
    |> Enum.map(&Map.fetch!(decks_by_id, &1))
  end

  defp ruleset_manifest(nil), do: %{version: "ruleset-missing-v1", status: :missing}
  defp ruleset_manifest(%RulesetManifest{} = manifest), do: manifest
  defp ruleset_manifest(ruleset) when is_map(ruleset), do: RulesetManifest.from_ruleset(ruleset)

  defp banlist_manifest(nil, _entries) do
    %{
      version: "banlist-missing-v1",
      format: "commander",
      status: :missing,
      entries: []
    }
  end

  defp banlist_manifest(snapshot, entries) when is_map(snapshot) do
    %{
      id: map_value(snapshot, :id),
      version: map_value(snapshot, :source_version) || map_value(snapshot, :source_sha256),
      format: map_value(snapshot, :format),
      source_kind: map_value(snapshot, :source_kind),
      source_uri: map_value(snapshot, :source_uri),
      source_version: map_value(snapshot, :source_version),
      source_sha256: map_value(snapshot, :source_sha256),
      effective_date: map_value(snapshot, :effective_date),
      status: map_value(snapshot, :status),
      entry_count: map_value(snapshot, :entry_count) || length(entries),
      unresolved_entry_count: map_value(snapshot, :unresolved_entry_count) || 0,
      entries: banlist_entry_manifests(entries)
    }
  end

  defp banlist_entry_manifests(entries) do
    entries
    |> Enum.map(fn entry ->
      %{
        oracle_card_id: map_value(entry, :oracle_card_id),
        source_name: map_value(entry, :source_name),
        normalized_name: map_value(entry, :normalized_name),
        restriction_kind: map_value(entry, :restriction_kind),
        condition_text: map_value(entry, :condition_text),
        category: map_value(entry, :category),
        resolution_status: map_value(entry, :resolution_status),
        resolution_notes: map_value(entry, :resolution_notes)
      }
    end)
    |> Enum.sort_by(&{&1.normalized_name || "", &1.source_name || "", &1.oracle_card_id || ""})
  end

  defp catalog_snapshots(decks) do
    decks
    |> Enum.flat_map(&deck_oracle_cards/1)
    |> Enum.uniq_by(& &1.id)
    |> Enum.sort_by(&{String.downcase(&1.name || ""), &1.id})
    |> Enum.map(&CardSnapshotAdapter.from_oracle_card/1)
  end

  defp deck_oracle_cards(%Deck{} = deck) do
    commander_oracle_cards(deck) ++ mainboard_oracle_cards(deck)
  end

  defp commander_oracle_cards(%Deck{} = deck) do
    deck
    |> ordered_commanders()
    |> Enum.map(& &1.oracle_card)
    |> Enum.reject(&is_nil/1)
  end

  defp mainboard_oracle_cards(%Deck{} = deck) do
    deck
    |> ordered_mainboard_entries()
    |> Enum.map(& &1.oracle_card)
    |> Enum.reject(&is_nil/1)
  end

  defp catalog_manifest(snapshots) do
    %{
      version: @catalog_version,
      card_count: length(snapshots),
      card_ids: Enum.map(snapshots, & &1.oracle_card_id),
      cards_by_oracle_id: Map.new(snapshots, &{&1.oracle_card_id, &1})
    }
  end

  defp seat(%Deck{} = deck, index, ai_policy_version) do
    player_id = "p#{index + 1}"

    %{
      player_id: player_id,
      deck_id: deck.id,
      deck_name: deck.name,
      controller: if(index == 0, do: :human, else: :ai),
      ai_policy_version: if(index == 0, do: nil, else: ai_policy_version),
      life: 40,
      commanders: commander_cards(deck),
      library: library_cards(deck)
    }
  end

  defp commander_cards(%Deck{} = deck) do
    deck
    |> ordered_commanders()
    |> Enum.map(fn %Commander{} = commander ->
      %{
        card_id: commander.oracle_card_id,
        name: oracle_card_name(commander),
        commander_designation_id: commander.commander_designation_id,
        metadata: %{
          source: :commander,
          deck_id: deck.id,
          deck_commander_id: commander.id,
          role: commander.role,
          position: commander.position,
          catalog_print_id: commander.catalog_print_id
        }
      }
    end)
  end

  defp library_cards(%Deck{} = deck) do
    deck
    |> ordered_mainboard_entries()
    |> Enum.flat_map(fn %Entry{} = entry ->
      Enum.map(0..(entry.quantity - 1), fn copy_index ->
        %{
          card_id: entry.oracle_card_id,
          name: oracle_card_name(entry),
          metadata: %{
            source: :mainboard,
            deck_id: deck.id,
            deck_entry_id: entry.id,
            section: entry.section,
            quantity: entry.quantity,
            copy_index: copy_index,
            catalog_print_id: entry.catalog_print_id
          }
        }
      end)
    end)
  end

  defp deck_fingerprint(%Deck{} = deck) do
    %{
      deck_id: deck.id,
      format: deck.format,
      updated_at: deck.updated_at,
      commanders: Enum.map(ordered_commanders(deck), &commander_fingerprint_row/1),
      mainboard: Enum.map(ordered_mainboard_entries(deck), &entry_fingerprint_row/1)
    }
    |> sha256()
  end

  defp commander_fingerprint_row(%Commander{} = commander) do
    %{
      oracle_card_id: commander.oracle_card_id,
      catalog_print_id: commander.catalog_print_id,
      commander_designation_id: commander.commander_designation_id,
      role: commander.role,
      position: commander.position
    }
  end

  defp entry_fingerprint_row(%Entry{} = entry) do
    %{
      oracle_card_id: entry.oracle_card_id,
      catalog_print_id: entry.catalog_print_id,
      section: entry.section,
      quantity: entry.quantity
    }
  end

  defp session_fingerprint(
         %PlaytestRequest{} = request,
         deck_fingerprints,
         %SnapshotBundle{} = snapshot_bundle,
         ai_policy_version
       ) do
    %{
      human_deck_id: request.human_deck_id,
      opponent_deck_ids: request.opponent_deck_ids,
      seed: request.seed,
      policy_settings: request.policy_settings,
      ai_policy_version: ai_policy_version,
      snapshot_digest: SnapshotBundle.digest(snapshot_bundle),
      deck_fingerprints:
        deck_fingerprints
        |> Enum.sort_by(fn {deck_id, _fingerprint} -> deck_id end)
        |> Map.new()
    }
    |> sha256()
  end

  defp ordered_commanders(%Deck{} = deck) do
    deck.commanders
    |> Enum.sort_by(fn %Commander{} = commander ->
      {
        commander.position || 0,
        timestamp_sort(commander.inserted_at),
        String.downcase(oracle_card_name(commander) || ""),
        commander.oracle_card_id,
        commander.catalog_print_id || "",
        commander.id
      }
    end)
  end

  defp ordered_mainboard_entries(%Deck{} = deck) do
    deck.entries
    |> Enum.filter(&(&1.section == :mainboard and &1.quantity > 0))
    |> Enum.sort_by(fn %Entry{} = entry ->
      {
        section_sort(entry.section),
        String.downcase(oracle_card_name(entry) || ""),
        entry.oracle_card_id,
        entry.catalog_print_id || "",
        entry.id
      }
    end)
  end

  defp section_sort(:mainboard), do: 0
  defp section_sort(:sideboard), do: 1
  defp section_sort(:maybeboard), do: 2
  defp section_sort(_section), do: 99

  defp oracle_card_name(%{oracle_card: %OracleCard{name: name}}), do: name
  defp oracle_card_name(%{oracle_card: %{name: name}}), do: name
  defp oracle_card_name(_row), do: nil

  defp timestamp_sort(nil), do: nil
  defp timestamp_sort(%DateTime{} = datetime), do: DateTime.to_unix(datetime, :microsecond)

  defp timestamp_sort(%NaiveDateTime{} = datetime) do
    datetime
    |> DateTime.from_naive!("Etc/UTC")
    |> DateTime.to_unix(:microsecond)
  end

  defp timestamp_sort(value), do: value

  defp map_value(%_struct{} = map, key), do: Map.get(map, key)
  defp map_value(map, key) when is_map(map), do: Map.get(map, key) || Map.get(map, to_string(key))

  defp sha256(value) do
    value
    |> canonical_term()
    |> :erlang.term_to_binary()
    |> then(&:crypto.hash(:sha256, &1))
    |> Base.encode16(case: :lower)
  end

  defp canonical_term(%CatalogCardSnapshot{} = value),
    do: value |> Map.from_struct() |> canonical_term()

  defp canonical_term(%CapabilityBundle{} = value),
    do: value |> Map.from_struct() |> canonical_term()

  defp canonical_term(%SnapshotBundle{} = value),
    do: value |> Map.from_struct() |> canonical_term()

  defp canonical_term(%RulesetManifest{} = value),
    do: value |> Map.from_struct() |> canonical_term()

  defp canonical_term(%Date{} = value), do: Date.to_iso8601(value)
  defp canonical_term(%DateTime{} = value), do: DateTime.to_iso8601(value)
  defp canonical_term(%NaiveDateTime{} = value), do: NaiveDateTime.to_iso8601(value)

  defp canonical_term(value) when is_map(value) do
    value
    |> Enum.sort_by(fn {key, _value} -> to_string(key) end)
    |> Enum.map(fn {key, value} -> {key, canonical_term(value)} end)
  end

  defp canonical_term(values) when is_list(values), do: Enum.map(values, &canonical_term/1)

  defp canonical_term(values) when is_tuple(values),
    do: values |> Tuple.to_list() |> canonical_term()

  defp canonical_term(value), do: value
end
