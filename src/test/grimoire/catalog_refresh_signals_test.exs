defmodule Grimoire.CatalogRefreshSignalsTest do
  use Grimoire.DataCase

  import Grimoire.CatalogFixtures

  alias Grimoire.Catalog.{CatalogSet, RefreshSignals, Scryfall, SetFamily}

  setup do
    bypass = Bypass.open()
    previous_config = Application.get_env(:grimoire, Scryfall, [])

    Application.put_env(
      :grimoire,
      Scryfall,
      Keyword.merge(previous_config, api_base_url: "http://127.0.0.1:#{bypass.port}")
    )

    on_exit(fn ->
      Application.put_env(:grimoire, Scryfall, previous_config)
    end)

    %{bypass: bypass}
  end

  test "evaluate/1 queues when default_cards metadata changes", %{bypass: bypass} do
    baseline_import =
      catalog_import_fixture(%{
        download_uri: "https://data.scryfall.io/default-cards/default-cards.json",
        source_updated_at: parse_datetime!("2026-04-01T12:00:00Z"),
        size: 528_734_000
      })

    insert_catalog_sets!(baseline_import, load_sets_fixture_rows())

    Bypass.expect_once(bypass, "GET", "/bulk-data", fn conn ->
      json(conn, 200, %{
        "data" => [
          %{
            "type" => "default_cards",
            "download_uri" => "https://data.scryfall.io/default-cards/default-cards.json",
            "updated_at" => "2026-04-02T12:00:00Z",
            "size" => 528_734_484
          }
        ]
      })
    end)

    Bypass.expect_once(bypass, "GET", "/sets", fn conn ->
      json(conn, 200, %{"data" => load_sets_fixture_rows()})
    end)

    evaluation = RefreshSignals.evaluate()

    assert evaluation.decision == "queue"
    assert evaluation.signal_keys == ["bulk_metadata_updated"]
    assert evaluation.reason_summary =~ "default_cards metadata changed"
    assert evaluation.error_summary == nil
    assert evaluation.observed_bulk_updated_at == parse_datetime!("2026-04-02T12:00:00Z")
    assert evaluation.observed_bulk_size == 528_734_484
    assert evaluation.observed_sets_updated_at
    assert evaluation.observed_set_codes == []
    assert evaluation.snapshot_job_id == nil
  end

  test "evaluate/1 queues when released Standard-family set metadata drifts", %{bypass: bypass} do
    source_updated_at = parse_datetime!("2026-04-02T12:00:00Z")

    baseline_import =
      catalog_import_fixture(%{
        download_uri: "https://data.scryfall.io/default-cards/default-cards.json",
        source_updated_at: source_updated_at,
        size: 528_734_484
      })

    local_rows = Enum.reject(load_sets_fixture_rows(), &(&1["code"] == "dmc"))
    insert_catalog_sets!(baseline_import, local_rows)

    Bypass.expect_once(bypass, "GET", "/bulk-data", fn conn ->
      json(conn, 200, %{
        "data" => [
          %{
            "type" => "default_cards",
            "download_uri" => "https://data.scryfall.io/default-cards/default-cards.json",
            "updated_at" => "2026-04-02T12:00:00Z",
            "size" => 528_734_484
          }
        ]
      })
    end)

    Bypass.expect_once(bypass, "GET", "/sets", fn conn ->
      json(conn, 200, %{"data" => load_sets_fixture_rows()})
    end)

    evaluation = RefreshSignals.evaluate()

    assert evaluation.decision == "queue"
    assert evaluation.signal_keys == ["released_standard_family_delta"]
    assert evaluation.reason_summary =~ "Released Standard-family set metadata changed"
    assert evaluation.reason_summary =~ "DMC"
    assert evaluation.error_summary == nil
    assert evaluation.observed_set_codes == ["DMC"]
  end

  test "evaluate/1 skips without a successful snapshot baseline" do
    evaluation =
      RefreshSignals.evaluate(
        bulk_fetcher: fn ->
          flunk("bulk metadata should not be fetched without a snapshot baseline")
        end,
        sets_fetcher: fn ->
          flunk("set metadata should not be fetched without a snapshot baseline")
        end
      )

    assert evaluation.decision == "skip"
    assert evaluation.signal_keys == []
    assert evaluation.reason_summary =~ "No successful snapshot baseline"
    assert evaluation.error_summary == nil
  end

  test "evaluate/1 skips unreleased, non-standard, and malformed sets drift", %{bypass: bypass} do
    now = ~U[2025-07-01 12:00:00Z]

    baseline_import =
      catalog_import_fixture(%{
        download_uri: "https://data.scryfall.io/default-cards/default-cards.json",
        source_updated_at: parse_datetime!("2025-07-01T12:00:00Z"),
        size: 528_734_484
      })

    insert_catalog_sets!(baseline_import, load_sets_fixture_rows())

    remote_rows =
      load_sets_fixture_rows()
      |> Enum.map(fn
        %{"code" => "jmp"} = row ->
          Map.put(row, "name", "Jumpstart (cosmetic drift)")

        %{"code" => "eoe"} = row ->
          Map.put(row, "parent_set_code", "isd")

        %{"code" => "eos"} = row ->
          Map.put(row, "parent_set_code", "akh")

        row ->
          row
      end)
      |> Kernel.++([
        %{"id" => "malformed-1", "code" => nil, "set_type" => "promo", "released_at" => nil},
        %{
          "id" => "malformed-2",
          "code" => "bad",
          "set_type" => 123,
          "released_at" => "2025-01-01"
        }
      ])

    Bypass.expect_once(bypass, "GET", "/bulk-data", fn conn ->
      json(conn, 200, %{
        "data" => [
          %{
            "type" => "default_cards",
            "download_uri" => "https://data.scryfall.io/default-cards/default-cards.json",
            "updated_at" => "2025-07-01T12:00:00Z",
            "size" => 528_734_484
          }
        ]
      })
    end)

    Bypass.expect_once(bypass, "GET", "/sets", fn conn ->
      json(conn, 200, %{"data" => remote_rows})
    end)

    evaluation = RefreshSignals.evaluate(now: now)

    assert evaluation.decision == "skip"
    assert evaluation.signal_keys == []
    assert evaluation.reason_summary == "No queue-worthy Scryfall signal changes were detected."
    assert evaluation.error_summary == nil
    assert evaluation.observed_set_codes == []
  end

  test "evaluate/1 fails closed when bulk metadata is missing required fields", %{bypass: bypass} do
    baseline_import =
      catalog_import_fixture(%{
        download_uri: "https://data.scryfall.io/default-cards/default-cards.json",
        source_updated_at: parse_datetime!("2026-04-02T12:00:00Z"),
        size: 528_734_484
      })

    insert_catalog_sets!(baseline_import, load_sets_fixture_rows())

    Bypass.expect_once(bypass, "GET", "/bulk-data", fn conn ->
      json(conn, 200, %{
        "data" => [
          %{
            "type" => "default_cards",
            "updated_at" => "2026-04-02T12:00:00Z",
            "size" => 528_734_484
          }
        ]
      })
    end)

    evaluation = RefreshSignals.evaluate()

    assert evaluation.decision == "failed"
    assert evaluation.signal_keys == []
    assert evaluation.reason_summary =~ "missing required default_cards fields"
    assert evaluation.error_summary =~ "download_uri"
    assert evaluation.observed_bulk_updated_at == nil
    assert evaluation.observed_bulk_size == nil
    assert evaluation.observed_sets_updated_at == nil
    assert evaluation.observed_set_codes == []
  end

  test "evaluate/1 fails closed on a bulk metadata 5xx response", %{bypass: bypass} do
    baseline_import =
      catalog_import_fixture(%{
        download_uri: "https://data.scryfall.io/default-cards/default-cards.json",
        source_updated_at: parse_datetime!("2026-04-02T12:00:00Z"),
        size: 528_734_484
      })

    insert_catalog_sets!(baseline_import, load_sets_fixture_rows())

    Bypass.expect_once(bypass, "GET", "/bulk-data", fn conn ->
      json(conn, 500, %{"error" => "upstream exploded"})
    end)

    evaluation = RefreshSignals.evaluate()

    assert evaluation.decision == "failed"
    assert evaluation.signal_keys == []
    assert evaluation.reason_summary =~ "fetching Scryfall bulk metadata"
    assert evaluation.error_summary
    assert evaluation.observed_set_codes == []
  end

  test "evaluate/1 fails closed on invalid sets JSON", %{bypass: bypass} do
    baseline_import =
      catalog_import_fixture(%{
        download_uri: "https://data.scryfall.io/default-cards/default-cards.json",
        source_updated_at: parse_datetime!("2026-04-02T12:00:00Z"),
        size: 528_734_484
      })

    insert_catalog_sets!(baseline_import, load_sets_fixture_rows())

    Bypass.expect_once(bypass, "GET", "/bulk-data", fn conn ->
      json(conn, 200, %{
        "data" => [
          %{
            "type" => "default_cards",
            "download_uri" => "https://data.scryfall.io/default-cards/default-cards.json",
            "updated_at" => "2026-04-02T12:00:00Z",
            "size" => 528_734_484
          }
        ]
      })
    end)

    Bypass.expect_once(bypass, "GET", "/sets", fn conn ->
      conn
      |> Plug.Conn.put_resp_content_type("application/json")
      |> Plug.Conn.resp(200, "not-json")
    end)

    evaluation = RefreshSignals.evaluate()

    assert evaluation.decision == "failed"
    assert evaluation.signal_keys == []
    assert evaluation.reason_summary =~ "fetching Scryfall set metadata"
    assert evaluation.error_summary
  end

  test "evaluate/1 fails closed on timeout errors" do
    baseline_import =
      catalog_import_fixture(%{
        download_uri: "https://data.scryfall.io/default-cards/default-cards.json",
        source_updated_at: parse_datetime!("2026-04-02T12:00:00Z"),
        size: 528_734_484
      })

    evaluation =
      RefreshSignals.evaluate(
        baseline_import: baseline_import,
        local_sets: [],
        bulk_fetcher: fn -> raise Req.TransportError, reason: :timeout end,
        sets_fetcher: fn -> flunk("set metadata should not be fetched after a bulk timeout") end
      )

    assert evaluation.decision == "failed"
    assert evaluation.signal_keys == []
    assert evaluation.reason_summary =~ "fetching Scryfall bulk metadata"
    assert evaluation.error_summary =~ "timeout"
  end

  defp load_sets_fixture_rows do
    sets_fixture_path()
    |> File.read!()
    |> Jason.decode!()
  end

  defp insert_catalog_sets!(import, rows) do
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    rows
    |> SetFamily.resolve()
    |> Map.values()
    |> Enum.each(fn row ->
      Repo.insert!(%CatalogSet{
        code: row.code,
        scryfall_id: row.scryfall_id,
        name: row.name,
        set_type: row.set_type,
        released_at: row.released_at,
        parent_set_code: row.parent_set_code,
        icon_svg_uri: row.icon_svg_uri,
        search_uri: row.search_uri,
        card_count: row.card_count,
        digital: row.digital,
        standard_release_root_code: row.standard_release_root_code,
        is_mainline_standard_release: row.is_mainline_standard_release,
        is_standard_release_member: row.is_standard_release_member,
        catalog_import_id: import.id,
        inserted_at: now,
        updated_at: now
      })
    end)
  end

  defp parse_datetime!(value) do
    {:ok, datetime, _offset} = DateTime.from_iso8601(value)
    DateTime.truncate(datetime, :second)
  end

  defp json(conn, status, payload) do
    body = Jason.encode!(payload)

    conn
    |> Plug.Conn.put_resp_content_type("application/json")
    |> Plug.Conn.resp(status, body)
  end
end
