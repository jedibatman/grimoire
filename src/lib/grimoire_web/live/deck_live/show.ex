defmodule GrimoireWeb.DeckLive.Show do
  @moduledoc """
  Authenticated deck-shell detail page.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Decks

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-4xl space-y-8">
        <.header>
          {@deck.name}
          <:subtitle>
            {format_label(@deck.format)} deck shell owned by your Grimoire account.
          </:subtitle>
          <:actions>
            <div class="flex flex-col gap-3 sm:flex-row sm:items-center">
              <.button navigate={~p"/decks"} class="w-full sm:w-auto">
                <.icon name="hero-arrow-left" /> Decks
              </.button>
              <.button navigate={~p"/decks/#{@deck.id}/edit"} class="w-full sm:w-auto">
                <.icon name="hero-pencil-square" /> Edit deck
              </.button>
            </div>
          </:actions>
        </.header>

        <section class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
          <.list>
            <:card title="Format">{format_label(@deck.format)}</:card>
            <:card title="Notes">{@deck.notes || "—"}</:card>
            <:card title="Owner">{@current_scope.user.email}</:card>
            <:card title="Deck ID"><code>{@deck.id}</code></:card>
          </.list>
        </section>

        <section
          id="deck-empty-shell"
          class="rounded-3xl border border-dashed border-base-300 bg-base-100 px-6 py-10 text-center shadow-sm"
        >
          <div class="mx-auto max-w-2xl space-y-3">
            <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
              Deck editor
            </p>
            <h2 class="text-2xl font-semibold text-base-content">No cards added yet</h2>
            <p class="text-sm leading-6 text-base-content/70">
              Mainboard, sideboard, and maybeboard editing lands in the next task. This shell is ready for that scoped entry work.
            </p>
          </div>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(%{"id" => id}, _session, socket) do
    {:ok,
     socket
     |> assign(:page_title, "Deck")
     |> assign_deck(id)}
  end

  defp assign_deck(socket, id) do
    case Decks.fetch_deck(socket.assigns.current_scope, id) do
      {:ok, deck} ->
        socket
        |> assign(:deck, deck)
        |> assign(:page_title, deck.name)

      {:error, :not_found} ->
        socket
        |> put_flash(:error, "Deck not found.")
        |> push_navigate(to: ~p"/decks")
    end
  end

  defp format_label(format) when is_atom(format) do
    format
    |> Atom.to_string()
    |> String.replace("_", " ")
    |> String.capitalize()
  end
end
