defmodule Grimoire.Mtg.Rules.CapabilityRegistry do
  @moduledoc """
  Deterministic registry for capability provider modules.

  The registry intentionally refuses to pick a winner when more than one
  provider claims the same snapshot. Provider conflicts remain unsupported until
  the overlap is resolved explicitly.
  """

  alias Grimoire.Mtg.Rules.{
    Capabilities.BasicLandSearchers,
    Capabilities.CardDraw,
    Capabilities.ChainReaction,
    Capabilities.CombatKeywords,
    Capabilities.CostReducers,
    Capabilities.EnterDrawTriggers,
    Capabilities.FetchLands,
    Capabilities.ForestSearchSpells,
    Capabilities.OrdinaryPermanents,
    Capabilities.SelectedManaSources,
    Capabilities.SimpleAuras,
    Capabilities.Sweepers,
    Capabilities.TargetedRemoval,
    Capabilities.UntapEffects,
    CardCapability,
    CatalogCardSnapshot,
    InitialCapabilities
  }

  @default_providers [
    InitialCapabilities,
    SelectedManaSources,
    BasicLandSearchers,
    FetchLands,
    ForestSearchSpells,
    CardDraw,
    ChainReaction,
    CostReducers,
    UntapEffects,
    Sweepers,
    TargetedRemoval,
    SimpleAuras,
    EnterDrawTriggers,
    OrdinaryPermanents,
    CombatKeywords
  ]

  @doc """
  Returns the default provider modules used by the current opt-in bundle path.
  """
  def default_providers, do: @default_providers

  @doc """
  Finds a provider-authored capability for a snapshot.

  Returns `nil` when no provider claims the snapshot, the provider capability
  when exactly one provider claims it, and an unsupported conflict capability
  when multiple providers claim the same snapshot.
  """
  def for_snapshot(%CatalogCardSnapshot{} = snapshot, opts \\ []) do
    providers = Keyword.get(opts, :providers, default_providers())

    providers
    |> Enum.flat_map(&provider_capabilities(&1, snapshot))
    |> resolve_matches(snapshot)
  end

  defp provider_capabilities(provider, %CatalogCardSnapshot{} = snapshot) do
    case provider.for_snapshot(snapshot) do
      nil -> []
      %CardCapability{} = capability -> [validated_identity(capability, snapshot)]
    end
  end

  defp resolve_matches([], _snapshot), do: nil
  defp resolve_matches([%CardCapability{} = capability], _snapshot), do: capability

  defp resolve_matches(capabilities, %CatalogCardSnapshot{} = snapshot) do
    reasons =
      capabilities
      |> Enum.flat_map(& &1.unsupported_reasons)
      |> Kernel.++([:capability_provider_conflict])
      |> Enum.uniq()

    unsupported_capability(snapshot, reasons)
  end

  defp validated_identity(%CardCapability{} = capability, %CatalogCardSnapshot{} = snapshot) do
    if capability.oracle_card_id == snapshot.oracle_card_id and capability.name == snapshot.name do
      %{capability | subtypes: capability_subtypes(capability, snapshot)}
    else
      unsupported_capability(snapshot, [:capability_provider_identity_mismatch])
    end
  end

  defp capability_subtypes(%CardCapability{subtypes: [_subtype | _rest] = subtypes}, _snapshot),
    do: subtypes

  defp capability_subtypes(%CardCapability{}, %CatalogCardSnapshot{} = snapshot),
    do: snapshot.subtypes

  defp unsupported_capability(%CatalogCardSnapshot{} = snapshot, reasons) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :unsupported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      subtypes: snapshot.subtypes,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      unsupported_reasons: reasons
    }
  end
end
