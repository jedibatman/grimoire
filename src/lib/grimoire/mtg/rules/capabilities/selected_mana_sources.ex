defmodule Grimoire.Mtg.Rules.Capabilities.SelectedManaSources do
  @moduledoc """
  Exact-name mana source capabilities for selected Commander-deck coverage.

  This provider intentionally only claims cards whose current rules text is
  fully represented by the executable mana-ability schema. Sources with
  unmodeled damage/life-loss costs, spend restrictions, arbitrary conditional
  mana, additional activated abilities, or currently unmodeled static text
  remain unsupported until the matching engine primitive exists.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @fixed_tap_sources %{
    "Ancient Den" => [%{color: "W", amount: 1}],
    "Great Furnace" => [%{color: "R", amount: 1}],
    "Seat of the Synod" => [%{color: "U", amount: 1}],
    "Tree of Tales" => [%{color: "G", amount: 1}],
    "Vault of Whispers" => [%{color: "B", amount: 1}]
  }

  @commander_identity_sources %{
    "Command Tower" => [%{color: :commander_identity_choice, amount: 1}]
  }

  @opponent_land_choice_sources %{
    "Exotic Orchard" => %{
      card_types: ["Land"],
      mana_costs: [],
      oracle_text:
        "{T}: Add one mana of any color that a land an opponent controls could produce.",
      produces: [%{color: :opponent_land_choice, amount: 1}],
      type_line: "Land"
    },
    "Fellwar Stone" => %{
      card_types: ["Artifact"],
      mana_costs: ["{2}"],
      oracle_text:
        "{T}: Add one mana of any color that a land an opponent controls could produce.",
      produces: [%{color: :opponent_land_choice, amount: 1}],
      type_line: "Artifact"
    }
  }

  @generic_cost_tap_sources %{
    "Azorius Signet" => [%{color: "W", amount: 1}, %{color: "U", amount: 1}],
    "Boros Signet" => [%{color: "R", amount: 1}, %{color: "W", amount: 1}],
    "Desolate Mire" => [%{color: "W", amount: 1}, %{color: "B", amount: 1}],
    "Dimir Signet" => [%{color: "U", amount: 1}, %{color: "B", amount: 1}],
    "Golgari Signet" => [%{color: "B", amount: 1}, %{color: "G", amount: 1}],
    "Gruul Signet" => [%{color: "R", amount: 1}, %{color: "G", amount: 1}],
    "Izzet Signet" => [%{color: "U", amount: 1}, %{color: "R", amount: 1}],
    "Orzhov Signet" => [%{color: "W", amount: 1}, %{color: "B", amount: 1}],
    "Overflowing Basin" => [%{color: "G", amount: 1}, %{color: "U", amount: 1}],
    "Rakdos Signet" => [%{color: "B", amount: 1}, %{color: "R", amount: 1}],
    "Selesnya Signet" => [%{color: "G", amount: 1}, %{color: "W", amount: 1}],
    "Simic Signet" => [%{color: "G", amount: 1}, %{color: "U", amount: 1}],
    "Viridescent Bog" => [%{color: "B", amount: 1}, %{color: "G", amount: 1}]
  }

  @creature_tap_sources %{
    "Elvish Mystic" => %{
      mana_costs: ["{G}"],
      oracle_text: "{T}: Add {G}.",
      power: "1",
      produces: [%{color: "G", amount: 1}],
      subtypes: ["Elf", "Druid"],
      toughness: "1"
    }
  }

  @static_mana_sources %{
    "Thought Vessel" => %{
      effects: [%{type: :no_maximum_hand_size}],
      mana_costs: ["{2}"],
      oracle_text: "You have no maximum hand size.\n{T}: Add {C}.",
      produces: [%{color: "C", amount: 1}],
      type_line: "Artifact"
    }
  }

  @damage_choice_artifacts %{
    "Talisman of Hierarchy" => %{
      choices: ["W", "B"],
      mana_costs: ["{2}"],
      oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {B}. This artifact deals 1 damage to you.",
      type_line: "Artifact"
    }
  }

  @static_land_mana_sources %{
    "Reliquary Tower" => %{
      effects: [%{type: :no_maximum_hand_size}],
      oracle_text: "You have no maximum hand size.\n{T}: Add {C}.",
      produces: [%{color: "C", amount: 1}],
      type_line: "Land"
    }
  }

  @war_room_sources %{
    "War Room" => %{
      oracle_text:
        "{T}: Add {C}.\n{3}, {T}, Pay life equal to the number of colors in your commanders' color identity: Draw a card.",
      produces: [%{color: "C", amount: 1}],
      type_line: "Land"
    }
  }

  @conditional_mana_lands %{
    "Temple of the False God" => %{
      condition: %{type: :controller_controls_lands, min_lands: 5},
      oracle_text: "{T}: Add {C}{C}. Activate only if you control five or more lands.",
      produces: [%{color: "C", amount: 2}],
      type_line: "Land"
    }
  }

  @tapped_choice_lands %{
    "Haunted Mire" => %{
      oracle_text: "({T}: Add {B} or {G}.)\nThis land enters tapped.",
      produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
      subtypes: ["Swamp", "Forest"],
      type_line: "Land — Swamp Forest"
    },
    "Sunlit Marsh" => %{
      oracle_text: "({T}: Add {W} or {B}.)\nThis land enters tapped.",
      produces: [%{color: :choice, choices: ["W", "B"], amount: 1}],
      subtypes: ["Plains", "Swamp"],
      type_line: "Land — Plains Swamp"
    },
    "Tangled Islet" => %{
      oracle_text: "({T}: Add {G} or {U}.)\nThis land enters tapped.",
      produces: [%{color: :choice, choices: ["G", "U"], amount: 1}],
      subtypes: ["Forest", "Island"],
      type_line: "Land — Forest Island"
    }
  }

  @shock_lands %{
    "Blood Crypt" => %{
      oracle_text:
        "({T}: Add {B} or {R}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
      produces: [%{color: :choice, choices: ["B", "R"], amount: 1}],
      subtypes: ["Swamp", "Mountain"],
      type_line: "Land — Swamp Mountain"
    },
    "Breeding Pool" => %{
      oracle_text:
        "({T}: Add {G} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
      produces: [%{color: :choice, choices: ["G", "U"], amount: 1}],
      subtypes: ["Forest", "Island"],
      type_line: "Land — Forest Island"
    },
    "Godless Shrine" => %{
      oracle_text:
        "({T}: Add {W} or {B}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
      produces: [%{color: :choice, choices: ["W", "B"], amount: 1}],
      subtypes: ["Plains", "Swamp"],
      type_line: "Land — Plains Swamp"
    },
    "Hallowed Fountain" => %{
      oracle_text:
        "({T}: Add {W} or {U}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
      produces: [%{color: :choice, choices: ["W", "U"], amount: 1}],
      subtypes: ["Plains", "Island"],
      type_line: "Land — Plains Island"
    },
    "Overgrown Tomb" => %{
      oracle_text:
        "({T}: Add {B} or {G}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
      produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
      subtypes: ["Swamp", "Forest"],
      type_line: "Land — Swamp Forest"
    },
    "Sacred Foundry" => %{
      oracle_text:
        "({T}: Add {R} or {W}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
      produces: [%{color: :choice, choices: ["R", "W"], amount: 1}],
      subtypes: ["Mountain", "Plains"],
      type_line: "Land — Mountain Plains"
    },
    "Steam Vents" => %{
      oracle_text:
        "({T}: Add {U} or {R}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
      produces: [%{color: :choice, choices: ["U", "R"], amount: 1}],
      subtypes: ["Island", "Mountain"],
      type_line: "Land — Island Mountain"
    },
    "Stomping Ground" => %{
      oracle_text:
        "({T}: Add {R} or {G}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
      produces: [%{color: :choice, choices: ["R", "G"], amount: 1}],
      subtypes: ["Mountain", "Forest"],
      type_line: "Land — Mountain Forest"
    },
    "Temple Garden" => %{
      oracle_text:
        "({T}: Add {G} or {W}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
      produces: [%{color: :choice, choices: ["G", "W"], amount: 1}],
      subtypes: ["Forest", "Plains"],
      type_line: "Land — Forest Plains"
    },
    "Watery Grave" => %{
      oracle_text:
        "({T}: Add {U} or {B}.)\nAs this land enters, you may pay 2 life. If you don't, it enters tapped.",
      produces: [%{color: :choice, choices: ["U", "B"], amount: 1}],
      subtypes: ["Island", "Swamp"],
      type_line: "Land — Island Swamp"
    }
  }

  @cycling_lands %{
    "Festering Thicket" => %{
      cycling_cost: 2,
      oracle_text:
        "({T}: Add {B} or {G}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)",
      produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
      subtypes: ["Swamp", "Forest"],
      type_line: "Land — Swamp Forest"
    },
    "Rain-Slicked Copse" => %{
      cycling_cost: 2,
      oracle_text:
        "({T}: Add {G} or {U}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)",
      produces: [%{color: :choice, choices: ["G", "U"], amount: 1}],
      subtypes: ["Forest", "Island"],
      type_line: "Land — Forest Island"
    },
    "Raugrin Triome" => %{
      cycling_cost: 3,
      oracle_text:
        "({T}: Add {U}, {R}, or {W}.)\nThis land enters tapped.\nCycling {3} ({3}, Discard this card: Draw a card.)",
      produces: [%{color: :choice, choices: ["U", "R", "W"], amount: 1}],
      subtypes: ["Island", "Mountain", "Plains"],
      type_line: "Land — Island Mountain Plains"
    },
    "Umbral Expanse" => %{
      cycling_cost: 2,
      oracle_text:
        "({T}: Add {W} or {B}.)\nThis land enters tapped.\nCycling {2} ({2}, Discard this card: Draw a card.)",
      produces: [%{color: :choice, choices: ["W", "B"], amount: 1}],
      subtypes: ["Plains", "Swamp"],
      type_line: "Land — Plains Swamp"
    }
  }

  @artifact_bridge_lands %{
    "Razortide Bridge" => %{
      oracle_text: "This land enters tapped.\nIndestructible\n{T}: Add {W} or {U}.",
      produces: [%{color: :choice, choices: ["W", "U"], amount: 1}]
    },
    "Rustvale Bridge" => %{
      oracle_text: "This land enters tapped.\nIndestructible\n{T}: Add {R} or {W}.",
      produces: [%{color: :choice, choices: ["R", "W"], amount: 1}]
    },
    "Silverbluff Bridge" => %{
      oracle_text: "This land enters tapped.\nIndestructible\n{T}: Add {U} or {R}.",
      produces: [%{color: :choice, choices: ["U", "R"], amount: 1}]
    }
  }

  @damage_choice_lands %{
    "Adarkar Wastes" => %{
      choices: ["W", "U"],
      oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {U}. This land deals 1 damage to you.",
      type_line: "Land"
    },
    "Caves of Koilos" => %{
      choices: ["W", "B"],
      oracle_text: "{T}: Add {C}.\n{T}: Add {W} or {B}. This land deals 1 damage to you.",
      type_line: "Land"
    },
    "Llanowar Wastes" => %{
      choices: ["B", "G"],
      oracle_text: "{T}: Add {C}.\n{T}: Add {B} or {G}. This land deals 1 damage to you.",
      type_line: "Land"
    },
    "Yavimaya Coast" => %{
      choices: ["G", "U"],
      oracle_text: "{T}: Add {C}.\n{T}: Add {G} or {U}. This land deals 1 damage to you.",
      type_line: "Land"
    }
  }

  @filter_lands %{
    "Cascade Bluffs" => %{
      cost_colors: ["U", "R"],
      oracle_text: "{T}: Add {C}.\n{U/R}, {T}: Add {U}{U}, {U}{R}, or {R}{R}.",
      outputs: [["U", "U"], ["U", "R"], ["R", "R"]],
      type_line: "Land"
    },
    "Fetid Heath" => %{
      cost_colors: ["W", "B"],
      oracle_text: "{T}: Add {C}.\n{W/B}, {T}: Add {W}{W}, {W}{B}, or {B}{B}.",
      outputs: [["W", "W"], ["W", "B"], ["B", "B"]],
      type_line: "Land"
    },
    "Flooded Grove" => %{
      cost_colors: ["G", "U"],
      oracle_text: "{T}: Add {C}.\n{G/U}, {T}: Add {G}{G}, {G}{U}, or {U}{U}.",
      outputs: [["G", "G"], ["G", "U"], ["U", "U"]],
      type_line: "Land"
    },
    "Rugged Prairie" => %{
      cost_colors: ["R", "W"],
      oracle_text: "{T}: Add {C}.\n{R/W}, {T}: Add {R}{R}, {R}{W}, or {W}{W}.",
      outputs: [["R", "R"], ["R", "W"], ["W", "W"]],
      type_line: "Land"
    },
    "Twilight Mire" => %{
      cost_colors: ["B", "G"],
      oracle_text: "{T}: Add {C}.\n{B/G}, {T}: Add {B}{B}, {B}{G}, or {G}{G}.",
      outputs: [["B", "B"], ["B", "G"], ["G", "G"]],
      type_line: "Land"
    }
  }

  @check_lands %{
    "Clifftop Retreat" => %{
      land_subtypes: ["Mountain", "Plains"],
      oracle_text:
        "This land enters tapped unless you control a Mountain or a Plains.\n{T}: Add {R} or {W}.",
      produces: [%{color: :choice, choices: ["R", "W"], amount: 1}],
      type_line: "Land"
    },
    "Glacial Fortress" => %{
      land_subtypes: ["Plains", "Island"],
      oracle_text:
        "This land enters tapped unless you control a Plains or an Island.\n{T}: Add {W} or {U}.",
      produces: [%{color: :choice, choices: ["W", "U"], amount: 1}],
      type_line: "Land"
    },
    "Hinterland Harbor" => %{
      land_subtypes: ["Forest", "Island"],
      oracle_text:
        "This land enters tapped unless you control a Forest or an Island.\n{T}: Add {G} or {U}.",
      produces: [%{color: :choice, choices: ["G", "U"], amount: 1}],
      type_line: "Land"
    },
    "Isolated Chapel" => %{
      land_subtypes: ["Plains", "Swamp"],
      oracle_text:
        "This land enters tapped unless you control a Plains or a Swamp.\n{T}: Add {W} or {B}.",
      produces: [%{color: :choice, choices: ["W", "B"], amount: 1}],
      type_line: "Land"
    },
    "Sulfur Falls" => %{
      land_subtypes: ["Island", "Mountain"],
      oracle_text:
        "This land enters tapped unless you control an Island or a Mountain.\n{T}: Add {U} or {R}.",
      produces: [%{color: :choice, choices: ["U", "R"], amount: 1}],
      type_line: "Land"
    },
    "Woodland Cemetery" => %{
      land_subtypes: ["Swamp", "Forest"],
      oracle_text:
        "This land enters tapped unless you control a Swamp or a Forest.\n{T}: Add {B} or {G}.",
      produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
      type_line: "Land"
    }
  }

  @basic_count_dual_lands %{
    "Eclipsed Steppe" => %{
      min_lands: 2,
      oracle_text:
        "({T}: Add {W} or {B}.)\nThis land enters tapped unless you control two or more basic lands.",
      produces: [%{color: :choice, choices: ["W", "B"], amount: 1}],
      subtypes: ["Plains", "Swamp"],
      type_line: "Land — Plains Swamp"
    },
    "Radiant Summit" => %{
      min_lands: 2,
      oracle_text:
        "({T}: Add {R} or {W}.)\nThis land enters tapped unless you control two or more basic lands.",
      produces: [%{color: :choice, choices: ["R", "W"], amount: 1}],
      subtypes: ["Mountain", "Plains"],
      type_line: "Land — Mountain Plains"
    },
    "Sodden Verdure" => %{
      min_lands: 2,
      oracle_text:
        "({T}: Add {G} or {U}.)\nThis land enters tapped unless you control two or more basic lands.",
      produces: [%{color: :choice, choices: ["G", "U"], amount: 1}],
      subtypes: ["Forest", "Island"],
      type_line: "Land — Forest Island"
    },
    "Vernal Fen" => %{
      min_lands: 2,
      oracle_text:
        "({T}: Add {B} or {G}.)\nThis land enters tapped unless you control two or more basic lands.",
      produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
      subtypes: ["Swamp", "Forest"],
      type_line: "Land — Swamp Forest"
    }
  }

  @slow_lands %{
    "Stormcarved Coast" => %{
      min_lands: 2,
      oracle_text:
        "This land enters tapped unless you control two or more other lands.\n{T}: Add {U} or {R}.",
      produces: [%{color: :choice, choices: ["U", "R"], amount: 1}],
      type_line: "Land"
    },
    "Sundown Pass" => %{
      min_lands: 2,
      oracle_text:
        "This land enters tapped unless you control two or more other lands.\n{T}: Add {R} or {W}.",
      produces: [%{color: :choice, choices: ["R", "W"], amount: 1}],
      type_line: "Land"
    }
  }

  @reveal_lands %{
    "Necroblossom Snarl" => %{
      oracle_text:
        "As this land enters, you may reveal a Swamp or Forest card from your hand. If you don't, this land enters tapped.\n{T}: Add {B} or {G}.",
      produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
      reveal_subtypes: ["Swamp", "Forest"],
      type_line: "Land"
    },
    "Shineshadow Snarl" => %{
      oracle_text:
        "As this land enters, you may reveal a Plains or Swamp card from your hand. If you don't, this land enters tapped.\n{T}: Add {W} or {B}.",
      produces: [%{color: :choice, choices: ["W", "B"], amount: 1}],
      reveal_subtypes: ["Plains", "Swamp"],
      type_line: "Land"
    },
    "Vineglimmer Snarl" => %{
      oracle_text:
        "As this land enters, you may reveal a Forest or Island card from your hand. If you don't, this land enters tapped.\n{T}: Add {G} or {U}.",
      produces: [%{color: :choice, choices: ["G", "U"], amount: 1}],
      reveal_subtypes: ["Forest", "Island"],
      type_line: "Land"
    }
  }

  @scry_lands %{
    "Temple of Enlightenment" => %{
      oracle_text:
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {W} or {U}.",
      produces: [%{color: :choice, choices: ["W", "U"], amount: 1}]
    },
    "Temple of Epiphany" => %{
      oracle_text:
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {U} or {R}.",
      produces: [%{color: :choice, choices: ["U", "R"], amount: 1}]
    },
    "Temple of Malady" => %{
      oracle_text:
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {B} or {G}.",
      produces: [%{color: :choice, choices: ["B", "G"], amount: 1}]
    },
    "Temple of Mystery" => %{
      oracle_text:
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {G} or {U}.",
      produces: [%{color: :choice, choices: ["G", "U"], amount: 1}]
    },
    "Temple of Silence" => %{
      oracle_text:
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {W} or {B}.",
      produces: [%{color: :choice, choices: ["W", "B"], amount: 1}]
    },
    "Temple of Triumph" => %{
      oracle_text:
        "This land enters tapped.\nWhen this land enters, scry 1. (Look at the top card of your library. You may put that card on the bottom.)\n{T}: Add {R} or {W}.",
      produces: [%{color: :choice, choices: ["R", "W"], amount: 1}]
    }
  }

  @campus_lands %{
    "Quandrix Campus" => %{
      oracle_text:
        "This land enters tapped.\n{T}: Add {G} or {U}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)",
      produces: [%{color: :choice, choices: ["G", "U"], amount: 1}]
    },
    "Silverquill Campus" => %{
      oracle_text:
        "This land enters tapped.\n{T}: Add {W} or {B}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)",
      produces: [%{color: :choice, choices: ["W", "B"], amount: 1}]
    },
    "Witherbloom Campus" => %{
      oracle_text:
        "This land enters tapped.\n{T}: Add {B} or {G}.\n{4}, {T}: Scry 1. (Look at the top card of your library. You may put that card on the bottom.)",
      produces: [%{color: :choice, choices: ["B", "G"], amount: 1}]
    }
  }

  @graveyard_exile_lands %{
    "Bojuka Bog" => %{
      oracle_text:
        "This land enters tapped.\nWhen this land enters, exile target player's graveyard.\n{T}: Add {B}.",
      produces: [%{color: "B", amount: 1}]
    }
  }

  @turbulent_lands %{
    "Turbulent Fen" => %{
      min_lands: 8,
      oracle_text:
        "({T}: Add {B} or {G}.)\nThis land enters tapped unless your opponents control eight or more lands.",
      produces: [%{color: :choice, choices: ["B", "G"], amount: 1}],
      subtypes: ["Swamp", "Forest"],
      type_line: "Land — Swamp Forest"
    },
    "Turbulent Moor" => %{
      min_lands: 8,
      oracle_text:
        "({T}: Add {W} or {B}.)\nThis land enters tapped unless your opponents control eight or more lands.",
      produces: [%{color: :choice, choices: ["W", "B"], amount: 1}],
      subtypes: ["Plains", "Swamp"],
      type_line: "Land — Plains Swamp"
    },
    "Turbulent Steppe" => %{
      min_lands: 8,
      oracle_text:
        "({T}: Add {R} or {W}.)\nThis land enters tapped unless your opponents control eight or more lands.",
      produces: [%{color: :choice, choices: ["R", "W"], amount: 1}],
      subtypes: ["Mountain", "Plains"],
      type_line: "Land — Mountain Plains"
    },
    "Turbulent Wilderness" => %{
      min_lands: 8,
      oracle_text:
        "({T}: Add {G} or {U}.)\nThis land enters tapped unless your opponents control eight or more lands.",
      produces: [%{color: :choice, choices: ["G", "U"], amount: 1}],
      subtypes: ["Forest", "Island"],
      type_line: "Land — Forest Island"
    }
  }

  @doc """
  Returns a supported capability for exact mana sources the engine can execute.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    if structurally_authored?(snapshot), do: supported_capability_for(snapshot)
  end

  defp supported_capability_for(%CatalogCardSnapshot{} = snapshot) do
    [
      &fixed_tap_source/1,
      &commander_identity_source/1,
      &opponent_land_choice_source/1,
      &generic_cost_tap_source/1,
      &creature_tap_source/1,
      &static_mana_source/1,
      &damage_choice_artifact/1,
      &static_land_mana_source/1,
      &war_room_source/1,
      &conditional_mana_land/1,
      &tapped_choice_land/1,
      &shock_land/1,
      &artifact_bridge_land/1,
      &damage_choice_land/1,
      &filter_land/1,
      &check_land/1,
      &basic_count_dual_land/1,
      &slow_land/1,
      &reveal_land/1,
      &scry_land/1,
      &campus_land/1,
      &graveyard_exile_land/1,
      &cycling_land/1,
      &turbulent_land/1
    ]
    |> Enum.find_value(& &1.(snapshot))
  end

  defp fixed_tap_source(%CatalogCardSnapshot{} = snapshot) do
    with produces when not is_nil(produces) <- Map.get(@fixed_tap_sources, snapshot.name) do
      supported_mana_source(snapshot, produces)
    end
  end

  defp commander_identity_source(%CatalogCardSnapshot{} = snapshot) do
    with produces when not is_nil(produces) <- Map.get(@commander_identity_sources, snapshot.name) do
      supported_mana_source(snapshot, produces)
    end
  end

  defp opponent_land_choice_source(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@opponent_land_choice_sources, snapshot.name) do
      supported_opponent_land_choice_source(snapshot, source)
    end
  end

  defp generic_cost_tap_source(%CatalogCardSnapshot{} = snapshot) do
    with produces when not is_nil(produces) <- Map.get(@generic_cost_tap_sources, snapshot.name) do
      supported_mana_source(snapshot, produces, %{tap: true, mana: %{generic: 1}})
    end
  end

  defp creature_tap_source(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@creature_tap_sources, snapshot.name) do
      supported_creature_mana_source(snapshot, source)
    end
  end

  defp static_mana_source(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@static_mana_sources, snapshot.name) do
      supported_static_mana_source(snapshot, source)
    end
  end

  defp damage_choice_artifact(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@damage_choice_artifacts, snapshot.name) do
      supported_damage_choice_artifact(snapshot, source)
    end
  end

  defp static_land_mana_source(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@static_land_mana_sources, snapshot.name) do
      supported_static_land_mana_source(snapshot, source)
    end
  end

  defp war_room_source(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@war_room_sources, snapshot.name) do
      supported_war_room_source(snapshot, source)
    end
  end

  defp conditional_mana_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@conditional_mana_lands, snapshot.name) do
      supported_conditional_mana_land(snapshot, source)
    end
  end

  defp tapped_choice_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@tapped_choice_lands, snapshot.name) do
      supported_tapped_choice_land(snapshot, source)
    end
  end

  defp shock_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@shock_lands, snapshot.name) do
      supported_shock_land(snapshot, source)
    end
  end

  defp artifact_bridge_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@artifact_bridge_lands, snapshot.name) do
      supported_artifact_bridge_land(snapshot, source)
    end
  end

  defp damage_choice_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@damage_choice_lands, snapshot.name) do
      supported_damage_choice_land(snapshot, source)
    end
  end

  defp filter_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@filter_lands, snapshot.name) do
      supported_filter_land(snapshot, source)
    end
  end

  defp check_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@check_lands, snapshot.name) do
      supported_check_land(snapshot, source)
    end
  end

  defp basic_count_dual_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@basic_count_dual_lands, snapshot.name) do
      supported_basic_count_dual_land(snapshot, source)
    end
  end

  defp slow_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@slow_lands, snapshot.name) do
      supported_slow_land(snapshot, source)
    end
  end

  defp reveal_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@reveal_lands, snapshot.name) do
      supported_reveal_land(snapshot, source)
    end
  end

  defp scry_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@scry_lands, snapshot.name) do
      supported_scry_land(snapshot, source)
    end
  end

  defp campus_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@campus_lands, snapshot.name) do
      supported_campus_land(snapshot, source)
    end
  end

  defp graveyard_exile_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@graveyard_exile_lands, snapshot.name) do
      supported_graveyard_exile_land(snapshot, source)
    end
  end

  defp cycling_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@cycling_lands, snapshot.name) do
      supported_cycling_land(snapshot, source)
    end
  end

  defp turbulent_land(%CatalogCardSnapshot{} = snapshot) do
    with source when not is_nil(source) <- Map.get(@turbulent_lands, snapshot.name) do
      supported_turbulent_land(snapshot, source)
    end
  end

  defp structurally_authored?(%CatalogCardSnapshot{
         support_status: :unsupported,
         unsupported_reasons: reasons
       }) do
    Enum.sort(reasons) == [:capability_not_authored]
  end

  defp structurally_authored?(%CatalogCardSnapshot{support_status: :supported}), do: true
  defp structurally_authored?(_snapshot), do: false

  defp supported_mana_source(%CatalogCardSnapshot{} = snapshot, produces, cost \\ %{tap: true}) do
    supported_mana_source(snapshot, produces, cost, [])
  end

  defp supported_creature_mana_source(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_creature_source?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [
        %{
          type: :creature_characteristics,
          power: source.power,
          toughness: source.toughness
        }
      ])
    end
  end

  defp supported_static_mana_source(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_static_mana_source?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, source.effects)
    end
  end

  defp supported_damage_choice_artifact(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_damage_choice_artifact?(snapshot, source) do
      supported_custom_mana_source(snapshot, damage_choice_abilities(source.choices), [])
    end
  end

  defp supported_opponent_land_choice_source(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_opponent_land_choice_source?(snapshot, source) do
      supported_mana_source(snapshot, source.produces)
    end
  end

  defp supported_static_land_mana_source(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_static_land_mana_source?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, source.effects)
    end
  end

  defp supported_war_room_source(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_static_land_mana_source?(snapshot, source) do
      supported_custom_mana_source(
        snapshot,
        [
          %{
            type: :mana_ability,
            timing: :mana,
            cost: %{tap: true},
            produces: source.produces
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
        ],
        []
      )
    end
  end

  defp supported_conditional_mana_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_conditional_mana_land?(snapshot, source) do
      supported_custom_mana_source(
        snapshot,
        [
          %{
            type: :mana_ability,
            timing: :mana,
            cost: %{tap: true},
            produces: source.produces,
            condition: source.condition
          }
        ],
        []
      )
    end
  end

  defp supported_tapped_choice_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_tapped_choice_land?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [%{type: :enters_tapped}])
    end
  end

  defp supported_shock_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_shock_land?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [
        %{type: :enters_tapped_unless_pays_life, life: 2}
      ])
    end
  end

  defp supported_artifact_bridge_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_artifact_bridge_land?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [
        %{type: :enters_tapped},
        %{type: :indestructible}
      ])
    end
  end

  defp supported_damage_choice_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_damage_choice_land?(snapshot, source) do
      supported_custom_mana_source(snapshot, damage_choice_abilities(source.choices), [])
    end
  end

  defp supported_filter_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_filter_land?(snapshot, source) do
      supported_custom_mana_source(snapshot, filter_land_abilities(source), [])
    end
  end

  defp supported_check_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_check_land?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [
        %{
          type: :enters_tapped_unless_controller_controls_land_subtype,
          land_subtypes: source.land_subtypes
        }
      ])
    end
  end

  defp supported_basic_count_dual_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_basic_count_dual_land?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [
        %{
          type: :enters_tapped_unless_controller_controls_basic_lands,
          min_lands: source.min_lands
        }
      ])
    end
  end

  defp supported_slow_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_slow_land?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [
        %{
          type: :enters_tapped_unless_controller_controls_other_lands,
          min_lands: source.min_lands
        }
      ])
    end
  end

  defp supported_reveal_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_reveal_land?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [
        %{
          type: :enters_tapped_unless_reveals_land_subtype,
          land_subtypes: source.reveal_subtypes
        }
      ])
    end
  end

  defp supported_scry_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_scry_land?(snapshot, source) do
      supported_custom_mana_source(
        snapshot,
        [
          %{
            type: :mana_ability,
            timing: :mana,
            cost: %{tap: true},
            produces: source.produces
          },
          %{
            type: :triggered_ability,
            event: :enters_battlefield,
            source: :self,
            effect: %{type: :scry, amount: 1}
          }
        ],
        [%{type: :enters_tapped}]
      )
    end
  end

  defp supported_campus_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_campus_land?(snapshot, source) do
      supported_custom_mana_source(
        snapshot,
        [
          %{
            type: :mana_ability,
            timing: :mana,
            cost: %{tap: true},
            produces: source.produces
          },
          %{
            type: :activated_ability,
            timing: :activated,
            cost: %{tap: true, mana: %{generic: 4}},
            effects: [%{type: :scry, amount: 1}]
          }
        ],
        [%{type: :enters_tapped}]
      )
    end
  end

  defp supported_graveyard_exile_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_graveyard_exile_land?(snapshot, source) do
      supported_custom_mana_source(
        snapshot,
        [
          %{
            type: :mana_ability,
            timing: :mana,
            cost: %{tap: true},
            produces: source.produces
          },
          %{
            type: :triggered_ability,
            event: :enters_battlefield,
            source: :self,
            effect: %{type: :exile_graveyard, target: :player}
          }
        ],
        [%{type: :enters_tapped}]
      )
    end
  end

  defp supported_cycling_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_cycling_land?(snapshot, source) do
      supported_custom_mana_source(
        snapshot,
        [
          %{
            type: :mana_ability,
            timing: :mana,
            cost: %{tap: true},
            produces: source.produces
          },
          %{
            type: :activated_ability,
            timing: :activated,
            zone: :hand,
            cost: %{discard_self: true, mana: %{generic: source.cycling_cost}},
            effects: [%{type: :draw_cards, amount: 1, recipient: :controller}]
          }
        ],
        [%{type: :enters_tapped}]
      )
    end
  end

  defp supported_turbulent_land(%CatalogCardSnapshot{} = snapshot, source) do
    if exact_turbulent_land?(snapshot, source) do
      supported_mana_source(snapshot, source.produces, %{tap: true}, [
        %{
          type: :enters_tapped_unless_opponents_control_lands,
          min_lands: source.min_lands
        }
      ])
    end
  end

  defp damage_choice_abilities(choices) do
    [
      %{
        type: :mana_ability,
        timing: :mana,
        cost: %{tap: true},
        produces: [%{color: "C", amount: 1}]
      },
      %{
        type: :mana_ability,
        timing: :mana,
        cost: %{tap: true},
        produces: [%{color: :choice, choices: choices, amount: 1}],
        effects: [%{type: :damage, amount: 1, recipient: :controller}]
      }
    ]
  end

  defp filter_land_abilities(source) do
    colorless_ability = %{
      type: :mana_ability,
      timing: :mana,
      cost: %{tap: true},
      produces: [%{color: "C", amount: 1}]
    }

    filter_abilities =
      for cost_color <- source.cost_colors,
          output <- source.outputs do
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true, mana: %{mana_cost_key(cost_color) => 1}},
          produces: output_mana_entries(output)
        }
      end

    [colorless_ability | filter_abilities]
  end

  defp output_mana_entries(colors) do
    colors
    |> Enum.frequencies()
    |> Enum.map(fn {color, amount} -> %{color: color, amount: amount} end)
  end

  defp mana_cost_key("W"), do: :white
  defp mana_cost_key("U"), do: :blue
  defp mana_cost_key("B"), do: :black
  defp mana_cost_key("R"), do: :red
  defp mana_cost_key("G"), do: :green

  defp exact_creature_source?(%CatalogCardSnapshot{} = snapshot, source) do
    exact_creature_identity?(snapshot, source) and
      exact_creature_cost_and_stats?(snapshot, source) and
      exact_creature_text?(snapshot, source.oracle_text)
  end

  defp exact_creature_identity?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout in [nil, "normal"] and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Creature"] and
      snapshot.subtypes == source.subtypes and
      snapshot.keywords == []
  end

  defp exact_creature_cost_and_stats?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.mana_costs == source.mana_costs and
      snapshot.power == source.power and
      snapshot.toughness == source.toughness
  end

  defp exact_creature_text?(%CatalogCardSnapshot{} = snapshot, oracle_text) do
    snapshot.oracle_text == oracle_text and single_face_text_covered?(snapshot, oracle_text)
  end

  defp exact_static_mana_source?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Artifact"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == source.mana_costs and
      exact_static_mana_text?(snapshot, source.oracle_text)
  end

  defp exact_damage_choice_artifact?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Artifact"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == source.mana_costs and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_opponent_land_choice_source?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == source.card_types and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == source.mana_costs and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_static_mana_text?(%CatalogCardSnapshot{} = snapshot, oracle_text) do
    snapshot.oracle_text == oracle_text and single_face_text_covered?(snapshot, oracle_text)
  end

  defp exact_static_land_mana_source?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_conditional_mana_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_tapped_choice_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == source.subtypes and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_artifact_bridge_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Artifact Land" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Artifact", "Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == ["Indestructible"] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_damage_choice_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_filter_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_check_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_basic_count_dual_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == source.subtypes and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_shock_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == source.subtypes and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_slow_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_reveal_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_scry_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Land" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == ["Scry"] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_campus_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Land" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == ["Scry"] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_graveyard_exile_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == "Land" and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == [] and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_cycling_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == source.subtypes and
      snapshot.keywords == ["Cycling"] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp exact_turbulent_land?(%CatalogCardSnapshot{} = snapshot, source) do
    snapshot.layout == "normal" and
      snapshot.type_line == source.type_line and
      snapshot.supertypes == [] and
      snapshot.card_types == ["Land"] and
      snapshot.subtypes == source.subtypes and
      snapshot.keywords == [] and
      snapshot.mana_costs == [] and
      snapshot.oracle_text == source.oracle_text and
      single_face_text_covered?(snapshot, source.oracle_text)
  end

  defp single_face_text_covered?(%CatalogCardSnapshot{} = snapshot, oracle_text) do
    length(snapshot.face_names) <= 1 and
      Enum.all?(snapshot.face_oracle_texts, fn face ->
        face_text = Map.get(face, :oracle_text, Map.get(face, "oracle_text"))
        blank?(face_text) or face_text == oracle_text
      end)
  end

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false

  defp supported_mana_source(
         %CatalogCardSnapshot{} = snapshot,
         produces,
         cost,
         effects
       ) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      abilities: [
        %{
          type: :mana_ability,
          timing: :mana,
          cost: cost,
          produces: produces
        }
      ],
      effects: effects
    }
  end

  defp supported_custom_mana_source(%CatalogCardSnapshot{} = snapshot, abilities, effects)
       when is_list(abilities) and is_list(effects) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      abilities: abilities,
      effects: effects
    }
  end
end
