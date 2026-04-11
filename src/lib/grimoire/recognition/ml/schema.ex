defmodule Grimoire.Recognition.ML.Schema do
  @moduledoc """
  Validation helpers for the recognition-ML manifest schemas defined in the
  planning docs.
  """

  @schema_names ~w(captures annotations derived_labels splits oracle_index)a
  @color_symbols ~w(W U B R G)
  @supported_layout_families ~w(
    single_face_physical
    multi_panel_front_physical
    double_faced_physical
    physical_but_out_of_scope
    unsupported_layout
  )
  @frame_families ~w(magic_15 post_8th_edition pre_8th_edition future unknown)
  @ocr_regions ~w(title mana_cost type_line text_box art_box collector_strip)
  @top_level_type_allowlist ~w(artifact battle creature enchantment instant land planeswalker sorcery)

  @doc """
  Returns the known manifest schema names.
  """
  def schema_names, do: @schema_names

  @doc """
  Validates one manifest row against the requested schema.
  """
  def validate(schema_name, row) when is_map(row) do
    schema_name
    |> normalize_schema!()
    |> do_validate(row)
    |> case do
      [] -> :ok
      errors -> {:error, Enum.reverse(errors)}
    end
  end

  defp do_validate(:captures, row) do
    []
    |> require_uuid(row, "capture_id")
    |> require_string(row, "image_path")
    |> require_enum(row, "source_tier", ~w(A B C D E))
    |> require_enum(row, "source_kind", ~w(reference real_capture synthetic hard_negative))
    |> require_nullable_uuid(row, "oracle_card_id")
    |> require_nullable_uuid(row, "print_id")
    |> require_optional_uuid(row, "parent_capture_id")
    |> require_nullable_string(row, "set_code")
    |> require_nullable_date(row, "released_at")
    |> require_optional_enum(row, "frame_family", @frame_families)
    |> require_optional_boolean(row, "canonical_card_frame")
    |> require_nullable_string(row, "collector_number")
    |> require_nullable_string(row, "art_variant_key")
    |> require_nullable_string(row, "capture_device")
    |> require_enum(row, "capture_context", ~w(desk playmat sleeved unsleeved unknown))
    |> require_enum(row, "consent_scope", ~w(operator_curated synthetic unknown))
    |> require_iso8601(row, "created_at")
  end

  defp do_validate(:annotations, row) do
    scene_row? =
      Enum.any?(~w(scene_id frame_index track_id detection_group_id), &Map.has_key?(row, &1))

    []
    |> require_uuid(row, "capture_id")
    |> maybe_require_geometry(row, scene_row?)
    |> require_enum(row, "orientation", ~w(upright rotated_90 rotated_180 rotated_270))
    |> require_boolean(row, "occluded")
    |> require_enum(row, "glare_bucket", ~w(none light moderate heavy))
    |> require_enum(row, "blur_bucket", ~w(sharp soft blurred))
    |> require_enum(row, "crop_bucket", ~w(full tight partial))
    |> require_nullable_string(row, "segmentation_mask_path")
    |> require_string(row, "annotator")
    |> require_enum(row, "qa_status", ~w(draft reviewed approved))
    |> require_string(row, "raw_layout")
    |> require_enum(row, "layout_family", @supported_layout_families)
    |> require_optional_string(row, "reviewer")
    |> maybe_require_ocr_regions(row, scene_row?)
    |> maybe_require_scene_fields(row, scene_row?)
  end

  defp do_validate(:derived_labels, row) do
    []
    |> require_uuid(row, "capture_id")
    |> require_nullable_uuid(row, "oracle_card_id")
    |> require_nullable_uuid(row, "print_id")
    |> require_color_identity(row, "color_identity")
    |> require_top_level_types(row, "top_level_types")
    |> require_optional_string(row, "raw_layout")
    |> require_string(row, "layout")
    |> require_enum(row, "layout_family", @supported_layout_families)
    |> require_nullable_date(row, "released_at")
    |> require_optional_enum(row, "frame_family", @frame_families)
    |> require_positive_integer(row, "face_count")
    |> require_string(row, "title_text")
    |> require_nullable_string(row, "mana_cost_text")
    |> require_string(row, "type_line_text")
    |> require_string_list(row, "text_box_fingerprint")
    |> require_nullable_string(row, "collector_number_text")
    |> require_nullable_string(row, "set_code_text")
    |> require_enum(row, "negative_class", ~w(none non_card wrong_card unknown_card))
  end

  defp do_validate(:splits, row) do
    []
    |> require_uuid(row, "capture_id")
    |> require_enum(
      row,
      "benchmark_suite",
      ~w(
        oracle_seen_print
        oracle_unseen_art
        oracle_unseen_print
        oracle_unseen_set
        hard_negative
        scene_video_multicard
      )
    )
    |> require_enum(row, "partition", ~w(train val test))
    |> require_string(row, "stratification_key")
  end

  defp do_validate(:oracle_index, row) do
    []
    |> require_uuid(row, "oracle_card_id")
    |> require_uuid(row, "prototype_id")
    |> require_string(row, "embedding_path")
    |> require_uuid_list(row, "source_capture_ids", min: 1)
    |> require_string(row, "layout")
    |> require_color_identity(row, "color_identity")
    |> require_top_level_types(row, "top_level_types")
  end

  defp maybe_require_geometry(errors, row, false) do
    errors
    |> require_bbox(row, "card_bbox_xyxy")
    |> require_polygon(row, "card_corners_xy")
  end

  defp maybe_require_geometry(errors, row, true) do
    bbox_valid? = matches_bbox?(Map.get(row, "card_bbox_xyxy"))
    polygon_valid? = matches_polygon?(Map.get(row, "card_corners_xy"))

    if bbox_valid? or polygon_valid? do
      errors
      |> maybe_add_error(
        Map.has_key?(row, "card_bbox_xyxy") and not bbox_valid?,
        "card_bbox_xyxy must be a four-number bounding box when present"
      )
      |> maybe_add_error(
        Map.has_key?(row, "card_corners_xy") and not polygon_valid?,
        "card_corners_xy must be a four-point polygon when present"
      )
    else
      ["scene/video rows must include a bounding box or four corners" | errors]
    end
  end

  defp maybe_require_ocr_regions(errors, row, false) do
    case Map.fetch(row, "ocr_regions") do
      {:ok, value} when is_map(value) ->
        Enum.reduce(@ocr_regions, errors, fn key, acc ->
          require_polygon(acc, value, key)
        end)

      _ ->
        ["ocr_regions must contain the required OCR polygons" | errors]
    end
  end

  defp maybe_require_ocr_regions(errors, row, true) do
    case Map.fetch(row, "ocr_regions") do
      :error ->
        errors

      {:ok, nil} ->
        errors

      {:ok, value} when is_map(value) ->
        Enum.reduce(@ocr_regions, errors, &maybe_require_optional_region(&2, value, &1))

      _ ->
        ["ocr_regions must be a map when present" | errors]
    end
  end

  defp maybe_require_scene_fields(errors, _row, false), do: errors

  defp maybe_require_scene_fields(errors, row, true) do
    errors
    |> require_uuid(row, "scene_id")
    |> require_non_negative_integer(row, "frame_index")
    |> require_string(row, "track_id")
    |> require_uuid(row, "detection_group_id")
  end

  defp require_uuid(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, value} ->
        if valid_uuid?(value), do: errors, else: ["#{key} must be a UUID" | errors]

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_nullable_uuid(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, nil} ->
        errors

      {:ok, value} ->
        if(valid_uuid?(value), do: errors, else: ["#{key} must be a UUID or null" | errors])

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_optional_uuid(errors, row, key) do
    case Map.fetch(row, key) do
      :error ->
        errors

      {:ok, nil} ->
        errors

      {:ok, value} ->
        if(valid_uuid?(value),
          do: errors,
          else: ["#{key} must be a UUID or null when present" | errors]
        )
    end
  end

  defp require_string(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, value} when is_binary(value) ->
        if String.trim(value) == "" do
          ["#{key} must be a non-empty string" | errors]
        else
          errors
        end

      {:ok, _value} ->
        ["#{key} must be a non-empty string" | errors]

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_nullable_string(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, nil} -> errors
      {:ok, value} when is_binary(value) -> errors
      {:ok, _value} -> ["#{key} must be a string or null" | errors]
      :error -> ["#{key} is required" | errors]
    end
  end

  defp require_optional_string(errors, row, key) do
    case Map.fetch(row, key) do
      :error -> errors
      {:ok, nil} -> errors
      {:ok, value} when is_binary(value) -> errors
      {:ok, _value} -> ["#{key} must be a string when present" | errors]
    end
  end

  defp require_nullable_date(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, nil} ->
        errors

      {:ok, value} when is_binary(value) ->
        case Date.from_iso8601(value) do
          {:ok, _date} -> errors
          {:error, _reason} -> ["#{key} must be an ISO-8601 date or null" | errors]
        end

      {:ok, _value} ->
        ["#{key} must be an ISO-8601 date or null" | errors]

      :error ->
        errors
    end
  end

  defp require_optional_enum(errors, row, key, allowed_values) do
    case Map.fetch(row, key) do
      :error ->
        errors

      {:ok, nil} ->
        errors

      {:ok, value} when is_binary(value) ->
        if value in allowed_values do
          errors
        else
          ["#{key} must be one of #{Enum.join(allowed_values, ", ")} when present" | errors]
        end

      {:ok, _value} ->
        ["#{key} must be one of #{Enum.join(allowed_values, ", ")} when present" | errors]
    end
  end

  defp require_enum(errors, row, key, allowed) do
    case Map.fetch(row, key) do
      {:ok, value} ->
        if value in allowed do
          errors
        else
          ["#{key} must be one of #{Enum.join(allowed, ", ")}" | errors]
        end

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_boolean(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, value} when is_boolean(value) -> errors
      {:ok, _value} -> ["#{key} must be a boolean" | errors]
      :error -> ["#{key} is required" | errors]
    end
  end

  defp require_optional_boolean(errors, row, key) do
    case Map.fetch(row, key) do
      :error -> errors
      {:ok, nil} -> errors
      {:ok, value} when is_boolean(value) -> errors
      {:ok, _value} -> ["#{key} must be a boolean when present" | errors]
    end
  end

  defp require_bbox(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, value} ->
        if matches_bbox?(value) do
          errors
        else
          ["#{key} must be a four-number bounding box" | errors]
        end

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_polygon(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, value} ->
        if matches_polygon?(value) do
          errors
        else
          ["#{key} must be a four-point polygon" | errors]
        end

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_iso8601(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, value} when is_binary(value) ->
        case DateTime.from_iso8601(value) do
          {:ok, _datetime, _offset} -> errors
          _ -> ["#{key} must be an ISO-8601 timestamp" | errors]
        end

      {:ok, _value} ->
        ["#{key} must be an ISO-8601 timestamp" | errors]

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_color_identity(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, values} when is_list(values) ->
        cond do
          Enum.any?(values, &(!is_binary(&1) or &1 not in @color_symbols)) ->
            ["#{key} must contain only W, U, B, R, or G" | errors]

          values != Enum.uniq(values) ->
            ["#{key} must not contain duplicate color symbols" | errors]

          true ->
            errors
        end

      {:ok, _value} ->
        ["#{key} must be a list of color symbols" | errors]

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_top_level_types(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, values} when is_list(values) ->
        cond do
          Enum.any?(values, &(!is_binary(&1) or &1 not in @top_level_type_allowlist)) ->
            ["#{key} must contain only normalized top-level MTG card types" | errors]

          values != Enum.uniq(values) ->
            ["#{key} must not contain duplicate type entries" | errors]

          true ->
            errors
        end

      {:ok, _value} ->
        ["#{key} must be a list of normalized top-level types" | errors]

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_string_list(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, values} when is_list(values) ->
        if Enum.all?(values, &is_binary/1) do
          errors
        else
          ["#{key} must be a list of strings" | errors]
        end

      {:ok, _value} ->
        ["#{key} must be a list of strings" | errors]

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_uuid_list(errors, row, key, opts) do
    min = Keyword.get(opts, :min, 0)

    case Map.fetch(row, key) do
      {:ok, values} when is_list(values) ->
        cond do
          length(values) < min ->
            ["#{key} must contain at least #{min} UUID values" | errors]

          Enum.any?(values, &(not valid_uuid?(&1))) ->
            ["#{key} must contain only UUID values" | errors]

          true ->
            errors
        end

      {:ok, _value} ->
        ["#{key} must be a list of UUID values" | errors]

      :error ->
        ["#{key} is required" | errors]
    end
  end

  defp require_positive_integer(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, value} when is_integer(value) and value > 0 -> errors
      {:ok, _value} -> ["#{key} must be a positive integer" | errors]
      :error -> ["#{key} is required" | errors]
    end
  end

  defp require_non_negative_integer(errors, row, key) do
    case Map.fetch(row, key) do
      {:ok, value} when is_integer(value) and value >= 0 -> errors
      {:ok, _value} -> ["#{key} must be a non-negative integer" | errors]
      :error -> ["#{key} is required" | errors]
    end
  end

  defp maybe_add_error(errors, true, message), do: [message | errors]
  defp maybe_add_error(errors, false, _message), do: errors

  defp maybe_require_optional_region(errors, region_map, key) do
    if Map.has_key?(region_map, key), do: require_polygon(errors, region_map, key), else: errors
  end

  defp matches_bbox?([x1, y1, x2, y2]) do
    valid_number?(x1) and valid_number?(y1) and valid_number?(x2) and valid_number?(y2)
  end

  defp matches_bbox?(_value), do: false

  defp matches_polygon?(points) when is_list(points) and length(points) == 4 do
    Enum.all?(points, &valid_point?/1)
  end

  defp matches_polygon?(_value), do: false

  defp valid_uuid?(value) when is_binary(value) do
    match?({:ok, _uuid}, Ecto.UUID.cast(value))
  end

  defp valid_uuid?(_value), do: false
  defp valid_number?(value), do: is_integer(value) or is_float(value)
  defp valid_point?([x, y]), do: valid_number?(x) and valid_number?(y)
  defp valid_point?(_value), do: false

  defp normalize_schema!(schema_name) when schema_name in @schema_names, do: schema_name

  defp normalize_schema!(schema_name) when is_binary(schema_name),
    do: schema_name |> String.to_existing_atom() |> normalize_schema!()
end
