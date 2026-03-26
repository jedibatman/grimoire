defmodule Mix.Tasks.Users.PromoteAdmin do
  @moduledoc """
  Promotes an existing user to an internal admin.
  """

  use Mix.Task

  alias Grimoire.Accounts

  @shortdoc "Promotes a user to an internal admin"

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
