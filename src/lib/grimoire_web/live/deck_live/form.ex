defmodule GrimoireWeb.DeckLive.Form do
  @moduledoc """
  Authenticated deck-shell create and edit form.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Decks
  alias Grimoire.Decks.Deck

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-3xl space-y-8">
        <.header>
          {@page_title}
          <:subtitle>
            {subtitle(@live_action)}
          </:subtitle>
        </.header>

        <section class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
          <.form for={@form} id="deck-form" phx-change="validate" phx-submit="save">
            <.input
              field={@form[:name]}
              type="text"
              label="Deck name"
              placeholder="Izzet Spells"
              maxlength="120"
              required
            />

            <.input field={@form[:format]} type="select" label="Format" options={@formats} />

            <.input
              field={@form[:notes]}
              type="textarea"
              label="Notes"
              rows="6"
              maxlength="1000"
              placeholder="What the deck is trying to do, what cards you still need, or any build notes you want to keep with the shell."
            />

            <footer class="mt-6 flex flex-col gap-3 sm:flex-row">
              <.button phx-disable-with="Saving..." variant="primary">Save Deck</.button>
              <.button navigate={cancel_path(@live_action, @deck)}>Cancel</.button>
            </footer>
          </.form>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(params, _session, socket) do
    {:ok,
     socket
     |> assign(:formats, Decks.format_options())
     |> apply_action(socket.assigns.live_action, params)}
  end

  @impl true
  def handle_event("validate", %{"deck" => deck_params}, socket) do
    changeset =
      Decks.change_deck(socket.assigns.current_scope, socket.assigns.deck, deck_params)

    {:noreply, assign(socket, :form, to_form(changeset, action: :validate))}
  end

  @impl true
  def handle_event("save", %{"deck" => deck_params}, socket) do
    save_deck(socket, socket.assigns.live_action, deck_params)
  end

  defp apply_action(socket, :new, _params) do
    deck = %Deck{user_id: socket.assigns.current_scope.user.id}
    assign_form(socket, "New Deck", deck)
  end

  defp apply_action(socket, :edit, %{"id" => id}) do
    case Decks.fetch_deck(socket.assigns.current_scope, id) do
      {:ok, deck} -> assign_form(socket, "Edit Deck", deck)
      {:error, :not_found} -> not_found_redirect(socket)
    end
  end

  defp save_deck(socket, :new, deck_params) do
    case Decks.create_deck(socket.assigns.current_scope, deck_params) do
      {:ok, deck} ->
        {:noreply,
         socket
         |> put_flash(:info, "Deck created successfully")
         |> push_navigate(to: ~p"/decks/#{deck.id}")}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply, assign(socket, :form, to_form(changeset))}
    end
  end

  defp save_deck(socket, :edit, deck_params) do
    case Decks.update_deck(socket.assigns.current_scope, socket.assigns.deck, deck_params) do
      {:ok, deck} ->
        {:noreply,
         socket
         |> put_flash(:info, "Deck updated successfully")
         |> push_navigate(to: ~p"/decks/#{deck.id}")}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply, assign(socket, :form, to_form(changeset))}
    end
  end

  defp assign_form(socket, page_title, deck) do
    changeset = Decks.change_deck(socket.assigns.current_scope, deck)

    socket
    |> assign(:page_title, page_title)
    |> assign(:deck, deck)
    |> assign(:form, to_form(changeset))
  end

  defp cancel_path(:edit, %Deck{} = deck), do: ~p"/decks/#{deck.id}"
  defp cancel_path(_live_action, _deck), do: ~p"/decks"

  defp subtitle(:edit),
    do: "Rename the shell, adjust the target format, or refine your build notes."

  defp subtitle(_live_action) do
    "Start with the metadata shell now so entry editing and analytics can build on a real deck record."
  end

  defp not_found_redirect(socket) do
    socket
    |> put_flash(:error, "Deck not found.")
    |> push_navigate(to: ~p"/decks")
  end
end
