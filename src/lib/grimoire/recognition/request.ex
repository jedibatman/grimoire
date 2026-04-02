defmodule Grimoire.Recognition.Request do
  @moduledoc """
  Validated request payload for a single recognition attempt.
  """

  @enforce_keys [:image_path]
  defstruct [:image_path, :mime_type, :source]

  @type t :: %__MODULE__{
          image_path: String.t(),
          mime_type: String.t() | nil,
          source: String.t() | nil
        }

  @doc """
  Builds and validates a recognition request.
  """
  @spec new(t() | map() | keyword()) :: {:ok, t()} | {:error, {:invalid_request, atom()}}
  def new(%__MODULE__{} = request), do: validate(request)

  def new(attrs) when is_list(attrs) do
    attrs
    |> Enum.into(%{})
    |> new()
  end

  def new(%{} = attrs) do
    request = %__MODULE__{
      image_path: attrs |> fetch_value(:image_path) |> normalize_string(),
      mime_type: attrs |> fetch_value(:mime_type) |> normalize_string(),
      source: attrs |> fetch_value(:source) |> normalize_source()
    }

    validate(request)
  end

  def new(_attrs), do: {:error, {:invalid_request, :missing_image_path}}

  @doc """
  Converts a validated request into the stable runtime JSON payload.
  """
  @spec to_runtime_payload(t()) :: map()
  def to_runtime_payload(%__MODULE__{} = request) do
    %{
      "image_path" => request.image_path,
      "mime_type" => request.mime_type,
      "source" => request.source
    }
    |> Enum.reject(fn {_key, value} -> is_nil(value) end)
    |> Map.new()
  end

  defp validate(%__MODULE__{image_path: nil}),
    do: {:error, {:invalid_request, :missing_image_path}}

  defp validate(%__MODULE__{image_path: image_path, mime_type: mime_type} = request) do
    expanded_path = Path.expand(image_path)

    cond do
      not File.regular?(expanded_path) ->
        {:error, {:invalid_request, :image_not_found}}

      is_binary(mime_type) and not String.starts_with?(mime_type, "image/") ->
        {:error, {:invalid_request, :unsupported_mime_type}}

      true ->
        {:ok, %{request | image_path: expanded_path}}
    end
  end

  defp fetch_value(attrs, key) do
    Map.get(attrs, key) || Map.get(attrs, Atom.to_string(key))
  end

  defp normalize_string(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_string(_value), do: nil

  defp normalize_source(value) when is_atom(value), do: Atom.to_string(value)
  defp normalize_source(value) when is_binary(value), do: normalize_string(value)
  defp normalize_source(_value), do: nil
end
