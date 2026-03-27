defmodule GrimoireWeb.CatalogComponents do
  @moduledoc """
  Shared UI components for the MTG catalog experience.
  """

  use GrimoireWeb, :html

  attr :tokens, :list, default: []
  attr :size, :string, default: "sm"
  attr :class, :string, default: nil

  @doc """
  Renders MTG mana symbols from Scryfall symbology metadata.
  """
  def mana_symbols(assigns) do
    assigns =
      assign(assigns, :size_classes, mana_size_classes(assigns.size))

    ~H"""
    <span class={["inline-flex flex-wrap items-center gap-1", @class]}>
      <span
        :for={token <- @tokens}
        class={[
          "inline-flex shrink-0 items-center justify-center overflow-hidden rounded-full",
          @size_classes.container
        ]}
        title={token["english"]}
      >
        <img
          :if={token["svg_uri"]}
          src={token["svg_uri"]}
          alt={token["english"] || token["symbol"]}
          class={["block object-contain", @size_classes.image]}
          loading="lazy"
        />
        <span
          :if={!token["svg_uri"]}
          class={[
            "inline-flex items-center justify-center rounded-full border border-base-300 bg-base-200 font-semibold",
            @size_classes.fallback
          ]}
        >
          {String.replace(token["symbol"], ~r/[{}]/, "")}
        </span>
      </span>
    </span>
    """
  end

  attr :paragraphs, :list, required: true
  attr :class, :string, default: nil

  @doc """
  Renders Scryfall rules text with inline symbol support.
  """
  def symbolized_paragraphs(assigns) do
    ~H"""
    <div class={["space-y-3 text-sm leading-7 text-base-content/78", @class]}>
      <p :for={paragraph <- @paragraphs} class="flex flex-wrap items-center gap-x-0.5 gap-y-1">
        <span :for={segment <- paragraph}>
          <span :if={segment.kind == :text}>{segment.text}</span>
          <.mana_symbols
            :if={segment.kind == :symbol}
            tokens={[segment.token]}
            size="inline"
            class="align-middle"
          />
        </span>
      </p>
    </div>
    """
  end

  attr :icon_svg_uri, :string, default: nil
  attr :set_code, :string, required: true
  attr :rarity, :string, default: nil
  attr :size, :string, default: "sm"
  attr :class, :string, default: nil

  @doc """
  Renders a compact set-icon badge with rarity-aware framing.
  """
  def set_badge(assigns) do
    assigns =
      assigns
      |> assign(:size_classes, set_badge_size_classes(assigns.size))
      |> assign(:rarity_classes, rarity_ring_classes(assigns.rarity))

    ~H"""
    <span class={[
      "inline-flex shrink-0 items-center justify-center rounded-lg bg-white shadow-sm ring-1 ring-black/6",
      @size_classes.container,
      @rarity_classes,
      @class
    ]}>
      <img
        :if={@icon_svg_uri}
        src={@icon_svg_uri}
        alt={"#{String.upcase(@set_code)} set icon"}
        class={["object-contain", @size_classes.image]}
        loading="lazy"
      />
      <span
        :if={!@icon_svg_uri}
        class={["font-semibold uppercase text-slate-600", @size_classes.fallback]}
      >
        {String.upcase(@set_code)}
      </span>
    </span>
    """
  end

  attr :colors, :list, default: []
  attr :class, :string, default: nil

  @doc """
  Renders compact color-identity chips.
  """
  def color_identity(assigns) do
    ~H"""
    <span class={["inline-flex flex-wrap gap-1.5", @class]}>
      <span
        :for={color <- normalize_colors(@colors)}
        class={[
          "inline-flex min-w-7 items-center justify-center rounded-lg border px-2 py-1 text-[0.65rem] font-semibold uppercase tracking-[0.18em]",
          color_chip_classes(color)
        ]}
      >
        {color}
      </span>
    </span>
    """
  end

  defp mana_size_classes("xs") do
    %{container: "h-4 w-4", image: "h-4 w-4", fallback: "h-4 min-w-4 px-1 text-[0.55rem]"}
  end

  defp mana_size_classes("inline") do
    %{
      container: "h-[1.05rem] w-[1.05rem] align-[-0.15rem]",
      image: "h-[1.05rem] w-[1.05rem]",
      fallback: "h-[1.05rem] min-w-[1.05rem] px-0.5 text-[0.55rem]"
    }
  end

  defp mana_size_classes("lg") do
    %{container: "h-6 w-6", image: "h-6 w-6", fallback: "h-6 min-w-6 px-1.5 text-[0.7rem]"}
  end

  defp mana_size_classes(_) do
    %{container: "h-5 w-5", image: "h-5 w-5", fallback: "h-5 min-w-5 px-1 text-[0.6rem]"}
  end

  defp set_badge_size_classes("lg") do
    %{container: "h-9 w-9", image: "h-4.5 w-4.5", fallback: "text-[0.5rem]"}
  end

  defp set_badge_size_classes(_) do
    %{container: "h-7 w-7", image: "h-4 w-4", fallback: "text-[0.45rem]"}
  end

  defp rarity_ring_classes("common"), do: "ring-stone-300 shadow-stone-200/60"
  defp rarity_ring_classes("uncommon"), do: "ring-emerald-300 shadow-emerald-200/60"
  defp rarity_ring_classes("rare"), do: "ring-amber-300 shadow-amber-200/60"
  defp rarity_ring_classes("mythic"), do: "ring-rose-300 shadow-rose-200/60"
  defp rarity_ring_classes("special"), do: "ring-violet-300 shadow-violet-200/60"
  defp rarity_ring_classes(_), do: "ring-base-300 shadow-base-200/60"

  defp normalize_colors([]), do: ["C"]
  defp normalize_colors(colors), do: colors

  defp color_chip_classes("W"), do: "border-amber-300/60 bg-amber-100/80 text-amber-900"
  defp color_chip_classes("U"), do: "border-sky-300/60 bg-sky-100/80 text-sky-900"
  defp color_chip_classes("B"), do: "border-slate-400/60 bg-slate-200/85 text-slate-900"
  defp color_chip_classes("R"), do: "border-rose-300/60 bg-rose-100/80 text-rose-900"
  defp color_chip_classes("G"), do: "border-emerald-300/60 bg-emerald-100/80 text-emerald-900"
  defp color_chip_classes(_), do: "border-base-300 bg-base-200 text-base-content/80"
end
