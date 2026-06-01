defmodule Grimoire.Decks.CommanderValidationReport do
  @moduledoc """
  Commander deck-construction validation report.
  """

  alias Grimoire.Decks.{Commander, Deck, Entry}
  alias Grimoire.Mtg
  alias Grimoire.Mtg.BanlistSnapshot
  alias Grimoire.Mtg.CardSnapshotAdapter
  alias Grimoire.Mtg.Rules.{CapabilityBundle, CatalogCardSnapshot}

  @wubrg ["W", "U", "B", "R", "G"]
  @max_commander_count 2

  defstruct [
    :deck,
    status: :invalid,
    errors: [],
    warnings: [],
    facts: %{}
  ]

  @doc """
  Builds a Commander validation report from a preloaded deck.
  """
  def build(%Deck{} = deck, opts \\ []) do
    banlist_snapshot = Keyword.get(opts, :banlist_snapshot)
    catalog_ready? = Keyword.get(opts, :catalog_ready?, false)

    snapshots = snapshots(deck)

    capability_bundle =
      Keyword.get_lazy(opts, :capability_bundle, fn ->
        snapshots
        |> Map.values()
        |> CapabilityBundle.build(version: "initial-capabilities-v1", initial_capabilities?: true)
      end)

    commander_ids = commander_ids(deck.commanders)
    combined_color_identity = combined_color_identity(deck.commanders, snapshots)
    mainboard_quantity = section_quantity(deck.entries, :mainboard)
    sideboard_quantity = section_quantity(deck.entries, :sideboard)
    total_playable_quantity = mainboard_quantity + length(deck.commanders || [])

    base = %__MODULE__{
      deck: deck,
      facts: %{
        commander_count: length(deck.commanders || []),
        mainboard_quantity: mainboard_quantity,
        sideboard_quantity: sideboard_quantity,
        maybeboard_quantity: section_quantity(deck.entries, :maybeboard),
        total_playable_quantity: total_playable_quantity,
        combined_color_identity: combined_color_identity,
        banlist_snapshot_id: banlist_snapshot && banlist_snapshot.id,
        capability_bundle_version: capability_bundle.version,
        catalog_ready?: catalog_ready?
      }
    }

    base
    |> maybe_warn_catalog_ready(catalog_ready?)
    |> validate_format(deck)
    |> validate_commander_count(deck.commanders || [])
    |> validate_commander_pair(deck.commanders || [])
    |> validate_deck_size(total_playable_quantity)
    |> validate_sideboard(sideboard_quantity)
    |> validate_commanders_excluded(deck.entries, commander_ids)
    |> validate_commander_eligibility(deck.commanders || [], snapshots)
    |> validate_singleton(deck, snapshots)
    |> validate_color_identity(deck, snapshots, combined_color_identity)
    |> validate_commander_legality(deck, snapshots)
    |> validate_banlist(deck, snapshots, banlist_snapshot)
    |> validate_capability_support(capability_bundle)
    |> finalize()
  end

  defp snapshots(%Deck{} = deck) do
    (deck.entries || [])
    |> Enum.map(& &1.oracle_card)
    |> Kernel.++(Enum.map(deck.commanders || [], & &1.oracle_card))
    |> Enum.reject(&is_nil/1)
    |> Enum.uniq_by(& &1.id)
    |> Map.new(fn oracle_card ->
      snapshot = CardSnapshotAdapter.from_oracle_card(oracle_card)
      {snapshot.oracle_card_id, snapshot}
    end)
  end

  defp commander_ids(commanders), do: MapSet.new(Enum.map(commanders || [], & &1.oracle_card_id))

  defp combined_color_identity(commanders, snapshots) do
    commanders
    |> Enum.flat_map(fn commander ->
      case Map.get(snapshots, commander.oracle_card_id) do
        %CatalogCardSnapshot{color_identity: colors} -> colors
        nil -> []
      end
    end)
    |> Enum.filter(&(&1 in @wubrg))
    |> Enum.uniq()
    |> color_sort()
  end

  defp validate_format(report, %Deck{format: :commander}), do: report

  defp validate_format(report, %Deck{format: format}) do
    add_error(
      report,
      :format_not_commander,
      "Commander validation only applies to Commander decks.",
      format: format
    )
  end

  defp validate_commander_count(report, []),
    do: add_error(report, :commander_missing, "Select at least one commander.")

  defp validate_commander_count(report, commanders)
       when length(commanders) > @max_commander_count do
    add_error(
      report,
      :too_many_commanders,
      "Commander validation currently supports up to two commanders.",
      commander_count: length(commanders)
    )
  end

  defp validate_commander_count(report, _commanders), do: report

  defp validate_commander_pair(report, [_single_commander]), do: report

  defp validate_commander_pair(report, [first, second]) do
    if pair_role_supported?(first) and pair_role_supported?(second) do
      report
    else
      add_error(
        report,
        :commander_pair_not_supported,
        "Two-commander decks require supported partner, background, or special commander roles.",
        roles: [first.role, second.role]
      )
    end
  end

  defp validate_commander_pair(report, _commanders), do: report

  defp pair_role_supported?(%Commander{role: "partner", oracle_card: oracle_card}) do
    generic_partner_text?(oracle_card)
  end

  defp pair_role_supported?(_commander), do: false

  defp validate_deck_size(report, 100), do: report

  defp validate_deck_size(report, total_playable_quantity) do
    add_error(
      report,
      :invalid_deck_size,
      "Commander decks must contain 100 playable cards including commanders.",
      total_playable_quantity: total_playable_quantity
    )
  end

  defp validate_sideboard(report, 0), do: report

  defp validate_sideboard(report, sideboard_quantity) do
    add_error(
      report,
      :sideboard_not_allowed,
      "Commander validation excludes sideboard cards from the playable deck.",
      sideboard_quantity: sideboard_quantity
    )
  end

  defp validate_commanders_excluded(report, entries, commander_ids) do
    entries
    |> Enum.filter(&MapSet.member?(commander_ids, &1.oracle_card_id))
    |> Enum.reduce(report, fn entry, acc ->
      add_error(
        acc,
        :commander_in_deck_entries,
        "Commander cards must not also appear in deck entries.",
        oracle_card_id: entry.oracle_card_id,
        section: entry.section,
        quantity: entry.quantity
      )
    end)
  end

  defp validate_commander_eligibility(report, commanders, snapshots) do
    Enum.reduce(commanders, report, fn commander, acc ->
      case Map.get(snapshots, commander.oracle_card_id) do
        %CatalogCardSnapshot{commander_eligible?: true} ->
          acc

        %CatalogCardSnapshot{name: name} ->
          add_error(
            acc,
            :commander_not_eligible,
            "#{name} is not currently recognized as commander-eligible.",
            oracle_card_id: commander.oracle_card_id
          )

        nil ->
          add_error(acc, :commander_catalog_missing, "Commander catalog data is missing.",
            oracle_card_id: commander.oracle_card_id
          )
      end
    end)
  end

  defp validate_singleton(report, %Deck{} = deck, snapshots) do
    deck
    |> playable_card_rows()
    |> Enum.group_by(& &1.normalized_name)
    |> Enum.reduce(report, fn {_normalized_name, rows}, acc ->
      total_quantity = Enum.reduce(rows, 0, &(&1.quantity + &2))

      cond do
        total_quantity <= 1 ->
          acc

        Enum.all?(rows, &basic_land_row?(&1, snapshots)) ->
          acc

        true ->
          add_error(
            acc,
            :singleton_violation,
            "Commander decks can only include one copy of nonbasic cards.",
            name: rows |> List.first() |> Map.get(:name),
            quantity: total_quantity
          )
      end
    end)
  end

  defp validate_color_identity(report, %Deck{} = deck, snapshots, combined_color_identity) do
    deck
    |> playable_card_rows()
    |> Enum.reduce(report, fn row, acc ->
      case Map.get(snapshots, row.oracle_card_id) do
        %CatalogCardSnapshot{} = snapshot ->
          acc
          |> validate_card_color_identity(row, snapshot, combined_color_identity)
          |> validate_basic_land_production(row, snapshot, combined_color_identity)

        nil ->
          add_error(acc, :catalog_snapshot_missing, "Catalog snapshot data is missing.",
            oracle_card_id: row.oracle_card_id
          )
      end
    end)
  end

  defp validate_card_color_identity(report, row, snapshot, combined_color_identity) do
    disallowed_colors = snapshot.color_identity -- combined_color_identity

    case Enum.filter(disallowed_colors, &(&1 in @wubrg)) do
      [] ->
        report

      colors ->
        add_error(
          report,
          :color_identity_violation,
          "#{row.name} is outside the commanders' color identity.",
          oracle_card_id: row.oracle_card_id,
          colors: colors
        )
    end
  end

  defp validate_basic_land_production(report, row, snapshot, combined_color_identity) do
    disallowed_colors =
      snapshot.produced_mana_colors
      |> Enum.filter(&(&1 in @wubrg))
      |> Kernel.--(combined_color_identity)

    if snapshot.basic_land? and disallowed_colors != [] do
      add_error(
        report,
        :basic_land_color_violation,
        "#{row.name} can produce mana outside the commanders' color identity.",
        oracle_card_id: row.oracle_card_id,
        colors: disallowed_colors
      )
    else
      report
    end
  end

  defp validate_commander_legality(report, %Deck{} = deck, snapshots) do
    deck
    |> playable_card_rows()
    |> Enum.reduce(report, fn row, acc ->
      case Map.get(snapshots, row.oracle_card_id) do
        %CatalogCardSnapshot{legalities: %{"commander" => "legal"}} ->
          acc

        %CatalogCardSnapshot{legalities: legalities} when map_size(legalities) == 0 ->
          add_warning(
            acc,
            :commander_legality_unavailable,
            "Commander legality is unavailable for #{row.name}.",
            oracle_card_id: row.oracle_card_id
          )

        %CatalogCardSnapshot{legalities: legalities} ->
          status = Map.get(legalities, "commander", "not_legal")

          add_error(acc, :commander_legality_violation, "#{row.name} is #{status} in Commander.",
            oracle_card_id: row.oracle_card_id,
            legality: status
          )

        nil ->
          acc
      end
    end)
  end

  defp validate_banlist(report, _deck, _snapshots, nil) do
    add_warning(report, :banlist_snapshot_missing, "No Commander banlist snapshot is available.")
  end

  defp validate_banlist(report, deck, _snapshots, %BanlistSnapshot{} = snapshot) do
    banned_ids =
      snapshot
      |> Mtg.list_banlist_entries()
      |> Enum.reduce(%{resolved: MapSet.new(), unresolved: 0}, fn entry, acc ->
        cond do
          entry.resolution_status in ["unresolved", "ambiguous"] ->
            Map.update!(acc, :unresolved, &(&1 + 1))

          entry.restriction_kind == "banned" and is_binary(entry.oracle_card_id) ->
            Map.update!(acc, :resolved, &MapSet.put(&1, entry.oracle_card_id))

          true ->
            acc
        end
      end)

    report =
      if banned_ids.unresolved > 0 do
        add_warning(
          report,
          :banlist_unresolved_entries,
          "The Commander banlist has unresolved entries.",
          count: banned_ids.unresolved
        )
      else
        report
      end

    deck
    |> playable_card_rows()
    |> Enum.reduce(report, fn row, acc ->
      if MapSet.member?(banned_ids.resolved, row.oracle_card_id) do
        add_error(
          acc,
          :banlist_violation,
          "#{row.name} appears in the Commander banlist snapshot.",
          oracle_card_id: row.oracle_card_id,
          banlist_snapshot_id: snapshot.id
        )
      else
        acc
      end
    end)
  end

  defp validate_capability_support(report, %CapabilityBundle{} = bundle) do
    bundle.unsupported_card_ids
    |> Enum.map(&Map.fetch!(bundle.cards_by_oracle_id, &1))
    |> Enum.reduce(report, fn capability, acc ->
      add_warning(
        acc,
        :unsupported_card_capabilities,
        "#{capability.name} is not supported by the current capability bundle.",
        oracle_card_id: capability.oracle_card_id,
        reasons: capability.unsupported_reasons
      )
    end)
  end

  defp maybe_warn_catalog_ready(report, true), do: report

  defp maybe_warn_catalog_ready(report, false) do
    add_warning(
      report,
      :catalog_readiness_unverified,
      "Commander validation is running without a full catalog-ready snapshot."
    )
  end

  defp playable_card_rows(%Deck{} = deck) do
    entry_rows =
      deck.entries
      |> Enum.filter(&(&1.section == :mainboard))
      |> Enum.map(fn %Entry{} = entry ->
        %{
          oracle_card_id: entry.oracle_card_id,
          name: entry.oracle_card.name,
          normalized_name: normalize_name(entry.oracle_card.name),
          quantity: entry.quantity
        }
      end)

    commander_rows =
      Enum.map(deck.commanders || [], fn %Commander{} = commander ->
        %{
          oracle_card_id: commander.oracle_card_id,
          name: commander.oracle_card.name,
          normalized_name: normalize_name(commander.oracle_card.name),
          quantity: 1
        }
      end)

    entry_rows ++ commander_rows
  end

  defp basic_land_row?(row, snapshots) do
    case Map.get(snapshots, row.oracle_card_id) do
      %CatalogCardSnapshot{basic_land?: true} -> true
      _snapshot -> false
    end
  end

  defp section_quantity(entries, section) do
    entries
    |> Enum.filter(&(&1.section == section))
    |> Enum.reduce(0, &(&1.quantity + &2))
  end

  defp add_error(report, code, message, details \\ []) do
    update_in(report.errors, &(&1 ++ [issue(code, message, details)]))
  end

  defp add_warning(report, code, message, details \\ []) do
    update_in(report.warnings, &(&1 ++ [issue(code, message, details)]))
  end

  defp issue(code, message, details) do
    details =
      details
      |> Enum.into(%{})
      |> Map.new(fn {key, value} -> {key, value} end)

    Map.merge(%{code: code, message: message}, details)
  end

  defp finalize(%__MODULE__{errors: []} = report), do: %{report | status: :valid}
  defp finalize(%__MODULE__{} = report), do: %{report | status: :invalid}

  defp normalize_name(name) do
    name
    |> to_string()
    |> String.trim()
    |> String.downcase()
    |> String.replace(~r/\s+/u, " ")
  end

  defp generic_partner_text?(%{payload: %{"oracle_text" => oracle_text}})
       when is_binary(oracle_text) do
    oracle_text
    |> String.split("\n")
    |> Enum.any?(&Regex.match?(~r/^Partner(?:\s*\(|$)/u, String.trim(&1)))
  end

  defp generic_partner_text?(_oracle_card), do: false

  defp color_sort(colors) do
    order = %{"W" => 0, "U" => 1, "B" => 2, "R" => 3, "G" => 4}
    Enum.sort_by(colors, &Map.get(order, &1, 99))
  end
end
