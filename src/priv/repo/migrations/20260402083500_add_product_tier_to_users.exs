defmodule Grimoire.Repo.Migrations.AddProductTierToUsers do
  use Ecto.Migration

  def up do
    alter table(:users) do
      add :product_tier, :string, null: false, default: "free"
    end

    execute("""
    UPDATE users
    SET product_tier = 'premium'
    WHERE analytics_access = TRUE
    """)

    create constraint(:users, :users_product_tier_must_be_known,
             check: "product_tier IN ('free', 'premium')"
           )
  end

  def down do
    drop constraint(:users, :users_product_tier_must_be_known)

    alter table(:users) do
      remove :product_tier
    end
  end
end
