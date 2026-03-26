defmodule GrimoireWeb.CatalogLive.Show do
  @moduledoc """
  Detail UI for a single MTG Oracle card and its available local prints.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Catalog

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-8">
        <.header>
          {@oracle_card.name}
          <:subtitle>
            {@oracle_card.print_count} local printings for this Oracle card.
          </:subtitle>
          <:actions>
            <.button navigate={back_path(@query_state)}>
              <.icon name="hero-arrow-left" /> Back to search
            </.button>
          </:actions>
        </.header>

        <div class="grid gap-8 lg:grid-cols-[18rem_minmax(0,1fr)]">
          <section class="rounded-2xl border border-base-300 bg-base-100 p-4 shadow-sm">
            <p class="mb-3 text-xs font-semibold uppercase tracking-[0.25em] text-base-content/50">
              Featured print
            </p>
            <img
              :if={featured_image_uri(@oracle_card)}
              src={featured_image_uri(@oracle_card)}
              alt={"#{@oracle_card.name} featured print image"}
              class="mx-auto w-full rounded-xl border border-base-300 object-cover"
              loading="lazy"
            />
            <div
              :if={!featured_image_uri(@oracle_card)}
              class="flex aspect-[5/7] items-center justify-center rounded-xl border border-dashed border-base-300 text-sm text-base-content/60"
            >
              No image available
            </div>
          </section>

          <section class="space-y-6">
            <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
              <.list>
                <:card title="Card name">{@oracle_card.name}</:card>
                <:card :if={@oracle_card.face_names != []} title="Face names">
                  {Enum.join(@oracle_card.face_names, " • ")}
                </:card>
                <:card title="Standard-family printings">
                  {@oracle_card.standard_family_print_count}
                </:card>
                <:card title="Total printings">{@oracle_card.print_count}</:card>
                <:card title="Featured print">
                  <code>{@oracle_card.featured_print_id || "—"}</code>
                </:card>
                <:card title="Scryfall">
                  <.link
                    :if={featured_scryfall_uri(@oracle_card)}
                    href={featured_scryfall_uri(@oracle_card)}
                    target="_blank"
                    class="link link-primary"
                  >
                    Open featured print on Scryfall
                  </.link>
                  <span :if={!featured_scryfall_uri(@oracle_card)}>—</span>
                </:card>
                <:card title="Oracle ID"><code>{@oracle_card.id}</code></:card>
              </.list>
            </section>

            <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
              <div class="flex items-center justify-between">
                <div>
                  <h2 class="text-lg font-semibold">Standard-family printings</h2>
                  <p class="text-sm text-base-content/70">
                    These printings belong to a mainline Standard release or one of its linked child sets.
                  </p>
                </div>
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
                <div
                  :for={print <- @grouped_prints.standard_family_prints}
                  class="flex flex-col gap-4 rounded-xl border border-base-300 px-4 py-3 md:flex-row md:items-center md:justify-between"
                >
                  <div>
                    <p class="font-medium flex items-center gap-2">
                      <img
                        :if={print.icon_svg_uri}
                        src={print.icon_svg_uri}
                        alt=""
                        class="h-4 w-4 shrink-0"
                      />
                      <span>{print.set_name}</span>
                    </p>
                    <p class="text-sm text-base-content/70">
                      {print.set_code} • #{print.collector_number} • {format_release_date(
                        print.released_at
                      )}
                    </p>
                    <p class="text-xs text-base-content/60">
                      {format_label(print.set_type)} • {format_label(print.rarity)} • {format_label(
                        print.layout
                      )}
                    </p>
                  </div>
                  <div class="flex flex-wrap gap-2">
                    <.link
                      :if={print.scryfall_uri}
                      href={print.scryfall_uri}
                      target="_blank"
                      class="btn btn-outline btn-sm"
                    >
                      Scryfall
                    </.link>
                    <.button variant="primary" navigate={collection_path(print.id, @query_state)}>
                      {collection_action_label(@query_state)}
                    </.button>
                  </div>
                </div>
              </div>
            </section>

            <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
              <div class="flex items-center justify-between">
                <div>
                  <h2 class="text-lg font-semibold">Other printings</h2>
                  <p class="text-sm text-base-content/70">
                    Additional promos, supplemental products, and reprints for the same Oracle card.
                  </p>
                </div>
              </div>

              <div
                :if={Enum.empty?(@grouped_prints.other_prints)}
                class="mt-4 text-sm text-base-content/70"
              >
                No additional printings were found in the local catalog.
              </div>

              <div :if={!Enum.empty?(@grouped_prints.other_prints)} class="mt-4 space-y-3">
                <div
                  :for={print <- @grouped_prints.other_prints}
                  class="flex flex-col gap-4 rounded-xl border border-base-300 px-4 py-3 md:flex-row md:items-center md:justify-between"
                >
                  <div>
                    <p class="font-medium flex items-center gap-2">
                      <img
                        :if={print.icon_svg_uri}
                        src={print.icon_svg_uri}
                        alt=""
                        class="h-4 w-4 shrink-0"
                      />
                      <span>{print.set_name}</span>
                    </p>
                    <p class="text-sm text-base-content/70">
                      {print.set_code} • #{print.collector_number} • {format_release_date(
                        print.released_at
                      )}
                    </p>
                    <p class="text-xs text-base-content/60">
                      {format_label(print.set_type)} • {format_label(print.rarity)} • {format_label(
                        print.layout
                      )}
                    </p>
                  </div>
                  <div class="flex flex-wrap gap-2">
                    <.link
                      :if={print.scryfall_uri}
                      href={print.scryfall_uri}
                      target="_blank"
                      class="btn btn-outline btn-sm"
                    >
                      Scryfall
                    </.link>
                    <.button variant="primary" navigate={collection_path(print.id, @query_state)}>
                      {collection_action_label(@query_state)}
                    </.button>
                  </div>
                </div>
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
      oracle_card = Catalog.get_mtg_oracle_card!(id)

      {:ok,
       socket
       |> assign(:page_title, oracle_card.name)
       |> assign(:oracle_card, oracle_card)
       |> assign(:grouped_prints, Catalog.list_grouped_mtg_prints(oracle_card))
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

  defp back_path(query_state) do
    params =
      query_state
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/catalog/mtg/cards?#{params}"
  end

  defp featured_image_uri(oracle_card) do
    case Map.get(oracle_card.payload, "image_uris") do
      %{"normal" => uri} -> uri
      _ -> first_face_image_uri(oracle_card.payload)
    end
  end

  defp featured_scryfall_uri(oracle_card) do
    Map.get(oracle_card.payload, "scryfall_uri")
  end

  defp first_face_image_uri(%{"card_faces" => faces}) when is_list(faces) do
    Enum.find_value(faces, fn face ->
      get_in(face, ["image_uris", "normal"])
    end)
  end

  defp first_face_image_uri(_payload), do: nil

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
