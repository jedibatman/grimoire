defmodule Grimoire.Mtg.Rules.Capabilities.CombatKeywords do
  @moduledoc """
  Conservative capabilities for keyword-only creatures covered by combat rules.

  A card is claimed here only when its entire executable text is represented by
  the supported keyword set plus printed creature characteristics. Cards with
  additional rules text stay unsupported until that text has its own primitive.
  """

  @behaviour Grimoire.Mtg.Rules.CapabilityProvider

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @ordinary_layouts [nil, "normal"]
  @permanent_card_types ["Artifact", "Creature", "Enchantment"]
  @nonpermanent_card_types ["Instant", "Land", "Sorcery"]
  @unmodeled_supertypes ["Legendary"]
  @unmodeled_subtypes ["Aura", "Equipment", "Fortification", "Vehicle"]
  @supported_keywords %{
    "Defender" => :defender,
    "Flying" => :flying,
    "Reach" => :reach,
    "Vigilance" => :vigilance
  }

  @doc """
  Returns a supported capability for a keyword-only creature when fully covered.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot) do
    with true <- eligible_keyword_creature?(snapshot),
         {:ok, keywords} <- supported_keywords(snapshot) do
      supported(snapshot,
        abilities: Enum.map(keywords, &%{type: :keyword_ability, keyword: &1}),
        effects: [
          %{
            type: :creature_characteristics,
            power: snapshot.power,
            toughness: snapshot.toughness
          }
        ]
      )
    else
      _not_supported -> nil
    end
  end

  defp eligible_keyword_creature?(%CatalogCardSnapshot{} = snapshot) do
    structurally_authored?(snapshot) and
      ordinary_creature?(snapshot) and
      cast_cost_authored?(snapshot) and
      single_faced?(snapshot) and
      fixed_integer_stats?(snapshot) and
      not unmodeled_supertype?(snapshot) and
      not unmodeled_subtype?(snapshot) and
      keyword_text_covered?(snapshot)
  end

  defp structurally_authored?(%CatalogCardSnapshot{
         support_status: :unsupported,
         unsupported_reasons: reasons
       }) do
    Enum.sort(reasons) == [:capability_not_authored]
  end

  defp structurally_authored?(%CatalogCardSnapshot{support_status: :supported}), do: true
  defp structurally_authored?(_snapshot), do: false

  defp ordinary_creature?(%CatalogCardSnapshot{} = snapshot) do
    snapshot.layout in @ordinary_layouts and
      "Creature" in snapshot.card_types and
      Enum.all?(snapshot.card_types, &(&1 in @permanent_card_types)) and
      not Enum.any?(snapshot.card_types, &(&1 in @nonpermanent_card_types))
  end

  defp cast_cost_authored?(%CatalogCardSnapshot{mana_costs: mana_costs}) do
    Enum.any?(mana_costs, &(is_binary(&1) and String.trim(&1) != ""))
  end

  defp single_faced?(%CatalogCardSnapshot{} = snapshot) do
    length(snapshot.face_names) <= 1 and length(snapshot.face_oracle_texts) <= 1
  end

  defp unmodeled_supertype?(%CatalogCardSnapshot{supertypes: supertypes}),
    do: Enum.any?(supertypes, &(&1 in @unmodeled_supertypes))

  defp unmodeled_subtype?(%CatalogCardSnapshot{subtypes: subtypes}),
    do: Enum.any?(subtypes, &(&1 in @unmodeled_subtypes))

  defp supported_keywords(%CatalogCardSnapshot{keywords: keywords}) do
    keywords =
      keywords
      |> Enum.map(&Map.fetch(@supported_keywords, &1))
      |> Enum.reduce_while({:ok, []}, fn
        {:ok, keyword}, {:ok, keywords} -> {:cont, {:ok, [keyword | keywords]}}
        :error, _acc -> {:halt, :error}
      end)

    case keywords do
      {:ok, []} -> :error
      {:ok, keywords} -> {:ok, keywords |> Enum.reverse() |> Enum.uniq()}
      :error -> :error
    end
  end

  defp keyword_text_covered?(%CatalogCardSnapshot{} = snapshot) do
    case supported_keywords(snapshot) do
      {:ok, keywords} ->
        texts =
          [
            snapshot.oracle_text,
            Enum.map(
              snapshot.face_oracle_texts,
              &Map.get(&1, :oracle_text, Map.get(&1, "oracle_text"))
            )
          ]
          |> List.flatten()
          |> Enum.reject(&blank?/1)

        texts != [] and Enum.all?(texts, &keyword_text_covered?(&1, keywords))

      :error ->
        false
    end
  end

  defp keyword_text_covered?(text, keywords) do
    text = normalized_rules_text(text)

    text != "" and
      keywords
      |> Enum.map(&keyword_phrase/1)
      |> Enum.reduce(text, &String.replace(&2, &1, ""))
      |> String.trim()
      |> Kernel.==("")
  end

  defp normalized_rules_text(text) when is_binary(text) do
    text
    |> String.downcase()
    |> String.replace(~r/\([^)]*\)/u, " ")
    |> String.replace(~r/[^a-z]+/u, " ")
    |> String.trim()
  end

  defp normalized_rules_text(_text), do: ""

  defp fixed_integer_stats?(%CatalogCardSnapshot{} = snapshot) do
    integer_stat?(snapshot.power) and integer_stat?(snapshot.toughness)
  end

  defp integer_stat?(value) when is_binary(value) do
    case Integer.parse(value) do
      {_integer, ""} -> true
      _parse_failure -> false
    end
  end

  defp integer_stat?(_value), do: false

  defp blank?(nil), do: true
  defp blank?(value) when is_binary(value), do: String.trim(value) == ""
  defp blank?(_value), do: false

  defp keyword_phrase(:defender), do: "defender"
  defp keyword_phrase(:flying), do: "flying"
  defp keyword_phrase(:reach), do: "reach"
  defp keyword_phrase(:vigilance), do: "vigilance"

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
      abilities: Keyword.fetch!(attrs, :abilities),
      effects: Keyword.fetch!(attrs, :effects)
    }
  end
end
