defmodule Grimoire.Repo.Migrations.RenameItemsToCards do
  use Ecto.Migration

  def up do
    execute("""
    DO $$
    BEGIN
      IF to_regclass('public.items') IS NOT NULL AND to_regclass('public.cards') IS NULL THEN
        ALTER TABLE items RENAME TO cards;
      END IF;
    END
    $$;
    """)

    execute("""
    DO $$
    BEGIN
      IF to_regclass('public.items_user_id_index') IS NOT NULL
         AND to_regclass('public.cards_user_id_index') IS NULL THEN
        ALTER INDEX items_user_id_index RENAME TO cards_user_id_index;
      END IF;

      IF to_regclass('public.items_user_id_name_index') IS NOT NULL
         AND to_regclass('public.cards_user_id_name_index') IS NULL THEN
        ALTER INDEX items_user_id_name_index RENAME TO cards_user_id_name_index;
      END IF;
    END
    $$;
    """)
  end

  def down do
    execute("""
    DO $$
    BEGIN
      IF to_regclass('public.cards') IS NOT NULL AND to_regclass('public.items') IS NULL THEN
        ALTER TABLE cards RENAME TO items;
      END IF;
    END
    $$;
    """)

    execute("""
    DO $$
    BEGIN
      IF to_regclass('public.cards_user_id_index') IS NOT NULL
         AND to_regclass('public.items_user_id_index') IS NULL THEN
        ALTER INDEX cards_user_id_index RENAME TO items_user_id_index;
      END IF;

      IF to_regclass('public.cards_user_id_name_index') IS NOT NULL
         AND to_regclass('public.items_user_id_name_index') IS NULL THEN
        ALTER INDEX cards_user_id_name_index RENAME TO items_user_id_name_index;
      END IF;
    END
    $$;
    """)
  end
end
