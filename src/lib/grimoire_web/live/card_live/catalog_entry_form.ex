defmodule GrimoireWeb.CardLive.CatalogEntryForm do
  @moduledoc """
  Shared rendering and helpers for catalog-backed collection entry forms.
  """

  use GrimoireWeb, :html

  @manual_finish_choices [
    %{label: "Nonfoil", value: "nonfoil"},
    %{label: "Foil", value: "foil"},
    %{label: "Etched", value: "etched"}
  ]

  attr :form, :any, required: true
  attr :catalog_print, :map, required: true
  attr :conditions, :list, required: true
  attr :acquisition_context, :atom, default: nil
  attr :upload, :any, default: nil
  attr :show_save_and_add_another?, :boolean, default: false
  attr :form_id, :string, default: "card-form"
  attr :validate_event, :string, default: "validate"
  attr :save_event, :string, default: "save"
  attr :remove_condition_assist_event, :string, default: "remove-condition-assist"
  attr :cancel_patch, :string, default: nil
  attr :cancel_navigate, :string, default: nil
  attr :change_print_patch, :string, default: nil
  attr :change_print_navigate, :string, default: nil
  attr :save_label, :string, default: "Save Card"

  def catalog_entry_form(assigns) do
    assigns =
      assigns
      |> assign(:finish_choices, finish_choices(assigns.catalog_print))
      |> assign(:selected_finish, selected_finish(assigns.form, assigns.catalog_print))

    ~H"""
    <.form
      for={@form}
      id={@form_id}
      phx-change={@validate_event}
      phx-submit={@save_event}
      class="space-y-6"
    >
      <.input field={@form[:catalog_print_id]} type="hidden" />

      <div
        :if={@acquisition_context}
        id="collection-entry-context"
        class="rounded-2xl border border-primary/20 bg-primary/5 p-5"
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

      <div class="rounded-2xl border border-primary/20 bg-primary/5 p-5">
        <div class="flex flex-col gap-4 md:flex-row md:items-start md:justify-between">
          <div class="space-y-1">
            <h2 class="text-base font-semibold">Catalog print</h2>
            <p class="text-sm text-base-content/70">
              {catalog_summary(@catalog_print)}
            </p>
          </div>

          <div
            :if={@change_print_patch || @change_print_navigate}
            class="shrink-0"
          >
            <.button :if={@change_print_patch} patch={@change_print_patch}>
              Change printing
            </.button>
            <.button
              :if={!@change_print_patch && @change_print_navigate}
              navigate={@change_print_navigate}
            >
              Change printing
            </.button>
          </div>
        </div>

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
      </div>

      <div class="grid gap-6 md:grid-cols-[minmax(0,9rem)_minmax(0,1fr)] md:items-start">
        <div>
          <.input
            field={@form[:quantity]}
            type="number"
            min="1"
            label="Quantity"
            class="w-24 text-center text-base font-semibold [appearance:textfield] [&::-webkit-inner-spin-button]:appearance-none [&::-webkit-outer-spin-button]:appearance-none"
          />
        </div>

        <div class="space-y-2">
          <span class="label mb-1">Finish</span>

          <div
            :if={length(@finish_choices) == 1}
            class="space-y-2"
          >
            <input type="hidden" name={@form[:finish].name} value={@selected_finish} />
            <div class="inline-flex items-center rounded-xl border border-primary/25 bg-primary/8 px-4 py-2 text-sm font-semibold text-base-content">
              {List.first(@finish_choices).label}
            </div>
          </div>

          <div
            :if={length(@finish_choices) > 1}
            class="flex flex-wrap gap-2"
            role="radiogroup"
            aria-label="Finish"
          >
            <label
              :for={choice <- @finish_choices}
              class={[
                "cursor-pointer rounded-xl border px-4 py-2 text-sm font-semibold transition",
                if(
                  @selected_finish == choice.value,
                  do: "border-primary bg-primary text-primary-content shadow-sm",
                  else:
                    "border-base-300 bg-base-100 text-base-content/75 hover:border-base-content/30 hover:text-base-content"
                )
              ]}
            >
              <input
                type="radio"
                class="sr-only"
                name={@form[:finish].name}
                value={choice.value}
                checked={@selected_finish == choice.value}
              />
              {choice.label}
            </label>
          </div>

          <p
            :for={error <- @form[:finish].errors}
            class="text-sm font-medium text-error"
          >
            {translate_error(error)}
          </p>
        </div>
      </div>

      <div class="grid gap-6 md:grid-cols-2">
        <.input field={@form[:condition]} type="select" label="Condition" options={@conditions} />
      </div>

      <section
        :if={@upload}
        id="condition-assist-section"
        class="rounded-2xl border border-base-300 bg-base-200/40 p-5"
      >
        <div class="space-y-2">
          <h2 class="text-base font-semibold text-base-content">Condition-assist research</h2>
          <p class="text-sm text-base-content/72">
            Stage one card photo for research only. The <span class="font-medium">Condition</span>
            field remains the saved source of truth.
          </p>
          <p class="text-xs text-base-content/60">
            Nothing from this photo is stored or used to infer condition. JPG, PNG, GIF, or WEBP
            up to {condition_assist_size_label()}.
          </p>
        </div>

        <div class="mt-4 space-y-4" phx-drop-target={@upload.ref}>
          <label class="fieldset mb-0" for={@upload.ref}>
            <span class="label mb-1">Condition research photo</span>
            <.live_file_input
              upload={@upload}
              class="file-input file-input-bordered w-full"
              capture="environment"
            />
          </label>

          <p class="text-xs text-base-content/60">
            Camera capture is only a browser hint. If it is unsupported, the file picker stays available.
          </p>

          <article
            :for={entry <- @upload.entries}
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
                  Preview only. Saving the card does not store this image or change the selected
                  condition.
                </p>
                <p class="text-xs text-base-content/60">Upload progress: {entry.progress}%</p>

                <button
                  type="button"
                  class="btn btn-sm btn-soft"
                  phx-click={@remove_condition_assist_event}
                  phx-value-ref={entry.ref}
                >
                  Remove photo
                </button>
              </div>
            </div>

            <p
              :for={err <- upload_errors(@upload, entry)}
              class="mt-3 flex items-center gap-2 text-sm text-error"
            >
              <.icon name="hero-exclamation-circle" class="size-5" />
              {condition_assist_error_to_string(err)}
            </p>
          </article>

          <p
            :for={err <- upload_errors(@upload)}
            class="flex items-center gap-2 text-sm text-error"
          >
            <.icon name="hero-exclamation-circle" class="size-5" />
            {condition_assist_error_to_string(err)}
          </p>
        </div>
      </section>

      <div>
        <.input
          field={@form[:notes]}
          type="textarea"
          label="Notes"
          placeholder="Foil, signed, altered art, binder location, acquisition notes..."
        />
      </div>

      <footer class="flex flex-col gap-3 sm:flex-row">
        <.button phx-disable-with="Saving..." variant="primary">{@save_label}</.button>
        <.button
          :if={@show_save_and_add_another?}
          phx-disable-with="Saving..."
          name="save_mode"
          value="save_and_add_another"
        >
          Save and add another
        </.button>
        <.button :if={@cancel_patch} patch={@cancel_patch}>
          Cancel
        </.button>
        <.button :if={!@cancel_patch && @cancel_navigate} navigate={@cancel_navigate}>
          Cancel
        </.button>
      </footer>
    </.form>
    """
  end

  def subtitle(card, catalog_print, acquisition_context) do
    cond do
      acquisition_context == :pack ->
        "Pack add keeps the exact print locked while you capture quantity, finish, condition, and notes."

      acquisition_context == :single_card ->
        "Single-card add keeps the exact print locked while you finish the collection details."

      catalog_print ->
        "The print identity is derived from the local MTG catalog. Only collection-specific fields stay editable."

      card.id ->
        "Manual entries remain available for unsupported games and fallback records."

      true ->
        "Use the MTG catalog for Magic cards, or capture a manual fallback entry for other games."
    end
  end

  def catalog_summary(catalog_print) do
    "#{catalog_print.set_name} • #{catalog_print.set_code} ##{catalog_print.collector_number}"
  end

  def finish_choices(nil), do: @manual_finish_choices

  def finish_choices(catalog_print) do
    case available_catalog_finishes(catalog_print) do
      [] -> @manual_finish_choices
      finishes -> Enum.map(finishes, &finish_choice/1)
    end
  end

  def default_finish(catalog_print) do
    catalog_print
    |> finish_choices()
    |> List.first()
    |> Map.fetch!(:value)
  end

  def acquisition_context_title(:pack), do: "Pack add"
  def acquisition_context_title(:single_card), do: "Single-card add"
  def acquisition_context_title(:manual), do: "Manual add"

  def acquisition_context_copy(:pack) do
    "This stays in the same print-selection flow: pick the opened set, confirm the print, then save the collection details here."
  end

  def acquisition_context_copy(:single_card) do
    "This is the direct one-card flow: search the catalog, confirm the print, then save the owned-copy details here."
  end

  def acquisition_context_copy(:manual) do
    "Use the manual form for fallback records and non-MTG entries that do not come from the catalog flow."
  end

  def condition_assist_size_label, do: "2 MB"

  def condition_assist_error_to_string(:not_accepted) do
    "Condition research photo must be a JPG, PNG, GIF, or WEBP image."
  end

  def condition_assist_error_to_string(:too_large) do
    "Condition research photo must be 2 MB or smaller."
  end

  def condition_assist_error_to_string(:too_many_files) do
    "Stage only one condition research photo at a time."
  end

  def condition_assist_error_to_string(_error) do
    "Condition research photo could not be staged."
  end

  defp selected_finish(form, catalog_print) do
    form[:finish].value
    |> normalize_finish_value()
    |> case do
      "unknown" -> default_finish(catalog_print)
      nil -> default_finish(catalog_print)
      finish -> finish
    end
  end

  defp normalize_finish_value(value) when is_atom(value), do: Atom.to_string(value)
  defp normalize_finish_value(value) when is_binary(value), do: value
  defp normalize_finish_value(_value), do: nil

  defp available_catalog_finishes(catalog_print) do
    []
    |> maybe_append_finish(catalog_print.is_nonfoil_available, :nonfoil)
    |> maybe_append_finish(catalog_print.is_foil_available, :foil)
    |> maybe_append_finish(catalog_print.is_etched_available, :etched)
  end

  defp finish_choice(:nonfoil), do: %{label: "Nonfoil", value: "nonfoil"}
  defp finish_choice(:foil), do: %{label: "Foil", value: "foil"}
  defp finish_choice(:etched), do: %{label: "Etched", value: "etched"}

  defp maybe_append_finish(options, true, finish), do: options ++ [finish]
  defp maybe_append_finish(options, false, _finish), do: options
end
