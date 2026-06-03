defmodule Grimoire.Decks.PlaytestSession do
  @moduledoc """
  Deterministic, engine-facing playtest session inputs.

  This struct is Decks-owned but contains no Ecto schemas. It packages selected
  persisted decks into pure rules-engine seats and snapshot inputs.
  """

  @enforce_keys [
    :request,
    :snapshot_bundle,
    :seats,
    :deck_fingerprints,
    :fingerprint,
    :ai_policy_version
  ]
  defstruct [
    :request,
    :snapshot_bundle,
    :seats,
    :deck_fingerprints,
    :fingerprint,
    :ai_policy_version
  ]
end
