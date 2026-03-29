defmodule GrimoireWeb.CatalogLive.Show do
  @moduledoc """
  Detail UI for MTG Oracle-card and print browsing inside the local catalog.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Catalog
  alias Grimoire.Catalog.CardPresentation
  alias Grimoire.Catalog.Print

  @impl true
  def render(assigns) do
    detail_record =
      detail_record(assigns.detail_mode, assigns.oracle_card, assigns.selected_print)

    assigns =
      assigns
      |> assign(:detail_record, detail_record)
      |> assign(:selected_print_id, assigns.selected_print && assigns.selected_print.id)

    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-6">
        <section class="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
          <div class="space-y-2">
            <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
              {page_label(@detail_mode)}
            </p>
            <h1 class="font-serif text-4xl font-semibold tracking-tight text-base-content sm:text-5xl">
              {@oracle_card.name}
            </h1>
            <p class="text-sm text-base-content/62">
              {page_summary(
                @detail_mode,
                @oracle_card,
                @selected_print,
                @grouped_prints,
                @featured_print
              )}
            </p>
          </div>

          <div class="flex flex-wrap items-center gap-3">
            <.button navigate={back_path(@query_state)}>
              <.icon name="hero-arrow-left" /> Back to search
            </.button>

            <.button
              :if={@selected_print}
              navigate={collection_path(@selected_print.id, @query_state)}
              class="btn-primary"
            >
              {collection_action_label(@query_state)}
            </.button>
          </div>
        </section>

        <div class="grid gap-6 lg:grid-cols-[18rem_minmax(0,1fr)] lg:items-start">
          <section class="self-start rounded-lg border border-base-300 bg-base-100 p-4 shadow-sm">
            <div class="space-y-3">
              <div class="flex items-center justify-between gap-3">
                <p class="text-xs font-semibold uppercase tracking-[0.25em] text-base-content/45">
                  {featured_panel_label(@detail_mode, @query_state)}
                </p>
                <span
                  :if={@featured_print}
                  class={[
                    "rounded-lg border px-3 py-1 text-[0.7rem] font-semibold uppercase tracking-[0.2em]",
                    rarity_badge_classes(@featured_print.rarity)
                  ]}
                >
                  {format_label(@featured_print.rarity)}
                </span>
              </div>

              <button
                type="button"
                class="catalog-featured-image block w-full overflow-hidden rounded-lg border border-base-300 bg-base-200 text-left transition hover:border-base-content/25 hover:shadow-md"
                phx-click="open_featured_modal"
              >
                <img
                  :if={featured_image_uri(@featured_print, @oracle_card, @selected_face_index)}
                  src={featured_image_uri(@featured_print, @oracle_card, @selected_face_index)}
                  alt={"#{selected_face_name(@detail_record, @selected_face_index)} featured print image"}
                  class="w-full object-cover"
                  loading="lazy"
                />
                <div
                  :if={!featured_image_uri(@featured_print, @oracle_card, @selected_face_index)}
                  class="flex aspect-[5/7] items-center justify-center text-sm text-base-content/55"
                >
                  No image available
                </div>
              </button>

              <div :if={@featured_print} class="space-y-2 text-sm text-base-content/65">
                <div class="flex items-center gap-3">
                  <GrimoireWeb.CatalogComponents.set_badge
                    icon_svg_uri={@featured_print.icon_svg_uri}
                    set_code={@featured_print.set_code}
                    rarity={@featured_print.rarity}
                    size="lg"
                  />
                  <div class="min-w-0">
                    <p class="truncate font-medium text-base-content">{@featured_print.set_name}</p>
                    <p class="text-xs uppercase tracking-[0.2em] text-base-content/50">
                      {String.upcase(@featured_print.set_code)} • {@featured_print.collector_number}
                    </p>
                  </div>
                </div>
                <p>{format_release_date(@featured_print.released_at)}</p>
              </div>
            </div>
          </section>

          <section class="space-y-6">
            <section class="rounded-lg border border-base-300 bg-base-100 p-6 shadow-sm">
              <div class="divide-y divide-base-300">
                <div class="space-y-4 pb-5">
                  <div class="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
                    <div class="space-y-3">
                      <div class="flex flex-wrap items-center gap-3">
                        <h2 class="text-2xl font-semibold">
                          {selected_face_name(@detail_record, @selected_face_index)}
                        </h2>
                        <span :if={mana_symbols(@detail_record, @selected_face_index) != []}>
                          <GrimoireWeb.CatalogComponents.mana_symbols
                            tokens={mana_symbols(@detail_record, @selected_face_index)}
                            size="lg"
                          />
                        </span>
                      </div>
                      <p
                        :if={multiple_faces?(@detail_record)}
                        class="text-sm font-medium text-base-content/55"
                      >
                        {detail_face_caption(@detail_mode, @oracle_card, @selected_print)}
                      </p>
                    </div>
                  </div>

                  <div
                    :if={multiple_faces?(@detail_record)}
                    id="oracle-face-selector"
                    class="inline-flex flex-wrap items-center gap-2 rounded-lg border border-base-300 bg-base-200/70 p-1"
                  >
                    <button
                      :for={face <- @faces}
                      type="button"
                      phx-click="select_face"
                      phx-value-index={face.index}
                      class={[
                        "rounded-md px-3 py-1.5 text-sm font-medium transition",
                        if(
                          face.index == @selected_face_index,
                          do: "bg-base-100 text-base-content shadow-sm",
                          else: "text-base-content/65 hover:bg-base-100/70 hover:text-base-content"
                        )
                      ]}
                    >
                      {face.name}
                    </button>
                  </div>
                </div>

                <div class="py-4">
                  <p class="text-base text-base-content/78">
                    {type_line(@detail_record, @selected_face_index) || "Type line unavailable"}
                  </p>
                </div>

                <div
                  :if={oracle_text_lines(@detail_record, @selected_face_index) != []}
                  id="oracle-rules-panel"
                  class="space-y-3 py-4"
                >
                  <h3 class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                    Oracle text
                  </h3>
                  <GrimoireWeb.CatalogComponents.symbolized_paragraphs lines={
                    oracle_text_lines(@detail_record, @selected_face_index)
                  } />
                </div>

                <div class="space-y-4 py-4">
                  <div
                    :if={keywords(@detail_record, @oracle_card) != []}
                    id="oracle-keywords-panel"
                    class="space-y-3"
                  >
                    <h3 class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                      Mechanics
                    </h3>
                    <div class="flex flex-wrap gap-2">
                      <span
                        :for={keyword <- keywords(@detail_record, @oracle_card)}
                        class="rounded-md border border-primary/20 bg-primary/10 px-3 py-1 text-sm font-medium text-primary"
                      >
                        {keyword}
                      </span>
                    </div>
                  </div>

                  <div class="space-y-2">
                    <h3 class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                      Color identity
                    </h3>
                    <GrimoireWeb.CatalogComponents.color_identity
                      tokens={color_identity_symbols(@detail_record)}
                      size="sm"
                    />
                  </div>
                </div>

                <div class="space-y-4 pt-4">
                  <div class="flex flex-wrap items-center gap-3">
                    <span
                      id="oracle-release-badge"
                      class={[
                        "rounded-md border px-3 py-1 text-xs font-semibold uppercase tracking-[0.18em]",
                        detail_release_badge_classes(
                          @detail_mode,
                          @oracle_card,
                          @selected_print,
                          @featured_print,
                          @grouped_prints
                        )
                      ]}
                    >
                      {detail_release_badge_label(
                        @detail_mode,
                        @oracle_card,
                        @selected_print,
                        @featured_print,
                        @grouped_prints
                      )}
                    </span>

                    <p :if={@featured_print} class="text-sm text-base-content/68">
                      {featured_print_caption(@detail_mode, @featured_print)}
                    </p>
                  </div>
                </div>
              </div>
            </section>
          </section>
        </div>

        <section class="space-y-6">
          <div class="grid gap-6 xl:grid-cols-[minmax(0,1.35fr)_minmax(0,1fr)] xl:items-start">
            <section class="rounded-lg border border-base-300 bg-base-100 p-5 shadow-sm">
              <div class="space-y-1">
                <h2 class="text-lg font-semibold">
                  Standard-family printings ({Enum.count(@grouped_prints.standard_family_prints)})
                </h2>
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
                  query_state={@query_state}
                  selected_print_id={@selected_print_id}
                />
              </div>
            </section>

            <section class="rounded-lg border border-base-300 bg-base-100 p-5 shadow-sm">
              <div class="space-y-1">
                <h2 class="text-lg font-semibold">
                  Other printings ({Enum.count(@grouped_prints.other_prints)})
                </h2>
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
                  query_state={@query_state}
                  selected_print_id={@selected_print_id}
                />
              </div>
            </section>
          </div>

          <details
            :if={!Enum.empty?(@grouped_prints.special_prints)}
            class="rounded-lg border border-base-300 bg-base-100 p-5 shadow-sm"
          >
            <summary class="cursor-pointer list-none">
              <div class="flex items-center justify-between gap-3">
                <div>
                  <h2 class="text-lg font-semibold">Art and memorabilia</h2>
                  <p class="text-sm text-base-content/70">
                    Art series and non-gameplay special prints are tucked away here by default.
                  </p>
                </div>
                <span class="rounded-lg border border-base-300 bg-base-200 px-3 py-1 text-xs font-semibold uppercase tracking-[0.2em] text-base-content/60">
                  {Enum.count(@grouped_prints.special_prints)}
                </span>
              </div>
            </summary>

            <div class="mt-4 space-y-3">
              <.print_card
                :for={print <- @grouped_prints.special_prints}
                print={print}
                query_state={@query_state}
                selected_print_id={@selected_print_id}
              />
            </div>
          </details>

          <section
            :if={released_gameplay_card?(@oracle_card, @grouped_prints)}
            id="oracle-legality-panel"
            class="w-full max-w-[34rem] rounded-lg border border-base-300 bg-base-100 p-5 shadow-sm"
          >
            <div class="space-y-3">
              <h2 class="text-lg font-semibold">Legality</h2>
              <div class="overflow-hidden rounded-lg border border-base-300 bg-base-100">
                <div
                  :for={row <- legality_rows(@detail_record)}
                  data-legality-row
                  class="grid grid-cols-[minmax(0,1fr)_6rem] divide-x divide-base-300 border-b border-base-300 last:border-b-0"
                >
                  <div class="bg-base-100 px-3 py-2 text-[0.68rem] font-semibold uppercase tracking-[0.16em] text-base-content/55">
                    {row.label}
                  </div>
                  <div class={[
                    "flex min-h-8 items-center justify-center px-2 py-2 text-[0.68rem] font-semibold uppercase tracking-[0.14em]",
                    legality_status_classes(row.status)
                  ]}>
                    {row.display_status}
                  </div>
                </div>
              </div>
            </div>
          </section>

          <section
            :if={!released_gameplay_card?(@oracle_card, @grouped_prints)}
            id="oracle-release-panel"
            class="w-full max-w-[34rem] rounded-lg border border-warning/25 bg-warning/10 px-5 py-4 text-sm text-base-content/75 shadow-sm"
          >
            This card does not have a released gameplay print yet. Legality details will appear once a released print exists in the local catalog.
          </section>
        </section>
      </div>

      <div
        :if={@featured_modal_open?}
        id="featured-print-modal"
        class="fixed inset-0 z-[70] flex items-center justify-center p-4 sm:p-6"
        phx-window-keydown="close_featured_modal"
        phx-key="escape"
      >
        <button
          type="button"
          class="absolute inset-0 bg-slate-950/78 backdrop-blur-[2px]"
          phx-click="close_featured_modal"
          aria-label="Close enlarged image"
        />

        <div
          id="featured-print-modal-panel"
          class="relative z-10 w-full max-w-4xl rounded-xl border border-base-300 bg-base-100 p-4 text-base-content shadow-2xl sm:p-6"
          tabindex="0"
        >
          <div class="space-y-4">
            <div class="flex items-start justify-between gap-4">
              <div>
                <p class="text-xs font-semibold uppercase tracking-[0.25em] text-base-content/45">
                  {featured_panel_label(@detail_mode, @query_state)}
                </p>
                <h2 class="mt-2 text-xl font-semibold">
                  {selected_face_name(@detail_record, @selected_face_index)}
                </h2>
                <p :if={@featured_print} class="text-sm text-base-content/60">
                  {@featured_print.set_name} • {String.upcase(@featured_print.set_code)} • #{@featured_print.collector_number}
                </p>
              </div>

              <button
                type="button"
                phx-click="close_featured_modal"
                class="btn btn-ghost btn-sm rounded-md"
                aria-label="Close enlarged image"
              >
                <.icon name="hero-x-mark-mini" class="size-5" />
              </button>
            </div>

            <div
              :if={multiple_faces?(@detail_record)}
              id="featured-face-selector"
              class="inline-flex flex-wrap items-center gap-2 rounded-lg border border-base-300 bg-base-200/70 p-1"
            >
              <button
                :for={face <- @faces}
                type="button"
                phx-click="select_face"
                phx-value-index={face.index}
                class={[
                  "rounded-lg px-3 py-1.5 text-sm font-medium transition",
                  if(
                    face.index == @selected_face_index,
                    do: "bg-base-100 text-base-content shadow-sm",
                    else: "text-base-content/65 hover:bg-base-100/70 hover:text-base-content"
                  )
                ]}
              >
                {face.name}
              </button>
            </div>

            <div class="flex justify-center">
              <img
                :if={featured_modal_image_uri(@featured_print, @oracle_card, @selected_face_index)}
                id="featured-print-modal-image"
                src={featured_modal_image_uri(@featured_print, @oracle_card, @selected_face_index)}
                alt={"#{selected_face_name(@detail_record, @selected_face_index)} enlarged print image"}
                class="catalog-modal-image max-h-[78vh] w-auto max-w-full rounded-lg object-contain"
              />
            </div>
          </div>
        </div>
      </div>
    </Layouts.app>
    """
  end

  attr :print, Print, required: true
  attr :query_state, :map, required: true
  attr :selected_print_id, :string, default: nil

  defp print_card(assigns) do
    ~H"""
    <.link
      navigate={print_path(@print.id, @query_state)}
      aria-label={"View #{@print.set_name} #{String.upcase(@print.set_code)} print"}
      class={[
        "catalog-print-row group relative grid gap-3 rounded-lg border border-base-300 bg-base-100 px-3.5 py-3 transition hover:border-base-content/20 hover:bg-base-200/35 hover:shadow-sm md:grid-cols-[3.75rem_minmax(0,1fr)_1.5rem] md:items-center",
        @selected_print_id == @print.id && "border-primary/45 bg-primary/5 shadow-sm"
      ]}
    >
      <div class="relative">
        <div class="w-[3.75rem] overflow-hidden rounded-md border border-base-300 bg-base-200 shadow-sm">
          <img
            :if={print_thumbnail_uri(@print)}
            src={print_thumbnail_uri(@print)}
            alt={"#{@print.name} #{String.upcase(@print.set_code)} preview"}
            class="aspect-[5/7] h-full w-full object-cover"
            loading="lazy"
          />
          <div
            :if={!print_thumbnail_uri(@print)}
            class="flex aspect-[5/7] items-center justify-center text-[0.7rem] text-base-content/50"
          >
            No image
          </div>
        </div>

        <div
          :if={print_hover_preview_uri(@print)}
          class="catalog-print-preview absolute left-[4.85rem] top-1/2 z-20 w-52 -translate-y-1/2 overflow-hidden rounded-lg border border-base-300 bg-base-100 p-2 shadow-2xl"
        >
          <img
            src={print_hover_preview_uri(@print)}
            alt={"#{@print.name} #{String.upcase(@print.set_code)} enlarged preview"}
            class="aspect-[5/7] w-full rounded-md object-cover"
            loading="lazy"
          />
        </div>
      </div>

      <div class="min-w-0 space-y-1">
        <div class="flex items-start gap-3">
          <GrimoireWeb.CatalogComponents.set_badge
            icon_svg_uri={@print.icon_svg_uri}
            set_code={@print.set_code}
            rarity={@print.rarity}
            size="sm"
          />

          <div class="min-w-0 flex-1 space-y-1">
            <div class="flex flex-wrap items-center gap-x-2 gap-y-1">
              <p class="truncate text-sm font-semibold text-base-content">{@print.set_name}</p>
              <span
                :if={!CardPresentation.released?(@print)}
                class={[
                  "rounded-md border px-2 py-0.5 text-[0.62rem] font-semibold uppercase tracking-[0.16em]",
                  print_release_badge_classes(@print)
                ]}
              >
                {print_release_badge_label(@print)}
              </span>
            </div>
            <p class="text-[0.8rem] text-base-content/64">
              {String.upcase(@print.set_code)} • #{@print.collector_number} • {format_release_date(
                @print.released_at
              )}
            </p>
            <p
              :if={print_context_labels(@print) != []}
              class="line-clamp-1 text-[0.68rem] leading-5 text-base-content/50"
            >
              {Enum.join(print_context_labels(@print), " • ")}
            </p>
          </div>
        </div>
      </div>

      <div class="hidden justify-self-end text-base-content/35 md:block">
        <.icon name="hero-chevron-right-mini" class="size-5" />
      </div>
    </.link>
    """
  end

  @impl true
  def mount(_params, _session, socket) do
    {:ok,
     socket
     |> assign(:page_title, "MTG Catalog")
     |> assign(:detail_mode, :oracle)
     |> assign(:oracle_card, nil)
     |> assign(:selected_print, nil)
     |> assign(:featured_print, nil)
     |> assign(:faces, [])
     |> assign(:selected_face_index, 0)
     |> assign(:featured_modal_open?, false)
     |> assign(:grouped_prints, %{
       standard_family_prints: [],
       other_prints: [],
       special_prints: []
     })
     |> assign(:query_state, build_query_state(%{}))}
  end

  @impl true
  def handle_params(%{"id" => id} = params, _uri, socket) do
    if Catalog.catalog_ready?() do
      query_state = build_query_state(params)

      {:noreply,
       socket
       |> assign(:query_state, query_state)
       |> assign(:featured_modal_open?, false)
       |> assign(:selected_face_index, 0)
       |> load_detail_page(id, query_state)}
    else
      {:noreply,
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

  @impl true
  def handle_event("select_face", %{"index" => index}, socket) do
    selected_face_index =
      case Integer.parse(to_string(index)) do
        {value, _rest} when value >= 0 -> value
        _ -> 0
      end

    {:noreply, assign(socket, :selected_face_index, selected_face_index)}
  end

  defp load_detail_page(%{assigns: %{live_action: :print_show}} = socket, id, query_state) do
    selected_print = Catalog.get_mtg_print!(id)
    oracle_card = Catalog.get_mtg_oracle_card!(selected_print.oracle_card_id)
    grouped_prints = Catalog.list_grouped_mtg_prints(oracle_card)
    faces = CardPresentation.card_faces(selected_print)

    socket
    |> assign(:detail_mode, :print)
    |> assign(:page_title, "#{oracle_card.name} — #{selected_print.set_name}")
    |> assign(:oracle_card, oracle_card)
    |> assign(:selected_print, selected_print)
    |> assign(:featured_print, selected_print)
    |> assign(:grouped_prints, grouped_prints)
    |> assign(:faces, faces)
    |> assign(:query_state, query_state)
  end

  defp load_detail_page(socket, id, query_state) do
    oracle_card = Catalog.get_mtg_oracle_card!(id)
    grouped_prints = Catalog.list_grouped_mtg_prints(oracle_card)
    featured_print = oracle_page_print(oracle_card, grouped_prints, query_state)
    faces = CardPresentation.card_faces(oracle_card)

    socket
    |> assign(:detail_mode, :oracle)
    |> assign(:page_title, oracle_card.name)
    |> assign(:oracle_card, oracle_card)
    |> assign(:selected_print, nil)
    |> assign(:featured_print, featured_print)
    |> assign(:grouped_prints, grouped_prints)
    |> assign(:faces, faces)
    |> assign(:query_state, query_state)
  end

  defp oracle_page_print(oracle_card, grouped_prints, query_state) do
    if print_scope_filters_active?(query_state) do
      Catalog.display_print_for_mtg_oracle_card(oracle_card,
        set_codes: query_state.sets,
        rarities: query_state.rarities
      ) || find_featured_print(oracle_card, grouped_prints)
    else
      find_featured_print(oracle_card, grouped_prints)
    end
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

  defp page_label(:oracle), do: "Oracle card"
  defp page_label(:print), do: "Print"

  defp page_summary(:oracle, oracle_card, _selected_print, grouped_prints, featured_print) do
    printing_summary(oracle_card, grouped_prints, featured_print)
  end

  defp page_summary(
         :print,
         _oracle_card,
         %Print{} = selected_print,
         _grouped_prints,
         _featured_print
       ) do
    "Viewing #{selected_print.set_name} • #{String.upcase(selected_print.set_code)} • ##{selected_print.collector_number}"
  end

  defp featured_panel_label(:print, _query_state), do: "Selected print"

  defp featured_panel_label(:oracle, query_state) do
    if print_scope_filters_active?(query_state),
      do: "Matching print",
      else: "Featured gameplay print"
  end

  defp detail_record(:oracle, oracle_card, _selected_print), do: oracle_card
  defp detail_record(:print, _oracle_card, %Print{} = selected_print), do: selected_print

  defp detail_face_caption(:oracle, oracle_card, _selected_print),
    do: "Oracle card: #{oracle_card.name}"

  defp detail_face_caption(:print, _oracle_card, %Print{} = selected_print) do
    "Print: #{selected_print.set_name} • #{String.upcase(selected_print.set_code)}"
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

  defp print_path(print_id, query_state) do
    ~p"/catalog/mtg/prints/#{print_id}?#{query_state_params(query_state)}"
  end

  defp back_path(query_state), do: ~p"/catalog/mtg/cards?#{query_state_params(query_state)}"

  defp query_state_params(query_state) do
    query_state
    |> Enum.reject(fn {_key, value} -> value in [nil, "", []] end)
    |> Map.new()
  end

  defp featured_image_uri(nil, oracle_card, face_index),
    do: featured_modal_image_uri(nil, oracle_card, face_index)

  defp featured_image_uri(%Print{} = print, oracle_card, face_index) do
    CardPresentation.image_uri(print, face_index) ||
      CardPresentation.thumbnail_uri(print, face_index) ||
      CardPresentation.image_uri(oracle_card, face_index) ||
      CardPresentation.thumbnail_uri(oracle_card, face_index)
  end

  defp featured_modal_image_uri(nil, oracle_card, face_index) do
    CardPresentation.modal_image_uri(oracle_card, face_index) ||
      CardPresentation.image_uri(oracle_card, face_index) ||
      CardPresentation.thumbnail_uri(oracle_card, face_index)
  end

  defp featured_modal_image_uri(%Print{} = print, oracle_card, face_index) do
    CardPresentation.modal_image_uri(print, face_index) ||
      CardPresentation.image_uri(print, face_index) ||
      CardPresentation.thumbnail_uri(print, face_index) ||
      CardPresentation.modal_image_uri(oracle_card, face_index) ||
      CardPresentation.image_uri(oracle_card, face_index) ||
      CardPresentation.thumbnail_uri(oracle_card, face_index)
  end

  defp print_thumbnail_uri(%Print{} = print), do: CardPresentation.thumbnail_uri(print)
  defp print_hover_preview_uri(%Print{} = print), do: CardPresentation.image_uri(print)

  defp mana_symbols(record, face_index), do: CardPresentation.mana_symbols(record, face_index)
  defp type_line(record, face_index), do: CardPresentation.type_line(record, face_index)

  defp keywords(record, fallback_record) do
    case CardPresentation.keywords(record) do
      [] -> CardPresentation.keywords(fallback_record)
      keywords -> keywords
    end
  end

  defp color_identity_symbols(record), do: CardPresentation.color_identity_symbols(record)
  defp legality_rows(record), do: CardPresentation.legality_rows(record)

  defp oracle_text_lines(record, face_index),
    do: CardPresentation.oracle_text_lines(record, face_index)

  defp multiple_faces?(record), do: CardPresentation.multiple_faces?(record)
  defp selected_face_name(record, face_index), do: CardPresentation.face_name(record, face_index)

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

  defp printing_summary(oracle_card, grouped_prints, featured_print) do
    count = oracle_card.print_count || 0

    "#{detail_release_badge_label(:oracle, oracle_card, nil, featured_print, grouped_prints)} • #{count} local #{if(count == 1, do: "printing", else: "printings")} available."
  end

  defp print_context_labels(print) do
    [
      if(print.parent_set_code, do: "Child of #{String.upcase(print.parent_set_code)}"),
      CardPresentation.treatment_labels(print)
    ]
    |> List.flatten()
    |> Enum.reject(&is_nil/1)
    |> Enum.take(2)
  end

  defp released_gameplay_card?(_oracle_card, grouped_prints) do
    grouped_prints.standard_family_prints
    |> Kernel.++(grouped_prints.other_prints)
    |> Enum.any?(&CardPresentation.released?/1)
  end

  defp detail_release_badge_label(
         :print,
         _oracle_card,
         %Print{} = selected_print,
         _featured_print,
         _grouped_prints
       ) do
    if CardPresentation.released?(selected_print) do
      "Released • #{format_release_date(CardPresentation.release_date(selected_print))}"
    else
      "Preview • #{format_release_date(CardPresentation.release_date(selected_print))}"
    end
  end

  defp detail_release_badge_label(
         :oracle,
         _oracle_card,
         _selected_print,
         featured_print,
         grouped_prints
       ) do
    cond do
      released_gameplay_card?(nil, grouped_prints) and is_struct(featured_print, Print) and
          CardPresentation.released?(featured_print) ->
        "Released • #{format_release_date(CardPresentation.release_date(featured_print))}"

      released_gameplay_card?(nil, grouped_prints) ->
        "Released card • preview print"

      is_struct(featured_print, Print) ->
        "Preview • #{format_release_date(CardPresentation.release_date(featured_print))}"

      true ->
        "Release pending"
    end
  end

  defp detail_release_badge_classes(
         :print,
         _oracle_card,
         %Print{} = selected_print,
         _featured_print,
         _grouped_prints
       ) do
    if CardPresentation.released?(selected_print) do
      "border-success/30 bg-success/10 text-success"
    else
      "border-warning/35 bg-warning/10 text-warning"
    end
  end

  defp detail_release_badge_classes(
         :oracle,
         _oracle_card,
         _selected_print,
         featured_print,
         grouped_prints
       ) do
    cond do
      released_gameplay_card?(nil, grouped_prints) and is_struct(featured_print, Print) and
          CardPresentation.released?(featured_print) ->
        "border-success/30 bg-success/10 text-success"

      released_gameplay_card?(nil, grouped_prints) ->
        "border-info/30 bg-info/10 text-info"

      true ->
        "border-warning/35 bg-warning/10 text-warning"
    end
  end

  defp featured_print_caption(:print, %Print{} = featured_print) do
    "Selected print: #{featured_print.set_name} • #{String.upcase(featured_print.set_code)} • #{format_label(featured_print.rarity)}"
  end

  defp featured_print_caption(:oracle, %Print{} = featured_print) do
    "Featured print: #{featured_print.set_name} • #{String.upcase(featured_print.set_code)} • #{format_label(featured_print.rarity)}"
  end

  defp print_release_badge_label(print) do
    if CardPresentation.released?(print) do
      "Released"
    else
      "Preview"
    end
  end

  defp print_release_badge_classes(print) do
    if CardPresentation.released?(print) do
      "border-success/30 bg-success/10 text-success"
    else
      "border-warning/35 bg-warning/10 text-warning"
    end
  end

  defp legality_status_classes("legal"),
    do: "bg-success/15 text-base-content"

  defp legality_status_classes("not_legal"),
    do: "bg-base-200/70 text-base-content/72"

  defp legality_status_classes("restricted"),
    do: "bg-warning/15 text-base-content"

  defp legality_status_classes("banned"),
    do: "bg-error/15 text-base-content"

  defp legality_status_classes(_status),
    do: "bg-base-200/70 text-base-content/72"

  defp print_scope_filters_active?(query_state) do
    query_state.sets != [] or query_state.rarities != []
  end
end
