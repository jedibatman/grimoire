defmodule Grimoire.CatalogFixtures do
  @moduledoc """
  Test helpers for the local MTG catalog and catalog imports.
  """

  import Ecto.Query, only: [from: 2]

  alias Grimoire.Catalog
  alias Grimoire.Catalog.{CatalogSet, Import, OracleCard, PricingRefresh, Print}
  alias Grimoire.Repo

  @doc """
  Returns the path to a small Scryfall-style bulk fixture file.
  """
  def default_cards_fixture_path do
    Path.expand("files/default_cards_fixture.json", __DIR__)
  end

  @doc """
  Returns the path to a gzip-compressed Scryfall-style bulk fixture file.
  """
  def default_cards_fixture_gzip_path do
    path = Path.join(System.tmp_dir!(), "grimoire-default-cards-fixture.json.gz")

    File.write!(path, :zlib.gzip(File.read!(default_cards_fixture_path())))

    path
  end

  @doc """
  Returns the path to a small Scryfall-style sets fixture file.
  """
  def sets_fixture_path do
    Path.expand("files/sets_fixture.json", __DIR__)
  end

  @doc """
  Temporarily points the committed seed paths at the small catalog fixture files.
  """
  def with_seed_fixture(fun) when is_function(fun, 0) do
    previous_config = Application.get_env(:grimoire, Catalog, [])

    Application.put_env(
      :grimoire,
      Catalog,
      Keyword.merge(previous_config,
        seed_file_path: default_cards_fixture_gzip_path(),
        seed_manifest_path: Path.expand("files/default_cards_seed_manifest.json", __DIR__),
        sets_seed_path: sets_fixture_path()
      )
    )

    try do
      fun.()
    after
      Application.put_env(:grimoire, Catalog, previous_config)
    end
  end

  @doc """
  Creates a catalog set fixture row.
  """
  def catalog_set_fixture(attrs \\ %{}) do
    import =
      attrs[:catalog_import] ||
        attrs["catalog_import"] ||
        catalog_import_fixture()

    now = DateTime.utc_now() |> DateTime.truncate(:second)
    set_attrs = catalog_set_attrs(attrs)

    Repo.insert!(%CatalogSet{
      code: set_attrs.code,
      scryfall_id: set_attrs.scryfall_id,
      name: set_attrs.name,
      set_type: set_attrs.set_type,
      released_at: set_attrs.released_at,
      parent_set_code: set_attrs.parent_set_code,
      icon_svg_uri: set_attrs.icon_svg_uri,
      search_uri: set_attrs.search_uri,
      card_count: set_attrs.card_count,
      digital: set_attrs.digital,
      standard_release_root_code: set_attrs.standard_release_root_code,
      is_mainline_standard_release: set_attrs.is_mainline_standard_release,
      is_standard_release_member: set_attrs.is_standard_release_member,
      catalog_import_id: import.id,
      inserted_at: now,
      updated_at: now
    })
  end

  @doc """
  Creates a completed catalog import fixture.
  """
  def catalog_import_fixture(attrs \\ %{}) do
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    attrs =
      Enum.into(attrs, %{
        game: "mtg",
        provider: "scryfall",
        dataset_type: "default_cards",
        source_kind: "snapshot",
        selection: nil,
        download_uri: "file://" <> default_cards_fixture_path(),
        source_updated_at: now,
        size: 2_048,
        status: "completed",
        card_count: 0,
        oracle_count: 0,
        print_count: 0,
        standard_family_print_count: 0,
        set_count: 0,
        skipped_count: 0,
        sets_source_uri: "https://api.scryfall.com/sets",
        sets_updated_at: now,
        sets_digest: "fixture-digest",
        started_at: now,
        finished_at: now
      })

    %Import{}
    |> Import.changeset(attrs)
    |> Repo.insert!()
  end

  @doc """
  Returns the path to a small Scryfall-style bulk fixture file with pricing updates.
  """
  def pricing_cards_fixture_path do
    priced_cards =
      default_cards_fixture_path()
      |> File.read!()
      |> Jason.decode!()
      |> Enum.map(fn
        %{"id" => "00000000-0000-0000-0000-000000000146"} = card ->
          Map.merge(card, %{
            "prices" => %{
              "usd" => "3.21",
              "usd_foil" => "6.54",
              "usd_etched" => nil,
              "eur" => "2.75",
              "eur_foil" => "5.90",
              "tix" => "0.44"
            },
            "finishes" => ["nonfoil", "foil"],
            "nonfoil" => true,
            "foil" => true,
            "etched" => false
          })

        card ->
          card
      end)

    temp_fixture_path!(Jason.encode!(priced_cards))
  end

  @doc """
  Creates a pricing refresh audit row.
  """
  def pricing_refresh_fixture(attrs \\ %{}) do
    now = DateTime.utc_now() |> DateTime.truncate(:second)

    attrs =
      Enum.into(attrs, %{
        game: "mtg",
        provider: "scryfall",
        dataset_type: "default_cards",
        status: "completed",
        started_at: now,
        finished_at: now
      })

    %PricingRefresh{}
    |> PricingRefresh.changeset(attrs)
    |> Repo.insert!()
  end

  @doc """
  Creates a catalog Oracle-card fixture row.
  """
  def catalog_oracle_card_fixture(attrs \\ %{}) do
    import =
      attrs[:catalog_import] ||
        attrs["catalog_import"] ||
        catalog_import_fixture()

    now = DateTime.utc_now() |> DateTime.truncate(:second)
    oracle_attrs = catalog_oracle_card_attrs(attrs, import)

    Repo.insert!(%OracleCard{
      id: oracle_attrs.id,
      game: "mtg",
      provider: "scryfall",
      name: oracle_attrs.name,
      face_names: oracle_attrs.face_names,
      search_text: String.downcase(Enum.join([oracle_attrs.name | oracle_attrs.face_names], " ")),
      featured_print_id: oracle_attrs.featured_print_id,
      print_count: oracle_attrs.print_count,
      standard_family_print_count: oracle_attrs.standard_family_print_count,
      payload: oracle_attrs.payload,
      catalog_import_id: import.id,
      inserted_at: now,
      updated_at: now
    })
  end

  @doc """
  Creates a catalog print fixture row.
  """
  def catalog_print_fixture(attrs \\ %{}) do
    import = fixture_import(attrs)
    oracle_card = fixture_oracle_card(attrs, import)
    ensure_fixture_set(attrs, import)
    now = DateTime.utc_now() |> DateTime.truncate(:second)
    print_attrs = catalog_print_attrs(attrs, import, oracle_card)
    print = insert_catalog_print(print_attrs, oracle_card, import, now)

    maybe_refresh_oracle_card!(oracle_card, print, attrs)
    print
  end

  @doc """
  Imports the default bulk fixture through the real sync flow.
  """
  def synced_catalog_fixture do
    {:ok, import} =
      Catalog.sync_mtg(
        from_file: default_cards_fixture_path(),
        sets_from_file: sets_fixture_path(),
        force: true
      )

    import
  end

  defp catalog_oracle_card_attrs(attrs, _import) do
    id = attr_value(attrs, :id, Ecto.UUID.generate())
    name = attr_value(attrs, :name, "Lightning Bolt")
    face_names = attr_value(attrs, :face_names, [])
    featured_print_id = attr_value(attrs, :featured_print_id, nil)
    print_count = attr_value(attrs, :print_count, 1)
    standard_family_print_count = attr_value(attrs, :standard_family_print_count, 1)
    payload = attr_value(attrs, :payload, %{"name" => name})

    %{
      id: id,
      name: name,
      face_names: face_names,
      featured_print_id: featured_print_id,
      print_count: print_count,
      standard_family_print_count: standard_family_print_count,
      payload: payload
    }
  end

  defp catalog_print_attrs(attrs, _import, oracle_card) do
    id = attr_value(attrs, :id, Ecto.UUID.generate())
    name = attr_value(attrs, :name, oracle_card.name)
    face_names = attr_value(attrs, :face_names, [])
    set_code = attr_value(attrs, :set_code, "M11")
    set_name = attr_value(attrs, :set_name, "Magic 2011")
    collector_number = attr_value(attrs, :collector_number, "146")
    released_at = attr_value(attrs, :released_at, ~D[2010-07-16])
    set_type = attr_value(attrs, :set_type, "core")
    parent_set_code = attr_value(attrs, :parent_set_code, nil)
    standard_release_root_code = attr_value(attrs, :standard_release_root_code, set_code)
    layout = attr_value(attrs, :layout, "normal")
    rarity = attr_value(attrs, :rarity, "common")

    is_standard_family_print =
      attr_value(
        attrs,
        :is_standard_family_print,
        set_type in ["core", "expansion"] or not is_nil(parent_set_code)
      )

    is_variation = attr_value(attrs, :is_variation, false)
    variation_of_print_id = attr_value(attrs, :variation_of_print_id, nil)

    variation_root_print_id =
      attr_value(
        attrs,
        :variation_root_print_id,
        variation_of_print_id || id
      )

    scryfall_uri =
      attr_value(attrs, :scryfall_uri, "https://scryfall.com/card/m11/146/lightning-bolt")

    image_uri =
      attr_value(
        attrs,
        :image_uri,
        "https://cards.scryfall.io/normal/front/0/0/00000000-0000-0000-0000-000000000146.jpg"
      )

    icon_svg_uri =
      attr_value(
        attrs,
        :icon_svg_uri,
        "https://svgs.scryfall.io/sets/#{String.downcase(set_code)}.svg"
      )

    payload =
      attr_value(
        attrs,
        :payload,
        default_payload(%{
          id: id,
          oracle_id: oracle_card.id,
          name: name,
          set_code: set_code,
          set_name: set_name,
          collector_number: collector_number,
          released_at: released_at,
          set_type: set_type,
          parent_set_code: parent_set_code,
          layout: layout,
          rarity: rarity,
          scryfall_uri: scryfall_uri,
          image_uri: image_uri,
          is_variation: is_variation,
          variation_of_print_id: variation_of_print_id,
          flavor_name: attr_value(attrs, :flavor_name, nil),
          printed_text: attr_value(attrs, :printed_text, nil),
          flavor_text: attr_value(attrs, :flavor_text, nil),
          prices:
            attr_value(attrs, :prices, %{
              "usd" => "1.23",
              "usd_foil" => "2.34",
              "usd_etched" => nil,
              "eur" => "1.10",
              "eur_foil" => "2.05",
              "tix" => "0.12"
            }),
          finishes: attr_value(attrs, :finishes, ["nonfoil", "foil"]),
          foil: attr_value(attrs, :foil, true),
          nonfoil: attr_value(attrs, :nonfoil, true)
        })
      )

    %{
      id: id,
      name: name,
      face_names: face_names,
      set_code: set_code,
      set_name: set_name,
      collector_number: collector_number,
      released_at: released_at,
      set_type: set_type,
      parent_set_code: parent_set_code,
      icon_svg_uri: icon_svg_uri,
      standard_release_root_code: standard_release_root_code,
      layout: layout,
      rarity: rarity,
      price_usd: parse_decimal(get_in(payload, ["prices", "usd"])),
      price_usd_foil: parse_decimal(get_in(payload, ["prices", "usd_foil"])),
      price_usd_etched: parse_decimal(get_in(payload, ["prices", "usd_etched"])),
      price_eur: parse_decimal(get_in(payload, ["prices", "eur"])),
      price_eur_foil: parse_decimal(get_in(payload, ["prices", "eur_foil"])),
      price_tix: parse_decimal(get_in(payload, ["prices", "tix"])),
      is_nonfoil_available: finish_available?(payload, "nonfoil"),
      is_foil_available: finish_available?(payload, "foil"),
      is_etched_available: finish_available?(payload, "etched"),
      scryfall_uri: scryfall_uri,
      image_uri: image_uri,
      is_standard_family_print: is_standard_family_print,
      is_variation: is_variation,
      variation_of_print_id: variation_of_print_id,
      variation_root_print_id: variation_root_print_id,
      payload: payload
    }
  end

  defp catalog_set_attrs(attrs) do
    code = attr_value(attrs, :code, "M11")
    set_type = attr_value(attrs, :set_type, "core")
    parent_set_code = attr_value(attrs, :parent_set_code, nil)
    is_mainline_standard_release = set_type in ["core", "expansion"]

    standard_release_root_code =
      attr_value(
        attrs,
        :standard_release_root_code,
        if(is_mainline_standard_release, do: code, else: parent_set_code)
      )

    %{
      code: code,
      scryfall_id: attr_value(attrs, :scryfall_id, Ecto.UUID.generate()),
      name: attr_value(attrs, :name, "Magic 2011"),
      set_type: set_type,
      released_at: attr_value(attrs, :released_at, ~D[2010-07-16]),
      parent_set_code: parent_set_code,
      icon_svg_uri:
        attr_value(
          attrs,
          :icon_svg_uri,
          "https://svgs.scryfall.io/sets/#{String.downcase(code)}.svg"
        ),
      search_uri:
        attr_value(
          attrs,
          :search_uri,
          "https://api.scryfall.com/cards/search?q=e:#{String.downcase(code)}"
        ),
      card_count: attr_value(attrs, :card_count, 249),
      digital: attr_value(attrs, :digital, false),
      standard_release_root_code: standard_release_root_code,
      is_mainline_standard_release:
        attr_value(attrs, :is_mainline_standard_release, is_mainline_standard_release),
      is_standard_release_member:
        attr_value(
          attrs,
          :is_standard_release_member,
          is_mainline_standard_release or not is_nil(standard_release_root_code)
        )
    }
  end

  defp fixture_import(attrs) do
    attrs[:catalog_import] ||
      attrs["catalog_import"] ||
      catalog_import_fixture()
  end

  defp fixture_oracle_card(attrs, import) do
    attrs[:oracle_card] ||
      attrs["oracle_card"] ||
      catalog_oracle_card_fixture(%{
        catalog_import: import,
        id:
          Map.get(attrs, :oracle_card_id) || Map.get(attrs, "oracle_card_id") ||
            Ecto.UUID.generate(),
        name: Map.get(attrs, :name) || Map.get(attrs, "name") || "Lightning Bolt"
      })
  end

  defp ensure_fixture_set(attrs, import) do
    attrs[:catalog_set] ||
      attrs["catalog_set"] ||
      catalog_set_fixture(%{
        catalog_import: import,
        code: Map.get(attrs, :set_code) || Map.get(attrs, "set_code") || "M11",
        name: Map.get(attrs, :set_name) || Map.get(attrs, "set_name") || "Magic 2011",
        set_type: Map.get(attrs, :set_type) || Map.get(attrs, "set_type") || "core"
      })
  end

  defp insert_catalog_print(print_attrs, oracle_card, import, now) do
    Repo.insert!(%Print{
      id: print_attrs.id,
      oracle_card_id: oracle_card.id,
      game: "mtg",
      provider: "scryfall",
      name: print_attrs.name,
      face_names: print_attrs.face_names,
      set_code: print_attrs.set_code,
      set_name: print_attrs.set_name,
      collector_number: print_attrs.collector_number,
      released_at: print_attrs.released_at,
      set_type: print_attrs.set_type,
      layout: print_attrs.layout,
      rarity: print_attrs.rarity,
      price_usd: print_attrs.price_usd,
      price_usd_foil: print_attrs.price_usd_foil,
      price_usd_etched: print_attrs.price_usd_etched,
      price_eur: print_attrs.price_eur,
      price_eur_foil: print_attrs.price_eur_foil,
      price_tix: print_attrs.price_tix,
      is_nonfoil_available: print_attrs.is_nonfoil_available,
      is_foil_available: print_attrs.is_foil_available,
      is_etched_available: print_attrs.is_etched_available,
      scryfall_uri: print_attrs.scryfall_uri,
      image_uri: print_attrs.image_uri,
      search_text: String.downcase(Enum.join([print_attrs.name | print_attrs.face_names], " ")),
      parent_set_code: print_attrs.parent_set_code,
      icon_svg_uri: print_attrs.icon_svg_uri,
      standard_release_root_code: print_attrs.standard_release_root_code,
      is_standard_family_print: print_attrs.is_standard_family_print,
      is_variation: print_attrs.is_variation,
      variation_of_print_id: print_attrs.variation_of_print_id,
      variation_root_print_id: print_attrs.variation_root_print_id,
      payload: print_attrs.payload,
      catalog_import_id: import.id,
      inserted_at: now,
      updated_at: now
    })
  end

  defp maybe_refresh_oracle_card!(oracle_card, print, attrs) do
    unless attr_value(attrs, :update_oracle, true) == false do
      print_count =
        Repo.one!(
          from p in Print,
            where: p.oracle_card_id == ^oracle_card.id,
            select: count(p.id)
        )

      standard_print_count =
        Repo.one!(
          from p in Print,
            where: p.oracle_card_id == ^oracle_card.id and p.is_standard_family_print == true,
            select: count(p.id)
        )

      oracle_card
      |> Ecto.Changeset.change(%{
        featured_print_id: oracle_card.featured_print_id || print.id,
        print_count: print_count,
        standard_family_print_count: standard_print_count,
        payload:
          if(oracle_card.payload == %{"name" => oracle_card.name},
            do: print.payload,
            else: oracle_card.payload
          )
      })
      |> Repo.update!()
    end
  end

  defp attr_value(attrs, key, default) do
    Map.get(attrs, key) || Map.get(attrs, Atom.to_string(key)) || default
  end

  defp default_payload(card_attrs) do
    %{
      "id" => card_attrs.id,
      "oracle_id" => card_attrs.oracle_id,
      "name" => card_attrs.name,
      "set" => String.downcase(card_attrs.set_code),
      "set_name" => card_attrs.set_name,
      "collector_number" => card_attrs.collector_number,
      "released_at" => Date.to_iso8601(card_attrs.released_at),
      "set_type" => card_attrs.set_type,
      "layout" => card_attrs.layout,
      "rarity" => card_attrs.rarity,
      "mana_cost" => Map.get(card_attrs, :mana_cost),
      "cmc" => Map.get(card_attrs, :cmc),
      "type_line" => Map.get(card_attrs, :type_line),
      "oracle_text" => Map.get(card_attrs, :oracle_text),
      "keywords" => Map.get(card_attrs, :keywords, []),
      "color_identity" => Map.get(card_attrs, :color_identity, []),
      "legalities" => Map.get(card_attrs, :legalities, %{}),
      "variation" => Map.get(card_attrs, :is_variation, false),
      "variation_of" => Map.get(card_attrs, :variation_of_print_id),
      "flavor_name" => Map.get(card_attrs, :flavor_name),
      "printed_text" => Map.get(card_attrs, :printed_text),
      "flavor_text" => Map.get(card_attrs, :flavor_text),
      "prices" => Map.get(card_attrs, :prices, %{}),
      "finishes" => Map.get(card_attrs, :finishes, ["nonfoil"]),
      "foil" => Map.get(card_attrs, :foil, false),
      "nonfoil" => Map.get(card_attrs, :nonfoil, true),
      "scryfall_uri" => card_attrs.scryfall_uri,
      "image_uris" => %{"small" => card_attrs.image_uri, "normal" => card_attrs.image_uri}
    }
  end

  defp parse_decimal(nil), do: nil
  defp parse_decimal(""), do: nil
  defp parse_decimal(value), do: Decimal.new(to_string(value))

  defp finish_available?(payload, finish) do
    finishes = Map.get(payload, "finishes", [])

    cond do
      is_list(finishes) and finish in finishes -> true
      finish == "nonfoil" -> Map.get(payload, "nonfoil", false) == true
      finish == "foil" -> Map.get(payload, "foil", false) == true
      true -> Map.get(payload, finish, false) == true
    end
  end

  defp temp_fixture_path!(contents) do
    path =
      Path.join(
        System.tmp_dir!(),
        "grimoire-catalog-fixture-#{System.unique_integer([:positive])}.json"
      )

    File.write!(path, contents)
    path
  end
end
