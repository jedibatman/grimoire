defmodule Grimoire.RecognitionMLMetadataLookupTest do
  use ExUnit.Case, async: true

  alias Grimoire.Recognition.ML.MetadataLookup

  test "lookup prefers the intended oracle when title OCR is close but imperfect" do
    extracted = %{
      title_text_normalized: "crave pact",
      type_line_text_normalized: "enchantment",
      mana_cost_text_normalized: "{1}{B}{B}{B}",
      collector_number_text: "144"
    }

    labels = [
      %{
        "oracle_card_id" => "grave-pact",
        "print_id" => "print-1",
        "layout_family" => "single_face_physical",
        "layout" => "normal",
        "negative_class" => "none",
        "title_text" => "Grave Pact",
        "type_line_text" => "Enchantment",
        "mana_cost_text" => "{1}{B}{B}{B}",
        "collector_number_text" => "144"
      },
      %{
        "oracle_card_id" => "grave-peril",
        "print_id" => "print-2",
        "layout_family" => "single_face_physical",
        "layout" => "normal",
        "negative_class" => "none",
        "title_text" => "Grave Peril",
        "type_line_text" => "Enchantment",
        "mana_cost_text" => "{2}{B}",
        "collector_number_text" => "68"
      }
    ]

    [best | _rest] = MetadataLookup.lookup(extracted, labels)

    assert best.oracle_card_id == "grave-pact"
    assert best.title_similarity > 0.8
  end

  test "parse_collector_strip extracts collector number and lowercased set code" do
    parsed = MetadataLookup.parse_collector_strip("Magic 2011 * 10E #146")

    assert parsed.collector_number_text == "146"
    assert parsed.set_code_text == "10e"
  end
end
