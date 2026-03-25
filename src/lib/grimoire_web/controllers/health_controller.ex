defmodule GrimoireWeb.HealthController do
  @moduledoc """
  Minimal health endpoint for local orchestration and CI smoke checks.
  """

  use GrimoireWeb, :controller

  def show(conn, _params) do
    json(conn, %{status: "ok", service: "grimoire"})
  end
end
