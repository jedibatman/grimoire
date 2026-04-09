defmodule Grimoire.Recognition.ML.Splits do
  @moduledoc """
  Deterministic split materialization and leakage checks for recognition-ML
  manifests.
  """

  alias Grimoire.Recognition.ML.LayoutFamilyMap

  @default_train_ratio 0.70
  @default_val_ratio 0.15

  @doc """
  Materializes split rows from capture and derived-label manifests.
  """
  def materialize(captures, derived_labels, opts \\ [])
      when is_list(captures) and is_list(derived_labels) do
    labels_by_capture_id = Map.new(derived_labels, &{&1["capture_id"], &1})

    held_out_set_codes =
      opts
      |> Keyword.get(:held_out_set_codes, [])
      |> Enum.map(&String.downcase/1)
      |> MapSet.new()

    held_out_print_ids = select_holdout_print_ids(captures, held_out_set_codes)
    held_out_art_keys = select_holdout_art_keys(captures, held_out_set_codes, held_out_print_ids)

    rows =
      Enum.map(captures, fn capture ->
        label = Map.get(labels_by_capture_id, capture["capture_id"], %{})

        suite =
          benchmark_suite(
            capture,
            label,
            held_out_set_codes,
            held_out_print_ids,
            held_out_art_keys
          )

        partition = partition_for(capture, suite)

        %{
          "capture_id" => capture["capture_id"],
          "benchmark_suite" => suite,
          "partition" => partition,
          "stratification_key" => stratification_key(label, capture)
        }
      end)

    %{rows: rows, leakage_errors: leakage_errors(captures, rows)}
  end

  @doc """
  Returns a list of leakage and partition-consistency errors for the split rows.
  """
  def leakage_errors(captures, split_rows) do
    captures_by_id = Map.new(captures, &{&1["capture_id"], &1})
    splits_by_capture_id = Map.new(split_rows, &{&1["capture_id"], &1})

    []
    |> duplicate_capture_errors(split_rows)
    |> synthetic_partition_errors(captures_by_id, splits_by_capture_id)
    |> unseen_set_training_errors(captures_by_id, splits_by_capture_id)
    |> Enum.reverse()
  end

  defp benchmark_suite(capture, label, held_out_set_codes, held_out_print_ids, held_out_art_keys) do
    scene_or_negative_suite(capture, label) ||
      holdout_suite(capture, held_out_set_codes, held_out_print_ids, held_out_art_keys) ||
      "oracle_seen_print"
  end

  defp partition_for(capture, suite) do
    hash_basis = capture["parent_capture_id"] || capture["capture_id"]
    slot = hash_slot(hash_basis)

    case suite do
      "oracle_unseen_set" -> if(slot < 50, do: "val", else: "test")
      "oracle_unseen_print" -> if(slot < 50, do: "val", else: "test")
      "oracle_unseen_art" -> if(slot < 50, do: "val", else: "test")
      _ -> ratio_partition(slot / 100.0)
    end
  end

  defp ratio_partition(value) when value < @default_train_ratio, do: "train"
  defp ratio_partition(value) when value < @default_train_ratio + @default_val_ratio, do: "val"
  defp ratio_partition(_value), do: "test"

  defp stratification_key(label, capture) do
    layout =
      Map.get(label, "layout") ||
        Map.get(capture, "raw_layout") ||
        "unknown"

    top_level_type =
      label
      |> Map.get("top_level_types", [])
      |> List.first() || "unknown"

    color_bucket =
      case Map.get(label, "color_identity", []) do
        [] -> "colorless"
        colors -> Enum.join(colors, "")
      end

    layout_family =
      Map.get(label, "layout_family") ||
        LayoutFamilyMap.classify(layout)

    Enum.join([layout_family, layout, top_level_type, color_bucket], ":")
  end

  defp select_holdout_print_ids(captures, held_out_set_codes) do
    captures
    |> Enum.reject(&MapSet.member?(held_out_set_codes, downcased_set_code(&1)))
    |> Enum.group_by(& &1["oracle_card_id"])
    |> Enum.flat_map(fn
      {nil, _rows} ->
        []

      {_oracle_card_id, rows} ->
        rows
        |> Enum.reject(&(not present?(&1["print_id"])))
        |> Enum.group_by(& &1["print_id"])
        |> Map.keys()
        |> Enum.sort()
        |> hold_out_one()
    end)
    |> MapSet.new()
  end

  defp select_holdout_art_keys(captures, held_out_set_codes, held_out_print_ids) do
    captures
    |> Enum.reject(fn capture ->
      MapSet.member?(held_out_set_codes, downcased_set_code(capture)) or
        MapSet.member?(held_out_print_ids, capture["print_id"])
    end)
    |> Enum.group_by(& &1["oracle_card_id"])
    |> Enum.flat_map(fn
      {nil, _rows} ->
        []

      {_oracle_card_id, rows} ->
        rows
        |> Enum.map(& &1["art_variant_key"])
        |> Enum.filter(&present?/1)
        |> Enum.uniq()
        |> Enum.sort()
        |> hold_out_one()
    end)
    |> MapSet.new()
  end

  defp hold_out_one(values) when length(values) > 1, do: [List.last(values)]
  defp hold_out_one(_values), do: []

  defp duplicate_capture_errors(errors, split_rows) do
    duplicates =
      split_rows
      |> Enum.frequencies_by(& &1["capture_id"])
      |> Enum.filter(fn {_capture_id, count} -> count > 1 end)
      |> Enum.map(fn {capture_id, _count} ->
        "capture #{capture_id} appears more than once in splits.jsonl"
      end)

    Enum.reverse(duplicates, errors)
  end

  defp synthetic_partition_errors(errors, captures_by_id, splits_by_capture_id) do
    Enum.reduce(captures_by_id, errors, fn {capture_id, capture}, acc ->
      if present?(capture["parent_capture_id"]) do
        add_synthetic_partition_errors(
          acc,
          capture_id,
          capture["parent_capture_id"],
          splits_by_capture_id
        )
      else
        acc
      end
    end)
  end

  defp unseen_set_training_errors(errors, captures_by_id, splits_by_capture_id) do
    held_out_training_set_codes =
      captures_by_id
      |> Enum.filter(fn {capture_id, _capture} ->
        split = Map.get(splits_by_capture_id, capture_id)
        split && split["benchmark_suite"] == "oracle_unseen_set" && split["partition"] == "train"
      end)
      |> Enum.map(fn {_capture_id, capture} -> capture["set_code"] end)
      |> Enum.filter(&present?/1)
      |> Enum.uniq()

    Enum.reduce(held_out_training_set_codes, errors, fn set_code, acc ->
      ["held-out unseen-set code #{set_code} must not appear in train" | acc]
    end)
  end

  defp maybe_add_error(errors, true, message), do: [message | errors]
  defp maybe_add_error(errors, false, _message), do: errors

  defp scene_or_negative_suite(capture, label) do
    cond do
      capture["source_tier"] == "E" -> "scene_video_multicard"
      hard_negative_capture?(capture, label) -> "hard_negative"
      true -> nil
    end
  end

  defp holdout_suite(capture, held_out_set_codes, held_out_print_ids, held_out_art_keys) do
    cond do
      MapSet.member?(held_out_set_codes, downcased_set_code(capture)) ->
        "oracle_unseen_set"

      MapSet.member?(held_out_print_ids, capture["print_id"]) ->
        "oracle_unseen_print"

      present?(capture["art_variant_key"]) and
          MapSet.member?(held_out_art_keys, capture["art_variant_key"]) ->
        "oracle_unseen_art"

      true ->
        nil
    end
  end

  defp hard_negative_capture?(capture, label) do
    capture["source_tier"] == "D" or
      capture["source_kind"] == "hard_negative" or
      Map.get(label, "negative_class", "none") != "none"
  end

  defp add_synthetic_partition_errors(errors, capture_id, parent_capture_id, splits_by_capture_id) do
    case {Map.get(splits_by_capture_id, capture_id),
          Map.get(splits_by_capture_id, parent_capture_id)} do
      {%{"partition" => child_partition}, %{"partition" => parent_partition}} ->
        errors
        |> maybe_add_error(
          child_partition != parent_partition,
          "synthetic child #{capture_id} must stay in the same partition as parent #{parent_capture_id}"
        )
        |> maybe_add_error(
          child_partition == "test",
          "synthetic child #{capture_id} must not appear in test"
        )

      _ ->
        ["synthetic lineage for #{capture_id} is missing a split assignment" | errors]
    end
  end

  defp hash_slot(value) do
    value
    |> :erlang.iolist_to_binary()
    |> then(&:crypto.hash(:sha256, &1))
    |> :binary.part(0, 4)
    |> :binary.decode_unsigned()
    |> rem(100)
  end

  defp downcased_set_code(capture) do
    case Map.get(capture, "set_code") do
      nil -> nil
      set_code -> String.downcase(set_code)
    end
  end

  defp present?(value) when is_binary(value), do: String.trim(value) != ""
  defp present?(nil), do: false
  defp present?(_value), do: true
end
