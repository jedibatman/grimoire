defmodule Mix.Tasks.Users.PromoteAdmin do
  @moduledoc """
  Compatibility and recovery surface for promoting an existing user to an
  internal admin when the browser Product Access workflow in `/admin` is not
  available.
  """

  use Mix.Task

  alias Grimoire.Accounts

  @shortdoc "Compatibility promotion to internal admin"

  @impl Mix.Task
  def run(args) do
    Mix.Task.run("app.start")

    case args do
      [email] ->
        case Accounts.promote_user_to_admin(email) do
          {:ok, user} ->
            Mix.shell().info("Promoted #{user.email} to admin.")

          {:error, :not_found} ->
            Mix.raise("No user was found for #{email}.")

          {:error, error} ->
            Mix.raise("Admin promotion failed: #{inspect(error)}")
        end

      _ ->
        Mix.raise("Usage: mix users.promote_admin EMAIL")
    end
  end
end
