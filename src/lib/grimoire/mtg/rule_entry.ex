defmodule Grimoire.Mtg.RuleEntry do
  @moduledoc """
  Structural index entry for a versioned Magic Comprehensive Rules source.

  Entries keep rule numbering, hierarchy, headings, and digests. They do not
  persist verbatim rule bodies.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Mtg.Ruleset

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "mtg_rule_entries" do
    field :number, :string
    field :parent_number, :string
    field :title, :string
    field :depth, :integer
    field :order_index, :integer
    field :entry_digest, :string

    belongs_to :ruleset, Ruleset

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a changeset for ruleset structural entries.
  """
  def changeset(entry, attrs) do
    entry
    |> cast(attrs, [
      :ruleset_id,
      :number,
      :parent_number,
      :title,
      :depth,
      :order_index,
      :entry_digest
    ])
    |> validate_required([:ruleset_id, :number, :depth, :order_index, :entry_digest])
    |> validate_number(:depth, greater_than: 0)
    |> validate_number(:order_index, greater_than_or_equal_to: 0)
    |> foreign_key_constraint(:ruleset_id)
    |> unique_constraint(:number, name: :mtg_rule_entries_ruleset_id_number_index)
  end
end
