# Phoenix reference side of the deck parser parity check: `migrate-decks-and-import` design
# Decisions 6 and 15 ("Parser parity"), task 2.2.
#
# Run from the repository root (the Mix project root) with the test build:
#
#   MIX_ENV=test mise exec elixir@1.19.5-otp-28 erlang@28.4.2 -- \
#     mix run --no-start scripts/target/deck-parity/reference.exs \
#       --corpus tests/Fixtures/decks/import-corpus --out .tmp/deck-parity/reference.json
#
# It calls only Phoenix's public, pure `Grimoire.Decks.Import.parse_text/1` on the raw bytes of
# every corpus file (dot files such as `.gitattributes` are skipped, as `Path.wildcard/1` skips
# them). It starts nothing and needs no database or Repo.
#
# Output is deterministic: one JSON document with the files in byte order of their
# corpus-relative paths, string keys only, quantities as decimal strings, touched sections
# sorted, and no absolute paths or timestamps. The target side writes the same shape
# (`tests/Grimoire.Server.IntegrationTests/Decks/DeckImportParityRunnerTests.cs`), and
# `compare.mjs` compares the two.
defmodule DeckParity.Reference do
  @moduledoc false

  alias Grimoire.Decks.Import

  def main(argv) do
    {options, _rest, invalid} = OptionParser.parse(argv, strict: [corpus: :string, out: :string])

    corpus = Keyword.get(options, :corpus)
    out = Keyword.get(options, :out)

    if invalid != [] or is_nil(corpus) or is_nil(out) do
      IO.puts(:stderr, "usage: reference.exs --corpus <corpus dir> --out <reference.json>")
      System.halt(64)
    end

    files =
      corpus
      |> Path.join("**/*")
      |> Path.wildcard()
      |> Enum.filter(&File.regular?/1)
      |> Enum.map(&Path.relative_to(&1, corpus))
      |> Enum.sort()

    if files == [] do
      IO.puts(:stderr, "no corpus files under #{corpus}")
      System.halt(1)
    end

    results =
      Enum.map(files, fn file ->
        %{"file" => file, "result" => encode_result(Import.parse_text(File.read!(Path.join(corpus, file))))}
      end)

    File.mkdir_p!(Path.dirname(out))
    File.write!(out, Jason.encode!(%{"files" => results}, pretty: true) <> "\n")
    IO.puts("wrote #{length(results)} parse results")
  end

  defp encode_result(%Import.ParsedText{} = parsed) do
    %{
      "sourceHash" => parsed.source_hash,
      "valid" => parsed.valid?,
      "rows" => Enum.map(parsed.rows, &encode_row/1),
      "issues" => Enum.map(parsed.issues, &encode_issue/1),
      "ignoredLines" => Enum.map(parsed.ignored_lines, &encode_ignored/1),
      "touchedSections" => parsed.touched_sections |> Enum.map(&Atom.to_string/1) |> Enum.sort()
    }
  end

  defp encode_row(%Import.ParsedLine{} = row) do
    %{
      "lineNumber" => row.line_number,
      "rawLine" => row.raw_line,
      "section" => Atom.to_string(row.section),
      "quantity" => Integer.to_string(row.quantity),
      "name" => row.name,
      "setCode" => row.set_code,
      "collectorNumber" => row.collector_number,
      "role" => row.role,
      "warnings" => Enum.map(row.warnings, &Atom.to_string/1)
    }
  end

  defp encode_issue(%Import.Issue{} = issue) do
    %{
      "severity" => Atom.to_string(issue.severity),
      "code" => Atom.to_string(issue.code),
      "message" => issue.message,
      "lineNumber" => issue.line_number,
      "rawLine" => issue.raw_line,
      "details" => Map.new(issue.details, fn {key, value} -> {to_string(key), to_string(value)} end)
    }
  end

  defp encode_ignored(ignored) do
    %{
      "lineNumber" => ignored.line_number,
      "rawLine" => ignored.raw_line,
      "reason" => Atom.to_string(ignored.reason)
    }
  end
end

DeckParity.Reference.main(System.argv())
