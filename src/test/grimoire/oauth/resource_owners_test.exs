defmodule Grimoire.Oauth.ResourceOwnersTest do
  use Grimoire.DataCase

  import Grimoire.AccountsFixtures

  alias Grimoire.Oauth.ResourceOwners

  test "authorized_scopes/1 excludes catalog:admin for non-admin users" do
    user = user_fixture()

    {:ok, resource_owner} = ResourceOwners.get_by(sub: user.id)

    scope_names =
      resource_owner
      |> ResourceOwners.authorized_scopes()
      |> Enum.map(& &1.name)

    refute "catalog:admin" in scope_names
  end

  test "authorized_scopes/1 includes catalog:admin for admin users" do
    user = user_fixture(%{is_admin: true})

    {:ok, resource_owner} = ResourceOwners.get_by(sub: user.id)

    scope_names =
      resource_owner
      |> ResourceOwners.authorized_scopes()
      |> Enum.map(& &1.name)

    assert "catalog:admin" in scope_names
  end
end
