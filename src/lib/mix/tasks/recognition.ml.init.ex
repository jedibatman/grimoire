defmodule Mix.Tasks.Recognition.Ml.Init do
  @moduledoc """
  Creates the local recognition-ML workspace directories.
  """

  use Mix.Task

  alias Grimoire.Recognition.ML

  @shortdoc "Initializes the local recognition-ML workspace"

  @impl Mix.Task
  def run(_args) do
    ML.ensure_workspace!()

    Mix.shell().info("Initialized recognition-ML workspace at #{ML.workspace_root()}")
  end
end
