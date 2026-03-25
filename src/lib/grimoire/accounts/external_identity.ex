defmodule Grimoire.Accounts.ExternalIdentity do
  @moduledoc """
  A linked external OIDC identity for a canonical user.
  """

  use Ecto.Schema
  import Ecto.Changeset

  alias Grimoire.Accounts.{Scope, User}

  @primary_key {:id, :binary_id, autogenerate: true}
  @foreign_key_type :binary_id
  schema "external_identities" do
    field :provider, :string
    field :issuer, :string
    field :subject, :string
    field :email, :string
    field :email_verified, :boolean, default: false
    field :claims, :map, default: %{}
    field :last_used_at, :utc_datetime

    belongs_to :user, User

    timestamps(type: :utc_datetime)
  end

  @doc """
  Builds a changeset for the given linked identity.
  """
  def changeset(external_identity, attrs, %Scope{user: %User{id: user_id}}) do
    attrs
    |> Map.new()
    |> Map.put(:user_id, user_id)
    |> then(&changeset(external_identity, &1))
  end

  def changeset(external_identity, attrs) do
    external_identity
    |> cast(attrs, [
      :provider,
      :issuer,
      :subject,
      :email,
      :email_verified,
      :claims,
      :last_used_at,
      :user_id
    ])
    |> validate_required([:provider, :issuer, :subject, :email_verified, :last_used_at, :user_id])
    |> update_change(:provider, &normalize_required_string/1)
    |> update_change(:issuer, &normalize_required_string/1)
    |> update_change(:subject, &normalize_required_string/1)
    |> update_change(:email, &normalize_optional_email/1)
    |> ensure_claims()
    |> foreign_key_constraint(:user_id)
    |> unique_constraint([:issuer, :subject], name: :external_identities_issuer_subject_index)
    |> unique_constraint([:user_id, :provider], name: :external_identities_user_id_provider_index)
  end

  def link_changeset(external_identity, %User{id: user_id}, attrs) do
    changeset(external_identity, Map.put(Map.new(attrs), :user_id, user_id))
  end

  def touch_changeset(external_identity, attrs) do
    changeset(external_identity, attrs)
  end

  defp normalize_required_string(value) when is_binary(value), do: String.trim(value)
  defp normalize_required_string(value), do: value

  defp normalize_optional_email(value) when is_binary(value) do
    value
    |> String.trim()
    |> String.downcase()
    |> case do
      "" -> nil
      email -> email
    end
  end

  defp normalize_optional_email(value), do: value

  defp ensure_claims(changeset) do
    if get_field(changeset, :claims) do
      changeset
    else
      put_change(changeset, :claims, %{})
    end
  end
end
