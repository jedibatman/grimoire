defmodule Grimoire.CatalogTest do
  use Grimoire.DataCase

  import Grimoire.AccountsFixtures, only: [user_scope_fixture: 0]
  import Grimoire.CatalogFixtures

  alias Grimoire.Catalog
  alias Grimoire.Catalog.Import
  alias Grimoire.Catalog.Scryfall
  alias Grimoire.Catalog.Symbology
  alias Grimoire.Collection
  alias Grimoire.Collection.Card
  alias Grimoire.Repo

  test "sync_mtg/1 imports default_cards from fixture data into Oracle cards and prints" do
    assert {:ok, import} =
             Catalog.sync_mtg(
               from_file: default_cards_fixture_path(),
               sets_from_file: sets_fixture_path(),
               force: true
             )

    assert import.status == "completed"
    assert import.source_kind == "snapshot"
    assert import.selection == Catalog.full_catalog_selection()
    assert import.oracle_count == 4
    assert import.print_count == 5
    assert import.card_count == 5
    assert import.set_count == 10
    assert import.skipped_count == 0
    assert Catalog.catalog_ready?()

    assert {:ok, result} = Catalog.search_mtg_oracle_cards(%{"q" => "lightning bolt"})

    assert [%{id: "10000000-0000-0000-0000-000000000001", name: "Lightning Bolt"}] =
             result.entries

    assert {:ok, result} = Catalog.search_mtg_oracle_cards(%{"q" => "command tower"})

    assert [%{id: "10000000-0000-0000-0000-000000000004", name: "Command Tower"}] =
             result.entries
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
      size: 528_734_484,
      selection: Catalog.full_catalog_selection(),
      sets_source_uri: "http://127.0.0.1:#{bypass.port}/sets",
      sets_updated_at: source_updated_at,
      sets_digest: sets_digest!()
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

    Bypass.expect_once(bypass, "GET", "/sets", fn conn ->
      json(conn, 200, Jason.decode!(File.read!(sets_fixture_path())) |> then(&%{"data" => &1}))
    end)

    assert {:ok, import} = Catalog.sync_mtg()
    assert import.status == "skipped"
    assert import.selection == Catalog.full_catalog_selection()
  end

  test "sync_mtg/1 reimports matching legacy snapshots without full selection" do
    bypass = Bypass.open()
    previous_config = Application.get_env(:grimoire, Scryfall, [])

    cache_dir =
      Path.join(System.tmp_dir!(), "grimoire-legacy-snapshot-#{System.unique_integer()}")

    File.mkdir_p!(cache_dir)

    cache_path = Path.join(cache_dir, "default-cards.json")
    File.cp!(default_cards_fixture_path(), cache_path)

    updated_at = "2026-03-26T15:00:00Z"
    source_updated_at = parse_datetime!(updated_at)
    size = File.stat!(cache_path).size

    Application.put_env(
      :grimoire,
      Scryfall,
      Keyword.merge(previous_config,
        api_base_url: "http://127.0.0.1:#{bypass.port}",
        cache_dir: cache_dir
      )
    )

    on_exit(fn ->
      Application.put_env(:grimoire, Scryfall, previous_config)
      File.rm_rf(cache_dir)
    end)

    legacy_import =
      catalog_import_fixture(%{
        download_uri: "https://data.scryfall.io/default-cards/default-cards.json",
        source_updated_at: source_updated_at,
        size: size,
        selection: nil,
        sets_source_uri: "http://127.0.0.1:#{bypass.port}/sets",
        sets_updated_at: source_updated_at,
        sets_digest: sets_digest!()
      })

    Bypass.expect_once(bypass, "GET", "/bulk-data", fn conn ->
      json(conn, 200, %{
        "data" => [
          %{
            "type" => "default_cards",
            "download_uri" => "https://data.scryfall.io/default-cards/default-cards.json",
            "updated_at" => updated_at,
            "size" => size
          }
        ]
      })
    end)

    Bypass.expect_once(bypass, "GET", "/sets", fn conn ->
      json(conn, 200, Jason.decode!(File.read!(sets_fixture_path())) |> then(&%{"data" => &1}))
    end)

    assert {:ok, import} = Catalog.sync_mtg()

    assert import.id != legacy_import.id
    assert import.status == "completed"
    assert import.selection == Catalog.full_catalog_selection()
    assert import.oracle_count == 4
    assert import.print_count == 5
  end

  test "sync_mtg/1 records a failed import when the source file is invalid" do
    invalid_path = temp_fixture_path!("not-json")

    assert {:error, _reason} =
             Catalog.sync_mtg(
               from_file: invalid_path,
               sets_from_file: sets_fixture_path(),
               force: true
             )

    failed_import =
      Repo.one!(
        from import in Import,
          order_by: [desc: import.inserted_at],
          limit: 1
      )

    assert failed_import.status == "failed"
    assert failed_import.error_summary
  end

  test "search_mtg_oracle_cards/1 supports browse mode when no query is present" do
    synced_catalog_fixture()

    assert {:ok, result} = Catalog.search_mtg_oracle_cards(%{})

    assert result.mode == :browse
    assert result.total_entries == 4

    assert Enum.map(result.entries, & &1.name) == [
             "Command Tower",
             "Lightning Strike",
             "Delver of Secrets // Insectile Aberration",
             "Lightning Bolt"
           ]
  end

  test "search_mtg_oracle_cards/1 matches face names and supports the new filter model" do
    synced_catalog_fixture()

    assert {:ok, result} =
             Catalog.search_mtg_oracle_cards(%{
               "q" => "insectile",
               "sets" => ["ISD"],
               "colors" => ["U"],
               "types" => ["creature"]
             })

    assert [
             %{
               id: "10000000-0000-0000-0000-000000000003",
               name: "Delver of Secrets // Insectile Aberration"
             }
           ] =
             result.entries
  end

  test "search_mtg_oracle_cards/1 returns fuzzy matches for near-miss spellings" do
    synced_catalog_fixture()

    assert {:ok, result} = Catalog.search_mtg_oracle_cards(%{"q" => "lighning bolt"})

    assert [%{name: "Lightning Bolt"} | _rest] = result.entries
  end

  test "search_mtg_oracle_cards/1 suppresses weak token-overlap matches" do
    import = synced_catalog_fixture()

    catalog_oracle_card_fixture(%{
      catalog_import: import,
      id: "10000000-0000-0000-0000-000000000111",
      name: "Tivit, Seller of Secrets",
      face_names: ["Tivit, Seller of Secrets"],
      featured_print_id: "00000000-0000-0000-0000-000000000211",
      print_count: 1,
      standard_family_print_count: 0,
      payload: %{
        "name" => "Tivit, Seller of Secrets",
        "type_line" => "Legendary Creature — Sphinx Rogue",
        "oracle_text" =>
          "Council's dilemma — Starting with you, each player votes for evidence or bribery.",
        "keywords" => ["Flying"],
        "color_identity" => ["W", "U", "B"]
      }
    })

    assert {:ok, result} = Catalog.search_mtg_oracle_cards(%{"q" => "delver of secrets"})

    assert [%{name: "Delver of Secrets // Insectile Aberration"} | _rest] = result.entries
    refute Enum.any?(result.entries, &(&1.name == "Tivit, Seller of Secrets"))
  end

  test "search_mtg_oracle_cards/1 excludes art-series Oracle concepts from main results" do
    import = synced_catalog_fixture()

    catalog_oracle_card_fixture(%{
      catalog_import: import,
      id: "10000000-0000-0000-0000-000000000099",
      name: "Lightning Bolt",
      face_names: ["Lightning Bolt"],
      featured_print_id: "00000000-0000-0000-0000-000000000199",
      print_count: 1,
      standard_family_print_count: 1,
      payload: %{
        "name" => "Lightning Bolt",
        "layout" => "art_series",
        "set_type" => "art_series",
        "type_line" => "Card // Card"
      }
    })

    assert {:ok, result} = Catalog.search_mtg_oracle_cards(%{"q" => "lightning bolt"})

    assert Enum.map(result.entries, & &1.id) == ["10000000-0000-0000-0000-000000000001"]
  end

  describe "resolve_mtg_import_cards/1" do
    test "requires a synced local catalog" do
      assert {:error, :catalog_not_synced} =
               Catalog.resolve_mtg_import_cards([
                 %{line_number: 1, raw_line: "1 Lightning Bolt", name: "Lightning Bolt"}
               ])
    end

    test "resolves by exact Oracle name, face name, and set collector hint" do
      import = catalog_import_fixture(%{set_count: 1})

      bolt_print =
        catalog_print_fixture(%{
          catalog_import: import,
          name: "Lightning Bolt",
          set_code: "M11",
          collector_number: "146"
        })

      delver =
        catalog_oracle_card_fixture(%{
          catalog_import: import,
          name: "Delver of Secrets // Insectile Aberration",
          face_names: ["Delver of Secrets", "Insectile Aberration"],
          payload: %{
            "name" => "Delver of Secrets // Insectile Aberration",
            "type_line" => "Creature — Human Wizard",
            "oracle_text" => "Flying",
            "mana_cost" => "{U}"
          }
        })

      delver_print =
        catalog_print_fixture(%{
          catalog_import: import,
          oracle_card: delver,
          name: "Delver of Secrets // Insectile Aberration",
          set_code: "MID",
          collector_number: "47"
        })

      assert {:ok, [by_name, by_face, by_print, by_single_slash_print]} =
               Catalog.resolve_mtg_import_cards([
                 %{line_number: 1, raw_line: "1 Lightning Bolt", name: "Lightning Bolt"},
                 %{
                   line_number: 2,
                   raw_line: "1 Insectile Aberration",
                   name: "Insectile Aberration"
                 },
                 %{
                   line_number: 3,
                   raw_line: "1 Lightning Bolt (m11) #146",
                   name: "Lightning Bolt",
                   set_code: "m11",
                   collector_number: "#146"
                 },
                 %{
                   line_number: 4,
                   raw_line: "1 Delver of Secrets / Insectile Aberration (MID) 47",
                   name: "Delver of Secrets / Insectile Aberration",
                   set_code: "MID",
                   collector_number: "47"
                 }
               ])

      assert by_name.status == :resolved
      assert by_name.oracle_card.id == bolt_print.oracle_card_id

      assert by_face.status == :resolved
      assert by_face.oracle_card.id == delver.id

      assert by_print.status == :resolved
      assert by_print.oracle_card.id == bolt_print.oracle_card_id

      assert by_single_slash_print.status == :resolved
      assert by_single_slash_print.oracle_card.id == delver.id
      assert by_single_slash_print.catalog_print.id == delver_print.id
    end

    test "keeps unresolved, ambiguous, special-card, and duplicate-print outcomes explicit" do
      import = catalog_import_fixture(%{set_count: 1})

      catalog_oracle_card_fixture(%{
        catalog_import: import,
        name: "Ambiguous Charm",
        payload: %{"name" => "Ambiguous Charm", "type_line" => "Instant", "mana_cost" => "{U}"}
      })

      catalog_oracle_card_fixture(%{
        catalog_import: import,
        name: "Ambiguous Charm",
        payload: %{"name" => "Ambiguous Charm", "type_line" => "Instant", "mana_cost" => "{R}"}
      })

      special_oracle =
        catalog_oracle_card_fixture(%{
          catalog_import: import,
          name: "Artful Bolt",
          payload: %{
            "name" => "Artful Bolt",
            "layout" => "art_series",
            "set_type" => "art_series"
          }
        })

      catalog_print_fixture(%{
        catalog_import: import,
        oracle_card: special_oracle,
        name: "Artful Bolt",
        set_code: "ART",
        set_type: "art_series",
        layout: "art_series",
        collector_number: "1"
      })

      duplicate_oracle =
        catalog_oracle_card_fixture(%{
          catalog_import: import,
          name: "Shared Print",
          payload: %{"name" => "Shared Print", "type_line" => "Instant", "mana_cost" => "{G}"}
        })

      shared_set = catalog_set_fixture(%{catalog_import: import, code: "TST", name: "Test Set"})

      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: shared_set,
        oracle_card: duplicate_oracle,
        name: "Shared Print",
        set_code: "TST",
        collector_number: "7"
      })

      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: shared_set,
        oracle_card: duplicate_oracle,
        name: "Shared Print",
        set_code: "TST",
        collector_number: "7",
        update_oracle: false
      })

      assert {:ok, [missing, ambiguous, special, duplicate_print]} =
               Catalog.resolve_mtg_import_cards([
                 %{line_number: 1, raw_line: "1 Missing Card", name: "Missing Card"},
                 %{line_number: 2, raw_line: "1 Ambiguous Charm", name: "Ambiguous Charm"},
                 %{line_number: 3, raw_line: "1 Artful Bolt", name: "Artful Bolt"},
                 %{
                   line_number: 4,
                   raw_line: "1 Shared Print (TST) 7",
                   name: "Shared Print",
                   set_code: "TST",
                   collector_number: "7"
                 }
               ])

      assert missing.status == :unresolved
      assert ambiguous.status == :ambiguous
      assert length(ambiguous.candidates) == 2
      assert special.status == :unresolved
      assert duplicate_print.status == :resolved
      assert duplicate_print.oracle_card.id == duplicate_oracle.id
      assert :multiple_prints_same_oracle in duplicate_print.warnings
    end
  end

  test "list_grouped_mtg_prints/1 returns print families and special prints" do
    synced_catalog_fixture()
    oracle_card = Catalog.get_mtg_oracle_card!("10000000-0000-0000-0000-000000000001")

    assert %{
             print_families: [
               %{
                 base_print: %{id: "00000000-0000-0000-0000-000000000146"},
                 variations: []
               },
               %{
                 base_print: %{id: "00000000-0000-0000-0000-000000000152"},
                 variations: []
               }
             ],
             special_prints: []
           } = Catalog.list_grouped_mtg_prints(oracle_card)
  end

  test "list_grouped_mtg_prints/1 groups local print variations under a base print" do
    import = catalog_import_fixture()

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "30000000-0000-0000-0000-000000000001",
        name: "Diplomatic Relations"
      })

    catalog_set =
      catalog_set_fixture(%{
        catalog_import: import,
        code: "EOE",
        name: "Edge of Eternities",
        set_type: "expansion",
        released_at: ~D[2025-08-01]
      })

    base_print =
      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: catalog_set,
        oracle_card: oracle_card,
        id: "30000000-0000-0000-0000-000000000101",
        set_code: "EOE",
        set_name: "Edge of Eternities",
        collector_number: "177",
        rarity: "common",
        released_at: ~D[2025-08-01]
      })

    variation_print =
      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: catalog_set,
        oracle_card: oracle_card,
        id: "30000000-0000-0000-0000-000000000102",
        set_code: "EOE",
        set_name: "Edge of Eternities",
        collector_number: "177†",
        rarity: "common",
        released_at: ~D[2026-03-21],
        is_variation: true,
        variation_of_print_id: base_print.id,
        variation_root_print_id: base_print.id
      })

    grouped_prints = Catalog.list_grouped_mtg_prints(oracle_card)

    assert [
             %{
               root_print_id: "30000000-0000-0000-0000-000000000101",
               base_print: %{id: "30000000-0000-0000-0000-000000000101"},
               variations: [%{id: "30000000-0000-0000-0000-000000000102"}]
             }
           ] = grouped_prints.print_families

    assert variation_print.variation_of_print_id == base_print.id
  end

  test "display_print_for_mtg_oracle_card/2 prefers a base print over a sibling variation" do
    import = catalog_import_fixture()

    oracle_card =
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id: "30000000-0000-0000-0000-000000000011",
        name: "Diplomatic Relations",
        featured_print_id: "30000000-0000-0000-0000-000000000201"
      })

    catalog_set =
      catalog_set_fixture(%{
        catalog_import: import,
        code: "EOE",
        name: "Edge of Eternities",
        set_type: "expansion",
        released_at: ~D[2025-08-01]
      })

    base_print =
      catalog_print_fixture(%{
        catalog_import: import,
        catalog_set: catalog_set,
        oracle_card: oracle_card,
        id: "30000000-0000-0000-0000-000000000201",
        set_code: "EOE",
        set_name: "Edge of Eternities",
        collector_number: "177",
        rarity: "common",
        released_at: ~D[2025-08-01]
      })

    catalog_print_fixture(%{
      catalog_import: import,
      catalog_set: catalog_set,
      oracle_card: oracle_card,
      id: "30000000-0000-0000-0000-000000000202",
      set_code: "EOE",
      set_name: "Edge of Eternities",
      collector_number: "177†",
      rarity: "common",
      released_at: ~D[2026-03-21],
      is_variation: true,
      variation_of_print_id: base_print.id,
      variation_root_print_id: base_print.id
    })

    assert %{id: "30000000-0000-0000-0000-000000000201"} =
             Catalog.display_print_for_mtg_oracle_card(oracle_card)
  end

  test "sync_mtg/1 resolves chained variation roots without a full-import SQL pass" do
    oracle_id = "30000000-0000-0000-0000-000000000031"

    base_print_id = "30000000-0000-0000-0000-000000000311"
    first_variation_id = "30000000-0000-0000-0000-000000000312"
    second_variation_id = "30000000-0000-0000-0000-000000000313"

    cards =
      [
        build_print(base_print_id, oracle_id, "Diplomatic Relations", "eoe", "expansion")
        |> Map.put("collector_number", "177")
        |> Map.put("released_at", "2025-08-01"),
        build_print(first_variation_id, oracle_id, "Diplomatic Relations", "eoe", "expansion")
        |> Map.merge(%{
          "collector_number" => "177†",
          "released_at" => "2026-03-21",
          "variation" => true,
          "variation_of" => base_print_id
        }),
        build_print(second_variation_id, oracle_id, "Diplomatic Relations", "eoe", "expansion")
        |> Map.merge(%{
          "collector_number" => "177‡",
          "released_at" => "2026-03-22",
          "variation" => true,
          "variation_of" => first_variation_id
        })
      ]

    path = temp_fixture_path!(Jason.encode!(cards))

    assert {:ok, import} =
             Catalog.sync_mtg(from_file: path, sets_from_file: sets_fixture_path(), force: true)

    prints =
      import.id
      |> then(fn import_id ->
        Repo.all(
          from print in Catalog.Print,
            where: print.catalog_import_id == ^import_id,
            order_by: [asc: print.collector_number]
        )
      end)

    assert [
             %{id: ^base_print_id, variation_root_print_id: ^base_print_id},
             %{id: ^first_variation_id, variation_root_print_id: ^base_print_id},
             %{id: ^second_variation_id, variation_root_print_id: ^base_print_id}
           ] = prints
  end

  test "sync_mtg/1 skips malformed rows instead of aborting the import" do
    path =
      temp_fixture_path!(
        Jason.encode!([
          %{
            "id" => "00000000-0000-0000-0000-000000000146",
            "oracle_id" => "10000000-0000-0000-0000-000000000001",
            "name" => "Lightning Bolt",
            "set" => "m11",
            "set_type" => "core",
            "set_name" => "Magic 2011",
            "collector_number" => "146"
          },
          %{
            "id" => "00000000-0000-0000-0000-000000000147",
            "name" => "Broken Card",
            "set" => "m11",
            "set_type" => "core",
            "set_name" => "Magic 2011",
            "collector_number" => "147"
          }
        ])
      )

    assert {:ok, import} =
             Catalog.sync_mtg(from_file: path, sets_from_file: sets_fixture_path(), force: true)

    assert import.status == "completed"
    assert import.oracle_count == 1
    assert import.print_count == 1
    assert import.card_count == 1
    assert import.skipped_count == 1
    assert import.warning_summary =~ "missing oracle_id"
  end

  test "sync_mtg/1 imports gzip-compressed snapshot files" do
    assert {:ok, import} =
             Catalog.sync_mtg(
               from_file: default_cards_fixture_gzip_path(),
               sets_from_file: sets_fixture_path(),
               force: true
             )

    assert import.status == "completed"
    assert import.oracle_count == 4
    assert import.print_count == 5
  end

  test "bootstrap_mtg/1 imports the committed development seed and no-ops when already ready" do
    with_seed_fixture(fn ->
      assert {:ok, import} = Catalog.bootstrap_mtg()

      assert import.status == "completed"
      assert import.source_kind == "seed"
      assert import.selection == Catalog.full_catalog_selection()
      assert import.oracle_count == 4
      assert import.print_count == 5
      assert {:ok, :noop} = Catalog.bootstrap_mtg()
    end)
  end

  test "bootstrap_mtg/1 preserves legacy seed selection and withholds Commander readiness" do
    previous_config = Application.get_env(:grimoire, Catalog, [])
    seed_dir = Path.join(System.tmp_dir!(), "grimoire-legacy-seed-#{System.unique_integer()}")
    File.mkdir_p!(seed_dir)

    seed_path = Path.join(seed_dir, "default_cards_seed.json.gz")
    manifest_path = Path.join(seed_dir, "default_cards_seed_manifest.json")

    File.write!(seed_path, :zlib.gzip(File.read!(default_cards_fixture_path())))

    File.write!(
      manifest_path,
      Jason.encode!(%{
        "game" => "mtg",
        "provider" => "scryfall",
        "dataset_type" => "default_cards",
        "selection" => "all_prints_for_standard_family_oracle_cards",
        "oracle_count" => 3,
        "print_count" => 4,
        "standard_family_print_count" => 3,
        "set_count" => 10,
        "generated_at" => "2026-03-26T17:10:48Z",
        "source_download_uri" =>
          "https://data.scryfall.io/default-cards/default-cards-20260326090745.json",
        "source_updated_at" => "2026-03-26T09:07:45.763+00:00",
        "sets_source_uri" => "https://api.scryfall.com/sets",
        "sets_updated_at" => "2026-03-26T20:39:12Z",
        "sets_digest" => sets_digest!()
      })
    )

    Application.put_env(
      :grimoire,
      Catalog,
      Keyword.merge(previous_config,
        seed_file_path: seed_path,
        seed_manifest_path: manifest_path,
        sets_seed_path: sets_fixture_path()
      )
    )

    on_exit(fn ->
      Application.put_env(:grimoire, Catalog, previous_config)
      File.rm_rf(seed_dir)
    end)

    assert {:ok, import} = Catalog.bootstrap_mtg()

    assert import.status == "completed"
    assert import.source_kind == "seed"
    assert import.selection == "all_prints_for_standard_family_oracle_cards"
    refute Catalog.mtg_commander_catalog_ready?()
  end

  test "bootstrap_mtg/1 refreshes stale committed seed imports when the seed metadata changes" do
    with_seed_fixture(fn ->
      stale_time = parse_datetime!("2026-03-25T00:00:00Z")

      stale_import =
        catalog_import_fixture(%{
          source_kind: "seed",
          download_uri: "file:///stale-seed.json.gz",
          source_updated_at: stale_time,
          size: 123,
          oracle_count: 1,
          print_count: 1,
          card_count: 1,
          set_count: 1,
          sets_source_uri: "file:///stale-sets.json",
          sets_updated_at: stale_time,
          sets_digest: "stale-digest"
        })

      assert {:ok, import} = Catalog.bootstrap_mtg()

      assert import.id != stale_import.id
      assert import.status == "completed"
      assert import.source_kind == "seed"
      assert import.selection == Catalog.full_catalog_selection()
      assert import.oracle_count == 4
      assert import.print_count == 5
    end)
  end

  test "refresh_mtg_seed/1 writes full default_cards seed files" do
    bypass = Bypass.open()
    previous_catalog_config = Application.get_env(:grimoire, Catalog, [])
    previous_scryfall_config = Application.get_env(:grimoire, Scryfall, [])
    previous_symbology_config = Application.get_env(:grimoire, Symbology, [])

    seed_dir = Path.join(System.tmp_dir!(), "grimoire-seed-builder-#{System.unique_integer()}")
    seed_path = Path.join(seed_dir, "default_cards_seed.json.gz")
    manifest_path = Path.join(seed_dir, "default_cards_seed_manifest.json")
    sets_path = Path.join(seed_dir, "sets_seed.json")
    symbology_path = Path.join(seed_dir, "symbology_seed.json")

    Application.put_env(
      :grimoire,
      Catalog,
      Keyword.merge(previous_catalog_config,
        seed_file_path: seed_path,
        seed_manifest_path: manifest_path,
        sets_seed_path: sets_path
      )
    )

    Application.put_env(
      :grimoire,
      Scryfall,
      Keyword.merge(previous_scryfall_config, api_base_url: "http://127.0.0.1:#{bypass.port}")
    )

    Application.put_env(
      :grimoire,
      Symbology,
      Keyword.merge(previous_symbology_config, seed_path: symbology_path)
    )

    on_exit(fn ->
      Application.put_env(:grimoire, Catalog, previous_catalog_config)
      Application.put_env(:grimoire, Scryfall, previous_scryfall_config)
      Application.put_env(:grimoire, Symbology, previous_symbology_config)
      Symbology.reload!()
      File.rm_rf(seed_dir)
    end)

    Bypass.expect_once(bypass, "GET", "/sets", fn conn ->
      json(conn, 200, %{"data" => Jason.decode!(File.read!(sets_fixture_path()))})
    end)

    Bypass.expect_once(bypass, "GET", "/symbology", fn conn ->
      json(conn, 200, %{
        "data" => [
          %{
            "symbol" => "{R}",
            "english" => "red",
            "represents_mana" => true,
            "cmc" => 1,
            "svg_uri" => "https://svgs.scryfall.io/card-symbols/R.svg"
          }
        ]
      })
    end)

    assert {:ok, result} =
             Catalog.refresh_mtg_seed(from_file: default_cards_fixture_path())

    assert result.oracle_count == 4
    assert result.print_count == 5
    assert result.standard_family_print_count == 3
    assert result.set_count == 10
    assert result.symbol_count == 1

    manifest = manifest_path |> File.read!() |> Jason.decode!()
    assert manifest["selection"] == Catalog.full_catalog_selection()
    assert manifest["oracle_count"] == 4
    assert manifest["print_count"] == 5
    assert manifest["standard_family_print_count"] == 3

    cards = seed_path |> File.read!() |> :zlib.gunzip() |> Jason.decode!()

    assert Enum.any?(
             cards,
             &(&1["oracle_id"] == "10000000-0000-0000-0000-000000000004" and
                 &1["name"] == "Command Tower")
           )
  end

  test "snapshot imports all valid default_cards rows and preserves Standard-family counters" do
    oracle_id = "d98b4250-3492-4864-9c4c-42db09b3ccd4"

    cards =
      [
        build_print(
          "10000000-0000-0000-0000-000000000001",
          oracle_id,
          "Cascading Cataracts",
          "akh",
          "expansion"
        )
        |> Map.put("released_at", "2017-04-28"),
        build_print(
          "10000000-0000-0000-0000-000000000002",
          oracle_id,
          "Cascading Cataracts",
          "plist",
          "promo"
        ),
        build_print(
          "10000000-0000-0000-0000-000000000003",
          oracle_id,
          "Cascading Cataracts",
          "2xm",
          "masters"
        ),
        build_print(
          "10000000-0000-0000-0000-000000000004",
          oracle_id,
          "Cascading Cataracts",
          "sld",
          "box"
        ),
        build_print(
          "10000000-0000-0000-0000-000000000005",
          oracle_id,
          "Cascading Cataracts",
          "plst",
          "memorabilia"
        ),
        build_print(
          "10000000-0000-0000-0000-000000000006",
          oracle_id,
          "Cascading Cataracts",
          "mb2",
          "masters"
        ),
        build_print(
          "10000000-0000-0000-0000-000000000007",
          oracle_id,
          "Cascading Cataracts",
          "brr",
          "bonus"
        ),
        build_print(
          "10000000-0000-0000-0000-000000000008",
          oracle_id,
          "Cascading Cataracts",
          "who",
          "commander"
        ),
        build_print(
          "10000000-0000-0000-0000-000000000009",
          oracle_id,
          "Cascading Cataracts",
          "pakh",
          "promo"
        )
        |> Map.put("released_at", "2017-04-28"),
        build_print(
          "10000000-0000-0000-0000-000000000010",
          oracle_id,
          "Cascading Cataracts",
          "eos",
          "masterpiece"
        )
        |> Map.put("released_at", "2025-08-01"),
        build_print(
          "20000000-0000-0000-0000-000000000001",
          "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa",
          "Supplement Only",
          "cmm",
          "commander"
        )
      ]

    path = temp_fixture_path!(Jason.encode!(cards))

    sets_path =
      temp_fixture_path!(
        Jason.encode!([
          %{
            "id" => "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa1",
            "code" => "akh",
            "name" => "Amonkhet",
            "set_type" => "expansion",
            "released_at" => "2017-04-28",
            "parent_set_code" => nil,
            "icon_svg_uri" => "https://svgs.scryfall.io/sets/akh.svg",
            "search_uri" => "https://api.scryfall.com/cards/search?q=e%3Aakh",
            "card_count" => 287,
            "digital" => false
          },
          %{
            "id" => "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa2",
            "code" => "pakh",
            "name" => "Amonkhet Promos",
            "set_type" => "promo",
            "released_at" => "2017-04-28",
            "parent_set_code" => "akh",
            "icon_svg_uri" => "https://svgs.scryfall.io/sets/pakh.svg",
            "search_uri" => "https://api.scryfall.com/cards/search?q=e%3Apakh",
            "card_count" => 53,
            "digital" => false
          },
          %{
            "id" => "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa3",
            "code" => "eoe",
            "name" => "Edge of Eternities",
            "set_type" => "expansion",
            "released_at" => "2025-08-01",
            "parent_set_code" => nil,
            "icon_svg_uri" => "https://svgs.scryfall.io/sets/eoe.svg",
            "search_uri" => "https://api.scryfall.com/cards/search?q=e%3Aeoe",
            "card_count" => 271,
            "digital" => false
          },
          %{
            "id" => "aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaa4",
            "code" => "eos",
            "name" => "Edge of Eternities: Stellar Sights",
            "set_type" => "masterpiece",
            "released_at" => "2025-08-01",
            "parent_set_code" => "eoe",
            "icon_svg_uri" => "https://svgs.scryfall.io/sets/eos.svg",
            "search_uri" => "https://api.scryfall.com/cards/search?q=e%3Aeos",
            "card_count" => 180,
            "digital" => false
          }
        ])
      )

    assert {:ok, import} =
             Catalog.sync_mtg(from_file: path, sets_from_file: sets_path, force: true)

    assert import.oracle_count == 2
    assert import.print_count == 11
    assert import.standard_family_print_count == 3

    assert {:ok, oracle_card} = Catalog.fetch_mtg_oracle_card(oracle_id)
    assert oracle_card.featured_print_id == "10000000-0000-0000-0000-000000000010"

    assert 10 ==
             oracle_card
             |> Catalog.list_mtg_oracle_card_prints()
             |> length()

    assert {:ok, supplemental_only} =
             Catalog.fetch_mtg_oracle_card("aaaaaaaa-aaaa-aaaa-aaaa-aaaaaaaaaaaa")

    assert supplemental_only.name == "Supplement Only"
    assert supplemental_only.standard_family_print_count == 0
  end

  test "sync_mtg/1 replaces stale catalog rows while preserving retained print references" do
    retained_print_id = "40000000-0000-0000-0000-000000000001"
    removed_print_id = "40000000-0000-0000-0000-000000000002"
    added_print_id = "40000000-0000-0000-0000-000000000003"
    retained_oracle_id = "40000000-0000-0000-0000-000000000101"
    removed_oracle_id = "40000000-0000-0000-0000-000000000102"

    first_path =
      temp_fixture_path!(
        Jason.encode!([
          build_print(retained_print_id, retained_oracle_id, "Retained Tower", "m11", "core"),
          build_print(removed_print_id, removed_oracle_id, "Removed Spell", "dmu", "expansion")
        ])
      )

    assert {:ok, first_import} =
             Catalog.sync_mtg(
               from_file: first_path,
               sets_from_file: sets_fixture_path(),
               force: true
             )

    scope = user_scope_fixture()

    assert {:ok, card} =
             Collection.create_card(scope, %{
               catalog_print_id: retained_print_id,
               quantity: 1,
               finish: "nonfoil",
               condition: "near_mint"
             })

    second_path =
      temp_fixture_path!(
        Jason.encode!([
          build_print(retained_print_id, retained_oracle_id, "Retained Tower", "m11", "core"),
          build_print(
            added_print_id,
            "40000000-0000-0000-0000-000000000103",
            "Added Tower",
            "cmm",
            "commander"
          )
        ])
      )

    assert {:ok, second_import} =
             Catalog.sync_mtg(
               from_file: second_path,
               sets_from_file: sets_fixture_path(),
               force: true
             )

    assert second_import.id != first_import.id
    assert {:ok, retained_print} = Catalog.fetch_mtg_print(retained_print_id)
    assert retained_print.catalog_import_id == second_import.id
    assert {:error, :not_found} = Catalog.fetch_mtg_print(removed_print_id)
    assert {:error, :not_found} = Catalog.fetch_mtg_oracle_card(removed_oracle_id)
    assert Repo.get!(Card, card.id).catalog_print_id == retained_print_id
  end

  test "concept search returns one Oracle card concept for multiple exact-name prints" do
    castle_oracle = "f3179c3c-7e53-44d2-b579-b9e677efe9d9"

    cards =
      [
        build_print(
          "30000000-0000-0000-0000-000000000001",
          castle_oracle,
          "Castle",
          "m11",
          "core"
        ),
        build_print(
          "30000000-0000-0000-0000-000000000002",
          castle_oracle,
          "Castle",
          "sld",
          "promo"
        ),
        build_print(
          "30000000-0000-0000-0000-000000000003",
          "bbbbbbbb-bbbb-bbbb-bbbb-bbbbbbbbbbbb",
          "Castle Vantress",
          "dmu",
          "expansion"
        )
      ]

    path = temp_fixture_path!(Jason.encode!(cards))

    assert {:ok, _import} =
             Catalog.sync_mtg(from_file: path, sets_from_file: sets_fixture_path(), force: true)

    assert {:ok, result} = Catalog.search_mtg_oracle_cards(%{"q" => "castle"})

    castle_results = Enum.filter(result.entries, &(&1.name == "Castle"))

    assert length(castle_results) == 1
    assert hd(castle_results).print_count == 2
  end

  defp build_print(id, oracle_id, name, set_code, set_type) do
    %{
      "id" => id,
      "oracle_id" => oracle_id,
      "name" => name,
      "set" => set_code,
      "set_type" => set_type,
      "set_name" => String.upcase(set_code),
      "collector_number" => "1",
      "released_at" => "2020-01-01",
      "layout" => "normal",
      "rarity" => "rare",
      "scryfall_uri" => "https://scryfall.com/card/#{set_code}/1/#{URI.encode(name)}",
      "image_uris" => %{"normal" => "https://cards.scryfall.io/normal/front/#{id}.jpg"}
    }
  end

  defp parse_datetime!(value) do
    {:ok, datetime, _offset} = DateTime.from_iso8601(value)
    DateTime.truncate(datetime, :second)
  end

  defp sets_digest! do
    sets_fixture_path()
    |> File.read!()
    |> Jason.decode!()
    |> Jason.encode_to_iodata!()
    |> then(&:crypto.hash(:sha256, &1))
    |> Base.encode16(case: :lower)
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
