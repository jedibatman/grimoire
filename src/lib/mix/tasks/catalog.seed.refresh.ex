defmodule Mix.Tasks.Catalog.Seed.Refresh do
  @moduledoc """
  Regenerates the committed MTG development seed from a Scryfall `default_cards` snapshot.
  """

  use Mix.Task

  alias Grimoire.Catalog

  @shortdoc "Refreshes the committed MTG development seed"

  @impl Mix.Task
  def run(args) do
    Mix.Task.run("loadpaths")
    Mix.Task.run("compile")
    Application.ensure_all_started(:req)

    {opts, positional, invalid} = OptionParser.parse(args, strict: [from_file: :string])

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    case positional do
      ["mtg"] ->
        case Catalog.refresh_mtg_seed(opts) do
          {:ok, result} ->
            Mix.shell().info(
              "Refreshed committed MTG seed with #{result.oracle_count} Oracle cards, #{result.print_count} prints, and #{result.set_count} sets from #{result.source_download_uri}."
            )

          {:error, error} ->
            Mix.raise("MTG seed refresh failed: #{Exception.message(error)}")
        end

      _ ->
        Mix.raise(
          "Usage: mix catalog.seed.refresh mtg [--from-file /path/to/default-cards.json[.gz]]"
        )
    end
  end
end
