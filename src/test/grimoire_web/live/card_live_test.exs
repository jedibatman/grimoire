defmodule GrimoireWeb.CardLiveTest do
  use GrimoireWeb.ConnCase

  import Ecto.Query
  import Phoenix.LiveViewTest
  import Grimoire.AccountsFixtures
  import Grimoire.CatalogFixtures
  import Grimoire.CollectionFixtures

  alias Grimoire.Collection.Card
  alias Grimoire.Repo

  @create_attrs %{
    name: "some name",
    game: "pokemon",
    set_code: "svp",
    collector_number: "123",
    quantity: 42,
    finish: "nonfoil",
    condition: "near_mint",
    notes: "some notes"
  }
  @update_attrs %{
    name: "some updated name",
    game: "pokemon",
    set_code: "base1",
    collector_number: "7",
    quantity: 43,
    finish: "foil",
    condition: "light_played",
    notes: "some updated notes"
  }
  @invalid_attrs %{name: nil, game: "pokemon", quantity: nil, condition: "near_mint"}

  setup :register_and_log_in_user

  defp create_card(%{scope: scope}) do
    card = card_fixture(scope)

    %{card: card}
  end

  describe "Index" do
    setup [:create_card]

    test "lists all cards", %{conn: conn, card: card} do
      {:ok, _index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Collection"
      assert html =~ card.name
      assert html =~ "Nonfoil"
    end

    test "analytics entry stays locked for free-tier users", %{conn: conn} do
      {:ok, _index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Premium analytics"
      assert html =~ "Locked for this account"
      assert html =~ "Ask an operator to grant access"
      refute html =~ "Open analytics"
    end

    test "analytics entry opens for premium-tier users" do
      user = analytics_user_fixture()
      conn = build_conn() |> log_in_user(user)

      {:ok, _index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Premium analytics"
      assert html =~ "Open analytics"
      assert html =~ ~p"/analytics"
      refute html =~ "Locked for this account"
    end

    test "manual new form defaults quantity to 1 and keeps finish explicit", %{conn: conn} do
      {:ok, form_live, _html} =
        live(conn, ~p"/cards/new?#{%{game: "other", acquisition_context: "manual"}}")

      assert_quantity_value(form_live, 1)
      assert_selected_finish(form_live, "unknown", "Select a finish")
    end

    test "catalog-backed new forms auto-select only safe single-finish defaults", %{conn: conn} do
      nonfoil_only_print =
        catalog_print_fixture(%{
          id: "82000000-0000-0000-0000-000000000811",
          set_code: "N11",
          set_name: "Nonfoil Set",
          finishes: ["nonfoil"],
          nonfoil: true,
          foil: false
        })

      foil_only_print =
        catalog_print_fixture(%{
          id: "82000000-0000-0000-0000-000000000812",
          set_code: "F11",
          set_name: "Foil Set",
          finishes: ["foil"],
          nonfoil: false,
          foil: true
        })

      set_finish_availability(nonfoil_only_print, nonfoil: true, foil: false, etched: false)
      set_finish_availability(foil_only_print, nonfoil: false, foil: true, etched: false)

      {:ok, nonfoil_live, _html} =
        live(conn, ~p"/cards/new?catalog_print_id=#{nonfoil_only_print.id}")

      assert_quantity_value(nonfoil_live, 1)
      assert_selected_finish(nonfoil_live, "nonfoil", "Nonfoil")

      {:ok, foil_live, _html} = live(conn, ~p"/cards/new?catalog_print_id=#{foil_only_print.id}")
      assert_quantity_value(foil_live, 1)
      assert_selected_finish(foil_live, "foil", "Foil")
    end

    test "catalog-backed new forms keep multi-finish and unknown-finish prints explicit", %{
      conn: conn
    } do
      multi_finish_print =
        catalog_print_fixture(%{
          id: "83000000-0000-0000-0000-000000000811",
          set_code: "MF1",
          set_name: "Multi Finish Set",
          finishes: ["nonfoil", "foil"],
          nonfoil: true,
          foil: true
        })

      unknown_finish_print =
        catalog_print_fixture(%{
          id: "83000000-0000-0000-0000-000000000812",
          name: "Mystery Bolt",
          set_code: "UF1",
          set_name: "Unknown Finish Set",
          collector_number: "147",
          finishes: [],
          nonfoil: false,
          foil: false
        })

      set_finish_availability(multi_finish_print, nonfoil: true, foil: true, etched: false)
      set_finish_availability(unknown_finish_print, nonfoil: false, foil: false, etched: false)

      {:ok, multi_finish_live, _html} =
        live(conn, ~p"/cards/new?catalog_print_id=#{multi_finish_print.id}")

      assert_quantity_value(multi_finish_live, 1)
      assert_selected_finish(multi_finish_live, "unknown", "Select a finish")

      {:ok, unknown_finish_live, _html} =
        live(conn, ~p"/cards/new?catalog_print_id=#{unknown_finish_print.id}")

      assert_quantity_value(unknown_finish_live, 1)
      assert_selected_finish(unknown_finish_live, "unknown", "Select a finish")
    end

    test "edit forms keep saved quantity and finish selections", %{conn: conn, scope: scope} do
      catalog_print =
        catalog_print_fixture(%{
          id: "84000000-0000-0000-0000-000000000811",
          set_code: "EDT",
          set_name: "Edit Set",
          finishes: ["nonfoil", "foil"],
          nonfoil: true,
          foil: true
        })

      set_finish_availability(catalog_print, nonfoil: true, foil: true, etched: false)

      card =
        mtg_card_fixture(scope, %{
          catalog_print: catalog_print,
          quantity: 3,
          finish: "foil",
          condition: "light_played",
          notes: "binder"
        })

      {:ok, form_live, _html} = live(conn, ~p"/cards/#{card.id}/edit")

      assert_quantity_value(form_live, 3)
      assert_selected_finish(form_live, "foil", "Foil")
    end

    test "catalog-backed MTG forms show condition-assist research while manual forms stay unchanged",
         %{
           conn: conn,
           scope: scope
         } do
      catalog_print =
        catalog_print_fixture(%{
          id: "85000000-0000-0000-0000-000000000811",
          name: "Research Bolt",
          set_code: "RSH",
          set_name: "Research Set",
          collector_number: "5",
          finishes: ["nonfoil"],
          nonfoil: true,
          foil: false
        })

      set_finish_availability(catalog_print, nonfoil: true, foil: false, etched: false)

      card =
        mtg_card_fixture(scope, %{
          catalog_print: catalog_print,
          quantity: 1,
          finish: "nonfoil",
          condition: "near_mint",
          notes: "existing"
        })

      {:ok, new_live, new_html} = live(conn, ~p"/cards/new?catalog_print_id=#{catalog_print.id}")

      assert new_html =~ "Condition-assist research"
      assert new_html =~ "Condition research photo"
      assert new_html =~ "saved source of truth"
      assert new_html =~ ~s(capture="environment")
      refute new_html =~ "card[condition_assist]"
      assert has_element?(new_live, "#condition-assist-section")
      assert has_element?(new_live, "input[type='file']")

      {:ok, edit_live, edit_html} = live(conn, ~p"/cards/#{card.id}/edit")

      assert edit_html =~ "Condition-assist research"
      assert has_element?(edit_live, "#condition-assist-section")

      {:ok, manual_live, manual_html} =
        live(conn, ~p"/cards/new?#{%{game: "other", acquisition_context: "manual"}}")

      refute manual_html =~ "Condition-assist research"
      refute has_element?(manual_live, "#condition-assist-section")
      refute has_element?(manual_live, "input[type='file']")
    end

    test "catalog-backed MTG forms stage remove and re-add one research photo without changing save semantics",
         %{conn: conn} do
      catalog_print =
        catalog_print_fixture(%{
          id: "85000000-0000-0000-0000-000000000812",
          name: "Preview Bolt",
          set_code: "PRV",
          set_name: "Preview Set",
          collector_number: "12",
          finishes: ["nonfoil"],
          nonfoil: true,
          foil: false
        })

      set_finish_availability(catalog_print, nonfoil: true, foil: false, etched: false)

      {:ok, form_live, _html} = live(conn, ~p"/cards/new?catalog_print_id=#{catalog_print.id}")

      upload =
        file_input(form_live, "#card-form", :condition_assist, [
          upload_fixture("condition_assist_card.jpg", "image/jpeg")
        ])

      assert render_upload(upload, "condition_assist_card.jpg") =~ "Research photo staged"

      staged_html = render(form_live)
      assert staged_html =~ "Research photo staged"
      assert staged_html =~ "Upload progress: 100%"
      refute staged_html =~ "condition_assist_card.jpg"
      refute has_element?(form_live, "[name='card[condition_assist]']")

      form_live
      |> element("button[phx-click='remove-condition-assist']", "Remove photo")
      |> render_click()

      removed_html = render(form_live)
      refute removed_html =~ "Research photo staged"
      refute removed_html =~ "Upload progress: 100%"

      readded_upload =
        file_input(form_live, "#card-form", :condition_assist, [
          upload_fixture("condition_assist_card.jpg", "image/jpeg")
        ])

      assert render_upload(readded_upload, "condition_assist_card.jpg") =~ "Research photo staged"

      submit_result =
        form_live
        |> form("#card-form",
          card: %{
            catalog_print_id: catalog_print.id,
            quantity: 2,
            finish: "nonfoil",
            condition: "light_played",
            notes: "research only"
          }
        )
        |> render_submit()

      assert {:error, {:live_redirect, %{to: path}}} = submit_result
      assert path == ~p"/cards"

      assert {:ok, _index_live, index_html} = follow_redirect(submit_result, conn, ~p"/cards")
      assert index_html =~ "Card created successfully"
      assert index_html =~ catalog_print.name
    end

    test "staged condition-assist photos survive validation rerenders and save only the manual condition choice",
         %{conn: conn, scope: scope} do
      catalog_print =
        catalog_print_fixture(%{
          id: "85000000-0000-0000-0000-000000000815",
          name: "Manual Truth Bolt",
          set_code: "MTR",
          set_name: "Manual Truth Set",
          collector_number: "27",
          finishes: ["nonfoil"],
          nonfoil: true,
          foil: false
        })

      set_finish_availability(catalog_print, nonfoil: true, foil: false, etched: false)

      {:ok, form_live, _html} = live(conn, ~p"/cards/new?catalog_print_id=#{catalog_print.id}")

      upload =
        file_input(form_live, "#card-form", :condition_assist, [
          upload_fixture("condition_assist_card.jpg", "image/jpeg")
        ])

      assert render_upload(upload, "condition_assist_card.jpg") =~ "Research photo staged"

      invalid_html =
        form_live
        |> form("#card-form",
          card: %{
            catalog_print_id: catalog_print.id,
            quantity: 0,
            finish: "nonfoil",
            condition: "damaged",
            notes: "manual wins"
          }
        )
        |> render_submit()

      assert invalid_html =~ "must be greater than"
      assert invalid_html =~ "Research photo staged"
      assert invalid_html =~ "Upload progress: 100%"

      submit_result =
        form_live
        |> form("#card-form",
          card: %{
            catalog_print_id: catalog_print.id,
            quantity: 1,
            finish: "nonfoil",
            condition: "damaged",
            notes: "manual wins"
          }
        )
        |> render_submit()

      assert {:error, {:live_redirect, %{to: path}}} = submit_result
      assert path == ~p"/cards"

      assert {:ok, _index_live, index_html} = follow_redirect(submit_result, conn, ~p"/cards")
      assert index_html =~ "Card created successfully"
      assert index_html =~ catalog_print.name

      assert %Card{} =
               saved_card =
               Repo.get_by!(Card,
                 user_id: scope.user.id,
                 catalog_print_id: catalog_print.id,
                 notes: "manual wins"
               )

      assert saved_card.quantity == 1
      assert saved_card.finish == :nonfoil
      assert saved_card.condition == :damaged
    end

    test "invalid condition-assist uploads stay inline and do not block manual condition entry",
         %{
           conn: conn
         } do
      catalog_print =
        catalog_print_fixture(%{
          id: "85000000-0000-0000-0000-000000000813",
          name: "Validation Bolt",
          set_code: "VAL",
          set_name: "Validation Set",
          collector_number: "18",
          finishes: ["nonfoil"],
          nonfoil: true,
          foil: false
        })

      set_finish_availability(catalog_print, nonfoil: true, foil: false, etched: false)

      {:ok, form_live, _html} = live(conn, ~p"/cards/new?catalog_print_id=#{catalog_print.id}")

      invalid_upload =
        file_input(form_live, "#card-form", :condition_assist, [
          %{
            last_modified: 1_726_000_000_000,
            name: "notes.txt",
            content: "not an image",
            size: byte_size("not an image"),
            type: "text/plain"
          }
        ])

      assert {:error, [[_ref, :not_accepted]]} = render_upload(invalid_upload, "notes.txt")

      assert render(form_live) =~
               "Condition research photo must be a JPG, PNG, GIF, or WEBP image."

      assert has_element?(form_live, "select[name='card[condition]']")
      refute has_element?(form_live, "[name='card[condition_assist]']")

      submit_result =
        form_live
        |> form("#card-form",
          card: %{
            catalog_print_id: catalog_print.id,
            quantity: 1,
            finish: "nonfoil",
            condition: "damaged",
            notes: "manual wins"
          }
        )
        |> render_submit()

      assert {:error, {:live_redirect, %{to: path}}} = submit_result
      assert path == ~p"/cards"

      assert {:ok, _index_live, index_html} = follow_redirect(submit_result, conn, ~p"/cards")
      assert index_html =~ "Card created successfully"
      assert index_html =~ catalog_print.name
    end

    test "oversized condition-assist uploads surface inline size errors", %{conn: conn} do
      catalog_print =
        catalog_print_fixture(%{
          id: "85000000-0000-0000-0000-000000000814",
          name: "Oversize Bolt",
          set_code: "OVR",
          set_name: "Oversize Set",
          collector_number: "23",
          finishes: ["nonfoil"],
          nonfoil: true,
          foil: false
        })

      set_finish_availability(catalog_print, nonfoil: true, foil: false, etched: false)

      {:ok, form_live, _html} = live(conn, ~p"/cards/new?catalog_print_id=#{catalog_print.id}")

      oversized_upload =
        file_input(form_live, "#card-form", :condition_assist, [
          upload_fixture("condition_assist_card_oversize.jpg", "image/jpeg")
        ])

      assert {:error, [[_ref, :too_large]]} =
               render_upload(oversized_upload, "condition_assist_card_oversize.jpg")

      assert render(form_live) =~ "Condition research photo must be 2 MB or smaller."

      assert has_element?(form_live, "select[name='card[condition]']")
      refute has_element?(form_live, "[name='card[condition_assist]']")
    end

    test "saves new card", %{conn: conn} do
      {:ok, index_live, _html} = live(conn, ~p"/cards")

      assert {:ok, form_live, _} =
               index_live
               |> element("a.btn", "Manual add")
               |> render_click()
               |> follow_redirect(
                 conn,
                 ~p"/cards/new?#{%{game: "other", acquisition_context: "manual"}}"
               )

      assert render(form_live) =~ "New Card"

      assert form_live
             |> form("#card-form", card: @invalid_attrs)
             |> render_change() =~ "can&#39;t be blank"

      assert {:ok, index_live, _html} =
               form_live
               |> form("#card-form", card: @create_attrs)
               |> render_submit()
               |> follow_redirect(conn, ~p"/cards")

      html = render(index_live)
      assert html =~ "Card created successfully"
      assert html =~ @create_attrs.name
    end

    test "collection home shows summary cards and name-first sorting", %{conn: conn, scope: scope} do
      alpha_print =
        catalog_print_fixture(%{
          name: "Arcane Signet",
          set_code: "CMM",
          collector_number: "388",
          prices: %{
            "usd" => "1.00",
            "usd_foil" => "2.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      high_value_print =
        catalog_print_fixture(%{
          name: "Cyclonic Rift",
          set_code: "RTR",
          collector_number: "35",
          prices: %{
            "usd" => "8.00",
            "usd_foil" => "12.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      missing_finish_print =
        catalog_print_fixture(%{
          name: "Mystic Remora",
          set_code: "VIS",
          collector_number: "87"
        })

      missing_price_print =
        catalog_print_fixture(%{
          name: "Swords to Plowshares",
          set_code: "2ED",
          collector_number: "41",
          prices: %{
            "usd" => nil,
            "usd_foil" => nil,
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          },
          finishes: ["nonfoil"],
          foil: false,
          nonfoil: true
        })

      mtg_card_fixture(scope, %{
        catalog_print: high_value_print,
        quantity: 3,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "high value"
      })

      mtg_card_fixture(scope, %{
        catalog_print: alpha_print,
        quantity: 1,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "alphabetical first"
      })

      mtg_card_fixture(scope, %{
        catalog_print: missing_finish_print,
        quantity: 2,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "needs finish"
      })

      mtg_card_fixture(scope, %{
        catalog_print: missing_price_print,
        quantity: 1,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "no market price"
      })

      Repo.update_all(
        from(card in Card,
          where:
            card.user_id == ^scope.user.id and
              card.catalog_print_id == ^missing_finish_print.id
        ),
        set: [finish: :unknown]
      )

      {:ok, index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Collection value"
      assert html =~ "Total copies"
      assert html =~ "Unique cards"
      assert html =~ "Name / identity"
      assert html =~ "Highest value"
      assert html =~ "Need finish"
      assert html =~ "Unavailable"
      assert html =~ "No successful pricing refresh has completed yet."

      assert appears_in_order(html, [
               "Collection value",
               "Total copies",
               "Unique cards"
             ])

      assert appears_in_order(html, [
               "Arcane Signet",
               "Cyclonic Rift",
               "Mystic Remora",
               "Swords to Plowshares"
             ])

      index_live
      |> element("button[phx-click='sort'][phx-value-sort='value_desc']", "Highest value")
      |> render_click()

      value_sorted_html = render(index_live)

      assert appears_in_order(value_sorted_html, [
               "Cyclonic Rift",
               "Arcane Signet"
             ])
    end

    test "collection value shows fresh pricing copy when the latest successful refresh is current",
         %{conn: conn, scope: scope} do
      print =
        catalog_print_fixture(%{
          name: "Smothering Tithe",
          set_code: "RNA",
          collector_number: "22",
          prices: %{
            "usd" => "25.00",
            "usd_foil" => "40.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      mtg_card_fixture(scope, %{
        catalog_print: print,
        quantity: 1,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "fresh value"
      })

      pricing_refresh_fixture(%{
        started_at: DateTime.add(DateTime.utc_now(), -1 * 60 * 60, :second),
        finished_at: DateTime.add(DateTime.utc_now(), -1 * 60 * 60, :second)
      })

      {:ok, _index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Based on MTG prices refreshed"
      refute html =~ "may be stale"
    end

    test "collection value warns when the latest successful pricing refresh is stale", %{
      conn: conn,
      scope: scope
    } do
      print =
        catalog_print_fixture(%{
          name: "Dockside Extortionist",
          set_code: "C19",
          collector_number: "24",
          prices: %{
            "usd" => "50.00",
            "usd_foil" => "75.00",
            "usd_etched" => nil,
            "eur" => nil,
            "eur_foil" => nil,
            "tix" => nil
          }
        })

      mtg_card_fixture(scope, %{
        catalog_print: print,
        quantity: 1,
        finish: "nonfoil",
        condition: "near_mint",
        notes: "stale value"
      })

      pricing_refresh_fixture(%{
        started_at: DateTime.add(DateTime.utc_now(), -25 * 60 * 60, :second),
        finished_at: DateTime.add(DateTime.utc_now(), -25 * 60 * 60, :second)
      })

      {:ok, _index_live, html} = live(conn, ~p"/cards")

      assert html =~ "Based on MTG prices last refreshed"
      assert html =~ "may be stale"
    end

    test "updates card in listing", %{conn: conn, card: card} do
      {:ok, index_live, _html} = live(conn, ~p"/cards")

      assert {:ok, form_live, _html} =
               index_live
               |> element("#cards-#{card.id} a", "Edit")
               |> render_click()
               |> follow_redirect(conn, ~p"/cards/#{card.id}/edit")

      assert render(form_live) =~ "Edit Card"

      assert form_live
             |> form("#card-form", card: @invalid_attrs)
             |> render_change() =~ "can&#39;t be blank"

      assert {:ok, index_live, _html} =
               form_live
               |> form("#card-form", card: @update_attrs)
               |> render_submit()
               |> follow_redirect(conn, ~p"/cards")

      html = render(index_live)
      assert html =~ "Card updated successfully"
      assert html =~ @update_attrs.name
    end

    test "deletes card in listing", %{conn: conn, card: card} do
      {:ok, index_live, _html} = live(conn, ~p"/cards")

      assert index_live |> element("#cards-#{card.id} button", "Delete") |> render_click()
      refute has_element?(index_live, "#cards-#{card.id}")
    end
  end

  describe "Show" do
    setup [:create_card]

    test "displays card", %{conn: conn, card: card} do
      {:ok, _show_live, html} = live(conn, ~p"/cards/#{card.id}")

      assert html =~ "Show Card"
      assert html =~ card.name
      assert html =~ "Copies"
    end

    test "updates card and returns to show", %{conn: conn, card: card} do
      {:ok, show_live, _html} = live(conn, ~p"/cards/#{card.id}")

      assert {:ok, form_live, _} =
               show_live
               |> element("a", "Edit")
               |> render_click()
               |> follow_redirect(conn, ~p"/cards/#{card.id}/edit?return_to=show")

      assert render(form_live) =~ "Edit Card"

      assert form_live
             |> form("#card-form", card: @invalid_attrs)
             |> render_change() =~ "can&#39;t be blank"

      submit_result =
        form_live
        |> form("#card-form", card: @update_attrs)
        |> render_submit()

      assert {:error, {:live_redirect, %{to: path}}} = submit_result
      assert path =~ "/cards/"

      assert {:ok, show_live, _html} =
               follow_redirect(submit_result, conn, path)

      html = render(show_live)
      assert html =~ "Card updated successfully"
      assert html =~ @update_attrs.name
    end
  end

  defp assert_quantity_value(live_view, quantity) do
    assert render(live_view) =~ ~s(id="card_quantity" value="#{quantity}")
  end

  defp assert_selected_finish(live_view, value, label) do
    assert render(live_view) =~ ~s(<option selected="" value="#{value}">#{label}</option>)
  end

  defp upload_fixture(filename, type) do
    path = Path.expand("../../support/fixtures/files/#{filename}", __DIR__)

    %{
      last_modified: 1_726_000_000_000,
      name: filename,
      content: File.read!(path),
      size: File.stat!(path).size,
      type: type
    }
  end

  defp set_finish_availability(print, opts) do
    from(catalog_print in Grimoire.Catalog.Print, where: catalog_print.id == ^print.id)
    |> Repo.update_all(
      set: [
        is_nonfoil_available: Keyword.fetch!(opts, :nonfoil),
        is_foil_available: Keyword.fetch!(opts, :foil),
        is_etched_available: Keyword.fetch!(opts, :etched)
      ]
    )

    print
  end

  defp appears_in_order(html, snippets) do
    snippets
    |> Enum.map(&snippet_index(html, &1))
    |> Enum.chunk_every(2, 1, :discard)
    |> Enum.all?(fn [left, right] ->
      is_integer(left) and is_integer(right) and left < right
    end)
  end

  defp snippet_index(html, snippet) do
    case :binary.match(html, snippet) do
      {index, _length} -> index
      :nomatch -> nil
    end
  end
end
