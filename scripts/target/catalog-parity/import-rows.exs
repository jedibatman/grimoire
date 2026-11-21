# Phoenix side of the import row comparison (migrate-catalog-ingestion-operations tasks 4.2
# and 4.3). Runs Phoenix's own import normalization (print_row/4, SetFamily, the skip summary,
# normalize_variation_rows/1, and featured_family_print/1) over a card file and a sets file,
# with no database, and writes the canonical rows that CatalogSeedImportComparisonTests and
# CatalogImportEdgeComparisonPostgreSqlTests compare with the target.
#
# Run from the repository root (the Mix project root) with a compiled dev build:
#
#   MIX_ENV=dev mix run --no-start --no-compile \
#     scripts/target/catalog-parity/import-rows.exs <cards> <sets> <out.tsv>
#
# It compiles an in-memory copy of src/lib/grimoire/catalog.ex, renamed and with its private
# functions made public, so it can call them; no file under src/ changes, nothing starts, and
# nothing connects to a database. The first line records the UTC date the featured-print pick
# used, which the comparison reuses.
[cards_path, sets_path, out_path] = System.argv()

source = File.read!(Path.join(File.cwd!(), "src/lib/grimoire/catalog.ex"))

scratch_source =
  source
  |> String.replace("defmodule Grimoire.Catalog do", "defmodule ScratchPhoenixCatalog do",
    global: false
  )
  |> String.replace(~r/^  defp /m, "  def ")

Code.compiler_options(ignore_module_conflict: true)
[{mod, _}] = Code.compile_string(scratch_source, "scratch_phoenix_catalog.ex")

alias Grimoire.Catalog.{Dataset, Import, Print, SetFamily}

resolved = sets_path |> SetFamily.load_set_rows!() |> SetFamily.resolve()

{rows_rev, skipped} =
  cards_path
  |> Dataset.payload_stream()
  |> Enum.reduce({[], %{skipped_count: 0, skipped_reasons: %{}}}, fn payload, {acc, skip} ->
    case Dataset.missing_required_fields(payload) do
      [] ->
        {[mod.print_row(payload, resolved, %Import{id: nil}, nil) | acc], skip}

      missing ->
        reason = "missing " <> Enum.join(missing, ", ")

        {acc,
         %{
           skip
           | skipped_count: skip.skipped_count + 1,
             skipped_reasons: Map.update(skip.skipped_reasons, reason, 1, &(&1 + 1))
         }}
    end
  end)

rows = Enum.reverse(rows_rev)
# Staging keeps the last occurrence of a repeated id (the seed has none).
deduped = rows |> Enum.reverse() |> Enum.uniq_by(& &1.id) |> Enum.reverse()

variation_rows =
  deduped
  |> Enum.filter(&(&1.is_variation == true or not is_nil(&1.variation_of_print_id)))
  |> Enum.map(
    &%{
      id: &1.id,
      variation_of_print_id: &1.variation_of_print_id,
      variation_root_print_id: &1.variation_root_print_id
    }
  )

resolved_roots =
  variation_rows
  |> mod.normalize_variation_rows()
  |> Map.new(&{&1.id, &1.resolved_root_id})

prints =
  Enum.map(deduped, fn row ->
    root = Map.get(resolved_roots, row.id, row.variation_root_print_id)

    struct(
      Print,
      row
      |> Map.drop([:payload, :catalog_import_id, :inserted_at, :updated_at])
      |> Map.put(:variation_root_print_id, root)
      |> Map.put(:payload, nil)
    )
  end)

nul = "∅"

txt = fn
  nil -> nul
  true -> "true"
  false -> "false"
  %Date{} = d -> Date.to_iso8601(d)
  %Decimal{} = d -> Decimal.to_string(d, :normal)
  l when is_list(l) -> Enum.join(l, "\u001f")
  v -> to_string(v)
end

print_fields = [
  :id,
  :oracle_card_id,
  :game,
  :provider,
  :name,
  :face_names,
  :set_code,
  :set_name,
  :collector_number,
  :released_at,
  :set_type,
  :layout,
  :rarity,
  :price_usd,
  :price_usd_foil,
  :price_usd_etched,
  :price_eur,
  :price_eur_foil,
  :price_tix,
  :is_nonfoil_available,
  :is_foil_available,
  :is_etched_available,
  :scryfall_uri,
  :image_uri,
  :search_text,
  :parent_set_code,
  :icon_svg_uri,
  :standard_release_root_code,
  :is_standard_family_print,
  :is_variation,
  :variation_of_print_id,
  :variation_root_print_id
]

set_fields = [
  :code,
  :scryfall_id,
  :name,
  :set_type,
  :released_at,
  :parent_set_code,
  :icon_svg_uri,
  :search_uri,
  :card_count,
  :digital,
  :standard_release_root_code,
  :is_mainline_standard_release,
  :is_standard_release_member
]

oracle_lines =
  prints
  |> Enum.group_by(& &1.oracle_card_id)
  |> Enum.map(fn {oracle_id, members} ->
    featured = mod.featured_family_print(members)
    std = Enum.count(members, & &1.is_standard_family_print)
    Enum.join(["O", oracle_id, featured.id, length(members), std], "\t")
  end)
  |> Enum.sort()

print_lines =
  prints
  |> Enum.map(fn print ->
    Enum.join(["P" | Enum.map(print_fields, &txt.(Map.get(print, &1)))], "\t")
  end)
  |> Enum.sort()

set_lines =
  resolved
  |> Map.values()
  |> Enum.map(fn set ->
    Enum.join(["S" | Enum.map(set_fields, &txt.(Map.get(set, &1)))], "\t")
  end)
  |> Enum.sort()

summary = [
  "D\t" <> Date.to_iso8601(Date.utc_today()),
  "C\tprints=#{length(prints)}\tvalid=#{length(rows)}\toracles=#{length(oracle_lines)}\tstandard=#{Enum.count(prints, & &1.is_standard_family_print)}\tsets=#{map_size(resolved)}\tskipped=#{skipped.skipped_count}",
  "W\t" <> txt.(mod.skipped_reason_summary(skipped.skipped_reasons))
]

File.write!(
  out_path,
  Enum.join(summary ++ set_lines ++ oracle_lines ++ print_lines, "\n") <> "\n"
)

IO.puts(
  "wrote #{length(print_lines)} prints, #{length(oracle_lines)} oracles, #{length(set_lines)} sets"
)
