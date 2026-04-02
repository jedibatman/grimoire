defmodule GrimoireWeb.CardLive.Index do
  use GrimoireWeb, :live_view

  alias Grimoire.{Catalog, Collection, Instrumentation, Localization}

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-8">
        <.header>
          Collection
          <:subtitle>
            Manage your personal card inventory with internal ownership and API-backed automation.
          </:subtitle>
          <:actions>
            <.button navigate={~p"/cards/new?#{%{game: "other", acquisition_context: "manual"}}"}>
              Manual add
            </.button>
          </:actions>
        </.header>

        <section class="grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          <article class="rounded-3xl border border-amber-300/60 bg-base-100 p-6 shadow-sm sm:col-span-2 lg:col-span-1">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/60">
              Collection value
            </p>
            <p class="mt-3 text-3xl font-semibold text-primary">
              {Localization.format_currency(@stats.total_value_usd, :usd, @locale)}
            </p>
            <p class="mt-2 text-sm text-base-content/70">
              {collection_value_copy(@stats, @pricing_freshness, @locale)}
            </p>
            <button
              type="button"
              phx-click="sort"
              phx-value-sort="value_desc"
              class="btn btn-sm mt-4"
            >
              Review highest value
            </button>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/60">
              Total copies
            </p>
            <p class="mt-3 text-3xl font-semibold text-base-content">{@stats.total_copies}</p>
            <p class="mt-2 text-sm text-base-content/70">All physical copies saved right now.</p>
          </article>

          <article class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/60">
              Unique cards
            </p>
            <p class="mt-3 text-3xl font-semibold text-base-content">{@stats.unique_cards}</p>
            <p class="mt-2 text-sm text-base-content/70">
              Grouped rows split by print, finish, condition, and notes.
            </p>
          </article>
        </section>

        <section
          id="analytics-entry"
          class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
        >
          <div class="flex flex-col gap-4 lg:flex-row lg:items-center lg:justify-between">
            <div class="space-y-2">
              <p class="text-sm font-semibold uppercase tracking-[0.2em] text-primary/80">
                Premium analytics
              </p>
              <p class="text-xl font-semibold text-base-content">
                Daily snapshot history, movers, losers, and concentration.
              </p>
              <p :if={analytics_access_enabled?(@current_scope)} class="text-sm text-base-content/70">
                Your account can open the premium analytics dashboard right now.
              </p>
              <p :if={!analytics_access_enabled?(@current_scope)} class="text-sm text-base-content/70">
                Analytics access is granted manually per account in this phase. Ask an operator to grant access to unlock the paid analytics surface.
              </p>
            </div>

            <div class="flex shrink-0 items-center gap-3">
              <.button :if={analytics_access_enabled?(@current_scope)} navigate={~p"/analytics"}>
                Open analytics
              </.button>
              <span
                :if={!analytics_access_enabled?(@current_scope)}
                class="rounded-full border border-base-300 bg-base-200 px-4 py-2 text-sm font-semibold text-base-content/70"
              >
                Locked for this account
              </span>
            </div>
          </div>
        </section>

        <section id="collection-add-contexts" class="grid gap-3 sm:grid-cols-2 lg:grid-cols-3">
          <button
            type="button"
            phx-click="choose_add_context"
            phx-value-context="single_card"
            class="rounded-3xl border border-base-300 bg-base-100 p-5 text-left shadow-sm transition hover:-translate-y-0.5 hover:border-primary/35 hover:shadow-md"
          >
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-primary/80">
              Single-card add
            </p>
            <p class="mt-3 text-lg font-semibold text-base-content">
              Find one card, then lock the print.
            </p>
            <p class="mt-2 text-sm text-base-content/70">
              Search the MTG catalog for a specific card and continue into the full collection form.
            </p>
          </button>

          <button
            type="button"
            phx-click="choose_add_context"
            phx-value-context="pack"
            class="rounded-3xl border border-base-300 bg-base-100 p-5 text-left shadow-sm transition hover:-translate-y-0.5 hover:border-primary/35 hover:shadow-md"
          >
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-primary/80">Pack add</p>
            <p class="mt-3 text-lg font-semibold text-base-content">Start from the opened set.</p>
            <p class="mt-2 text-sm text-base-content/70">
              Narrow the same catalog flow by set, then confirm the exact print before saving copies.
            </p>
          </button>

          <.link
            navigate={~p"/cards/new?#{%{game: "other", acquisition_context: "manual"}}"}
            class="rounded-3xl border border-base-300 bg-base-100 p-5 text-left shadow-sm transition hover:-translate-y-0.5 hover:border-primary/35 hover:shadow-md"
          >
            <p class="text-sm font-semibold uppercase tracking-[0.2em] text-primary/80">Manual add</p>
            <p class="mt-3 text-lg font-semibold text-base-content">Capture a fallback record.</p>
            <p class="mt-2 text-sm text-base-content/70">
              Use the manual form for non-MTG entries or unsupported catalog cases.
            </p>
          </.link>
        </section>

        <section class="space-y-4">
          <div class="flex flex-col gap-3 rounded-3xl border border-base-300 bg-base-100 p-5 shadow-sm lg:flex-row lg:items-center lg:justify-between">
            <div class="space-y-1">
              <p class="text-lg font-semibold text-base-content">Grouped collection</p>
              <p class="text-sm text-base-content/70">
                Default order stays anchored on card identity, with value as an optional secondary view.
              </p>
            </div>

            <div class="inline-flex w-full flex-col gap-2 sm:w-auto sm:flex-row sm:items-center">
              <span class="text-sm font-medium text-base-content/70">Sort</span>
              <div class="inline-flex rounded-full border border-base-300 bg-base-200 p-1">
                <button
                  type="button"
                  phx-click="sort"
                  phx-value-sort="name_identity"
                  class={sort_button_classes(@sort == :name_identity)}
                >
                  Name / identity
                </button>
                <button
                  type="button"
                  phx-click="sort"
                  phx-value-sort="value_desc"
                  class={sort_button_classes(@sort == :value_desc)}
                >
                  Highest value
                </button>
              </div>
            </div>
          </div>

          <div id="cards" phx-update="stream" class="space-y-4">
            <article
              :for={{dom_id, card} <- @streams.cards}
              id={dom_id}
              class="rounded-3xl border border-base-300 bg-base-100 p-5 shadow-sm"
            >
              <div class="flex flex-col gap-4 lg:flex-row lg:items-center lg:justify-between">
                <.link navigate={~p"/cards/#{card.id}"} class="block flex-1 rounded-2xl">
                  <div class="flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
                    <div class="space-y-3">
                      <div class="space-y-1">
                        <p class="text-xl font-semibold text-base-content">{card.name}</p>
                        <p class="text-sm text-base-content/70">{printing_label(card)}</p>
                      </div>

                      <div class="flex flex-wrap gap-2 text-xs font-medium text-base-content/75">
                        <span class="rounded-full bg-base-200 px-3 py-1">
                          {card.copy_count} {copy_label(card.copy_count)}
                        </span>
                        <span class="rounded-full bg-base-200 px-3 py-1">
                          {format_finish(card.finish)}
                        </span>
                        <span class="rounded-full bg-base-200 px-3 py-1">
                          {format_enum(card.condition)}
                        </span>
                        <span class="rounded-full bg-base-200 px-3 py-1">{source_label(card)}</span>
                      </div>

                      <p :if={present?(card.notes)} class="text-sm text-base-content/65">
                        {card.notes}
                      </p>
                    </div>

                    <div class="space-y-1 text-left sm:text-right">
                      <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/55">
                        Estimated value
                      </p>
                      <p class="text-2xl font-semibold text-base-content">
                        {format_usd(card.estimated_value_usd, card.valuation_status, @locale)}
                      </p>
                    </div>
                  </div>
                </.link>

                <div class="flex w-full shrink-0 flex-col gap-2 sm:w-auto sm:flex-row sm:items-center">
                  <.button navigate={~p"/cards/#{card.id}/edit"} class="btn btn-sm w-full sm:w-auto">
                    Edit
                  </.button>
                  <button
                    type="button"
                    phx-click={JS.push("delete", value: %{id: card.id}) |> hide("##{dom_id}")}
                    data-confirm="Delete this card?"
                    class="btn btn-sm btn-outline btn-error w-full sm:w-auto"
                  >
                    Delete
                  </button>
                </div>
              </div>
            </article>
          </div>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(_params, _session, socket) do
    device_class = Instrumentation.device_class_from_socket(socket)

    if connected?(socket) do
      Collection.subscribe_cards(socket.assigns.current_scope)

      _ =
        Instrumentation.track_value_surface_engaged(
          socket.assigns.current_scope,
          :collection_overview,
          surface: :collection_index,
          device_class: device_class
        )
    end

    {:ok,
     socket
     |> assign(:page_title, "Collection")
     |> assign(:sort, :name_identity)
     |> assign(:device_class, device_class)}
  end

  @impl true
  def handle_params(params, _uri, socket) do
    {:noreply, load_collection(socket, parse_sort(params))}
  end

  @impl true
  def handle_event("choose_add_context", %{"context" => context}, socket) do
    acquisition_context = Instrumentation.normalize_acquisition_context(context)

    if acquisition_context do
      _ =
        Instrumentation.track_add_context_selected(
          socket.assigns.current_scope,
          acquisition_context,
          surface: :collection_index,
          device_class: socket.assigns.device_class
        )
    end

    {:noreply, push_navigate(socket, to: catalog_path(acquisition_context || :single_card))}
  end

  @impl true
  def handle_event("sort", %{"sort" => sort_param}, socket) do
    sort = parse_sort(%{"sort" => sort_param})

    if sort == :value_desc do
      _ =
        Instrumentation.track_value_surface_engaged(
          socket.assigns.current_scope,
          :highest_value_sort,
          surface: :collection_index,
          device_class: socket.assigns.device_class,
          metadata: [sort: :value_desc]
        )
    end

    {:noreply, push_patch(socket, to: sort_patch(sort))}
  end

  @impl true
  def handle_event("delete", %{"id" => id}, socket) do
    card = Collection.get_card!(socket.assigns.current_scope, id)
    {:ok, _} = Collection.delete_card(socket.assigns.current_scope, card)

    {:noreply, load_collection(socket, socket.assigns.sort)}
  end

  @impl true
  def handle_info(:changed, socket) do
    {:noreply, load_collection(socket, socket.assigns.sort)}
  end

  defp load_collection(socket, sort) do
    socket
    |> assign(:sort, sort)
    |> assign(:stats, Collection.collection_stats(socket.assigns.current_scope))
    |> assign(:pricing_freshness, Catalog.mtg_pricing_freshness())
    |> stream(:cards, list_cards(socket.assigns.current_scope, sort), reset: true)
  end

  defp list_cards(current_scope, :value_desc) do
    Collection.list_cards(current_scope, sort: :value_desc)
  end

  defp list_cards(current_scope, _sort) do
    Collection.list_cards(current_scope)
  end

  defp parse_sort(%{"sort" => "value_desc"}), do: :value_desc
  defp parse_sort(_params), do: :name_identity

  defp catalog_path(:pack), do: ~p"/catalog/mtg/cards?#{%{acquisition_context: "pack"}}"
  defp catalog_path(_context), do: ~p"/catalog/mtg/cards?#{%{acquisition_context: "single_card"}}"

  defp sort_patch(:value_desc), do: ~p"/cards?#{%{sort: "value_desc"}}"
  defp sort_patch(_sort), do: ~p"/cards?#{%{sort: "name_identity"}}"

  defp sort_button_classes(true) do
    "rounded-full bg-primary px-4 py-2 text-sm font-semibold text-primary-content shadow-sm"
  end

  defp sort_button_classes(false) do
    "rounded-full px-4 py-2 text-sm font-semibold text-base-content/75 transition hover:bg-base-100"
  end

  defp collection_value_copy(%{priced_groups: 0}, _pricing_freshness, _locale) do
    "No priced groups yet. Add catalog-backed cards with finish and price data to build a collection value."
  end

  defp collection_value_copy(
         _stats,
         %{status: :fresh, last_refreshed_at: last_refreshed_at},
         locale
       ) do
    "Based on MTG prices refreshed #{Localization.format_datetime(last_refreshed_at, locale)}."
  end

  defp collection_value_copy(
         _stats,
         %{status: :stale, last_refreshed_at: last_refreshed_at},
         locale
       ) do
    "Based on MTG prices last refreshed #{Localization.format_datetime(last_refreshed_at, locale)} and may be stale."
  end

  defp collection_value_copy(_stats, _pricing_freshness, _locale) do
    "No successful pricing refresh has completed yet."
  end

  defp format_enum(value) when is_atom(value) do
    value
    |> Atom.to_string()
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp printing_label(card) do
    [card.set_code, card.collector_number]
    |> Enum.reject(&blank_value?/1)
    |> case do
      [] -> "—"
      parts -> Enum.join(parts, " • ")
    end
  end

  defp source_label(%{catalog_print_id: nil}), do: "Manual"
  defp source_label(_card), do: "Catalog"

  defp blank_value?(value), do: is_nil(value) or value == ""
  defp present?(value), do: not blank_value?(value)

  defp format_finish(value) when is_atom(value),
    do: value |> Atom.to_string() |> String.capitalize()

  defp format_finish(_value), do: "—"

  defp format_usd(_value, :missing_finish, _locale), do: "Need finish"
  defp format_usd(_value, :missing_price, _locale), do: "Unavailable"
  defp format_usd(nil, _status, _locale), do: "—"

  defp format_usd(value, _status, locale), do: Localization.format_currency(value, :usd, locale)

  defp copy_label(1), do: "copy"
  defp copy_label(_count), do: "copies"

  defp analytics_access_enabled?(%{user: %{analytics_access: true}}), do: true
  defp analytics_access_enabled?(_scope), do: false
end
