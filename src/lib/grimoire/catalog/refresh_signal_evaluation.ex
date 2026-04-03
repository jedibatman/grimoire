defmodule Grimoire.Catalog.RefreshSignalEvaluation do
  @moduledoc """
  Tracks bounded smart-signal evaluation evidence for broader catalog refresh timing.
  """

  use Ecto.Schema
  import Ecto.Changeset

  @decisions ~w(queue reuse skip failed)
  @max_signal_keys 8
  @max_set_codes 64
  @max_reason_length 280
  @max_error_length 500

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "catalog_refresh_signal_evaluations" do
    field :decision, :string
    field :signal_keys, {:array, :string}, default: []
    field :reason_summary, :string
    field :error_summary, :string
    field :observed_bulk_updated_at, :utc_datetime
    field :observed_bulk_size, :integer
    field :observed_sets_updated_at, :utc_datetime
    field :observed_set_codes, {:array, :string}, default: []
    field :snapshot_job_id, :integer
    field :evaluated_at, :utc_datetime

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a changeset for bounded smart-signal evaluation rows.
  """
  def changeset(evaluation, attrs) do
    evaluation
    |> cast(attrs, [
      :decision,
      :signal_keys,
      :reason_summary,
      :error_summary,
      :observed_bulk_updated_at,
      :observed_bulk_size,
      :observed_sets_updated_at,
      :observed_set_codes,
      :snapshot_job_id,
      :evaluated_at
    ])
    |> update_change(:signal_keys, &normalize_signal_keys/1)
    |> update_change(:observed_set_codes, &normalize_set_codes/1)
    |> update_change(:reason_summary, &truncate_text(&1, @max_reason_length))
    |> update_change(:error_summary, &truncate_text(&1, @max_error_length))
    |> validate_required([:decision, :reason_summary, :evaluated_at])
    |> validate_inclusion(:decision, @decisions)
    |> validate_number(:snapshot_job_id, greater_than: 0)
    |> validate_length(:signal_keys, max: @max_signal_keys)
    |> validate_length(:observed_set_codes, max: @max_set_codes)
    |> validate_length(:reason_summary, max: @max_reason_length)
    |> validate_length(:error_summary, max: @max_error_length)
    |> validate_snapshot_job_link()
  end

  defp validate_snapshot_job_link(changeset) do
    decision = get_field(changeset, :decision)
    snapshot_job_id = get_field(changeset, :snapshot_job_id)

    cond do
      decision in ["queue", "reuse"] and is_nil(snapshot_job_id) ->
        add_error(changeset, :snapshot_job_id, "can't be blank")

      decision in ["skip", "failed"] and not is_nil(snapshot_job_id) ->
        add_error(changeset, :snapshot_job_id, "must be blank")

      true ->
        changeset
    end
  end

  defp normalize_signal_keys(nil), do: []

  defp normalize_signal_keys(signal_keys) when is_list(signal_keys) do
    signal_keys
    |> Enum.filter(&is_binary/1)
    |> Enum.map(&String.trim/1)
    |> Enum.reject(&(&1 == ""))
    |> Enum.uniq()
    |> Enum.sort()
    |> Enum.take(@max_signal_keys)
  end

  defp normalize_signal_keys(_other), do: []

  defp normalize_set_codes(nil), do: []

  defp normalize_set_codes(set_codes) when is_list(set_codes) do
    set_codes
    |> Enum.filter(&is_binary/1)
    |> Enum.map(&String.trim/1)
    |> Enum.reject(&(&1 == ""))
    |> Enum.map(&String.upcase/1)
    |> Enum.uniq()
    |> Enum.sort()
    |> Enum.take(@max_set_codes)
  end

  defp normalize_set_codes(_other), do: []

  defp truncate_text(nil, _max), do: nil

  defp truncate_text(text, max) when is_binary(text) do
    if String.length(text) <= max do
      text
    else
      String.slice(text, 0, max - 1) <> "…"
    end
  end
end
