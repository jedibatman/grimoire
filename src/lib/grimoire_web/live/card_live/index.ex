defmodule GrimoireWeb.CardLive.Index do
  use GrimoireWeb, :live_view

  alias Grimoire.Collection
  alias Grimoire.Localization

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
            <.button variant="primary" navigate={~p"/catalog/mtg/cards"}>
              <.icon name="hero-magnifying-glass" /> Search MTG catalog
            </.button>
            <.button navigate={~p"/cards/new?#{%{game: "other"}}"}>Manual add</.button>
          </:actions>
        </.header>

        <section class="rounded-2xl border border-base-300 bg-base-100 shadow-sm">
          <.table
            id="cards"
            rows={@streams.cards}
            row_click={fn {_id, card} -> JS.navigate(~p"/cards/#{card.id}") end}
          >
            <:col :let={{_id, card}} label="Game">{format_enum(card.game)}</:col>
            <:col :let={{_id, card}} label="Card">{card.name}</:col>
            <:col :let={{_id, card}} label="Printing">{printing_label(card)}</:col>
            <:col :let={{_id, card}} label="Source">{source_label(card)}</:col>
            <:col :let={{_id, card}} label="Qty">{card.copy_count}</:col>
            <:col :let={{_id, card}} label="Finish">{format_finish(card.finish)}</:col>
            <:col :let={{_id, card}} label="Condition">{format_enum(card.condition)}</:col>
            <:col :let={{_id, card}} label="Est. value">
              {format_usd(card.estimated_value_usd, card.valuation_status, @locale)}
            </:col>
            <:col :let={{_id, card}} label="Notes">{card.notes || "—"}</:col>
            <:action :let={{_id, card}}>
              <div class="sr-only">
                <.link navigate={~p"/cards/#{card.id}"}>Show</.link>
              </div>
              <.link navigate={~p"/cards/#{card.id}/edit"}>Edit</.link>
            </:action>
            <:action :let={{id, card}}>
              <.link
                phx-click={JS.push("delete", value: %{id: card.id}) |> hide("##{id}")}
                data-confirm="Delete this card?"
              >
                Delete
              </.link>
            </:action>
          </.table>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(_params, _session, socket) do
    if connected?(socket) do
      Collection.subscribe_cards(socket.assigns.current_scope)
    end

    {:ok,
     socket
     |> assign(:page_title, "Collection")
     |> stream(:cards, list_cards(socket.assigns.current_scope))}
  end

  @impl true
  def handle_event("delete", %{"id" => id}, socket) do
    card = Collection.get_card!(socket.assigns.current_scope, id)
    {:ok, _} = Collection.delete_card(socket.assigns.current_scope, card)

    {:noreply, stream(socket, :cards, list_cards(socket.assigns.current_scope), reset: true)}
  end

  @impl true
  def handle_info(:changed, socket) do
    {:noreply, stream(socket, :cards, list_cards(socket.assigns.current_scope), reset: true)}
  end

  defp list_cards(current_scope) do
    Collection.list_cards(current_scope)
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

  defp format_finish(value) when is_atom(value),
    do: value |> Atom.to_string() |> String.capitalize()

  defp format_finish(_value), do: "—"

  defp format_usd(_value, :missing_finish, _locale), do: "Need finish"
  defp format_usd(_value, :missing_price, _locale), do: "Unavailable"
  defp format_usd(nil, _status, _locale), do: "—"

  defp format_usd(value, _status, locale), do: Localization.format_currency(value, :usd, locale)
end
