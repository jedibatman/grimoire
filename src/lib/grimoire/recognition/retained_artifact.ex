defmodule Grimoire.Recognition.RetainedArtifact do
  @moduledoc """
  Bounded metadata for a temporarily retained recognition upload.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Accounts.User

  @supported_content_types ~w(image/gif image/jpeg image/png image/webp)
  @max_storage_key_length 160
  @max_filename_length 255
  @max_summary_length 280

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "recognition_retained_artifacts" do
    field :storage_key, :string
    field :filename, :string
    field :content_type, :string
    field :byte_size, :integer
    field :retained_at, :utc_datetime
    field :expires_at, :utc_datetime
    field :purged_at, :utc_datetime
    field :outcome_summary, :string
    field :purge_error_summary, :string

    belongs_to :uploader, User

    timestamps(type: :utc_datetime)
  end

  @type t :: %__MODULE__{
          id: Ecto.UUID.t() | nil,
          storage_key: String.t() | nil,
          filename: String.t() | nil,
          content_type: String.t() | nil,
          byte_size: integer() | nil,
          retained_at: DateTime.t() | nil,
          expires_at: DateTime.t() | nil,
          purged_at: DateTime.t() | nil,
          outcome_summary: String.t() | nil,
          purge_error_summary: String.t() | nil,
          uploader_id: Ecto.UUID.t() | nil,
          uploader: User.t() | Ecto.Association.NotLoaded.t() | nil,
          inserted_at: DateTime.t() | nil,
          updated_at: DateTime.t() | nil
        }

  @doc """
  Returns the accepted retained-artifact content types.
  """
  @spec supported_content_types() :: [String.t()]
  def supported_content_types, do: @supported_content_types

  @doc """
  Returns the maximum bounded summary length used by retained artifacts.
  """
  @spec max_summary_length() :: pos_integer()
  def max_summary_length, do: @max_summary_length

  @doc """
  Builds a changeset for inserting a retained-artifact row.
  """
  @spec create_changeset(t(), map()) :: Ecto.Changeset.t()
  def create_changeset(%__MODULE__{} = artifact, attrs) when is_map(attrs) do
    artifact
    |> cast(attrs, [
      :uploader_id,
      :storage_key,
      :filename,
      :content_type,
      :byte_size,
      :retained_at,
      :expires_at,
      :outcome_summary,
      :purge_error_summary,
      :purged_at
    ])
    |> validate_required([
      :uploader_id,
      :storage_key,
      :filename,
      :content_type,
      :byte_size,
      :retained_at,
      :expires_at
    ])
    |> validate_length(:storage_key, min: 1, max: @max_storage_key_length)
    |> validate_length(:filename, min: 1, max: @max_filename_length)
    |> validate_length(:content_type, min: 1, max: 100)
    |> validate_number(:byte_size, greater_than: 0)
    |> validate_inclusion(:content_type, @supported_content_types)
    |> validate_storage_key()
    |> validate_summary_field(:outcome_summary)
    |> validate_summary_field(:purge_error_summary)
    |> validate_expiry_sequence()
    |> validate_purge_sequence()
    |> unique_constraint(:storage_key)
    |> foreign_key_constraint(:uploader_id)
  end

  @doc """
  Builds a changeset for recording a bounded recognition outcome summary.
  """
  @spec outcome_changeset(t(), map()) :: Ecto.Changeset.t()
  def outcome_changeset(%__MODULE__{} = artifact, attrs) when is_map(attrs) do
    artifact
    |> cast(attrs, [:outcome_summary])
    |> validate_summary_field(:outcome_summary)
  end

  @doc """
  Builds a changeset for recording purge lifecycle fields.
  """
  @spec purge_changeset(t(), map()) :: Ecto.Changeset.t()
  def purge_changeset(%__MODULE__{} = artifact, attrs) when is_map(attrs) do
    artifact
    |> cast(attrs, [:purged_at, :purge_error_summary])
    |> validate_summary_field(:purge_error_summary)
    |> validate_purge_sequence()
  end

  defp validate_storage_key(changeset) do
    validate_change(changeset, :storage_key, fn :storage_key, storage_key ->
      cond do
        not is_binary(storage_key) or storage_key == "" ->
          [storage_key: "can't be blank"]

        Path.type(storage_key) != :relative ->
          [storage_key: "must stay relative to the retention root"]

        String.starts_with?(storage_key, "../") or String.contains?(storage_key, "/../") or
            String.contains?(storage_key, "\\") ->
          [storage_key: "must stay inside the retention root"]

        true ->
          []
      end
    end)
  end

  defp validate_summary_field(changeset, field) do
    validate_change(changeset, field, fn ^field, value ->
      cond do
        is_nil(value) ->
          []

        is_binary(value) and String.trim(value) != "" and
            String.length(value) <= @max_summary_length ->
          []

        is_binary(value) ->
          [{field, "must be #{max_summary_label()} or shorter"}]

        true ->
          [{field, "must be a string"}]
      end
    end)
  end

  defp validate_expiry_sequence(changeset) do
    retained_at = get_field(changeset, :retained_at)
    expires_at = get_field(changeset, :expires_at)

    if is_struct(retained_at, DateTime) and is_struct(expires_at, DateTime) and
         DateTime.compare(expires_at, retained_at) == :lt do
      add_error(changeset, :expires_at, "must be on or after the retained timestamp")
    else
      changeset
    end
  end

  defp validate_purge_sequence(changeset) do
    retained_at = get_field(changeset, :retained_at)
    purged_at = get_field(changeset, :purged_at)

    if is_struct(retained_at, DateTime) and is_struct(purged_at, DateTime) and
         DateTime.compare(purged_at, retained_at) == :lt do
      add_error(changeset, :purged_at, "must be on or after the retained timestamp")
    else
      changeset
    end
  end

  defp max_summary_label, do: "#{@max_summary_length} characters"
end
