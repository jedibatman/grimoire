defmodule Grimoire.Recognition do
  @moduledoc """
  Public boundary for upload-based card recognition.

  This module validates recognition requests, dispatches them through the
  configured runtime adapter, and normalizes the runtime response into a stable
  Phoenix-side result struct.
  """

  alias __MODULE__.{Error, Request, Result, Runtime}

  @default_timeout_ms 5_000

  @type option ::
          {:adapter, module()}
          | {:command, String.t() | nil}
          | {:timeout_ms, pos_integer()}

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
         {:ok, raw_result} <- runtime_adapter(opts).recognize(request, runtime_options(opts)),
         {:ok, result} <- Result.from_runtime_payload(raw_result) do
      {:ok, result}
    else
      {:error, %Error{} = error} ->
        {:error, error}

      {:error, {:invalid_request, reason}} ->
        {:error, invalid_request_error(reason)}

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
    case runtime_adapter(opts).health(runtime_options(opts)) do
      :ok -> :ok
      {:error, :runtime_unavailable} -> {:error, runtime_unavailable_error()}
      {:error, :timeout} -> {:error, timeout_error()}
      {:error, {:runtime_failed, exit_code}} -> {:error, runtime_failed_error(exit_code)}
      {:error, {:invalid_response, reason}} -> {:error, invalid_response_error(reason)}
    end
  end

  defp runtime_adapter(opts) do
    Keyword.get(opts, :adapter) || recognition_config()[:adapter] || Runtime.Stub
  end

  defp runtime_options(opts) do
    [
      command: Keyword.get(opts, :command, recognition_config()[:command]),
      timeout_ms:
        Keyword.get(opts, :timeout_ms, recognition_config()[:timeout_ms] || @default_timeout_ms)
    ]
  end

  defp recognition_config do
    Application.get_env(:grimoire, __MODULE__, [])
  end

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

  defp runtime_unavailable_error do
    %Error{
      reason: :runtime_unavailable,
      message: "Recognition runtime is unavailable.",
      details: %{}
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
