defmodule GrimoireWeb.CatalogLive.Show do
  @moduledoc """
  Detail UI for a single MTG catalog printing.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Catalog

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-8">
        <.header>
          {@catalog_card.name}
          <:subtitle>
            {@catalog_card.set_name} • {@catalog_card.set_code} #{@catalog_card.collector_number}
          </:subtitle>
          <:actions>
            <.button navigate={back_path(@query_state)}>
              <.icon name="hero-arrow-left" /> Back to search
            </.button>
            <.button variant="primary" navigate={collection_path(@catalog_card.id, @query_state)}>
              <.icon name="hero-plus" /> {collection_action_label(@query_state)}
            </.button>
          </:actions>
        </.header>

        <div class="grid gap-8 lg:grid-cols-[18rem_minmax(0,1fr)]">
          <section class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
            <img
              :if={@catalog_card.image_uri}
              src={@catalog_card.image_uri}
              alt={"#{@catalog_card.name} card image"}
              class="mx-auto w-full rounded-xl border border-base-300 object-cover"
              loading="lazy"
            />
            <div
              :if={!@catalog_card.image_uri}
              class="flex aspect-[5/7] items-center justify-center rounded-xl border border-dashed border-base-300 text-sm text-base-content/60"
            >
              No image available
            </div>
          </section>

          <section class="space-y-6">
            <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
              <.list>
                <:card title="Card name">{@catalog_card.name}</:card>
                <:card :if={@catalog_card.face_names != []} title="Face names">
                  {Enum.join(@catalog_card.face_names, " • ")}
                </:card>
                <:card title="Set">{@catalog_card.set_name}</:card>
                <:card title="Set code">{@catalog_card.set_code}</:card>
                <:card title="Collector number">{@catalog_card.collector_number}</:card>
                <:card title="Released">{format_release_date(@catalog_card.released_at)}</:card>
                <:card title="Layout">{format_label(@catalog_card.layout)}</:card>
                <:card title="Rarity">{format_label(@catalog_card.rarity)}</:card>
                <:card title="Scryfall">
                  <.link href={@catalog_card.scryfall_uri} target="_blank" class="link link-primary">
                    Open printing on Scryfall
                  </.link>
                </:card>
                <:card title="Catalog ID"><code>{@catalog_card.id}</code></:card>
              </.list>
            </section>

            <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
              <div class="flex items-center justify-between">
                <div>
                  <h2 class="text-lg font-semibold">Related printings</h2>
                  <p class="text-sm text-base-content/70">
                    Other local printings for the same Oracle card.
                  </p>
                </div>
              </div>

              <div :if={Enum.empty?(@related_printings)} class="mt-4 text-sm text-base-content/70">
                No related printings were found in the local catalog yet.
              </div>

              <div :if={!Enum.empty?(@related_printings)} class="mt-4 space-y-3">
                <.link
                  :for={printing <- @related_printings}
                  navigate={related_path(printing.id, @query_state)}
                  class="flex items-center justify-between rounded-xl border border-base-300 px-4 py-3 transition hover:border-primary/40 hover:bg-base-200/60"
                >
                  <div>
                    <p class="font-medium">{printing.set_name}</p>
                    <p class="text-sm text-base-content/70">
                      {printing.set_code} • #{printing.collector_number}
                    </p>
                  </div>
                  <span class="text-sm text-base-content/60">
                    {format_release_date(printing.released_at)}
                  </span>
                </.link>
              </div>
            </section>
          </section>
        </div>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(%{"id" => id} = params, _session, socket) do
    if Catalog.catalog_ready?() do
      catalog_card = Catalog.get_mtg_card!(id)

      {:ok,
       socket
       |> assign(:page_title, catalog_card.name)
       |> assign(:catalog_card, catalog_card)
       |> assign(:related_printings, Catalog.list_related_mtg_printings(catalog_card))
       |> assign(:query_state, build_query_state(params))}
    else
      {:ok,
       socket
       |> put_flash(:error, "The MTG catalog has not been synced yet.")
       |> push_navigate(to: ~p"/catalog/mtg/cards")}
    end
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

  defp collection_action_label(%{return_to_card_id: nil}), do: "Add to collection"
  defp collection_action_label(_query_state), do: "Continue editing"

  defp collection_path(catalog_card_id, %{return_to_card_id: nil}) do
    ~p"/cards/new?#{%{catalog_card_id: catalog_card_id}}"
  end

  defp collection_path(catalog_card_id, %{return_to_card_id: card_id, return_to: return_to}) do
    params =
      %{catalog_card_id: catalog_card_id, return_to: return_to}
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/cards/#{card_id}/edit?#{params}"
  end

  defp back_path(query_state) do
    params =
      query_state
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/catalog/mtg/cards?#{params}"
  end

  defp related_path(catalog_card_id, query_state) do
    params =
      query_state
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/catalog/mtg/cards/#{catalog_card_id}?#{params}"
  end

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
