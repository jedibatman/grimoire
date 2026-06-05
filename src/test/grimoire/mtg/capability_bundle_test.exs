defmodule Grimoire.Mtg.CapabilityBundleTest do
  use ExUnit.Case, async: true

  alias Grimoire.Mtg.Rules.{
    CapabilityBundle,
    CapabilitySchema,
    CardCapability,
    CatalogCardSnapshot
  }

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

  test "build/2 includes exact selected mana-source provider capabilities" do
    tapped_choice_land_cases = [
      {"haunted-mire", "Haunted Mire", "({T}: Add {B} or {G}.)\nThis land enters tapped.",
       ["B", "G"], ["Swamp", "Forest"]},
      {"sunlit-marsh", "Sunlit Marsh", "({T}: Add {W} or {B}.)\nThis land enters tapped.",
       ["W", "B"], ["Plains", "Swamp"]},
      {"tangled-islet", "Tangled Islet", "({T}: Add {G} or {U}.)\nThis land enters tapped.",
       ["G", "U"], ["Forest", "Island"]}
    ]

    tapped_choice_land_snapshots =
      Enum.flat_map(
        tapped_choice_land_cases,
        fn {id, name, oracle_text, _choices, subtypes} ->
          [
            snapshot(id, name,
              layout: "normal",
              type_line: "Land — #{Enum.join(subtypes, " ")}",
              card_types: ["Land"],
              subtypes: subtypes,
              oracle_text: oracle_text,
              face_names: [name],
              face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
            ),
            snapshot("#{id}-extra", name,
              layout: "normal",
              type_line: "Land — #{Enum.join(subtypes, " ")}",
              card_types: ["Land"],
              subtypes: subtypes,
              oracle_text: oracle_text <> "\nCycling {2} ({2}, Discard this card: Draw a card.)"
            )
          ]
        end
      )

    check_land_cases = [
      {"clifftop-retreat", "Clifftop Retreat",
       "This land enters tapped unless you control a Mountain or a Plains.\n{T}: Add {R} or {W}.",
       ["R", "W"], ["Mountain", "Plains"]},
      {"glacial-fortress", "Glacial Fortress",
       "This land enters tapped unless you control a Plains or an Island.\n{T}: Add {W} or {U}.",
       ["W", "U"], ["Plains", "Island"]},
      {"hinterland-harbor", "Hinterland Harbor",
       "This land enters tapped unless you control a Forest or an Island.\n{T}: Add {G} or {U}.",
       ["G", "U"], ["Forest", "Island"]},
      {"isolated-chapel", "Isolated Chapel",
       "This land enters tapped unless you control a Plains or a Swamp.\n{T}: Add {W} or {B}.",
       ["W", "B"], ["Plains", "Swamp"]},
      {"sulfur-falls", "Sulfur Falls",
       "This land enters tapped unless you control an Island or a Mountain.\n{T}: Add {U} or {R}.",
       ["U", "R"], ["Island", "Mountain"]},
      {"woodland-cemetery", "Woodland Cemetery",
       "This land enters tapped unless you control a Swamp or a Forest.\n{T}: Add {B} or {G}.",
       ["B", "G"], ["Swamp", "Forest"]}
    ]

    check_land_snapshots =
      Enum.flat_map(check_land_cases, fn {id, name, oracle_text, _choices, _land_subtypes} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            oracle_text: oracle_text <> "\n{1}: Untap this land."
          )
        ]
      end)

    basic_count_dual_land_cases = [
      {"eclipsed-steppe", "Eclipsed Steppe",
       "({T}: Add {W} or {B}.)\nThis land enters tapped unless you control two or more basic lands.",
       ["W", "B"], ["Plains", "Swamp"]},
      {"radiant-summit", "Radiant Summit",
       "({T}: Add {R} or {W}.)\nThis land enters tapped unless you control two or more basic lands.",
       ["R", "W"], ["Mountain", "Plains"]},
      {"sodden-verdure", "Sodden Verdure",
       "({T}: Add {G} or {U}.)\nThis land enters tapped unless you control two or more basic lands.",
       ["G", "U"], ["Forest", "Island"]},
      {"vernal-fen", "Vernal Fen",
       "({T}: Add {B} or {G}.)\nThis land enters tapped unless you control two or more basic lands.",
       ["B", "G"], ["Swamp", "Forest"]}
    ]

    basic_count_dual_land_snapshots =
      Enum.flat_map(
        basic_count_dual_land_cases,
        fn {id, name, oracle_text, _choices, subtypes} ->
          [
            snapshot(id, name,
              layout: "normal",
              type_line: "Land — #{Enum.join(subtypes, " ")}",
              card_types: ["Land"],
              subtypes: subtypes,
              oracle_text: oracle_text,
              face_names: [name],
              face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
            ),
            snapshot("#{id}-extra", name,
              layout: "normal",
              type_line: "Land — #{Enum.join(subtypes, " ")}",
              card_types: ["Land"],
              subtypes: subtypes,
              oracle_text: oracle_text <> "\n{1}: Untap this land."
            )
          ]
        end
      )

    slow_land_cases = [
      {"stormcarved-coast", "Stormcarved Coast",
       "This land enters tapped unless you control two or more other lands.\n{T}: Add {U} or {R}.",
       ["U", "R"]},
      {"sundown-pass", "Sundown Pass",
       "This land enters tapped unless you control two or more other lands.\n{T}: Add {R} or {W}.",
       ["R", "W"]}
    ]

    slow_land_snapshots =
      Enum.flat_map(slow_land_cases, fn {id, name, oracle_text, _choices} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            oracle_text: oracle_text <> "\n{1}: Untap this land."
          )
        ]
      end)

    reveal_land_cases = [
      {"necroblossom-snarl", "Necroblossom Snarl",
       "As this land enters, you may reveal a Swamp or Forest card from your hand. If you don't, this land enters tapped.\n{T}: Add {B} or {G}.",
       ["B", "G"], ["Swamp", "Forest"]},
      {"shineshadow-snarl", "Shineshadow Snarl",
       "As this land enters, you may reveal a Plains or Swamp card from your hand. If you don't, this land enters tapped.\n{T}: Add {W} or {B}.",
       ["W", "B"], ["Plains", "Swamp"]},
      {"vineglimmer-snarl", "Vineglimmer Snarl",
       "As this land enters, you may reveal a Forest or Island card from your hand. If you don't, this land enters tapped.\n{T}: Add {G} or {U}.",
       ["G", "U"], ["Forest", "Island"]}
    ]

    reveal_land_snapshots =
      Enum.flat_map(reveal_land_cases, fn {id, name, oracle_text, _choices, _land_subtypes} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            oracle_text: oracle_text <> "\n{1}: Untap this land."
          )
        ]
      end)

    scry_land_cases = [
      {"temple-of-enlightenment", "Temple of Enlightenment",
       "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {W} or {U}.",
       ["W", "U"]},
      {"temple-of-epiphany", "Temple of Epiphany",
       "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {U} or {R}.",
       ["U", "R"]},
      {"temple-of-malady", "Temple of Malady",
       "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {B} or {G}.",
       ["B", "G"]},
      {"temple-of-mystery", "Temple of Mystery",
       "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {G} or {U}.",
       ["G", "U"]},
      {"temple-of-silence", "Temple of Silence",
       "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {W} or {B}.",
       ["W", "B"]},
      {"temple-of-triumph", "Temple of Triumph",
       "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {R} or {W}.",
       ["R", "W"]}
    ]

    scry_land_snapshots =
      Enum.flat_map(scry_land_cases, fn {id, name, oracle_text, _choices} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            keywords: ["Scry"],
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            keywords: ["Scry"],
            oracle_text: oracle_text <> "\n{1}: Untap this land."
          )
        ]
      end)

    campus_land_cases = [
      {"quandrix-campus", "Quandrix Campus",
       "This land enters tapped.\n{T}: Add {G} or {U}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)",
       ["G", "U"]},
      {"silverquill-campus", "Silverquill Campus",
       "This land enters tapped.\n{T}: Add {W} or {B}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)",
       ["W", "B"]},
      {"witherbloom-campus", "Witherbloom Campus",
       "This land enters tapped.\n{T}: Add {B} or {G}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)",
       ["B", "G"]}
    ]

    campus_land_snapshots =
      Enum.flat_map(campus_land_cases, fn {id, name, oracle_text, _choices} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            keywords: ["Scry"],
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            keywords: ["Scry"],
            oracle_text: oracle_text <> "\n{1}: Untap this land."
          )
        ]
      end)

    graveyard_exile_land_cases = [
      {"bojuka-bog", "Bojuka Bog",
       "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}."}
    ]

    graveyard_exile_land_snapshots =
      Enum.flat_map(graveyard_exile_land_cases, fn {id, name, oracle_text} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            oracle_text: oracle_text <> "\n{1}: Untap this land."
          )
        ]
      end)

    cycling_land_cases = [
      {"festering-thicket", "Festering Thicket",
       "({T}: Add {B} or {G}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)",
       ["B", "G"], ["Swamp", "Forest"], 2},
      {"rain-slicked-copse", "Rain-Slicked Copse",
       "({T}: Add {G} or {U}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)",
       ["G", "U"], ["Forest", "Island"], 2},
      {"raugrin-triome", "Raugrin Triome",
       "({T}: Add {U}, {R}, or {W}.)\nThis land enters tapped.\nCycling {3} ({3}, Discard this card: Draw a card.)",
       ["U", "R", "W"], ["Island", "Mountain", "Plains"], 3},
      {"umbral-expanse", "Umbral Expanse",
       "({T}: Add {W} or {B}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)",
       ["W", "B"], ["Plains", "Swamp"], 2}
    ]

    cycling_land_snapshots =
      Enum.flat_map(cycling_land_cases, fn {id, name, oracle_text, _choices, subtypes, _cost} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Land — #{Enum.join(subtypes, " ")}",
            card_types: ["Land"],
            subtypes: subtypes,
            keywords: ["Cycling"],
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Land — #{Enum.join(subtypes, " ")}",
            card_types: ["Land"],
            subtypes: subtypes,
            keywords: ["Cycling"],
            oracle_text: oracle_text <> "\n{1}: Untap this land."
          )
        ]
      end)

    turbulent_land_cases = [
      {"turbulent-fen", "Turbulent Fen",
       "({T}: Add {B} or {G}.)\nThis land enters tapped unless your opponents control eight or more lands.",
       ["B", "G"], ["Swamp", "Forest"]},
      {"turbulent-moor", "Turbulent Moor",
       "({T}: Add {W} or {B}.)\nThis land enters tapped unless your opponents control eight or more lands.",
       ["W", "B"], ["Plains", "Swamp"]},
      {"turbulent-steppe", "Turbulent Steppe",
       "({T}: Add {R} or {W}.)\nThis land enters tapped unless your opponents control eight or more lands.",
       ["R", "W"], ["Mountain", "Plains"]},
      {"turbulent-wilderness", "Turbulent Wilderness",
       "({T}: Add {G} or {U}.)\nThis land enters tapped unless your opponents control eight or more lands.",
       ["G", "U"], ["Forest", "Island"]}
    ]

    turbulent_land_snapshots =
      Enum.flat_map(turbulent_land_cases, fn {id, name, oracle_text, _choices, subtypes} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Land — #{Enum.join(subtypes, " ")}",
            card_types: ["Land"],
            subtypes: subtypes,
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Land — #{Enum.join(subtypes, " ")}",
            card_types: ["Land"],
            subtypes: subtypes,
            oracle_text: oracle_text <> "\n{1}: Untap this land."
          )
        ]
      end)

    artifact_bridge_land_cases = [
      {"razortide-bridge", "Razortide Bridge",
       "This land enters tapped.\nIndestructible\n{T}: Add {W} or {U}.", ["W", "U"]},
      {"rustvale-bridge", "Rustvale Bridge",
       "This land enters tapped.\nIndestructible\n{T}: Add {R} or {W}.", ["R", "W"]},
      {"silverbluff-bridge", "Silverbluff Bridge",
       "This land enters tapped.\nIndestructible\n{T}: Add {U} or {R}.", ["U", "R"]}
    ]

    artifact_bridge_land_snapshots =
      Enum.flat_map(artifact_bridge_land_cases, fn {id, name, oracle_text, _choices} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Artifact Land",
            card_types: ["Artifact", "Land"],
            keywords: ["Indestructible"],
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Artifact Land",
            card_types: ["Artifact", "Land"],
            keywords: ["Indestructible"],
            oracle_text: oracle_text <> "\n{1}: Untap this land."
          )
        ]
      end)

    opponent_land_choice_source_cases = [
      {"exotic-orchard", "Exotic Orchard", "Land", ["Land"], [],
       "{T}: Add one mana of any color that a land an opponent controls could produce."},
      {"fellwar-stone", "Fellwar Stone", "Artifact", ["Artifact"], ["{2}"],
       "{T}: Add one mana of any color that a land an opponent controls could produce."}
    ]

    opponent_land_choice_source_snapshots =
      Enum.flat_map(
        opponent_land_choice_source_cases,
        fn {id, name, type_line, card_types, mana_costs, oracle_text} ->
          [
            snapshot(id, name,
              layout: "normal",
              type_line: type_line,
              card_types: card_types,
              mana_costs: mana_costs,
              oracle_text: oracle_text,
              face_names: [name],
              face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
            ),
            snapshot("#{id}-extra", name,
              layout: "normal",
              type_line: type_line,
              card_types: card_types,
              mana_costs: mana_costs,
              oracle_text: oracle_text <> "\n{1}: Untap this permanent."
            )
          ]
        end
      )

    war_room_oracle_text =
      "{T}: Add {C}.\n{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card."

    war_room_snapshots = [
      snapshot("war-room", "War Room",
        layout: "normal",
        type_line: "Land",
        card_types: ["Land"],
        oracle_text: war_room_oracle_text,
        face_names: ["War Room"],
        face_oracle_texts: [%{index: 0, name: "War Room", oracle_text: war_room_oracle_text}]
      ),
      snapshot("war-room-extra", "War Room",
        layout: "normal",
        type_line: "Land",
        card_types: ["Land"],
        oracle_text: war_room_oracle_text <> "\n{1}: Untap this land."
      )
    ]

    snapshots =
      [
        snapshot("ancient-den", "Ancient Den"),
        snapshot("command-tower", "Command Tower"),
        snapshot("desolate-mire", "Desolate Mire"),
        snapshot("elvish-mystic", "Elvish Mystic",
          layout: "normal",
          type_line: "Creature - Elf Druid",
          card_types: ["Creature"],
          subtypes: ["Elf", "Druid"],
          mana_costs: ["{G}"],
          oracle_text: "{T}: Add {G}.",
          face_names: ["Elvish Mystic"],
          face_oracle_texts: [
            %{index: 0, name: "Elvish Mystic", oracle_text: "{T}: Add {G}."}
          ],
          power: "1",
          toughness: "1"
        ),
        snapshot("elvish-mystic-extra", "Elvish Mystic",
          layout: "normal",
          type_line: "Creature - Elf Druid",
          card_types: ["Creature"],
          subtypes: ["Elf", "Druid"],
          mana_costs: ["{G}"],
          oracle_text: "{T}: Add {G}.\nWhenever this creature attacks, draw a card.",
          power: "1",
          toughness: "1"
        ),
        snapshot("fyndhorn-elves", "Fyndhorn Elves",
          layout: "normal",
          type_line: "Creature - Elf Druid",
          card_types: ["Creature"],
          subtypes: ["Elf", "Druid"],
          mana_costs: ["{G}"],
          oracle_text: "{T}: Add {G}.",
          power: "1",
          toughness: "1"
        ),
        snapshot("izzet-signet", "Izzet Signet"),
        snapshot("thought-vessel", "Thought Vessel",
          layout: "normal",
          type_line: "Artifact",
          card_types: ["Artifact"],
          mana_costs: ["{2}"],
          oracle_text: "You have no maximum hand size.\n{T}: Add {C}.",
          face_names: ["Thought Vessel"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Thought Vessel",
              oracle_text: "You have no maximum hand size.\n{T}: Add {C}."
            }
          ]
        ),
        snapshot("thought-vessel-extra", "Thought Vessel",
          layout: "normal",
          type_line: "Artifact",
          card_types: ["Artifact"],
          mana_costs: ["{2}"],
          oracle_text:
            "You have no maximum hand size.\n{T}: Add {C}.\nWhenever you draw a card, gain 1 life."
        ),
        snapshot("thought-vessel-missing-layout", "Thought Vessel",
          type_line: "Artifact",
          card_types: ["Artifact"],
          mana_costs: ["{2}"],
          oracle_text: "You have no maximum hand size.\n{T}: Add {C}."
        ),
        snapshot("reliquary-tower", "Reliquary Tower",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "You have no maximum hand size.\n{T}: Add {C}.",
          face_names: ["Reliquary Tower"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Reliquary Tower",
              oracle_text: "You have no maximum hand size.\n{T}: Add {C}."
            }
          ]
        ),
        snapshot("reliquary-tower-extra", "Reliquary Tower",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "You have no maximum hand size.\n{T}: Add {C}.\n{3}: Draw a card."
        ),
        snapshot("temple-of-the-false-god", "Temple of the False God",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}{C}. Activate only if you control five or more lands.",
          face_names: ["Temple of the False God"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Temple of the False God",
              oracle_text: "{T}: Add {C}{C}. Activate only if you control five or more lands."
            }
          ]
        ),
        snapshot("temple-of-the-false-god-extra", "Temple of the False God",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text:
            "{T}: Add {C}{C}. Activate only if you control five or more lands.\n{4}: Draw a card."
        ),
        snapshot("llanowar-wastes", "Llanowar Wastes",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you.",
          face_names: ["Llanowar Wastes"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Llanowar Wastes",
              oracle_text: "{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you."
            }
          ]
        ),
        snapshot("llanowar-wastes-life-payment", "Llanowar Wastes",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}.\n{T}, Pay 1 life: Add {B} or {G}."
        ),
        snapshot("adarkar-wastes", "Adarkar Wastes",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1 damage to you.",
          face_names: ["Adarkar Wastes"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Adarkar Wastes",
              oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1 damage to you."
            }
          ]
        ),
        snapshot("adarkar-wastes-extra", "Adarkar Wastes",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text:
            "{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1 damage to you.\n{1}: Untap this land."
        ),
        snapshot("caves-of-koilos", "Caves of Koilos",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {B}. This land deals 1 damage to you.",
          face_names: ["Caves of Koilos"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Caves of Koilos",
              oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {B}. This land deals 1 damage to you."
            }
          ]
        ),
        snapshot("yavimaya-coast", "Yavimaya Coast",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}.\n{T}: Add {G} or {U}. This land deals 1 damage to you.",
          face_names: ["Yavimaya Coast"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Yavimaya Coast",
              oracle_text: "{T}: Add {C}.\n{T}: Add {G} or {U}. This land deals 1 damage to you."
            }
          ]
        ),
        snapshot("talisman-of-hierarchy", "Talisman of Hierarchy",
          layout: "normal",
          type_line: "Artifact",
          card_types: ["Artifact"],
          mana_costs: ["{2}"],
          oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.",
          face_names: [],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Talisman of Hierarchy",
              oracle_text:
                "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you."
            }
          ]
        ),
        snapshot("talisman-of-hierarchy-extra", "Talisman of Hierarchy",
          layout: "normal",
          type_line: "Artifact",
          card_types: ["Artifact"],
          mana_costs: ["{2}"],
          oracle_text:
            "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.\n{1}: Untap this artifact."
        ),
        snapshot("cascade-bluffs", "Cascade Bluffs",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}.\n{U/R}, {T}: Add {U}{U}, {U}{R}, or {R}{R}.",
          face_names: ["Cascade Bluffs"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Cascade Bluffs",
              oracle_text: "{T}: Add {C}.\n{U/R}, {T}: Add {U}{U}, {U}{R}, or {R}{R}."
            }
          ]
        ),
        snapshot("cascade-bluffs-extra", "Cascade Bluffs",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text:
            "{T}: Add {C}.\n{U/R}, {T}: Add {U}{U}, {U}{R}, or {R}{R}.\n{1}: Untap this land."
        ),
        snapshot("rugged-prairie", "Rugged Prairie",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}.\n{R/W}, {T}: Add {R}{R}, {R}{W}, or {W}{W}.",
          face_names: ["Rugged Prairie"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Rugged Prairie",
              oracle_text: "{T}: Add {C}.\n{R/W}, {T}: Add {R}{R}, {R}{W}, or {W}{W}."
            }
          ]
        ),
        snapshot("rugged-prairie-extra", "Rugged Prairie",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text:
            "{T}: Add {C}.\n{R/W}, {T}: Add {R}{R}, {R}{W}, or {W}{W}.\n{1}: Untap this land."
        ),
        snapshot("flooded-grove", "Flooded Grove",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}.\n{G/U}, {T}: Add {G}{G}, {G}{U}, or {U}{U}.",
          face_names: ["Flooded Grove"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Flooded Grove",
              oracle_text: "{T}: Add {C}.\n{G/U}, {T}: Add {G}{G}, {G}{U}, or {U}{U}."
            }
          ]
        ),
        snapshot("flooded-grove-extra", "Flooded Grove",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text:
            "{T}: Add {C}.\n{G/U}, {T}: Add {G}{G}, {G}{U}, or {U}{U}.\n{1}: Untap this land."
        ),
        snapshot("fetid-heath", "Fetid Heath",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}.\n{W/B}, {T}: Add {W}{W}, {W}{B}, or {B}{B}.",
          face_names: ["Fetid Heath"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Fetid Heath",
              oracle_text: "{T}: Add {C}.\n{W/B}, {T}: Add {W}{W}, {W}{B}, or {B}{B}."
            }
          ]
        ),
        snapshot("fetid-heath-extra", "Fetid Heath",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text:
            "{T}: Add {C}.\n{W/B}, {T}: Add {W}{W}, {W}{B}, or {B}{B}.\n{1}: Untap this land."
        ),
        snapshot("twilight-mire", "Twilight Mire",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text: "{T}: Add {C}.\n{B/G}, {T}: Add {B}{B}, {B}{G}, or {G}{G}.",
          face_names: ["Twilight Mire"],
          face_oracle_texts: [
            %{
              index: 0,
              name: "Twilight Mire",
              oracle_text: "{T}: Add {C}.\n{B/G}, {T}: Add {B}{B}, {B}{G}, or {G}{G}."
            }
          ]
        ),
        snapshot("twilight-mire-extra", "Twilight Mire",
          layout: "normal",
          type_line: "Land",
          card_types: ["Land"],
          oracle_text:
            "{T}: Add {C}.\n{B/G}, {T}: Add {B}{B}, {B}{G}, or {G}{G}.\n{1}: Untap this land."
        )
      ] ++
        tapped_choice_land_snapshots ++
        check_land_snapshots ++
        basic_count_dual_land_snapshots ++
        slow_land_snapshots ++
        reveal_land_snapshots ++
        scry_land_snapshots ++
        campus_land_snapshots ++
        graveyard_exile_land_snapshots ++
        cycling_land_snapshots ++
        turbulent_land_snapshots ++
        artifact_bridge_land_snapshots ++
        opponent_land_choice_source_snapshots ++
        war_room_snapshots

    bundle = CapabilityBundle.build(snapshots, version: "mana-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "adarkar-wastes-extra",
               "bojuka-bog-extra",
               "cascade-bluffs-extra",
               "clifftop-retreat-extra",
               "eclipsed-steppe-extra",
               "elvish-mystic-extra",
               "exotic-orchard-extra",
               "fellwar-stone-extra",
               "festering-thicket-extra",
               "fetid-heath-extra",
               "flooded-grove-extra",
               "fyndhorn-elves",
               "glacial-fortress-extra",
               "haunted-mire-extra",
               "hinterland-harbor-extra",
               "isolated-chapel-extra",
               "llanowar-wastes-life-payment",
               "necroblossom-snarl-extra",
               "quandrix-campus-extra",
               "rain-slicked-copse-extra",
               "radiant-summit-extra",
               "raugrin-triome-extra",
               "reliquary-tower-extra",
               "rugged-prairie-extra",
               "razortide-bridge-extra",
               "shineshadow-snarl-extra",
               "sodden-verdure-extra",
               "rustvale-bridge-extra",
               "silverquill-campus-extra",
               "silverbluff-bridge-extra",
               "sulfur-falls-extra",
               "sunlit-marsh-extra",
               "stormcarved-coast-extra",
               "sundown-pass-extra",
               "talisman-of-hierarchy-extra",
               "tangled-islet-extra",
               "temple-of-enlightenment-extra",
               "temple-of-epiphany-extra",
               "temple-of-malady-extra",
               "temple-of-mystery-extra",
               "temple-of-silence-extra",
               "temple-of-the-false-god-extra",
               "temple-of-triumph-extra",
               "thought-vessel-extra",
               "thought-vessel-missing-layout",
               "twilight-mire-extra",
               "turbulent-fen-extra",
               "turbulent-moor-extra",
               "turbulent-steppe-extra",
               "turbulent-wilderness-extra",
               "umbral-expanse-extra",
               "vineglimmer-snarl-extra",
               "vernal-fen-extra",
               "war-room-extra",
               "witherbloom-campus-extra",
               "woodland-cemetery-extra"
             ])

    assert [%{type: :mana_ability, produces: [%{color: "W", amount: 1}]}] =
             bundle.cards_by_oracle_id["ancient-den"].abilities

    assert [
             %{
               type: :mana_ability,
               produces: [%{color: :commander_identity_choice, amount: 1}]
             }
           ] = bundle.cards_by_oracle_id["command-tower"].abilities

    for {oracle_card_id, _name, _type_line, _card_types, _mana_costs, _oracle_text} <-
          opponent_land_choice_source_cases do
      assert [
               %{
                 type: :mana_ability,
                 cost: %{tap: true},
                 produces: [%{color: :opponent_land_choice, amount: 1}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert bundle.cards_by_oracle_id[oracle_card_id].effects == []
    end

    assert [
             %{
               type: :mana_ability,
               cost: %{tap: true, mana: %{generic: 1}},
               produces: [%{color: "W", amount: 1}, %{color: "B", amount: 1}]
             }
           ] = bundle.cards_by_oracle_id["desolate-mire"].abilities

    assert [
             %{
               type: :mana_ability,
               cost: %{tap: true, mana: %{generic: 1}},
               produces: [%{color: "U", amount: 1}, %{color: "R", amount: 1}]
             }
           ] = bundle.cards_by_oracle_id["izzet-signet"].abilities

    assert [
             %{type: :mana_ability, cost: %{tap: true}, produces: [%{color: "G", amount: 1}]}
           ] = bundle.cards_by_oracle_id["elvish-mystic"].abilities

    assert [%{type: :creature_characteristics, power: "1", toughness: "1"}] =
             bundle.cards_by_oracle_id["elvish-mystic"].effects

    assert [
             %{type: :mana_ability, cost: %{tap: true}, produces: [%{color: "C", amount: 1}]}
           ] = bundle.cards_by_oracle_id["thought-vessel"].abilities

    assert [%{type: :no_maximum_hand_size}] = bundle.cards_by_oracle_id["thought-vessel"].effects

    assert [
             %{type: :mana_ability, cost: %{tap: true}, produces: [%{color: "C", amount: 1}]}
           ] = bundle.cards_by_oracle_id["reliquary-tower"].abilities

    assert [%{type: :no_maximum_hand_size}] =
             bundle.cards_by_oracle_id["reliquary-tower"].effects

    assert [
             %{
               type: :mana_ability,
               cost: %{tap: true},
               produces: [%{color: "C", amount: 1}]
             },
             %{
               type: :activated_ability,
               timing: :activated,
               cost: %{
                 tap: true,
                 mana: %{generic: 3},
                 life: :commander_color_identity_count
               },
               effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
             }
           ] = bundle.cards_by_oracle_id["war-room"].abilities

    assert bundle.cards_by_oracle_id["war-room"].effects == []

    assert [
             %{
               type: :mana_ability,
               cost: %{tap: true},
               produces: [%{color: "C", amount: 2}],
               condition: %{type: :controller_controls_lands, min_lands: 5}
             }
           ] = bundle.cards_by_oracle_id["temple-of-the-false-god"].abilities

    assert bundle.cards_by_oracle_id["temple-of-the-false-god"].effects == []

    for {oracle_card_id, _name, _oracle_text, choices, _subtypes} <- tapped_choice_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [%{type: :enters_tapped}] = bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    assert [
             %{
               type: :mana_ability,
               cost: %{tap: true},
               produces: [%{color: "C", amount: 1}]
             },
             %{
               type: :mana_ability,
               cost: %{tap: true},
               produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
               effects: [%{type: :damage, amount: 1, recipient: :controller}]
             }
           ] = bundle.cards_by_oracle_id["llanowar-wastes"].abilities

    assert bundle.cards_by_oracle_id["llanowar-wastes"].effects == []

    for {oracle_card_id, choices} <- [
          {"adarkar-wastes", ["W", "U"]},
          {"caves-of-koilos", ["W", "B"]},
          {"talisman-of-hierarchy", ["W", "B"]},
          {"yavimaya-coast", ["G", "U"]}
        ] do
      assert [
               %{
                 type: :mana_ability,
                 cost: %{tap: true},
                 produces: [%{color: "C", amount: 1}]
               },
               %{
                 type: :mana_ability,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}],
                 effects: [%{type: :damage, amount: 1, recipient: :controller}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert bundle.cards_by_oracle_id[oracle_card_id].effects == []
    end

    for {oracle_card_id, cost_colors, outputs} <- [
          {"cascade-bluffs", [:blue, :red], [%{"U" => 2}, %{"U" => 1, "R" => 1}, %{"R" => 2}]},
          {"rugged-prairie", [:red, :white], [%{"R" => 2}, %{"R" => 1, "W" => 1}, %{"W" => 2}]},
          {"flooded-grove", [:green, :blue], [%{"G" => 2}, %{"G" => 1, "U" => 1}, %{"U" => 2}]},
          {"fetid-heath", [:white, :black], [%{"W" => 2}, %{"W" => 1, "B" => 1}, %{"B" => 2}]},
          {"twilight-mire", [:black, :green], [%{"B" => 2}, %{"B" => 1, "G" => 1}, %{"G" => 2}]}
        ] do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: "C", amount: 1}]
               }
               | filter_abilities
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert length(filter_abilities) == 6

      assert Enum.all?(
               filter_abilities,
               &(Map.keys(&1) |> Enum.sort() == [:cost, :produces, :timing, :type])
             )

      assert filter_signature(filter_abilities) ==
               filter_expectation(cost_colors, outputs)

      assert bundle.cards_by_oracle_id[oracle_card_id].effects == []
    end

    for {oracle_card_id, _name, _oracle_text, choices, land_subtypes} <- check_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [
               %{
                 type: :enters_tapped_unless_controller_controls_land_subtype,
                 land_subtypes: ^land_subtypes
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    for {oracle_card_id, _name, _oracle_text, choices, _subtypes} <- basic_count_dual_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [
               %{
                 type: :enters_tapped_unless_controller_controls_basic_lands,
                 min_lands: 2
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    for {oracle_card_id, _name, _oracle_text, choices} <- slow_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [
               %{
                 type: :enters_tapped_unless_controller_controls_other_lands,
                 min_lands: 2
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    for {oracle_card_id, _name, _oracle_text, choices, land_subtypes} <- reveal_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [
               %{
                 type: :enters_tapped_unless_reveals_land_subtype,
                 land_subtypes: ^land_subtypes
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    for {oracle_card_id, _name, _oracle_text, choices} <- scry_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               },
               %{
                 type: :triggered_ability,
                 event: :enters_battlefield,
                 source: :self,
                 effect: %{type: :scry, amount: 1}
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [%{type: :enters_tapped}] = bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    for {oracle_card_id, _name, _oracle_text, choices} <- campus_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               },
               %{
                 type: :activated_ability,
                 timing: :activated,
                 cost: %{tap: true, mana: %{generic: 4}},
                 effects: [%{type: :scry, amount: 1}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [%{type: :enters_tapped}] = bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    for {oracle_card_id, _name, _oracle_text} <- graveyard_exile_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: "B", amount: 1}]
               },
               %{
                 type: :triggered_ability,
                 event: :enters_battlefield,
                 source: :self,
                 effect: %{type: :exile_graveyard, target: :player}
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [%{type: :enters_tapped}] = bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    for {oracle_card_id, _name, _oracle_text, choices, _subtypes, cycling_cost} <-
          cycling_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               },
               %{
                 type: :activated_ability,
                 timing: :activated,
                 zone: :hand,
                 cost: %{discard_self: true, mana: %{generic: ^cycling_cost}},
                 effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [%{type: :enters_tapped}] = bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    for {oracle_card_id, _name, _oracle_text, choices, _subtypes} <- turbulent_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [
               %{
                 type: :enters_tapped_unless_opponents_control_lands,
                 min_lands: 8
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    for {oracle_card_id, _name, _oracle_text, choices} <- artifact_bridge_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               }
             ] = bundle.cards_by_oracle_id[oracle_card_id].abilities

      assert [%{type: :enters_tapped}, %{type: :indestructible}] =
               bundle.cards_by_oracle_id[oracle_card_id].effects
    end

    assert bundle.cards_by_oracle_id["adarkar-wastes-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["cascade-bluffs-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["clifftop-retreat-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["eclipsed-steppe-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["festering-thicket-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["fetid-heath-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["flooded-grove-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["fyndhorn-elves"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["glacial-fortress-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["haunted-mire-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["hinterland-harbor-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["isolated-chapel-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["quandrix-campus-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["rain-slicked-copse-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["radiant-summit-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["raugrin-triome-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["razortide-bridge-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["rugged-prairie-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["rustvale-bridge-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["silverquill-campus-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["silverbluff-bridge-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["sodden-verdure-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["sulfur-falls-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["sunlit-marsh-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["stormcarved-coast-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["sundown-pass-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["talisman-of-hierarchy-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["tangled-islet-extra"].support_status == :unsupported

    assert bundle.cards_by_oracle_id["temple-of-enlightenment-extra"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["temple-of-epiphany-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["temple-of-malady-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["temple-of-mystery-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["temple-of-silence-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["temple-of-triumph-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["twilight-mire-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["turbulent-fen-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["turbulent-moor-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["turbulent-steppe-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["turbulent-wilderness-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["umbral-expanse-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["vernal-fen-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["witherbloom-campus-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["woodland-cemetery-extra"].support_status == :unsupported

    assert bundle.cards_by_oracle_id["llanowar-wastes-life-payment"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["elvish-mystic-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["thought-vessel-extra"].support_status == :unsupported

    assert bundle.cards_by_oracle_id["thought-vessel-missing-layout"].support_status ==
             :unsupported
  end

  test "build/2 includes exact fetch-land provider capabilities" do
    fetch_cases = [
      {"terramorphic-expanse", "Terramorphic Expanse",
       "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle.",
       %{tap: true, sacrifice_self: true}, %{type: :basic_land}, :tapped, nil},
      {"fabled-passage", "Fabled Passage",
       "{T}, Sacrifice this land: Search your library for a basic land card, put it onto the battlefield tapped, then shuffle. Then if you control four or more lands, untap that land.",
       %{tap: true, sacrifice_self: true}, %{type: :basic_land}, :tapped,
       %{type: :controller_controls_lands, min_lands: 4}},
      {"flooded-strand", "Flooded Strand",
       "{T}, Pay 1 life, Sacrifice this land: Search your library for a Plains or Island card, put it onto the battlefield, then shuffle.",
       %{tap: true, sacrifice_self: true, life: 1},
       %{type: :land_subtype, land_subtypes: ["Plains", "Island"]}, :untapped, nil}
    ]

    snapshots =
      Enum.flat_map(fetch_cases, fn {id, name, oracle_text, _cost, _selector, _enters, _untap_if} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Land",
            card_types: ["Land"],
            oracle_text: oracle_text <> "\n{T}: Add {C}."
          )
        ]
      end)

    bundle = CapabilityBundle.build(snapshots, version: "fetch-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "fabled-passage-extra",
               "flooded-strand-extra",
               "terramorphic-expanse-extra"
             ])

    for {id, _name, _oracle_text, cost, selector, enters, untap_if} <- fetch_cases do
      assert [
               %{
                 type: :activated_ability,
                 timing: :activated,
                 cost: ^cost,
                 effects: [
                   %{
                     type: :search_library_to_battlefield,
                     selector: ^selector,
                     enters: ^enters,
                     shuffle: true
                   } = effect
                 ]
               }
             ] = bundle.cards_by_oracle_id[id].abilities

      assert Map.get(effect, :untap_if) == untap_if
      assert bundle.cards_by_oracle_id[id].effects == []
    end
  end

  test "build/2 includes exact shock-land provider capabilities" do
    shock_land_cases = [
      {"blood-crypt", "Blood Crypt", ["B", "R"], ["Swamp", "Mountain"]},
      {"breeding-pool", "Breeding Pool", ["G", "U"], ["Forest", "Island"]},
      {"godless-shrine", "Godless Shrine", ["W", "B"], ["Plains", "Swamp"]},
      {"hallowed-fountain", "Hallowed Fountain", ["W", "U"], ["Plains", "Island"]},
      {"overgrown-tomb", "Overgrown Tomb", ["B", "G"], ["Swamp", "Forest"]},
      {"sacred-foundry", "Sacred Foundry", ["R", "W"], ["Mountain", "Plains"]},
      {"steam-vents", "Steam Vents", ["U", "R"], ["Island", "Mountain"]},
      {"stomping-ground", "Stomping Ground", ["R", "G"], ["Mountain", "Forest"]},
      {"temple-garden", "Temple Garden", ["G", "W"], ["Forest", "Plains"]},
      {"watery-grave", "Watery Grave", ["U", "B"], ["Island", "Swamp"]}
    ]

    snapshots =
      Enum.flat_map(shock_land_cases, fn {id, name, choices, subtypes} ->
        oracle_text = shock_land_oracle_text(choices)

        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Land — #{Enum.join(subtypes, " ")}",
            card_types: ["Land"],
            subtypes: subtypes,
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Land — #{Enum.join(subtypes, " ")}",
            card_types: ["Land"],
            subtypes: subtypes,
            oracle_text: oracle_text <> "\n{1}: Untap this land."
          )
        ]
      end)

    bundle = CapabilityBundle.build(snapshots, version: "shock-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             shock_land_cases
             |> Enum.map(fn {id, _name, _choices, _subtypes} -> "#{id}-extra" end)
             |> MapSet.new()

    for {id, _name, choices, _subtypes} <- shock_land_cases do
      assert [
               %{
                 type: :mana_ability,
                 timing: :mana,
                 cost: %{tap: true},
                 produces: [%{color: :choice, choices: ^choices, amount: 1}]
               }
             ] = bundle.cards_by_oracle_id[id].abilities

      assert [%{type: :enters_tapped_unless_pays_life, life: 2}] =
               bundle.cards_by_oracle_id[id].effects
    end
  end

  test "build/2 includes exact Forest search spell provider capabilities" do
    forest_search_cases = [
      {"natures-lore", "Nature's Lore",
       "Search your library for a Forest card, put that card onto the battlefield, then shuffle."},
      {"three-visits", "Three Visits",
       "Search your library for a Forest card, put it onto the battlefield, then shuffle."}
    ]

    snapshots =
      Enum.flat_map(forest_search_cases, fn {id, name, oracle_text} ->
        [
          snapshot(id, name,
            layout: "normal",
            type_line: "Sorcery",
            card_types: ["Sorcery"],
            mana_costs: ["{1}{G}"],
            oracle_text: oracle_text,
            face_names: [name],
            face_oracle_texts: [%{index: 0, name: name, oracle_text: oracle_text}]
          ),
          snapshot("#{id}-extra", name,
            layout: "normal",
            type_line: "Sorcery",
            card_types: ["Sorcery"],
            mana_costs: ["{1}{G}"],
            oracle_text: oracle_text <> "\nDraw a card."
          ),
          snapshot("#{id}-wrong-cost", name,
            layout: "normal",
            type_line: "Sorcery",
            card_types: ["Sorcery"],
            mana_costs: ["{G}"],
            oracle_text: oracle_text
          )
        ]
      end)

    bundle = CapabilityBundle.build(snapshots, version: "forest-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "natures-lore-extra",
               "natures-lore-wrong-cost",
               "three-visits-extra",
               "three-visits-wrong-cost"
             ])

    for {id, _name, _oracle_text} <- forest_search_cases do
      assert [
               %{
                 type: :search_library_to_battlefield,
                 selector: %{type: :land_subtype, land_subtypes: ["Forest"]},
                 enters: :untapped,
                 shuffle: true
               }
             ] = bundle.cards_by_oracle_id[id].effects

      assert bundle.cards_by_oracle_id[id].abilities == []
    end
  end

  test "build/2 includes exact Sakura-Tribe Elder basic-land searcher capability" do
    oracle_text =
      "Sacrifice this creature: Search your library for a basic land card, put that card onto the battlefield tapped, then shuffle."

    snapshots = [
      snapshot("sakura-tribe-elder", "Sakura-Tribe Elder",
        layout: "normal",
        type_line: "Creature — Snake Shaman",
        card_types: ["Creature"],
        subtypes: ["Snake", "Shaman"],
        mana_costs: ["{1}{G}"],
        oracle_text: oracle_text,
        power: "1",
        toughness: "1",
        face_names: ["Sakura-Tribe Elder"],
        face_oracle_texts: [%{index: 0, name: "Sakura-Tribe Elder", oracle_text: oracle_text}]
      ),
      snapshot("sakura-tribe-elder-extra", "Sakura-Tribe Elder",
        layout: "normal",
        type_line: "Creature — Snake Shaman",
        card_types: ["Creature"],
        subtypes: ["Snake", "Shaman"],
        mana_costs: ["{1}{G}"],
        oracle_text: oracle_text <> "\nDraw a card.",
        power: "1",
        toughness: "1"
      ),
      snapshot("sakura-tribe-elder-wrong-cost", "Sakura-Tribe Elder",
        layout: "normal",
        type_line: "Creature — Snake Shaman",
        card_types: ["Creature"],
        subtypes: ["Snake", "Shaman"],
        mana_costs: ["{G}"],
        oracle_text: oracle_text,
        power: "1",
        toughness: "1"
      ),
      snapshot("sakura-tribe-elder-wrong-stats", "Sakura-Tribe Elder",
        layout: "normal",
        type_line: "Creature — Snake Shaman",
        card_types: ["Creature"],
        subtypes: ["Snake", "Shaman"],
        mana_costs: ["{1}{G}"],
        oracle_text: oracle_text,
        power: "2",
        toughness: "1"
      ),
      snapshot("sakura-tribe-elder-wrong-type", "Sakura-Tribe Elder",
        layout: "normal",
        type_line: "Creature — Snake",
        card_types: ["Creature"],
        subtypes: ["Snake"],
        mana_costs: ["{1}{G}"],
        oracle_text: oracle_text,
        power: "1",
        toughness: "1"
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots,
        version: "basic-land-searcher-v1",
        initial_capabilities?: true
      )

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "sakura-tribe-elder-extra",
               "sakura-tribe-elder-wrong-cost",
               "sakura-tribe-elder-wrong-stats",
               "sakura-tribe-elder-wrong-type"
             ])

    assert [
             %{
               type: :activated_ability,
               timing: :activated,
               cost: %{sacrifice_self: true},
               effects: [
                 %{
                   type: :search_library_to_battlefield,
                   selector: %{type: :basic_land},
                   enters: :tapped,
                   shuffle: true
                 }
               ]
             }
           ] = bundle.cards_by_oracle_id["sakura-tribe-elder"].abilities

    assert [%{type: :creature_characteristics, power: "1", toughness: "1"}] =
             bundle.cards_by_oracle_id["sakura-tribe-elder"].effects
  end

  test "build/2 includes exact Chain Reaction provider capabilities" do
    snapshots = [
      snapshot("chain-reaction", "Chain Reaction",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{2}{R}{R}"],
        oracle_text:
          "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Chain Reaction",
            oracle_text:
              "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield."
          }
        ]
      ),
      snapshot("chain-reaction-extra", "Chain Reaction",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{2}{R}{R}"],
        oracle_text:
          "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield.\nDraw a card."
      ),
      snapshot("chain-reaction-wrong-cost", "Chain Reaction",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{3}{R}"],
        oracle_text:
          "Chain Reaction deals X damage to each creature, where X is the number of creatures on the battlefield."
      )
    ]

    bundle = CapabilityBundle.build(snapshots, version: "chain-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new(["chain-reaction-extra", "chain-reaction-wrong-cost"])

    assert [
             %{
               type: :dynamic_damage,
               amount: :creatures_on_battlefield,
               scope: :all_creatures
             }
           ] = bundle.cards_by_oracle_id["chain-reaction"].effects

    assert bundle.cards_by_oracle_id["chain-reaction"].abilities == []
    assert bundle.cards_by_oracle_id["chain-reaction-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["chain-reaction-wrong-cost"].support_status == :unsupported
  end

  test "build/2 includes exact Fumigate sweeper provider capabilities" do
    snapshots = [
      snapshot("fumigate", "Fumigate",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{3}{W}{W}"],
        oracle_text:
          "Destroy all creatures. You gain 1 life for each creature destroyed this way.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Fumigate",
            oracle_text:
              "Destroy all creatures. You gain 1 life for each creature destroyed this way."
          }
        ]
      ),
      snapshot("fumigate-extra", "Fumigate",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{3}{W}{W}"],
        oracle_text:
          "Destroy all creatures. You gain 1 life for each creature destroyed this way.\nScry 1."
      ),
      snapshot("fumigate-wrong-cost", "Fumigate",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{4}{W}"],
        oracle_text:
          "Destroy all creatures. You gain 1 life for each creature destroyed this way."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "fumigate-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new(["fumigate-extra", "fumigate-wrong-cost"])

    assert [
             %{
               type: :destroy_all_creatures,
               scope: :all_creatures,
               controller_life_gain_per_destroyed: 1
             }
           ] = bundle.cards_by_oracle_id["fumigate"].effects

    assert bundle.cards_by_oracle_id["fumigate"].abilities == []
    assert bundle.cards_by_oracle_id["fumigate-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["fumigate-wrong-cost"].support_status == :unsupported
  end

  test "build/2 includes exact Winds of Rath conditional sweeper capabilities" do
    snapshots = [
      snapshot("winds-of-rath", "Winds of Rath",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{3}{W}{W}"],
        oracle_text: "Destroy all creatures that aren't enchanted. They can't be regenerated.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Winds of Rath",
            oracle_text: "Destroy all creatures that aren't enchanted. They can't be regenerated."
          }
        ]
      ),
      snapshot("winds-of-rath-extra", "Winds of Rath",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{3}{W}{W}"],
        oracle_text:
          "Destroy all creatures that aren't enchanted. They can't be regenerated.\nDraw a card."
      ),
      snapshot("winds-of-rath-wrong-cost", "Winds of Rath",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{4}{W}"],
        oracle_text: "Destroy all creatures that aren't enchanted. They can't be regenerated."
      ),
      snapshot("winds-of-rath-wrong-layout", "Winds of Rath",
        layout: nil,
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{3}{W}{W}"],
        oracle_text: "Destroy all creatures that aren't enchanted. They can't be regenerated."
      ),
      snapshot("winds-of-rath-wrong-regeneration-text", "Winds of Rath",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{3}{W}{W}"],
        oracle_text: "Destroy all creatures that aren't enchanted."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "winds-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "winds-of-rath-extra",
               "winds-of-rath-wrong-cost",
               "winds-of-rath-wrong-layout",
               "winds-of-rath-wrong-regeneration-text"
             ])

    assert [
             %{
               type: :destroy_all_creatures,
               scope: :unenchanted_creatures,
               regeneration: :prevented
             }
           ] = bundle.cards_by_oracle_id["winds-of-rath"].effects

    assert bundle.cards_by_oracle_id["winds-of-rath"].abilities == []
    assert bundle.cards_by_oracle_id["winds-of-rath-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["winds-of-rath-wrong-cost"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["winds-of-rath-wrong-layout"].support_status == :unsupported

    assert bundle.cards_by_oracle_id["winds-of-rath-wrong-regeneration-text"].support_status ==
             :unsupported
  end

  test "build/2 includes exact Fracture targeted removal capabilities" do
    snapshots = [
      snapshot("fracture", "Fracture",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{W}{B}"],
        oracle_text: "Destroy target artifact, enchantment, or planeswalker.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Fracture",
            oracle_text: "Destroy target artifact, enchantment, or planeswalker."
          }
        ]
      ),
      snapshot("fracture-extra", "Fracture",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{W}{B}"],
        oracle_text: "Destroy target artifact, enchantment, or planeswalker.\nDraw a card."
      ),
      snapshot("fracture-wrong-cost", "Fracture",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{1}{W}"],
        oracle_text: "Destroy target artifact, enchantment, or planeswalker."
      ),
      snapshot("fracture-wrong-layout", "Fracture",
        layout: nil,
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{W}{B}"],
        oracle_text: "Destroy target artifact, enchantment, or planeswalker."
      ),
      snapshot("fracture-wrong-target-text", "Fracture",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{W}{B}"],
        oracle_text: "Destroy target permanent."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "fracture-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "fracture-extra",
               "fracture-wrong-cost",
               "fracture-wrong-layout",
               "fracture-wrong-target-text"
             ])

    assert [
             %{
               type: :destroy,
               target: :artifact_enchantment_or_planeswalker
             }
           ] = bundle.cards_by_oracle_id["fracture"].effects

    assert bundle.cards_by_oracle_id["fracture"].abilities == []
    assert bundle.cards_by_oracle_id["fracture-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["fracture-wrong-cost"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["fracture-wrong-layout"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["fracture-wrong-target-text"].support_status == :unsupported
  end

  test "build/2 includes exact Infernal Grasp destroy and life-loss capabilities" do
    snapshots = [
      snapshot("infernal-grasp", "Infernal Grasp",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{1}{B}"],
        oracle_text: "Destroy target creature. You lose 2 life.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Infernal Grasp",
            oracle_text: "Destroy target creature. You lose 2 life."
          }
        ]
      ),
      snapshot("infernal-grasp-extra", "Infernal Grasp",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{1}{B}"],
        oracle_text: "Destroy target creature. You lose 2 life.\nDraw a card."
      ),
      snapshot("infernal-grasp-wrong-cost", "Infernal Grasp",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{B}"],
        oracle_text: "Destroy target creature. You lose 2 life."
      ),
      snapshot("infernal-grasp-wrong-layout", "Infernal Grasp",
        layout: nil,
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{1}{B}"],
        oracle_text: "Destroy target creature. You lose 2 life."
      ),
      snapshot("infernal-grasp-wrong-target", "Infernal Grasp",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{1}{B}"],
        oracle_text: "Destroy target nonblack creature. You lose 2 life."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots,
        version: "infernal-grasp-v1",
        initial_capabilities?: true
      )

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "infernal-grasp-extra",
               "infernal-grasp-wrong-cost",
               "infernal-grasp-wrong-layout",
               "infernal-grasp-wrong-target"
             ])

    assert [
             %{type: :destroy, target: :creature},
             %{type: :lose_life, amount: 2, recipient: :controller}
           ] = bundle.cards_by_oracle_id["infernal-grasp"].effects

    assert bundle.cards_by_oracle_id["infernal-grasp"].abilities == []
    assert bundle.cards_by_oracle_id["infernal-grasp-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["infernal-grasp-wrong-cost"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["infernal-grasp-wrong-layout"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["infernal-grasp-wrong-target"].support_status == :unsupported
  end

  test "build/2 includes exact Swords to Plowshares exile and life-gain capabilities" do
    snapshots = [
      snapshot("swords-to-plowshares", "Swords to Plowshares",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{W}"],
        oracle_text: "Exile target creature. Its controller gains life equal to its power.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Swords to Plowshares",
            oracle_text: "Exile target creature. Its controller gains life equal to its power."
          }
        ]
      ),
      snapshot("swords-to-plowshares-extra", "Swords to Plowshares",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{W}"],
        oracle_text:
          "Exile target creature. Its controller gains life equal to its power.\nDraw a card."
      ),
      snapshot("swords-to-plowshares-wrong-cost", "Swords to Plowshares",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{1}{W}"],
        oracle_text: "Exile target creature. Its controller gains life equal to its power."
      ),
      snapshot("swords-to-plowshares-wrong-layout", "Swords to Plowshares",
        layout: nil,
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{W}"],
        oracle_text: "Exile target creature. Its controller gains life equal to its power."
      ),
      snapshot("swords-to-plowshares-wrong-target", "Swords to Plowshares",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{W}"],
        oracle_text: "Exile target permanent. Its controller gains life equal to its power."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots,
        version: "swords-to-plowshares-v1",
        initial_capabilities?: true
      )

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "swords-to-plowshares-extra",
               "swords-to-plowshares-wrong-cost",
               "swords-to-plowshares-wrong-layout",
               "swords-to-plowshares-wrong-target"
             ])

    assert [
             %{
               type: :exile,
               target: :creature,
               target_controller_gains_life: :power
             }
           ] = bundle.cards_by_oracle_id["swords-to-plowshares"].effects

    assert bundle.cards_by_oracle_id["swords-to-plowshares"].abilities == []

    assert bundle.cards_by_oracle_id["swords-to-plowshares-extra"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["swords-to-plowshares-wrong-cost"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["swords-to-plowshares-wrong-layout"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["swords-to-plowshares-wrong-target"].support_status ==
             :unsupported
  end

  test "build/2 includes exact Anguished Unmaking exile and life-loss capabilities" do
    snapshots = [
      snapshot("anguished-unmaking", "Anguished Unmaking",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{1}{W}{B}"],
        oracle_text: "Exile target nonland permanent. You lose 3 life.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Anguished Unmaking",
            oracle_text: "Exile target nonland permanent. You lose 3 life."
          }
        ]
      ),
      snapshot("anguished-unmaking-extra", "Anguished Unmaking",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{1}{W}{B}"],
        oracle_text: "Exile target nonland permanent. You lose 3 life.\nDraw a card."
      ),
      snapshot("anguished-unmaking-wrong-cost", "Anguished Unmaking",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{W}{B}"],
        oracle_text: "Exile target nonland permanent. You lose 3 life."
      ),
      snapshot("anguished-unmaking-wrong-layout", "Anguished Unmaking",
        layout: nil,
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{1}{W}{B}"],
        oracle_text: "Exile target nonland permanent. You lose 3 life."
      ),
      snapshot("anguished-unmaking-wrong-target", "Anguished Unmaking",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{1}{W}{B}"],
        oracle_text: "Exile target permanent. You lose 3 life."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots,
        version: "anguished-unmaking-v1",
        initial_capabilities?: true
      )

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "anguished-unmaking-extra",
               "anguished-unmaking-wrong-cost",
               "anguished-unmaking-wrong-layout",
               "anguished-unmaking-wrong-target"
             ])

    assert [
             %{type: :exile, target: :nonland_permanent},
             %{type: :lose_life, amount: 3, recipient: :controller}
           ] = bundle.cards_by_oracle_id["anguished-unmaking"].effects

    assert bundle.cards_by_oracle_id["anguished-unmaking"].abilities == []

    assert bundle.cards_by_oracle_id["anguished-unmaking-extra"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["anguished-unmaking-wrong-cost"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["anguished-unmaking-wrong-layout"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["anguished-unmaking-wrong-target"].support_status ==
             :unsupported
  end

  test "build/2 includes exact Night's Whisper draw and life-loss capabilities" do
    snapshots = [
      snapshot("nights-whisper", "Night's Whisper",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{1}{B}"],
        oracle_text: "You draw two cards and lose 2 life.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Night's Whisper",
            oracle_text: "You draw two cards and lose 2 life."
          }
        ]
      ),
      snapshot("nights-whisper-extra", "Night's Whisper",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{1}{B}"],
        oracle_text: "You draw two cards and lose 2 life.\nScry 1."
      ),
      snapshot("nights-whisper-wrong-cost", "Night's Whisper",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{B}"],
        oracle_text: "You draw two cards and lose 2 life."
      ),
      snapshot("nights-whisper-wrong-layout", "Night's Whisper",
        layout: nil,
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{1}{B}"],
        oracle_text: "You draw two cards and lose 2 life."
      ),
      snapshot("nights-whisper-targeted", "Night's Whisper",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{1}{B}"],
        oracle_text: "Target player draws two cards and loses 2 life."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "night-whisper-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "nights-whisper-extra",
               "nights-whisper-wrong-cost",
               "nights-whisper-wrong-layout",
               "nights-whisper-targeted"
             ])

    assert [
             %{type: :draw_cards, amount: 2, recipient: :controller},
             %{type: :lose_life, amount: 2, recipient: :controller}
           ] = bundle.cards_by_oracle_id["nights-whisper"].effects

    assert bundle.cards_by_oracle_id["nights-whisper"].abilities == []
    assert bundle.cards_by_oracle_id["nights-whisper-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["nights-whisper-wrong-cost"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["nights-whisper-wrong-layout"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["nights-whisper-targeted"].support_status == :unsupported
  end

  test "build/2 includes exact Secret Rendezvous target-opponent draw capabilities" do
    snapshots = [
      snapshot("secret-rendezvous", "Secret Rendezvous",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{1}{W}{W}"],
        oracle_text: "You and target opponent each draw three cards.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Secret Rendezvous",
            oracle_text: "You and target opponent each draw three cards."
          }
        ]
      ),
      snapshot("secret-rendezvous-extra", "Secret Rendezvous",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{1}{W}{W}"],
        oracle_text: "You and target opponent each draw three cards.\nScry 1."
      ),
      snapshot("secret-rendezvous-wrong-cost", "Secret Rendezvous",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{2}{W}"],
        oracle_text: "You and target opponent each draw three cards."
      ),
      snapshot("secret-rendezvous-wrong-layout", "Secret Rendezvous",
        layout: nil,
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{1}{W}{W}"],
        oracle_text: "You and target opponent each draw three cards."
      ),
      snapshot("secret-rendezvous-target-player", "Secret Rendezvous",
        layout: "normal",
        type_line: "Sorcery",
        card_types: ["Sorcery"],
        mana_costs: ["{1}{W}{W}"],
        oracle_text: "You and target player each draw three cards."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "secret-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "secret-rendezvous-extra",
               "secret-rendezvous-wrong-cost",
               "secret-rendezvous-wrong-layout",
               "secret-rendezvous-target-player"
             ])

    assert [
             %{type: :draw_cards, amount: 3, recipient: :controller},
             %{
               type: :draw_cards,
               amount: 3,
               recipient: :target_player,
               target: :opponent_player
             }
           ] = bundle.cards_by_oracle_id["secret-rendezvous"].effects

    assert bundle.cards_by_oracle_id["secret-rendezvous"].abilities == []
    assert bundle.cards_by_oracle_id["secret-rendezvous-extra"].support_status == :unsupported

    assert bundle.cards_by_oracle_id["secret-rendezvous-wrong-cost"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["secret-rendezvous-wrong-layout"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["secret-rendezvous-target-player"].support_status ==
             :unsupported
  end

  test "build/2 includes exact Stroke of Genius X target-player draw capabilities" do
    snapshots = [
      snapshot("stroke-of-genius", "Stroke of Genius",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{X}{2}{U}"],
        oracle_text: "Target player draws X cards.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Stroke of Genius",
            oracle_text: "Target player draws X cards."
          }
        ]
      ),
      snapshot("stroke-of-genius-extra", "Stroke of Genius",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{X}{2}{U}"],
        oracle_text: "Target player draws X cards.\nYou gain 1 life."
      ),
      snapshot("stroke-of-genius-wrong-cost", "Stroke of Genius",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{X}{U}"],
        oracle_text: "Target player draws X cards."
      ),
      snapshot("stroke-of-genius-wrong-layout", "Stroke of Genius",
        layout: nil,
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{X}{2}{U}"],
        oracle_text: "Target player draws X cards."
      ),
      snapshot("stroke-of-genius-target-opponent", "Stroke of Genius",
        layout: "normal",
        type_line: "Instant",
        card_types: ["Instant"],
        mana_costs: ["{X}{2}{U}"],
        oracle_text: "Target opponent draws X cards."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "stroke-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "stroke-of-genius-extra",
               "stroke-of-genius-wrong-cost",
               "stroke-of-genius-wrong-layout",
               "stroke-of-genius-target-opponent"
             ])

    assert [
             %{
               type: :draw_cards,
               amount: :x,
               recipient: :target_player,
               target: :player
             }
           ] = bundle.cards_by_oracle_id["stroke-of-genius"].effects

    assert bundle.cards_by_oracle_id["stroke-of-genius"].abilities == []
    assert bundle.cards_by_oracle_id["stroke-of-genius-extra"].support_status == :unsupported

    assert bundle.cards_by_oracle_id["stroke-of-genius-wrong-cost"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["stroke-of-genius-wrong-layout"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["stroke-of-genius-target-opponent"].support_status ==
             :unsupported
  end

  test "build/2 includes exact Etherium Sculptor cost-reducer capabilities" do
    snapshots = [
      snapshot("etherium-sculptor", "Etherium Sculptor",
        layout: "normal",
        type_line: "Artifact Creature — Vedalken Artificer",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Vedalken", "Artificer"],
        mana_costs: ["{1}{U}"],
        oracle_text: "Artifact spells you cast cost {1} less to cast.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Etherium Sculptor",
            oracle_text: "Artifact spells you cast cost {1} less to cast."
          }
        ],
        power: "1",
        toughness: "2"
      ),
      snapshot("etherium-sculptor-extra", "Etherium Sculptor",
        layout: "normal",
        type_line: "Artifact Creature — Vedalken Artificer",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Vedalken", "Artificer"],
        mana_costs: ["{1}{U}"],
        oracle_text:
          "Artifact spells you cast cost {1} less to cast.\nWhenever you cast an artifact spell, draw a card.",
        power: "1",
        toughness: "2"
      ),
      snapshot("etherium-sculptor-wrong-stats", "Etherium Sculptor",
        layout: "normal",
        type_line: "Artifact Creature — Vedalken Artificer",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Vedalken", "Artificer"],
        mana_costs: ["{1}{U}"],
        oracle_text: "Artifact spells you cast cost {1} less to cast.",
        power: "2",
        toughness: "2"
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "reducers-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new(["etherium-sculptor-extra", "etherium-sculptor-wrong-stats"])

    assert [
             %{type: :creature_characteristics, power: "1", toughness: "2"},
             %{
               type: :cost_reduction,
               scope: :controller_artifact_spells,
               amount: %{generic: 1}
             }
           ] = bundle.cards_by_oracle_id["etherium-sculptor"].effects

    assert bundle.cards_by_oracle_id["etherium-sculptor"].abilities == []
    assert bundle.cards_by_oracle_id["etherium-sculptor-extra"].support_status == :unsupported

    assert bundle.cards_by_oracle_id["etherium-sculptor-wrong-stats"].support_status ==
             :unsupported
  end

  test "build/2 includes exact Enthusiastic Mechanaut cost-reducer capabilities" do
    snapshots = [
      snapshot("enthusiastic-mechanaut", "Enthusiastic Mechanaut",
        layout: "normal",
        type_line: "Artifact Creature — Goblin Artificer",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Goblin", "Artificer"],
        keywords: ["Flying"],
        mana_costs: ["{U}{R}"],
        oracle_text: "Flying\nArtifact spells you cast cost {1} less to cast.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Enthusiastic Mechanaut",
            oracle_text: "Flying\nArtifact spells you cast cost {1} less to cast."
          }
        ],
        power: "2",
        toughness: "2"
      ),
      snapshot("enthusiastic-mechanaut-extra", "Enthusiastic Mechanaut",
        layout: "normal",
        type_line: "Artifact Creature — Goblin Artificer",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Goblin", "Artificer"],
        keywords: ["Flying"],
        mana_costs: ["{U}{R}"],
        oracle_text:
          "Flying\nArtifact spells you cast cost {1} less to cast.\nWhenever you cast an artifact spell, draw a card.",
        power: "2",
        toughness: "2"
      ),
      snapshot("enthusiastic-mechanaut-wrong-keyword", "Enthusiastic Mechanaut",
        layout: "normal",
        type_line: "Artifact Creature — Goblin Artificer",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Goblin", "Artificer"],
        keywords: ["Flying", "Haste"],
        mana_costs: ["{U}{R}"],
        oracle_text: "Flying\nArtifact spells you cast cost {1} less to cast.",
        power: "2",
        toughness: "2"
      ),
      snapshot("enthusiastic-mechanaut-wrong-stats", "Enthusiastic Mechanaut",
        layout: "normal",
        type_line: "Artifact Creature — Goblin Artificer",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Goblin", "Artificer"],
        keywords: ["Flying"],
        mana_costs: ["{U}{R}"],
        oracle_text: "Flying\nArtifact spells you cast cost {1} less to cast.",
        power: "1",
        toughness: "2"
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "reducers-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "enthusiastic-mechanaut-extra",
               "enthusiastic-mechanaut-wrong-keyword",
               "enthusiastic-mechanaut-wrong-stats"
             ])

    assert [
             %{type: :keyword_ability, keyword: :flying}
           ] = bundle.cards_by_oracle_id["enthusiastic-mechanaut"].abilities

    assert [
             %{type: :creature_characteristics, power: "2", toughness: "2"},
             %{
               type: :cost_reduction,
               scope: :controller_artifact_spells,
               amount: %{generic: 1}
             }
           ] = bundle.cards_by_oracle_id["enthusiastic-mechanaut"].effects

    assert bundle.cards_by_oracle_id["enthusiastic-mechanaut-extra"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["enthusiastic-mechanaut-wrong-keyword"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["enthusiastic-mechanaut-wrong-stats"].support_status ==
             :unsupported
  end

  test "build/2 includes exact Transcendent Envoy cost-reducer capabilities" do
    snapshots = [
      snapshot("transcendent-envoy", "Transcendent Envoy",
        layout: "normal",
        type_line: "Enchantment Creature — Griffin",
        card_types: ["Enchantment", "Creature"],
        subtypes: ["Griffin"],
        keywords: ["Flying"],
        mana_costs: ["{1}{W}"],
        oracle_text: "Flying\nAura spells you cast cost {1} less to cast.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Transcendent Envoy",
            oracle_text: "Flying\nAura spells you cast cost {1} less to cast."
          }
        ],
        power: "1",
        toughness: "2"
      ),
      snapshot("transcendent-envoy-extra", "Transcendent Envoy",
        layout: "normal",
        type_line: "Enchantment Creature — Griffin",
        card_types: ["Enchantment", "Creature"],
        subtypes: ["Griffin"],
        keywords: ["Flying"],
        mana_costs: ["{1}{W}"],
        oracle_text:
          "Flying\nAura spells you cast cost {1} less to cast.\nWhenever you cast an Aura spell, draw a card.",
        power: "1",
        toughness: "2"
      ),
      snapshot("transcendent-envoy-wrong-keyword", "Transcendent Envoy",
        layout: "normal",
        type_line: "Enchantment Creature — Griffin",
        card_types: ["Enchantment", "Creature"],
        subtypes: ["Griffin"],
        keywords: [],
        mana_costs: ["{1}{W}"],
        oracle_text: "Flying\nAura spells you cast cost {1} less to cast.",
        power: "1",
        toughness: "2"
      ),
      snapshot("transcendent-envoy-wrong-stats", "Transcendent Envoy",
        layout: "normal",
        type_line: "Enchantment Creature — Griffin",
        card_types: ["Enchantment", "Creature"],
        subtypes: ["Griffin"],
        keywords: ["Flying"],
        mana_costs: ["{1}{W}"],
        oracle_text: "Flying\nAura spells you cast cost {1} less to cast.",
        power: "2",
        toughness: "2"
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "aura-reducers-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "transcendent-envoy-extra",
               "transcendent-envoy-wrong-keyword",
               "transcendent-envoy-wrong-stats"
             ])

    assert [
             %{type: :keyword_ability, keyword: :flying}
           ] = bundle.cards_by_oracle_id["transcendent-envoy"].abilities

    assert bundle.cards_by_oracle_id["transcendent-envoy"].subtypes == ["Griffin"]

    assert [
             %{type: :creature_characteristics, power: "1", toughness: "2"},
             %{
               type: :cost_reduction,
               scope: :controller_aura_spells,
               amount: %{generic: 1}
             }
           ] = bundle.cards_by_oracle_id["transcendent-envoy"].effects

    assert bundle.cards_by_oracle_id["transcendent-envoy-extra"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["transcendent-envoy-wrong-keyword"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["transcendent-envoy-wrong-stats"].support_status ==
             :unsupported
  end

  test "build/2 includes exact Unwinding Clock static untap capabilities" do
    snapshots = [
      snapshot("unwinding-clock", "Unwinding Clock",
        layout: "normal",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{4}"],
        oracle_text: "Untap all artifacts you control during each other player's untap step.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Unwinding Clock",
            oracle_text: "Untap all artifacts you control during each other player's untap step."
          }
        ]
      ),
      snapshot("unwinding-clock-extra", "Unwinding Clock",
        layout: "normal",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{4}"],
        oracle_text:
          "Untap all artifacts you control during each other player's untap step.\nDraw a card."
      ),
      snapshot("unwinding-clock-wrong-cost", "Unwinding Clock",
        layout: "normal",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{3}"],
        oracle_text: "Untap all artifacts you control during each other player's untap step."
      ),
      snapshot("unwinding-clock-wrong-type", "Unwinding Clock",
        layout: "normal",
        type_line: "Enchantment",
        card_types: ["Enchantment"],
        mana_costs: ["{4}"],
        oracle_text: "Untap all artifacts you control during each other player's untap step."
      ),
      snapshot("unwinding-clock-wrong-layout", "Unwinding Clock",
        layout: "transform",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{4}"],
        oracle_text: "Untap all artifacts you control during each other player's untap step."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "untap-v1", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "unwinding-clock-extra",
               "unwinding-clock-wrong-cost",
               "unwinding-clock-wrong-layout",
               "unwinding-clock-wrong-type"
             ])

    assert [
             %{
               type: :static_untap,
               scope: :controller_artifacts,
               timing: :each_other_player_untap_step
             }
           ] = bundle.cards_by_oracle_id["unwinding-clock"].effects

    assert bundle.cards_by_oracle_id["unwinding-clock"].abilities == []
    assert bundle.cards_by_oracle_id["unwinding-clock-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["unwinding-clock-wrong-cost"].support_status == :unsupported

    assert bundle.cards_by_oracle_id["unwinding-clock-wrong-layout"].support_status ==
             :unsupported

    assert bundle.cards_by_oracle_id["unwinding-clock-wrong-type"].support_status == :unsupported
  end

  test "build/2 includes exact Voltaic Key targeted untap capabilities" do
    snapshots = [
      snapshot("voltaic-key", "Voltaic Key",
        layout: "normal",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{1}"],
        oracle_text: "{1}, {T}: Untap target artifact.",
        face_oracle_texts: [
          %{
            index: 0,
            name: "Voltaic Key",
            oracle_text: "{1}, {T}: Untap target artifact."
          }
        ]
      ),
      snapshot("voltaic-key-extra", "Voltaic Key",
        layout: "normal",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{1}"],
        oracle_text: "{1}, {T}: Untap target artifact.\nDraw a card."
      ),
      snapshot("voltaic-key-wrong-cost", "Voltaic Key",
        layout: "normal",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{2}"],
        oracle_text: "{1}, {T}: Untap target artifact."
      ),
      snapshot("voltaic-key-wrong-target", "Voltaic Key",
        layout: "normal",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{1}"],
        oracle_text: "{1}, {T}: Untap target permanent."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "untap-v2", initial_capabilities?: true)

    assert MapSet.new(bundle.unsupported_card_ids) ==
             MapSet.new([
               "voltaic-key-extra",
               "voltaic-key-wrong-cost",
               "voltaic-key-wrong-target"
             ])

    assert [
             %{
               type: :activated_ability,
               timing: :activated,
               cost: %{tap: true, mana: %{generic: 1}},
               effects: [%{type: :untap, target: :artifact}]
             }
           ] = bundle.cards_by_oracle_id["voltaic-key"].abilities

    assert bundle.cards_by_oracle_id["voltaic-key"].effects == []
    assert bundle.cards_by_oracle_id["voltaic-key-extra"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["voltaic-key-wrong-cost"].support_status == :unsupported
    assert bundle.cards_by_oracle_id["voltaic-key-wrong-target"].support_status == :unsupported
  end

  test "build/2 includes ordinary no-text permanent provider capabilities" do
    snapshots = [
      snapshot("textless-creature", "Textless Creature",
        layout: "normal",
        type_line: "Artifact Creature - Construct",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Construct"],
        mana_costs: ["{0}"],
        power: "1",
        toughness: "1"
      ),
      snapshot("textless-artifact", "Textless Artifact",
        layout: "normal",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{0}"]
      ),
      snapshot("textless-enchantment", "Textless Enchantment",
        layout: "normal",
        type_line: "Enchantment",
        card_types: ["Enchantment"],
        mana_costs: ["{1}{W}"]
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "permanent-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == []

    assert [
             %{
               type: :creature_characteristics,
               power: "1",
               toughness: "1"
             }
           ] = bundle.cards_by_oracle_id["textless-creature"].effects

    assert bundle.cards_by_oracle_id["textless-artifact"].support_status == :supported
    assert bundle.cards_by_oracle_id["textless-artifact"].effects == []
    assert bundle.cards_by_oracle_id["textless-enchantment"].support_status == :supported
    assert bundle.cards_by_oracle_id["textless-enchantment"].effects == []
  end

  test "build/2 includes conservative combat keyword creature capabilities" do
    snapshots = [
      snapshot("flying-creature", "Flying Creature",
        layout: "normal",
        type_line: "Creature - Griffin",
        face_names: ["Flying Creature"],
        face_oracle_texts: [%{index: 0, name: "Flying Creature", oracle_text: "Flying"}],
        card_types: ["Creature"],
        subtypes: ["Griffin"],
        mana_costs: ["{2}{W}"],
        oracle_text: "Flying",
        keywords: ["Flying"],
        power: "2",
        toughness: "2"
      ),
      snapshot("vigilant-flyer", "Vigilant Flyer",
        layout: "normal",
        type_line: "Artifact Creature - Construct",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Construct"],
        mana_costs: ["{3}"],
        oracle_text: "Flying, vigilance",
        keywords: ["Flying", "Vigilance"],
        power: "3",
        toughness: "3"
      ),
      snapshot("defensive-reach", "Defensive Reach",
        layout: "normal",
        type_line: "Creature - Wall",
        card_types: ["Creature"],
        subtypes: ["Wall"],
        mana_costs: ["{1}{G}"],
        oracle_text: "Defender\nReach",
        keywords: ["Defender", "Reach"],
        power: "0",
        toughness: "4"
      )
    ]

    bundle = CapabilityBundle.build(snapshots, version: "keyword-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == []

    assert [
             %{type: :keyword_ability, keyword: :flying}
           ] = bundle.cards_by_oracle_id["flying-creature"].abilities

    assert [
             %{type: :keyword_ability, keyword: :flying},
             %{type: :keyword_ability, keyword: :vigilance}
           ] = bundle.cards_by_oracle_id["vigilant-flyer"].abilities

    assert [
             %{type: :keyword_ability, keyword: :defender},
             %{type: :keyword_ability, keyword: :reach}
           ] = bundle.cards_by_oracle_id["defensive-reach"].abilities

    assert [%{type: :creature_characteristics, power: "2", toughness: "2"}] =
             bundle.cards_by_oracle_id["flying-creature"].effects
  end

  test "build/2 includes exact simple Aura provider capabilities" do
    snapshots = [
      snapshot("simple-flight", "Simple Flight",
        layout: "normal",
        type_line: "Enchantment - Aura",
        card_types: ["Enchantment"],
        subtypes: ["Aura"],
        mana_costs: ["{1}{U}"],
        oracle_text: "Enchant creature\nEnchanted creature gets +1/+2 and has flying.",
        keywords: ["Enchant"]
      ),
      snapshot("watchful-growth", "Watchful Growth",
        layout: "normal",
        type_line: "Enchantment - Aura",
        card_types: ["Enchantment"],
        subtypes: ["Aura"],
        mana_costs: ["{G}"],
        oracle_text:
          "Enchant creature\nEnchanted creature gets +0/+1.\nEnchanted creature has vigilance.",
        keywords: ["Enchant"]
      )
    ]

    bundle = CapabilityBundle.build(snapshots, version: "auras-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == []

    assert [
             %{type: :attachment, target: :creature},
             %{
               type: :continuous_modifier,
               layer: :power_toughness,
               applies_to: :attached_host,
               power_delta: 1,
               toughness_delta: 2
             },
             %{
               type: :continuous_modifier,
               layer: :keyword,
               applies_to: :attached_host,
               add_keywords: [:flying]
             }
           ] = bundle.cards_by_oracle_id["simple-flight"].effects

    assert [
             %{type: :attachment, target: :creature},
             %{type: :continuous_modifier, power_delta: 0, toughness_delta: 1},
             %{type: :continuous_modifier, add_keywords: [:vigilance]}
           ] = bundle.cards_by_oracle_id["watchful-growth"].effects
  end

  test "build/2 includes exact self ETB draw trigger capabilities" do
    snapshots = [
      snapshot("enter-draw-artifact", "Enter Draw Artifact",
        layout: "normal",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{2}"],
        oracle_text: "When this artifact enters, draw a card.",
        face_names: ["Enter Draw Artifact"],
        face_oracle_texts: [
          %{
            index: 0,
            name: "Enter Draw Artifact",
            oracle_text: "When this artifact enters, draw a card."
          }
        ]
      ),
      snapshot("enter-draw-creature", "Enter Draw Creature",
        layout: "normal",
        type_line: "Artifact Creature - Construct",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Construct"],
        mana_costs: ["{3}"],
        oracle_text: "When this creature enters, draw two cards.",
        power: "2",
        toughness: "2"
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "triggers-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == []

    assert [
             %{
               type: :triggered_ability,
               event: :enters_battlefield,
               source: :self,
               effect: %{type: :draw_cards, amount: 1, recipient: :controller}
             }
           ] = bundle.cards_by_oracle_id["enter-draw-artifact"].abilities

    assert [
             %{
               type: :triggered_ability,
               effect: %{type: :draw_cards, amount: 2, recipient: :controller}
             }
           ] = bundle.cards_by_oracle_id["enter-draw-creature"].abilities

    assert [%{type: :creature_characteristics, power: "2", toughness: "2"}] =
             bundle.cards_by_oracle_id["enter-draw-creature"].effects
  end

  test "self ETB draw trigger provider rejects mixed or unsupported trigger text" do
    snapshots = [
      snapshot("thought-monitor", "Thought Monitor",
        layout: "normal",
        type_line: "Artifact Creature - Construct",
        card_types: ["Artifact", "Creature"],
        subtypes: ["Construct"],
        mana_costs: ["{6}{U}"],
        oracle_text: "Affinity for artifacts\nFlying\nWhen this creature enters, draw two cards.",
        keywords: ["Affinity", "Flying"],
        power: "2",
        toughness: "2"
      ),
      snapshot("target-draw", "Target Draw",
        layout: "normal",
        type_line: "Artifact",
        card_types: ["Artifact"],
        mana_costs: ["{2}"],
        oracle_text: "When this artifact enters, target player draws a card."
      ),
      snapshot("may-draw", "May Draw",
        layout: "normal",
        type_line: "Creature - Human",
        card_types: ["Creature"],
        mana_costs: ["{1}{U}"],
        oracle_text: "When this creature enters, you may draw a card.",
        power: "1",
        toughness: "1"
      ),
      snapshot("legendary-draw", "Legendary Draw",
        layout: "normal",
        type_line: "Legendary Creature - Human",
        supertypes: ["Legendary"],
        card_types: ["Creature"],
        mana_costs: ["{1}{U}"],
        oracle_text: "When this creature enters, draw a card.",
        power: "1",
        toughness: "1"
      ),
      snapshot("artifact-battle-draw", "Artifact Battle Draw",
        layout: "normal",
        type_line: "Artifact Battle",
        card_types: ["Artifact", "Battle"],
        mana_costs: ["{2}"],
        oracle_text: "When this artifact enters, draw a card."
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "triggers-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == [
             "artifact-battle-draw",
             "legendary-draw",
             "may-draw",
             "target-draw",
             "thought-monitor"
           ]
  end

  test "simple Aura provider rejects selected-like attachment cards with extra text" do
    snapshots = [
      snapshot("raffines-guidance", "Raffine's Guidance",
        layout: "normal",
        type_line: "Enchantment - Aura",
        card_types: ["Enchantment"],
        subtypes: ["Aura"],
        mana_costs: ["{W}"],
        oracle_text:
          "Enchant creature\nEnchanted creature gets +1/+1.\nYou may cast this card from your graveyard by paying {2}{W} in addition to its other costs.",
        keywords: ["Enchant"]
      ),
      snapshot("sentinels-eyes", "Sentinel's Eyes",
        layout: "normal",
        type_line: "Enchantment - Aura",
        card_types: ["Enchantment"],
        subtypes: ["Aura"],
        mana_costs: ["{W}"],
        oracle_text:
          "Enchant creature\nEnchanted creature gets +1/+1 and has vigilance.\nEscape-{W}, Exile two other cards from your graveyard.",
        keywords: ["Enchant", "Escape"]
      ),
      snapshot("pain-for-all", "Pain for All",
        layout: "normal",
        type_line: "Enchantment - Aura",
        card_types: ["Enchantment"],
        subtypes: ["Aura"],
        mana_costs: ["{1}{R}"],
        oracle_text:
          "Enchant creature you control\nWhen this Aura enters, enchanted creature deals damage equal to its power to any other target.",
        keywords: ["Enchant"]
      ),
      snapshot("spirit-mantle", "Spirit Mantle",
        layout: "normal",
        type_line: "Enchantment - Aura",
        card_types: ["Enchantment"],
        subtypes: ["Aura"],
        mana_costs: ["{1}{W}"],
        oracle_text:
          "Enchant creature\nEnchanted creature gets +1/+1 and has protection from creatures.",
        keywords: ["Enchant"]
      ),
      snapshot("fractal-harness", "Fractal Harness",
        layout: "normal",
        type_line: "Artifact - Equipment",
        card_types: ["Artifact"],
        subtypes: ["Equipment"],
        mana_costs: ["{X}{G}"],
        oracle_text:
          "When this Equipment enters, create a 0/0 green and blue Fractal creature token. Attach this Equipment to it.\nWhenever equipped creature attacks, double the number of +1/+1 counters on it.\nEquip {2}",
        keywords: ["Equip"]
      )
    ]

    bundle = CapabilityBundle.build(snapshots, version: "auras-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == [
             "fractal-harness",
             "pain-for-all",
             "raffines-guidance",
             "sentinels-eyes",
             "spirit-mantle"
           ]
  end

  test "combat keyword provider rejects unsupported keywords and extra text" do
    snapshots = [
      snapshot("haste-creature", "Haste Creature",
        layout: "normal",
        card_types: ["Creature"],
        mana_costs: ["{1}{R}"],
        oracle_text: "Haste",
        keywords: ["Haste"],
        power: "2",
        toughness: "2"
      ),
      snapshot("trample-creature", "Trample Creature",
        layout: "normal",
        card_types: ["Creature"],
        mana_costs: ["{3}{G}"],
        oracle_text: "Trample",
        keywords: ["Trample"],
        power: "4",
        toughness: "4"
      ),
      snapshot("cost-reducer", "Cost Reducer",
        layout: "normal",
        type_line: "Artifact Creature - Goblin Artificer",
        card_types: ["Artifact", "Creature"],
        mana_costs: ["{U}{R}"],
        oracle_text: "Flying\nArtifact spells you cast cost {1} less to cast.",
        keywords: ["Flying"],
        power: "2",
        toughness: "2"
      ),
      snapshot("keywordless-text", "Keywordless Text",
        layout: "normal",
        card_types: ["Creature"],
        mana_costs: ["{2}{W}"],
        oracle_text: "Flying",
        keywords: [],
        power: "2",
        toughness: "2"
      ),
      snapshot("legendary-flyer", "Legendary Flyer",
        layout: "normal",
        supertypes: ["Legendary"],
        card_types: ["Creature"],
        mana_costs: ["{2}{W}"],
        oracle_text: "Flying",
        keywords: ["Flying"],
        power: "2",
        toughness: "2"
      )
    ]

    bundle = CapabilityBundle.build(snapshots, version: "keyword-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == [
             "cost-reducer",
             "haste-creature",
             "keywordless-text",
             "legendary-flyer",
             "trample-creature"
           ]
  end

  test "ordinary no-text permanent provider rejects unmodeled permanent shapes" do
    snapshots = [
      snapshot("rules-text", "Rules Text Creature",
        layout: "normal",
        card_types: ["Creature"],
        oracle_text: "Flying",
        power: "2",
        toughness: "2"
      ),
      snapshot("keyword-creature", "Keyword Creature",
        layout: "normal",
        card_types: ["Creature"],
        keywords: ["Flying"],
        power: "2",
        toughness: "2"
      ),
      snapshot("variable-creature", "Variable Creature",
        layout: "normal",
        card_types: ["Creature"],
        mana_costs: ["{2}"],
        power: "*",
        toughness: "2"
      ),
      snapshot("costless-creature", "Costless Creature",
        layout: "normal",
        card_types: ["Creature"],
        power: "2",
        toughness: "2"
      ),
      snapshot("two-face-creature", "Two Face Creature",
        layout: "normal",
        face_names: ["Front", "Back"],
        face_oracle_texts: [
          %{index: 0, name: "Front", oracle_text: nil},
          %{index: 1, name: "Back", oracle_text: nil}
        ],
        card_types: ["Creature"],
        mana_costs: ["{2}"],
        power: "2",
        toughness: "2"
      ),
      snapshot("blank-aura", "Blank Aura",
        layout: "normal",
        card_types: ["Enchantment"],
        mana_costs: ["{2}"],
        subtypes: ["Aura"]
      ),
      snapshot("blank-equipment", "Blank Equipment",
        layout: "normal",
        card_types: ["Artifact"],
        mana_costs: ["{2}"],
        subtypes: ["Equipment"]
      ),
      snapshot("blank-fortification", "Blank Fortification",
        layout: "normal",
        card_types: ["Artifact"],
        mana_costs: ["{2}"],
        subtypes: ["Fortification"]
      ),
      snapshot("blank-legendary", "Blank Legendary",
        layout: "normal",
        supertypes: ["Legendary"],
        card_types: ["Artifact"],
        mana_costs: ["{2}"]
      ),
      snapshot("blank-vehicle", "Blank Vehicle",
        layout: "normal",
        card_types: ["Artifact"],
        mana_costs: ["{2}"],
        subtypes: ["Vehicle"]
      ),
      snapshot("blank-walker", "Blank Walker",
        layout: "normal",
        card_types: ["Planeswalker"],
        mana_costs: ["{2}"],
        loyalty: "3"
      ),
      snapshot("blank-battle", "Blank Battle",
        layout: "normal",
        card_types: ["Battle"],
        mana_costs: ["{2}"],
        defense: "3"
      ),
      snapshot("artifact-battle", "Artifact Battle",
        layout: "normal",
        card_types: ["Artifact", "Battle"],
        mana_costs: ["{2}"]
      ),
      snapshot("artifact-walker", "Artifact Walker",
        layout: "normal",
        card_types: ["Artifact", "Planeswalker"],
        mana_costs: ["{2}"]
      ),
      snapshot("artifact-land", "Artifact Land",
        layout: "normal",
        card_types: ["Artifact", "Land"],
        mana_costs: ["{2}"]
      )
    ]

    bundle =
      CapabilityBundle.build(snapshots, version: "permanent-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == [
             "artifact-battle",
             "artifact-land",
             "artifact-walker",
             "blank-aura",
             "blank-battle",
             "blank-equipment",
             "blank-fortification",
             "blank-legendary",
             "blank-vehicle",
             "blank-walker",
             "costless-creature",
             "keyword-creature",
             "rules-text",
             "two-face-creature",
             "variable-creature"
           ]
  end

  test "build/2 includes target-required authored effects when target choices exist" do
    snapshots = [
      snapshot("bolt", "Lightning Bolt"),
      snapshot("murder", "Murder"),
      snapshot("counterspell", "Counterspell")
    ]

    bundle = CapabilityBundle.build(snapshots, version: "initial-v1", initial_capabilities?: true)

    assert bundle.unsupported_card_ids == []

    assert [%{type: :damage, amount: 3}] = bundle.cards_by_oracle_id["bolt"].effects
    assert bundle.cards_by_oracle_id["bolt"].support_status == :supported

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

  test "build/2 uses injected capability providers only when opted in" do
    snapshot = snapshot("registry-bolt", "Registry Bolt")

    disabled_bundle =
      CapabilityBundle.build([snapshot],
        version: "manual-v1",
        capability_providers: [__MODULE__.RegistryDamageProvider]
      )

    enabled_bundle =
      CapabilityBundle.build([snapshot],
        version: "registry-v1",
        initial_capabilities?: true,
        capability_providers: [__MODULE__.RegistryDamageProvider]
      )

    assert disabled_bundle.unsupported_card_ids == ["registry-bolt"]
    assert disabled_bundle.cards_by_oracle_id["registry-bolt"].support_status == :unsupported

    assert enabled_bundle.unsupported_card_ids == []
    assert enabled_bundle.cards_by_oracle_id["registry-bolt"].support_status == :supported

    assert [%{type: :damage, amount: 2, target: :any_target}] =
             enabled_bundle.cards_by_oracle_id["registry-bolt"].effects
  end

  test "build/2 validates provider-authored supported capabilities" do
    snapshot = snapshot("invalid-provider", "Invalid Provider")

    bundle =
      CapabilityBundle.build([snapshot],
        version: "registry-v1",
        initial_capabilities?: true,
        capability_providers: [__MODULE__.InvalidShapeProvider]
      )

    capability = bundle.cards_by_oracle_id["invalid-provider"]

    assert bundle.unsupported_card_ids == ["invalid-provider"]
    assert capability.support_status == :unsupported
    assert capability.effects == []
    assert :invalid_capability_schema in capability.unsupported_reasons
  end

  test "build/2 keeps provider conflicts unsupported instead of picking a winner" do
    snapshot = snapshot("conflict", "Conflicted Spell")

    bundle =
      CapabilityBundle.build([snapshot],
        version: "registry-v1",
        initial_capabilities?: true,
        capability_providers: [__MODULE__.ConflictDamageProvider, __MODULE__.ConflictDrawProvider]
      )

    capability = bundle.cards_by_oracle_id["conflict"]

    assert bundle.unsupported_card_ids == ["conflict"]
    assert capability.support_status == :unsupported
    assert capability.effects == []
    assert capability.unsupported_reasons == [:capability_provider_conflict]
  end

  test "build/2 keeps provider identity mismatches unsupported for the original snapshot" do
    snapshot = snapshot("identity", "Identity Mismatch")

    bundle =
      CapabilityBundle.build([snapshot],
        version: "registry-v1",
        initial_capabilities?: true,
        capability_providers: [__MODULE__.IdentityMismatchProvider]
      )

    capability = bundle.cards_by_oracle_id["identity"]

    assert bundle.unsupported_card_ids == ["identity"]
    refute Map.has_key?(bundle.cards_by_oracle_id, "wrong-card")
    assert capability.support_status == :unsupported
    assert capability.oracle_card_id == "identity"
    assert capability.effects == []
    assert capability.unsupported_reasons == [:capability_provider_identity_mismatch]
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

  test "validates currently executable ability and effect shapes" do
    capability = %CardCapability{
      oracle_card_id: "valid",
      name: "Valid Capability",
      support_status: :supported,
      abilities: [
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [
            %{color: :choice, choices: ["W", "U"], amount: 1}
          ]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [
            %{color: :opponent_land_choice, amount: 1}
          ]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true, mana: %{generic: 1}, life: 1},
          produces: [
            %{
              color: "C",
              amount: 1,
              restriction: %{type: :cast_card_type, card_types: ["Artifact"]}
            }
          ]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
          effects: [%{type: :damage, amount: 1, recipient: :controller}]
        },
        %{
          type: :keyword_ability,
          keyword: :flying
        },
        %{
          type: :triggered_ability,
          event: :enters_battlefield,
          source: :self,
          effect: %{type: :draw_cards, amount: 1, recipient: :controller}
        },
        %{
          type: :activated_ability,
          timing: :activated,
          zone: :hand,
          cost: %{discard_self: true, mana: %{generic: 2}},
          effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
        }
      ],
      effects: [
        %{type: :creature_characteristics, power: "2", toughness: "2"},
        %{type: :enters_tapped},
        %{
          type: :continuous_modifier,
          layer: :power_toughness,
          duration: :static,
          applies_to: :attached_host,
          power_delta: 1,
          toughness_delta: 1
        },
        %{
          type: :continuous_modifier,
          layer: :keyword,
          duration: :static,
          applies_to: :attached_host,
          add_keywords: [:flying, :vigilance]
        },
        %{type: :attachment, target: :creature},
        %{type: :draw_cards, amount: 2, recipient: :controller},
        %{type: :damage, amount: 3, target: :any_target},
        %{type: :dynamic_damage, amount: :creatures_on_battlefield, scope: :all_creatures},
        %{type: :destroy, target: :creature},
        %{type: :destroy_all_creatures, scope: :unenchanted_creatures, regeneration: :prevented},
        %{type: :counter_spell, target: :spell},
        %{type: :no_maximum_hand_size},
        %{type: :indestructible},
        %{
          type: :search_library_to_battlefield,
          selector: %{type: :land_subtype, land_subtypes: ["Forest"]},
          enters: :untapped,
          shuffle: true
        },
        %{
          type: :cost_reduction,
          scope: :controller_artifact_spells,
          amount: %{generic: 1}
        }
      ]
    }

    assert :ok = CapabilitySchema.validate(capability)
  end

  test "validates cost-reduction effects as closed executable shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-cost-reducer",
      name: "Invalid Cost Reducer Capability",
      support_status: :supported,
      effects: [
        %{
          type: :cost_reduction,
          scope: :controller_artifact_spells,
          amount: %{generic: 1},
          applies_to: :all_spells
        },
        %{type: :cost_reduction, scope: :controller_spells, amount: %{generic: 1}},
        %{type: :cost_reduction, scope: :controller_artifact_spells, amount: %{generic: 0}},
        %{type: :cost_reduction, scope: :controller_artifact_spells, amount: %{colorless: 1}}
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :effects, index: 0, reason: :unsupported_cost_reduction_shape} in errors
    assert %{field: :effects, index: 1, reason: :unsupported_cost_reduction_scope} in errors
    assert %{field: :effects, index: 2, reason: :invalid_cost_reduction_amount} in errors
    assert %{field: :effects, index: 3, reason: :invalid_cost_reduction_amount} in errors
  end

  test "validates top-level library search effects as closed Forest-search spell shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-forest-search",
      name: "Invalid Forest Search Capability",
      support_status: :supported,
      abilities: [],
      effects: [
        %{
          type: :search_library_to_battlefield,
          selector: %{type: :basic_land},
          enters: :untapped,
          shuffle: true
        },
        %{
          type: :search_library_to_battlefield,
          selector: %{type: :land_subtype, land_subtypes: ["Forest"]},
          enters: :tapped,
          shuffle: true
        },
        %{
          type: :search_library_to_battlefield,
          selector: %{type: :land_subtype, land_subtypes: ["Forest"]},
          enters: :untapped,
          shuffle: false
        },
        %{
          type: :search_library_to_battlefield,
          selector: %{type: :land_subtype, land_subtypes: ["Plains", "Island"]},
          enters: :untapped,
          shuffle: true
        },
        %{
          type: :search_library_to_battlefield,
          selector: %{type: :land_subtype, land_subtypes: ["Forest"]},
          enters: :untapped,
          shuffle: true,
          untap_if: %{type: :controller_controls_lands, min_lands: 4}
        }
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)

    for index <- 0..4 do
      assert %{
               field: :effects,
               index: index,
               reason: :unsupported_search_library_to_battlefield_shape
             } in errors
    end
  end

  test "validates static artifact untap effects as closed executable shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-static-untap",
      name: "Invalid Static Untap Capability",
      support_status: :supported,
      effects: [
        %{
          type: :static_untap,
          scope: :controller_artifacts,
          timing: :each_other_player_untap_step,
          applies_to: :all_permanents
        },
        %{
          type: :static_untap,
          scope: :controller_permanents,
          timing: :each_other_player_untap_step
        },
        %{type: :static_untap, scope: :controller_artifacts, timing: :controller_untap_step}
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :effects, index: 0, reason: :unsupported_static_untap_shape} in errors
    assert %{field: :effects, index: 1, reason: :unsupported_static_untap_scope} in errors
    assert %{field: :effects, index: 2, reason: :unsupported_static_untap_timing} in errors
  end

  test "validates no-maximum-hand-size effects as closed executable shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-hand-size",
      name: "Invalid Hand Size Capability",
      support_status: :supported,
      effects: [
        %{type: :no_maximum_hand_size, applies_to: :controller}
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :effects, index: 0, reason: :unsupported_no_maximum_hand_size_shape} in errors
  end

  test "validates dynamic damage effects as closed executable shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-dynamic-damage",
      name: "Invalid Dynamic Damage Capability",
      support_status: :supported,
      effects: [
        %{
          type: :dynamic_damage,
          amount: :creatures_on_battlefield,
          scope: :all_creatures,
          target: :creature
        },
        %{type: :dynamic_damage, amount: 3, scope: :all_creatures},
        %{type: :dynamic_damage, amount: :creatures_on_battlefield, scope: :target_creature}
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :effects, index: 0, reason: :unsupported_dynamic_damage_shape} in errors
    assert %{field: :effects, index: 1, reason: :invalid_dynamic_damage_amount} in errors
    assert %{field: :effects, index: 2, reason: :invalid_dynamic_damage_scope} in errors
  end

  test "validates self ETB draw triggered abilities as closed executable shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-trigger",
      name: "Invalid Trigger Capability",
      support_status: :supported,
      abilities: [
        %{
          type: :triggered_ability,
          event: :dies,
          source: :self,
          effect: %{type: :draw_cards, amount: 1, recipient: :controller}
        },
        %{
          type: :triggered_ability,
          event: :enters_battlefield,
          source: :another_permanent,
          effect: %{type: :draw_cards, amount: 1, recipient: :controller}
        },
        %{
          type: :triggered_ability,
          event: :enters_battlefield,
          source: :self,
          effect: %{type: :damage, amount: 1, target: :any_target}
        },
        %{
          type: :triggered_ability,
          event: :enters_battlefield,
          source: :self,
          effect: %{type: :draw_cards, amount: 1, recipient: :controller},
          optional?: true
        }
      ],
      effects: []
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :abilities, index: 0, reason: :unsupported_trigger_event} in errors
    assert %{field: :abilities, index: 1, reason: :unsupported_trigger_source} in errors
    assert %{field: :abilities, index: 2, reason: :unsupported_trigger_effect} in errors
    assert %{field: :abilities, index: 3, reason: :unsupported_triggered_ability_shape} in errors
  end

  test "validates scry effects as closed scry-one shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-scry",
      name: "Invalid Scry Capability",
      support_status: :supported,
      abilities: [
        %{
          type: :triggered_ability,
          event: :enters_battlefield,
          source: :self,
          effect: %{type: :scry, amount: 2}
        },
        %{
          type: :triggered_ability,
          event: :enters_battlefield,
          source: :self,
          effect: %{type: :scry, amount: 1, optional?: true}
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, mana: %{generic: 4}},
          effects: [%{type: :scry, amount: 2}]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, mana: %{generic: 4}},
          effects: [%{type: :scry, amount: 1, optional?: true}]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true},
          effects: [%{type: :scry, amount: 1}]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, mana: nil},
          effects: [%{type: :scry, amount: 1}]
        }
      ],
      effects: [
        %{type: :scry, amount: 2},
        %{type: :scry, amount: 1, optional?: true}
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :abilities, index: 0, reason: :unsupported_trigger_effect} in errors
    assert %{field: :abilities, index: 1, reason: :unsupported_trigger_effect} in errors
    assert %{field: :abilities, index: 2, reason: :invalid_activated_ability_effect} in errors
    assert %{field: :abilities, index: 3, reason: :invalid_activated_ability_effect} in errors
    assert %{field: :abilities, index: 4, reason: :invalid_activated_ability_cost} in errors
    assert %{field: :abilities, index: 5, reason: :invalid_activated_ability_cost} in errors
    assert %{field: :effects, index: 0, reason: :unsupported_scry_amount} in errors
    assert %{field: :effects, index: 1, reason: :unsupported_scry_shape} in errors
  end

  test "validates graveyard exile effects as closed target-player shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-graveyard-exile",
      name: "Invalid Graveyard Exile Capability",
      support_status: :supported,
      abilities: [
        %{
          type: :triggered_ability,
          event: :enters_battlefield,
          source: :self,
          effect: %{type: :exile_graveyard, target: :opponent}
        },
        %{
          type: :triggered_ability,
          event: :enters_battlefield,
          source: :self,
          effect: %{type: :exile_graveyard, target: :player, optional?: true}
        }
      ],
      effects: [
        %{type: :exile_graveyard, target: :opponent},
        %{type: :exile_graveyard, target: :player, optional?: true}
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :abilities, index: 0, reason: :unsupported_trigger_effect} in errors
    assert %{field: :abilities, index: 1, reason: :unsupported_trigger_effect} in errors
    assert %{field: :effects, index: 0, reason: :unsupported_exile_graveyard_target} in errors
    assert %{field: :effects, index: 1, reason: :unsupported_exile_graveyard_shape} in errors
  end

  test "validates combat keyword abilities as closed executable shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-keyword",
      name: "Invalid Keyword Capability",
      support_status: :supported,
      abilities: [
        %{type: :keyword_ability, keyword: :haste},
        %{type: :keyword_ability, keyword: :flying, duration: :until_end_of_turn}
      ],
      effects: []
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :abilities, index: 0, reason: :unsupported_keyword_ability} in errors
    assert %{field: :abilities, index: 1, reason: :unsupported_keyword_ability_shape} in errors
  end

  test "from_capabilities/2 downgrades invalid supported ability and effect shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid",
      name: "Invalid Capability",
      support_status: :supported,
      abilities: [%{type: :mana_ability, timing: :sorcery, cost: %{tap: true}, produces: []}],
      effects: [%{type: :damage, amount: 3}]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :abilities, index: 0, reason: :invalid_mana_timing} in errors
    assert %{field: :effects, index: 0, reason: :unsupported_damage_shape} in errors

    bundle = CapabilityBundle.from_capabilities([invalid], version: "validated-v1")
    capability = bundle.cards_by_oracle_id["invalid"]

    assert bundle.unsupported_card_ids == ["invalid"]
    assert capability.support_status == :unsupported
    assert capability.abilities == []
    assert capability.effects == []
    assert :invalid_capability_schema in capability.unsupported_reasons
  end

  test "validates minimal continuous modifiers as closed executable shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-modifier",
      name: "Invalid Modifier Capability",
      support_status: :supported,
      effects: [
        %{
          type: :continuous_modifier,
          layer: :copy,
          duration: :static,
          applies_to: :attached_host,
          power_delta: 1,
          toughness_delta: 1
        },
        %{
          type: :continuous_modifier,
          layer: :power_toughness,
          duration: :until_end_of_turn,
          applies_to: :attached_host,
          power_delta: 1,
          toughness_delta: 1
        },
        %{
          type: :continuous_modifier,
          layer: :power_toughness,
          duration: :static,
          applies_to: :creatures_you_control,
          power_delta: 1,
          toughness_delta: 1
        },
        %{
          type: :continuous_modifier,
          layer: :power_toughness,
          duration: :static,
          applies_to: :attached_host,
          power_delta: 0,
          toughness_delta: 0
        },
        %{
          type: :continuous_modifier,
          layer: :keyword,
          duration: :static,
          applies_to: :attached_host,
          add_keywords: [:haste]
        },
        %{
          type: :continuous_modifier,
          layer: :keyword,
          duration: :static,
          applies_to: :attached_host,
          add_keywords: []
        },
        %{
          type: :continuous_modifier,
          layer: :keyword,
          duration: :static,
          applies_to: :attached_host,
          add_keywords: [:flying],
          condition: :equipped
        }
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)

    assert %{field: :effects, index: 0, reason: :unsupported_continuous_modifier_layer} in errors

    assert %{
             field: :effects,
             index: 1,
             reason: :unsupported_continuous_modifier_duration
           } in errors

    assert %{
             field: :effects,
             index: 2,
             reason: :unsupported_continuous_modifier_application
           } in errors

    assert %{field: :effects, index: 3, reason: :empty_continuous_modifier} in errors

    assert %{
             field: :effects,
             index: 4,
             reason: :unsupported_continuous_modifier_keyword
           } in errors

    assert %{field: :effects, index: 5, reason: :empty_continuous_modifier} in errors

    assert %{
             field: :effects,
             index: 6,
             reason: :unsupported_continuous_keyword_modifier_shape
           } in errors
  end

  test "from_capabilities/2 downgrades invalid attachment and modifier records" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-attachment",
      name: "Invalid Attachment Capability",
      support_status: :supported,
      abilities: [],
      effects: [
        %{type: :attachment, target: :permanent},
        %{type: :attachment, target: :creature, timing: :enters_battlefield},
        %{type: :continuous_modifier, layer: :power_toughness}
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :effects, index: 0, reason: :unsupported_attachment_target} in errors
    assert %{field: :effects, index: 1, reason: :unsupported_attachment_shape} in errors

    assert %{
             field: :effects,
             index: 2,
             reason: :unsupported_continuous_power_toughness_modifier_shape
           } in errors

    bundle = CapabilityBundle.from_capabilities([invalid], version: "validated-v1")
    capability = bundle.cards_by_oracle_id["invalid-attachment"]

    assert bundle.unsupported_card_ids == ["invalid-attachment"]
    assert capability.support_status == :unsupported
    assert capability.effects == []
    assert :invalid_capability_schema in capability.unsupported_reasons
  end

  test "validates supported mana abilities as closed executable shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-mana",
      name: "Invalid Mana Capability",
      support_status: :supported,
      abilities: [
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: "C", amount: 1}],
          activation_limit: :once_per_turn
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: false},
          produces: [%{color: "C", amount: 1}]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true, pay_life: 1},
          produces: [%{color: "C", amount: 1}]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: "C", amount: 1, spend_only_on: :artifact_spells}]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [
            %{
              color: "C",
              amount: 1,
              restriction: %{type: :cast_card_type, card_types: []}
            }
          ]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: :choice, choices: ["W", "W"], amount: 1}]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: :choice, choices: ["W", "C"], amount: 1}]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [
            %{color: :commander_identity_choice, amount: 1},
            %{color: :choice, choices: ["W", "U"], amount: 1}
          ]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
          effects: [%{type: :damage, amount: 1, recipient: :opponent}]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
          effects: [%{type: :damage, amount: 2, recipient: :controller}]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
          effects: [%{type: :lose_life, amount: 1, recipient: :controller}]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: "C", amount: 2}],
          condition: %{type: :controller_controls_lands, min_lands: 0}
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: :opponent_land_choice, choices: ["W"], amount: 1}]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [%{color: :unknown_dynamic_choice, amount: 1}]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: [
            %{color: :opponent_land_choice, amount: 1},
            %{color: :choice, choices: ["W", "U"], amount: 1}
          ]
        },
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true, life: :commander_color_identity_count},
          produces: [%{color: "C", amount: 1}]
        }
      ],
      effects: []
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :abilities, index: 0, reason: :unsupported_mana_ability_shape} in errors
    assert %{field: :abilities, index: 1, reason: :invalid_mana_cost} in errors
    assert %{field: :abilities, index: 2, reason: :invalid_mana_cost} in errors
    assert %{field: :abilities, index: 3, reason: :invalid_mana_production} in errors
    assert %{field: :abilities, index: 4, reason: :invalid_mana_production} in errors
    assert %{field: :abilities, index: 5, reason: :invalid_mana_production} in errors
    assert %{field: :abilities, index: 6, reason: :invalid_mana_production} in errors
    assert %{field: :abilities, index: 7, reason: :unsupported_mana_choice_shape} in errors
    assert %{field: :abilities, index: 8, reason: :invalid_mana_ability_effect} in errors
    assert %{field: :abilities, index: 9, reason: :invalid_mana_ability_effect} in errors
    assert %{field: :abilities, index: 10, reason: :invalid_mana_ability_effect} in errors
    assert %{field: :abilities, index: 11, reason: :invalid_mana_ability_condition} in errors
    assert %{field: :abilities, index: 12, reason: :invalid_mana_production} in errors
    assert %{field: :abilities, index: 13, reason: :invalid_mana_production} in errors
    assert %{field: :abilities, index: 14, reason: :unsupported_mana_choice_shape} in errors
    assert %{field: :abilities, index: 15, reason: :invalid_mana_cost} in errors
  end

  test "validates supported activated abilities as closed executable shapes" do
    valid_dynamic_life = %CardCapability{
      oracle_card_id: "war-room-like",
      name: "War Room-like",
      support_status: :supported,
      abilities: [
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, mana: %{generic: 3}, life: :commander_color_identity_count},
          effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
        }
      ],
      effects: []
    }

    invalid = %CardCapability{
      oracle_card_id: "invalid-activated",
      name: "Invalid Activated Capability",
      support_status: :supported,
      abilities: [
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, sacrifice_self: true},
          effects: [
            %{
              type: :search_library_to_battlefield,
              selector: %{type: :basic_land},
              enters: :tapped,
              shuffle: true
            }
          ],
          activation_limit: :once_per_turn
        },
        %{
          type: :activated_ability,
          timing: :sorcery,
          cost: %{tap: true, sacrifice_self: true},
          effects: [
            %{
              type: :search_library_to_battlefield,
              selector: %{type: :basic_land},
              enters: :tapped,
              shuffle: true
            }
          ]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true},
          effects: [
            %{
              type: :search_library_to_battlefield,
              selector: %{type: :basic_land},
              enters: :tapped,
              shuffle: true
            }
          ]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, sacrifice_self: true, pay_life: 1},
          effects: [
            %{
              type: :search_library_to_battlefield,
              selector: %{type: :basic_land},
              enters: :tapped,
              shuffle: true
            }
          ]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, sacrifice_self: true},
          effects: [
            %{
              type: :search_library_to_battlefield,
              selector: %{type: :land_subtype, land_subtypes: ["Swamp", "Forest"]},
              enters: :tapped,
              shuffle: true
            }
          ]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, sacrifice_self: true},
          effects: [
            %{
              type: :search_library_to_battlefield,
              selector: %{type: :land_subtype, land_subtypes: ["Island"]},
              enters: :tapped,
              shuffle: true
            }
          ]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, sacrifice_self: true},
          effects: [
            %{
              type: :search_library_to_battlefield,
              selector: %{type: :basic_land},
              enters: :tapped,
              shuffle: false
            }
          ]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, sacrifice_self: true},
          effects: [
            %{
              type: :search_library_to_battlefield,
              selector: %{type: :basic_land},
              enters: :tapped,
              shuffle: true,
              untap_if: %{type: :controller_controls_lands, min_lands: 0}
            }
          ]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          zone: :graveyard,
          cost: %{discard_self: true, mana: %{generic: 2}},
          effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          zone: :hand,
          cost: %{tap: true, discard_self: true, mana: %{generic: 2}},
          effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          zone: :hand,
          cost: %{mana: %{generic: 2}},
          effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{discard_self: true, mana: %{generic: 2}},
          effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          zone: :hand,
          cost: %{discard_self: true},
          effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          zone: :hand,
          cost: %{discard_self: true, mana: %{blue: 1}},
          effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
        }
      ],
      effects: []
    }

    assert :ok = CapabilitySchema.validate(valid_dynamic_life)
    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :abilities, index: 0, reason: :unsupported_activated_ability_shape} in errors
    assert %{field: :abilities, index: 1, reason: :invalid_activated_timing} in errors
    assert %{field: :abilities, index: 2, reason: :invalid_activated_ability_cost} in errors
    assert %{field: :abilities, index: 3, reason: :invalid_activated_ability_cost} in errors
    assert %{field: :abilities, index: 4, reason: :invalid_activated_ability_effect} in errors
    assert %{field: :abilities, index: 5, reason: :invalid_activated_ability_effect} in errors
    assert %{field: :abilities, index: 6, reason: :invalid_activated_ability_effect} in errors
    assert %{field: :abilities, index: 7, reason: :invalid_activated_ability_effect} in errors
    assert %{field: :abilities, index: 8, reason: :invalid_activated_zone} in errors
    assert %{field: :abilities, index: 9, reason: :invalid_activated_ability_cost} in errors
    assert %{field: :abilities, index: 10, reason: :invalid_activated_ability_cost} in errors
    assert %{field: :abilities, index: 11, reason: :invalid_activated_ability_cost} in errors
    assert %{field: :abilities, index: 12, reason: :invalid_activated_ability_cost} in errors
    assert %{field: :abilities, index: 13, reason: :invalid_activated_ability_cost} in errors
  end

  test "validates untap effects as artifact-target-only shapes" do
    valid = %CardCapability{
      oracle_card_id: "valid-untap",
      name: "Valid Untap Capability",
      support_status: :supported,
      abilities: [
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, mana: %{generic: 1}},
          effects: [%{type: :untap, target: :artifact}]
        }
      ],
      effects: [%{type: :untap, target: :artifact}]
    }

    assert :ok = CapabilitySchema.validate(valid)

    invalid = %CardCapability{
      oracle_card_id: "invalid-untap",
      name: "Invalid Untap Capability",
      support_status: :supported,
      abilities: [
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, mana: %{generic: 1}},
          effects: [%{type: :untap, target: :creature}]
        },
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{tap: true, mana: %{generic: 1}},
          effects: [%{type: :untap, target: :artifact, optional?: true}]
        }
      ],
      effects: [
        %{type: :untap, target: :creature},
        %{type: :untap, target: :artifact, optional?: true}
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :abilities, index: 0, reason: :invalid_activated_ability_effect} in errors
    assert %{field: :abilities, index: 1, reason: :invalid_activated_ability_effect} in errors
    assert %{field: :effects, index: 0, reason: :invalid_untap_target} in errors
    assert %{field: :effects, index: 1, reason: :unsupported_untap_shape} in errors
  end

  test "validates supported effects as closed executable shapes" do
    invalid = %CardCapability{
      oracle_card_id: "invalid-effects",
      name: "Invalid Effect Capability",
      support_status: :supported,
      abilities: [],
      effects: [
        %{type: :creature_characteristics, power: "*", toughness: "2"},
        %{type: :enters_tapped, unless: :condition},
        %{type: :draw_cards, amount: 2, recipient: :controller, optional?: true},
        %{type: :damage, amount: 3, target: :any_target, prevention_clause: :unmodeled},
        %{type: :destroy, target: :creature, condition: :nonblack},
        %{type: :destroy_all_creatures, scope: :all_creatures, condition: :nonartifact},
        %{type: :counter_spell, target: :spell, unless_pays: 3},
        %{type: :indestructible, duration: :until_end_of_turn}
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :effects, index: 0, reason: :invalid_creature_characteristics} in errors
    assert %{field: :effects, index: 1, reason: :unsupported_enters_tapped_shape} in errors
    assert %{field: :effects, index: 2, reason: :unsupported_draw_cards_shape} in errors
    assert %{field: :effects, index: 3, reason: :unsupported_damage_shape} in errors
    assert %{field: :effects, index: 4, reason: :unsupported_destroy_shape} in errors

    assert %{field: :effects, index: 5, reason: :unsupported_destroy_all_creatures_shape} in errors

    assert %{field: :effects, index: 6, reason: :unsupported_counter_spell_shape} in errors
    assert %{field: :effects, index: 7, reason: :unsupported_indestructible_shape} in errors
  end

  test "validates target-opponent draw effects as closed executable shapes" do
    valid = %CardCapability{
      oracle_card_id: "secret-rendezvous-like",
      name: "Secret Rendezvous-like",
      support_status: :supported,
      abilities: [],
      effects: [
        %{type: :draw_cards, amount: 3, recipient: :controller},
        %{type: :draw_cards, amount: 3, recipient: :target_player, target: :opponent_player}
      ]
    }

    valid_x = %CardCapability{
      oracle_card_id: "stroke-like",
      name: "Stroke-like",
      support_status: :supported,
      abilities: [],
      effects: [
        %{type: :draw_cards, amount: :x, recipient: :target_player, target: :player}
      ]
    }

    invalid = %CardCapability{
      oracle_card_id: "invalid-target-draw",
      name: "Invalid Target Draw",
      support_status: :supported,
      abilities: [],
      effects: [
        %{type: :draw_cards, amount: 3, recipient: :target_player},
        %{type: :draw_cards, amount: 3, recipient: :target_player, target: :player},
        %{type: :draw_cards, amount: :x, recipient: :target_player, target: :opponent_player},
        %{
          type: :draw_cards,
          amount: 3,
          recipient: :controller,
          target: :opponent_player
        }
      ]
    }

    assert :ok = CapabilitySchema.validate(valid)
    assert :ok = CapabilitySchema.validate(valid_x)

    assert {:error, errors} = CapabilitySchema.validate(invalid)
    assert %{field: :effects, index: 0, reason: :invalid_draw_recipient} in errors
    assert %{field: :effects, index: 1, reason: :invalid_draw_amount} in errors
    assert %{field: :effects, index: 2, reason: :invalid_draw_amount} in errors
    assert %{field: :effects, index: 3, reason: :invalid_draw_recipient} in errors
  end

  test "rejects X target-player draw effects inside ability contexts" do
    activated = %CardCapability{
      oracle_card_id: "activated-x-draw",
      name: "Activated X Draw",
      support_status: :supported,
      abilities: [
        %{
          type: :activated_ability,
          timing: :activated,
          cost: %{mana: %{generic: 1, blue: 1}},
          effects: [
            %{type: :draw_cards, amount: :x, recipient: :target_player, target: :player}
          ]
        }
      ],
      effects: []
    }

    triggered = %CardCapability{
      oracle_card_id: "triggered-x-draw",
      name: "Triggered X Draw",
      support_status: :supported,
      abilities: [
        %{
          type: :triggered_ability,
          event: :enters_battlefield,
          source: :self,
          effect: %{type: :draw_cards, amount: :x, recipient: :target_player, target: :player}
        }
      ],
      effects: []
    }

    assert {:error, [%{field: :abilities, index: 0, reason: :invalid_activated_ability_effect}]} =
             CapabilitySchema.validate(activated)

    assert {:error, [%{field: :abilities, index: 0, reason: :unsupported_trigger_effect}]} =
             CapabilitySchema.validate(triggered)
  end

  test "validates conditional tapped-entry effects as closed executable shapes" do
    valid = %CardCapability{
      oracle_card_id: "check-land",
      name: "Check Land",
      support_status: :supported,
      abilities: [],
      effects: [
        %{
          type: :enters_tapped_unless_controller_controls_land_subtype,
          land_subtypes: ["Plains", "Island"]
        },
        %{
          type: :enters_tapped_unless_controller_controls_basic_lands,
          min_lands: 2
        },
        %{
          type: :enters_tapped_unless_controller_controls_other_lands,
          min_lands: 2
        },
        %{
          type: :enters_tapped_unless_opponents_control_lands,
          min_lands: 8
        },
        %{
          type: :enters_tapped_unless_reveals_land_subtype,
          land_subtypes: ["Plains", "Swamp"]
        }
      ]
    }

    assert :ok = CapabilitySchema.validate(valid)

    invalid = %CardCapability{
      oracle_card_id: "invalid-check-land",
      name: "Invalid Check Land",
      support_status: :supported,
      abilities: [],
      effects: [
        %{type: :enters_tapped_unless_controller_controls_land_subtype, land_subtypes: []},
        %{
          type: :enters_tapped_unless_controller_controls_land_subtype,
          land_subtypes: ["Plains", "Gate"]
        },
        %{
          type: :enters_tapped_unless_controller_controls_land_subtype,
          land_subtypes: ["Plains", "Island"],
          optional?: true
        },
        %{type: :enters_tapped_unless_controller_controls_basic_lands, min_lands: 0},
        %{type: :enters_tapped_unless_controller_controls_basic_lands, min_lands: 1},
        %{type: :enters_tapped_unless_controller_controls_basic_lands, min_lands: 3},
        %{type: :enters_tapped_unless_controller_controls_basic_lands, min_lands: "2"},
        %{
          type: :enters_tapped_unless_controller_controls_basic_lands,
          min_lands: 2,
          optional?: true
        },
        %{type: :enters_tapped_unless_controller_controls_other_lands, min_lands: 0},
        %{type: :enters_tapped_unless_controller_controls_other_lands, min_lands: 1},
        %{type: :enters_tapped_unless_controller_controls_other_lands, min_lands: 3},
        %{type: :enters_tapped_unless_controller_controls_other_lands, min_lands: "2"},
        %{
          type: :enters_tapped_unless_controller_controls_other_lands,
          min_lands: 2,
          optional?: true
        },
        %{type: :enters_tapped_unless_opponents_control_lands, min_lands: 0},
        %{type: :enters_tapped_unless_opponents_control_lands, min_lands: 7},
        %{type: :enters_tapped_unless_opponents_control_lands, min_lands: 9},
        %{type: :enters_tapped_unless_opponents_control_lands, min_lands: "8"},
        %{
          type: :enters_tapped_unless_opponents_control_lands,
          min_lands: 8,
          optional?: true
        },
        %{type: :enters_tapped_unless_reveals_land_subtype, land_subtypes: []},
        %{
          type: :enters_tapped_unless_reveals_land_subtype,
          land_subtypes: ["Plains", "Gate"]
        },
        %{
          type: :enters_tapped_unless_reveals_land_subtype,
          land_subtypes: ["Plains", "Swamp"],
          optional?: true
        }
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)

    assert %{field: :effects, index: 0, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 1, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 2, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 3, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 4, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 5, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 6, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 7, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 8, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 9, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 10, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 11, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 12, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 13, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 14, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 15, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 16, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 17, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 18, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 19, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 20, reason: :unsupported_conditional_enters_tapped_shape} in errors
  end

  test "validates pay-life tapped-entry effects as closed executable shapes" do
    valid = %CardCapability{
      oracle_card_id: "shock-land",
      name: "Shock Land",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :enters_tapped_unless_pays_life, life: 2}]
    }

    assert :ok = CapabilitySchema.validate(valid)

    invalid = %CardCapability{
      oracle_card_id: "invalid-shock-land",
      name: "Invalid Shock Land",
      support_status: :supported,
      abilities: [],
      effects: [
        %{type: :enters_tapped_unless_pays_life, life: 1},
        %{type: :enters_tapped_unless_pays_life, life: 3},
        %{type: :enters_tapped_unless_pays_life, life: "2"},
        %{type: :enters_tapped_unless_pays_life, life: 2, optional?: true}
      ]
    }

    assert {:error, errors} = CapabilitySchema.validate(invalid)

    assert %{field: :effects, index: 0, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 1, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 2, reason: :unsupported_conditional_enters_tapped_shape} in errors

    assert %{field: :effects, index: 3, reason: :unsupported_conditional_enters_tapped_shape} in errors
  end

  test "requires regeneration marker for unenchanted creature sweepers" do
    invalid = %CardCapability{
      oracle_card_id: "missing-regeneration-marker",
      name: "Missing Regeneration Marker",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :destroy_all_creatures, scope: :unenchanted_creatures}]
    }

    assert {:error,
            [%{field: :effects, index: 0, reason: :invalid_destroy_all_creatures_regeneration}]} =
             CapabilitySchema.validate(invalid)
  end

  test "validates targeted destroy target kinds as closed executable shapes" do
    valid = %CardCapability{
      oracle_card_id: "fracture-like",
      name: "Fracture-like",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :destroy, target: :artifact_enchantment_or_planeswalker}]
    }

    invalid = %CardCapability{
      oracle_card_id: "generic-permanent-removal",
      name: "Generic Permanent Removal",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :destroy, target: :permanent}]
    }

    assert :ok = CapabilitySchema.validate(valid)

    assert {:error, [%{field: :effects, index: 0, reason: :invalid_destroy_target}]} =
             CapabilitySchema.validate(invalid)
  end

  test "validates targeted exile target kinds and life-gain rider as closed executable shapes" do
    valid_simple_exile = %CardCapability{
      oracle_card_id: "creature-exile",
      name: "Creature Exile",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :exile, target: :creature}]
    }

    valid_exile_with_life = %CardCapability{
      oracle_card_id: "swords-like",
      name: "Swords-like",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :exile, target: :creature, target_controller_gains_life: :power}]
    }

    valid_nonland_permanent_exile = %CardCapability{
      oracle_card_id: "anguished-like",
      name: "Anguished-like",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :exile, target: :nonland_permanent}]
    }

    invalid = %CardCapability{
      oracle_card_id: "invalid-exile",
      name: "Invalid Exile",
      support_status: :supported,
      abilities: [],
      effects: [
        %{type: :exile, target: :permanent},
        %{type: :exile, target: :creature, target_controller_gains_life: :toughness},
        %{type: :exile, target: :creature, controller_life_gain: :power},
        %{type: :exile, target: :nonland_permanent, target_controller_gains_life: :power}
      ]
    }

    assert :ok = CapabilitySchema.validate(valid_simple_exile)
    assert :ok = CapabilitySchema.validate(valid_exile_with_life)
    assert :ok = CapabilitySchema.validate(valid_nonland_permanent_exile)

    assert {:error, errors} = CapabilitySchema.validate(invalid)

    assert %{field: :effects, index: 0, reason: :invalid_exile_target} in errors
    assert %{field: :effects, index: 1, reason: :invalid_exile_life_gain} in errors
    assert %{field: :effects, index: 2, reason: :unsupported_exile_shape} in errors
    assert %{field: :effects, index: 3, reason: :invalid_exile_life_gain} in errors
  end

  test "validates controller life-loss effects as closed executable shapes" do
    valid = %CardCapability{
      oracle_card_id: "night-whisper-like",
      name: "Night's Whisper-like",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :lose_life, amount: 2, recipient: :controller}]
    }

    invalid_targeted = %CardCapability{
      oracle_card_id: "targeted-life-loss",
      name: "Targeted Life Loss",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :lose_life, amount: 2, recipient: :target_player}]
    }

    invalid_optional = %CardCapability{
      oracle_card_id: "optional-life-loss",
      name: "Optional Life Loss",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :lose_life, amount: 2, optional?: true, recipient: :controller}]
    }

    assert :ok = CapabilitySchema.validate(valid)

    assert {:error, [%{field: :effects, index: 0, reason: :invalid_lose_life_recipient}]} =
             CapabilitySchema.validate(invalid_targeted)

    assert {:error, [%{field: :effects, index: 0, reason: :unsupported_lose_life_shape}]} =
             CapabilitySchema.validate(invalid_optional)
  end

  test "from_capabilities/2 downgrades supported shapes with unmodeled fields" do
    invalid = %CardCapability{
      oracle_card_id: "partial",
      name: "Partial Capability",
      support_status: :supported,
      abilities: [],
      effects: [%{type: :destroy, target: :creature, condition: :nonblack}]
    }

    assert {:error, [%{reason: :unsupported_destroy_shape}]} =
             CapabilitySchema.validate(invalid)

    bundle = CapabilityBundle.from_capabilities([invalid], version: "validated-v1")
    capability = bundle.cards_by_oracle_id["partial"]

    assert bundle.unsupported_card_ids == ["partial"]
    assert capability.support_status == :unsupported
    assert capability.effects == []
    assert :invalid_capability_schema in capability.unsupported_reasons
  end

  test "from_capabilities/2 leaves unsupported records visible without schema validation" do
    unsupported = %CardCapability{
      oracle_card_id: "unsupported",
      name: "Unsupported Capability",
      support_status: :unsupported,
      effects: [%{type: :future_effect}],
      unsupported_reasons: [:capability_not_authored]
    }

    bundle = CapabilityBundle.from_capabilities([unsupported], version: "validated-v1")
    capability = bundle.cards_by_oracle_id["unsupported"]

    assert bundle.unsupported_card_ids == ["unsupported"]
    assert capability.support_status == :unsupported
    assert capability.effects == [%{type: :future_effect}]
    assert capability.unsupported_reasons == [:capability_not_authored]
  end

  defmodule RegistryDamageProvider do
    @behaviour Grimoire.Mtg.Rules.CapabilityProvider

    alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

    def for_snapshot(%CatalogCardSnapshot{name: "Registry Bolt"} = snapshot) do
      supported(snapshot,
        effects: [%{type: :damage, amount: 2, target: :any_target}]
      )
    end

    def for_snapshot(%CatalogCardSnapshot{}), do: nil

    defp supported(%CatalogCardSnapshot{} = snapshot, attrs) do
      %CardCapability{
        oracle_card_id: snapshot.oracle_card_id,
        name: snapshot.name,
        support_status: :supported,
        type_line: snapshot.type_line,
        supertypes: snapshot.supertypes,
        card_types: snapshot.card_types,
        mana_costs: snapshot.mana_costs,
        color_identity: snapshot.color_identity,
        abilities: Keyword.get(attrs, :abilities, []),
        effects: Keyword.get(attrs, :effects, [])
      }
    end
  end

  defmodule InvalidShapeProvider do
    @behaviour Grimoire.Mtg.Rules.CapabilityProvider

    alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

    def for_snapshot(%CatalogCardSnapshot{name: "Invalid Provider"} = snapshot) do
      %CardCapability{
        oracle_card_id: snapshot.oracle_card_id,
        name: snapshot.name,
        support_status: :supported,
        effects: [%{type: :destroy, target: :creature, condition: :nonblack}]
      }
    end

    def for_snapshot(%CatalogCardSnapshot{}), do: nil
  end

  defmodule ConflictDamageProvider do
    @behaviour Grimoire.Mtg.Rules.CapabilityProvider

    alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

    def for_snapshot(%CatalogCardSnapshot{name: "Conflicted Spell"} = snapshot) do
      %CardCapability{
        oracle_card_id: snapshot.oracle_card_id,
        name: snapshot.name,
        support_status: :supported,
        effects: [%{type: :damage, amount: 2, target: :any_target}]
      }
    end

    def for_snapshot(%CatalogCardSnapshot{}), do: nil
  end

  defmodule ConflictDrawProvider do
    @behaviour Grimoire.Mtg.Rules.CapabilityProvider

    alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

    def for_snapshot(%CatalogCardSnapshot{name: "Conflicted Spell"} = snapshot) do
      %CardCapability{
        oracle_card_id: snapshot.oracle_card_id,
        name: snapshot.name,
        support_status: :supported,
        effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
      }
    end

    def for_snapshot(%CatalogCardSnapshot{}), do: nil
  end

  defmodule IdentityMismatchProvider do
    @behaviour Grimoire.Mtg.Rules.CapabilityProvider

    alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

    def for_snapshot(%CatalogCardSnapshot{name: "Identity Mismatch"} = snapshot) do
      %CardCapability{
        oracle_card_id: "wrong-card",
        name: snapshot.name,
        support_status: :supported,
        effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
      }
    end

    def for_snapshot(%CatalogCardSnapshot{}), do: nil
  end

  defp filter_signature(abilities) do
    abilities
    |> Enum.map(fn %{
                     type: :mana_ability,
                     timing: :mana,
                     cost: %{tap: true, mana: cost},
                     produces: produces
                   } ->
      {cost, produced_mana_signature(produces)}
    end)
  end

  defp filter_expectation(cost_colors, outputs) do
    Enum.flat_map(cost_colors, fn cost_color ->
      Enum.map(outputs, &{%{cost_color => 1}, &1})
    end)
  end

  defp produced_mana_signature(produces) do
    Map.new(produces, fn %{color: color, amount: amount} -> {color, amount} end)
  end

  defp shock_land_oracle_text([left, right]) do
    "({T}: Add {#{left}} or {#{right}}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped."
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
