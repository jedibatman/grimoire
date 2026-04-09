defmodule Grimoire.Recognition.ML.Progress do
  @moduledoc """
  Progress and gate-report helpers for Milestone 1 dataset execution.
  """

  @required_gate1_suites ~w(
    oracle_seen_print
    oracle_unseen_print
    oracle_unseen_art
    oracle_unseen_set
    hard_negative
    scene_video_multicard
  )

  @doc """
  Builds a Gate 1 progress report from the current capture, annotation, and
  split manifests.
  """
  def report(captures, annotations, splits)
      when is_list(captures) and is_list(annotations) and is_list(splits) do
    approved_capture_ids = approved_capture_ids(annotations)
    captures_by_tier = counts_by(captures, &Map.get(&1, "source_tier", "unknown"))
    captures_by_kind = counts_by(captures, &Map.get(&1, "source_kind", "unknown"))
    qa_status_counts = counts_by(annotations, &Map.get(&1, "qa_status", "unknown"))
    suite_summary = suite_summary(splits)
    materialized_suites = Map.keys(suite_summary) |> MapSet.new()
    approved_tier_b_captures = approved_tier_b_capture_count(captures, approved_capture_ids)

    gate_1 = %{
      annotation_qa_flow_defined: true,
      schemas_implemented: true,
      approved_tier_b_captures: approved_tier_b_captures,
      approved_tier_b_ready: approved_tier_b_captures >= 1_000,
      materialized_suites: Enum.sort(MapSet.to_list(materialized_suites)),
      required_suites: @required_gate1_suites,
      all_benchmark_suites_materialized:
        Enum.all?(@required_gate1_suites, &MapSet.member?(materialized_suites, &1)),
      oracle_unseen_art_materialized: MapSet.member?(materialized_suites, "oracle_unseen_art"),
      scene_video_multicard_materialized:
        MapSet.member?(materialized_suites, "scene_video_multicard")
    }

    gate_1_ready = gate_1.approved_tier_b_ready and gate_1.all_benchmark_suites_materialized

    %{
      captures: %{
        total: length(captures),
        by_source_tier: captures_by_tier,
        by_source_kind: captures_by_kind
      },
      annotations: %{
        total: length(annotations),
        by_qa_status: qa_status_counts,
        approved_capture_count: MapSet.size(approved_capture_ids)
      },
      splits: %{
        total: length(splits),
        suites: suite_summary
      },
      gate_1: gate_1,
      gate_1_ready: gate_1_ready
    }
  end

  @doc """
  Returns a compact suite summary keyed by benchmark-suite name.
  """
  def suite_summary(splits) when is_list(splits) do
    splits
    |> Enum.group_by(&Map.get(&1, "benchmark_suite", "unknown"))
    |> Map.new(fn {suite, rows} ->
      {
        suite,
        %{
          total: length(rows),
          partitions: counts_by(rows, &Map.get(&1, "partition", "unknown"))
        }
      }
    end)
  end

  defp approved_capture_ids(annotations) do
    annotations
    |> Enum.filter(&(Map.get(&1, "qa_status") == "approved"))
    |> Enum.map(&Map.get(&1, "capture_id"))
    |> MapSet.new()
  end

  defp approved_tier_b_capture_count(captures, approved_capture_ids) do
    captures
    |> Enum.count(fn capture ->
      capture["source_tier"] == "B" and
        MapSet.member?(approved_capture_ids, capture["capture_id"])
    end)
  end

  defp counts_by(rows, fun) do
    rows
    |> Enum.frequencies_by(fun)
    |> Enum.sort()
    |> Map.new()
  end
end
