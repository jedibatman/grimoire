defmodule Grimoire.RecognitionTest do
  use Grimoire.DataCase

  alias Grimoire.Recognition
  alias Grimoire.Recognition.{Error, Request, Result}
  alias Grimoire.Recognition.Runtime.SystemAdapter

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
         "failure_reason" => "degraded_quality",
         "message" => "Need a clearer card image.",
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

  defmodule UnknownFailureReasonRuntime do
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

  defmodule CaptureRuntime do
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(request, opts) do
      send(self(), {:capture_runtime_recognize, request, opts})

      {:ok,
       %{
         "status" => "no_match",
         "failure_reason" => "low_confidence",
         "message" => "Need a clearer card image.",
         "confidence" => 0.41
       }}
    end

    @impl true
    def health(opts) do
      send(self(), {:capture_runtime_health, opts})
      :ok
    end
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

  test "runtime.exs applies validated command and timeout overrides from the environment" do
    command = temp_runtime_script(:echo_env)

    config =
      with_runtime_env(
        %{
          "GRIMOIRE_RECOGNITION_COMMAND" => command,
          "GRIMOIRE_RECOGNITION_TIMEOUT_MS" => "1234"
        },
        &recognition_runtime_config!/0
      )

    assert config[:command] == Path.expand(command)
    assert config[:timeout_ms] == 1234
  end

  test "runtime.exs rejects blank or invalid command and timeout overrides" do
    invalid_cases = [
      {%{"GRIMOIRE_RECOGNITION_COMMAND" => "   "}, ~r/GRIMOIRE_RECOGNITION_COMMAND/},
      {%{"GRIMOIRE_RECOGNITION_COMMAND" => temp_missing_path("recognizer")},
       ~r/GRIMOIRE_RECOGNITION_COMMAND/},
      {%{"GRIMOIRE_RECOGNITION_TIMEOUT_MS" => "   "}, ~r/GRIMOIRE_RECOGNITION_TIMEOUT_MS/},
      {%{"GRIMOIRE_RECOGNITION_TIMEOUT_MS" => "0"}, ~r/GRIMOIRE_RECOGNITION_TIMEOUT_MS/},
      {%{"GRIMOIRE_RECOGNITION_TIMEOUT_MS" => "slow"}, ~r/GRIMOIRE_RECOGNITION_TIMEOUT_MS/}
    ]

    Enum.each(invalid_cases, fn {env_overrides, message_pattern} ->
      assert_raise RuntimeError, message_pattern, fn ->
        with_runtime_env(env_overrides, &recognition_runtime_config!/0)
      end
    end)
  end

  test "health/1 passes configured command, timeout, and corpus options to the adapter" do
    assert :ok = Recognition.health(adapter: CaptureRuntime)

    assert_received {:capture_runtime_health, opts}
    assert runtime_option_slice(opts) == configured_runtime_option_slice()
  end

  test "recognize/2 keeps the public runtime payload stable while using configured runtime options" do
    image_path = temp_image_path()

    assert {:ok, %Result{status: :no_match, failure_reason: "degraded_quality"}} =
             Recognition.recognize(
               %{
                 image_path: image_path,
                 mime_type: "image/jpeg",
                 source: :upload,
                 reference_manifest_path: "user-controlled",
                 confidence_threshold: 0.01,
                 runner_up_margin: 0.99
               },
               adapter: CaptureRuntime
             )

    assert_received {:capture_runtime_recognize, %Request{} = request, opts}

    assert Request.to_runtime_payload(request) == %{
             "image_path" => Path.expand(image_path),
             "mime_type" => "image/jpeg",
             "source" => "upload"
           }

    assert runtime_option_slice(opts) == configured_runtime_option_slice()
  end

  test "recognize/2 lets per-call runtime options override the configured runtime settings" do
    image_path = temp_image_path()
    override_manifest = temp_manifest_path()

    assert {:ok, %Result{status: :no_match, failure_reason: "degraded_quality"}} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg", source: :upload},
               adapter: CaptureRuntime,
               command: "configured-runtime",
               timeout_ms: 1_234,
               reference_manifest_path: override_manifest,
               confidence_threshold: 0.91,
               runner_up_margin: 0.07
             )

    assert_received {:capture_runtime_recognize, %Request{} = _request, opts}

    assert runtime_option_slice(opts) == [
             command: "configured-runtime",
             timeout_ms: 1_234,
             reference_manifest_path: Path.expand(override_manifest),
             confidence_threshold: 0.91,
             runner_up_margin: 0.07
           ]
  end

  test "recognize/2 rejects malformed runtime overrides before the adapter runs" do
    image_path = temp_image_path()

    invalid_cases = [
      {:command, "   "},
      {:timeout_ms, "500"},
      {:timeout_ms, 0},
      {:timeout_ms, -1},
      {:reference_manifest_path, "   "},
      {:reference_manifest_path, temp_missing_path("missing-manifest.json")},
      {:confidence_threshold, "0.9"},
      {:confidence_threshold, -0.01},
      {:confidence_threshold, 1.01},
      {:runner_up_margin, "0.1"},
      {:runner_up_margin, -0.01},
      {:runner_up_margin, 1.5}
    ]

    Enum.each(invalid_cases, fn {option, value} ->
      assert {:error, %Error{reason: :runtime_unavailable, details: %{option: ^option}}} =
               Recognition.recognize(
                 %{image_path: image_path, mime_type: "image/jpeg"},
                 Keyword.merge([adapter: CaptureRuntime], [{option, value}])
               )

      refute_received {:capture_runtime_recognize, _, _}
    end)
  end

  test "recognize/2 maps adapter timeout errors" do
    image_path = temp_image_path()

    assert {:error, %Error{reason: :timeout}} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg"},
               adapter: TimeoutRuntime
             )
  end

  test "recognize/2 preserves missing-command redaction through the system adapter" do
    image_path = temp_image_path()

    assert {:error, %Error{reason: :runtime_unavailable, message: message}} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg"},
               system_adapter_opts(command: temp_missing_path("recognizer"))
             )

    refute message =~ "recognizer"
    refute message =~ image_path
  end

  test "recognize/2 maps system-adapter timeouts" do
    image_path = temp_image_path()
    command = temp_runtime_script(:slow)

    assert {:error, %Error{reason: :timeout}} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg"},
               system_adapter_opts(command: command, timeout_ms: 10)
             )
  end

  test "health/1 maps system-adapter timeouts" do
    command = temp_runtime_script(:slow)

    assert {:error, %Error{reason: :timeout}} =
             Recognition.health(system_adapter_opts(command: command, timeout_ms: 10))
  end

  test "health/1 maps malformed system-adapter health payloads to invalid-response errors" do
    command = temp_runtime_script(:invalid_health)

    assert {:error,
            %Error{reason: :invalid_response, details: %{reason: :invalid_health_payload}}} =
             Recognition.health(system_adapter_opts(command: command))
  end

  test "recognize/2 passes corpus options to the recognizer subprocess without widening the JSON request" do
    image_path = temp_image_path()
    command = temp_runtime_script(:echo_env)
    override_manifest = temp_manifest_path()

    assert :ok =
             Recognition.health(
               system_adapter_opts(
                 command: command,
                 reference_manifest_path: override_manifest,
                 confidence_threshold: 0.91,
                 runner_up_margin: 0.07
               )
             )

    assert {:ok,
            %Result{
              status: :match,
              oracle_card_id: "10000000-0000-0000-0000-000000000001",
              confidence: 0.99,
              raw: raw
            }} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg", source: :upload},
               system_adapter_opts(
                 command: command,
                 reference_manifest_path: override_manifest,
                 confidence_threshold: 0.91,
                 runner_up_margin: 0.07
               )
             )

    assert raw["observed_manifest"] == Path.expand(override_manifest)
    assert raw["observed_threshold"] == "0.91"
    assert raw["observed_margin"] == "0.07"
    assert raw["observed_request_shape"] == "stable"
  end

  test "recognize/2 maps malformed system-adapter output to invalid-response errors" do
    image_path = temp_image_path()
    command = temp_runtime_script(:invalid_json)

    assert {:error, %Error{reason: :invalid_response, details: %{reason: :invalid_json}}} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg"},
               system_adapter_opts(command: command)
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
              failure_reason: "degraded_quality",
              message: "Need a clearer card image.",
              confidence: 0.24
            }} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg", source: :upload},
               adapter: NoMatchRuntime
             )
  end

  test "Result.from_runtime_payload/1 keeps ambiguous and framing reasons canonical" do
    assert {:ok,
            %Result{
              status: :no_match,
              oracle_card_id: "10000000-0000-0000-0000-000000000001",
              name: "Lightning Bolt",
              failure_reason: "ambiguous_match",
              confidence: 0.8293
            }} =
             Result.from_runtime_payload(%{
               "status" => "no_match",
               "oracle_card_id" => "10000000-0000-0000-0000-000000000001",
               "name" => "Lightning Bolt",
               "failure_reason" => "ambiguous_match",
               "confidence" => 0.8293,
               "message" => "runner-up was too close"
             })

    assert {:ok,
            %Result{
              status: :no_match,
              failure_reason: "framing_failure",
              message: "Need the full card frame.",
              confidence: confidence,
              oracle_card_id: nil,
              name: nil
            }} =
             Result.from_runtime_payload(%{
               "status" => "no_match",
               "failure_reason" => "framing_failure",
               "confidence" => 0.0,
               "message" => "Need the full card frame."
             })

    assert confidence in [0.0, -0.0]
  end

  test "recognize/2 normalizes legacy low-confidence payloads to degraded-quality" do
    image_path = temp_image_path()

    assert {:ok,
            %Result{
              status: :no_match,
              failure_reason: "degraded_quality",
              message: "Need a clearer card image.",
              confidence: 0.41
            }} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg", source: :upload},
               adapter: CaptureRuntime
             )
  end

  test "recognize/2 rejects unknown no-match reason codes" do
    image_path = temp_image_path()

    assert {:error,
            %Error{reason: :invalid_response, details: %{reason: :unknown_failure_reason}}} =
             Recognition.recognize(
               %{image_path: image_path, mime_type: "image/jpeg", source: :upload},
               adapter: UnknownFailureReasonRuntime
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

  defp configured_runtime_option_slice do
    Application.fetch_env!(:grimoire, Recognition)
    |> ordered_runtime_option_slice()
    |> Keyword.update!(:reference_manifest_path, &Path.expand/1)
  end

  defp runtime_option_slice(opts) do
    ordered_runtime_option_slice(opts)
  end

  defp ordered_runtime_option_slice(opts) do
    for key <- [
          :command,
          :timeout_ms,
          :reference_manifest_path,
          :confidence_threshold,
          :runner_up_margin
        ],
        Keyword.has_key?(opts, key) do
      {key, Keyword.fetch!(opts, key)}
    end
  end

  defp system_adapter_opts(overrides) do
    Keyword.merge([adapter: SystemAdapter, timeout_ms: 500], overrides)
  end

  defp recognition_runtime_config! do
    "src/config/runtime.exs"
    |> Config.Reader.read!(env: :test)
    |> Keyword.get(:grimoire, [])
    |> Keyword.get(Recognition, [])
  end

  defp with_runtime_env(overrides, fun) do
    keys = Map.keys(overrides)
    previous_env = Map.new(keys, &{&1, System.get_env(&1)})

    try do
      Enum.each(overrides, fn {key, value} -> System.put_env(key, value) end)
      fun.()
    after
      Enum.each(previous_env, fn
        {key, nil} -> System.delete_env(key)
        {key, value} -> System.put_env(key, value)
      end)
    end
  end

  defp temp_image_path do
    dir = temp_dir_path()
    File.mkdir_p!(dir)

    path = Path.join(dir, "recognition-#{System.unique_integer([:positive])}.jpg")
    File.write!(path, "fixture-image")
    path
  end

  defp temp_manifest_path do
    dir = temp_dir_path()
    File.mkdir_p!(dir)

    path = Path.join(dir, "manifest-#{System.unique_integer([:positive])}.json")
    File.write!(path, ~s({"cards":[]}))
    path
  end

  defp temp_missing_path(name) do
    Path.join(temp_dir_path(), "#{System.unique_integer([:positive])}-#{name}")
  end

  defp temp_runtime_script(mode) do
    dir = temp_dir_path()
    File.mkdir_p!(dir)

    path = Path.join(dir, "recognizer-#{mode}-#{System.unique_integer([:positive])}.sh")
    File.write!(path, runtime_script(mode))
    File.chmod!(path, 0o755)
    path
  end

  defp temp_dir_path do
    Path.join(System.tmp_dir!(), "grimoire-recognition-tests")
  end

  defp runtime_script(:echo_env) do
    """
    #!/bin/sh
    set -eu

    command="${1:-}"

    case "$command" in
      health)
        if [ -n "${GRIMOIRE_RECOGNITION_REFERENCE_MANIFEST_PATH:-}" ] &&
           [ -n "${GRIMOIRE_RECOGNITION_CONFIDENCE_THRESHOLD:-}" ] &&
           [ -n "${GRIMOIRE_RECOGNITION_RUNNER_UP_MARGIN:-}" ]; then
          printf '{"status":"ok"}'
        else
          printf '{"status":"broken"}'
        fi
        ;;
      recognize)
        input=$(cat)
        request_shape="stable"

        for required in image_path mime_type source; do
          if ! printf '%s' "$input" | grep -q "\"$required\""; then
            request_shape="missing_$required"
          fi
        done

        for forbidden in reference_manifest_path confidence_threshold runner_up_margin; do
          if printf '%s' "$input" | grep -q "\"$forbidden\""; then
            request_shape="widened"
          fi
        done

        printf '{"status":"match","oracle_card_id":"10000000-0000-0000-0000-000000000001","name":"Lightning Bolt","confidence":0.99,"observed_manifest":"%s","observed_threshold":"%s","observed_margin":"%s","observed_request_shape":"%s"}' \
          "${GRIMOIRE_RECOGNITION_REFERENCE_MANIFEST_PATH:-}" \
          "${GRIMOIRE_RECOGNITION_CONFIDENCE_THRESHOLD:-}" \
          "${GRIMOIRE_RECOGNITION_RUNNER_UP_MARGIN:-}" \
          "$request_shape"
        ;;
      *)
        printf '{"status":"error"}'
        exit 1
        ;;
    esac
    """
  end

  defp runtime_script(:invalid_health) do
    """
    #!/bin/sh
    set -eu
    printf '{"status":"broken"}'
    """
  end

  defp runtime_script(:invalid_json) do
    """
    #!/bin/sh
    set -eu
    printf 'not-json'
    """
  end

  defp runtime_script(:slow) do
    """
    #!/bin/sh
    set -eu
    sleep 1
    printf '{"status":"match","oracle_card_id":"10000000-0000-0000-0000-000000000001","confidence":0.99}'
    """
  end
end
