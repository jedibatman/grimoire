defmodule Mix.Tasks.Collection.Export do
  @moduledoc """
  Exports grouped collection data as a timestamped JSON backup.
  """

  use Mix.Task

  alias Grimoire.Collection.Export

  @shortdoc "Exports grouped collection data to tmp/backups"

  @impl true
  def run(args) do
    Mix.Task.run("app.start")

    {opts, _argv, _invalid} =
      OptionParser.parse(args,
        switches: [path: :string, user_email: :string],
        aliases: [p: :path]
      )

    result = Export.export!(opts)

    Mix.shell().info("Collection export written to #{result.path}")

    Enum.each(result.payload.users, fn user ->
      Mix.shell().info(
        "#{user.email}: #{user.grouped_entry_count} grouped entries, #{user.total_copies} total copies"
      )
    end)
  end
end
