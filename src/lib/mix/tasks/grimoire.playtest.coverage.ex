defmodule Mix.Tasks.Grimoire.Playtest.Coverage do
  @moduledoc """
  Prints a grouped playtester capability coverage report for a selected table.
  """

  use Mix.Task

  import Ecto.Query, warn: false

  alias Grimoire.Accounts
  alias Grimoire.Accounts.Scope
  alias Grimoire.Catalog.OracleCard
  alias Grimoire.Decks
  alias Grimoire.Decks.PlaytestCoverage
  alias Grimoire.Mtg.CardSnapshotAdapter
  alias Grimoire.Mtg.Rules.{CapabilityBundle, CapabilityClassifier, CapabilityRequirement}
  alias Grimoire.Repo

  @shortdoc "Reports playtester capability coverage for a Commander table"

  @switches [
    commander_catalog: :boolean,
    user_email: :string,
    human_deck_id: :string,
    opponent_deck_id: :keep,
    json: :string
  ]

  @initial_capabilities_version "initial-capabilities-v1"
  @deterministic_built_at ~U[1970-01-01 00:00:00Z]

  @impl Mix.Task
  def run(args) do
    Mix.Task.run("app.start")

    args
    |> parse_args()
    |> build_report()
    |> emit_report()
  end

  defp parse_args(args) do
    case OptionParser.parse(args, switches: @switches) do
      {opts, [], []} ->
        opts = normalize_opts(opts)

        if complete_opts?(opts) do
          opts
        else
          Mix.raise(usage())
        end

      {_opts, _argv, _invalid} ->
        Mix.raise(usage())
    end
  end

  defp normalize_opts(opts) do
    %{
      commander_catalog?: Keyword.get(opts, :commander_catalog, false),
      user_email: Keyword.get(opts, :user_email),
      human_deck_id: Keyword.get(opts, :human_deck_id),
      opponent_deck_ids: Keyword.get_values(opts, :opponent_deck_id),
      json_path: Keyword.get(opts, :json)
    }
  end

  defp complete_opts?(%{commander_catalog?: true, opponent_deck_ids: []} = opts) do
    not present?(opts.user_email) and not present?(opts.human_deck_id)
  end

  defp complete_opts?(%{
         commander_catalog?: false,
         user_email: email,
         human_deck_id: human_deck_id,
         opponent_deck_ids: ids
       }) do
    present?(email) and present?(human_deck_id) and length(ids) == 3 and
      Enum.all?(ids, &present?/1)
  end

  defp complete_opts?(_opts), do: false

  defp build_report(%{commander_catalog?: true} = opts) do
    %{report: commander_catalog_report(), json_path: opts.json_path}
  end

  defp build_report(opts) do
    with %{} = user <- Accounts.get_user_by_email(opts.user_email),
         scope = Scope.for_user(user),
         {:ok, request} <-
           Decks.build_playtest_request(scope, opts.human_deck_id, opts.opponent_deck_ids,
             seed: table_seed(opts)
           ),
         {:ok, session} <- Decks.build_playtest_session(scope, request),
         {:ok, readiness} <- Decks.validate_playtest_readiness(scope, request) do
      %{report: PlaytestCoverage.build(readiness, session), json_path: opts.json_path}
    else
      nil -> Mix.raise("No user was found for #{opts.user_email}.")
      {:error, reason} -> Mix.raise("Playtest coverage report failed: #{inspect(reason)}")
    end
  end

  defp table_seed(opts) do
    seed_material = ["playtest-coverage-v1", opts.human_deck_id | opts.opponent_deck_ids]

    :sha256
    |> :crypto.hash(seed_material)
    |> Base.encode16(case: :lower)
  end

  defp emit_report(%{report: %PlaytestCoverage{} = report, json_path: json_path}) do
    Mix.shell().info(
      "Playtest coverage: #{report.status} · unsupported cards: #{report.summary.unsupported_card_count} · requirement groups: #{report.summary.requirement_group_count}"
    )

    Enum.each(report.deck_reports, &emit_deck_report/1)

    if present?(json_path) do
      File.write!(json_path, Jason.encode!(json_safe(report), pretty: true))
      Mix.shell().info("Detailed coverage report written to #{json_path}")
    end

    report
  end

  defp emit_report(%{
         report: %{report_type: :commander_catalog_coverage} = report,
         json_path: json_path
       }) do
    Mix.shell().info(
      "Commander catalog coverage: #{report.status} · cards: #{report.summary.commander_legal_card_count} · supported: #{report.summary.supported_card_count} · unsupported: #{report.summary.unsupported_card_count} · requirement groups: #{report.summary.requirement_group_count}"
    )

    report.requirement_groups
    |> Enum.take(12)
    |> Enum.each(fn group ->
      card_types = Enum.map_join(group.card_type_counts, ", ", &"#{&1.card_type}=#{&1.count}")

      support_statuses =
        Enum.map_join(group.support_status_counts, ", ", &"#{&1.support_status}=#{&1.count}")

      Mix.shell().info(
        "  #{group.code} · #{group.category} · #{group.count} cards · types: #{card_types} · status: #{support_statuses}"
      )
    end)

    if present?(json_path) do
      File.write!(json_path, Jason.encode!(json_safe(report), pretty: true))
      Mix.shell().info("Detailed coverage report written to #{json_path}")
    end

    report
  end

  defp emit_deck_report(deck_report) do
    Mix.shell().info(
      "#{deck_report.deck_name} (#{deck_report.deck_id}): #{deck_report.unsupported_count} unsupported cards"
    )

    deck_report.requirement_groups
    |> Enum.take(12)
    |> Enum.each(fn group ->
      card_types =
        group.card_type_counts
        |> Enum.map_join(", ", &"#{&1.card_type}=#{&1.count}")

      support_statuses =
        group.support_status_counts
        |> Enum.map_join(", ", &"#{&1.support_status}=#{&1.count}")

      Mix.shell().info(
        "  #{group.code} · #{group.category} · #{group.count} cards · types: #{card_types} · status: #{support_statuses}"
      )
    end)
  end

  defp commander_catalog_report do
    snapshots =
      OracleCard
      |> where([card], card.game == "mtg" and card.provider == "scryfall")
      |> where([card], fragment("?->'legalities'->>'commander' = 'legal'", card.payload))
      |> order_by([card], asc: fragment("lower(?)", card.name), asc: card.id)
      |> Repo.all()
      |> Enum.map(&CardSnapshotAdapter.from_oracle_card/1)

    capabilities =
      CapabilityBundle.build(snapshots,
        version: @initial_capabilities_version,
        built_at: @deterministic_built_at,
        initial_capabilities?: true
      )

    cards =
      snapshots
      |> Enum.map(
        &catalog_card_coverage(&1, Map.fetch!(capabilities.cards_by_oracle_id, &1.oracle_card_id))
      )
      |> Enum.sort_by(&{String.downcase(&1.name || ""), &1.oracle_card_id})

    unsupported_cards = Enum.filter(cards, &(&1.support_status != :supported))
    requirement_groups = requirement_groups(unsupported_cards)

    %{
      report_type: :commander_catalog_coverage,
      status: if(unsupported_cards == [], do: :complete, else: :incomplete),
      summary: %{
        commander_legal_card_count: length(cards),
        supported_card_count: Enum.count(cards, &(&1.support_status == :supported)),
        unsupported_card_count: length(unsupported_cards),
        requirement_group_count: length(requirement_groups)
      },
      support_status_counts: support_status_counts(cards),
      requirement_groups: requirement_groups,
      unsupported_cards: unsupported_cards,
      versions: %{capabilities: @initial_capabilities_version}
    }
  end

  defp catalog_card_coverage(snapshot, capability) do
    %{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: capability.support_status,
      type_line: snapshot.type_line,
      card_types: snapshot.card_types,
      subtypes: snapshot.subtypes,
      requirements:
        snapshot
        |> CapabilityClassifier.requirements_for_snapshot()
        |> Enum.map(&requirement_summary/1)
    }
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
      subtypes: card.subtypes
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

  defp json_safe(%_struct{} = value) do
    value
    |> Map.from_struct()
    |> json_safe()
  end

  defp json_safe(value) when is_map(value) do
    Map.new(value, fn {key, child} -> {to_string(key), json_safe(child)} end)
  end

  defp json_safe(value) when is_list(value), do: Enum.map(value, &json_safe/1)
  defp json_safe(value) when is_atom(value), do: to_string(value)
  defp json_safe(value), do: value

  defp present?(value) when is_binary(value), do: String.trim(value) != ""
  defp present?(_value), do: false

  defp usage do
    """
    Usage:
      mix grimoire.playtest.coverage --user-email EMAIL --human-deck-id ID --opponent-deck-id ID --opponent-deck-id ID --opponent-deck-id ID [--json PATH]
      mix grimoire.playtest.coverage --commander-catalog [--json PATH]
    """
  end
end
