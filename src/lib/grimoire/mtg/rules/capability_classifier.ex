defmodule Grimoire.Mtg.Rules.CapabilityClassifier do
  @moduledoc """
  Classifies card snapshots into non-executable playtester requirements.

  The classifier is intentionally conservative. It is used to group unsupported
  cards by missing mechanics and should not be treated as proof that a mechanic
  is implemented.
  """

  alias Grimoire.Mtg.Rules.{CapabilityRequirement, CatalogCardSnapshot}

  @multi_face_layouts ~w(adventure aftermath flip modal_dfc meld split transform)
  @keyword_abilities [
    "Affinity",
    "Deathtouch",
    "Defender",
    "Double Strike",
    "Equip",
    "First Strike",
    "Flash",
    "Flying",
    "Haste",
    "Hexproof",
    "Improvise",
    "Indestructible",
    "Lifelink",
    "Menace",
    "Protection",
    "Prowess",
    "Reach",
    "Toxic",
    "Trample",
    "Vigilance",
    "Ward"
  ]

  @doc """
  Returns deterministic, non-executable capability requirements for a snapshot.
  """
  def requirements_for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    text = searchable_text(snapshot)

    []
    |> add_unsupported_reason_requirements(snapshot)
    |> add_layout_requirements(snapshot)
    |> add_type_requirements(snapshot, text)
    |> add_keyword_requirements(snapshot)
    |> add_text_requirement(text, :station, :keyword_action, ["station"])
    |> add_text_requirement(text, :triggered_ability, :triggered_ability, [
      "when ",
      "whenever ",
      "at the beginning "
    ])
    |> add_activated_ability_requirement(text)
    |> add_text_requirement(text, :goad, :combat_politics, ["goad", "goaded"])
    |> add_text_requirement(text, :modal_choice, :choice, [
      "choose one",
      "choose one or both",
      "choose two",
      "spree"
    ])
    |> add_text_requirement(text, :political_choice, :choice, [
      "vote",
      "votes",
      "voting",
      "each opponent chooses",
      "each player chooses",
      "opponent may",
      "secretly choose"
    ])
    |> add_text_requirement(text, :static_modifier, :continuous_effect, [
      "gets +",
      "get +",
      "creatures you control get",
      "creatures you control have",
      "other creatures",
      "other artifacts",
      "can't attack",
      "can't block",
      "can't be blocked",
      "have indestructible",
      "has flying"
    ])
    |> add_text_requirement(text, :targeting, :targeting, ["target "])
    |> add_text_requirement(text, :search_library, :search, ["search your library"])
    |> add_text_requirement(text, :shuffle_library, :shuffle, ["shuffle"])
    |> add_token_requirement(text)
    |> add_text_requirement(text, :proliferate, :counter, ["proliferate"])
    |> add_text_requirement(text, :counter_manipulation, :counter, [
      "+1/+1 counter",
      "charge counter",
      "counters on",
      "counter on",
      "remove a counter"
    ])
    |> add_text_requirement(text, :replacement_or_prevention, :replacement_effect, [
      "would ",
      "instead",
      "prevent ",
      "as this",
      "as an",
      "enters tapped"
    ])
    |> add_life_requirement(text)
    |> add_text_requirement(text, :sacrifice, :zone_change, ["sacrifice"])
    |> add_text_requirement(text, :graveyard_interaction, :graveyard, ["graveyard"])
    |> add_text_requirement(text, :card_draw, :card_flow, ["draw a card", "draw two", "draw x"])
    |> add_text_requirement(text, :cost_modification, :cost, [
      "costs {",
      "costs less",
      "additional cost",
      "affinity",
      "improvise",
      "convoke"
    ])
    |> add_text_requirement(text, :mana_ability, :mana, [
      ": add ",
      "add one mana",
      "add {",
      "add x mana"
    ])
    |> add_text_requirement(text, :removal_effect, :removal, [
      "destroy target",
      "exile target",
      "deals damage"
    ])
    |> Enum.reverse()
    |> Enum.uniq_by(& &1.code)
  end

  defp add_unsupported_reason_requirements(requirements, %CatalogCardSnapshot{} = snapshot) do
    Enum.reduce(snapshot.unsupported_reasons, requirements, fn reason, acc ->
      [
        requirement(reason, :support_status,
          confidence: :high,
          source: :unsupported_reason,
          details: %{support_status: snapshot.support_status}
        )
        | acc
      ]
    end)
  end

  defp add_layout_requirements(requirements, %CatalogCardSnapshot{} = snapshot) do
    if multi_face?(snapshot) do
      [
        requirement(:multi_face_card, :layout,
          confidence: :high,
          source: :layout,
          details: %{layout: snapshot.layout, face_names: snapshot.face_names}
        )
        | requirements
      ]
    else
      requirements
    end
  end

  defp add_type_requirements(requirements, %CatalogCardSnapshot{} = snapshot, text) do
    requirements
    |> maybe_add_type_requirement(snapshot, "Aura", :attachment, :attachment)
    |> maybe_add_type_requirement(snapshot, "Equipment", :attachment, :attachment)
    |> maybe_add_type_requirement(snapshot, "Fortification", :attachment, :attachment)
    |> maybe_add_type_requirement(snapshot, "Vehicle", :vehicle, :vehicle)
    |> maybe_add_land_mana_requirement(snapshot, text)
  end

  defp add_keyword_requirements(requirements, %CatalogCardSnapshot{} = snapshot) do
    matched_keywords =
      snapshot.keywords
      |> Enum.filter(&(&1 in @keyword_abilities))
      |> Enum.uniq()

    if matched_keywords == [] do
      requirements
    else
      [
        requirement(:keyword_ability, :keyword,
          confidence: :high,
          source: :keywords,
          details: %{keywords: matched_keywords}
        )
        | requirements
      ]
    end
  end

  defp add_text_requirement(requirements, text, code, category, needles) do
    case matching_needles(text, needles) do
      [] ->
        requirements

      matched ->
        [
          requirement(code, category,
            confidence: :medium,
            source: :oracle_text,
            details: %{matched: matched}
          )
          | requirements
        ]
    end
  end

  defp add_activated_ability_requirement(requirements, text) do
    symbol_match? = has_any?(text, ["{t}:", "{q}:"])

    colon_clause? =
      text
      |> String.split(["\n", ". "], trim: true)
      |> Enum.any?(&Regex.match?(~r/.{1,120}:\s/u, &1))

    if symbol_match? or colon_clause? do
      [
        requirement(:activated_ability, :activated_ability,
          confidence: if(symbol_match?, do: :high, else: :low),
          source: :oracle_text,
          details: %{
            matched: if(symbol_match?, do: ["tap_or_untap_symbol"], else: ["colon_clause"])
          }
        )
        | requirements
      ]
    else
      requirements
    end
  end

  defp add_token_requirement(requirements, text) do
    if has_all?(text, ["create", " token"]) do
      [
        requirement(:token_creation, :token,
          confidence: :medium,
          source: :oracle_text,
          details: %{matched: ["create", " token"]}
        )
        | requirements
      ]
    else
      requirements
    end
  end

  defp add_life_requirement(requirements, text) do
    life_verb? = has_any?(text, ["gain", "gains", "lose", "loses", "lost", "life total"])

    if life_verb? and String.contains?(text, "life") do
      [
        requirement(:life_gain_loss, :life_total,
          confidence: :medium,
          source: :oracle_text,
          details: %{matched: ["life"]}
        )
        | requirements
      ]
    else
      requirements
    end
  end

  defp maybe_add_type_requirement(
         requirements,
         %CatalogCardSnapshot{} = snapshot,
         subtype,
         code,
         category
       ) do
    if subtype in snapshot.subtypes do
      [
        requirement(code, category,
          confidence: :high,
          source: :type_line,
          details: %{subtype: subtype}
        )
        | requirements
      ]
    else
      requirements
    end
  end

  defp maybe_add_land_mana_requirement(requirements, %CatalogCardSnapshot{} = snapshot, text) do
    if snapshot.land? and not snapshot.basic_land? and
         has_any?(text, [": add ", "add one mana", "add {"]) do
      [
        requirement(:nonbasic_mana_source, :mana,
          confidence: :high,
          source: :oracle_text,
          details: %{land?: snapshot.land?, basic_land?: snapshot.basic_land?}
        )
        | requirements
      ]
    else
      requirements
    end
  end

  defp multi_face?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout in @multi_face_layouts or length(snapshot.face_names) > 1 or
      length(snapshot.face_oracle_texts) > 1
  end

  defp searchable_text(%CatalogCardSnapshot{} = snapshot) do
    [
      snapshot.name,
      snapshot.type_line,
      snapshot.oracle_text,
      Enum.join(snapshot.keywords, " "),
      Enum.map(snapshot.face_oracle_texts, &Map.get(&1, :oracle_text))
    ]
    |> List.flatten()
    |> Enum.reject(&blank?/1)
    |> Enum.join("\n")
    |> String.downcase()
  end

  defp matching_needles(text, needles) do
    Enum.filter(needles, &String.contains?(text, String.downcase(&1)))
  end

  defp has_any?(text, needles), do: matching_needles(text, needles) != []

  defp has_all?(text, needles),
    do: Enum.all?(needles, &String.contains?(text, String.downcase(&1)))

  defp requirement(code, category, opts) do
    CapabilityRequirement.new(code, category, opts)
  end

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false
end
