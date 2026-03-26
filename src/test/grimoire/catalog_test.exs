defmodule Grimoire.CatalogTest do
  use Grimoire.DataCase

  import Grimoire.CatalogFixtures

  alias Grimoire.Catalog
  alias Grimoire.Catalog.Import
  alias Grimoire.Catalog.Scryfall
  alias Grimoire.Repo

  test "sync_mtg/1 imports default_cards from fixture data" do
    assert {:ok, import} = Catalog.sync_mtg(from_file: default_cards_fixture_path(), force: true)

    assert import.status == "completed"
    assert import.source_kind == "snapshot"
    assert import.card_count == 4
    assert import.skipped_count == 0
    assert Catalog.catalog_ready?()

    assert {:ok, result} = Catalog.search_mtg_cards(%{"q" => "lightning bolt"})

    assert Enum.take(Enum.map(result.entries, & &1.id), 2) == [
             "00000000-0000-0000-0000-000000000152",
             "00000000-0000-0000-0000-000000000146"
           ]
  end

  test "sync_mtg/1 skips when the bulk metadata matches the latest successful import" do
    bypass = Bypass.open()
    previous_config = Application.get_env(:grimoire, Scryfall, [])
    updated_at = "2026-03-26T15:00:00Z"
    source_updated_at = parse_datetime!(updated_at)

    Application.put_env(
      :grimoire,
      Scryfall,
      Keyword.merge(previous_config, api_base_url: "http://127.0.0.1:#{bypass.port}")
    )

    on_exit(fn ->
      Application.put_env(:grimoire, Scryfall, previous_config)
    end)

    catalog_import_fixture(%{
      download_uri: "https://data.scryfall.io/default-cards/default-cards.json",
      source_updated_at: source_updated_at,
      size: 528_734_484
    })

    Bypass.expect_once(bypass, "GET", "/bulk-data", fn conn ->
      assert Enum.any?(
               Plug.Conn.get_req_header(conn, "user-agent"),
               &String.contains?(&1, "Grimoire")
             )

      assert Enum.any?(
               Plug.Conn.get_req_header(conn, "accept"),
               &String.contains?(&1, "application/json")
             )

      json(conn, 200, %{
        "data" => [
          %{
            "type" => "default_cards",
            "download_uri" => "https://data.scryfall.io/default-cards/default-cards.json",
            "updated_at" => updated_at,
            "size" => 528_734_484
          }
        ]
      })
    end)

    assert {:ok, import} = Catalog.sync_mtg()
    assert import.status == "skipped"
  end

  test "sync_mtg/1 records a failed import when the source file is invalid" do
    invalid_path = temp_fixture_path!("not-json")

    assert {:error, _reason} = Catalog.sync_mtg(from_file: invalid_path, force: true)

    failed_import =
      Repo.one!(
        from import in Import,
          order_by: [desc: import.inserted_at],
          limit: 1
      )

    assert failed_import.status == "failed"
    assert failed_import.error_summary
  end

  test "search_mtg_cards/1 matches face names and filters to a single printing" do
    synced_catalog_fixture()

    assert {:ok, result} =
             Catalog.search_mtg_cards(%{
               "q" => "insectile",
               "set_code" => "isd",
               "collector_number" => "51"
             })

    assert [%{name: "Delver of Secrets // Insectile Aberration", set_code: "ISD"}] =
             result.entries
  end

  test "search_mtg_cards/1 returns fuzzy matches for near-miss spellings" do
    synced_catalog_fixture()

    assert {:ok, result} = Catalog.search_mtg_cards(%{"q" => "lighning bolt"})

    assert [%{name: "Lightning Bolt"} | _rest] = result.entries
  end

  test "list_related_mtg_printings/1 returns sibling printings for the same oracle id" do
    synced_catalog_fixture()
    card = Catalog.get_mtg_card!("00000000-0000-0000-0000-000000000146")

    assert [%{id: "00000000-0000-0000-0000-000000000152"}] =
             Catalog.list_related_mtg_printings(card)
  end

  test "sync_mtg/1 skips rows missing required fields instead of aborting" do
    path =
      temp_fixture_path!(
        Jason.encode!([
          %{
            "id" => "00000000-0000-0000-0000-000000000146",
            "oracle_id" => "10000000-0000-0000-0000-000000000001",
            "name" => "Lightning Bolt",
            "set" => "m11",
            "set_name" => "Magic 2011",
            "collector_number" => "146"
          },
          %{
            "id" => "00000000-0000-0000-0000-000000000147",
            "name" => "Broken Card",
            "set" => "m11",
            "set_name" => "Magic 2011",
            "collector_number" => "147"
          }
        ])
      )

    assert {:ok, import} = Catalog.sync_mtg(from_file: path, force: true)

    assert import.status == "completed"
    assert import.card_count == 1
    assert import.skipped_count == 1
    assert import.warning_summary =~ "missing oracle_id"
  end

  test "sync_mtg/1 imports gzip-compressed snapshot files" do
    assert {:ok, import} =
             Catalog.sync_mtg(from_file: default_cards_fixture_gzip_path(), force: true)

    assert import.status == "completed"
    assert import.card_count == 4
  end

  test "bootstrap_mtg/1 imports the committed development seed and no-ops when already ready" do
    with_seed_fixture(fn ->
      assert {:ok, import} = Catalog.bootstrap_mtg()

      assert import.status == "completed"
      assert import.source_kind == "seed"
      assert import.card_count == 4
      assert {:ok, :noop} = Catalog.bootstrap_mtg()
    end)
  end

  defp parse_datetime!(value) do
    {:ok, datetime, _offset} = DateTime.from_iso8601(value)
    DateTime.truncate(datetime, :second)
  end

  defp temp_fixture_path!(contents) do
    dir = Path.join(System.tmp_dir!(), "grimoire-catalog-tests")
    File.mkdir_p!(dir)
    path = Path.join(dir, "catalog-#{System.unique_integer([:positive])}.json")
    File.write!(path, contents)
    path
  end

  defp json(conn, status, payload) do
    body = Jason.encode!(payload)

    conn
    |> Plug.Conn.put_resp_content_type("application/json")
    |> Plug.Conn.resp(status, body)
  end
end
