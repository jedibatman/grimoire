defmodule Grimoire.Oauth.ResourceOwners do
  @moduledoc """
  Boruta adapter that bridges canonical users to OIDC resource owners.
  """

  @behaviour Boruta.Oauth.ResourceOwners

  alias Boruta.Oauth.{ResourceOwner, Scope}
  alias Grimoire.Accounts
  alias Grimoire.Accounts.User

  @scopes Application.compile_env(:grimoire, :initial_oauth_scopes, [])

  @impl true
  def get_by(username: username) when is_binary(username) do
    case Accounts.get_user_by_email(username) do
      %User{} = user -> {:ok, to_resource_owner(user)}
      _ -> {:error, "User not found."}
    end
  end

  def get_by(sub: sub) when is_binary(sub) do
    case Accounts.get_user(sub) do
      %User{} = user -> {:ok, to_resource_owner(user)}
      _ -> {:error, "User not found."}
    end
  end

  @impl true
  def check_password(%ResourceOwner{username: username}, password) do
    case Accounts.get_user_by_email_and_password(username, password) do
      %User{} -> :ok
      _ -> {:error, "Invalid email or password."}
    end
  end

  @impl true
  def authorized_scopes(%ResourceOwner{} = resource_owner) do
    admin? = admin_resource_owner?(resource_owner)

    Enum.map(@scopes, fn
      "catalog:admin" when not admin? -> nil
      "openid" -> Scope.openid()
      scope -> %Scope{name: scope}
    end)
    |> Enum.reject(&is_nil/1)
  end

  @impl true
  def claims(%ResourceOwner{username: username}, "email") do
    %{"email" => username, "email_verified" => true}
  end

  def claims(%ResourceOwner{username: username}, "profile") do
    %{"preferred_username" => username}
  end

  def claims(_resource_owner, _scope), do: %{}

  defp to_resource_owner(%User{} = user) do
    %ResourceOwner{
      sub: user.id,
      username: user.email,
      last_login_at: user.last_login_at || user.confirmed_at || user.inserted_at
    }
  end

  defp admin_resource_owner?(%ResourceOwner{sub: sub}) when is_binary(sub) do
    case Accounts.get_user(sub) do
      %User{is_admin: true} -> true
      _ -> false
    end
  end

  defp admin_resource_owner?(%ResourceOwner{username: username}) when is_binary(username) do
    case Accounts.get_user_by_email(username) do
      %User{is_admin: true} -> true
      _ -> false
    end
  end

  defp admin_resource_owner?(_resource_owner), do: false
end
