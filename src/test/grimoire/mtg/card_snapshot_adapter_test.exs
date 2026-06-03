defmodule Grimoire.Mtg.CardSnapshotAdapterTest do
  use Grimoire.DataCase

  import Grimoire.CatalogFixtures

  alias Grimoire.Mtg.CardSnapshotAdapter
  alias Grimoire.Mtg.Rules.CapabilityBundle

  test "from_oracle_card/1 builds supported basic land snapshots" do
    island =
      catalog_oracle_card_fixture(%{
        name: "Island",
        payload: %{
          "name" => "Island",
          "type_line" => "Basic Land — Island",
          "cmc" => 0,
          "color_identity" => []
        }
      })

    snapshot = CardSnapshotAdapter.from_oracle_card(island)
    bundle = CapabilityBundle.build([snapshot], version: "test-v1")
    capability = Map.fetch!(bundle.cards_by_oracle_id, island.id)

    assert snapshot.oracle_card_id == island.id
    assert snapshot.type_line == "Basic Land — Island"
    assert snapshot.supertypes == ["Basic"]
    assert snapshot.card_types == ["Land"]
    assert snapshot.subtypes == ["Island"]
    assert snapshot.basic_land?
    assert snapshot.land?
    assert snapshot.produced_mana_colors == ["U"]
    assert snapshot.support_status == :supported
    assert snapshot.unsupported_reasons == []

    assert capability.support_status == :supported

    assert [%{type: :mana_ability, timing: :mana, produces: [%{color: "U", amount: 1}]}] =
             capability.abilities

    assert bundle.unsupported_card_ids == []
  end

  test "from_oracle_card/1 marks legendary creatures as commander eligible but unsupported" do
    dragon =
      catalog_oracle_card_fixture(%{
        name: "Niv-Mizzet, Parun",
        payload: %{
          "name" => "Niv-Mizzet, Parun",
          "mana_cost" => "{U}{U}{U}{R}{R}{R}",
          "cmc" => 6,
          "type_line" => "Legendary Creature — Dragon Wizard",
          "oracle_text" => "Flying",
          "keywords" => ["Flying"],
          "color_identity" => ["U", "R"],
          "power" => "5",
          "toughness" => "5",
          "legalities" => %{"commander" => "legal"}
        }
      })

    snapshot = CardSnapshotAdapter.from_oracle_card(dragon)
    bundle = CapabilityBundle.build([snapshot], version: "test-v1")
    capability = Map.fetch!(bundle.cards_by_oracle_id, dragon.id)

    assert snapshot.legendary?
    assert snapshot.creature?
    assert snapshot.commander_eligible?
    assert snapshot.color_identity == ["U", "R"]
    assert snapshot.mana_value == 6
    assert snapshot.mana_costs == ["{U}{U}{U}{R}{R}{R}"]
    assert snapshot.oracle_text == "Flying"

    assert snapshot.face_oracle_texts == [
             %{index: 0, name: "Niv-Mizzet, Parun", oracle_text: "Flying"}
           ]

    assert snapshot.power == "5"
    assert snapshot.toughness == "5"
    assert snapshot.legalities["commander"] == "legal"
    assert snapshot.support_status == :unsupported
    assert :capability_not_authored in snapshot.unsupported_reasons

    assert capability.support_status == :unsupported
    assert dragon.id in bundle.unsupported_card_ids
  end

  test "from_oracle_card/1 preserves normalized per-face Oracle text" do
    modal_card =
      catalog_oracle_card_fixture(%{
        name: "Defacing Duskmage // Vandal's Edit",
        face_names: ["Defacing Duskmage", "Vandal's Edit"],
        payload: %{
          "name" => "Defacing Duskmage // Vandal's Edit",
          "layout" => "modal_dfc",
          "cmc" => 4,
          "color_identity" => ["B"],
          "legalities" => %{"commander" => "legal"},
          "card_faces" => [
            %{
              "name" => "Defacing Duskmage",
              "mana_cost" => "{3}{B}",
              "type_line" => "Creature — Human Warlock",
              "oracle_text" =>
                "Menace\n\nWhen this creature enters, target opponent loses 2 life."
            },
            %{
              "name" => "Vandal's Edit",
              "mana_cost" => "{1}{B}",
              "type_line" => "Sorcery",
              "oracle_text" => "\r\nDestroy target enchantment.\r\n"
            }
          ]
        }
      })

    snapshot = CardSnapshotAdapter.from_oracle_card(modal_card)

    assert snapshot.layout == "modal_dfc"
    assert snapshot.face_names == ["Defacing Duskmage", "Vandal's Edit"]
    assert snapshot.mana_costs == ["{3}{B}", "{1}{B}"]

    assert snapshot.face_oracle_texts == [
             %{
               index: 0,
               name: "Defacing Duskmage",
               oracle_text: "Menace\n\nWhen this creature enters, target opponent loses 2 life."
             },
             %{index: 1, name: "Vandal's Edit", oracle_text: "Destroy target enchantment."}
           ]

    assert snapshot.oracle_text ==
             "Menace\n\nWhen this creature enters, target opponent loses 2 life.\n\n//\n\nDestroy target enchantment."
  end

  test "from_oracle_card/1 keeps missing type lines explicit" do
    mystery =
      catalog_oracle_card_fixture(%{
        name: "Unknown Relic",
        payload: %{
          "name" => "Unknown Relic",
          "cmc" => nil,
          "color_identity" => ["G"]
        }
      })

    snapshot = CardSnapshotAdapter.from_oracle_card(mystery)

    assert snapshot.type_line == nil
    assert snapshot.card_types == []
    assert snapshot.support_status == :unsupported
    assert snapshot.unsupported_reasons == [:missing_type_line]
  end

  test "capability bundles keep unknown basic-land mana explicit" do
    lair =
      catalog_oracle_card_fixture(%{
        name: "Lair",
        payload: %{
          "name" => "Lair",
          "type_line" => "Basic Land — Lair",
          "cmc" => 0,
          "color_identity" => []
        }
      })

    snapshot = CardSnapshotAdapter.from_oracle_card(lair)
    bundle = CapabilityBundle.build([snapshot], version: "test-v1")
    capability = Map.fetch!(bundle.cards_by_oracle_id, lair.id)

    assert snapshot.basic_land?
    assert snapshot.produced_mana_colors == []
    assert snapshot.support_status == :unsupported
    assert snapshot.unsupported_reasons == [:basic_land_mana_unknown]
    assert capability.support_status == :unsupported
    assert :basic_land_mana_unknown in capability.unsupported_reasons
    assert lair.id in bundle.unsupported_card_ids
  end
end
