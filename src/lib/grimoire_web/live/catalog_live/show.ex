defmodule GrimoireWeb.CatalogLive.Show do
  @moduledoc """
  Detail UI for a single MTG Oracle card and its available local prints.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Catalog
  alias Grimoire.Catalog.Print

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-6">
        <section class="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
          <div class="space-y-2">
            <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
              Oracle card
            </p>
            <h1 class="font-serif text-4xl font-semibold tracking-tight text-base-content sm:text-5xl">
              {@oracle_card.name}
            </h1>
            <p :if={@oracle_card.face_names != []} class="text-sm text-base-content/60">
              {Enum.join(@oracle_card.face_names, " • ")}
            </p>
          </div>

          <div class="flex flex-wrap items-center gap-3">
            <.button navigate={back_path(@query_state)}>
              <.icon name="hero-arrow-left" /> Back to search
            </.button>
          </div>
        </section>

        <div class="grid gap-6 lg:grid-cols-[18rem_minmax(0,1fr)] lg:items-start">
          <section class="self-start rounded-[1.75rem] border border-base-300 bg-base-100 p-4 shadow-sm">
            <div class="space-y-3">
              <div class="flex items-center justify-between gap-3">
                <p class="text-xs font-semibold uppercase tracking-[0.25em] text-base-content/45">
                  Featured print
                </p>
                <span
                  :if={@featured_print}
                  class={[
                    "rounded-full border px-3 py-1 text-[0.7rem] font-semibold uppercase tracking-[0.2em]",
                    rarity_badge_classes(@featured_print.rarity)
                  ]}
                >
                  {format_label(@featured_print.rarity)}
                </span>
              </div>

              <button
                type="button"
                class="block w-full overflow-hidden rounded-[1.35rem] border border-base-300 bg-base-200 text-left transition hover:border-base-content/25 hover:shadow-md"
                phx-click="open_featured_modal"
              >
                <img
                  :if={featured_image_uri(@featured_print, @oracle_card)}
                  src={featured_image_uri(@featured_print, @oracle_card)}
                  alt={"#{@oracle_card.name} featured print image"}
                  class="w-full object-cover"
                  loading="lazy"
                />
                <div
                  :if={!featured_image_uri(@featured_print, @oracle_card)}
                  class="flex aspect-[5/7] items-center justify-center text-sm text-base-content/55"
                >
                  No image available
                </div>
              </button>

              <div :if={@featured_print} class="space-y-1 text-sm text-base-content/65">
                <p class="font-medium text-base-content">{@featured_print.set_name}</p>
                <p>
                  {String.upcase(@featured_print.set_code)} • #{@featured_print.collector_number}
                </p>
                <p>{format_release_date(@featured_print.released_at)}</p>
              </div>
            </div>
          </section>

          <section class="space-y-6">
            <section class="rounded-[1.75rem] border border-base-300 bg-base-100 p-6 shadow-sm">
              <div class="space-y-6">
                <div class="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
                  <div class="space-y-2">
                    <div class="flex flex-wrap items-center gap-2">
                      <h2 class="text-2xl font-semibold">{@oracle_card.name}</h2>
                      <span :if={mana_cost(@oracle_card)}>
                        <.mana_cost_tokens value={mana_cost(@oracle_card)} />
                      </span>
                    </div>
                    <p class="text-base text-base-content/75">
                      {type_line(@oracle_card) || "Type line unavailable"}
                    </p>
                  </div>

                  <div class="flex flex-wrap items-center gap-2">
                    <span
                      :for={color <- color_identity(@oracle_card)}
                      class="rounded-full border border-base-300 bg-base-200 px-3 py-1 text-xs font-semibold uppercase tracking-[0.2em]"
                    >
                      {color}
                    </span>
                    <span
                      :if={color_identity(@oracle_card) == []}
                      class="rounded-full border border-base-300 bg-base-200 px-3 py-1 text-xs font-semibold uppercase tracking-[0.2em]"
                    >
                      Colorless
                    </span>
                  </div>
                </div>

                <div class="grid gap-4 sm:grid-cols-3">
                  <div class="rounded-2xl border border-base-300 bg-base-200/60 p-4">
                    <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                      Mana value
                    </p>
                    <p class="mt-2 text-lg font-semibold">{mana_value(@oracle_card) || "—"}</p>
                  </div>
                  <div class="rounded-2xl border border-base-300 bg-base-200/60 p-4">
                    <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                      Featured set
                    </p>
                    <p class="mt-2 text-lg font-semibold">
                      {if @featured_print, do: String.upcase(@featured_print.set_code), else: "—"}
                    </p>
                  </div>
                  <div class="rounded-2xl border border-base-300 bg-base-200/60 p-4">
                    <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                      Rarity
                    </p>
                    <p class="mt-2 text-lg font-semibold">
                      {if @featured_print, do: format_label(@featured_print.rarity), else: "—"}
                    </p>
                  </div>
                </div>

                <div :if={oracle_text(@oracle_card) != []} class="space-y-3">
                  <h3 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/45">
                    Oracle text
                  </h3>
                  <div class="space-y-3 text-sm leading-7 text-base-content/78">
                    <p :for={paragraph <- oracle_text(@oracle_card)}>{paragraph}</p>
                  </div>
                </div>

                <div :if={keywords(@oracle_card) != []} class="space-y-3">
                  <h3 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/45">
                    Mechanics
                  </h3>
                  <div class="flex flex-wrap gap-2">
                    <span
                      :for={keyword <- keywords(@oracle_card)}
                      class="rounded-full border border-primary/20 bg-primary/10 px-3 py-1 text-sm font-medium text-primary"
                    >
                      {keyword}
                    </span>
                  </div>
                </div>
              </div>
            </section>

            <section class="rounded-[1.75rem] border border-base-300 bg-base-100 p-6 shadow-sm">
              <div class="space-y-1">
                <h2 class="text-lg font-semibold">Standard-family printings</h2>
                <p class="text-sm text-base-content/70">
                  These printings belong to a mainline Standard release or one of its linked child sets.
                </p>
              </div>

              <div
                :if={Enum.empty?(@grouped_prints.standard_family_prints)}
                class="mt-4 text-sm text-base-content/70"
              >
                No Standard-family printings are currently available in the local catalog.
              </div>

              <div
                :if={!Enum.empty?(@grouped_prints.standard_family_prints)}
                class="mt-4 space-y-3"
              >
                <.print_card
                  :for={print <- @grouped_prints.standard_family_prints}
                  print={print}
                  action_label={collection_action_label(@query_state)}
                  navigate_to={collection_path(print.id, @query_state)}
                />
              </div>
            </section>

            <section class="rounded-[1.75rem] border border-base-300 bg-base-100 p-6 shadow-sm">
              <div class="space-y-1">
                <h2 class="text-lg font-semibold">Other printings</h2>
                <p class="text-sm text-base-content/70">
                  Additional gameplay printings, promos, and supplemental reprints for the same card.
                </p>
              </div>

              <div
                :if={Enum.empty?(@grouped_prints.other_prints)}
                class="mt-4 text-sm text-base-content/70"
              >
                No additional gameplay printings were found in the local catalog.
              </div>

              <div :if={!Enum.empty?(@grouped_prints.other_prints)} class="mt-4 space-y-3">
                <.print_card
                  :for={print <- @grouped_prints.other_prints}
                  print={print}
                  action_label={collection_action_label(@query_state)}
                  navigate_to={collection_path(print.id, @query_state)}
                />
              </div>
            </section>

            <details
              :if={!Enum.empty?(@grouped_prints.special_prints)}
              class="rounded-[1.75rem] border border-base-300 bg-base-100 p-6 shadow-sm"
            >
              <summary class="cursor-pointer list-none">
                <div class="flex items-center justify-between gap-3">
                  <div>
                    <h2 class="text-lg font-semibold">Art and memorabilia</h2>
                    <p class="text-sm text-base-content/70">
                      Art series and non-gameplay special prints are tucked away here by default.
                    </p>
                  </div>
                  <span class="rounded-full border border-base-300 bg-base-200 px-3 py-1 text-xs font-semibold uppercase tracking-[0.2em] text-base-content/60">
                    {Enum.count(@grouped_prints.special_prints)}
                  </span>
                </div>
              </summary>

              <div class="mt-4 space-y-3">
                <.print_card
                  :for={print <- @grouped_prints.special_prints}
                  print={print}
                  action_label={collection_action_label(@query_state)}
                  navigate_to={collection_path(print.id, @query_state)}
                />
              </div>
            </details>
          </section>
        </div>
      </div>

      <dialog
        id="featured-print-modal"
        phx-hook="Dialog"
        data-open={to_string(@featured_modal_open?)}
        data-close-event="close_featured_modal"
        class="w-[min(92vw,58rem)] rounded-[2rem] border border-base-300 bg-base-100 p-0 text-base-content shadow-2xl backdrop:bg-black/75"
      >
        <div class="space-y-4 p-4 sm:p-6">
          <div class="flex items-start justify-between gap-4">
            <div>
              <p class="text-xs font-semibold uppercase tracking-[0.25em] text-base-content/45">
                Featured print
              </p>
              <h2 class="mt-2 text-xl font-semibold">{@oracle_card.name}</h2>
              <p :if={@featured_print} class="text-sm text-base-content/60">
                {@featured_print.set_name} • {String.upcase(@featured_print.set_code)} • #{@featured_print.collector_number}
              </p>
            </div>

            <button
              type="button"
              phx-click="close_featured_modal"
              class="btn btn-ghost btn-sm rounded-full"
              aria-label="Close enlarged image"
            >
              <.icon name="hero-x-mark-mini" class="size-5" />
            </button>
          </div>

          <img
            :if={featured_modal_image_uri(@featured_print, @oracle_card)}
            src={featured_modal_image_uri(@featured_print, @oracle_card)}
            alt={"#{@oracle_card.name} enlarged print image"}
            class="max-h-[78vh] w-full rounded-[1.5rem] object-contain"
          />
        </div>
      </dialog>
    </Layouts.app>
    """
  end

  attr :print, Print, required: true
  attr :action_label, :string, required: true
  attr :navigate_to, :string, required: true

  defp print_card(assigns) do
    ~H"""
    <div class="grid gap-4 rounded-[1.5rem] border border-base-300 bg-base-100 px-4 py-4 md:grid-cols-[4.5rem_minmax(0,1fr)_auto] md:items-center">
      <div class="w-[4.5rem] overflow-hidden rounded-2xl border border-base-300 bg-base-200">
        <img
          :if={print_thumbnail_uri(@print)}
          src={print_thumbnail_uri(@print)}
          alt={"#{@print.name} #{String.upcase(@print.set_code)} preview"}
          class="h-full w-full object-cover"
          loading="lazy"
        />
        <div
          :if={!print_thumbnail_uri(@print)}
          class="flex aspect-[5/7] items-center justify-center text-[0.7rem] text-base-content/50"
        >
          No image
        </div>
      </div>

      <div class="min-w-0 space-y-2">
        <div class="flex flex-wrap items-center gap-3">
          <span class={[
            "flex h-10 w-10 shrink-0 items-center justify-center rounded-xl bg-white shadow-sm ring-1 ring-black/5",
            rarity_badge_classes(@print.rarity)
          ]}>
            <img :if={@print.icon_svg_uri} src={@print.icon_svg_uri} alt="" class="h-6 w-6" />
            <span :if={!@print.icon_svg_uri} class="text-[0.65rem] font-semibold text-slate-600">
              {String.upcase(@print.set_code)}
            </span>
          </span>

          <div class="min-w-0 flex-1">
            <p class="truncate font-medium">{@print.set_name}</p>
            <p class="text-sm text-base-content/65">
              {String.upcase(@print.set_code)} • #{@print.collector_number} • {format_release_date(
                @print.released_at
              )}
            </p>
          </div>

          <span class={[
            "rounded-full border px-3 py-1 text-[0.7rem] font-semibold uppercase tracking-[0.18em]",
            rarity_badge_classes(@print.rarity)
          ]}>
            {format_label(@print.rarity)}
          </span>
        </div>

        <div class="space-y-1">
          <p class="text-sm font-medium text-base-content/90">
            {type_line(@print) || "Type line unavailable"}
          </p>
          <p :if={layout_label(@print) || @print.parent_set_code} class="text-xs text-base-content/55">
            {layout_label(@print)}
            <span :if={layout_label(@print) && @print.parent_set_code}> • </span>
            <span :if={@print.parent_set_code}>
              Child set of {String.upcase(@print.parent_set_code)}
            </span>
          </p>
        </div>
      </div>

      <div class="flex flex-wrap gap-2 md:justify-end">
        <.link
          :if={@print.scryfall_uri}
          href={@print.scryfall_uri}
          target="_blank"
          class="btn btn-outline btn-sm rounded-full"
        >
          Scryfall
        </.link>
        <.button variant="primary" navigate={@navigate_to} class="rounded-full">
          {@action_label}
        </.button>
      </div>
    </div>
    """
  end

  @impl true
  def mount(%{"id" => id} = params, _session, socket) do
    if Catalog.catalog_ready?() do
      oracle_card = Catalog.get_mtg_oracle_card!(id)
      grouped_prints = Catalog.list_grouped_mtg_prints(oracle_card)
      featured_print = find_featured_print(oracle_card, grouped_prints)

      {:ok,
       socket
       |> assign(:page_title, oracle_card.name)
       |> assign(:oracle_card, oracle_card)
       |> assign(:featured_print, featured_print)
       |> assign(:featured_modal_open?, false)
       |> assign(:grouped_prints, grouped_prints)
       |> assign(:query_state, build_query_state(params))}
    else
      {:ok,
       socket
       |> put_flash(:error, "The MTG catalog has not been synced yet.")
       |> push_navigate(to: ~p"/catalog/mtg/cards")}
    end
  end

  @impl true
  def handle_event("open_featured_modal", _params, socket) do
    {:noreply, assign(socket, :featured_modal_open?, true)}
  end

  @impl true
  def handle_event("close_featured_modal", _params, socket) do
    {:noreply, assign(socket, :featured_modal_open?, false)}
  end

  defp build_query_state(params) do
    %{
      q: normalize_value(params["q"]),
      sets: normalize_query_list(params["sets"], &String.upcase/1),
      rarities: normalize_query_list(params["rarities"], &String.downcase/1),
      colors: normalize_query_list(params["colors"], &String.upcase/1),
      types: normalize_query_list(params["types"], &String.downcase/1),
      return_to_card_id: normalize_value(params["return_to_card_id"]),
      return_to: normalize_value(params["return_to"])
    }
  end

  defp collection_action_label(%{return_to_card_id: nil}), do: "Add this print"
  defp collection_action_label(_query_state), do: "Use this print"

  defp collection_path(catalog_print_id, %{return_to_card_id: nil}) do
    ~p"/cards/new?#{%{catalog_print_id: catalog_print_id}}"
  end

  defp collection_path(catalog_print_id, %{return_to_card_id: card_id, return_to: return_to}) do
    params =
      %{catalog_print_id: catalog_print_id, return_to: return_to}
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/cards/#{card_id}/edit?#{params}"
  end

  defp back_path(query_state), do: ~p"/catalog/mtg/cards?#{query_state_params(query_state)}"

  defp query_state_params(query_state) do
    query_state
    |> Enum.reject(fn {_key, value} -> value in [nil, "", []] end)
    |> Map.new()
  end

  defp featured_image_uri(nil, oracle_card), do: featured_modal_image_uri(nil, oracle_card)

  defp featured_image_uri(%Print{} = print, _oracle_card) do
    get_in(print.payload, ["image_uris", "normal"]) ||
      get_in(print.payload, ["image_uris", "large"]) ||
      first_face_image_uri(print.payload)
  end

  defp featured_modal_image_uri(nil, oracle_card) do
    get_in(oracle_card.payload, ["image_uris", "large"]) ||
      get_in(oracle_card.payload, ["image_uris", "normal"]) ||
      first_face_image_uri(oracle_card.payload)
  end

  defp featured_modal_image_uri(%Print{} = print, _oracle_card) do
    get_in(print.payload, ["image_uris", "large"]) ||
      get_in(print.payload, ["image_uris", "normal"]) ||
      first_face_image_uri(print.payload)
  end

  defp print_thumbnail_uri(%Print{} = print) do
    get_in(print.payload, ["image_uris", "small"]) ||
      get_in(print.payload, ["image_uris", "normal"]) ||
      first_face_image_uri(print.payload)
  end

  defp first_face_image_uri(%{"card_faces" => faces}) when is_list(faces) do
    Enum.find_value(faces, fn face ->
      get_in(face, ["image_uris", "normal"]) || get_in(face, ["image_uris", "large"])
    end)
  end

  defp first_face_image_uri(_payload), do: nil

  defp mana_cost(record), do: Map.get(record.payload, "mana_cost")
  defp mana_value(record), do: Map.get(record.payload, "cmc")
  defp type_line(record), do: Map.get(record.payload, "type_line")
  defp keywords(record), do: Map.get(record.payload, "keywords", [])

  defp oracle_text(record) do
    record.payload
    |> Map.get("oracle_text", "")
    |> String.split("\n", trim: true)
  end

  defp color_identity(record), do: Map.get(record.payload, "color_identity", [])

  attr :value, :string, required: true

  defp mana_cost_tokens(assigns) do
    ~H"""
    <span class="inline-flex flex-wrap gap-1">
      <span
        :for={symbol <- mana_symbols(@value)}
        class="inline-flex min-w-7 items-center justify-center rounded-full border border-base-300 bg-base-200 px-2 py-1 text-[0.7rem] font-semibold"
      >
        {symbol}
      </span>
    </span>
    """
  end

  defp mana_symbols(nil), do: []

  defp mana_symbols(value) when is_binary(value) do
    Regex.scan(~r/\{([^}]+)\}/, value, capture: :all_but_first)
    |> Enum.map(&List.first/1)
  end

  defp find_featured_print(oracle_card, grouped_prints) do
    (grouped_prints.standard_family_prints ++
       grouped_prints.other_prints ++ grouped_prints.special_prints)
    |> Enum.find(&(&1.id == oracle_card.featured_print_id))
  end

  defp normalize_value(nil), do: nil

  defp normalize_value(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_value(value), do: value

  defp normalize_query_list(nil, _transform), do: []

  defp normalize_query_list(values, transform) when is_list(values) do
    values
    |> Enum.map(&normalize_value/1)
    |> Enum.reject(&is_nil/1)
    |> Enum.map(transform)
    |> Enum.uniq()
  end

  defp normalize_query_list(value, transform) when is_binary(value) do
    normalize_query_list([value], transform)
  end

  defp normalize_query_list(_value, _transform), do: []

  defp format_release_date(nil), do: "—"
  defp format_release_date(%Date{} = released_at), do: Calendar.strftime(released_at, "%Y-%m-%d")

  defp format_label(nil), do: "—"

  defp format_label(value) when is_binary(value) do
    value
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp layout_label(%Print{} = print), do: layout_label(print.layout)
  defp layout_label(nil), do: nil

  defp layout_label(value) when is_binary(value) do
    value
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp rarity_badge_classes("common"),
    do: "border-stone-300 bg-stone-100 text-stone-700 shadow-stone-200/60"

  defp rarity_badge_classes("uncommon"),
    do: "border-emerald-300 bg-emerald-100 text-emerald-700 shadow-emerald-200/60"

  defp rarity_badge_classes("rare"),
    do: "border-amber-300 bg-amber-100 text-amber-800 shadow-amber-200/60"

  defp rarity_badge_classes("mythic"),
    do: "border-rose-300 bg-rose-100 text-rose-700 shadow-rose-200/60"

  defp rarity_badge_classes("special"),
    do: "border-violet-300 bg-violet-100 text-violet-700 shadow-violet-200/60"

  defp rarity_badge_classes(_rarity),
    do: "border-base-300 bg-base-200 text-base-content/70 shadow-base-200/60"
end
