defmodule Grimoire.Collection.ExportTest do
  use Grimoire.DataCase

  import Grimoire.AccountsFixtures
  import Grimoire.CollectionFixtures

  alias Grimoire.Collection.Export

  test "build_payload exports grouped collection summaries for a single user email" do
    user = user_fixture(%{email: "collector@example.com"})
    scope = user_scope_fixture(user)

    mtg_card_fixture(scope, %{name: "Lightning Bolt", quantity: 3, notes: "binder"})
    card_fixture(scope, %{name: "Pikachu", quantity: 2, notes: "trade box"})

    payload = Export.build_payload(user_email: user.email)

    assert payload.format_version == 1
    assert payload.app == "grimoire"
    assert is_binary(payload.exported_at)
    assert [%{email: "collector@example.com"} = export_user] = payload.users
    assert export_user.grouped_entry_count == 2
    assert export_user.total_copies == 5

    assert Enum.any?(export_user.cards, fn card ->
             card.name == "Lightning Bolt" and card.quantity == 3 and
               card.catalog_print_id != nil and card.finish == :nonfoil
           end)

    assert Enum.any?(export_user.cards, fn card ->
             card.name == "Pikachu" and card.quantity == 2 and card.game == :pokemon
           end)
  end

  test "export! writes the grouped backup payload to disk" do
    user = user_fixture(%{email: "writer@example.com"})
    scope = user_scope_fixture(user)
    card_fixture(scope, %{name: "Charizard", quantity: 4})

    path = "tmp/backups/test-collection-export.json"

    on_exit(fn -> File.rm(path) end)

    assert %{path: ^path, payload: payload} = Export.export!(path: path, user_email: user.email)
    assert File.exists?(path)

    decoded = path |> File.read!() |> Jason.decode!()

    assert decoded["format_version"] == 1
    assert decoded["users"] == Jason.decode!(Jason.encode!(payload.users))
  end
end
