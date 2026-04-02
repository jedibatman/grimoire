defmodule GrimoireWeb.HealthControllerTest do
  use GrimoireWeb.ConnCase

  alias Grimoire.Recognition

  defmodule HealthyRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:error, :runtime_unavailable}

    @impl true
    def health(_opts), do: :ok
  end

  defmodule RuntimeUnavailableRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:error, :runtime_unavailable}

    @impl true
    def health(_opts), do: {:error, :runtime_unavailable}
  end

  defmodule TimeoutRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:error, :timeout}

    @impl true
    def health(_opts), do: {:error, :timeout}
  end

  defmodule FailedRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:error, {:runtime_failed, 126}}

    @impl true
    def health(_opts), do: {:error, {:runtime_failed, 126}}
  end

  defmodule InvalidResponseRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:error, {:invalid_response, :invalid_health_payload}}

    @impl true
    def health(_opts), do: {:error, {:invalid_response, :invalid_health_payload}}
  end

  setup do
    previous_recognition_config = Application.get_env(:grimoire, Recognition, [])

    on_exit(fn ->
      Application.put_env(:grimoire, Recognition, previous_recognition_config)
    end)

    :ok
  end

  test "GET /api/health stays the lightweight app-readiness contract", %{conn: conn} do
    conn = get(conn, ~p"/api/health")

    assert json_response(conn, 200) == %{"status" => "ok", "service" => "grimoire"}
  end

  test "GET /api/health/recognition reports a healthy runtime", %{conn: conn} do
    put_recognition_config(adapter: HealthyRuntime)

    conn = get(conn, ~p"/api/health/recognition")

    assert json_response(conn, 200) == %{
             "status" => "ok",
             "service" => "grimoire-recognition"
           }
  end

  for {runtime_name, adapter, reason} <- [
        {"runtime unavailable", RuntimeUnavailableRuntime, "runtime_unavailable"},
        {"timeout", TimeoutRuntime, "timeout"},
        {"runtime failed", FailedRuntime, "runtime_failed"},
        {"invalid response", InvalidResponseRuntime, "invalid_response"}
      ] do
    test "GET /api/health/recognition reports #{runtime_name} as degraded", %{conn: conn} do
      put_recognition_config(adapter: unquote(adapter))

      conn = get(conn, ~p"/api/health/recognition")
      body = json_response(conn, 503)

      assert body == %{
               "status" => "degraded",
               "service" => "grimoire-recognition",
               "reason" => unquote(reason)
             }

      refute Map.has_key?(body, "details")
      refute Jason.encode!(body) =~ "/tmp/"
      refute Jason.encode!(body) =~ "126"
    end
  end

  test "GET /api/health/recognition redacts invalid runtime config details", %{conn: conn} do
    put_recognition_config(adapter: HealthyRuntime, command: "   ")

    conn = get(conn, ~p"/api/health/recognition")
    body = json_response(conn, 503)

    assert body == %{
             "status" => "degraded",
             "service" => "grimoire-recognition",
             "reason" => "runtime_unavailable"
           }

    refute Map.has_key?(body, "details")
    refute Jason.encode!(body) =~ "command"
  end

  defp put_recognition_config(overrides) do
    recognition_config = Application.get_env(:grimoire, Recognition, [])
    Application.put_env(:grimoire, Recognition, Keyword.merge(recognition_config, overrides))
  end
end
