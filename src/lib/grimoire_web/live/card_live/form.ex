defmodule GrimoireWeb.CardLive.Form do
  use GrimoireWeb, :live_view

  alias Grimoire.Collection
  alias Grimoire.Collection.Card

  @games [
    {"Magic: The Gathering", :mtg},
    {"Pokemon", :pokemon},
    {"Disney Lorcana", :lorcana},
    {"Yu-Gi-Oh!", :yugioh},
    {"Other", :other}
  ]

  @conditions [
    {"Mint", :mint},
    {"Near Mint", :near_mint},
    {"Light Played", :light_played},
    {"Moderately Played", :moderately_played},
    {"Heavily Played", :heavily_played},
    {"Damaged", :damaged}
  ]

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-3xl space-y-8">
        <.header>
          {@page_title}
          <:subtitle>
            Capture the exact printing, condition, and quantity you have on hand.
          </:subtitle>
        </.header>

        <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
          <.form for={@form} id="card-form" phx-change="validate" phx-submit="save">
            <div class="grid gap-6 md:grid-cols-2">
              <.input field={@form[:game]} type="select" label="Game" options={@games} />
              <.input field={@form[:condition]} type="select" label="Condition" options={@conditions} />
              <.input field={@form[:name]} type="text" label="Card name" />
              <.input field={@form[:quantity]} type="number" min="1" label="Quantity" />
              <.input field={@form[:set_code]} type="text" label="Set code" placeholder="LEA" />
              <.input field={@form[:collector_number]} type="text" label="Collector number" />
            </div>

            <div class="mt-6">
              <.input
                field={@form[:notes]}
                type="textarea"
                label="Notes"
                placeholder="Foil, signed, altered art, binder location, acquisition notes..."
              />
            </div>

            <footer class="mt-6 flex flex-col gap-3 sm:flex-row">
              <.button phx-disable-with="Saving..." variant="primary">Save Card</.button>
              <.button navigate={return_path(@current_scope, @return_to, @card)}>Cancel</.button>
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
     |> assign(:return_to, return_to(params["return_to"]))
     |> apply_action(socket.assigns.live_action, params)}
  end

  defp return_to("show"), do: "show"
  defp return_to(_), do: "index"

  defp apply_action(socket, :edit, %{"id" => id}) do
    card = Collection.get_card!(socket.assigns.current_scope, id)

    socket
    |> assign(:page_title, "Edit Card")
    |> assign(:card, card)
    |> assign(:games, @games)
    |> assign(:conditions, @conditions)
    |> assign(:form, to_form(Collection.change_card(socket.assigns.current_scope, card)))
  end

  defp apply_action(socket, :new, _params) do
    card = %Card{user_id: socket.assigns.current_scope.user.id}

    socket
    |> assign(:page_title, "New Card")
    |> assign(:card, card)
    |> assign(:games, @games)
    |> assign(:conditions, @conditions)
    |> assign(:form, to_form(Collection.change_card(socket.assigns.current_scope, card)))
  end

  @impl true
  def handle_event("validate", %{"card" => card_params}, socket) do
    changeset =
      Collection.change_card(socket.assigns.current_scope, socket.assigns.card, card_params)

    {:noreply, assign(socket, form: to_form(changeset, action: :validate))}
  end

  def handle_event("save", %{"card" => card_params}, socket) do
    save_card(socket, socket.assigns.live_action, card_params)
  end

  defp save_card(socket, :edit, card_params) do
    case Collection.update_card(socket.assigns.current_scope, socket.assigns.card, card_params) do
      {:ok, card} ->
        {:noreply,
         socket
         |> put_flash(:info, "Card updated successfully")
         |> push_navigate(
           to: return_path(socket.assigns.current_scope, socket.assigns.return_to, card)
         )}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply, assign(socket, form: to_form(changeset))}
    end
  end

  defp save_card(socket, :new, card_params) do
    case Collection.create_card(socket.assigns.current_scope, card_params) do
      {:ok, card} ->
        {:noreply,
         socket
         |> put_flash(:info, "Card created successfully")
         |> push_navigate(
           to: return_path(socket.assigns.current_scope, socket.assigns.return_to, card)
         )}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply, assign(socket, form: to_form(changeset))}
    end
  end

  defp return_path(_scope, "index", _card), do: ~p"/cards"
  defp return_path(_scope, "show", card), do: ~p"/cards/#{card}"
end
