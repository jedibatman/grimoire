defmodule GrimoireWeb.HealthController do
  @moduledoc """
  Minimal health endpoints for local orchestration and CI smoke checks.
  """

  use GrimoireWeb, :controller

  def show(conn, _params) do
    json(conn, %{status: "ok", service: "grimoire"})
  end
end
