defmodule GrimoireWeb.CatalogComponents do
  @moduledoc """
  Shared UI components for the MTG catalog experience.
  """

  use GrimoireWeb, :html

  attr :tokens, :list, default: []
  attr :size, :string, default: "sm"
  attr :class, :string, default: nil
  attr :wrap, :boolean, default: true

  @doc """
  Renders MTG mana symbols from Scryfall symbology metadata.
  """
  def mana_symbols(assigns) do
    assigns =
      assign(assigns, :size_classes, mana_size_classes(assigns.size))

    ~H"""
    <span class={[
      "inline-flex items-center gap-1",
      @wrap && "flex-wrap",
      !@wrap && "flex-nowrap whitespace-nowrap",
      @class
    ]}>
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

  attr :lines, :list, required: true
  attr :class, :string, default: nil

  @doc """
  Renders Scryfall rules text with inline symbol support.
  """
  def symbolized_paragraphs(assigns) do
    ~H"""
    <div class={["space-y-1.5 text-sm leading-6 text-base-content/80", @class]}>
      <div
        :for={line <- @lines}
        class={["flex flex-wrap items-center gap-x-0.5 gap-y-1", line.blank? && "min-h-3"]}
      >
        <span :for={segment <- line.segments}>
          <span :if={segment.kind == :text}>{segment.text}</span>
          <.mana_symbols
            :if={segment.kind == :symbol}
            tokens={[segment.token]}
            size="inline"
            class="align-middle"
          />
        </span>
      </div>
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
      "inline-flex shrink-0 items-center justify-center overflow-hidden shadow-sm",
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

  attr :tokens, :list, default: []
  attr :label, :string, default: nil
  attr :size, :string, default: "sm"
  attr :class, :string, default: nil
  attr :wrap, :boolean, default: false

  @doc """
  Renders compact color-identity symbol strips.
  """
  def color_identity(assigns) do
    ~H"""
    <span class={["inline-flex items-center gap-2", @class]}>
      <span
        :if={@label}
        class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/50"
      >
        {@label}
      </span>
      <.mana_symbols tokens={@tokens} size={@size} wrap={@wrap} />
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
    %{container: "rounded-[0.65rem] px-1 py-1", image: "h-7 w-7", fallback: "text-[0.65rem]"}
  end

  defp set_badge_size_classes(_) do
    %{
      container: "rounded-[0.55rem] px-[0.38rem] py-[0.38rem]",
      image: "h-[1.35rem] w-[1.35rem]",
      fallback: "text-[0.58rem]"
    }
  end

  defp rarity_ring_classes("common"),
    do:
      "bg-[linear-gradient(180deg,rgba(248,244,236,0.98),rgba(224,215,199,0.98))] text-stone-900 shadow-[inset_0_1px_0_rgba(255,255,255,0.85),0_4px_10px_rgba(15,23,42,0.12)]"

  defp rarity_ring_classes("uncommon"),
    do:
      "bg-[linear-gradient(180deg,rgba(245,247,250,0.98),rgba(191,199,210,0.98))] text-slate-900 shadow-[inset_0_1px_0_rgba(255,255,255,0.8),0_4px_10px_rgba(100,116,139,0.18)]"

  defp rarity_ring_classes("rare"),
    do:
      "bg-[linear-gradient(180deg,rgba(255,244,184,0.98),rgba(210,154,45,0.98))] text-amber-950 shadow-[inset_0_1px_0_rgba(255,255,255,0.78),0_4px_10px_rgba(180,83,9,0.18)]"

  defp rarity_ring_classes("mythic"),
    do:
      "bg-[linear-gradient(180deg,rgba(255,211,152,0.98),rgba(191,94,32,0.98))] text-orange-950 shadow-[inset_0_1px_0_rgba(255,255,255,0.72),0_4px_10px_rgba(154,52,18,0.2)]"

  defp rarity_ring_classes("special"),
    do:
      "bg-[linear-gradient(180deg,rgba(224,206,255,0.98),rgba(119,88,171,0.98))] text-violet-950 shadow-[inset_0_1px_0_rgba(255,255,255,0.7),0_4px_10px_rgba(88,28,135,0.2)]"

  defp rarity_ring_classes(_),
    do:
      "bg-[linear-gradient(180deg,rgba(236,240,246,0.98),rgba(199,207,219,0.98))] text-slate-900 shadow-[inset_0_1px_0_rgba(255,255,255,0.75),0_4px_10px_rgba(148,163,184,0.16)]"
end
