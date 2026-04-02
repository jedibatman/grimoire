defmodule GrimoireWeb.HealthController do
  @moduledoc """
  Minimal health endpoints for local orchestration and CI smoke checks.
  """

  use GrimoireWeb, :controller

  alias Grimoire.Recognition
  alias Grimoire.Recognition.Error

  @recognition_service "grimoire-recognition"
  @recognition_degraded_reason "invalid_response"

  def show(conn, _params) do
    json(conn, %{status: "ok", service: "grimoire"})
  end

  def show_recognition(conn, _params) do
    case Recognition.health() do
      :ok ->
        json(conn, %{status: "ok", service: @recognition_service})

      {:error, %Error{reason: reason}} ->
        recognition_degraded(conn, reason)

      _other ->
        recognition_degraded(conn, :invalid_response)
    end
  end

  defp recognition_degraded(conn, reason) do
    conn
    |> put_status(:service_unavailable)
    |> json(%{
      status: "degraded",
      service: @recognition_service,
      reason: recognition_reason(reason)
    })
  end

  defp recognition_reason(reason)
       when reason in [:runtime_unavailable, :timeout, :runtime_failed, :invalid_response],
       do: Atom.to_string(reason)

  defp recognition_reason(_reason), do: @recognition_degraded_reason
end
