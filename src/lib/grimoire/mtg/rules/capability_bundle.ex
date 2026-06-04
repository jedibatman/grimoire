defmodule Grimoire.Mtg.Rules.CapabilityBundle do
  @moduledoc """
  Versioned collection of card capabilities used by a deterministic simulation.
  """

  alias Grimoire.Mtg.Rules.{
    CapabilityRegistry,
    CapabilitySchema,
    CardCapability,
    CatalogCardSnapshot
  }

  @enforce_keys [:version]
  defstruct [
    :version,
    cards_by_oracle_id: %{},
    unsupported_card_ids: [],
    built_at: nil
  ]

  @doc """
  Builds a capability bundle from normalized catalog snapshots.
  """
  def build(snapshots, opts \\ []) when is_list(snapshots) do
    version = Keyword.get(opts, :version, "manual-v1")
    built_at = Keyword.get_lazy(opts, :built_at, fn -> DateTime.utc_now() end)

    include_initial_capabilities? = Keyword.get(opts, :initial_capabilities?, false)
    providers = Keyword.get(opts, :capability_providers, CapabilityRegistry.default_providers())

    capabilities =
      snapshots
      |> Enum.map(&capability_from_snapshot(&1, include_initial_capabilities?, providers))

    from_capabilities(capabilities, version: version, built_at: built_at)
  end

  @doc """
  Builds a capability bundle from explicit capability records.

  Supported records are validated against the current executable capability
  schema. Invalid supported records are deterministically downgraded to
  unsupported so readiness never treats a partial shape as playable behavior.
  """
  def from_capabilities(capabilities, opts \\ []) when is_list(capabilities) do
    version = Keyword.get(opts, :version, "manual-v1")
    built_at = Keyword.get_lazy(opts, :built_at, fn -> DateTime.utc_now() end)

    cards_by_oracle_id =
      capabilities
      |> Enum.map(&validated_capability/1)
      |> Map.new(&{&1.oracle_card_id, &1})

    unsupported_card_ids =
      cards_by_oracle_id
      |> Enum.filter(fn {_id, capability} -> capability.support_status != :supported end)
      |> Enum.map(fn {id, _capability} -> id end)
      |> Enum.sort()

    %__MODULE__{
      version: version,
      cards_by_oracle_id: cards_by_oracle_id,
      unsupported_card_ids: unsupported_card_ids,
      built_at: built_at
    }
  end

  defp validated_capability(%CardCapability{support_status: :supported} = capability) do
    case CapabilitySchema.validate(capability) do
      :ok ->
        capability

      {:error, _errors} ->
        %CardCapability{
          capability
          | support_status: :unsupported,
            abilities: [],
            effects: [],
            unsupported_reasons: unsupported_reasons(capability, :invalid_capability_schema)
        }
    end
  end

  defp validated_capability(%CardCapability{} = capability), do: capability

  defp unsupported_reasons(%CardCapability{} = capability, reason) do
    capability.unsupported_reasons
    |> List.wrap()
    |> Kernel.++([reason])
    |> Enum.uniq()
  end

  defp capability_from_snapshot(
         %CatalogCardSnapshot{
           basic_land?: true,
           support_status: :supported,
           produced_mana_colors: [_color | _rest]
         } = snapshot,
         _include_initial_capabilities?,
         _providers
       ) do
    %CardCapability{
      oracle_card_id: snapshot.oracle_card_id,
      name: snapshot.name,
      support_status: :supported,
      type_line: snapshot.type_line,
      supertypes: snapshot.supertypes,
      card_types: snapshot.card_types,
      subtypes: snapshot.subtypes,
      mana_costs: snapshot.mana_costs,
      color_identity: snapshot.color_identity,
      abilities: [
        %{
          type: :mana_ability,
          timing: :mana,
          cost: %{tap: true},
          produces: Enum.map(snapshot.produced_mana_colors, &%{color: &1, amount: 1})
        }
      ],
      effects: []
    }
  end

  defp capability_from_snapshot(%CatalogCardSnapshot{} = snapshot, true, providers) do
    CapabilityRegistry.for_snapshot(snapshot, providers: providers) ||
      unsupported_capability(snapshot)
  end

  defp capability_from_snapshot(%CatalogCardSnapshot{} = snapshot, false, _providers) do
    unsupported_capability(snapshot)
  end

  defp unsupported_capability(%CatalogCardSnapshot{} = snapshot) do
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
      unsupported_reasons: snapshot.unsupported_reasons ++ [:capability_not_authored]
    }
  end
end
