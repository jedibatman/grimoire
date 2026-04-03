defmodule Grimoire.Recognition.Result do
  @moduledoc """
  Structured recognition outcome returned from the local runtime.
  """

  @canonical_failure_reasons %{
    "degraded_quality" => "degraded_quality",
    "ambiguous_match" => "ambiguous_match",
    "framing_failure" => "framing_failure",
    "low_confidence" => "degraded_quality"
  }

  @enforce_keys [:status]
  defstruct [:status, :oracle_card_id, :name, :confidence, :failure_reason, :message, raw: %{}]

  @type status :: :match | :no_match

  @type t :: %__MODULE__{
          status: status(),
          oracle_card_id: String.t() | nil,
          name: String.t() | nil,
          confidence: float() | nil,
          failure_reason: String.t() | nil,
          message: String.t() | nil,
          raw: map()
        }

  @doc """
  Normalizes a runtime JSON payload into a stable result struct.
  """
  @spec from_runtime_payload(map()) :: {:ok, t()} | {:error, {:invalid_response, atom()}}
  def from_runtime_payload(payload) when is_map(payload) do
    case fetch_status(payload) do
      :match -> decode_match(payload)
      :no_match -> decode_no_match(payload)
      _other -> {:error, {:invalid_response, :unknown_status}}
    end
  end

  def from_runtime_payload(_payload), do: {:error, {:invalid_response, :not_a_map}}

  defp decode_match(payload) do
    oracle_card_id = fetch_string(payload, "oracle_card_id")
    confidence = fetch_number(payload, "confidence")

    if is_nil(oracle_card_id) or is_nil(confidence) do
      {:error, {:invalid_response, :invalid_match_payload}}
    else
      {:ok,
       %__MODULE__{
         status: :match,
         oracle_card_id: oracle_card_id,
         name: fetch_string(payload, "name"),
         confidence: confidence,
         raw: payload
       }}
    end
  end

  defp decode_no_match(payload) do
    case fetch_failure_reason(payload) do
      {:ok, failure_reason} ->
        {:ok,
         %__MODULE__{
           status: :no_match,
           oracle_card_id: fetch_string(payload, "oracle_card_id"),
           name: fetch_string(payload, "name"),
           failure_reason: failure_reason,
           message: fetch_string(payload, "message"),
           confidence: fetch_number(payload, "confidence"),
           raw: payload
         }}

      :error ->
        {:error, {:invalid_response, :invalid_no_match_payload}}

      {:error, reason} ->
        {:error, {:invalid_response, reason}}
    end
  end

  defp fetch_failure_reason(payload) do
    case fetch_string(payload, "failure_reason") || fetch_string(payload, "reason") do
      nil -> :error
      failure_reason -> normalize_failure_reason(failure_reason)
    end
  end

  defp normalize_failure_reason(failure_reason) do
    case Map.fetch(@canonical_failure_reasons, failure_reason) do
      {:ok, canonical_reason} -> {:ok, canonical_reason}
      :error -> {:error, :unknown_failure_reason}
    end
  end

  defp fetch_status(payload) do
    case fetch_value(payload, "status") do
      value when value in ["match", :match] -> :match
      value when value in ["no_match", :no_match] -> :no_match
      _other -> nil
    end
  end

  defp fetch_string(payload, key) do
    case fetch_value(payload, key) do
      value when is_binary(value) and value != "" -> value
      _other -> nil
    end
  end

  defp fetch_number(payload, key) do
    case fetch_value(payload, key) do
      value when is_float(value) -> value
      value when is_integer(value) -> value / 1
      _other -> nil
    end
  end

  defp fetch_value(payload, key) do
    Map.get(payload, key) || Map.get(payload, String.to_atom(key))
  end
end
