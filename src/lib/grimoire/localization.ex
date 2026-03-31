defmodule Grimoire.Localization do
  @moduledoc """
  Locale resolution and user-facing date/currency formatting.
  """

  alias Decimal, as: D

  @supported_locales ["en-US", "en-GB"]
  @default_locale "en-US"
  @en_gb_regions MapSet.new(~w(GB IE AU NZ ZA))
  @month_abbr ~w(Jan Feb Mar Apr May Jun Jul Aug Sep Oct Nov Dec)

  @doc """
  Returns the supported user-selectable locales.
  """
  def supported_locales, do: @supported_locales

  @doc """
  Returns the application default locale.
  """
  def default_locale, do: @default_locale

  @doc """
  Normalizes a locale string into a supported locale when possible.
  """
  def normalize_locale(locale) when is_binary(locale) do
    locale
    |> String.trim()
    |> String.replace("_", "-")
    |> normalize_locale_tag()
  end

  def normalize_locale(_locale), do: nil

  @doc """
  Returns whether the given locale is supported.
  """
  def valid_locale?(locale), do: normalize_locale(locale) in @supported_locales

  @doc """
  Resolves the current locale from a user preference, session value, and
  `Accept-Language` header.
  """
  def resolve_locale(user_locale, session_locale, accept_language) do
    normalize_locale(user_locale) ||
      normalize_locale(session_locale) ||
      accept_language_locale(accept_language) ||
      @default_locale
  end

  @doc """
  Resolves a locale from an `Accept-Language` header.
  """
  def accept_language_locale(header) when is_binary(header) do
    header
    |> String.split(",")
    |> Enum.map(&String.trim/1)
    |> Enum.map(&parse_language_range/1)
    |> Enum.sort_by(fn {_tag, quality} -> quality end, :desc)
    |> Enum.find_value(fn {tag, _quality} -> map_accept_language_tag(tag) end)
  end

  def accept_language_locale(_header), do: nil

  @doc """
  Formats a `Date` for display in the given locale.
  """
  def format_date(date, locale \\ @default_locale)

  def format_date(nil, _locale), do: nil

  def format_date(%Date{} = date, locale) do
    locale = normalize_locale(locale) || @default_locale
    month = Enum.at(@month_abbr, date.month - 1)

    case locale do
      "en-GB" -> "#{pad_day(date.day)} #{month} #{date.year}"
      _other -> "#{month} #{pad_day(date.day)}, #{date.year}"
    end
  end

  @doc """
  Formats a `DateTime` for display in the given locale.
  """
  def format_datetime(datetime, locale \\ @default_locale)

  def format_datetime(nil, _locale), do: nil

  def format_datetime(%DateTime{} = datetime, locale) do
    locale = normalize_locale(locale) || @default_locale
    date = format_date(DateTime.to_date(datetime), locale)
    time = format_time(datetime, locale)
    zone = zone_label(datetime)

    Enum.join([date, time, zone], " ")
  end

  @doc """
  Formats a source-currency value for display in the given locale.
  """
  def format_currency(value, currency, locale \\ @default_locale)

  def format_currency(nil, _currency, _locale), do: nil

  def format_currency(%D{} = value, currency, locale)
      when currency in ["USD", "EUR"] do
    locale = normalize_locale(locale) || @default_locale
    formatted_value = format_decimal(value, 2)
    prefix = currency_prefix(currency, locale)
    "#{prefix}#{formatted_value}"
  end

  def format_currency(value, currency, locale) when is_binary(value) do
    format_currency(D.new(value), currency, locale)
  end

  def format_currency(value, :usd, locale), do: format_currency(value, "USD", locale)
  def format_currency(value, :eur, locale), do: format_currency(value, "EUR", locale)

  @doc """
  Chooses the preferred source currency for market-price display in the given
  locale from the available source currencies.
  """
  def preferred_currency(locale, available_currencies) when is_list(available_currencies) do
    available =
      available_currencies
      |> Enum.map(&normalize_currency/1)
      |> Enum.reject(&is_nil/1)
      |> MapSet.new()

    locale
    |> currency_preference()
    |> Enum.find(&MapSet.member?(available, &1))
  end

  defp parse_language_range(range) do
    case String.split(range, ";q=") do
      [tag, quality] -> {tag, parse_quality(quality)}
      [tag] -> {tag, 1.0}
    end
  end

  defp parse_quality(quality) do
    case Float.parse(quality) do
      {value, _rest} -> value
      :error -> 0.0
    end
  end

  defp map_accept_language_tag(tag) do
    normalized = normalize_locale(tag)

    cond do
      normalized in @supported_locales ->
        normalized

      String.starts_with?(String.downcase(tag), "en-") ->
        region =
          tag
          |> String.replace("_", "-")
          |> String.split("-")
          |> Enum.at(1)
          |> to_string()
          |> String.upcase()

        if MapSet.member?(@en_gb_regions, region), do: "en-GB", else: "en-US"

      String.downcase(String.trim(tag)) == "en" ->
        "en-US"

      true ->
        nil
    end
  end

  defp normalize_locale_tag(locale) do
    parts =
      locale
      |> String.downcase()
      |> String.split("-", parts: 2)

    case parts do
      ["en", "us"] -> "en-US"
      ["en", "gb"] -> "en-GB"
      _other -> nil
    end
  end

  defp format_time(datetime, "en-GB") do
    "#{pad_two(datetime.hour)}:#{pad_two(datetime.minute)}"
  end

  defp format_time(datetime, _locale) do
    {hour, meridiem} =
      case datetime.hour do
        0 -> {12, "AM"}
        hour when hour < 12 -> {hour, "AM"}
        12 -> {12, "PM"}
        hour -> {hour - 12, "PM"}
      end

    "#{hour}:#{pad_two(datetime.minute)} #{meridiem}"
  end

  defp zone_label(%DateTime{utc_offset: 0, std_offset: 0}), do: "UTC"
  defp zone_label(%DateTime{zone_abbr: zone_abbr}) when is_binary(zone_abbr), do: zone_abbr
  defp zone_label(_datetime), do: nil

  defp currency_preference(locale) do
    case normalize_locale(locale) || @default_locale do
      "en-GB" -> ["EUR", "USD"]
      _other -> ["USD", "EUR"]
    end
  end

  defp currency_prefix("USD", "en-GB"), do: "US$"
  defp currency_prefix("USD", _locale), do: "$"
  defp currency_prefix("EUR", _locale), do: "€"

  defp normalize_currency(currency) when currency in ["USD", "EUR"], do: currency
  defp normalize_currency(:usd), do: "USD"
  defp normalize_currency(:eur), do: "EUR"
  defp normalize_currency(_currency), do: nil

  defp format_decimal(%D{} = value, scale) do
    negative? = D.compare(value, D.new(0)) == :lt
    rounded = value |> D.abs() |> D.round(scale)
    scale_factor = trunc(:math.pow(10, scale))
    scaled_int = rounded |> D.mult(D.new(scale_factor)) |> D.round(0) |> D.to_integer()
    whole = div(scaled_int, scale_factor) |> Integer.to_string() |> add_group_separators()

    fraction =
      rem(scaled_int, scale_factor) |> Integer.to_string() |> String.pad_leading(scale, "0")

    prefix = if negative?, do: "-", else: ""
    "#{prefix}#{whole}.#{fraction}"
  end

  defp add_group_separators(digits) do
    digits
    |> String.graphemes()
    |> Enum.reverse()
    |> Enum.chunk_every(3)
    |> Enum.map(&Enum.reverse/1)
    |> Enum.reverse()
    |> Enum.map_join(",", &Enum.join/1)
  end

  defp pad_day(day), do: Integer.to_string(day)
  defp pad_two(value), do: Integer.to_string(value) |> String.pad_leading(2, "0")
end
