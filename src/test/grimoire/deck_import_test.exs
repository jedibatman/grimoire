defmodule Grimoire.Decks.ImportTest do
  use Grimoire.DataCase, async: true

  alias Grimoire.Decks.Import
  alias Grimoire.Decks.Import.{ParsedLine, ParsedText}

  describe "parse_text/2" do
    test "parses broad line-oriented deck lists with headers and print hints" do
      text = """
      Commander
      1 Niv-Mizzet, Parun (GRN) 192

      Deck
      4x Lightning Bolt
      2 Counterspell [2X2] 50
      - 1 Sol Ring *F* [Ramp]
      3 Fire // Ice

      Sideboard
      1 Pyroblast

      Companion
      1 Jegantha, the Wellspring

      Maybeboard
      1 Rhystic Study ^Draw,#457b9d^
      """

      assert %ParsedText{valid?: true, rows: rows, issues: []} = Import.parse_text(text)

      assert [
               %ParsedLine{
                 section: :commander,
                 role: "commander",
                 quantity: 1,
                 name: "Niv-Mizzet, Parun",
                 set_code: "GRN",
                 collector_number: "192"
               },
               %ParsedLine{
                 section: :mainboard,
                 quantity: 4,
                 name: "Lightning Bolt",
                 set_code: nil,
                 collector_number: nil
               },
               %ParsedLine{
                 section: :mainboard,
                 quantity: 2,
                 name: "Counterspell",
                 set_code: "2X2",
                 collector_number: "50"
               },
               %ParsedLine{
                 section: :mainboard,
                 quantity: 1,
                 name: "Sol Ring",
                 set_code: nil,
                 collector_number: nil
               },
               %ParsedLine{section: :mainboard, quantity: 3, name: "Fire // Ice"},
               %ParsedLine{section: :sideboard, quantity: 1, name: "Pyroblast"},
               %ParsedLine{
                 section: :sideboard,
                 quantity: 1,
                 name: "Jegantha, the Wellspring",
                 warnings: [:companion_as_sideboard]
               },
               %ParsedLine{section: :maybeboard, quantity: 1, name: "Rhystic Study"}
             ] = rows
    end

    test "parses ManaBox slash-section exports with commander and foil adornments" do
      text = """
      // COMMANDER
      1 Kilo, Apogee Mind (EOC) 3 *F*

      1 Sol Ring (EOC) 57
      """

      assert %ParsedText{valid?: true, rows: rows, issues: []} = Import.parse_text(text)

      assert [
               %ParsedLine{
                 section: :commander,
                 role: "commander",
                 quantity: 1,
                 name: "Kilo, Apogee Mind",
                 set_code: "EOC",
                 collector_number: "3"
               },
               %ParsedLine{
                 section: :mainboard,
                 quantity: 1,
                 name: "Sol Ring",
                 set_code: "EOC",
                 collector_number: "57"
               }
             ] = rows
    end

    test "keeps comments, metadata, and ignored sections out of parsed rows" do
      text = """
      Name: Exported Deck
      # comment
      Tokens
      1 Treasure Token
      Deck
      1 Island
      """

      assert %ParsedText{valid?: true, rows: [row], ignored_lines: ignored_lines} =
               Import.parse_text(text)

      assert row.name == "Island"

      assert Enum.map(ignored_lines, & &1.reason) == [
               :metadata,
               :comment,
               :ignored_section,
               :ignored_section,
               :section_header
             ]
    end

    test "surfaces invalid lines without mutating them into card names" do
      assert %ParsedText{valid?: false, rows: [], issues: [issue]} =
               Import.parse_text("Lightning Bolt")

      assert issue.code == :invalid_line
      assert issue.line_number == 1
    end

    test "rejects CSV and structured MTGO dek inputs explicitly" do
      assert %ParsedText{valid?: false, issues: [csv_issue]} =
               Import.parse_text("Quantity,Name\n4,Lightning Bolt\n")

      assert csv_issue.code == :unsupported_format
      assert csv_issue.message =~ "CSV"

      assert %ParsedText{valid?: false, issues: [dek_issue]} =
               Import.parse_text(~s(<Deck><Cards CatID="1" Quantity="4" /></Deck>))

      assert dek_issue.code == :unsupported_format
      assert dek_issue.message =~ ".dek"
    end

    test "rejects invalid UTF-8 and over-limit input" do
      invalid_utf8 = <<255, 254, 253>>

      assert %ParsedText{valid?: false, issues: [encoding_issue]} =
               Import.parse_text(invalid_utf8)

      assert encoding_issue.code == :invalid_encoding

      assert %ParsedText{valid?: false, issues: [size_issue]} =
               Import.parse_text(String.duplicate("1 Island\n", 20), max_bytes: 12)

      assert size_issue.code == :input_too_large
    end
  end
end
