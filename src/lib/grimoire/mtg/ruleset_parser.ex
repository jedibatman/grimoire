defmodule Grimoire.Mtg.RulesetParser do
  @moduledoc """
  Structural parser for Magic Comprehensive Rules sources.

  The parser extracts rule numbering, hierarchy, top-level headings, and line
  digests. It intentionally does not return or persist verbatim rule bodies.
  """

  @version "structural-v1"
  @rule_line_regex ~r/^(?<number>\d+(?:\.\d+)*(?:[a-z])?)\.?\s+(?<body>.+)$/

  @doc """
  Returns the parser version included in ruleset provenance records.
  """
  def version, do: @version

  @doc """
  Parses source text into structural rule entries.
  """
  def parse(text) when is_binary(text) do
    entries =
      text
      |> String.split(~r/\R/u)
      |> Enum.with_index()
      |> Enum.reduce([], &parse_line/2)
      |> Enum.reverse()

    case entries do
      [] -> {:error, :no_rule_entries}
      entries -> {:ok, entries}
    end
  end

  defp parse_line({line, index}, entries) do
    line = String.trim(line)

    case Regex.named_captures(@rule_line_regex, line) do
      %{"number" => number, "body" => body} ->
        [
          %{
            number: number,
            parent_number: parent_number(number),
            title: title(number, body),
            depth: depth(number),
            order_index: index,
            entry_digest: sha256(line)
          }
          | entries
        ]

      _ ->
        entries
    end
  end

  defp title(number, body) do
    if Regex.match?(~r/^\d+$/u, number) do
      body
      |> String.trim()
      |> String.trim_trailing(".")
      |> normalize_optional_text()
    end
  end

  defp parent_number(number) do
    cond do
      Regex.match?(~r/^\d+$/u, number) ->
        nil

      Regex.match?(~r/[a-z]$/u, number) ->
        String.replace(number, ~r/[a-z]$/u, "")

      true ->
        number
        |> String.split(".")
        |> Enum.drop(-1)
        |> Enum.join(".")
        |> normalize_optional_text()
    end
  end

  defp depth(number) do
    if Regex.match?(~r/[a-z]$/u, number) do
      length(String.split(number, ".")) + 1
    else
      length(String.split(number, "."))
    end
  end

  defp normalize_optional_text(nil), do: nil
  defp normalize_optional_text(""), do: nil
  defp normalize_optional_text(value), do: value

  defp sha256(value) do
    :crypto.hash(:sha256, value)
    |> Base.encode16(case: :lower)
  end
end
