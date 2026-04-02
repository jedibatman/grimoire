defmodule Grimoire.Recognition.Runtime do
  @moduledoc """
  Behaviour for adapters that talk to the local recognition runtime.
  """

  alias Grimoire.Recognition.Request

  @type options :: [
          command: String.t() | nil,
          timeout_ms: pos_integer(),
          reference_manifest_path: String.t(),
          confidence_threshold: float(),
          runner_up_margin: float()
        ]

  @callback recognize(Request.t(), options()) :: {:ok, map()} | {:error, term()}
  @callback health(options()) :: :ok | {:error, term()}

  defmodule Stub do
    @moduledoc false
    @behaviour Grimoire.Recognition.Runtime

    @impl true
    def recognize(_request, _opts), do: {:error, :runtime_unavailable}

    @impl true
    def health(_opts), do: {:error, :runtime_unavailable}
  end

  defmodule SystemAdapter do
    @moduledoc false
    @behaviour Grimoire.Recognition.Runtime

    alias Grimoire.Recognition.Request

    @input_env "GSD_RECOGNITION_INPUT"
    @reference_manifest_env "GRIMOIRE_RECOGNITION_REFERENCE_MANIFEST_PATH"
    @confidence_threshold_env "GRIMOIRE_RECOGNITION_CONFIDENCE_THRESHOLD"
    @runner_up_margin_env "GRIMOIRE_RECOGNITION_RUNNER_UP_MARGIN"

    @impl true
    def recognize(%Request{} = request, opts) do
      with {:ok, command} <- fetch_command(opts),
           input <- Jason.encode!(Request.to_runtime_payload(request)) do
        run_command(command, ["recognize"], input, opts)
      end
    end

    @impl true
    def health(opts) do
      with {:ok, command} <- fetch_command(opts),
           {:ok, payload} <- run_command(command, ["health"], "{}", opts) do
        decode_health(payload)
      end
    end

    defp decode_health(payload) when is_map(payload) do
      case Map.get(payload, "status") || Map.get(payload, :status) do
        value when value in ["ok", :ok, "healthy", :healthy] -> :ok
        _other -> {:error, {:invalid_response, :invalid_health_payload}}
      end
    end

    defp decode_health(_payload), do: {:error, {:invalid_response, :invalid_health_payload}}

    defp fetch_command(opts) do
      opts
      |> Keyword.get(:command)
      |> resolve_command()
    end

    defp resolve_command(nil), do: {:error, :runtime_unavailable}

    defp resolve_command(command) when is_binary(command) do
      cond do
        Path.type(command) == :absolute and File.regular?(command) ->
          {:ok, command}

        String.contains?(command, "/") ->
          expanded = Path.expand(command)

          if File.regular?(expanded) do
            {:ok, expanded}
          else
            {:error, :runtime_unavailable}
          end

        executable = System.find_executable(command) ->
          {:ok, executable}

        true ->
          {:error, :runtime_unavailable}
      end
    end

    defp run_command(command, args, input, opts) do
      timeout_ms = Keyword.get(opts, :timeout_ms, 5_000)

      task =
        Task.async(fn ->
          System.cmd(
            "sh",
            ["-c", "printf '%s' \"$#{@input_env}\" | \"$@\"", "--", command | args],
            env: command_env(input, opts),
            stderr_to_stdout: true
          )
        end)

      case Task.yield(task, timeout_ms) || Task.shutdown(task, :brutal_kill) do
        {:ok, {output, 0}} ->
          decode_output(output)

        {:ok, {_output, exit_code}} ->
          {:error, {:runtime_failed, exit_code}}

        nil ->
          {:error, :timeout}
      end
    rescue
      ErlangError -> {:error, :runtime_unavailable}
      RuntimeError -> {:error, :runtime_unavailable}
    end

    defp command_env(input, opts) do
      [
        {@input_env, input},
        {@reference_manifest_env, Keyword.get(opts, :reference_manifest_path)},
        {@confidence_threshold_env, format_number(Keyword.get(opts, :confidence_threshold))},
        {@runner_up_margin_env, format_number(Keyword.get(opts, :runner_up_margin))}
      ]
      |> Enum.reject(fn {_key, value} -> is_nil(value) end)
    end

    defp format_number(value) when is_integer(value), do: Integer.to_string(value)
    defp format_number(value) when is_float(value), do: Float.to_string(value)
    defp format_number(_value), do: nil

    defp decode_output(output) when is_binary(output) do
      case String.trim(output) do
        "" ->
          {:error, {:invalid_response, :empty_output}}

        trimmed ->
          case Jason.decode(trimmed) do
            {:ok, payload} -> {:ok, payload}
            {:error, _reason} -> {:error, {:invalid_response, :invalid_json}}
          end
      end
    end
  end
end
