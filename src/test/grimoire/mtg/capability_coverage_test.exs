defmodule Grimoire.Mtg.CapabilityCoverageTest do
  use ExUnit.Case, async: true

  alias Grimoire.Mtg.Rules.{CapabilityClassifier, CatalogCardSnapshot}

  describe "CapabilityClassifier.requirements_for_snapshot/1" do
    test "classifies modal face text without changing support semantics" do
      snapshot =
        snapshot(
          name: "Defacing Duskmage // Vandal's Edit",
          layout: "modal_dfc",
          face_names: ["Defacing Duskmage", "Vandal's Edit"],
          oracle_text:
            "Menace\n\nWhen this creature enters, target opponent loses 2 life.\n\n//\n\nDestroy target enchantment.",
          face_oracle_texts: [
            %{index: 0, name: "Defacing Duskmage", oracle_text: "Menace"},
            %{index: 1, name: "Vandal's Edit", oracle_text: "Destroy target enchantment."}
          ],
          keywords: ["Menace"],
          support_status: :unsupported,
          unsupported_reasons: [:capability_not_authored]
        )

      requirements = CapabilityClassifier.requirements_for_snapshot(snapshot)

      assert_codes(requirements, [
        :capability_not_authored,
        :multi_face_card,
        :keyword_ability,
        :triggered_ability,
        :targeting,
        :life_gain_loss,
        :removal_effect
      ])

      assert snapshot.support_status == :unsupported
    end

    test "classifies counters, proliferate, station, tokens, and choices" do
      snapshot =
        snapshot(
          name: "Station Engine",
          oracle_text:
            "Station (Tap another creature you control: Put charge counters on this artifact.)\nWhenever you proliferate, create a 1/1 colorless Robot artifact creature token.\nChoose one or both.",
          card_types: ["Artifact"],
          unsupported_reasons: [:capability_not_authored]
        )

      requirements = CapabilityClassifier.requirements_for_snapshot(snapshot)

      assert_codes(requirements, [
        :station,
        :triggered_ability,
        :modal_choice,
        :token_creation,
        :proliferate,
        :counter_manipulation
      ])
    end

    test "classifies nonbasic mana, replacement text, search, shuffle, and draw" do
      snapshot =
        snapshot(
          name: "Command Tower",
          oracle_text:
            "This land enters tapped.\n{T}: Add one mana of any color in your commander's color identity.\nSearch your library for a basic land card, reveal it, then shuffle. Draw a card.",
          card_types: ["Land"],
          land?: true,
          basic_land?: false,
          unsupported_reasons: [:capability_not_authored]
        )

      requirements = CapabilityClassifier.requirements_for_snapshot(snapshot)

      assert_codes(requirements, [
        :nonbasic_mana_source,
        :activated_ability,
        :mana_ability,
        :replacement_or_prevention,
        :search_library,
        :shuffle_library,
        :card_draw
      ])
    end

    test "classifies goad, voting, static modifiers, and non-tap activated abilities" do
      snapshot =
        snapshot(
          name: "Political Automaton",
          oracle_text:
            "Each opponent votes for order or chaos. Goad each creature that attacks you.\nCreatures you control get +1/+1 and have flying.\n{2}, Sacrifice this artifact: Draw a card.",
          keywords: ["Flying"],
          unsupported_reasons: [:capability_not_authored]
        )

      requirements = CapabilityClassifier.requirements_for_snapshot(snapshot)

      assert_codes(requirements, [
        :political_choice,
        :goad,
        :static_modifier,
        :activated_ability,
        :sacrifice,
        :card_draw
      ])

      activated = Enum.find(requirements, &(&1.code == :activated_ability))
      assert activated.confidence == :low
      assert activated.details.matched == ["colon_clause"]
    end

    test "classifies attachment subtypes and vehicles as blocked mechanics" do
      aura =
        snapshot(
          name: "Test Aura",
          card_types: ["Enchantment"],
          subtypes: ["Aura"]
        )

      fortification =
        snapshot(
          name: "Test Fortification",
          card_types: ["Artifact"],
          subtypes: ["Fortification"]
        )

      vehicle =
        snapshot(
          name: "Test Vehicle",
          card_types: ["Artifact"],
          subtypes: ["Vehicle"]
        )

      assert [%{code: :attachment, category: :attachment, details: %{subtype: "Aura"}}] =
               CapabilityClassifier.requirements_for_snapshot(aura)

      assert [
               %{
                 code: :attachment,
                 category: :attachment,
                 details: %{subtype: "Fortification"}
               }
             ] = CapabilityClassifier.requirements_for_snapshot(fortification)

      assert [%{code: :vehicle, category: :vehicle, details: %{subtype: "Vehicle"}}] =
               CapabilityClassifier.requirements_for_snapshot(vehicle)
    end

    test "keeps catalog-data blockers explicit" do
      snapshot =
        snapshot(
          name: "Unknown Relic",
          type_line: nil,
          unsupported_reasons: [:missing_type_line]
        )

      assert [%{code: :missing_type_line, category: :support_status, source: :unsupported_reason}] =
               CapabilityClassifier.requirements_for_snapshot(snapshot)
    end
  end

  defp assert_codes(requirements, expected_codes) do
    codes = Enum.map(requirements, & &1.code)

    for code <- expected_codes do
      assert code in codes
    end
  end

  defp snapshot(attrs) do
    struct!(
      CatalogCardSnapshot,
      Keyword.merge(
        [
          oracle_card_id: Ecto.UUID.generate(),
          name: "Test Card",
          type_line: "Artifact",
          support_status: :unsupported,
          unsupported_reasons: []
        ],
        attrs
      )
    )
  end
end
