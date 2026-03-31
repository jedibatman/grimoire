defmodule GrimoireWeb.CardLive.Show do
  use GrimoireWeb, :live_view

  alias Grimoire.Collection
  alias Grimoire.Instrumentation
  alias Grimoire.Localization

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-3xl space-y-8">
        <.header>
          {@card.name}
          <:subtitle>
            {format_enum(@card.game)} entry owned by your internal Grimoire account.
          </:subtitle>
          <:actions>
            <div class="flex flex-col gap-3 sm:flex-row sm:items-center">
              <.button navigate={~p"/cards"} class="w-full sm:w-auto">
                <.icon name="hero-arrow-left" />
              </.button>
              <.button
                :if={catalog_detail_id(@card)}
                navigate={~p"/catalog/mtg/cards/#{catalog_detail_id(@card)}"}
                class="w-full sm:w-auto"
              >
                <.icon name="hero-sparkles" /> Catalog details
              </.button>
              <.button
                variant="primary"
                navigate={~p"/cards/#{@card.id}/edit?return_to=show"}
                class="w-full sm:w-auto"
              >
                <.icon name="hero-pencil-square" /> Edit card
              </.button>
            </div>
          </:actions>
        </.header>

        <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
          <.list>
            <:card title="Game">{format_enum(@card.game)}</:card>
            <:card title="Source">{source_label(@card)}</:card>
            <:card title="Set code">{@card.set_code || "—"}</:card>
            <:card title="Collector number">{@card.collector_number || "—"}</:card>
            <:card title="Copies">{@card.copy_count}</:card>
            <:card title="Finish">{format_enum(@card.finish)}</:card>
            <:card title="Condition">{format_enum(@card.condition)}</:card>
            <:card title="Unit price">{format_usd(@card.unit_price_usd, @locale)}</:card>
            <:card title="Estimated value">{format_value(@card, @locale)}</:card>
            <:card title="Notes">{@card.notes || "—"}</:card>
            <:card :if={@card.catalog_print_id} title="Catalog print ID">
              <code>{@card.catalog_print_id}</code>
            </:card>
            <:card title="Record ID"><code>{@card.id}</code></:card>
          </.list>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(%{"id" => id}, _session, socket) do
    device_class = Instrumentation.device_class_from_socket(socket)

    if connected?(socket) do
      Collection.subscribe_cards(socket.assigns.current_scope)

      _ =
        Instrumentation.track_value_surface_engaged(
          socket.assigns.current_scope,
          :card_detail,
          surface: :card_show,
          device_class: device_class,
          metadata: [card_id: id]
        )
    end

    {:ok,
     socket
     |> assign(:page_title, "Show Card")
     |> assign(:device_class, device_class)
     |> assign(:card, Collection.get_card!(socket.assigns.current_scope, id))}
  end

  @impl true
  def handle_info(:changed, socket) do
    {:noreply, refresh_card(socket)}
  end

  defp format_enum(value) when is_atom(value) do
    value
    |> Atom.to_string()
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp source_label(%{catalog_print_id: nil}), do: "Manual"
  defp source_label(_card), do: "Catalog-backed"

  defp catalog_detail_id(%{catalog_print: %{oracle_card_id: oracle_card_id}}), do: oracle_card_id
  defp catalog_detail_id(_card), do: nil

  defp format_usd(nil, _locale), do: "—"
  defp format_usd(value, locale), do: Localization.format_currency(value, :usd, locale)

  defp format_value(%{valuation_status: :missing_finish}, _locale), do: "Need finish"
  defp format_value(%{valuation_status: :missing_price}, _locale), do: "Unavailable"
  defp format_value(%{estimated_value_usd: nil}, _locale), do: "—"

  defp format_value(%{estimated_value_usd: value}, locale),
    do: Localization.format_currency(value, :usd, locale)

  defp refresh_card(%{assigns: %{current_scope: scope, card: %{id: id}}} = socket) do
    assign(socket, :card, Collection.get_card!(scope, id))
  rescue
    Ecto.NoResultsError ->
      socket
      |> put_flash(:error, "The current card was deleted.")
      |> push_navigate(to: ~p"/cards")
  end
end
