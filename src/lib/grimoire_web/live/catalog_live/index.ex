defmodule GrimoireWeb.CatalogLive.Index do
  @moduledoc """
  Browse-first UI for the local MTG Oracle-card catalog imported from Scryfall bulk data.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Catalog
  alias Grimoire.Catalog.CardPresentation

  @empty_result %{
    entries: [],
    page: 1,
    page_size: 20,
    total_entries: 0,
    total_pages: 1,
    has_more: false,
    next_page: nil,
    mode: :browse
  }

  @color_options [
    %{code: "W", label: "White"},
    %{code: "U", label: "Blue"},
    %{code: "B", label: "Black"},
    %{code: "R", label: "Red"},
    %{code: "G", label: "Green"},
    %{code: "C", label: "Colorless"}
  ]

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-5">
        <section class="flex flex-col gap-4 lg:flex-row lg:items-end lg:justify-between">
          <div class="max-w-3xl space-y-2">
            <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
              MTG catalog
            </p>
            <h1 class="font-serif text-4xl font-semibold tracking-tight text-base-content sm:text-[3.35rem]">
              Find the card, then choose the print.
            </h1>
            <p class="max-w-2xl text-sm leading-7 text-base-content/68 sm:text-base">
              Browse first, search when needed, then choose the exact printing you want to add.
            </p>
          </div>

          <div class="flex flex-wrap items-center gap-3">
            <.button navigate={~p"/cards"}>
              <.icon name="hero-arrow-left" /> Collection
            </.button>
          </div>
        </section>

        <section class="rounded-2xl border border-base-300 bg-base-100/92 p-4 shadow-sm">
          <div class="relative">
            <div class="grid gap-3 lg:grid-cols-[minmax(0,1fr)_auto_auto] lg:items-center">
              <.form
                for={@search_form}
                id="catalog-search-form"
                class="min-w-0"
                phx-change="change_query"
                phx-submit="submit_query"
              >
                <div class="relative">
                  <span class="pointer-events-none absolute inset-y-0 left-4 flex items-center text-base-content/45">
                    <.icon name="hero-magnifying-glass-mini" class="size-5" />
                  </span>
                  <.input
                    field={@search_form[:q]}
                    type="text"
                    placeholder="Search cards, leave blank to browse, or use * for everything"
                    autocomplete="off"
                    phx-debounce="250"
                    class="h-13 w-full rounded-xl border-base-300 bg-base-200 pl-12 pr-4 text-base"
                  />
                </div>
              </.form>

              <div class="flex flex-wrap items-center gap-2 lg:justify-end">
                <button
                  type="button"
                  phx-click="toggle_filters"
                  class="btn btn-outline rounded-xl"
                  aria-expanded={to_string(@filters_open?)}
                  aria-controls="catalog-filter-panel"
                >
                  <.icon name="hero-funnel-mini" class="size-4" /> Filters
                  <span
                    :if={active_filter_count(@query_state) > 0}
                    class="badge badge-primary badge-sm rounded-lg"
                  >
                    {active_filter_count(@query_state)}
                  </span>
                </button>
              </div>

              <.button navigate={manual_add_path()} class="rounded-xl lg:justify-self-end">
                Manual add
              </.button>
            </div>

            <div :if={active_filter_count(@query_state) > 0} class="mt-3 flex flex-wrap gap-2">
              <.filter_chip
                :for={chip <- active_filter_chips(@query_state, @filter_options)}
                label={chip.label}
                type={chip.type}
                value={chip.value}
              />
            </div>

            <section
              :if={@filters_open?}
              id="catalog-filter-panel"
              phx-window-keydown="close_filters"
              phx-key="escape"
              class="catalog-filter-popover absolute inset-x-0 top-full z-30 mt-3 grid gap-4 rounded-2xl border border-base-300 bg-base-100/96 p-4 shadow-2xl backdrop-blur-xl xl:grid-cols-[minmax(0,1.35fr)_minmax(0,1fr)]"
            >
              <div class="grid gap-4 lg:grid-cols-2">
                <div class="space-y-3 rounded-xl border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-1">
                    <h2 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
                      Sets
                    </h2>
                    <p class="text-xs text-base-content/60">
                      Match Oracle cards that have at least one local print from these sets.
                    </p>
                  </div>

                  <.form
                    for={%{}}
                    id="catalog-set-option-search"
                    phx-change="filter_option_search"
                  >
                    <.input
                      name="options[set_filter_search]"
                      value={@set_filter_search}
                      type="text"
                      placeholder="Search sets"
                      autocomplete="off"
                      phx-debounce="150"
                    />
                  </.form>

                  <.form
                    for={%{}}
                    id="catalog-set-filters"
                    phx-change="update_filters"
                    class="space-y-2"
                  >
                    <input
                      :for={rarity <- @query_state.rarities}
                      type="hidden"
                      name="filters[rarities][]"
                      value={rarity}
                    />
                    <input
                      :for={color <- @query_state.colors}
                      type="hidden"
                      name="filters[colors][]"
                      value={color}
                    />
                    <input
                      :for={type <- @query_state.types}
                      type="hidden"
                      name="filters[types][]"
                      value={type}
                    />

                    <div class="max-h-60 space-y-2 overflow-y-auto pr-1">
                      <label
                        :for={set <- filtered_set_options(@filter_options.sets, @set_filter_search)}
                        class="flex cursor-pointer items-center gap-3 rounded-xl border border-transparent px-3 py-2 transition hover:border-base-300 hover:bg-base-200/70"
                      >
                        <input
                          type="checkbox"
                          class="checkbox checkbox-sm"
                          name="filters[sets][]"
                          value={set.code}
                          checked={set.code in @query_state.sets}
                          aria-label={"#{set.name} #{String.upcase(set.code)}"}
                        />
                        <GrimoireWeb.CatalogComponents.set_badge
                          icon_svg_uri={set.icon_svg_uri}
                          set_code={set.code}
                          size="sm"
                        />
                        <span class="min-w-0 flex-1">
                          <span class="block truncate text-sm font-medium">{set.name}</span>
                          <span class="block text-xs uppercase tracking-[0.2em] text-base-content/50">
                            {set.code}
                          </span>
                        </span>
                      </label>
                    </div>
                  </.form>
                </div>

                <div class="space-y-3 rounded-xl border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-1">
                    <h2 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
                      Card type
                    </h2>
                    <p class="text-xs text-base-content/60">
                      Match the Oracle card concept by its top-level type.
                    </p>
                  </div>

                  <.form
                    for={%{}}
                    id="catalog-type-option-search"
                    phx-change="filter_option_search"
                  >
                    <.input
                      name="options[type_filter_search]"
                      value={@type_filter_search}
                      type="text"
                      placeholder="Search card types"
                      autocomplete="off"
                      phx-debounce="150"
                    />
                  </.form>

                  <.form
                    for={%{}}
                    id="catalog-type-filters"
                    phx-change="update_filters"
                    class="space-y-2"
                  >
                    <input
                      :for={set <- @query_state.sets}
                      type="hidden"
                      name="filters[sets][]"
                      value={set}
                    />
                    <input
                      :for={rarity <- @query_state.rarities}
                      type="hidden"
                      name="filters[rarities][]"
                      value={rarity}
                    />
                    <input
                      :for={color <- @query_state.colors}
                      type="hidden"
                      name="filters[colors][]"
                      value={color}
                    />

                    <div class="max-h-60 space-y-2 overflow-y-auto pr-1">
                      <label
                        :for={
                          type <- filtered_type_options(@filter_options.types, @type_filter_search)
                        }
                        class="flex cursor-pointer items-center gap-3 rounded-xl border border-transparent px-3 py-2 transition hover:border-base-300 hover:bg-base-200/70"
                      >
                        <input
                          type="checkbox"
                          class="checkbox checkbox-sm"
                          name="filters[types][]"
                          value={type}
                          checked={String.downcase(type) in @query_state.types}
                          aria-label={type}
                        />
                        <span class="rounded-full border border-base-300 bg-base-200 px-3 py-1 text-sm font-medium">
                          {type}
                        </span>
                      </label>
                    </div>
                  </.form>
                </div>
              </div>

              <div class="grid gap-4 md:grid-cols-2 xl:grid-cols-1">
                <div class="space-y-3 rounded-xl border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-1">
                    <h2 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
                      Rarity
                    </h2>
                    <p class="text-xs text-base-content/60">
                      Match Oracle cards when one of their prints uses these rarities.
                    </p>
                  </div>

                  <.form for={%{}} id="catalog-rarity-filters" phx-change="update_filters">
                    <input
                      :for={set <- @query_state.sets}
                      type="hidden"
                      name="filters[sets][]"
                      value={set}
                    />
                    <input
                      :for={color <- @query_state.colors}
                      type="hidden"
                      name="filters[colors][]"
                      value={color}
                    />
                    <input
                      :for={type <- @query_state.types}
                      type="hidden"
                      name="filters[types][]"
                      value={type}
                    />

                    <div class="flex flex-wrap gap-2">
                      <label
                        :for={rarity <- @filter_options.rarities}
                        class={[
                          "cursor-pointer rounded-lg border px-3 py-1.5 text-sm font-medium transition",
                          if(
                            rarity in @query_state.rarities,
                            do: "border-primary bg-primary/15 text-primary",
                            else:
                              "border-base-300 bg-base-200 text-base-content/75 hover:border-base-content/30"
                          )
                        ]}
                      >
                        <input
                          type="checkbox"
                          class="sr-only"
                          name="filters[rarities][]"
                          value={rarity}
                          checked={rarity in @query_state.rarities}
                          aria-label={format_label(rarity)}
                        />
                        {format_label(rarity)}
                      </label>
                    </div>
                  </.form>
                </div>

                <div class="space-y-3 rounded-xl border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-1">
                    <h2 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
                      Color identity
                    </h2>
                    <p class="text-xs text-base-content/60">
                      Match Oracle cards by color identity.
                    </p>
                  </div>

                  <.form for={%{}} id="catalog-color-filters" phx-change="update_filters">
                    <input
                      :for={set <- @query_state.sets}
                      type="hidden"
                      name="filters[sets][]"
                      value={set}
                    />
                    <input
                      :for={rarity <- @query_state.rarities}
                      type="hidden"
                      name="filters[rarities][]"
                      value={rarity}
                    />
                    <input
                      :for={type <- @query_state.types}
                      type="hidden"
                      name="filters[types][]"
                      value={type}
                    />

                    <div class="flex flex-wrap gap-2">
                      <label
                        :for={color <- @filter_options.colors}
                        class={[
                          "cursor-pointer rounded-lg border px-3 py-1.5 text-sm font-semibold transition",
                          if(
                            color.code in @query_state.colors,
                            do: "border-primary bg-primary/15 text-primary",
                            else:
                              "border-base-300 bg-base-200 text-base-content/75 hover:border-base-content/30"
                          )
                        ]}
                      >
                        <input
                          type="checkbox"
                          class="sr-only"
                          name="filters[colors][]"
                          value={color.code}
                          checked={color.code in @query_state.colors}
                          aria-label={color.label}
                        />
                        {color.code}
                      </label>
                    </div>
                  </.form>
                </div>
              </div>
            </section>
          </div>
        </section>

        <section
          :if={@return_to_card_id}
          class="rounded-xl border border-warning/30 bg-warning/10 px-5 py-4 text-sm text-base-content"
        >
          Select the matching printing to continue editing that MTG collection entry.
        </section>

        <section
          :if={!@catalog_ready}
          class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm"
        >
          <div class="space-y-3">
            <h2 class="text-lg font-semibold">Catalog not ready yet</h2>
            <p class="text-sm text-base-content/70">
              Run <code>mix catalog.bootstrap mtg</code>
              for the committed development seed or <code>mix catalog.sync mtg</code>
              for the full local snapshot before browsing.
            </p>
            <div class="flex flex-wrap gap-3">
              <.button navigate={manual_add_path()}>Continue with manual entry</.button>
            </div>
          </div>
        </section>

        <section :if={@catalog_ready} class="space-y-3">
          <div class="flex flex-col gap-2 sm:flex-row sm:items-end sm:justify-between">
            <div>
              <h2 class="text-xl font-semibold">
                {results_heading(@result.mode, @query_state.q)}
              </h2>
              <p class="text-sm text-base-content/65">
                {results_subheading(@result)}
              </p>
            </div>
          </div>

          <div
            :if={Enum.empty?(@entries)}
            class="rounded-2xl border border-dashed border-base-300 bg-base-100 p-8 text-sm text-base-content/65 shadow-sm"
          >
            {empty_state_copy(@result.mode)}
          </div>

          <div
            :if={!Enum.empty?(@entries)}
            id="catalog-results"
            class="catalog-results-grid"
          >
            <.link
              :for={{card, index} <- Enum.with_index(@entries)}
              id={"catalog-#{index}"}
              navigate={detail_path(card, @query_state)}
              aria-label={"View #{card.name}"}
              class="group block h-full focus:outline-none focus-visible:ring-2 focus-visible:ring-primary/45 focus-visible:ring-offset-2 focus-visible:ring-offset-base-100"
            >
              <article class="flex h-full flex-col overflow-hidden rounded-2xl border border-base-300 bg-base-100 shadow-sm transition hover:-translate-y-0.5 hover:border-base-content/15 hover:shadow-lg">
                <div class="grid h-full gap-4 p-5">
                  <div class="flex gap-4">
                    <div class="w-28 shrink-0 overflow-hidden rounded-xl border border-base-300 bg-base-200">
                      <img
                        :if={oracle_preview_image(card)}
                        src={oracle_preview_image(card)}
                        alt={"#{card.name} preview"}
                        class="aspect-[5/7] h-full w-full object-cover"
                        loading="lazy"
                      />
                      <div
                        :if={!oracle_preview_image(card)}
                        class="flex aspect-[5/7] items-center justify-center text-xs text-base-content/55"
                      >
                        No image
                      </div>
                    </div>

                    <div class="min-w-0 flex-1 space-y-3">
                      <div class="grid grid-cols-[minmax(0,1fr)_auto] items-start gap-3">
                        <div class="min-w-0 space-y-2">
                          <div class="flex flex-wrap items-start gap-2">
                            <p class="catalog-card-title text-lg font-semibold text-base-content">
                              {card.name}
                            </p>
                            <span
                              :if={multiple_faces?(card)}
                              class="rounded-lg border border-primary/20 bg-primary/10 px-2 py-1 text-[0.65rem] font-semibold uppercase tracking-[0.18em] text-primary"
                            >
                              2 faces
                            </span>
                          </div>
                          <p class="text-sm leading-6 text-base-content/72">
                            {type_line(card) || "Type line unavailable"}
                          </p>
                        </div>

                        <span :if={mana_symbols(card) != []} class="catalog-card-mana shrink-0 pt-0.5">
                          <GrimoireWeb.CatalogComponents.mana_symbols
                            tokens={mana_symbols(card)}
                            size="sm"
                          />
                        </span>
                      </div>

                      <div class="flex flex-wrap items-center gap-2 text-xs text-base-content/60">
                        <span class="rounded-lg border border-base-300 bg-base-200 px-2.5 py-1 font-medium">
                          {card.print_count} printings
                        </span>
                        <span class="rounded-lg border border-base-300 bg-base-200 px-2.5 py-1 font-medium">
                          {card.standard_family_print_count} Standard-family
                        </span>
                      </div>

                      <GrimoireWeb.CatalogComponents.color_identity
                        colors={color_identity(card)}
                        class="catalog-card-colors"
                      />
                    </div>
                  </div>

                  <div class="mt-auto border-t border-base-300 pt-4">
                    <p class="min-w-0 text-xs font-medium text-base-content/50">
                      {browse_card_context(card)}
                    </p>
                  </div>
                </div>
              </article>
            </.link>
          </div>

          <div
            :if={@catalog_ready && !Enum.empty?(@entries)}
            id="catalog-load-more"
            phx-hook="InfiniteScroll"
            data-has-more={to_string(@has_more)}
            data-loading={to_string(@loading_more)}
            data-next-page={@next_page}
            class="space-y-3 pt-1"
          >
            <div :if={@loading_more} class="catalog-results-grid">
              <div
                :for={_ <- 1..3}
                class="h-52 animate-pulse rounded-2xl border border-base-300 bg-base-100 shadow-sm"
              >
              </div>
            </div>

            <p
              :if={!@has_more && !@loading_more}
              class="pt-1 text-center text-sm text-base-content/55"
            >
              No more cards to load.
            </p>
          </div>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(_params, _session, socket) do
    {:ok,
     socket
     |> assign(:page_title, "MTG Catalog")
     |> assign(:catalog_ready, false)
     |> assign(:entries, [])
     |> assign(:return_to, nil)
     |> assign(:return_to_card_id, nil)
     |> assign(:filters_open?, false)
     |> assign(:loading_more, false)
     |> assign(:set_filter_search, nil)
     |> assign(:type_filter_search, nil)
     |> assign(:filter_options, %{sets: [], rarities: [], types: [], colors: @color_options})
     |> assign(:query_state, default_query_state())
     |> assign(:result, @empty_result)
     |> assign(:has_more, false)
     |> assign(:next_page, nil)
     |> assign(:search_form, to_form(form_params(default_query_state()), as: :search))}
  end

  @impl true
  def handle_params(params, _uri, socket) do
    query_state = build_query_state(params)
    catalog_ready = Catalog.catalog_ready?()

    {result, entries, filter_options} =
      if catalog_ready do
        result =
          case Catalog.search_mtg_oracle_cards(Map.put(query_state, :page, 1)) do
            {:ok, loaded_result} -> loaded_result
            {:error, :catalog_not_synced} -> @empty_result
          end

        {result, result.entries, load_filter_options(socket.assigns.filter_options)}
      else
        {@empty_result, [], %{socket.assigns.filter_options | sets: [], rarities: [], types: []}}
      end

    {:noreply,
     socket
     |> assign(:catalog_ready, catalog_ready)
     |> assign(:query_state, query_state)
     |> assign(:return_to, query_state.return_to)
     |> assign(:return_to_card_id, query_state.return_to_card_id)
     |> assign(:entries, entries)
     |> assign(:result, result)
     |> assign(:has_more, result.has_more)
     |> assign(:next_page, result.next_page)
     |> assign(:loading_more, false)
     |> assign(:filter_options, filter_options)
     |> assign(:search_form, to_form(form_params(query_state), as: :search))}
  end

  @impl true
  def handle_event("change_query", %{"search" => search_params}, socket) do
    {:noreply, push_patch(socket, to: search_path(search_params, socket), replace: true)}
  end

  @impl true
  def handle_event("submit_query", %{"search" => search_params}, socket) do
    {:noreply, push_patch(socket, to: search_path(search_params, socket))}
  end

  @impl true
  def handle_event("toggle_filters", _params, socket) do
    {:noreply, assign(socket, :filters_open?, !socket.assigns.filters_open?)}
  end

  @impl true
  def handle_event("close_filters", _params, socket) do
    {:noreply, assign(socket, :filters_open?, false)}
  end

  @impl true
  def handle_event("filter_option_search", %{"options" => params}, socket) do
    {:noreply,
     socket
     |> assign(
       :set_filter_search,
       if(Map.has_key?(params, "set_filter_search"),
         do: normalize_optional_value(params["set_filter_search"]),
         else: socket.assigns.set_filter_search
       )
     )
     |> assign(
       :type_filter_search,
       if(Map.has_key?(params, "type_filter_search"),
         do: normalize_optional_value(params["type_filter_search"]),
         else: socket.assigns.type_filter_search
       )
     )}
  end

  @impl true
  def handle_event("update_filters", %{"filters" => filter_params}, socket) do
    {:noreply, push_patch(socket, to: filter_path(filter_params, socket), replace: true)}
  end

  @impl true
  def handle_event("remove_filter", %{"type" => type, "value" => value}, socket) do
    query_state =
      case type do
        "sets" ->
          %{
            socket.assigns.query_state
            | sets: List.delete(socket.assigns.query_state.sets, value)
          }

        "rarities" ->
          %{
            socket.assigns.query_state
            | rarities: List.delete(socket.assigns.query_state.rarities, value)
          }

        "colors" ->
          %{
            socket.assigns.query_state
            | colors: List.delete(socket.assigns.query_state.colors, value)
          }

        "types" ->
          %{
            socket.assigns.query_state
            | types: List.delete(socket.assigns.query_state.types, value)
          }

        _ ->
          socket.assigns.query_state
      end

    {:noreply, push_patch(socket, to: query_state_path(query_state))}
  end

  @impl true
  def handle_event("load_more", _params, %{assigns: %{catalog_ready: false}} = socket),
    do: {:noreply, socket}

  def handle_event("load_more", _params, %{assigns: %{loading_more: true}} = socket),
    do: {:noreply, socket}

  def handle_event("load_more", _params, %{assigns: %{has_more: false}} = socket),
    do: {:noreply, socket}

  @impl true
  def handle_event("load_more", _params, socket) do
    next_page = socket.assigns.next_page || 1

    case Catalog.search_mtg_oracle_cards(Map.put(socket.assigns.query_state, :page, next_page)) do
      {:ok, result} ->
        {:noreply,
         socket
         |> assign(:entries, socket.assigns.entries ++ result.entries)
         |> assign(:result, result)
         |> assign(:has_more, result.has_more)
         |> assign(:next_page, result.next_page)
         |> assign(:loading_more, false)}

      {:error, _reason} ->
        {:noreply, assign(socket, :loading_more, false)}
    end
  end

  defp detail_path(card, query_state) do
    ~p"/catalog/mtg/cards/#{card.id}?#{query_state_params(query_state)}"
  end

  defp search_path(search_params, socket) do
    query_state =
      socket.assigns.query_state
      |> Map.put(:q, normalize_optional_value(search_params["q"]))

    query_state_path(query_state)
  end

  defp filter_path(filter_params, socket) do
    query_state =
      socket.assigns.query_state
      |> Map.put(:sets, normalize_query_list(filter_params["sets"], &String.upcase/1))
      |> Map.put(:rarities, normalize_query_list(filter_params["rarities"], &String.downcase/1))
      |> Map.put(:colors, normalize_query_list(filter_params["colors"], &String.upcase/1))
      |> Map.put(:types, normalize_query_list(filter_params["types"], &String.downcase/1))

    query_state_path(query_state)
  end

  defp query_state_path(query_state) do
    ~p"/catalog/mtg/cards?#{query_state_params(query_state)}"
  end

  defp query_state_params(query_state) do
    query_state
    |> Enum.reject(fn {_key, value} -> value in [nil, "", []] end)
    |> Map.new()
  end

  defp default_query_state do
    %{
      q: nil,
      sets: [],
      rarities: [],
      colors: [],
      types: [],
      return_to_card_id: nil,
      return_to: nil
    }
  end

  defp form_params(query_state), do: %{"q" => query_state.q || ""}

  defp build_query_state(params) do
    %{
      q: normalize_optional_value(params["q"]),
      sets: normalize_query_list(params["sets"], &String.upcase/1),
      rarities: normalize_query_list(params["rarities"], &String.downcase/1),
      colors: normalize_query_list(params["colors"], &String.upcase/1),
      types: normalize_query_list(params["types"], &String.downcase/1),
      return_to_card_id: normalize_optional_value(params["return_to_card_id"]),
      return_to: normalize_optional_value(params["return_to"])
    }
  end

  defp normalize_query_list(nil, _transform), do: []

  defp normalize_query_list(value, transform) when is_list(value) do
    value
    |> Enum.map(&normalize_optional_value/1)
    |> Enum.reject(&is_nil/1)
    |> Enum.map(transform)
    |> Enum.uniq()
  end

  defp normalize_query_list(value, transform) when is_binary(value) do
    normalize_query_list([value], transform)
  end

  defp normalize_query_list(_value, _transform), do: []

  defp normalize_optional_value(nil), do: nil

  defp normalize_optional_value(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_optional_value(value), do: value

  defp load_filter_options(%{sets: [_ | _], rarities: [_ | _], types: [_ | _]} = options),
    do: options

  defp load_filter_options(options) do
    %{
      options
      | sets: Catalog.list_mtg_set_filter_options(),
        rarities: Catalog.list_mtg_rarity_filter_options(),
        types: Catalog.list_mtg_card_type_filter_options()
    }
  end

  defp filtered_set_options(options, nil), do: Enum.take(options, 18)

  defp filtered_set_options(options, query) do
    downcased = String.downcase(query)

    options
    |> Enum.filter(fn set ->
      String.contains?(String.downcase(set.name), downcased) or
        String.contains?(String.downcase(set.code), downcased)
    end)
    |> Enum.take(24)
  end

  defp filtered_type_options(options, nil), do: options

  defp filtered_type_options(options, query) do
    downcased = String.downcase(query)
    Enum.filter(options, &String.contains?(String.downcase(&1), downcased))
  end

  defp active_filter_count(query_state) do
    Enum.count(query_state.sets) + Enum.count(query_state.rarities) +
      Enum.count(query_state.colors) +
      Enum.count(query_state.types)
  end

  attr :label, :string, required: true
  attr :type, :string, required: true
  attr :value, :string, required: true

  defp filter_chip(assigns) do
    ~H"""
    <button
      type="button"
      phx-click="remove_filter"
      phx-value-type={@type}
      phx-value-value={@value}
      class="inline-flex items-center gap-2 rounded-lg border border-base-300 bg-base-100 px-3 py-1.5 text-sm text-base-content/75 transition hover:border-base-content/35 hover:text-base-content"
    >
      <span>{@label}</span>
      <.icon name="hero-x-mark-mini" class="size-4" />
    </button>
    """
  end

  defp active_filter_chips(query_state, filter_options) do
    set_lookup = Map.new(filter_options.sets, &{&1.code, &1})

    set_chips =
      Enum.map(query_state.sets, fn code ->
        %{type: "sets", value: code, label: Map.get(set_lookup, code, %{name: code}).name}
      end)

    rarity_chips =
      Enum.map(query_state.rarities, fn rarity ->
        %{type: "rarities", value: rarity, label: format_label(rarity)}
      end)

    color_chips =
      Enum.map(query_state.colors, fn color ->
        %{type: "colors", value: color, label: color_label(color)}
      end)

    type_chips =
      Enum.map(query_state.types, fn type ->
        %{type: "types", value: type, label: String.capitalize(type)}
      end)

    set_chips ++ rarity_chips ++ color_chips ++ type_chips
  end

  defp results_heading(:browse, _query), do: "Browse cards"
  defp results_heading(:search, nil), do: "Browse cards"
  defp results_heading(:search, query), do: "Results for “#{query}”"

  defp results_subheading(result) do
    "#{result.total_entries} Oracle-card #{if(result.total_entries == 1, do: "match", else: "matches")}"
  end

  defp empty_state_copy(:browse), do: "No cards are available in the local catalog yet."

  defp empty_state_copy(:search),
    do:
      "No Oracle cards matched that search. Adjust the text or filters, or fall back to manual entry."

  defp manual_add_path, do: ~p"/cards/new"

  defp oracle_preview_image(card), do: CardPresentation.thumbnail_uri(card)
  defp type_line(card), do: CardPresentation.type_line(card)
  defp mana_symbols(card), do: CardPresentation.mana_symbols(card)
  defp color_identity(card), do: CardPresentation.color_identity(card)
  defp multiple_faces?(card), do: CardPresentation.multiple_faces?(card)

  defp browse_card_context(card) do
    if card.standard_family_print_count > 0 do
      "Latest print in the Standard release family"
    else
      "Only supplemental local printings found"
    end
  end

  defp color_label("W"), do: "White"
  defp color_label("U"), do: "Blue"
  defp color_label("B"), do: "Black"
  defp color_label("R"), do: "Red"
  defp color_label("G"), do: "Green"
  defp color_label("C"), do: "Colorless"
  defp color_label(value), do: value

  defp format_label(nil), do: "—"

  defp format_label(value) when is_binary(value) do
    value
    |> String.replace("_", " ")
    |> String.capitalize()
  end
end
