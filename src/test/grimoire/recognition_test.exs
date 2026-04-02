defmodule Grimoire.RecognitionTest do
  use Grimoire.DataCase, async: true

  alias Grimoire.Recognition
  alias Grimoire.Recognition.{Error, Result}

  defmodule MatchingRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts) do
      {:ok,
       %{
         "status" => "match",
         "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
         "name" => "Lightning Bolt",
         "confidence" => 0.98
       }}
    end

    @impl true
    def health(_opts), do: :ok
  end

  defmodule NoMatchRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts) do
      {:ok,
       %{
         "status" => "no_match",
         "failure_reason" => "glare",
         "message" => "Card image was obscured by glare.",
         "confidence" => 0.24
       }}
    end

    @impl true
    def health(_opts), do: :ok
  end

  defmodule TimeoutRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:error, :timeout}

    @impl true
    def health(_opts), do: {:error, :timeout}
  end

  defmodule InvalidResponseRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:ok, %{"status" => "match", "name" => "Broken"}}

    @impl true
    def health(_opts), do: {:error, {:invalid_response, :invalid_health_payload}}
  end

  test "recognize/2 rejects missing image paths" do
    assert {:error, %Error{reason: :invalid_request, details: %{field: :image_path}}} =
             Recognition.recognize(%{})
  end

  test "recognize/2 redacts missing file paths in request validation errors" do
    missing_path =
      Path.join(
        System.tmp_dir!(),
        "recognition-missing-#{System.unique_integer([:positive])}.jpg"
      )

    assert {:error, %Error{reason: :invalid_request, message: message}} =
             Recognition.recognize(%{image_path: missing_path})

    refute message =~ missing_path
  end

  test "recognize/2 rejects non-image mime types before touching the runtime" do
    image_path = temp_image_path()

    assert {:error, %Error{reason: :invalid_request, details: %{field: :mime_type}}} =
             Recognition.recognize(%{image_path: image_path, mime_type: "text/plain"})
  end

  test "recognize/2 maps the default test stub to runtime-unavailable" do
    image_path = temp_image_path()

    assert {:error, %Error{reason: :runtime_unavailable}} =
             Recognition.recognize(%{image_path: image_path, mime_type: "image/jpeg"})
  end

  test "recognize/2 maps adapter timeout errors" do
    image_path = temp_image_path()

    assert {:error, %Error{reason: :timeout}} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg"},
               adapter: TimeoutRuntime
             )
  end

  test "recognize/2 decodes a match payload into a structured result" do
    image_path = temp_image_path()

    assert {:ok,
            %Result{
              status: :match,
              oracle_card_id: "10000000-0000-0000-0000-000000000001",
              name: "Lightning Bolt",
              confidence: 0.98
            }} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg", source: :upload},
               adapter: MatchingRuntime
             )
  end

  test "recognize/2 decodes a no-match payload into a structured result" do
    image_path = temp_image_path()

    assert {:ok,
            %Result{
              status: :no_match,
              failure_reason: "glare",
              message: "Card image was obscured by glare.",
              confidence: 0.24
            }} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg", source: :upload},
               adapter: NoMatchRuntime
             )
  end

  test "recognize/2 maps malformed runtime payloads to invalid-response errors" do
    image_path = temp_image_path()

    assert {:error, %Error{reason: :invalid_response, details: %{reason: :invalid_match_payload}}} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg"},
               adapter: InvalidResponseRuntime
             )
  end

  defp temp_image_path do
    dir = Path.join(System.tmp_dir!(), "grimoire-recognition-tests")
    File.mkdir_p!(dir)

    path = Path.join(dir, "recognition-#{System.unique_integer([:positive])}.jpg")
    File.write!(path, "fixture-image")
    path
  end
end
