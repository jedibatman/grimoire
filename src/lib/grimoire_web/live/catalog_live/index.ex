defmodule GrimoireWeb.CatalogLive.Index do
  @moduledoc """
  Search UI for the local MTG catalog imported from Scryfall bulk data.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Catalog

  @empty_result %{entries: [], page: 1, page_size: 20, total_entries: 0, total_pages: 1}

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-8">
        <.header>
          MTG Catalog
          <:subtitle>
            Search the local Scryfall-backed print catalog before adding Magic cards to your collection.
          </:subtitle>
          <:actions>
            <.button navigate={~p"/cards"}>
              <.icon name="hero-arrow-left" /> Collection
            </.button>
            <.button navigate={manual_add_path()}>
              Manual add
            </.button>
          </:actions>
        </.header>

        <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
          <.form
            for={@form}
            id="catalog-search-form"
            phx-change="validate_search"
            phx-submit="search"
          >
            <div class="grid gap-4 lg:grid-cols-[minmax(0,1fr)_12rem_12rem_auto]">
              <.input
                field={@form[:q]}
                type="text"
                label="Card name"
                placeholder="Lightning Bolt"
                phx-debounce="250"
                required
              />
              <.input
                field={@form[:set_code]}
                type="text"
                label="Set code"
                placeholder="M11"
                phx-debounce="250"
              />
              <.input
                field={@form[:collector_number]}
                type="text"
                label="Collector number"
                placeholder="146"
                phx-debounce="250"
              />
              <div class="flex items-end">
                <.button variant="primary" class="w-full lg:w-auto">Search</.button>
              </div>
            </div>
          </.form>
        </section>

        <section
          :if={@return_to_card_id}
          class="rounded-2xl border border-warning/30 bg-warning/10 px-5 py-4 text-sm text-base-content"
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
              for the full local snapshot before searching.
            </p>
            <div class="flex flex-wrap gap-3">
              <.button navigate={manual_add_path()}>Continue with manual entry</.button>
            </div>
          </div>
        </section>

        <section
          :if={@catalog_ready && blank_search?(@query_state.q)}
          class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm"
        >
          <div class="space-y-2">
            <h2 class="text-lg font-semibold">Search by card name or face name</h2>
            <p class="text-sm text-base-content/70">
              Results update as you type and are ranked with exact, prefix, and fuzzy matches first.
            </p>
          </div>
        </section>

        <section
          :if={@catalog_ready && !blank_search?(@query_state.q)}
          class="rounded-2xl border border-base-300 bg-base-100 shadow-sm"
        >
          <div class="flex items-center justify-between border-b border-base-300 px-6 py-4">
            <div>
              <h2 class="text-lg font-semibold">Search results</h2>
              <p class="text-sm text-base-content/70">
                {@result.total_entries} matching printings
              </p>
            </div>
          </div>

          <div :if={Enum.empty?(@result.entries)} class="px-6 py-8 text-sm text-base-content/70">
            No printings matched that search. Adjust the name or print filters, or fall back to manual entry.
          </div>

          <.table
            :if={!Enum.empty?(@result.entries)}
            id="catalog-results"
            rows={Enum.with_index(@result.entries, &{"catalog-#{&2}", &1})}
            row_id={fn {row_id, _card} -> row_id end}
            row_click={fn {_row_id, card} -> JS.navigate(detail_path(card, @query_state)) end}
          >
            <:col :let={{_row_id, card}} label="Card">
              <div>
                <p class="font-medium">{card.name}</p>
                <p :if={card.face_names != []} class="text-xs text-base-content/60">
                  {Enum.join(card.face_names, " • ")}
                </p>
              </div>
            </:col>
            <:col :let={{_row_id, card}} label="Printing">
              <div>
                <p>{card.set_name}</p>
                <p class="text-xs text-base-content/60">{card.set_code} • #{card.collector_number}</p>
              </div>
            </:col>
            <:col :let={{_row_id, card}} label="Released">
              {format_release_date(card.released_at)}
            </:col>
            <:col :let={{_row_id, card}} label="Rarity">{format_label(card.rarity)}</:col>
            <:action :let={{_row_id, card}}>
              <.link navigate={detail_path(card, @query_state)}>View</.link>
            </:action>
          </.table>

          <div
            :if={@result.total_pages > 1}
            class="flex items-center justify-between border-t border-base-300 px-6 py-4 text-sm"
          >
            <span>
              Page {@result.page} of {@result.total_pages}
            </span>
            <div class="flex gap-2">
              <.button :if={@result.page > 1} patch={page_path(@query_state, @result.page - 1)}>
                Previous
              </.button>
              <.button
                :if={@result.page < @result.total_pages}
                patch={page_path(@query_state, @result.page + 1)}
              >
                Next
              </.button>
            </div>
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
     |> assign(:return_to, nil)
     |> assign(:return_to_card_id, nil)
     |> assign(:query_state, default_query_state())
     |> assign(:result, @empty_result)
     |> assign(:form, to_form(form_params(default_query_state()), as: :search))}
  end

  @impl true
  def handle_params(params, _uri, socket) do
    query_state = build_query_state(params)
    catalog_ready = Catalog.catalog_ready?()

    result =
      cond do
        not catalog_ready ->
          @empty_result

        blank_search?(query_state.q) ->
          @empty_result

        true ->
          case Catalog.search_mtg_cards(query_state) do
            {:ok, result} -> result
            {:error, :catalog_not_synced} -> @empty_result
          end
      end

    {:noreply,
     socket
     |> assign(:catalog_ready, catalog_ready)
     |> assign(:query_state, query_state)
     |> assign(:return_to, query_state.return_to)
     |> assign(:return_to_card_id, query_state.return_to_card_id)
     |> assign(:result, result)
     |> assign(:form, to_form(form_params(query_state), as: :search))}
  end

  @impl true
  def handle_event("validate_search", %{"search" => search_params}, socket) do
    {:noreply, push_patch(socket, to: search_path(search_params, socket), replace: true)}
  end

  @impl true
  def handle_event("search", %{"search" => search_params}, socket) do
    {:noreply, push_patch(socket, to: search_path(search_params, socket))}
  end

  defp detail_path(card, query_state) do
    params =
      query_state
      |> Map.put(:page, query_state.page)
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/catalog/mtg/cards/#{card.id}?#{params}"
  end

  defp page_path(query_state, page) do
    params =
      query_state
      |> Map.put(:page, page)
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/catalog/mtg/cards?#{params}"
  end

  defp search_path(search_params, socket) do
    params =
      search_params
      |> Map.put("page", "1")
      |> Map.put("return_to_card_id", socket.assigns.return_to_card_id)
      |> Map.put("return_to", socket.assigns.return_to)
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/catalog/mtg/cards?#{params}"
  end

  defp manual_add_path do
    ~p"/cards/new?#{%{game: "other"}}"
  end

  defp build_query_state(params) do
    %{
      q: normalize_value(params["q"]),
      set_code: normalize_value(params["set_code"]),
      collector_number: normalize_value(params["collector_number"]),
      page: normalize_page(params["page"]),
      return_to_card_id: normalize_value(params["return_to_card_id"]),
      return_to: normalize_value(params["return_to"])
    }
  end

  defp default_query_state do
    %{
      q: nil,
      set_code: nil,
      collector_number: nil,
      page: 1,
      return_to_card_id: nil,
      return_to: nil
    }
  end

  defp form_params(query_state) do
    Map.new(query_state, fn {key, value} -> {Atom.to_string(key), value} end)
  end

  defp blank_search?(value), do: is_nil(value) or value == ""

  defp normalize_value(nil), do: nil

  defp normalize_value(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_value(value), do: value

  defp normalize_page(nil), do: 1

  defp normalize_page(value) when is_integer(value) and value > 0, do: value

  defp normalize_page(value) when is_binary(value) do
    case Integer.parse(value) do
      {page, _rest} when page > 0 -> page
      _ -> 1
    end
  end

  defp normalize_page(_value), do: 1

  defp format_release_date(nil), do: "—"
  defp format_release_date(%Date{} = released_at), do: Calendar.strftime(released_at, "%Y-%m-%d")

  defp format_label(nil), do: "—"

  defp format_label(value) when is_binary(value) do
    value
    |> String.replace("_", " ")
    |> String.capitalize()
  end
end
