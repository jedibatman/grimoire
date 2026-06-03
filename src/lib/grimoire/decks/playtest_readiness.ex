defmodule Grimoire.Decks.PlaytestReadiness do
  @moduledoc """
  Aggregated startup readiness report for four-deck Commander playtests.

  Commander construction validity and playtester support are intentionally
  separate. A deck can be Commander-legal and still blocked from playtesting
  because rules, banlist, catalog, or card-capability inputs are incomplete.
  """

  alias Grimoire.Decks.{
    CommanderValidationReport,
    Deck,
    PlaytestRequest,
    PlaytestSession
  }

  alias Grimoire.Mtg.Rules.{CapabilityBundle, SnapshotBundle}

  @unresolved_banlist_statuses ["unresolved", "ambiguous"]

  @enforce_keys [:request, :status, :ready?, :blockers, :deck_results, :facts]
  defstruct [:request, :status, :ready?, :blockers, :deck_results, :facts]

  @doc """
  Builds an all-seat readiness report from loaded decks and a pure session.
  """
  def build(
        %PlaytestRequest{} = request,
        decks,
        %PlaytestSession{} = session,
        opts \\ []
      )
      when is_list(decks) do
    ruleset = Keyword.get(opts, :ruleset)
    banlist_snapshot = Keyword.get(opts, :banlist_snapshot)
    banlist_entries = Keyword.get(opts, :banlist_entries, [])
    catalog_ready? = Keyword.get(opts, :catalog_ready?, false)

    table_blockers =
      []
      |> maybe_add_ruleset_blocker(ruleset)
      |> maybe_add_banlist_snapshot_blocker(banlist_snapshot)
      |> maybe_add_banlist_resolution_blocker(banlist_entries)
      |> maybe_add_catalog_blocker(catalog_ready?)

    deck_results =
      build_deck_results(
        decks,
        session,
        banlist_snapshot,
        banlist_entries,
        catalog_ready?
      )

    blockers = table_blockers ++ Enum.flat_map(deck_results, & &1.blockers)
    status = if blockers == [], do: :ready, else: :blocked

    %__MODULE__{
      request: request,
      status: status,
      ready?: status == :ready,
      blockers: blockers,
      deck_results: deck_results,
      facts: facts(session, ruleset, banlist_snapshot, banlist_entries, catalog_ready?)
    }
  end

  defp build_deck_results(
         decks,
         %PlaytestSession{} = session,
         banlist_snapshot,
         banlist_entries,
         catalog_ready?
       ) do
    unsupported_by_deck_id = unsupported_cards_by_deck_id(session)
    banned_ids = banned_oracle_ids(banlist_entries)

    decks
    |> Enum.zip(session.seats)
    |> Enum.map(fn {%Deck{} = deck, seat} ->
      report =
        CommanderValidationReport.build(deck,
          banlist_snapshot: nil,
          catalog_ready?: catalog_ready?
        )

      blockers =
        []
        |> Kernel.++(validation_blockers(deck, report))
        |> Kernel.++(banlist_violation_blockers(deck, seat, banned_ids, banlist_snapshot))
        |> Kernel.++(
          unsupported_capability_blockers(deck, Map.get(unsupported_by_deck_id, deck.id, []))
        )

      %{
        deck_id: deck.id,
        deck_name: deck.name,
        format: deck.format,
        player_id: seat.player_id,
        controller: seat.controller,
        status: if(blockers == [], do: :ready, else: :blocked),
        validation_status: report.status,
        blockers: blockers
      }
    end)
  end

  defp maybe_add_ruleset_blocker(blockers, nil) do
    blockers ++
      [
        table_blocker(
          :ruleset_missing,
          "No completed Magic ruleset snapshot is available."
        )
      ]
  end

  defp maybe_add_ruleset_blocker(blockers, ruleset) do
    if map_value(ruleset, :status) == "completed" do
      blockers
    else
      blockers ++
        [
          table_blocker(
            :ruleset_incomplete,
            "The selected Magic ruleset snapshot is not completed.",
            status: map_value(ruleset, :status)
          )
        ]
    end
  end

  defp maybe_add_banlist_snapshot_blocker(blockers, nil) do
    blockers ++
      [
        table_blocker(
          :banlist_snapshot_missing,
          "No Commander banlist snapshot is available."
        )
      ]
  end

  defp maybe_add_banlist_snapshot_blocker(blockers, snapshot) do
    if map_value(snapshot, :status) == "completed" do
      blockers
    else
      blockers ++
        [
          table_blocker(
            :banlist_snapshot_incomplete,
            "The selected Commander banlist snapshot is not completed.",
            status: map_value(snapshot, :status)
          )
        ]
    end
  end

  defp maybe_add_banlist_resolution_blocker(blockers, entries) do
    unresolved_count =
      Enum.count(entries, &(map_value(&1, :resolution_status) in @unresolved_banlist_statuses))

    if unresolved_count == 0 do
      blockers
    else
      blockers ++
        [
          table_blocker(
            :banlist_unresolved_entries,
            "The Commander banlist has unresolved entries.",
            count: unresolved_count
          )
        ]
    end
  end

  defp maybe_add_catalog_blocker(blockers, true), do: blockers

  defp maybe_add_catalog_blocker(blockers, false) do
    blockers ++
      [
        table_blocker(
          :catalog_insufficient,
          "The local MTG catalog is not ready for Commander playtesting."
        )
      ]
  end

  defp validation_blockers(%Deck{} = deck, %CommanderValidationReport{} = report) do
    report.errors
    |> Enum.group_by(& &1.code)
    |> Enum.sort_by(fn {code, issues} -> {to_string(code), length(issues)} end)
    |> Enum.map(fn {code, issues} ->
      deck_blocker(
        deck,
        code,
        deck_validation_message(deck, code, issues),
        count: length(issues),
        issues: issue_details(issues)
      )
    end)
  end

  defp banlist_violation_blockers(%Deck{} = deck, seat, banned_ids, banlist_snapshot) do
    seat
    |> seat_cards()
    |> Enum.filter(&MapSet.member?(banned_ids, &1.card_id))
    |> Enum.uniq_by(& &1.card_id)
    |> case do
      [] ->
        []

      banned_cards ->
        [
          deck_blocker(
            deck,
            :banlist_violation,
            "#{deck.name} includes cards banned in Commander.",
            count: length(banned_cards),
            banlist_snapshot_id: banlist_snapshot && map_value(banlist_snapshot, :id),
            cards:
              Enum.map(banned_cards, fn card ->
                %{oracle_card_id: card.card_id, name: card.name}
              end)
          )
        ]
    end
  end

  defp unsupported_capability_blockers(%Deck{}, []), do: []

  defp unsupported_capability_blockers(%Deck{} = deck, unsupported_cards) do
    [
      deck_blocker(
        deck,
        :unsupported_card_capabilities,
        "#{deck.name} includes cards that are not supported by the playtester capability bundle.",
        count: length(unsupported_cards),
        cards: unsupported_cards
      )
    ]
  end

  defp unsupported_cards_by_deck_id(%PlaytestSession{} = session) do
    %CapabilityBundle{} = bundle = session.snapshot_bundle.capabilities
    unsupported_ids = MapSet.new(bundle.unsupported_card_ids)

    session.seats
    |> Map.new(fn seat ->
      unsupported_cards =
        seat
        |> seat_cards()
        |> Enum.filter(&MapSet.member?(unsupported_ids, &1.card_id))
        |> Enum.uniq_by(& &1.card_id)
        |> Enum.sort_by(&{String.downcase(&1.name || ""), &1.card_id})
        |> Enum.map(fn card ->
          capability = Map.fetch!(bundle.cards_by_oracle_id, card.card_id)

          %{
            oracle_card_id: card.card_id,
            name: card.name,
            reasons: capability.unsupported_reasons
          }
        end)

      {seat.deck_id, unsupported_cards}
    end)
  end

  defp seat_cards(seat), do: Map.get(seat, :commanders, []) ++ Map.get(seat, :library, [])

  defp banned_oracle_ids(entries) do
    entries
    |> Enum.filter(fn entry ->
      map_value(entry, :restriction_kind) == "banned" and
        map_value(entry, :resolution_status) == "resolved" and
        is_binary(map_value(entry, :oracle_card_id))
    end)
    |> Enum.map(&map_value(&1, :oracle_card_id))
    |> MapSet.new()
  end

  defp table_blocker(code, message, details \\ []) do
    blocker(:table, nil, nil, code, message, details)
  end

  defp deck_blocker(%Deck{} = deck, code, message, details) do
    blocker(:deck, deck.id, deck.name, code, message, details)
  end

  defp blocker(scope, deck_id, deck_name, code, message, details) do
    details = Enum.into(details, %{})

    %{
      scope: scope,
      deck_id: deck_id,
      deck_name: deck_name,
      code: code,
      message: message,
      count: Map.get(details, :count, 1),
      details: Map.drop(details, [:count])
    }
  end

  defp deck_validation_message(%Deck{} = deck, code, [_issue]) do
    "#{deck.name} has a Commander construction issue: #{code}."
  end

  defp deck_validation_message(%Deck{} = deck, code, issues) do
    "#{deck.name} has #{length(issues)} Commander construction issues: #{code}."
  end

  defp issue_details(issues) do
    Enum.map(issues, &Map.drop(&1, [:code, :message]))
  end

  defp facts(
         %PlaytestSession{} = session,
         ruleset,
         banlist_snapshot,
         banlist_entries,
         catalog_ready?
       ) do
    %CapabilityBundle{} = bundle = session.snapshot_bundle.capabilities

    %{
      session_fingerprint: session.fingerprint,
      snapshot_digest: SnapshotBundle.digest(session.snapshot_bundle),
      ruleset_status: map_value(ruleset, :status),
      ruleset_version: map_value(ruleset, :rules_version),
      banlist_snapshot_id: map_value(banlist_snapshot, :id),
      banlist_status: map_value(banlist_snapshot, :status),
      banlist_unresolved_entry_count:
        Enum.count(
          banlist_entries,
          &(map_value(&1, :resolution_status) in @unresolved_banlist_statuses)
        ),
      catalog_ready?: catalog_ready?,
      capability_bundle_version: bundle.version,
      unsupported_card_count: length(bundle.unsupported_card_ids)
    }
  end

  defp map_value(nil, _key), do: nil
  defp map_value(%_struct{} = map, key), do: Map.get(map, key)
  defp map_value(map, key) when is_map(map), do: Map.get(map, key) || Map.get(map, to_string(key))
end
