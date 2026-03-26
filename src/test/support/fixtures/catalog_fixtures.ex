defmodule Grimoire.CatalogFixtures do
  @moduledoc """
  Test helpers for the local MTG catalog and catalog imports.
  """

  alias Grimoire.Catalog
  alias Grimoire.Catalog.{Card, Import}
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

    unless File.exists?(path) do
      File.write!(path, :zlib.gzip(File.read!(default_cards_fixture_path())))
    end

    path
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
        seed_manifest_path: Path.expand("files/default_cards_seed_manifest.json", __DIR__)
      )
    )

    try do
      fun.()
    after
      Application.put_env(:grimoire, Catalog, previous_config)
    end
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
        download_uri: "file://" <> default_cards_fixture_path(),
        source_updated_at: now,
        size: 2_048,
        status: "completed",
        card_count: 0,
        skipped_count: 0,
        started_at: now,
        finished_at: now
      })

    %Import{}
    |> Import.changeset(attrs)
    |> Repo.insert!()
  end

  @doc """
  Creates a catalog card fixture row.
  """
  def catalog_card_fixture(attrs \\ %{}) do
    import =
      attrs[:catalog_import] ||
        attrs["catalog_import"] ||
        catalog_import_fixture()

    now = DateTime.utc_now() |> DateTime.truncate(:second)
    card_attrs = catalog_card_attrs(attrs, import)

    Repo.insert!(%Card{
      id: card_attrs.id,
      game: "mtg",
      provider: "scryfall",
      oracle_id: card_attrs.oracle_id,
      name: card_attrs.name,
      face_names: card_attrs.face_names,
      set_code: card_attrs.set_code,
      set_name: card_attrs.set_name,
      collector_number: card_attrs.collector_number,
      released_at: card_attrs.released_at,
      layout: card_attrs.layout,
      rarity: card_attrs.rarity,
      scryfall_uri: card_attrs.scryfall_uri,
      image_uri: card_attrs.image_uri,
      search_text: String.downcase(Enum.join([card_attrs.name | card_attrs.face_names], " ")),
      payload: card_attrs.payload,
      catalog_import_id: import.id,
      inserted_at: now,
      updated_at: now
    })
  end

  @doc """
  Imports the default bulk fixture through the real sync flow.
  """
  def synced_catalog_fixture do
    {:ok, import} = Catalog.sync_mtg(from_file: default_cards_fixture_path(), force: true)
    import
  end

  defp catalog_card_attrs(attrs, import) do
    id = attr_value(attrs, :id, Ecto.UUID.generate())
    oracle_id = attr_value(attrs, :oracle_id, Ecto.UUID.generate())
    name = attr_value(attrs, :name, "Lightning Bolt")
    face_names = attr_value(attrs, :face_names, [])
    set_code = attr_value(attrs, :set_code, "M11")
    set_name = attr_value(attrs, :set_name, "Magic 2011")
    collector_number = attr_value(attrs, :collector_number, "146")
    released_at = attr_value(attrs, :released_at, ~D[2010-07-16])
    layout = attr_value(attrs, :layout, "normal")
    rarity = attr_value(attrs, :rarity, "common")

    scryfall_uri =
      attr_value(attrs, :scryfall_uri, "https://scryfall.com/card/m11/146/lightning-bolt")

    image_uri =
      attr_value(
        attrs,
        :image_uri,
        "https://cards.scryfall.io/normal/front/0/0/00000000-0000-0000-0000-000000000146.jpg"
      )

    payload =
      attr_value(
        attrs,
        :payload,
        default_payload(%{
          id: id,
          oracle_id: oracle_id,
          name: name,
          set_code: set_code,
          set_name: set_name,
          collector_number: collector_number,
          released_at: released_at,
          layout: layout,
          rarity: rarity,
          scryfall_uri: scryfall_uri,
          image_uri: image_uri
        })
      )

    %{
      id: id,
      oracle_id: oracle_id,
      name: name,
      face_names: face_names,
      set_code: set_code,
      set_name: set_name,
      collector_number: collector_number,
      released_at: released_at,
      layout: layout,
      rarity: rarity,
      scryfall_uri: scryfall_uri,
      image_uri: image_uri,
      payload: payload,
      catalog_import_id: import.id
    }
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
      "layout" => card_attrs.layout,
      "rarity" => card_attrs.rarity,
      "scryfall_uri" => card_attrs.scryfall_uri,
      "image_uris" => %{"normal" => card_attrs.image_uri}
    }
  end
end
