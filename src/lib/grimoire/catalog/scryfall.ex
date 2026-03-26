defmodule Grimoire.Catalog.Scryfall do
  @moduledoc """
  Scryfall HTTP client and local bulk-file cache helpers.
  """

  @default_receive_timeout 30_000

  @doc """
  Fetches the metadata row for a bulk dataset type such as `default_cards`.
  """
  def fetch_bulk_dataset!(dataset_type) when is_binary(dataset_type) do
    response = Req.get!(bulk_data_url(), req_options())

    response.body["data"]
    |> Enum.find(&(Map.get(&1, "type") == dataset_type))
    |> case do
      nil ->
        raise "Scryfall bulk dataset #{inspect(dataset_type)} was not found"

      dataset ->
        dataset
    end
  end

  @doc """
  Ensures the given Scryfall bulk file exists in the local cache and returns its path.
  """
  def ensure_bulk_file!(%{"download_uri" => download_uri}) when is_binary(download_uri) do
    validate_https_url!(download_uri)

    cache_path =
      download_uri
      |> URI.parse()
      |> Map.fetch!(:path)
      |> Path.basename()
      |> then(&Path.join(cache_dir(), &1))

    if File.exists?(cache_path) do
      cache_path
    else
      File.mkdir_p!(Path.dirname(cache_path))

      temp_path = cache_path <> ".part"
      File.rm_rf(temp_path)

      download_uri
      |> Req.get!(Keyword.merge(req_options(), into: File.stream!(temp_path)))

      File.rename!(temp_path, cache_path)
      cache_path
    end
  end

  @doc """
  Returns the configured local bulk-cache directory.
  """
  def cache_dir do
    Application.get_env(:grimoire, __MODULE__)[:cache_dir] ||
      Path.join([System.user_home!(), ".cache", "grimoire", "catalog"])
  end

  defp bulk_data_url do
    base_url()
    |> URI.merge("/bulk-data")
    |> to_string()
  end

  defp req_options do
    [
      headers: [
        {"user-agent", user_agent()},
        {"accept", "application/json;q=0.9,*/*;q=0.8"}
      ],
      retry: false,
      receive_timeout: @default_receive_timeout
    ]
  end

  defp base_url do
    Application.get_env(:grimoire, __MODULE__)[:api_base_url] || "https://api.scryfall.com"
  end

  defp user_agent do
    Application.get_env(:grimoire, __MODULE__)[:user_agent] ||
      "Grimoire/0.1 (+https://github.com/jedibatman/grimoire)"
  end

  defp validate_https_url!(url) do
    case URI.parse(url) do
      %URI{scheme: "https"} -> :ok
      _ -> raise "Scryfall URLs must use HTTPS: #{inspect(url)}"
    end
  end
end
