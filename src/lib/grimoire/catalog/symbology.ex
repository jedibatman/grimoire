defmodule Grimoire.Catalog.Symbology do
  @moduledoc """
  Loads and exposes a committed local copy of Scryfall symbology metadata.

  The catalog UI uses this seed to render MTG mana and card symbols without
  depending on live API lookups during normal browsing.
  """

  @cache_key {__MODULE__, :symbol_map}

  @doc """
  Returns the committed symbology seed path.
  """
  def seed_path do
    Application.get_env(:grimoire, __MODULE__)[:seed_path] ||
      Path.expand("../../../priv/catalog/mtg/symbology_seed.json", __DIR__)
  end

  @doc """
  Returns all committed symbol definitions keyed by their Scryfall symbol token.
  """
  def symbol_map do
    case :persistent_term.get(@cache_key, :undefined) do
      :undefined ->
        map =
          seed_path()
          |> File.read!()
          |> Jason.decode!()
          |> Map.new(fn symbol -> {symbol["symbol"], symbol} end)

        :persistent_term.put(@cache_key, map)
        map

      map ->
        map
    end
  end

  @doc """
  Looks up a single symbol definition by its Scryfall symbol token.
  """
  def lookup(symbol) when is_binary(symbol) do
    Map.get(symbol_map(), symbol)
  end

  @doc """
  Returns normalized metadata for a single Scryfall symbol token.
  """
  def token(symbol) when is_binary(symbol) do
    Map.merge(
      %{
        "symbol" => symbol,
        "svg_uri" => nil,
        "english" => symbol,
        "represents_mana" => true,
        "cmc" => nil
      },
      lookup(symbol) || %{}
    )
  end

  @doc """
  Converts a mana-cost string such as `{2}{U}{R}` into ordered symbol metadata.
  """
  def mana_symbols(nil), do: []

  def mana_symbols(value) when is_binary(value) do
    Regex.scan(~r/\{[^}]+\}/, value)
    |> List.flatten()
    |> Enum.map(&token/1)
  end

  @doc """
  Splits rules text into inline text and symbol segments.
  """
  def inline_segments(nil), do: []

  def inline_segments(value) when is_binary(value) do
    ~r/(\{[^}]+\})/
    |> Regex.split(value, include_captures: true, trim: true)
    |> Enum.map(&inline_segment/1)
  end

  @doc """
  Clears the in-memory cache so freshly written symbology seeds are reloaded.
  """
  def reload! do
    :persistent_term.erase(@cache_key)
    symbol_map()
  end

  defp inline_segment("{" <> _rest = symbol) do
    %{kind: :symbol, token: token(symbol)}
  end

  defp inline_segment(text) do
    %{kind: :text, text: text}
  end
end
