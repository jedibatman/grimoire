defmodule Grimoire.AccountsFixtures do
  @moduledoc """
  This module defines test helpers for creating
  entities via the `Grimoire.Accounts` context.
  """

  import Ecto.Query

  alias Grimoire.Accounts
  alias Grimoire.Accounts.Scope

  def unique_user_email, do: "user#{System.unique_integer()}@example.com"
  def valid_user_password, do: "hello world!"

  def valid_user_attributes(attrs \\ %{}) do
    Enum.into(attrs, %{
      email: unique_user_email()
    })
  end

  def unconfirmed_user_fixture(attrs \\ %{}) do
    {:ok, user} =
      attrs
      |> valid_user_attributes()
      |> Accounts.register_user()

    user
  end

  def user_fixture(attrs \\ %{}) do
    attrs_map = Map.new(attrs)
    desired_admin? = Map.get(attrs_map, :is_admin) || Map.get(attrs_map, "is_admin", false)

    desired_analytics_access? =
      Map.get(attrs_map, :analytics_access) || Map.get(attrs_map, "analytics_access", false)

    desired_locale =
      Map.get(attrs_map, :preferred_locale) || Map.get(attrs_map, "preferred_locale")

    user = unconfirmed_user_fixture(attrs)

    token =
      extract_user_token(fn url ->
        Accounts.deliver_login_instructions(user, url)
      end)

    {:ok, {user, _expired_tokens}} =
      Accounts.login_user_by_magic_link(token)

    user =
      if desired_locale do
        {:ok, user} = Accounts.update_user_locale(user, %{preferred_locale: desired_locale})
        user
      else
        user
      end

    user =
      if desired_admin? do
        {:ok, user} = Accounts.promote_user_to_admin(user.email)
        user
      else
        user
      end

    if desired_analytics_access? do
      {:ok, user} = Accounts.grant_user_analytics_access(user.email)
      user
    else
      user
    end
  end

  def analytics_user_fixture(attrs \\ %{}) do
    user_fixture(Enum.into(attrs, %{analytics_access: true}))
  end

  def user_scope_fixture do
    user = user_fixture()
    user_scope_fixture(user)
  end

  def user_scope_fixture(user) do
    Scope.for_user(user)
  end

  def set_password(user) do
    {:ok, {user, _expired_tokens}} =
      Accounts.update_user_password(user, %{password: valid_user_password()})

    user
  end

  def extract_user_token(fun) do
    {:ok, captured_email} = fun.(&"[TOKEN]#{&1}[TOKEN]")
    [_, token | _] = String.split(captured_email.text_body, "[TOKEN]")
    token
  end

  def override_token_authenticated_at(token, authenticated_at) when is_binary(token) do
    Grimoire.Repo.update_all(
      from(t in Accounts.UserToken,
        where: t.token == ^token
      ),
      set: [authenticated_at: authenticated_at]
    )
  end

  def generate_user_magic_link_token(user) do
    {encoded_token, user_token} = Accounts.UserToken.build_email_token(user, "login")
    Grimoire.Repo.insert!(user_token)
    {encoded_token, user_token.token}
  end

  def offset_user_token(token, amount_to_add, unit) do
    dt = DateTime.add(DateTime.utc_now(:second), amount_to_add, unit)

    Grimoire.Repo.update_all(
      from(ut in Accounts.UserToken, where: ut.token == ^token),
      set: [inserted_at: dt, authenticated_at: dt]
    )
  end

  @doc """
  Generate a external_identity.
  """
  def external_identity_fixture(scope, attrs \\ %{}) do
    attrs =
      Enum.into(attrs, %{
        claims: %{},
        email: "identity#{System.unique_integer()}@example.com",
        email_verified: true,
        issuer: "https://issuer.example.com",
        last_used_at: ~U[2026-03-24 21:22:00Z],
        provider: "provider-#{System.unique_integer([:positive])}",
        subject: "subject-#{System.unique_integer([:positive])}"
      })

    {:ok, external_identity} = Grimoire.Accounts.create_external_identity(scope, attrs)
    external_identity
  end
end
