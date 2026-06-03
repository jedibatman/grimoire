defmodule Grimoire.Decks.PlaytestCoverage do
  @moduledoc """
  Mechanic-grouped coverage report for playtester readiness blockers.

  The report combines the existing readiness result with the pure playtest
  session snapshots. It is diagnostic only; it does not change readiness or mark
  any capability as supported.
  """

  alias Grimoire.Decks.{PlaytestReadiness, PlaytestSession}

  alias Grimoire.Mtg.Rules.{
    CapabilityClassifier,
    CapabilityRequirement,
    CatalogCardSnapshot,
    SnapshotBundle
  }

  @enforce_keys [:request, :status, :ready?, :summary, :deck_reports, :fingerprints, :versions]
  defstruct [:request, :status, :ready?, :summary, :deck_reports, :fingerprints, :versions]

  @doc """
  Builds a grouped coverage report from a readiness result and matching session.
  """
  def build(%PlaytestReadiness{} = readiness, %PlaytestSession{} = session) do
    deck_reports = Enum.map(readiness.deck_results, &deck_report(&1, session))

    %__MODULE__{
      request: request_summary(session),
      status: readiness.status,
      ready?: readiness.ready?,
      summary: summary(readiness, deck_reports),
      deck_reports: deck_reports,
      fingerprints: fingerprints(session),
      versions: versions(session)
    }
  end

  defp deck_report(deck_result, %PlaytestSession{} = session) do
    unsupported_cards =
      deck_result
      |> unsupported_blocker_cards()
      |> Enum.map(&card_coverage(&1, session))
      |> Enum.sort_by(&{String.downcase(&1.name || ""), &1.oracle_card_id})

    %{
      deck_id: deck_result.deck_id,
      deck_name: deck_result.deck_name,
      player_id: deck_result.player_id,
      controller: deck_result.controller,
      status: deck_result.status,
      validation_status: deck_result.validation_status,
      unsupported_count: length(unsupported_cards),
      unsupported_cards: unsupported_cards,
      requirement_groups: requirement_groups(unsupported_cards)
    }
  end

  defp unsupported_blocker_cards(deck_result) do
    deck_result.blockers
    |> Enum.filter(&(&1.code == :unsupported_card_capabilities))
    |> Enum.flat_map(fn blocker -> get_in(blocker, [:details, :cards]) || [] end)
    |> Enum.uniq_by(& &1.oracle_card_id)
  end

  defp card_coverage(card, %PlaytestSession{} = session) do
    snapshots_by_id = session.snapshot_bundle.catalog.cards_by_oracle_id
    capabilities_by_id = session.snapshot_bundle.capabilities.cards_by_oracle_id

    snapshot = Map.get(snapshots_by_id, card.oracle_card_id)
    capability = Map.get(capabilities_by_id, card.oracle_card_id)

    requirements =
      case snapshot do
        %CatalogCardSnapshot{} ->
          CapabilityClassifier.requirements_for_snapshot(snapshot)

        _ ->
          unsupported_reason_requirements(Map.get(card, :reasons, []))
      end

    %{
      oracle_card_id: card.oracle_card_id,
      name: card.name,
      support_status: capability && capability.support_status,
      type_line: snapshot && snapshot.type_line,
      card_types: (snapshot && snapshot.card_types) || [],
      subtypes: (snapshot && snapshot.subtypes) || [],
      reasons: Map.get(card, :reasons, []),
      requirements: Enum.map(requirements, &requirement_summary/1)
    }
  end

  defp unsupported_reason_requirements(reasons) do
    Enum.map(reasons, fn reason ->
      CapabilityRequirement.new(reason, :support_status,
        confidence: :high,
        source: :unsupported_reason
      )
    end)
  end

  defp requirement_groups(unsupported_cards) do
    unsupported_cards
    |> Enum.flat_map(fn card ->
      Enum.map(card.requirements, &{&1, card_summary(card)})
    end)
    |> Enum.group_by(fn {requirement, _card} -> requirement.code end)
    |> Enum.map(fn {code, pairs} ->
      requirements = Enum.map(pairs, &elem(&1, 0))
      cards = pairs |> Enum.map(&elem(&1, 1)) |> Enum.uniq_by(& &1.oracle_card_id)
      first = hd(requirements)

      %{
        code: code,
        category: first.category,
        confidence: highest_confidence(requirements),
        count: length(cards),
        card_type_counts: card_type_counts(cards),
        support_status_counts: support_status_counts(cards),
        cards: Enum.sort_by(cards, &{String.downcase(&1.name || ""), &1.oracle_card_id})
      }
    end)
    |> Enum.sort_by(&{to_string(&1.category), to_string(&1.code)})
  end

  defp requirement_summary(%CapabilityRequirement{} = requirement) do
    %{
      code: requirement.code,
      category: requirement.category,
      confidence: requirement.confidence,
      source: requirement.source,
      text: requirement.text,
      details: requirement.details
    }
  end

  defp card_summary(card) do
    %{
      oracle_card_id: card.oracle_card_id,
      name: card.name,
      support_status: card.support_status,
      type_line: card.type_line,
      card_types: card.card_types,
      subtypes: card.subtypes,
      reasons: card.reasons
    }
  end

  defp card_type_counts(cards) do
    cards
    |> Enum.flat_map(fn card ->
      case card.card_types do
        [] -> [:unknown]
        card_types -> card_types
      end
    end)
    |> counted_values(:card_type)
  end

  defp support_status_counts(cards) do
    cards
    |> Enum.map(&(&1.support_status || :unknown))
    |> counted_values(:support_status)
  end

  defp counted_values(values, key) do
    values
    |> Enum.frequencies()
    |> Enum.map(fn {value, count} -> %{key => value, count: count} end)
    |> Enum.sort_by(&to_string(Map.fetch!(&1, key)))
  end

  defp highest_confidence(requirements) do
    requirements
    |> Enum.map(& &1.confidence)
    |> Enum.min_by(&confidence_rank/1)
  end

  defp confidence_rank(:high), do: 0
  defp confidence_rank(:medium), do: 1
  defp confidence_rank(:low), do: 2
  defp confidence_rank(_confidence), do: 3

  defp summary(%PlaytestReadiness{} = readiness, deck_reports) do
    %{
      ready?: readiness.ready?,
      status: readiness.status,
      table_blocker_count: Enum.count(readiness.blockers, &(&1.scope == :table)),
      deck_blocker_count: Enum.count(readiness.blockers, &(&1.scope == :deck)),
      unsupported_card_count: Enum.sum(Enum.map(deck_reports, & &1.unsupported_count)),
      requirement_group_count:
        deck_reports
        |> Enum.flat_map(& &1.requirement_groups)
        |> Enum.map(& &1.code)
        |> Enum.uniq()
        |> length()
    }
  end

  defp request_summary(%PlaytestSession{} = session) do
    %{
      human_deck_id: session.request.human_deck_id,
      opponent_deck_ids: session.request.opponent_deck_ids,
      policy_settings: session.request.policy_settings
    }
  end

  defp fingerprints(%PlaytestSession{} = session) do
    %{
      session: session.fingerprint,
      snapshot: SnapshotBundle.digest(session.snapshot_bundle),
      decks: session.deck_fingerprints
    }
  end

  defp versions(%PlaytestSession{} = session) do
    snapshot_bundle = session.snapshot_bundle

    %{
      ruleset:
        map_value(snapshot_bundle.ruleset, :rules_version) ||
          map_value(snapshot_bundle.ruleset, :version),
      banlist: map_value(snapshot_bundle.banlist, :version),
      catalog: map_value(snapshot_bundle.catalog, :version),
      capabilities: snapshot_bundle.capabilities.version,
      ai_policy: session.ai_policy_version
    }
  end

  defp map_value(map, key) when is_map(map) do
    Map.get(map, key) || Map.get(map, to_string(key))
  end

  defp map_value(_map, _key), do: nil
end
