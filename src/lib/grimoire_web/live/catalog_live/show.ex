defmodule GrimoireWeb.CatalogLive.Show do
  @moduledoc """
  Detail UI for MTG Oracle-card and print browsing inside the local catalog.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Catalog
  alias Grimoire.Catalog.CardPresentation
  alias Grimoire.Catalog.Print
  alias Grimoire.Collection
  alias Grimoire.Collection.Card
  alias Grimoire.Instrumentation
  alias Grimoire.Localization
  alias GrimoireWeb.CardLive.CatalogEntryForm

  @conditions [
    {"Mint", :mint},
    {"Near Mint", :near_mint},
    {"Light Played", :light_played},
    {"Moderately Played", :moderately_played},
    {"Heavily Played", :heavily_played},
    {"Damaged", :damaged}
  ]

  @condition_assist_upload :condition_assist
  @condition_assist_accept ~w(.jpg .jpeg .png .gif .webp)
  @condition_assist_max_file_size 2_000_000

  @impl true
  def render(assigns) do
    detail_record =
      detail_record(assigns.detail_mode, assigns.oracle_card, assigns.selected_print)

    assigns =
      assigns
      |> assign(:detail_record, detail_record)
      |> assign(
        :selected_print_id,
        (assigns.selected_print || assigns.featured_print) &&
          (assigns.selected_print || assigns.featured_print).id
      )
      |> assign(
        :selected_variation_root_id,
        variation_root_print_id(assigns.selected_print || assigns.featured_print)
      )
      |> assign(:set_print_counts, set_print_counts(assigns.grouped_prints))
      |> assign(:action_print, assigns.selected_print || assigns.featured_print)

    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-6">
        <section class="space-y-4">
          <div>
            <.button navigate={back_path(@query_state)} class="btn btn-ghost">
              <.icon name="hero-arrow-left" /> Back to search
            </.button>
          </div>

          <div>
            <h1 class="font-serif text-4xl font-semibold tracking-tight text-base-content sm:text-5xl">
              {@oracle_card.name}
            </h1>
          </div>
        </section>

        <section
          id="oracle-top-layout"
          class="max-w-[57rem] space-y-4 lg:grid lg:grid-cols-[13rem_minmax(0,1fr)_15rem] lg:items-stretch lg:gap-4 lg:space-y-0"
        >
          <section
            id="oracle-featured-panel"
            class="rounded-lg border border-base-300 bg-base-100 p-4 shadow-sm lg:h-full"
          >
            <div class="flex h-full min-h-full flex-col">
              <div class="flex items-center justify-start gap-3">
                <p class="text-xs font-semibold uppercase tracking-[0.25em] text-base-content/45">
                  {featured_panel_label(@detail_mode, @query_state)}
                </p>
              </div>

              <button
                type="button"
                class="catalog-featured-image mt-3 block w-full overflow-hidden rounded-lg border border-base-300 bg-base-200 text-left transition hover:border-base-content/25 hover:shadow-md"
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

              <div :if={@featured_print} class="mt-auto space-y-3 pt-4 text-sm text-base-content/65">
                <div class="flex items-start gap-3">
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
                <p>{format_release_date(@featured_print.released_at, @locale)}</p>

                <.button
                  :if={@action_print && open_add_print_with_modal?(@query_state)}
                  patch={
                    open_add_print_path(
                      @action_print.id,
                      @detail_mode,
                      @oracle_card,
                      @selected_print,
                      @query_state
                    )
                  }
                  class="btn btn-primary w-full sm:w-auto"
                >
                  {collection_action_label(@query_state)}
                </.button>
                <.button
                  :if={@action_print && !open_add_print_with_modal?(@query_state)}
                  navigate={collection_path(@action_print.id, @query_state)}
                  class="btn btn-primary w-full sm:w-auto"
                >
                  {collection_action_label(@query_state)}
                </.button>
                <p
                  :if={@query_state.acquisition_context == "pack"}
                  class="text-xs leading-6 text-base-content/60"
                >
                  Save and add another returns to the filtered pack search with the opened set preserved and the typed card query cleared.
                </p>
              </div>
            </div>
          </section>

          <section
            id="oracle-details-panel"
            class="rounded-lg border border-base-300 bg-base-100 p-5 shadow-sm lg:h-full"
          >
            <div class="flex h-full flex-col divide-y divide-base-300">
              <div class="space-y-4 pb-5">
                <div class="space-y-3">
                  <div class="flex items-start justify-between gap-4">
                    <h2 class="min-w-0 text-2xl font-semibold">
                      {selected_face_name(@detail_record, @selected_face_index)}
                    </h2>
                    <span
                      :if={mana_symbols(@detail_record, @selected_face_index) != []}
                      class="shrink-0 pt-1"
                    >
                      <GrimoireWeb.CatalogComponents.mana_symbols
                        tokens={mana_symbols(@detail_record, @selected_face_index)}
                        size="lg"
                        wrap={false}
                      />
                    </span>
                  </div>
                  <p
                    :if={active_flavor_name(@action_print, @detail_record, @selected_face_index)}
                    class="text-sm font-medium text-base-content/62"
                  >
                    Printed as {active_flavor_name(
                      @action_print,
                      @detail_record,
                      @selected_face_index
                    )}
                  </p>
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
                class="flex-1 space-y-3 py-4"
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
                    Colors
                  </h3>
                  <GrimoireWeb.CatalogComponents.color_identity
                    tokens={color_identity_symbols(@detail_record)}
                    size="sm"
                  />
                </div>

                <div
                  :if={@action_print && price_rows(@action_print, @locale) != []}
                  id="oracle-prices-panel"
                  class="space-y-3 border-t border-base-300 pt-4"
                >
                  <h3 class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                    Market prices
                  </h3>

                  <div class="space-y-2 rounded-lg border border-base-300 bg-base-200/40 p-3">
                    <div
                      :for={row <- price_rows(@action_print, @locale)}
                      class="flex items-center justify-between gap-4 text-sm"
                    >
                      <span class="font-medium text-base-content/76">{row.label}</span>
                      <span class="font-semibold text-base-content">{row.value}</span>
                    </div>
                  </div>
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
                      @grouped_prints,
                      @locale
                    )}
                  </span>
                </div>

                <p
                  :if={(@detail_mode == :print and @selected_print) && @selected_print.is_variation}
                  class="rounded-md border border-info/20 bg-info/8 px-3 py-2 text-sm text-base-content/72"
                >
                  This print is a variant of another local print. Image and Oracle text may differ.
                </p>
              </div>
            </div>
          </section>

          <section
            :if={released_gameplay_card?(@oracle_card, @grouped_prints)}
            id="oracle-legality-panel"
            class="rounded-lg border border-base-300 bg-base-100 p-3.5 shadow-sm lg:h-full lg:w-[15rem] lg:shrink-0"
          >
            <div class="flex h-full flex-col space-y-3">
              <h2 class="text-base font-semibold">Legality</h2>
              <div class="shrink-0 overflow-hidden rounded-lg border border-base-300 bg-base-100">
                <table class="w-full table-fixed border-collapse">
                  <tbody>
                    <tr
                      :for={row <- legality_rows(@detail_record)}
                      data-legality-row
                      class="h-9 border-b border-base-300 last:border-b-0"
                    >
                      <th class="w-[7.15rem] border-r border-base-300 bg-base-100 px-2.5 py-2 text-left text-[0.64rem] font-semibold uppercase tracking-[0.1em] text-base-content/55">
                        {row.label}
                      </th>
                      <td class={[
                        "w-[5.75rem] px-2 py-2 text-center text-[0.64rem] font-semibold uppercase tracking-[0.1em]",
                        legality_status_classes(row.status)
                      ]}>
                        {row.display_status}
                      </td>
                    </tr>
                  </tbody>
                </table>
              </div>
            </div>
          </section>
        </section>

        <section id="oracle-prints-panel" class="max-w-[35rem] space-y-5">
          <section class="rounded-lg border border-base-300 bg-base-100 p-5 shadow-sm">
            <h2 class="text-lg font-semibold">Prints</h2>

            <div
              :if={Enum.empty?(@grouped_prints.print_families)}
              class="mt-4 text-sm text-base-content/70"
            >
              No local prints are currently available in the catalog.
            </div>

            <div :if={!Enum.empty?(@grouped_prints.print_families)} class="mt-4 space-y-2">
              <%= for family <- @grouped_prints.print_families do %>
                <%= if family.variations == [] do %>
                  <.print_card
                    print={family.base_print}
                    query_state={@query_state}
                    selected_print_id={@selected_print_id}
                    selected_variation_root_id={@selected_variation_root_id}
                    show_collector_number?={
                      show_collector_number?(family.base_print, @set_print_counts)
                    }
                  />
                <% else %>
                  <div class="space-y-2">
                    <.print_card
                      print={family.base_print}
                      query_state={@query_state}
                      selected_print_id={@selected_print_id}
                      selected_variation_root_id={@selected_variation_root_id}
                      show_collector_number?={
                        show_collector_number?(family.base_print, @set_print_counts)
                      }
                    />

                    <div class="ml-5 space-y-2 border-l border-base-300/80 pl-4">
                      <.print_card
                        :for={print <- family.variations}
                        print={print}
                        query_state={@query_state}
                        selected_print_id={@selected_print_id}
                        selected_variation_root_id={@selected_variation_root_id}
                        show_collector_number?={show_collector_number?(print, @set_print_counts)}
                        variant={true}
                      />
                    </div>
                  </div>
                <% end %>
              <% end %>
            </div>

            <details
              :if={!Enum.empty?(@grouped_prints.special_prints)}
              class="mt-5 rounded-lg border border-base-300 bg-base-100 p-4"
            >
              <summary class="cursor-pointer list-none">
                <div class="flex items-center justify-between gap-3">
                  <h3 class="text-sm font-semibold uppercase tracking-[0.16em] text-base-content/55">
                    Art and memorabilia
                  </h3>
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
                  show_collector_number?={show_collector_number?(print, @set_print_counts)}
                />
              </div>
            </details>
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
        :if={@add_print_modal_open?}
        id="add-print-modal"
        class="fixed inset-0 z-[65] flex items-center justify-center p-4 sm:p-6"
        phx-window-keydown="close_add_print_modal"
        phx-key="escape"
      >
        <button
          type="button"
          class="absolute inset-0 bg-slate-950/72 backdrop-blur-[2px]"
          phx-click="close_add_print_modal"
          aria-label="Close add print form"
        />

        <div
          id="add-print-modal-panel"
          class="relative z-10 w-full max-w-3xl rounded-xl border border-base-300 bg-base-100 p-5 text-base-content shadow-2xl sm:p-6"
          tabindex="0"
        >
          <div class="mb-5 flex items-start justify-between gap-4">
            <div>
              <p class="text-xs font-semibold uppercase tracking-[0.25em] text-base-content/45">
                {collection_action_label(@query_state)}
              </p>
              <h2 class="mt-2 text-xl font-semibold">
                {selected_face_name(@detail_record, @selected_face_index)}
              </h2>
              <p :if={@add_print_catalog_print} class="text-sm text-base-content/60">
                {@add_print_catalog_print.set_name} • {String.upcase(
                  @add_print_catalog_print.set_code
                )} • #{@add_print_catalog_print.collector_number}
              </p>
            </div>

            <button
              type="button"
              phx-click="close_add_print_modal"
              class="btn btn-ghost btn-sm rounded-md"
              aria-label="Close add print form"
            >
              <.icon name="hero-x-mark-mini" class="size-5" />
            </button>
          </div>

          <CatalogEntryForm.catalog_entry_form
            :if={@add_print_form && @add_print_catalog_print}
            form={@add_print_form}
            catalog_print={@add_print_catalog_print}
            conditions={@conditions}
            acquisition_context={
              Instrumentation.normalize_acquisition_context(@query_state.acquisition_context)
            }
            upload={@uploads.condition_assist}
            show_save_and_add_another?={
              show_save_and_add_another?(@query_state, @add_print_catalog_print)
            }
            save_event="save_add_print"
            validate_event="validate_add_print"
            cancel_patch={
              close_add_print_path(@detail_mode, @oracle_card, @selected_print, @query_state)
            }
          />
        </div>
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
  attr :selected_variation_root_id, :string, default: nil
  attr :show_collector_number?, :boolean, default: false
  attr :variant, :boolean, default: false

  defp print_card(assigns) do
    ~H"""
    <.link
      navigate={print_path(@print.id, @query_state)}
      aria-label={"View #{@print.set_name} #{String.upcase(@print.set_code)} print"}
      data-selected={to_string(@selected_print_id == @print.id)}
      data-related={
        to_string(
          @selected_variation_root_id == variation_root_print_id(@print) and
            @selected_print_id != @print.id
        )
      }
      class={[
        "catalog-print-row group relative grid gap-3 rounded-lg border border-base-300 bg-base-100 px-3.5 py-3 transition hover:border-base-content/20 hover:bg-base-200/35 hover:shadow-sm md:grid-cols-[1.75rem_minmax(0,1fr)_1.5rem] md:items-center",
        @selected_print_id == @print.id &&
          "border-primary/55 bg-primary/7 ring-1 ring-primary/18 shadow-sm",
        (@selected_variation_root_id == variation_root_print_id(@print) and
           @selected_print_id != @print.id) &&
          "border-primary/25 bg-primary/4",
        @variant && "bg-base-200/45"
      ]}
    >
      <div class="relative flex items-center justify-center">
        <GrimoireWeb.CatalogComponents.set_badge
          icon_svg_uri={@print.icon_svg_uri}
          set_code={@print.set_code}
          rarity={@print.rarity}
          size="sm"
        />

        <div
          :if={print_hover_preview_uri(@print)}
          class="catalog-print-preview pointer-events-none absolute left-[calc(100%+0.75rem)] top-1/2 z-20 w-52 -translate-y-1/2 overflow-hidden rounded-lg border border-base-300 bg-base-100 p-2 shadow-2xl"
        >
          <img
            src={print_hover_preview_uri(@print)}
            alt={"#{@print.name} #{String.upcase(@print.set_code)} enlarged preview"}
            class="aspect-[5/7] w-full rounded-md object-cover"
            loading="lazy"
          />
        </div>
      </div>

      <div class="min-w-0">
        <div class="flex min-h-8 flex-wrap items-center gap-x-2 gap-y-1">
          <p class="truncate text-sm font-semibold text-base-content">
            {print_row_title(@print, @show_collector_number?)}
          </p>
          <span
            :if={@variant}
            class="rounded-md border border-base-300 bg-base-100 px-2 py-0.5 text-[0.62rem] font-semibold uppercase tracking-[0.16em] text-base-content/58"
          >
            Variant
          </span>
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
     |> allow_upload(@condition_assist_upload,
       accept: @condition_assist_accept,
       auto_upload: true,
       max_entries: 1,
       max_file_size: @condition_assist_max_file_size
     )
     |> assign(:page_title, "MTG Catalog")
     |> assign(:detail_mode, :oracle)
     |> assign(:oracle_card, nil)
     |> assign(:selected_print, nil)
     |> assign(:featured_print, nil)
     |> assign(:faces, [])
     |> assign(:selected_face_index, 0)
     |> assign(:featured_modal_open?, false)
     |> assign(:add_print_modal_open?, false)
     |> assign(:add_print_card, nil)
     |> assign(:add_print_catalog_print, nil)
     |> assign(:add_print_form, nil)
     |> assign(:conditions, @conditions)
     |> assign(:device_class, Instrumentation.device_class_from_socket(socket))
     |> assign(:grouped_prints, %{
       print_families: [],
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
       |> load_detail_page(id, query_state)
       |> apply_add_print_modal(params)}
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
  def handle_event("close_add_print_modal", _params, socket) do
    {:noreply,
     socket
     |> discard_condition_assist()
     |> push_patch(to: close_add_print_path(socket))}
  end

  @impl true
  def handle_event("validate_add_print", %{"card" => card_params}, socket) do
    changeset =
      Collection.change_card(
        socket.assigns.current_scope,
        socket.assigns.add_print_card,
        card_params
      )

    {:noreply, assign(socket, :add_print_form, to_form(changeset, action: :validate))}
  end

  @impl true
  def handle_event("remove-condition-assist", %{"ref" => ref}, socket) do
    {:noreply, cancel_upload(socket, @condition_assist_upload, ref)}
  end

  @impl true
  def handle_event("save_add_print", %{"card" => card_params} = params, socket) do
    case Collection.create_card(socket.assigns.current_scope, card_params) do
      {:ok, card} ->
        save_mode = submitted_save_mode(socket, params)
        condition_assist_used? = condition_assist_used?(socket)

        _ =
          Instrumentation.track_collection_card_created(
            socket.assigns.current_scope,
            surface: :catalog_show,
            acquisition_context:
              Instrumentation.normalize_acquisition_context(
                socket.assigns.query_state.acquisition_context
              ),
            device_class: socket.assigns.device_class,
            card_id: card.id,
            catalog_print_id: card.catalog_print_id,
            quantity: card.quantity,
            save_mode: save_mode,
            condition_assist_used: condition_assist_used?
          )

        next_socket =
          socket
          |> discard_condition_assist()
          |> put_flash(:info, "Card created successfully")

        {:noreply, post_save_add_print(next_socket, save_mode)}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply, assign(socket, :add_print_form, to_form(changeset))}
    end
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

  defp apply_add_print_modal(socket, params) do
    if open_add_print_modal?(params) do
      case add_print_catalog_print(socket, params) do
        %Print{} = catalog_print ->
          assign_add_print_form(socket, catalog_print, add_print_form_attrs(catalog_print))

        nil ->
          clear_add_print_modal(socket)
      end
    else
      clear_add_print_modal(socket)
    end
  end

  defp open_add_print_modal?(params) do
    normalize_value(params["add_print"]) in [true, "true", "1"]
  end

  defp add_print_catalog_print(socket, params) do
    case normalize_value(params["catalog_print_id"]) do
      nil -> socket.assigns.selected_print || socket.assigns.featured_print
      catalog_print_id -> Catalog.fetch_mtg_print(catalog_print_id) |> unwrap_catalog_print()
    end
  end

  defp unwrap_catalog_print({:ok, %Print{} = catalog_print}), do: catalog_print
  defp unwrap_catalog_print(_other), do: nil

  defp assign_add_print_form(socket, %Print{} = catalog_print, attrs) do
    card = %Card{user_id: socket.assigns.current_scope.user.id}
    changeset = Collection.change_card(socket.assigns.current_scope, card, attrs)

    socket
    |> assign(:add_print_modal_open?, true)
    |> assign(:add_print_card, card)
    |> assign(:add_print_catalog_print, catalog_print)
    |> assign(:add_print_form, to_form(changeset))
  end

  defp clear_add_print_modal(socket) do
    socket
    |> assign(:add_print_modal_open?, false)
    |> assign(:add_print_card, nil)
    |> assign(:add_print_catalog_print, nil)
    |> assign(:add_print_form, nil)
  end

  defp add_print_form_attrs(catalog_print) do
    %{
      "catalog_print_id" => catalog_print.id,
      "game" => "mtg",
      "quantity" => 1,
      "finish" => CatalogEntryForm.default_finish(catalog_print),
      "condition" => "near_mint",
      "notes" => nil
    }
  end

  defp discard_condition_assist(socket) do
    {_completed_entries, in_progress_entries} = uploaded_entries(socket, @condition_assist_upload)

    socket =
      Enum.reduce(in_progress_entries, socket, fn entry, acc ->
        cancel_upload(acc, @condition_assist_upload, entry.ref)
      end)

    consume_uploaded_entries(socket, @condition_assist_upload, fn _meta, _entry ->
      {:ok, :discarded}
    end)

    socket
  end

  defp condition_assist_used?(socket) do
    {completed_entries, in_progress_entries} = uploaded_entries(socket, @condition_assist_upload)
    completed_entries != [] or in_progress_entries != []
  end

  defp submitted_save_mode(socket, params) do
    submitted_mode = Instrumentation.normalize_save_mode(params["save_mode"])

    if submitted_mode == :save_and_add_another and show_save_and_add_another?(socket) do
      :save_and_add_another
    else
      :save
    end
  end

  defp show_save_and_add_another?(socket) do
    show_save_and_add_another?(socket.assigns.query_state, socket.assigns.add_print_catalog_print)
  end

  defp show_save_and_add_another?(query_state, catalog_print) do
    query_state.acquisition_context == "pack" and not is_nil(catalog_print) and
      match?([_ | _], query_state.sets)
  end

  defp post_save_add_print(socket, :save_and_add_another) do
    if show_save_and_add_another?(socket) do
      next_query_state = Map.put(socket.assigns.query_state, :q, nil)
      push_navigate(socket, to: ~p"/catalog/mtg/cards?#{query_state_params(next_query_state)}")
    else
      push_patch(socket, to: close_add_print_path(socket))
    end
  end

  defp post_save_add_print(socket, _save_mode),
    do: push_patch(socket, to: close_add_print_path(socket))

  defp close_add_print_path(socket) do
    close_add_print_path(
      socket.assigns.detail_mode,
      socket.assigns.oracle_card,
      socket.assigns.selected_print,
      socket.assigns.query_state
    )
  end

  defp close_add_print_path(detail_mode, oracle_card, selected_print, query_state) do
    detail_path(detail_mode, oracle_card, selected_print, query_state)
  end

  defp detail_path(:oracle, oracle_card, _selected_print, query_state) do
    ~p"/catalog/mtg/cards/#{oracle_card.id}?#{query_state_params(query_state)}"
  end

  defp detail_path(:print, _oracle_card, selected_print, query_state) do
    ~p"/catalog/mtg/prints/#{selected_print.id}?#{query_state_params(query_state)}"
  end

  defp open_add_print_path(catalog_print_id, :oracle, oracle_card, _selected_print, query_state) do
    params =
      query_state
      |> query_state_params()
      |> Map.merge(%{add_print: "true", catalog_print_id: catalog_print_id})

    ~p"/catalog/mtg/cards/#{oracle_card.id}?#{params}"
  end

  defp open_add_print_path(catalog_print_id, :print, _oracle_card, selected_print, query_state) do
    params =
      query_state
      |> query_state_params()
      |> Map.merge(%{add_print: "true", catalog_print_id: catalog_print_id})

    ~p"/catalog/mtg/prints/#{selected_print.id}?#{params}"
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
      return_to: normalize_value(params["return_to"]),
      acquisition_context: normalize_value(params["acquisition_context"])
    }
  end

  defp featured_panel_label(_detail_mode, _query_state), do: "Print"

  defp detail_record(:oracle, oracle_card, _selected_print), do: oracle_card
  defp detail_record(:print, _oracle_card, %Print{} = selected_print), do: selected_print

  defp collection_action_label(%{acquisition_context: "pack"}), do: "Add this pack card"
  defp collection_action_label(_query_state), do: "Add this print"

  defp open_add_print_with_modal?(%{return_to_card_id: nil}), do: true
  defp open_add_print_with_modal?(_query_state), do: false

  defp collection_path(catalog_print_id, %{return_to_card_id: nil} = query_state) do
    params =
      %{catalog_print_id: catalog_print_id}
      |> Map.merge(collection_params(query_state))
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/cards/new?#{params}"
  end

  defp collection_path(catalog_print_id, %{
         return_to_card_id: card_id,
         return_to: return_to,
         acquisition_context: acquisition_context
       }) do
    params =
      %{
        catalog_print_id: catalog_print_id,
        return_to: return_to,
        acquisition_context: acquisition_context
      }
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/cards/#{card_id}/edit?#{params}"
  end

  defp collection_params(%{acquisition_context: "pack"} = query_state) do
    %{
      acquisition_context: query_state.acquisition_context,
      q: query_state.q,
      sets: query_state.sets
    }
  end

  defp collection_params(query_state), do: %{acquisition_context: query_state.acquisition_context}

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

  defp price_rows(%Print{} = print, locale),
    do: print |> CardPresentation.market_prices() |> build_price_rows(locale)

  defp price_rows(_record, _locale), do: []

  defp oracle_text_lines(record, face_index),
    do: CardPresentation.oracle_text_lines(record, face_index)

  defp multiple_faces?(record), do: CardPresentation.multiple_faces?(record)
  defp selected_face_name(record, face_index), do: CardPresentation.face_name(record, face_index)

  defp find_featured_print(oracle_card, grouped_prints) do
    grouped_prints.print_families
    |> Enum.map(& &1.base_print)
    |> Kernel.++(grouped_prints.special_prints)
    |> Enum.find(&(&1.id == oracle_card.featured_print_id))
    |> case do
      nil ->
        grouped_prints.print_families
        |> List.first()
        |> case do
          nil -> List.first(grouped_prints.special_prints)
          family -> family.base_print
        end

      print ->
        print
    end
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

  defp format_release_date(nil, _locale), do: "—"

  defp format_release_date(%Date{} = released_at, locale),
    do: Localization.format_date(released_at, locale)

  defp active_flavor_name(nil, _record, _face_index), do: nil

  defp active_flavor_name(%Print{} = print, record, face_index) do
    flavor_name = CardPresentation.flavor_name(print)
    visible_name = selected_face_name(record, face_index)

    cond do
      is_nil(flavor_name) -> nil
      String.trim(flavor_name) == "" -> nil
      flavor_name == visible_name -> nil
      true -> flavor_name
    end
  end

  defp set_print_counts(grouped_prints) do
    grouped_prints.print_families
    |> Enum.flat_map(fn family -> [family.base_print | family.variations] end)
    |> Kernel.++(grouped_prints.special_prints)
    |> Enum.frequencies_by(& &1.set_code)
  end

  defp show_collector_number?(%Print{} = print, set_print_counts) do
    Map.get(set_print_counts, print.set_code, 0) > 1
  end

  defp print_row_title(%Print{} = print, true), do: "#{print.set_name} ##{print.collector_number}"
  defp print_row_title(%Print{} = print, false), do: print.set_name

  defp released_gameplay_card?(_oracle_card, grouped_prints) do
    grouped_prints.print_families
    |> Enum.flat_map(fn family -> [family.base_print | family.variations] end)
    |> Enum.any?(&CardPresentation.released?/1)
  end

  defp variation_root_print_id(nil), do: nil

  defp variation_root_print_id(%Print{} = print) do
    print.variation_root_print_id || print.variation_of_print_id || print.id
  end

  defp detail_release_badge_label(
         :print,
         _oracle_card,
         %Print{} = selected_print,
         _featured_print,
         _grouped_prints,
         locale
       ) do
    if CardPresentation.released?(selected_print) do
      "Released • #{format_release_date(CardPresentation.release_date(selected_print), locale)}"
    else
      "Preview • #{format_release_date(CardPresentation.release_date(selected_print), locale)}"
    end
  end

  defp detail_release_badge_label(
         :oracle,
         _oracle_card,
         _selected_print,
         featured_print,
         grouped_prints,
         locale
       ) do
    cond do
      released_gameplay_card?(nil, grouped_prints) and is_struct(featured_print, Print) and
          CardPresentation.released?(featured_print) ->
        "Released • #{format_release_date(CardPresentation.release_date(featured_print), locale)}"

      released_gameplay_card?(nil, grouped_prints) ->
        "Released card • preview print"

      is_struct(featured_print, Print) ->
        "Preview • #{format_release_date(CardPresentation.release_date(featured_print), locale)}"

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

  defp build_price_rows(prices, locale) do
    prices
    |> price_groups()
    |> pick_price_group(locale)
    |> Enum.map(fn {label, value} ->
      %{label: label, value: format_price_value(label, value, locale)}
    end)
  end

  defp price_groups(prices) do
    [
      {"USD",
       [
         {"USD", prices.usd},
         {"USD foil", prices.usd_foil},
         {"USD etched", prices.usd_etched}
       ]},
      {"EUR",
       [
         {"EUR", prices.eur},
         {"EUR foil", prices.eur_foil}
       ]}
    ]
    |> Enum.map(fn {currency, rows} ->
      {currency, Enum.reject(rows, fn {_label, value} -> is_nil(value) end)}
    end)
    |> Enum.reject(fn {_currency, rows} -> rows == [] end)
  end

  defp pick_price_group(price_groups, locale) do
    available_currencies = Enum.map(price_groups, &elem(&1, 0))

    case Localization.preferred_currency(locale, available_currencies) do
      nil ->
        price_groups
        |> List.first()
        |> case do
          nil -> []
          {_currency, rows} -> rows
        end

      currency ->
        price_groups
        |> Enum.find_value([], fn
          {^currency, rows} -> rows
          _other -> nil
        end)
    end
  end

  defp format_price_value(label, value, locale) when label in ["USD", "USD foil", "USD etched"],
    do: Localization.format_currency(value, :usd, locale)

  defp format_price_value(_label, value, locale),
    do: Localization.format_currency(value, :eur, locale)
end
