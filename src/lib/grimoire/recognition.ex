defmodule Grimoire.Recognition do
  @moduledoc """
  Public boundary for upload-based card recognition.

  This module validates recognition requests, dispatches them through the
  configured runtime adapter, and normalizes the runtime response into a stable
  Phoenix-side result struct.
  """

  alias __MODULE__.{Error, Request, Result, Runtime}

  @default_timeout_ms 5_000

  @type runtime_option ::
          {:command, String.t() | nil}
          | {:timeout_ms, pos_integer()}
          | {:reference_manifest_path, String.t()}
          | {:confidence_threshold, number()}
          | {:runner_up_margin, number()}

  @type option :: {:adapter, module()} | runtime_option

  @type options :: [option()]

  defmodule Error do
    @moduledoc """
    Structured, redacted error returned by the recognition boundary.
    """

    @enforce_keys [:reason, :message]
    defstruct [:reason, :message, details: %{}]

    @type reason ::
            :invalid_request
            | :runtime_unavailable
            | :timeout
            | :invalid_response
            | :runtime_failed

    @type t :: %__MODULE__{
            reason: reason(),
            message: String.t(),
            details: map()
          }
  end

  @doc """
  Submits an uploaded image to the configured recognition runtime.
  """
  @spec recognize(Request.t() | map() | keyword(), options()) ::
          {:ok, Result.t()} | {:error, Error.t()}
  def recognize(request_or_attrs, opts \\ []) do
    with {:ok, request} <- Request.new(request_or_attrs),
         {:ok, runtime_opts} <- runtime_options(opts),
         {:ok, raw_result} <- runtime_adapter(opts).recognize(request, runtime_opts),
         {:ok, result} <- Result.from_runtime_payload(raw_result) do
      {:ok, result}
    else
      {:error, %Error{} = error} ->
        {:error, error}

      {:error, {:invalid_request, reason}} ->
        {:error, invalid_request_error(reason)}

      {:error, {:invalid_runtime_option, option}} ->
        {:error, runtime_unavailable_error(%{option: option})}

      {:error, :runtime_unavailable} ->
        {:error, runtime_unavailable_error()}

      {:error, :timeout} ->
        {:error, timeout_error()}

      {:error, {:runtime_failed, exit_code}} ->
        {:error, runtime_failed_error(exit_code)}

      {:error, {:invalid_response, reason}} ->
        {:error, invalid_response_error(reason)}
    end
  end

  @doc """
  Checks whether the configured recognition runtime is reachable.
  """
  @spec health(options()) :: :ok | {:error, Error.t()}
  def health(opts \\ []) do
    case runtime_options(opts) do
      {:ok, runtime_opts} ->
        case runtime_adapter(opts).health(runtime_opts) do
          :ok -> :ok
          {:error, :runtime_unavailable} -> {:error, runtime_unavailable_error()}
          {:error, :timeout} -> {:error, timeout_error()}
          {:error, {:runtime_failed, exit_code}} -> {:error, runtime_failed_error(exit_code)}
          {:error, {:invalid_response, reason}} -> {:error, invalid_response_error(reason)}
        end

      {:error, {:invalid_runtime_option, option}} ->
        {:error, runtime_unavailable_error(%{option: option})}
    end
  end

  defp runtime_adapter(opts) do
    Keyword.get(opts, :adapter) || recognition_config()[:adapter] || Runtime.Stub
  end

  defp runtime_options(opts) do
    config = recognition_config()

    with {:ok, command} <- normalize_command(Keyword.get(opts, :command, config[:command])),
         {:ok, timeout_ms} <-
           normalize_timeout_ms(
             Keyword.get(opts, :timeout_ms, config[:timeout_ms] || @default_timeout_ms)
           ),
         {:ok, reference_manifest_path} <-
           normalize_reference_manifest_path(
             Keyword.get(opts, :reference_manifest_path, config[:reference_manifest_path])
           ),
         {:ok, confidence_threshold} <-
           normalize_unit_interval(
             Keyword.get(opts, :confidence_threshold, config[:confidence_threshold]),
             :confidence_threshold
           ),
         {:ok, runner_up_margin} <-
           normalize_unit_interval(
             Keyword.get(opts, :runner_up_margin, config[:runner_up_margin]),
             :runner_up_margin
           ) do
      {:ok,
       [
         command: command,
         timeout_ms: timeout_ms,
         reference_manifest_path: reference_manifest_path,
         confidence_threshold: confidence_threshold,
         runner_up_margin: runner_up_margin
       ]}
    end
  end

  defp recognition_config do
    Application.get_env(:grimoire, __MODULE__, [])
  end

  defp normalize_command(nil), do: {:ok, nil}

  defp normalize_command(value) when is_binary(value) do
    command = String.trim(value)

    cond do
      command == "" ->
        {:error, {:invalid_runtime_option, :command}}

      String.contains?(command, "/") ->
        {:ok, Path.expand(command)}

      true ->
        {:ok, command}
    end
  end

  defp normalize_command(_value), do: {:error, {:invalid_runtime_option, :command}}

  defp normalize_timeout_ms(value) when is_integer(value) and value > 0, do: {:ok, value}
  defp normalize_timeout_ms(_value), do: {:error, {:invalid_runtime_option, :timeout_ms}}

  defp normalize_reference_manifest_path(value) when is_binary(value) do
    case String.trim(value) do
      "" ->
        {:error, {:invalid_runtime_option, :reference_manifest_path}}

      path ->
        expanded_path = Path.expand(path)

        if File.regular?(expanded_path) do
          {:ok, expanded_path}
        else
          {:error, {:invalid_runtime_option, :reference_manifest_path}}
        end
    end
  end

  defp normalize_reference_manifest_path(_value),
    do: {:error, {:invalid_runtime_option, :reference_manifest_path}}

  defp normalize_unit_interval(value, option) when is_integer(value) do
    normalize_unit_interval(value / 1, option)
  end

  defp normalize_unit_interval(value, _option)
       when is_float(value) and value >= 0.0 and value <= 1.0,
       do: {:ok, value}

  defp normalize_unit_interval(_value, option), do: {:error, {:invalid_runtime_option, option}}

  defp invalid_request_error(:missing_image_path) do
    %Error{
      reason: :invalid_request,
      message: "Recognition requires an uploaded image.",
      details: %{field: :image_path}
    }
  end

  defp invalid_request_error(:image_not_found) do
    %Error{
      reason: :invalid_request,
      message: "Recognition image is unavailable.",
      details: %{field: :image_path}
    }
  end

  defp invalid_request_error(:unsupported_mime_type) do
    %Error{
      reason: :invalid_request,
      message: "Recognition only accepts image uploads.",
      details: %{field: :mime_type}
    }
  end

  defp invalid_request_error(reason) do
    %Error{
      reason: :invalid_request,
      message: "Recognition request is invalid.",
      details: %{reason: reason}
    }
  end

  defp runtime_unavailable_error(details \\ %{}) do
    %Error{
      reason: :runtime_unavailable,
      message: "Recognition runtime is unavailable.",
      details: details
    }
  end

  defp timeout_error do
    %Error{
      reason: :timeout,
      message: "Recognition runtime timed out.",
      details: %{}
    }
  end

  defp runtime_failed_error(exit_code) do
    %Error{
      reason: :runtime_failed,
      message: "Recognition runtime failed before returning a valid result.",
      details: %{exit_code: exit_code}
    }
  end

  defp invalid_response_error(reason) do
    %Error{
      reason: :invalid_response,
      message: "Recognition runtime returned an invalid response.",
      details: %{reason: reason}
    }
  end
end
