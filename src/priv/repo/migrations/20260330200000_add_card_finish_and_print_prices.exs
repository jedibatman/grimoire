defmodule Grimoire.Repo.Migrations.AddCardFinishAndPrintPrices do
  use Ecto.Migration

  def up do
    execute("CREATE EXTENSION IF NOT EXISTS pgcrypto")

    alter table(:cards) do
      add :finish, :string, null: false, default: "unknown"
    end

    alter table(:catalog_prints) do
      add :price_usd, :decimal
      add :price_usd_foil, :decimal
      add :price_usd_etched, :decimal
      add :price_eur, :decimal
      add :price_eur_foil, :decimal
      add :price_tix, :decimal
      add :is_nonfoil_available, :boolean, null: false, default: false
      add :is_foil_available, :boolean, null: false, default: false
      add :is_etched_available, :boolean, null: false, default: false
    end

    flush()

    execute("""
    INSERT INTO cards (
      id,
      game,
      name,
      set_code,
      collector_number,
      quantity,
      condition,
      finish,
      notes,
      catalog_print_id,
      user_id,
      inserted_at,
      updated_at
    )
    SELECT
      gen_random_uuid(),
      cards.game,
      cards.name,
      cards.set_code,
      cards.collector_number,
      1,
      cards.condition,
      'unknown',
      cards.notes,
      cards.catalog_print_id,
      cards.user_id,
      cards.inserted_at,
      cards.updated_at
    FROM cards
    JOIN generate_series(2, cards.quantity) AS duplicate(copy_number)
      ON cards.quantity > 1
    """)

    execute("UPDATE cards SET quantity = 1")

    execute("""
    UPDATE catalog_prints
    SET
      price_usd = NULLIF(payload->'prices'->>'usd', '')::numeric,
      price_usd_foil = NULLIF(payload->'prices'->>'usd_foil', '')::numeric,
      price_usd_etched = NULLIF(payload->'prices'->>'usd_etched', '')::numeric,
      price_eur = NULLIF(payload->'prices'->>'eur', '')::numeric,
      price_eur_foil = NULLIF(payload->'prices'->>'eur_foil', '')::numeric,
      price_tix = NULLIF(payload->'prices'->>'tix', '')::numeric,
      is_nonfoil_available = COALESCE((payload->>'nonfoil')::boolean, false)
        OR COALESCE((payload->'finishes') ? 'nonfoil', false),
      is_foil_available = COALESCE((payload->>'foil')::boolean, false)
        OR COALESCE((payload->'finishes') ? 'foil', false),
      is_etched_available = COALESCE((payload->>'etched')::boolean, false)
        OR COALESCE((payload->'finishes') ? 'etched', false)
    """)

    alter table(:cards) do
      modify :finish, :string, null: false, default: nil
    end
  end

  def down do
    raise "AddCardFinishAndPrintPrices is irreversible because it explodes multi-quantity rows into per-copy rows"
  end
end
