defmodule Mix.Tasks.Catalog.Sync do
  @moduledoc """
  Imports or refreshes the local MTG catalog from Scryfall bulk data.
  """

  use Mix.Task

  alias Grimoire.Catalog

  @shortdoc "Syncs the local MTG catalog from Scryfall bulk data"

  @impl Mix.Task
  def run(args) do
    Mix.Task.run("app.start")

    {opts, positional, invalid} =
      OptionParser.parse(args, strict: [force: :boolean, from_file: :string])

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    case positional do
      ["mtg"] ->
        sync_mtg(opts)

      _ ->
        Mix.raise(
          "Usage: mix catalog.sync mtg [--force] [--from-file /path/to/default-cards.json[.gz]]"
        )
    end
  end

  defp sync_mtg(opts) do
    case Catalog.sync_mtg(opts) do
      {:ok, %Grimoire.Catalog.Import{status: "skipped"} = import} ->
        Mix.shell().info(
          "MTG catalog is already current for #{import.download_uri || "the latest Scryfall bulk dataset"}."
        )

      {:ok, %Grimoire.Catalog.Import{} = import} ->
        Mix.shell().info(
          "MTG catalog sync completed with #{import.oracle_count || 0} Oracle cards, #{import.print_count || import.card_count || 0} prints, and #{import.set_count || 0} sets from #{import.download_uri}."
        )

      {:error, error} ->
        Mix.raise("MTG catalog sync failed: #{Exception.message(error)}")
    end
  end
end
