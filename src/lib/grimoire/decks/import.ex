defmodule Grimoire.Decks.Import do
  @moduledoc """
  Parser and immutable preview structs for deck-list import workflows.

  The parser targets the common line-oriented text deck-list shape used by
  popular MTG deck-building tools. It does not mutate persisted decks.
  """

  @max_bytes 128_000
  @max_lines 1_000
  @supported_extensions ~w(.txt .dec .deck .list)
  @supported_modes [:merge_add, :replace_touched_sections, :replace_all]
  @entry_sections [:mainboard, :sideboard, :maybeboard]
  @commander_sections [:commander]

  defmodule Issue do
    @moduledoc """
    A parser, resolver, preview, or apply issue attached to an import preview.
    """

    @enforce_keys [:severity, :code, :message]
    defstruct [:severity, :code, :message, :line_number, :raw_line, details: %{}]
  end

  defmodule ParsedLine do
    @moduledoc """
    A single parsed import line before catalog resolution.
    """

    @enforce_keys [:line_number, :raw_line, :section, :quantity, :name]
    defstruct [
      :line_number,
      :raw_line,
      :section,
      :quantity,
      :name,
      :set_code,
      :collector_number,
      role: nil,
      warnings: []
    ]
  end

  defmodule ParsedText do
    @moduledoc """
    The non-mutating result of parsing a text deck-list.
    """

    defstruct source_text: "",
              source_hash: nil,
              rows: [],
              issues: [],
              ignored_lines: [],
              touched_sections: MapSet.new(),
              valid?: false
  end

  defmodule ResolvedLine do
    @moduledoc """
    A parsed import line after catalog resolution.
    """

    @enforce_keys [:line_number, :raw_line, :section, :quantity, :name, :status]
    defstruct [
      :line_number,
      :raw_line,
      :section,
      :quantity,
      :name,
      :set_code,
      :collector_number,
      :role,
      :status,
      :oracle_card,
      :catalog_print,
      warnings: [],
      candidates: [],
      message: nil
    ]
  end

  defmodule MutationSummary do
    @moduledoc """
    Counts shown before and after applying an import preview.
    """

    defstruct entries_to_insert: 0,
              entries_to_update: 0,
              entries_to_delete: 0,
              commanders_to_insert: 0,
              commanders_to_delete: 0,
              touched_sections: MapSet.new()
  end

  defmodule Preview do
    @moduledoc """
    A resolved, non-mutating import preview.
    """

    defstruct mode: :merge_add,
              source_text: "",
              source_hash: nil,
              deck_fingerprint: nil,
              rows: [],
              issues: [],
              mutation_summary: %MutationSummary{},
              complete?: false,
              apply_token: nil
  end

  @doc """
  Returns the accepted upload extensions for deck import files.
  """
  def supported_upload_extensions, do: @supported_extensions

  @doc """
  Returns the maximum accepted import upload size in bytes.
  """
  def max_upload_bytes, do: @max_bytes

  @doc """
  Parses pasted or uploaded text into line-oriented deck import rows.
  """
  def parse_text(text, opts \\ []) when is_binary(text) do
    source_text = normalize_newlines(text)
    source_hash = sha256(source_text)

    cond do
      byte_size(text) > Keyword.get(opts, :max_bytes, @max_bytes) ->
        parse_error(source_text, source_hash, :input_too_large, "Deck import text is too large.")

      not String.valid?(text) ->
        parse_error(
          source_text,
          source_hash,
          :invalid_encoding,
          "Deck import text must be UTF-8."
        )

      csv_like?(source_text) ->
        parse_error(
          source_text,
          source_hash,
          :unsupported_format,
          "CSV deck imports are not supported in this import flow."
        )

      structured_dek_like?(source_text) ->
        parse_error(
          source_text,
          source_hash,
          :unsupported_format,
          "MTGO .dek deck imports are not supported in this import flow."
        )

      true ->
        parse_lines(source_text, source_hash, opts)
    end
  end

  @doc """
  Normalizes an import mode from atoms or strings.
  """
  def normalize_mode(mode) when mode in @supported_modes, do: mode

  def normalize_mode(mode) when is_binary(mode) do
    mode
    |> String.trim()
    |> String.downcase()
    |> case do
      "merge_add" -> :merge_add
      "merge" -> :merge_add
      "replace_touched_sections" -> :replace_touched_sections
      "replace-touched-sections" -> :replace_touched_sections
      "replace_all" -> :replace_all
      "replace-all" -> :replace_all
      _ -> :merge_add
    end
  end

  def normalize_mode(_mode), do: :merge_add

  @doc """
  Returns true when the parsed section is stored in `deck_entries`.
  """
  def entry_section?(section), do: section in @entry_sections

  @doc """
  Returns true when the parsed section is stored in `deck_commanders`.
  """
  def commander_section?(section), do: section in @commander_sections

  @doc """
  Builds a stable source hash for preview/apply comparisons.
  """
  def sha256(value) when is_binary(value) do
    :crypto.hash(:sha256, value) |> Base.encode16(case: :lower)
  end

  defp parse_error(source_text, source_hash, code, message) do
    %ParsedText{
      source_text: source_text,
      source_hash: source_hash,
      issues: [issue(:error, code, message)],
      valid?: false
    }
  end

  defp parse_lines(source_text, source_hash, opts) do
    max_lines = Keyword.get(opts, :max_lines, @max_lines)
    lines = String.split(source_text, "\n", trim: false)

    {lines, line_limit_issue} =
      if length(lines) > max_lines do
        {Enum.take(lines, max_lines),
         issue(:error, :too_many_lines, "Deck import is limited to #{max_lines} lines.")}
      else
        {lines, nil}
      end

    {rows, ignored, issues, _section} =
      lines
      |> Enum.with_index(1)
      |> Enum.reduce({[], [], Enum.reject([line_limit_issue], &is_nil/1), :mainboard}, fn
        {raw_line, line_number}, {rows, ignored, issues, section} ->
          parse_line(raw_line, line_number, section, rows, ignored, issues)
      end)

    rows = Enum.reverse(rows)
    issues = Enum.reverse(issues)
    ignored = Enum.reverse(ignored)

    %ParsedText{
      source_text: source_text,
      source_hash: source_hash,
      rows: rows,
      issues: issues,
      ignored_lines: ignored,
      touched_sections: touched_sections(rows),
      valid?: rows != [] and not Enum.any?(issues, &(&1.severity == :error))
    }
  end

  defp parse_line(raw_line, line_number, section, rows, ignored, issues) do
    trimmed = raw_line |> strip_bom() |> String.trim()

    case line_action(trimmed, section) do
      :blank ->
        {rows, ignored, issues, section_after_blank(section)}

      {:ignore, reason, next_section} ->
        {rows, [%{line_number: line_number, raw_line: raw_line, reason: reason} | ignored],
         issues, next_section}

      :card ->
        case parse_card_line(trimmed, raw_line, line_number, section) do
          {:ok, %ParsedLine{} = parsed_line} ->
            {[parsed_line | rows], ignored, issues, section}

          {:error, %Issue{} = issue} ->
            {rows, ignored, [issue | issues], section}
        end
    end
  end

  defp line_action("", _section), do: :blank

  defp line_action(trimmed, section) do
    cond do
      next_section = section_header(trimmed) -> {:ignore, :section_header, next_section}
      ignored_section_header?(trimmed) -> {:ignore, :ignored_section, :ignored}
      comment_line?(trimmed) -> {:ignore, :comment, section}
      metadata_line?(trimmed) -> {:ignore, :metadata, section}
      section == :ignored -> {:ignore, :ignored_section, section}
      true -> :card
    end
  end

  defp parse_card_line(trimmed, raw_line, line_number, section) do
    normalized = strip_line_adornments(trimmed)

    with [_, quantity_text, rest] <-
           Regex.run(~r/^\s*(?:[-*]\s*)?(\d+)\s*x?\s+(.+?)\s*$/i, normalized),
         {quantity, ""} when quantity > 0 <- Integer.parse(quantity_text),
         {:ok, name, set_code, collector_number, warnings} <- parse_card_rest(rest) do
      storage_section = storage_section(section)

      {:ok,
       %ParsedLine{
         line_number: line_number,
         raw_line: raw_line,
         section: storage_section,
         quantity: quantity,
         name: name,
         set_code: set_code,
         collector_number: collector_number,
         role: role_for_section(storage_section),
         warnings: warnings ++ section_warnings(section)
       }}
    else
      _ ->
        {:error,
         issue(:error, :invalid_line, "Line must look like '<quantity> <card name>'.",
           line_number: line_number,
           raw_line: raw_line
         )}
    end
  end

  defp parse_card_rest(rest) do
    rest =
      rest
      |> strip_inline_adornments()
      |> String.trim()

    {rest, set_code, collector_number} = extract_set_and_collector(rest)

    name =
      rest
      |> strip_trailing_category()
      |> String.trim()

    if name == "" do
      :error
    else
      warnings =
        if set_code && is_nil(collector_number) do
          [:set_without_collector]
        else
          []
        end

      {:ok, name, set_code, collector_number, warnings}
    end
  end

  defp extract_set_and_collector(rest) do
    cond do
      captures =
          Regex.named_captures(
            ~r/^(?<name>.+?)\s+\((?<set>[A-Za-z0-9]+)\)\s*(?<collector>[A-Za-z0-9★☆\-]+)?\s*$/u,
            rest
          ) ->
        {captures["name"], String.upcase(captures["set"]),
         normalize_collector(captures["collector"])}

      captures =
          Regex.named_captures(
            ~r/^(?<name>.+?)\s+\[(?<set>[A-Za-z0-9]{2,6})\]\s+(?<collector>[A-Za-z0-9★☆\-]+)\s*$/u,
            rest
          ) ->
        {captures["name"], String.upcase(captures["set"]),
         normalize_collector(captures["collector"])}

      true ->
        {rest, nil, nil}
    end
  end

  defp normalize_collector(nil), do: nil

  defp normalize_collector(value) do
    value
    |> String.trim()
    |> String.trim_leading("#")
    |> case do
      "" -> nil
      normalized -> normalized
    end
  end

  defp touched_sections(rows) do
    rows
    |> Enum.map(& &1.section)
    |> Enum.reject(&(&1 == :ignored))
    |> MapSet.new()
  end

  defp storage_section(:companion), do: :sideboard
  defp storage_section(section), do: section

  defp section_after_blank(section) when section in [:commander, :companion, :ignored],
    do: :mainboard

  defp section_after_blank(section), do: section

  defp section_warnings(:companion), do: [:companion_as_sideboard]
  defp section_warnings(_section), do: []

  defp role_for_section(:commander), do: "commander"
  defp role_for_section(_section), do: nil

  defp issue(severity, code, message, opts \\ []) do
    %Issue{
      severity: severity,
      code: code,
      message: message,
      line_number: Keyword.get(opts, :line_number),
      raw_line: Keyword.get(opts, :raw_line),
      details: Keyword.get(opts, :details, %{})
    }
  end

  defp strip_bom(<<"\uFEFF", rest::binary>>), do: rest
  defp strip_bom(value), do: value

  defp normalize_newlines(text) do
    text
    |> String.replace("\r\n", "\n")
    |> String.replace("\r", "\n")
  end

  defp comment_line?(line), do: String.starts_with?(line, ["#", "//", ";"])

  defp metadata_line?(line) do
    Regex.match?(~r/^(name|format|author|about|description|companion)\s*:/i, line)
  end

  defp section_header(line) do
    normalized = header_key(line)

    cond do
      normalized in ["deck", "main", "main deck", "maindeck", "mainboard"] -> :mainboard
      normalized in ["sideboard", "side board", "sb"] -> :sideboard
      normalized in ["maybeboard", "maybe", "considering"] -> :maybeboard
      normalized in ["commander", "commanders"] -> :commander
      normalized == "companion" -> :companion
      true -> nil
    end
  end

  defp ignored_section_header?(line) do
    header_key(line) in ["tokens", "token", "attractions", "stickers", "planes", "schemes"]
  end

  defp header_key(line) do
    line
    |> String.trim()
    |> String.replace(~r/^(?:\/\/|#|;)\s*/u, "")
    |> String.trim_trailing(":")
    |> String.downcase()
  end

  defp strip_line_adornments(line) do
    line
    |> String.replace(~r/\*F\*/i, "")
    |> String.replace(~r/\^[^^]*\^/u, "")
    |> String.trim()
  end

  defp strip_inline_adornments(line) do
    line
    |> String.replace(~r/\*F\*/i, "")
    |> String.replace(~r/\^[^^]*\^/u, "")
    |> String.trim()
  end

  defp strip_trailing_category(line) do
    Regex.replace(~r/\s+\[[^\]]+\]\s*$/u, line, "")
  end

  defp csv_like?(text) do
    text
    |> first_nonblank_line()
    |> case do
      nil ->
        false

      line ->
        normalized = String.downcase(line)

        String.contains?(line, ",") and
          (String.contains?(normalized, "quantity") or
             String.contains?(normalized, "card") or
             String.contains?(normalized, "name"))
    end
  end

  defp structured_dek_like?(text) do
    normalized = String.downcase(String.slice(text, 0, 2_000) || "")

    String.contains?(normalized, "<deck") or
      String.contains?(normalized, "<cards") or
      String.contains?(normalized, "<?xml")
  end

  defp first_nonblank_line(text) do
    text
    |> String.split("\n", trim: false)
    |> Enum.find(&(String.trim(&1) != ""))
  end
end
