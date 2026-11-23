# Phoenix reference side of the analytics evidence: the task 2.1 spike for
# `openspec/changes/migrate-analytics/` design Decisions 7, 8, 10, 12, and 18.
#
# Run from the repository root (the Mix project root) with the test build:
#
#   MIX_ENV=test mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- \
#     mix run --no-start scripts/target/analytics-parity/reference.exs --vectors tests/Fixtures/analytics
#
# `--vectors <dir>` writes the golden vectors the pure rules (task 2.2) must match exactly:
#
#   position-keys.json      `Grimoire.Analytics.position_key/1`
#   dashboard-vectors.json  capture assembly, movement, concentration, division, percent and
#                           delta formatting, and the operator usage merge
#   event-vectors.json      the stored shape of each accepted product event
#
# Every value comes from Phoenix's own functions. Most of them are private, so the script reads
# each module's frozen source, adds `@compile :export_all`, and compiles that copy in memory over
# the loaded module. Nothing is written back, and no Phoenix file changes. The generator needs no
# database: it starts only `:telemetry`, builds the structs the private functions take, and
# replaces `Grimoire.Repo` in memory with a module whose `insert/1` applies the changeset, so a
# product event's stored shape is the changeset's result with its metadata round-tripped through
# JSON, as `jsonb` stores it. Two inputs stand in for SQL: positions are passed to the movement
# and concentration functions in `list_positions/1`'s order (`estimated_value_usd DESC NULLS
# FIRST, position_key ASC`), sorted here, and the usage merge reads stub source modules through
# the admin LiveView's own module configuration. The database half (the capture transaction, the
# history query, and the stored rows) is task 6.1's differential, not this file.
#
# Output is deterministic: JSON objects with string keys only (encoded in byte order), two-space
# indentation, decimals as `Decimal.to_string(value, :normal)`, and no timestamps of the run.
# Run it twice and compare the trees.
defmodule AnalyticsParity.Reference do
  @moduledoc false

  alias Decimal, as: D
  alias Grimoire.Analytics.SnapshotPosition
  alias Grimoire.Collection.CardSummary

  @export_all [
    {Grimoire.Analytics, "src/lib/grimoire/analytics.ex"},
    {GrimoireWeb.AnalyticsLive.Index, "src/lib/grimoire_web/live/analytics_live/index.ex"},
    {GrimoireWeb.AdminLive.Index, "src/lib/grimoire_web/live/admin_live/index.ex"}
  ]

  @owner_id "6f1c7c1e-3f55-4a7b-9b55-0d7a3c2e9a10"
  @print_a "0b0c8a3e-6f2d-4c47-9a3e-1d2f3a4b5c6d"
  @print_b "9f8e7d6c-5b4a-4c3d-8e2f-1a0b9c8d7e6f"
  @card_a "1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d"

  def main(argv) do
    {opts, _rest, invalid} = OptionParser.parse(argv, strict: [vectors: :string])

    case {opts[:vectors], invalid} do
      {dir, []} when is_binary(dir) ->
        prepare!()
        File.mkdir_p!(dir)
        write!(Path.join(dir, "position-keys.json"), position_key_vectors())
        write!(Path.join(dir, "dashboard-vectors.json"), dashboard_vectors())
        write!(Path.join(dir, "event-vectors.json"), event_vectors())
        IO.puts(:stderr, "Wrote the analytics vectors to #{dir}.")

      _other ->
        IO.puts(:stderr, "Usage: mix run --no-start reference.exs --vectors <dir>")
        System.halt(2)
    end
  end

  # -- setup ---------------------------------------------------------------------------------

  defp prepare! do
    {:ok, _apps} = Application.ensure_all_started(:telemetry)
    Logger.configure(level: :error)
    Code.compiler_options(ignore_module_conflict: true)

    for {module, path} <- @export_all do
      Code.ensure_loaded!(module)
      source = File.read!(path)
      header = "defmodule #{inspect(module)} do\n"
      true = String.starts_with?(source, header)

      exported =
        header <>
          "  @compile :export_all\n  @compile :nowarn_export_all\n" <>
          binary_part(source, byte_size(header), byte_size(source) - byte_size(header))

      Code.compile_string(exported, path)
    end

    Code.compile_string("""
    defmodule Grimoire.Repo do
      @moduledoc false
      def insert(changeset), do: Ecto.Changeset.apply_action(changeset, :insert)
    end
    """)

    Code.compile_string("""
    defmodule AnalyticsParity.UsageSource do
      @moduledoc false
      def operator_usage_summary(_opts), do: reply(Process.get({__MODULE__, :product_events}))
      def reply({:raise, message}), do: raise(message)
      def reply(value), do: value
    end

    defmodule AnalyticsParity.SnapshotUsageSource do
      @moduledoc false
      def operator_usage_summary(_opts),
        do: AnalyticsParity.UsageSource.reply(Process.get({AnalyticsParity.UsageSource, :analytics_snapshots}))
    end
    """)

    Application.put_env(:grimoire, GrimoireWeb.AdminLive.Index,
      instrumentation_module: AnalyticsParity.UsageSource,
      analytics_module: AnalyticsParity.SnapshotUsageSource
    )
  end

  # -- position keys (Decision 7) --------------------------------------------------------------

  defp position_key_vectors do
    cases =
      [
        {"manual-minimal", summary(%{})},
        {"catalog-print",
         summary(%{
           catalog_print_id: @print_a,
           game: "mtg",
           name: "Lightning Bolt",
           set_code: "lea",
           collector_number: "161"
         })},
        {"absent-optional-fields", summary(%{set_code: nil, collector_number: nil, notes: nil})},
        {"empty-strings-equal-absent", summary(%{set_code: "", collector_number: "", notes: ""})},
        {"ascii-whitespace-trimmed",
         summary(%{
           name: "  Pikachu \t\n",
           set_code: " base1 ",
           collector_number: "\r58\v",
           notes: "\f note \n"
         })},
        {"unicode-whitespace-trimmed",
         summary(%{
           name: "\u00A0Pikachu\u2003",
           set_code: "\u3000base1\u2029",
           collector_number: "\u008558\u2028",
           notes: "\u1680note\u205F"
         })},
        {"zero-width-not-trimmed", summary(%{name: "\u200BPikachu\uFEFF"})},
        {"inner-whitespace-kept", summary(%{name: "Lightning  Bolt", notes: "first\nsecond"})},
        {"non-ascii-name",
         summary(%{game: "mtg", name: "Æther Vial — Jötun 火の玉 🃏", set_code: "dst"})},
        {"foil-damaged", summary(%{finish: "foil", condition: "damaged"})},
        {"print-and-manual-differ", summary(%{catalog_print_id: @print_b})},
        {"notes-distinguish", summary(%{notes: "signed"})},
        {"whitespace-only-equals-absent",
         summary(%{set_code: " \u3000\t", collector_number: "\u00A0", notes: "\n\u2029"})},
        {"game-finish-condition-trimmed",
         summary(%{game: " pokemon\t", finish: "\u2003nonfoil ", condition: "\nnear_mint\u00A0"})},
        {"catalog-print-trimmed-fields",
         summary(%{
           catalog_print_id: @print_a,
           game: "mtg",
           name: "\u205FLightning Bolt\u3000",
           set_code: "lea",
           collector_number: "161"
         })}
      ] ++
        for codepoint <-
              [0x09, 0x0A, 0x0B, 0x0C, 0x0D, 0x20, 0x85, 0xA0, 0x1680] ++
                Enum.to_list(0x2000..0x200A) ++
                [0x2028, 0x2029, 0x202F, 0x205F, 0x3000] ++
                [0x1C, 0x1D, 0x1E, 0x1F, 0x180E, 0x200B, 0x200C, 0x200D, 0x2060, 0xFEFF] do
          hex = codepoint |> Integer.to_string(16) |> String.pad_leading(4, "0")
          padding = <<codepoint::utf8>>
          {"trim-u+#{hex}", summary(%{name: padding <> "Pikachu" <> padding})}
        end

    %{
      "source" => "Grimoire.Analytics.position_key/1",
      "cases" =>
        Enum.map(cases, fn {id, summary} ->
          %{
            "id" => id,
            "input" => summary_json(summary),
            "key" => exported(Grimoire.Analytics, :position_key, [summary])
          }
        end)
    }
  end

  # -- dashboard rules (Decisions 5, 8, and 12) ------------------------------------------------

  defp dashboard_vectors do
    %{
      "captureAssembly" => capture_assembly_vectors(),
      "movement" => movement_vectors(),
      "concentration" => concentration_vectors(),
      "division" => division_vectors(),
      "percent" => percent_vectors(),
      "delta" => delta_vectors(),
      "usageMerge" => usage_merge_vectors()
    }
  end

  defp capture_assembly_vectors do
    cases = [
      {"empty-collection", []},
      {"mixed-statuses",
       [
         summary(%{
           name: "Priced",
           copy_count: 3,
           unit_price_usd: "1.50",
           estimated_value_usd: "4.9500",
           valuation_status: :priced
         }),
         summary(%{
           name: "Cheap",
           copy_count: 1,
           unit_price_usd: "0.25",
           estimated_value_usd: "0.25",
           valuation_status: :priced
         }),
         summary(%{name: "No price", copy_count: 2, valuation_status: :missing_price}),
         summary(%{
           name: "No finish",
           copy_count: 1,
           finish: "etched",
           valuation_status: :missing_finish
         }),
         summary(%{name: "No status", copy_count: 4, valuation_status: nil})
       ]},
      {"scales-add-exactly",
       [
         summary(%{
           name: "A",
           copy_count: 1,
           unit_price_usd: "0.1",
           estimated_value_usd: "0.1",
           valuation_status: :priced
         }),
         summary(%{
           name: "B",
           copy_count: 1,
           unit_price_usd: "0.255",
           estimated_value_usd: "0.255",
           valuation_status: :priced
         }),
         summary(%{
           name: "C",
           copy_count: 7,
           unit_price_usd: "1000.00",
           estimated_value_usd: "7000.000",
           valuation_status: :priced
         })
       ]},
      {"only-unpriced", [summary(%{copy_count: 9, valuation_status: :missing_price})]}
    ]

    snapshot = %Grimoire.Analytics.Snapshot{id: "00000000-0000-4000-8000-000000000001"}

    Enum.map(cases, fn {id, summaries} ->
      stats = Grimoire.Collection.collection_stats_from_summaries(summaries)

      %{
        "id" => id,
        "summaries" => Enum.map(summaries, &summary_json/1),
        "header" => %{
          "totalValueUsd" => dec(stats.total_value_usd),
          "totalCopies" => stats.total_copies,
          "uniqueCards" => stats.unique_cards,
          "pricedGroups" => stats.priced_groups,
          "missingFinishGroups" => stats.missing_finish_groups,
          "missingPriceGroups" => stats.missing_price_groups
        },
        "positions" =>
          Enum.map(summaries, fn summary ->
            attrs = exported(Grimoire.Analytics, :snapshot_position_attrs, [snapshot, summary])

            %{
              "positionKey" => attrs.position_key,
              "valuationStatus" => to_string(attrs.valuation_status),
              "copyCount" => attrs.copy_count,
              "unitPriceUsd" => dec(attrs.unit_price_usd),
              "estimatedValueUsd" => dec(attrs.estimated_value_usd)
            }
          end)
      }
    end)
  end

  defp movement_vectors do
    latest = %{snapshot_date: ~D[2026-11-20]}
    prior = %{snapshot_date: ~D[2026-11-19]}

    many_latest = for n <- 1..18, do: pos("m#{n}", "#{n}.00")

    many_prior =
      for n <- 1..18,
          do: pos("m#{n}", if(rem(n, 2) == 0, do: "#{n + 3}.00", else: "#{max(n - 4, 0)}.00"))

    cases = [
      {"no-prior-snapshot", [pos("a", "5.00"), pos("b", "2.00")], nil, []},
      {"mixed",
       [
         pos("up", "10.00"),
         pos("down", "3.00"),
         pos("new", "4.00"),
         pos("same", "6.00"),
         pos("prior-unpriced", "2.50"),
         pos("tie-high", "8.00"),
         pos("tie-low", "7.00"),
         pos("unpriced-now", nil, :missing_price),
         pos("priced-no-estimate", nil, :priced),
         pos("missing-finish", nil, :missing_finish)
       ], prior,
       [
         pos("up", "4.00"),
         pos("down", "5.25"),
         pos("same", "6.00"),
         pos("prior-unpriced", nil, :missing_price),
         pos("tie-high", "6.00"),
         pos("tie-low", "5.00"),
         pos("gone", "100.00")
       ]},
      {"equal-delta-and-value-keep-sql-order",
       [pos("k3", "5.00"), pos("k1", "5.00"), pos("k2", "5.00")], prior,
       [pos("k1", "4.00"), pos("k2", "4.00"), pos("k3", "4.00")]},
      {"limit-fifteen-then-five", many_latest, prior, many_prior},
      {"scale-differences", [pos("s1", "1.10"), pos("s2", "1.1")], prior,
       [pos("s1", "1.1"), pos("s2", "1.05")]}
    ]

    for {id, latest_positions, prior_snapshot, prior_positions} <- cases, sort <- [:desc, :asc] do
      latest_positions = sql_order(latest_positions)
      prior_positions = sql_order(prior_positions)
      prior_by_key = Map.new(prior_positions, &{&1.position_key, &1})

      queried =
        latest_positions
        |> Enum.filter(&exported(Grimoire.Analytics, :priced_position?, [&1]))
        |> Enum.map(
          &exported(Grimoire.Analytics, :comparison_row, [
            &1,
            latest,
            prior_snapshot,
            prior_by_key
          ])
        )
        |> then(&exported(Grimoire.Analytics, :sort_comparisons, [&1, sort]))
        |> Enum.take(15)

      filter =
        if sort == :desc,
          do: &exported(GrimoireWeb.AnalyticsLive.Index, :positive_decimal?, [&1]),
          else: &exported(GrimoireWeb.AnalyticsLive.Index, :negative_decimal?, [&1])

      shown =
        queried
        |> Enum.filter(
          &(exported(GrimoireWeb.AnalyticsLive.Index, :comparable_row?, [&1]) and
              filter.(&1.delta_value_usd))
        )
        |> Enum.take(5)

      %{
        "id" => "#{id}-#{sort}",
        "direction" => if(sort == :desc, do: "movers", else: "losers"),
        "hasPrior" => prior_snapshot != nil,
        "latestPositions" => Enum.map(latest_positions, &position_json/1),
        "priorPositions" => Enum.map(prior_positions, &position_json/1),
        "queried" => Enum.map(queried, &comparison_json/1),
        "shown" => Enum.map(shown, &comparison_json/1)
      }
    end
  end

  defp concentration_vectors do
    cases = [
      {"typical", "20.00",
       [
         pos("a", "10.00"),
         pos("b", "5.00"),
         pos("c", "2.50"),
         pos("d", "2.50"),
         pos("e", nil, :missing_price)
       ]},
      {"more-than-five", "21.00", for(n <- 1..6, do: pos("c#{n}", "#{n}.00"))},
      {"repeating-shares", "3.00", [pos("third", "1.00"), pos("two-thirds", "2.00")]},
      {"tiny-share", "100000.00", [pos("big", "99999.99"), pos("tiny", "0.01")]},
      {"half-up-at-28-digits", "2", [pos("edge", "0.2469135780246913578024691357")]},
      {"zero-total", "0", [pos("zero", "0.00")]},
      {"zero-total-scaled", "0.00", []},
      {"equal-estimates-keep-sql-order", "9.00",
       [pos("q3", "3.00"), pos("q1", "3.00"), pos("q2", "3.00")]},
      {"unpriced-with-estimate-skipped", "10.00",
       [
         pos("priced", "4.00"),
         pos("stale-estimate", "6.00", :missing_price),
         pos("finishless", "5.00", :missing_finish),
         pos("priced-no-estimate", nil, :priced)
       ]},
      {"scaled-shares", "8.000", [pos("one", "1.00"), pos("seven", "7.000")]},
      {"share-above-one", "1.00", [pos("over", "1.50")]}
    ]

    Enum.map(cases, fn {id, total, positions} ->
      positions = sql_order(positions)
      total = D.new(total)

      rows =
        if exported(Grimoire.Analytics, :zero_decimal?, [total]) do
          []
        else
          positions
          |> Enum.filter(&exported(Grimoire.Analytics, :priced_position?, [&1]))
          |> Enum.map(
            &exported(Grimoire.Analytics, :concentration_row, [&1, total, ~D[2026-11-20]])
          )
          |> then(&exported(Grimoire.Analytics, :sort_concentration_rows, [&1]))
          |> Enum.take(5)
        end

      %{
        "id" => id,
        "totalValueUsd" => dec(total),
        "positions" => Enum.map(positions, &position_json/1),
        "rows" =>
          Enum.map(rows, fn row ->
            %{
              "positionKey" => row.position_key,
              "estimatedValueUsd" => dec(row.estimated_value_usd),
              "shareOfTotal" => dec(row.share_of_total),
              "shareDisplay" => lv(:format_percent, row.share_of_total)
            }
          end)
      }
    end)
  end

  defp division_vectors do
    pairs = [
      {"1", "3"},
      {"2", "3"},
      {"10", "3"},
      {"1", "8"},
      {"0.01", "100000.00"},
      {"0.01", "7000"},
      {"5.00", "20.00"},
      {"0.2469135780246913578024691357", "2"},
      {"0.2469135780246913578024691359", "2"},
      {"99999.99", "100000.00"},
      {"1", "7"},
      {"123456789.123456789", "987654321.987654321"},
      {"0", "5"},
      {"4.9500", "1"},
      {"1", "1"},
      {"3", "0"},
      {nil, "5"},
      {"5", "9"},
      {"1", "6"},
      {"2", "7"},
      {"-1", "3"},
      {"1", "-3"},
      {"-2", "-3"},
      {"0.00", "5"},
      {"0", "0.5"},
      {"0.000", "0.5"},
      {"100", "4"},
      {"1.0", "4"},
      {"10", "4"},
      {"1", "32"},
      {"0.5", "0.5"},
      {"79228162514264337593543950335", "1"},
      {"79228162514264337593543950335", "3"},
      {"1", "0.0000000000000000000000000001"},
      {"0.0000000000000000000000000001", "3"},
      {"1", "9999999999999999999999999999"},
      {"9999999999999999999999999999", "9999999999999999999999999998"},
      {"0.9999999999999999999999999999", "1"},
      {"0.99999999999999999999999999995", "1"},
      {"1", "0.3"},
      {"1.00", "0.30"},
      {"12.50", "100.00"},
      {"0.01", "3.00"}
    ]

    Enum.map(pairs, fn {numerator, denominator} ->
      n = if numerator, do: D.new(numerator)
      d = D.new(denominator)

      %{
        "numerator" => numerator,
        "denominator" => denominator,
        "quotient" => dec(exported(Grimoire.Analytics, :safe_div, [n, d]))
      }
    end)
  end

  defp percent_vectors do
    values = [
      nil,
      "0",
      "0.125",
      "0.1",
      "1",
      "0.00049",
      "0.0005",
      "0.0015",
      "0.9995",
      "0.33333333333333333333333333333",
      "0.6666666666666666666666666667",
      "0.0000001",
      "0.12345678901234567890123456785",
      "0.25",
      "0.050",
      "0.00045",
      "0.0004999",
      "0.99949",
      "0.12345",
      "0.10",
      "1.000",
      "0.0000000000000000000000000001",
      "123.456",
      "-0.125",
      "-0.0006",
      "0.3333333333333333333333333333",
      "0.000001428571428571428571428571429",
      "0.99999999999999999999999999995"
    ]

    Enum.map(values, fn value ->
      %{"share" => value, "display" => lv(:format_percent, value && D.new(value))}
    end)
  end

  defp delta_vectors do
    values = [
      nil,
      "1.50",
      "-2.25",
      "0",
      "0.00",
      "-0.00",
      "1234567.891",
      "-0.004",
      "0.005",
      "-1234.5",
      "1000000",
      "0.004",
      "-0.005",
      "999.995",
      "-999.995",
      "0.001",
      "12345678901234567.89"
    ]

    for value <- values, locale <- ["en-US", "en-GB"] do
      %{
        "delta" => value,
        "locale" => locale,
        "display" => lv(:format_delta, value && D.new(value), locale)
      }
    end
  end

  defp usage_merge_vectors do
    t = fn seconds -> DateTime.add(~U[2026-11-20 12:00:00.000000Z], seconds, :microsecond) end

    event_rows = fn specs ->
      Enum.map(specs, fn {id, at} -> %{id: id, source: :product_event, occurred_at: at} end)
    end

    snapshot_rows = fn specs ->
      Enum.map(specs, fn {id, at} -> %{id: id, source: :analytics_snapshot, occurred_at: at} end)
    end

    summary = fn rows ->
      %{
        total_count: length(rows),
        active_user_count: 1,
        last_seen_at: nil,
        window_days: 7,
        recent_activity: rows
      }
    end

    cases = [
      {"interleaved", summary.(event_rows.([{"e1", t.(5)}, {"e2", t.(3)}, {"e3", t.(1)}])),
       summary.(snapshot_rows.([{"s1", t.(4)}, {"s2", t.(2)}]))},
      {"equal-times-keep-source-order", summary.(event_rows.([{"e1", t.(10)}, {"e2", t.(10)}])),
       summary.(snapshot_rows.([{"s1", t.(10)}, {"s2", t.(20)}]))},
      {"more-than-eight", summary.(event_rows.(for n <- 1..6, do: {"e#{n}", t.(n * 2)})),
       summary.(snapshot_rows.(for n <- 1..6, do: {"s#{n}", t.(n * 2 + 1)}))},
      {"microsecond-order", summary.(event_rows.([{"e1", t.(1)}])),
       summary.(snapshot_rows.([{"s1", t.(2)}]))},
      {"missing-time-sorts-last", summary.(event_rows.([{"e1", nil}, {"e2", t.(1)}])),
       summary.(snapshot_rows.([{"s1", t.(0)}]))},
      {"product-events-fail", {:error, :boom}, summary.(snapshot_rows.([{"s1", t.(1)}]))},
      {"snapshots-raise", summary.(event_rows.([{"e1", t.(1)}])), {:raise, "boom"}},
      {"both-fail", {:error, :boom}, {:raise, "boom"}},
      {"both-empty", summary.([]), summary.([])},
      {"missing-times-tie-in-source-order", summary.(event_rows.([{"e1", nil}, {"e2", nil}])),
       summary.(snapshot_rows.([{"s1", nil}, {"s2", t.(-1)}]))},
      {"snapshots-only-more-than-eight", summary.([]),
       summary.(snapshot_rows.(for n <- 1..10, do: {"s#{n}", t.(-n)}))},
      {"product-events-fail-snapshots-empty", {:error, :boom}, summary.([])}
    ]

    Enum.map(cases, fn {id, events, snapshots} ->
      Process.put({AnalyticsParity.UsageSource, :product_events}, events)
      Process.put({AnalyticsParity.UsageSource, :analytics_snapshots}, snapshots)
      state = exported(GrimoireWeb.AdminLive.Index, :load_usage_state, [])

      %{
        "id" => id,
        "productEvents" => usage_input_json(events),
        "analyticsSnapshots" => usage_input_json(snapshots),
        "recentActivity" =>
          Enum.map(state.recent_activity, &%{"source" => to_string(&1.source), "id" => &1.id}),
        "degraded" => state.degraded?,
        "errorSources" => Enum.map(state.error_sources, &to_string/1)
      }
    end)
  end

  # -- product events (Decision 10) ------------------------------------------------------------

  defp event_vectors do
    bodies = [
      {"add-context-collection",
       %{
         "eventName" => "collection_add_context_selected",
         "surface" => "collection_index",
         "deviceClass" => "mobile",
         "acquisitionContext" => "single_card"
       }},
      {"add-context-catalog-from",
       %{
         "eventName" => "collection_add_context_selected",
         "surface" => "catalog_index",
         "deviceClass" => "desktop",
         "acquisitionContext" => "pack",
         "metadata" => %{"from" => "catalog_index"}
       }},
      {"add-context-manual-unknown-device",
       %{
         "eventName" => "collection_add_context_selected",
         "surface" => "collection_index",
         "deviceClass" => "watch",
         "acquisitionContext" => "manual"
       }},
      {"pack-set",
       %{
         "eventName" => "pack_set_selected",
         "surface" => "catalog_index",
         "deviceClass" => "tablet",
         "metadata" => %{"setCode" => "LEA"}
       }},
      {"card-created-full",
       %{
         "eventName" => "collection_card_created",
         "surface" => "card_form",
         "deviceClass" => "desktop",
         "acquisitionContext" => "pack",
         "metadata" => %{
           "cardId" => @card_a,
           "catalogPrintId" => @print_a,
           "quantity" => 4,
           "saveMode" => "save_and_add_another"
         }
       }},
      {"card-created-default-save",
       %{
         "eventName" => "collection_card_created",
         "surface" => "catalog_show",
         "metadata" => %{"cardId" => @card_a, "catalogPrintId" => nil, "quantity" => 1}
       }},
      {"card-created-max-quantity",
       %{
         "eventName" => "collection_card_created",
         "surface" => "card_form",
         "deviceClass" => "mobile",
         "acquisitionContext" => "",
         "metadata" => %{
           "cardId" => @card_a,
           "catalogPrintId" => @print_b,
           "quantity" => 2_147_483_647,
           "saveMode" => "save"
         }
       }},
      {"repeat-maintenance",
       %{
         "eventName" => "repeat_maintenance_saved",
         "surface" => "card_form",
         "deviceClass" => "tablet",
         "metadata" => %{"cardId" => @card_a, "catalogPrintId" => @print_a, "quantity" => 7}
       }},
      {"repeat-maintenance-context",
       %{
         "eventName" => "repeat_maintenance_saved",
         "surface" => "card_form",
         "acquisitionContext" => "single_card",
         "metadata" => %{"cardId" => @card_a, "catalogPrintId" => nil, "quantity" => 2}
       }},
      {"value-overview",
       %{
         "eventName" => "value_surface_engaged",
         "surface" => "collection_index",
         "deviceClass" => "desktop",
         "valueIntent" => "collection_overview"
       }},
      {"value-sort",
       %{
         "eventName" => "value_surface_engaged",
         "surface" => "collection_index",
         "deviceClass" => "mobile",
         "valueIntent" => "highest_value_sort",
         "metadata" => %{"sort" => "value_desc"}
       }},
      {"value-card-detail",
       %{
         "eventName" => "value_surface_engaged",
         "surface" => "card_show",
         "valueIntent" => "card_detail",
         "acquisitionContext" => "manual",
         "metadata" => %{"cardId" => @card_a}
       }},
      {"add-context-catalog-single-card",
       %{
         "eventName" => "collection_add_context_selected",
         "surface" => "catalog_index",
         "deviceClass" => "mobile",
         "acquisitionContext" => "single_card",
         "metadata" => %{"from" => "catalog_index"}
       }},
      {"add-context-device-omitted",
       %{
         "eventName" => "collection_add_context_selected",
         "surface" => "collection_index",
         "acquisitionContext" => "pack"
       }},
      {"add-context-device-uppercase",
       %{
         "eventName" => "collection_add_context_selected",
         "surface" => "collection_index",
         "deviceClass" => "MOBILE",
         "acquisitionContext" => "single_card"
       }},
      {"pack-set-device-empty",
       %{
         "eventName" => "pack_set_selected",
         "surface" => "catalog_index",
         "deviceClass" => "",
         "metadata" => %{"setCode" => "MH3"}
       }},
      {"card-created-catalog-show-context",
       %{
         "eventName" => "collection_card_created",
         "surface" => "catalog_show",
         "deviceClass" => "desktop",
         "acquisitionContext" => "single_card",
         "metadata" => %{
           "cardId" => @card_a,
           "catalogPrintId" => @print_b,
           "quantity" => 12,
           "saveMode" => "save"
         }
       }},
      {"card-created-manual-context",
       %{
         "eventName" => "collection_card_created",
         "surface" => "card_form",
         "deviceClass" => "tablet",
         "acquisitionContext" => "manual",
         "metadata" => %{"cardId" => @card_a, "catalogPrintId" => nil, "quantity" => 1}
       }},
      {"card-created-unknown-context-dropped",
       %{
         "eventName" => "collection_card_created",
         "surface" => "card_form",
         "acquisitionContext" => "bulk",
         "metadata" => %{
           "cardId" => @card_a,
           "catalogPrintId" => @print_a,
           "quantity" => 3,
           "saveMode" => "save_and_add_another"
         }
       }},
      {"repeat-maintenance-pack",
       %{
         "eventName" => "repeat_maintenance_saved",
         "surface" => "card_form",
         "deviceClass" => "mobile",
         "acquisitionContext" => "pack",
         "metadata" => %{"cardId" => @card_a, "catalogPrintId" => @print_b, "quantity" => 1}
       }},
      {"value-overview-context",
       %{
         "eventName" => "value_surface_engaged",
         "surface" => "collection_index",
         "deviceClass" => "tablet",
         "valueIntent" => "collection_overview",
         "acquisitionContext" => "single_card"
       }},
      {"value-card-detail-desktop",
       %{
         "eventName" => "value_surface_engaged",
         "surface" => "card_show",
         "deviceClass" => "desktop",
         "valueIntent" => "card_detail",
         "metadata" => %{"cardId" => @card_a}
       }}
    ]

    scope = %Grimoire.Accounts.Scope{user: %Grimoire.Accounts.User{id: @owner_id}}

    %{
      "source" => "Grimoire.Instrumentation.track_* through ProductEvent.changeset/2",
      "cases" =>
        Enum.map(bodies, fn {id, body} ->
          {:ok, event} = track(scope, body)

          %{
            "id" => id,
            "body" => body,
            "stored" => %{
              "eventName" => to_string(event.event_name),
              "surface" => to_string(event.surface),
              "deviceClass" => to_string(event.device_class),
              "acquisitionContext" =>
                event.acquisition_context && to_string(event.acquisition_context),
              "valueIntent" => event.value_intent && to_string(event.value_intent),
              "metadata" => event.metadata |> Jason.encode!() |> Jason.decode!()
            }
          }
        end)
    }
  end

  # The Phoenix call each wire body stands for, with the design Decision 10 member mapping. A
  # member the body omits is omitted from the call, so the function's own default applies.
  defp track(scope, %{"eventName" => name} = body) do
    meta = Map.get(body, "metadata", %{})

    common =
      take_opts(body, [
        {"surface", :surface, &String.to_existing_atom/1},
        {"deviceClass", :device_class, & &1}
      ])

    case name do
      "collection_add_context_selected" ->
        Grimoire.Instrumentation.track_add_context_selected(
          scope,
          body["acquisitionContext"],
          common ++ [metadata: take_meta(meta, [{"from", :from}])]
        )

      "pack_set_selected" ->
        Grimoire.Instrumentation.track_pack_set_selected(
          scope,
          common ++ take_meta(meta, [{"setCode", :set_code}])
        )

      "collection_card_created" ->
        Grimoire.Instrumentation.track_collection_card_created(
          scope,
          common ++
            context(body) ++
            take_meta(meta, [
              {"cardId", :card_id},
              {"catalogPrintId", :catalog_print_id},
              {"quantity", :quantity},
              {"saveMode", :save_mode}
            ])
        )

      "repeat_maintenance_saved" ->
        Grimoire.Instrumentation.track_repeat_maintenance_saved(
          scope,
          common ++
            context(body) ++
            take_meta(meta, [
              {"cardId", :card_id},
              {"catalogPrintId", :catalog_print_id},
              {"quantity", :quantity}
            ])
        )

      "value_surface_engaged" ->
        Grimoire.Instrumentation.track_value_surface_engaged(
          scope,
          body["valueIntent"],
          common ++
            context(body) ++ [metadata: take_meta(meta, [{"sort", :sort}, {"cardId", :card_id}])]
        )
    end
  end

  defp context(body),
    do:
      if(Map.has_key?(body, "acquisitionContext"),
        do: [acquisition_context: body["acquisitionContext"]],
        else: []
      )

  defp take_opts(body, specs) do
    for {member, key, cast} <- specs, Map.has_key?(body, member), do: {key, cast.(body[member])}
  end

  defp take_meta(meta, specs) do
    for {member, key} <- specs, Map.has_key?(meta, member), do: {key, meta[member]}
  end

  # -- builders and JSON -----------------------------------------------------------------------

  defp summary(overrides) do
    base = %{
      game: "pokemon",
      name: "Pikachu",
      set_code: "base1",
      collector_number: "58",
      catalog_print_id: nil,
      finish: "nonfoil",
      condition: "near_mint",
      notes: nil,
      copy_count: 1,
      unit_price_usd: nil,
      estimated_value_usd: nil,
      valuation_status: :missing_price
    }

    fields = Map.merge(base, overrides)

    struct!(
      CardSummary,
      Map.merge(fields, %{
        unit_price_usd: fields.unit_price_usd && D.new(fields.unit_price_usd),
        estimated_value_usd: fields.estimated_value_usd && D.new(fields.estimated_value_usd)
      })
    )
  end

  defp pos(label, estimate, status \\ :priced) do
    %SnapshotPosition{
      position_key: :crypto.hash(:sha256, label) |> Base.encode16(case: :lower),
      game: "mtg",
      name: label,
      set_code: "tst",
      collector_number: "1",
      catalog_print_id: nil,
      finish: "nonfoil",
      condition: "near_mint",
      notes: nil,
      copy_count: 1,
      valuation_status: status,
      unit_price_usd: estimate && D.new(estimate),
      estimated_value_usd: estimate && D.new(estimate)
    }
  end

  # PostgreSQL's `ORDER BY estimated_value_usd DESC, position_key ASC`: NULLs first under DESC.
  defp sql_order(positions) do
    Enum.sort(positions, fn left, right ->
      case {left.estimated_value_usd, right.estimated_value_usd} do
        {nil, nil} ->
          left.position_key <= right.position_key

        {nil, _} ->
          true

        {_, nil} ->
          false

        {l, r} ->
          case D.compare(l, r) do
            :gt -> true
            :lt -> false
            :eq -> left.position_key <= right.position_key
          end
      end
    end)
  end

  defp summary_json(summary) do
    %{
      "game" => summary.game,
      "name" => summary.name,
      "setCode" => summary.set_code,
      "collectorNumber" => summary.collector_number,
      "catalogPrintId" => summary.catalog_print_id,
      "finish" => summary.finish,
      "condition" => summary.condition,
      "notes" => summary.notes,
      "copyCount" => summary.copy_count,
      "unitPriceUsd" => dec(summary.unit_price_usd),
      "estimatedValueUsd" => dec(summary.estimated_value_usd),
      "valuationStatus" => summary.valuation_status && to_string(summary.valuation_status)
    }
  end

  defp position_json(position) do
    %{
      "positionKey" => position.position_key,
      "label" => position.name,
      "valuationStatus" => to_string(position.valuation_status),
      "estimatedValueUsd" => dec(position.estimated_value_usd)
    }
  end

  defp comparison_json(row) do
    %{
      "positionKey" => row.position_key,
      "label" => row.name,
      "currentValueUsd" => dec(row.current_value_usd),
      "previousValueUsd" => dec(row.previous_value_usd),
      "deltaValueUsd" => dec(row.delta_value_usd),
      "previousSnapshotDate" =>
        row.previous_snapshot_date && Date.to_iso8601(row.previous_snapshot_date)
    }
  end

  defp usage_input_json({:error, _reason}), do: %{"fails" => "error"}
  defp usage_input_json({:raise, _message}), do: %{"fails" => "raise"}

  defp usage_input_json(%{recent_activity: rows}) do
    %{
      "recentActivity" =>
        Enum.map(rows, fn row ->
          %{
            "id" => row.id,
            "occurredAt" => row.occurred_at && DateTime.to_iso8601(row.occurred_at)
          }
        end)
    }
  end

  # A function the in-memory copy exports; `apply/3` keeps the compiler from warning about calls
  # to functions that are private in the source.
  defp exported(module, function, args), do: apply(module, function, args)

  defp lv(function, first, second \\ :none) do
    args = if second == :none, do: [first], else: [first, second]
    exported(GrimoireWeb.AnalyticsLive.Index, function, args)
  end

  defp dec(nil), do: nil
  defp dec(%D{} = value), do: D.to_string(value, :normal)

  defp write!(path, data),
    do:
      File.write!(
        path,
        Jason.encode_to_iodata!(data, pretty: true) |> IO.iodata_to_binary() |> Kernel.<>("\n")
      )
end

AnalyticsParity.Reference.main(System.argv())
