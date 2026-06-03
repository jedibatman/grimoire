defmodule Grimoire.Mtg.Rules.CapabilityProvider do
  @moduledoc """
  Behaviour for modules that can author card capabilities from catalog snapshots.

  Providers should return a single `CardCapability` for snapshots they own and
  `nil` for snapshots outside their scope. Provider outputs still pass through
  `CapabilitySchema` when a `CapabilityBundle` is built.
  """

  alias Grimoire.Mtg.Rules.{CardCapability, CatalogCardSnapshot}

  @callback for_snapshot(%CatalogCardSnapshot{}) :: CardCapability.t() | nil
end
