defmodule GrimoireWeb.CatalogLive.Show do
  @moduledoc """
  Detail UI for a single MTG Oracle card and its available local prints.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Catalog
  alias Grimoire.Catalog.CardPresentation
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
            <p class="text-sm text-base-content/62">
              {printing_summary(@oracle_card)}
            </p>
          </div>

          <div class="flex flex-wrap items-center gap-3">
            <.button navigate={back_path(@query_state)}>
              <.icon name="hero-arrow-left" /> Back to search
            </.button>
          </div>
        </section>

        <div class="grid gap-6 lg:grid-cols-[14rem_minmax(0,1fr)] lg:items-start">
          <section class="self-start rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
            <div class="space-y-3">
              <div class="flex items-center justify-between gap-3">
                <p class="text-xs font-semibold uppercase tracking-[0.25em] text-base-content/45">
                  Featured gameplay print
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
                class="catalog-featured-image block w-full overflow-hidden rounded-xl border border-base-300 bg-base-200 text-left transition hover:border-base-content/25 hover:shadow-md"
                phx-click="open_featured_modal"
              >
                <img
                  :if={featured_image_uri(@featured_print, @oracle_card, @selected_face_index)}
                  src={featured_image_uri(@featured_print, @oracle_card, @selected_face_index)}
                  alt={"#{selected_face_name(@oracle_card, @selected_face_index)} featured print image"}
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
            <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
              <div class="space-y-5">
                <div class="flex flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
                  <div class="space-y-3">
                    <div class="flex flex-wrap items-center gap-3">
                      <h2 class="text-2xl font-semibold">
                        {selected_face_name(@oracle_card, @selected_face_index)}
                      </h2>
                      <span :if={mana_symbols(@oracle_card, @selected_face_index) != []}>
                        <GrimoireWeb.CatalogComponents.mana_symbols
                          tokens={mana_symbols(@oracle_card, @selected_face_index)}
                          size="lg"
                        />
                      </span>
                    </div>
                    <p
                      :if={multiple_faces?(@oracle_card)}
                      class="text-sm font-medium text-base-content/55"
                    >
                      Oracle card: {@oracle_card.name}
                    </p>
                    <p class="text-base text-base-content/75">
                      {type_line(@oracle_card, @selected_face_index) || "Type line unavailable"}
                    </p>
                  </div>

                  <div class="flex flex-wrap items-center gap-2">
                    <GrimoireWeb.CatalogComponents.color_identity colors={
                      color_identity(@oracle_card)
                    } />
                  </div>
                </div>

                <div
                  :if={multiple_faces?(@oracle_card)}
                  id="oracle-face-selector"
                  class="inline-flex flex-wrap items-center gap-2 rounded-xl border border-base-300 bg-base-200/70 p-1"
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

                <div class="flex flex-wrap items-center gap-2 text-sm text-base-content/62">
                  <span
                    :if={@featured_print}
                    class="rounded-lg border border-base-300 bg-base-200 px-3 py-1 font-medium"
                  >
                    {String.upcase(@featured_print.set_code)} • {format_label(@featured_print.rarity)}
                  </span>
                  <span class="rounded-lg border border-base-300 bg-base-200 px-3 py-1 font-medium">
                    {secondary_printing_summary(@oracle_card)}
                  </span>
                </div>

                <div
                  :if={oracle_text(@oracle_card, @selected_face_index) != []}
                  id="oracle-rules-panel"
                  class="space-y-3"
                >
                  <h3 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/45">
                    Oracle text
                  </h3>
                  <GrimoireWeb.CatalogComponents.symbolized_paragraphs paragraphs={
                    oracle_text_segments(@oracle_card, @selected_face_index)
                  } />
                </div>

                <div :if={keywords(@oracle_card) != []} id="oracle-keywords-panel" class="space-y-3">
                  <h3 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/45">
                    Mechanics
                  </h3>
                  <div class="flex flex-wrap gap-2">
                    <span
                      :for={keyword <- keywords(@oracle_card)}
                      class="rounded-lg border border-primary/20 bg-primary/10 px-3 py-1 text-sm font-medium text-primary"
                    >
                      {keyword}
                    </span>
                  </div>
                </div>
              </div>
            </section>

            <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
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

            <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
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
              class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm"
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
                  action_label={collection_action_label(@query_state)}
                  navigate_to={collection_path(print.id, @query_state)}
                />
              </div>
            </details>
          </section>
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
          class="relative z-10 w-full max-w-4xl rounded-2xl border border-base-300 bg-base-100 p-4 text-base-content shadow-2xl sm:p-6"
          tabindex="0"
        >
          <div class="space-y-4">
            <div class="flex items-start justify-between gap-4">
              <div>
                <p class="text-xs font-semibold uppercase tracking-[0.25em] text-base-content/45">
                  Featured print
                </p>
                <h2 class="mt-2 text-xl font-semibold">
                  {selected_face_name(@oracle_card, @selected_face_index)}
                </h2>
                <p :if={@featured_print} class="text-sm text-base-content/60">
                  {@featured_print.set_name} • {String.upcase(@featured_print.set_code)} • #{@featured_print.collector_number}
                </p>
              </div>

              <button
                type="button"
                phx-click="close_featured_modal"
                class="btn btn-ghost btn-sm rounded-xl"
                aria-label="Close enlarged image"
              >
                <.icon name="hero-x-mark-mini" class="size-5" />
              </button>
            </div>

            <div
              :if={multiple_faces?(@oracle_card)}
              id="featured-face-selector"
              class="inline-flex flex-wrap items-center gap-2 rounded-xl border border-base-300 bg-base-200/70 p-1"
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
                alt={"#{selected_face_name(@oracle_card, @selected_face_index)} enlarged print image"}
                class="catalog-modal-image max-h-[78vh] w-auto max-w-full rounded-xl object-contain"
              />
            </div>
          </div>
        </div>
      </div>
    </Layouts.app>
    """
  end

  attr :print, Print, required: true
  attr :action_label, :string, required: true
  attr :navigate_to, :string, required: true

  defp print_card(assigns) do
    ~H"""
    <div class="catalog-print-row group relative grid gap-4 rounded-2xl border border-base-300 bg-base-100 px-4 py-4 md:grid-cols-[4.25rem_minmax(0,1fr)_auto] md:items-center">
      <div class="relative">
        <div class="w-[4.25rem] overflow-hidden rounded-lg border border-base-300 bg-base-200 shadow-sm">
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
          class="catalog-print-preview absolute left-[5.5rem] top-1/2 z-20 w-52 -translate-y-1/2 overflow-hidden rounded-xl border border-base-300 bg-base-100 p-2 shadow-2xl"
        >
          <img
            src={print_hover_preview_uri(@print)}
            alt={"#{@print.name} #{String.upcase(@print.set_code)} enlarged preview"}
            class="aspect-[5/7] w-full rounded-lg object-cover"
            loading="lazy"
          />
        </div>
      </div>

      <div class="min-w-0 space-y-3">
        <div class="flex flex-wrap items-start gap-3">
          <GrimoireWeb.CatalogComponents.set_badge
            icon_svg_uri={@print.icon_svg_uri}
            set_code={@print.set_code}
            rarity={@print.rarity}
            size="sm"
          />

          <div class="min-w-0 flex-1 space-y-1">
            <div class="flex flex-wrap items-center gap-2">
              <p class="truncate font-medium">{@print.set_name}</p>
              <span class={[
                "rounded-lg border px-2.5 py-1 text-[0.68rem] font-semibold uppercase tracking-[0.18em]",
                rarity_badge_classes(@print.rarity)
              ]}>
                {format_label(@print.rarity)}
              </span>
            </div>
            <p class="text-sm text-base-content/65">
              {String.upcase(@print.set_code)} • #{@print.collector_number} • {format_release_date(
                @print.released_at
              )}
            </p>
          </div>

          <span
            :if={mana_symbols(@print) != []}
            class="rounded-lg border border-base-300 bg-base-100 px-2 py-1"
          >
            <GrimoireWeb.CatalogComponents.mana_symbols tokens={mana_symbols(@print)} size="xs" />
          </span>
        </div>

        <div class="space-y-2">
          <p class="text-sm font-medium text-base-content/90">
            {type_line(@print) || "Type line unavailable"}
          </p>
          <div class="flex flex-wrap gap-2">
            <span
              :for={label <- print_context_labels(@print)}
              class="rounded-lg border border-base-300 bg-base-200 px-2.5 py-1 text-[0.65rem] font-medium text-base-content/70"
            >
              {label}
            </span>
          </div>
        </div>
      </div>

      <div class="flex flex-wrap items-center gap-2 md:flex-col md:items-end">
        <.link
          :if={@print.scryfall_uri}
          href={@print.scryfall_uri}
          target="_blank"
          class="btn btn-outline btn-sm rounded-xl"
        >
          Scryfall
        </.link>
        <.link navigate={@navigate_to} class="btn btn-primary btn-sm rounded-xl shadow-sm">
          {@action_label}
        </.link>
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
      faces = CardPresentation.card_faces(oracle_card)

      {:ok,
       socket
       |> assign(:page_title, oracle_card.name)
       |> assign(:oracle_card, oracle_card)
       |> assign(:featured_print, featured_print)
       |> assign(:faces, faces)
       |> assign(:selected_face_index, 0)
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

  @impl true
  def handle_event("select_face", %{"index" => index}, socket) do
    selected_face_index =
      case Integer.parse(to_string(index)) do
        {value, _rest} when value >= 0 -> value
        _ -> 0
      end

    {:noreply, assign(socket, :selected_face_index, selected_face_index)}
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

  defp featured_image_uri(nil, oracle_card, face_index),
    do: featured_modal_image_uri(nil, oracle_card, face_index)

  defp featured_image_uri(%Print{} = print, _oracle_card, face_index) do
    CardPresentation.image_uri(print, face_index)
  end

  defp featured_modal_image_uri(nil, oracle_card, face_index) do
    CardPresentation.modal_image_uri(oracle_card, face_index)
  end

  defp featured_modal_image_uri(%Print{} = print, _oracle_card, face_index) do
    CardPresentation.modal_image_uri(print, face_index)
  end

  defp print_thumbnail_uri(%Print{} = print), do: CardPresentation.thumbnail_uri(print)
  defp print_hover_preview_uri(%Print{} = print), do: CardPresentation.image_uri(print)

  defp mana_symbols(record, face_index \\ 0),
    do: CardPresentation.mana_symbols(record, face_index)

  defp type_line(record, face_index \\ 0), do: CardPresentation.type_line(record, face_index)
  defp keywords(record), do: CardPresentation.keywords(record)

  defp oracle_text(record, face_index),
    do: CardPresentation.oracle_text_paragraphs(record, face_index)

  defp oracle_text_segments(record, face_index),
    do: CardPresentation.oracle_text_segments(record, face_index)

  defp color_identity(record), do: CardPresentation.color_identity(record)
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

  defp printing_summary(oracle_card) do
    count = oracle_card.print_count || 0
    standard_family_count = oracle_card.standard_family_print_count || 0

    "#{count} local #{if(count == 1, do: "printing", else: "printings")} • #{standard_family_count} in the Standard release family"
  end

  defp secondary_printing_summary(oracle_card) do
    count = oracle_card.print_count || 0

    "#{count} total #{if(count == 1, do: "printing", else: "printings")}"
  end

  defp print_context_labels(print) do
    labels =
      [
        if(print.parent_set_code, do: "Child of #{String.upcase(print.parent_set_code)}"),
        CardPresentation.treatment_labels(print)
      ]
      |> List.flatten()
      |> Enum.reject(&is_nil/1)

    if labels == [], do: ["Gameplay print"], else: labels
  end
end
