defmodule GrimoireWeb.DeckLive.Form do
  @moduledoc """
  Authenticated deck-shell create and edit form.
  """

  use GrimoireWeb, :live_view

  alias Grimoire.Decks
  alias Grimoire.Decks.Deck
  alias Grimoire.Decks.Import, as: DeckImport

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

            <section
              :if={@live_action == :new}
              id="deck-create-import-panel"
              class="mt-6 space-y-4 rounded-2xl border border-base-300 bg-base-200/50 p-4"
            >
              <div>
                <h2 class="text-base font-semibold text-base-content">Import deck list</h2>
                <p class="mt-1 text-sm leading-6 text-base-content/70">
                  Optional. Paste a text deck list here and it will be imported when the deck is created.
                </p>
              </div>

              <.input
                id="deck-create-import-text"
                name="deck_import[text]"
                value={@import_text}
                type="textarea"
                label="Deck list"
                rows="10"
                maxlength={DeckImport.max_upload_bytes()}
                class="w-full textarea font-mono text-sm"
                placeholder="Commander\n1 Kilo, Apogee Mind (EOC) 3\n\nDeck\n1 Sol Ring\n1 Island"
              />

              <div
                :if={@import_preview}
                id="deck-create-import-preview"
                class="rounded-xl border border-error/40 bg-error/10 p-4"
              >
                <p class="text-sm font-semibold text-error">
                  {create_import_preview_title(@import_preview)}
                </p>
                <p class="mt-1 text-sm leading-6 text-base-content/70">
                  Deck creation was not saved. Resolve the import issues and save the deck again.
                </p>
                <div :if={@import_preview.issues != []} class="mt-3 space-y-2">
                  <article
                    :for={issue <- @import_preview.issues}
                    class="rounded-lg border border-error/30 bg-base-100 p-3"
                  >
                    <p class="text-xs font-semibold uppercase tracking-wide text-error">
                      {create_import_issue_label(issue)}
                    </p>
                    <p class="mt-1 text-sm text-base-content">{issue.message}</p>
                    <p :if={issue.raw_line} class="mt-1 font-mono text-xs text-base-content/60">
                      {issue.raw_line}
                    </p>
                  </article>
                </div>
              </div>
            </section>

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
  def handle_event("validate", %{"deck" => deck_params} = params, socket) do
    changeset =
      Decks.change_deck(socket.assigns.current_scope, socket.assigns.deck, deck_params)

    {:noreply,
     socket
     |> assign(:form, to_form(changeset, action: :validate))
     |> assign_import_text(import_text_from_params(params))}
  end

  @impl true
  def handle_event("save", %{"deck" => deck_params} = params, socket) do
    save_deck(socket, socket.assigns.live_action, deck_params, import_params_from_params(params))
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

  defp save_deck(socket, :new, deck_params, import_params) do
    case Decks.create_deck_with_import(socket.assigns.current_scope, deck_params, import_params) do
      {:ok, deck} ->
        {:noreply,
         socket
         |> put_flash(:info, deck_created_flash(import_params))
         |> push_navigate(to: ~p"/decks/#{deck.id}")}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply,
         socket
         |> assign(:form, to_form(changeset))
         |> assign_import_text(import_text_from_import_params(import_params))}

      {:error, {:import_preview, %DeckImport.Preview{} = preview}} ->
        changeset =
          Decks.change_deck(socket.assigns.current_scope, socket.assigns.deck, deck_params)

        {:noreply,
         socket
         |> assign(:form, to_form(changeset, action: :validate))
         |> assign(:import_text, preview.source_text)
         |> assign(:import_preview, preview)
         |> put_flash(:error, "Resolve import issues before creating the deck.")}
    end
  end

  defp save_deck(socket, :edit, deck_params, _import_params) do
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
    |> assign(:import_text, "")
    |> assign(:import_preview, nil)
  end

  defp cancel_path(:edit, %Deck{} = deck), do: ~p"/decks/#{deck.id}"
  defp cancel_path(_live_action, _deck), do: ~p"/decks"

  defp subtitle(:edit),
    do: "Rename the shell, adjust the target format, or refine your build notes."

  defp subtitle(_live_action) do
    "Start with the metadata shell now so entry editing and analytics can build on a real deck record."
  end

  defp assign_import_text(socket, text) do
    text = text || ""

    if socket.assigns.import_text == text do
      socket
    else
      socket
      |> assign(:import_text, text)
      |> assign(:import_preview, nil)
    end
  end

  defp import_params_from_params(params), do: Map.get(params, "deck_import", %{})

  defp import_text_from_params(params) do
    params
    |> import_params_from_params()
    |> import_text_from_import_params()
  end

  defp import_text_from_import_params(import_params) do
    Map.get(import_params || %{}, "text") || Map.get(import_params || %{}, :text) || ""
  end

  defp deck_created_flash(import_params) do
    if import_text_from_import_params(import_params) |> String.trim() == "" do
      "Deck created successfully"
    else
      "Deck created and import saved."
    end
  end

  defp create_import_preview_title(%DeckImport.Preview{complete?: true}), do: "Import ready"
  defp create_import_preview_title(%DeckImport.Preview{}), do: "Import needs attention"

  defp create_import_issue_label(%DeckImport.Issue{severity: severity, line_number: nil}) do
    severity |> Atom.to_string() |> String.capitalize()
  end

  defp create_import_issue_label(%DeckImport.Issue{severity: severity, line_number: line_number}) do
    "#{severity |> Atom.to_string() |> String.capitalize()} line #{line_number}"
  end

  defp not_found_redirect(socket) do
    socket
    |> put_flash(:error, "Deck not found.")
    |> push_navigate(to: ~p"/decks")
  end
end
