defmodule GrimoireWeb.CardLive.Form do
  use GrimoireWeb, :live_view

  alias Grimoire.Catalog
  alias Grimoire.Collection
  alias Grimoire.Collection.Card
  alias Grimoire.Instrumentation
  alias GrimoireWeb.CardLive.CatalogEntryForm

  @manual_games [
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

  @manual_finishes [
    {"Nonfoil", :nonfoil},
    {"Foil", :foil},
    {"Etched", :etched}
  ]

  @select_finish_placeholder {"Select a finish", :unknown}
  @legacy_unknown_finish {"Unknown (legacy)", :unknown}
  @condition_assist_upload :condition_assist
  @condition_assist_accept ~w(.jpg .jpeg .png .gif .webp)
  @condition_assist_max_file_size 2_000_000

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-3xl space-y-8">
        <.header>
          {@page_title}
          <:subtitle>
            {CatalogEntryForm.subtitle(@card, @catalog_print, @acquisition_context)}
          </:subtitle>
        </.header>

        <section class="rounded-2xl border border-base-300 bg-base-100 p-6 shadow-sm">
          <CatalogEntryForm.catalog_entry_form
            :if={catalog_backed_new_form?(@live_action, @catalog_print)}
            form={@form}
            catalog_print={@catalog_print}
            conditions={@conditions}
            acquisition_context={@acquisition_context}
            upload={@uploads.condition_assist}
            show_save_and_add_another?={@show_save_and_add_another?}
            change_print_navigate={
              catalog_change_path(
                @card,
                @return_to,
                @acquisition_context,
                @catalog_return_state
              )
            }
            cancel_navigate={
              catalog_backed_page_return_path(
                @catalog_print,
                @acquisition_context,
                @catalog_return_state
              )
            }
          />

          <div
            :if={!catalog_backed_new_form?(@live_action, @catalog_print) and @acquisition_context}
            id="collection-entry-context"
            class="mb-6 rounded-2xl border border-primary/20 bg-primary/5 p-5"
          >
            <p class="text-xs font-semibold uppercase tracking-[0.2em] text-primary/80">
              Collection entry context
            </p>
            <h2 class="mt-2 text-base font-semibold text-base-content">
              {acquisition_context_title(@acquisition_context)}
            </h2>
            <p class="mt-2 text-sm text-base-content/72">
              {acquisition_context_copy(@acquisition_context)}
            </p>
          </div>

          <.form
            :if={!catalog_backed_new_form?(@live_action, @catalog_print)}
            for={@form}
            id="card-form"
            phx-change="validate"
            phx-submit="save"
          >
            <.input :if={@catalog_print} field={@form[:catalog_print_id]} type="hidden" />

            <div
              :if={@catalog_print}
              class="mb-6 rounded-2xl border border-primary/20 bg-primary/5 p-5"
            >
              <h2 class="text-base font-semibold">Catalog print</h2>
              <p class="mt-1 text-sm text-base-content/70">
                {catalog_summary(@catalog_print)}
              </p>
              <div class="mt-4 grid gap-4 md:grid-cols-3">
                <div>
                  <p class="text-xs uppercase tracking-wide text-base-content/50">Card</p>
                  <p class="font-medium">{@catalog_print.name}</p>
                </div>
                <div>
                  <p class="text-xs uppercase tracking-wide text-base-content/50">Set</p>
                  <p class="font-medium">{@catalog_print.set_name}</p>
                </div>
                <div>
                  <p class="text-xs uppercase tracking-wide text-base-content/50">Print</p>
                  <p class="font-medium">
                    {@catalog_print.set_code} • #{@catalog_print.collector_number}
                  </p>
                </div>
              </div>
              <div class="mt-4">
                <.button navigate={
                  catalog_change_path(
                    @card,
                    @return_to,
                    @acquisition_context,
                    @catalog_return_state
                  )
                }>
                  Change printing
                </.button>
              </div>
            </div>

            <div
              :if={!@catalog_print}
              class="mb-6 rounded-2xl border border-base-300 bg-base-200/40 px-5 py-4 text-sm text-base-content/70"
            >
              Magic entries now require selecting a catalog print first. Use the MTG catalog search for MTG cards, and use this form for manual non-MTG or fallback entries.
            </div>

            <div class="grid gap-6 md:grid-cols-2">
              <.input
                :if={!@catalog_print}
                field={@form[:game]}
                type="select"
                label="Game"
                options={@manual_games}
              />
              <.input field={@form[:finish]} type="select" label="Finish" options={@finishes} />
              <.input field={@form[:condition]} type="select" label="Condition" options={@conditions} />
              <.input :if={!@catalog_print} field={@form[:name]} type="text" label="Card name" />
              <.input field={@form[:quantity]} type="number" min="1" label="Quantity" />
              <.input
                :if={!@catalog_print}
                field={@form[:set_code]}
                type="text"
                label="Set code"
                placeholder="SVP"
              />
              <.input
                :if={!@catalog_print}
                field={@form[:collector_number]}
                type="text"
                label="Collector number"
              />
            </div>

            <section
              :if={condition_assist_available?(@catalog_print)}
              id="condition-assist-section"
              class="mt-6 rounded-2xl border border-base-300 bg-base-200/40 p-5"
            >
              <div class="space-y-2">
                <h2 class="text-base font-semibold text-base-content">Condition-assist research</h2>
                <p class="text-sm text-base-content/72">
                  Stage one card photo for research only. The
                  <span class="font-medium">Condition</span>
                  field remains the saved source of truth.
                </p>
                <p class="text-xs text-base-content/60">
                  Nothing from this photo is stored or used to infer condition. JPG, PNG, GIF,
                  or WEBP up to {condition_assist_size_label()}.
                </p>
              </div>

              <div class="mt-4 space-y-4" phx-drop-target={@uploads.condition_assist.ref}>
                <label class="fieldset mb-0" for={@uploads.condition_assist.ref}>
                  <span class="label mb-1">Condition research photo</span>
                  <.live_file_input
                    upload={@uploads.condition_assist}
                    class="file-input file-input-bordered w-full"
                    capture="environment"
                  />
                </label>

                <p class="text-xs text-base-content/60">
                  Camera capture is only a browser hint. If it is unsupported, the file picker stays available.
                </p>

                <article
                  :for={entry <- @uploads.condition_assist.entries}
                  id={"condition-assist-entry-#{entry.ref}"}
                  class="rounded-2xl border border-base-300 bg-base-100 p-4"
                >
                  <div class="flex flex-col gap-4 sm:flex-row sm:items-start">
                    <div class="w-full shrink-0 overflow-hidden rounded-xl border border-base-300 bg-base-200 sm:w-36">
                      <.live_img_preview
                        entry={entry}
                        class="aspect-[3/4] h-full w-full object-cover"
                      />
                    </div>

                    <div class="flex-1 space-y-2">
                      <p class="font-medium text-base-content">Research photo staged</p>
                      <p class="text-sm text-base-content/70">
                        Preview only. Saving the card does not store this image or change the selected condition.
                      </p>
                      <p class="text-xs text-base-content/60">Upload progress: {entry.progress}%</p>

                      <button
                        type="button"
                        class="btn btn-sm btn-soft"
                        phx-click="remove-condition-assist"
                        phx-value-ref={entry.ref}
                      >
                        Remove photo
                      </button>
                    </div>
                  </div>

                  <p
                    :for={err <- upload_errors(@uploads.condition_assist, entry)}
                    class="mt-3 flex items-center gap-2 text-sm text-error"
                  >
                    <.icon name="hero-exclamation-circle" class="size-5" />
                    {condition_assist_error_to_string(err)}
                  </p>
                </article>

                <p
                  :for={err <- upload_errors(@uploads.condition_assist)}
                  class="flex items-center gap-2 text-sm text-error"
                >
                  <.icon name="hero-exclamation-circle" class="size-5" />
                  {condition_assist_error_to_string(err)}
                </p>
              </div>
            </section>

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
              <.button
                :if={@show_save_and_add_another?}
                phx-disable-with="Saving..."
                name="save_mode"
                value="save_and_add_another"
              >
                Save and add another
              </.button>
              <.button navigate={
                cancel_path(@current_scope, @return_to, @card, @catalog_return_state)
              }>
                Cancel
              </.button>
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
     |> allow_upload(@condition_assist_upload,
       accept: @condition_assist_accept,
       auto_upload: true,
       max_entries: 1,
       max_file_size: @condition_assist_max_file_size
     )
     |> assign(:return_to, return_to(params["return_to"]))
     |> assign(
       :acquisition_context,
       Instrumentation.normalize_acquisition_context(params["acquisition_context"])
     )
     |> assign(:catalog_return_state, build_catalog_return_state(params))
     |> assign(:device_class, Instrumentation.device_class_from_socket(socket))
     |> apply_action(socket.assigns.live_action, params)}
  end

  defp return_to("show"), do: "show"
  defp return_to(_), do: "index"

  defp apply_action(socket, :edit, %{"id" => id} = params) do
    card = Collection.get_card!(socket.assigns.current_scope, id)

    if legacy_mtg_without_catalog?(card) and is_nil(selected_catalog_print_id(params)) do
      socket
      |> put_flash(:info, "Select the matching print before editing that MTG entry.")
      |> push_navigate(
        to: reidentify_path(card, params["return_to"], params["acquisition_context"])
      )
    else
      attrs = form_reset_attrs(card, params)
      assign_form(socket, "Edit Card", card, attrs)
    end
  end

  defp apply_action(socket, :new, params) do
    card = %Card{user_id: socket.assigns.current_scope.user.id}
    attrs = form_reset_attrs(card, params)

    assign_form(socket, "New Card", card, attrs)
  end

  @impl true
  def handle_event("validate", %{"card" => card_params}, socket) do
    case maybe_reset_form_for_print_change(socket, card_params) do
      {:reset, reset_attrs} ->
        {:noreply, reset_form_for_print_change(socket, reset_attrs)}

      :noop ->
        changeset =
          Collection.change_card(socket.assigns.current_scope, socket.assigns.card, card_params)

        {:noreply, assign(socket, form: to_form(changeset, action: :validate))}
    end
  end

  def handle_event("remove-condition-assist", %{"ref" => ref}, socket) do
    {:noreply, cancel_upload(socket, @condition_assist_upload, ref)}
  end

  def handle_event("save", %{"card" => card_params} = params, socket) do
    case maybe_reset_form_for_print_change(socket, card_params) do
      {:reset, reset_attrs} ->
        {:noreply, reset_form_for_print_change(socket, reset_attrs)}

      :noop ->
        save_card(
          socket,
          socket.assigns.live_action,
          card_params,
          submitted_save_mode(socket, params),
          condition_assist_used?(socket)
        )
    end
  end

  defp discard_condition_assist(socket) do
    {_completed_entries, in_progress_entries} = uploaded_entries(socket, @condition_assist_upload)

    socket =
      Enum.reduce(in_progress_entries, socket, fn entry, acc ->
        cancel_upload(acc, @condition_assist_upload, entry.ref)
      end)

    consume_uploaded_entries(socket, @condition_assist_upload, fn _meta, _entry ->
      {:ok, :discarded}
    end)

    socket
  end

  defp condition_assist_used?(socket) do
    {completed_entries, in_progress_entries} = uploaded_entries(socket, @condition_assist_upload)
    completed_entries != [] or in_progress_entries != []
  end

  defp reset_form_for_print_change(socket, reset_attrs) do
    socket
    |> discard_condition_assist()
    |> assign_form(socket.assigns.page_title, socket.assigns.card, reset_attrs)
  end

  defp save_card(socket, :edit, card_params, _save_mode, condition_assist_used?) do
    case Collection.update_card(socket.assigns.current_scope, socket.assigns.card, card_params) do
      {:ok, card} ->
        _ =
          Instrumentation.track_repeat_maintenance_saved(
            socket.assigns.current_scope,
            surface: :card_form,
            acquisition_context: socket.assigns.acquisition_context,
            device_class: socket.assigns.device_class,
            card_id: card.id,
            catalog_print_id: card.catalog_print_id,
            quantity: event_quantity(card),
            condition_assist_used: condition_assist_used?
          )

        {:noreply,
         socket
         |> discard_condition_assist()
         |> put_flash(:info, "Card updated successfully")
         |> push_navigate(
           to: return_path(socket.assigns.current_scope, socket.assigns.return_to, card)
         )}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply, assign(socket, form: to_form(changeset))}
    end
  end

  defp save_card(socket, :new, card_params, save_mode, condition_assist_used?) do
    case Collection.create_card(socket.assigns.current_scope, card_params) do
      {:ok, card} ->
        _ =
          Instrumentation.track_collection_card_created(
            socket.assigns.current_scope,
            surface: :card_form,
            acquisition_context: socket.assigns.acquisition_context,
            device_class: socket.assigns.device_class,
            card_id: card.id,
            catalog_print_id: card.catalog_print_id,
            quantity: event_quantity(card),
            save_mode: save_mode,
            condition_assist_used: condition_assist_used?
          )

        {:noreply,
         socket
         |> discard_condition_assist()
         |> put_flash(:info, "Card created successfully")
         |> push_navigate(to: post_save_path(socket, card, save_mode))}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply, assign(socket, form: to_form(changeset))}
    end
  end

  defp return_path(_scope, "index", _card), do: ~p"/cards"
  defp return_path(_scope, "show", card), do: ~p"/cards/#{card}"

  defp cancel_path(scope, return_to, card, catalog_return_state) do
    catalog_return_path(catalog_return_state) || return_path(scope, return_to, card)
  end

  defp post_save_path(socket, card, :save_and_add_another) do
    if show_save_and_add_another?(socket.assigns.live_action, socket.assigns) do
      socket.assigns.catalog_return_state
      |> Map.put(:q, nil)
      |> catalog_return_path()
    else
      return_path(socket.assigns.current_scope, socket.assigns.return_to, card)
    end
  end

  defp post_save_path(socket, card, _save_mode) do
    if catalog_backed_new_form?(socket.assigns.live_action, socket.assigns.catalog_print) do
      catalog_backed_page_return_path(
        socket.assigns.catalog_print,
        socket.assigns.acquisition_context,
        socket.assigns.catalog_return_state
      )
    else
      return_path(socket.assigns.current_scope, socket.assigns.return_to, card)
    end
  end

  defp assign_form(socket, page_title, card, attrs) do
    changeset = Collection.change_card(socket.assigns.current_scope, card, attrs)
    catalog_print = selected_catalog_print(card, attrs)
    current_finish = Ecto.Changeset.get_field(changeset, :finish)

    socket
    |> assign(:page_title, page_title)
    |> assign(:card, card)
    |> assign(:manual_games, @manual_games)
    |> assign(:conditions, @conditions)
    |> assign(:catalog_print, catalog_print)
    |> assign(
      :show_save_and_add_another?,
      show_save_and_add_another?(
        socket.assigns.live_action,
        Map.put(socket.assigns, :catalog_print, catalog_print)
      )
    )
    |> assign(:finishes, finish_options(card, catalog_print, current_finish))
    |> assign(:form, to_form(changeset))
  end

  defp form_reset_attrs(card, params) do
    selected_catalog_print_id = selected_catalog_print_id(params)
    catalog_print = fetch_catalog_print(selected_catalog_print_id)

    %{}
    |> maybe_put_catalog_print_id(selected_catalog_print_id)
    |> maybe_put_game(default_game(card, params))
    |> maybe_put_reset_defaults(card, selected_catalog_print_id, catalog_print)
  end

  defp maybe_put_reset_defaults(attrs, card, selected_catalog_print_id, catalog_print) do
    if reset_form_defaults?(card, selected_catalog_print_id) do
      attrs
      |> Map.put("quantity", 1)
      |> Map.put("finish", default_finish(catalog_print))
      |> Map.put("condition", "near_mint")
      |> Map.put("notes", nil)
    else
      attrs
    end
  end

  defp reset_form_defaults?(%{id: nil}, _selected_catalog_print_id), do: true
  defp reset_form_defaults?(_card, nil), do: false

  defp reset_form_defaults?(card, selected_catalog_print_id) do
    normalize_value(card.catalog_print_id) != selected_catalog_print_id
  end

  defp maybe_reset_form_for_print_change(socket, card_params) do
    if current_catalog_print_id(socket) != selected_catalog_print_id(card_params) do
      {:reset, form_reset_attrs(socket.assigns.card, card_params)}
    else
      :noop
    end
  end

  defp current_catalog_print_id(socket) do
    socket.assigns.catalog_print
    |> then(fn
      nil -> nil
      catalog_print -> catalog_print.id
    end)
    |> normalize_value()
  end

  defp default_finish(nil), do: "unknown"

  defp default_finish(catalog_print) do
    CatalogEntryForm.default_finish(catalog_print)
  end

  defp submitted_save_mode(socket, params) do
    submitted_mode = Instrumentation.normalize_save_mode(params["save_mode"])

    if submitted_mode == :save_and_add_another and
         show_save_and_add_another?(socket.assigns.live_action, socket.assigns) do
      :save_and_add_another
    else
      :save
    end
  end

  defp show_save_and_add_another?(:new, assigns) do
    assigns.acquisition_context == :pack and not is_nil(assigns.catalog_print) and
      match?(%{sets: [_ | _]}, assigns.catalog_return_state)
  end

  defp show_save_and_add_another?(_live_action, _assigns), do: false

  defp build_catalog_return_state(params) do
    case Instrumentation.normalize_acquisition_context(params["acquisition_context"]) do
      :pack ->
        %{
          acquisition_context: :pack,
          q: normalize_value(params["q"]),
          sets: normalize_query_list(params["sets"], &String.upcase/1)
        }

      _other ->
        nil
    end
  end

  defp normalize_query_list(nil, _transform), do: []

  defp normalize_query_list(values, transform) when is_list(values) do
    values
    |> Enum.map(&normalize_value/1)
    |> Enum.reject(&is_nil/1)
    |> Enum.map(transform)
    |> Enum.uniq()
  end

  defp normalize_query_list(value, transform) when is_binary(value) do
    normalize_query_list([value], transform)
  end

  defp normalize_query_list(_value, _transform), do: []

  defp catalog_return_path(nil), do: nil

  defp catalog_return_path(catalog_return_state) do
    ~p"/catalog/mtg/cards?#{catalog_return_params(catalog_return_state)}"
  end

  defp catalog_return_params(catalog_return_state) do
    %{
      acquisition_context: Atom.to_string(catalog_return_state.acquisition_context),
      q: catalog_return_state.q,
      sets: catalog_return_state.sets
    }
    |> Enum.reject(fn {_key, value} -> value in [nil, "", []] end)
    |> Map.new()
  end

  defp selected_catalog_print(%{catalog_print: catalog_print}, attrs)
       when not is_nil(catalog_print) do
    selected_catalog_print_id =
      Map.get(attrs, "catalog_print_id") || Map.get(attrs, :catalog_print_id)

    if Ecto.assoc_loaded?(catalog_print) and
         (is_nil(selected_catalog_print_id) or selected_catalog_print_id == catalog_print.id) do
      catalog_print
    else
      fetch_catalog_print(selected_catalog_print_id)
    end
  end

  defp selected_catalog_print(_card, attrs) do
    attrs
    |> Map.get("catalog_print_id", Map.get(attrs, :catalog_print_id))
    |> fetch_catalog_print()
  end

  defp fetch_catalog_print(nil), do: nil

  defp fetch_catalog_print(catalog_print_id) do
    case Catalog.fetch_mtg_print(catalog_print_id) do
      {:ok, catalog_print} -> catalog_print
      {:error, :not_found} -> nil
    end
  end

  defp default_game(%{game: game}, _params) when is_atom(game) and not is_nil(game),
    do: Atom.to_string(game)

  defp default_game(_card, %{"catalog_print_id" => _catalog_print_id}), do: "mtg"
  defp default_game(_card, %{"game" => game}) when is_binary(game), do: game
  defp default_game(_card, _params), do: "other"

  defp maybe_put_catalog_print_id(attrs, nil), do: attrs
  defp maybe_put_catalog_print_id(attrs, value), do: Map.put(attrs, "catalog_print_id", value)

  defp maybe_put_game(attrs, nil), do: attrs
  defp maybe_put_game(attrs, value), do: Map.put(attrs, "game", value)

  defp selected_catalog_print_id(params), do: normalize_value(params["catalog_print_id"])

  defp normalize_value(nil), do: nil

  defp normalize_value(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_value(value), do: value

  defp legacy_mtg_without_catalog?(%{game: :mtg, catalog_print_id: nil}), do: true
  defp legacy_mtg_without_catalog?(_card), do: false

  defp reidentify_path(card, return_to, acquisition_context) do
    params =
      %{
        q: card.name,
        set_code: card.set_code,
        collector_number: card.collector_number,
        return_to_card_id: card.id,
        return_to: return_to,
        acquisition_context: acquisition_context
      }
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/catalog/mtg/cards?#{params}"
  end

  defp catalog_summary(catalog_card) do
    "#{catalog_card.set_name} • #{catalog_card.set_code} ##{catalog_card.collector_number}"
  end

  defp catalog_change_path(%{id: nil}, _return_to, acquisition_context, catalog_return_state) do
    catalog_return_path(catalog_return_state) ||
      generic_catalog_change_path(acquisition_context)
  end

  defp catalog_change_path(card, return_to, acquisition_context, catalog_return_state) do
    catalog_return_path(catalog_return_state) ||
      reidentify_path(card, return_to, acquisition_context && Atom.to_string(acquisition_context))
  end

  defp generic_catalog_change_path(acquisition_context) do
    params =
      %{acquisition_context: acquisition_context && Atom.to_string(acquisition_context)}
      |> Enum.reject(fn {_key, value} -> is_nil(value) or value == "" end)
      |> Map.new()

    ~p"/catalog/mtg/cards?#{params}"
  end

  defp catalog_backed_page_return_path(nil, _acquisition_context, catalog_return_state) do
    catalog_return_path(catalog_return_state) || ~p"/cards"
  end

  defp catalog_backed_page_return_path(catalog_print, acquisition_context, catalog_return_state) do
    catalog_return_path(catalog_return_state) ||
      ~p"/catalog/mtg/prints/#{catalog_print.id}?#{catalog_backed_page_return_params(acquisition_context)}"
  end

  defp catalog_backed_page_return_params(nil), do: %{}

  defp catalog_backed_page_return_params(acquisition_context) do
    %{acquisition_context: Atom.to_string(acquisition_context)}
  end

  defp catalog_backed_new_form?(:new, catalog_print), do: not is_nil(catalog_print)
  defp catalog_backed_new_form?(_live_action, _catalog_print), do: false

  defp acquisition_context_title(:pack), do: "Pack add"
  defp acquisition_context_title(:single_card), do: "Single-card add"
  defp acquisition_context_title(:manual), do: "Manual add"

  defp acquisition_context_copy(:pack) do
    "This stays in the same print-selection flow: pick the opened set, confirm the print, then save the collection details here."
  end

  defp acquisition_context_copy(:single_card) do
    "This is the direct one-card flow: search the catalog, confirm the print, then save the owned-copy details here."
  end

  defp acquisition_context_copy(:manual) do
    "Use the manual form for fallback records and non-MTG entries that do not come from the catalog flow."
  end

  defp finish_options(card, catalog_print, current_finish) do
    actual_options = actual_finish_options(catalog_print)

    cond do
      legacy_unknown_finish_selected?(card, current_finish) ->
        [@legacy_unknown_finish | actual_options]

      current_finish == :unknown ->
        [@select_finish_placeholder | actual_options]

      true ->
        actual_options
    end
  end

  defp legacy_unknown_finish_selected?(%{id: id, finish: :unknown}, :unknown)
       when not is_nil(id),
       do: true

  defp legacy_unknown_finish_selected?(_card, _current_finish), do: false

  defp actual_finish_options(nil), do: @manual_finishes

  defp actual_finish_options(catalog_print) do
    case available_catalog_finishes(catalog_print) do
      [] -> @manual_finishes
      finishes -> Enum.map(finishes, &finish_option/1)
    end
  end

  defp available_catalog_finishes(catalog_print) do
    []
    |> maybe_append_finish(catalog_print.is_nonfoil_available, :nonfoil)
    |> maybe_append_finish(catalog_print.is_foil_available, :foil)
    |> maybe_append_finish(catalog_print.is_etched_available, :etched)
  end

  defp finish_option(:nonfoil), do: {"Nonfoil", :nonfoil}
  defp finish_option(:foil), do: {"Foil", :foil}
  defp finish_option(:etched), do: {"Etched", :etched}

  defp maybe_append_finish(options, true, finish), do: options ++ [finish]
  defp maybe_append_finish(options, false, _finish), do: options

  defp condition_assist_available?(catalog_print), do: not is_nil(catalog_print)

  defp condition_assist_size_label do
    "2 MB"
  end

  defp condition_assist_error_to_string(:not_accepted) do
    "Condition research photo must be a JPG, PNG, GIF, or WEBP image."
  end

  defp condition_assist_error_to_string(:too_large) do
    "Condition research photo must be 2 MB or smaller."
  end

  defp condition_assist_error_to_string(:too_many_files) do
    "Stage only one condition research photo at a time."
  end

  defp condition_assist_error_to_string(_error) do
    "Condition research photo could not be staged."
  end

  defp event_quantity(card), do: Map.get(card, :copy_count) || Map.get(card, :quantity) || 1
end
