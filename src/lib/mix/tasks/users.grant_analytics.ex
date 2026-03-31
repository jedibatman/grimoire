defmodule Mix.Tasks.Users.GrantAnalytics do
  @moduledoc """
  Grants analytics access to an existing user.
  """

  use Mix.Task

  alias Grimoire.Accounts

  @shortdoc "Grants analytics access to a user"

  @impl Mix.Task
  def run(args) do
    Mix.Task.run("app.start")

    case args do
      [email] ->
        case Accounts.grant_user_analytics_access(email) do
          {:ok, user} ->
            Mix.shell().info("Granted analytics access to #{user.email}.")

          {:error, :not_found} ->
            Mix.raise("No user was found for #{email}.")

          {:error, error} ->
            Mix.raise("Analytics access grant failed: #{inspect(error)}")
        end

      _ ->
        Mix.raise("Usage: mix users.grant_analytics EMAIL")
    end
  end
end
