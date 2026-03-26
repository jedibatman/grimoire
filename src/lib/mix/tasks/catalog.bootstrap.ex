defmodule Mix.Tasks.Catalog.Bootstrap do
  @moduledoc """
  Imports or refreshes the committed MTG development seed in the local catalog.
  """

  use Mix.Task

  alias Grimoire.Catalog

  @shortdoc "Bootstraps the local MTG catalog from the committed development seed"

  @impl Mix.Task
  def run(args) do
    Mix.Task.run("app.start")

    {opts, positional, invalid} = OptionParser.parse(args, strict: [force: :boolean])

    if invalid != [] do
      Mix.raise("Unsupported options: #{inspect(invalid)}")
    end

    case positional do
      ["mtg"] -> bootstrap_mtg(opts)
      _ -> Mix.raise("Usage: mix catalog.bootstrap mtg [--force]")
    end
  end

  defp bootstrap_mtg(opts) do
    case Catalog.bootstrap_mtg(opts) do
      {:ok, :noop} ->
        Mix.shell().info(
          "MTG catalog bootstrap skipped because the local catalog is already populated."
        )

      {:ok, %Grimoire.Catalog.Import{} = import} ->
        Mix.shell().info(
          "MTG catalog bootstrap completed with #{import.oracle_count || 0} Oracle cards and #{import.print_count || import.card_count || 0} prints from the committed development seed."
        )

      {:error, error} ->
        Mix.raise("MTG catalog bootstrap failed: #{Exception.message(error)}")
    end
  end
end
