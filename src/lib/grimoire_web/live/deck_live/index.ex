defmodule GrimoireWeb.DeckLive.Index do
  @moduledoc """
  Authenticated deck index for per-user MTG deck building and playtesting.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Decks

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-5xl space-y-8">
        <.header>
          Decks
          <:subtitle>
            Build MTG decks, compare them against your collection, and open the deck lab for bounded playtesting.
          </:subtitle>
          <:actions>
            <.button navigate={~p"/decks/new"}>
              <.icon name="hero-plus" /> New deck
            </.button>
          </:actions>
        </.header>

        <section
          :if={@decks == []}
          id="deck-empty-state"
          class="rounded-3xl border border-dashed border-base-300 bg-base-100 px-8 py-12 text-center shadow-sm"
        >
          <div class="mx-auto max-w-2xl space-y-3">
            <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
              Deck builder
            </p>
            <h2 class="text-2xl font-semibold text-base-content">No decks yet</h2>
            <p class="text-sm leading-6 text-base-content/70">
              Create your first deck to start tracking entries, collection coverage, and playtest-readiness signals.
            </p>
            <div class="pt-2">
              <.button navigate={~p"/decks/new"}>Create your first deck</.button>
            </div>
          </div>
        </section>

        <section :if={@decks != []} id="decks" class="space-y-4">
          <article
            :for={deck <- @decks}
            id={"decks-#{deck.id}"}
            class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
          >
            <div class="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
              <div class="space-y-3">
                <div class="space-y-1">
                  <.link
                    navigate={~p"/decks/#{deck.id}"}
                    class="text-xl font-semibold text-base-content"
                  >
                    {deck.name}
                  </.link>
                  <p class="text-sm font-medium uppercase tracking-[0.2em] text-primary/80">
                    {format_label(deck.format)}
                  </p>
                </div>

                <p class="text-sm leading-6 text-base-content/70">
                  {deck.notes ||
                    "No notes yet. This deck is ready for mainboard, sideboard, maybeboard, and deck-lab work."}
                </p>
              </div>

              <div class="flex w-full shrink-0 flex-col gap-2 sm:w-auto sm:flex-row sm:items-center">
                <.button navigate={~p"/decks/#{deck.id}"} class="w-full sm:w-auto">
                  Open
                </.button>
                <.button navigate={~p"/decks/#{deck.id}/edit"} class="w-full sm:w-auto">
                  Edit
                </.button>
                <button
                  type="button"
                  phx-click="delete"
                  phx-value-id={deck.id}
                  data-confirm="Delete this deck?"
                  class="btn btn-error btn-outline w-full sm:w-auto"
                >
                  Delete
                </button>
              </div>
            </div>
          </article>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(_params, _session, socket) do
    {:ok,
     socket
     |> assign(:page_title, "Decks")
     |> load_decks()}
  end

  @impl true
  def handle_event("delete", %{"id" => id}, socket) do
    case Decks.fetch_deck(socket.assigns.current_scope, id) do
      {:ok, deck} ->
        {:ok, _deleted_deck} = Decks.delete_deck(socket.assigns.current_scope, deck)

        {:noreply,
         socket
         |> put_flash(:info, "Deck deleted successfully")
         |> load_decks()}

      {:error, :not_found} ->
        {:noreply,
         socket
         |> put_flash(:error, "Deck not found.")
         |> load_decks()}
    end
  end

  defp load_decks(socket) do
    assign(socket, :decks, Decks.list_decks(socket.assigns.current_scope))
  end

  defp format_label(format) when is_atom(format) do
    format
    |> Atom.to_string()
    |> String.replace("_", " ")
    |> String.capitalize()
  end
end
