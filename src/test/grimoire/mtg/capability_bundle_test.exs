defmodule Grimoire.Mtg.CapabilityBundleTest do
  use ExUnit.Case, async: true

  alias Grimoire.Mtg.Rules.{CapabilityBundle, CatalogCardSnapshot}

  test "build/2 includes exact hand-authored covered initial capabilities when requested" do
    snapshots = [
      snapshot("sol-ring", "Sol Ring"),
      snapshot("bears", "Grizzly Bears", power: "2", toughness: "2"),
      snapshot("divination", "Divination")
    ]

    bundle = CapabilityBundle.build(snapshots, version: "initial-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == []

    assert [%{type: :mana_ability, produces: [%{color: "C", amount: 2}]}] =
             bundle.cards_by_oracle_id["sol-ring"].abilities

    assert [%{type: :creature_characteristics, power: "2", toughness: "2"}] =
             bundle.cards_by_oracle_id["bears"].effects

    assert [%{type: :draw_cards, amount: 2}] = bundle.cards_by_oracle_id["divination"].effects
  end

  test "build/2 keeps target-required authored effects unsupported until target choices exist" do
    snapshots = [
      snapshot("bolt", "Lightning Bolt"),
      snapshot("murder", "Murder"),
      snapshot("counterspell", "Counterspell")
    ]

    bundle = CapabilityBundle.build(snapshots, version: "initial-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == ["bolt", "counterspell", "murder"]

    assert [%{type: :damage, amount: 3}] = bundle.cards_by_oracle_id["bolt"].effects
    assert [:target_selection_not_modeled] = bundle.cards_by_oracle_id["bolt"].unsupported_reasons

    assert [%{type: :destroy, target: :creature}] = bundle.cards_by_oracle_id["murder"].effects

    assert [%{type: :counter_spell, target: :spell}] =
             bundle.cards_by_oracle_id["counterspell"].effects
  end

  test "build/2 keeps non-authored cards unsupported instead of guessing" do
    snapshots = [
      snapshot("unknown", "Unknown Efficient Creature"),
      snapshot("swords", "Swords to Plowshares")
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "initial-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == ["swords", "unknown"]
    assert bundle.cards_by_oracle_id["unknown"].support_status == :unsupported
    assert :capability_not_authored in bundle.cards_by_oracle_id["unknown"].unsupported_reasons
    assert bundle.cards_by_oracle_id["swords"].support_status == :unsupported
  end

  test "build/2 remains opt-in for initial capabilities" do
    snapshot = snapshot("bolt", "Lightning Bolt")

    bundle = CapabilityBundle.build([snapshot], version: "manual-v1")

    assert ["bolt"] = bundle.unsupported_card_ids
    assert bundle.cards_by_oracle_id["bolt"].support_status == :unsupported
  end

  test "build/2 does not upgrade malformed exact-name snapshots" do
    snapshot =
      snapshot("bolt", "Lightning Bolt",
        support_status: :unsupported,
        unsupported_reasons: [:missing_type_line]
      )

    bundle =
      CapabilityBundle.build([snapshot], version: "initial-v1", initial_capabilities?: true)

    assert ["bolt"] = bundle.unsupported_card_ids
    assert bundle.cards_by_oracle_id["bolt"].support_status == :unsupported
    assert :missing_type_line in bundle.cards_by_oracle_id["bolt"].unsupported_reasons
  end

  defp snapshot(id, name, attrs \\ []) do
    struct!(
      CatalogCardSnapshot,
      Keyword.merge(
        [
          oracle_card_id: id,
          name: name,
          support_status: :unsupported,
          unsupported_reasons: [:capability_not_authored]
        ],
        attrs
      )
    )
  end
end
