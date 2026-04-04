defmodule GrimoireWeb.CatalogLive.Index do
  @moduledoc """
  Browse-first UI for the local MTG Oracle-card catalog imported from Scryfall bulk data.
  """

  use GrimoireWeb, :live_view

  require Logger

  alias Grimoire.Catalog
  alias Grimoire.Catalog.CardPresentation
  alias Grimoire.Catalog.Symbology
  alias Grimoire.Instrumentation
  alias Grimoire.Recognition
  alias Grimoire.Recognition.{RetainedArtifact, Retention}
  alias Phoenix.LiveView.Upload

  @recognition_upload :recognition_image
  @recognition_accept ~w(.jpg .jpeg .png .gif .webp)
  @recognition_max_file_size 2_000_000
  @recognition_capture_states ~w(ready quality_risk framing_risk analysis_unavailable)
  @recognition_capture_warning_messages %{
    "aspect_mismatch" => "Center the full card so the preview keeps a card-shaped outline.",
    "dark_image" => "Use brighter, even light before you continue.",
    "glare" => "Retake in softer light so glare does not wash out the card face.",
    "highlight_clipping" =>
      "Retake in softer light so bright hotspots do not obscure the card face.",
    "low_detail" => "Move closer or steady the camera so the card text and frame stay sharp.",
    "off_axis" => "Hold the camera square to the card front before you continue.",
    "tight_crop" => "Pull back until the full card frame is visible."
  }

  @empty_result %{
    entries: [],
    page: 1,
    page_size: 20,
    total_entries: 0,
    total_pages: 1,
    has_more: false,
    next_page: nil,
    mode: :browse
  }

  @color_options [
    %{code: "W", label: "White"},
    %{code: "U", label: "Blue"},
    %{code: "B", label: "Black"},
    %{code: "R", label: "Red"},
    %{code: "G", label: "Green"},
    %{code: "C", label: "Colorless"}
  ]

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-5">
        <section class="flex flex-col gap-4 lg:flex-row lg:items-end lg:justify-between">
          <div class="max-w-3xl space-y-2">
            <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
              MTG catalog
            </p>
            <h1 class="font-serif text-4xl font-semibold tracking-tight text-base-content sm:text-[3.35rem]">
              Find the card, then choose the print.
            </h1>
            <p class="max-w-2xl text-sm leading-7 text-base-content/68 sm:text-base">
              Browse first, search when needed, then choose the exact printing you want to add.
            </p>
          </div>

          <div class="flex flex-wrap items-center gap-3">
            <.button navigate={~p"/cards"}>
              <.icon name="hero-arrow-left" /> Collection
            </.button>
          </div>
        </section>

        <section
          class="rounded-xl border border-base-300 bg-base-100/92 p-4 shadow-sm"
          data-recognition-panel-state={recognition_panel_state(@catalog_ready, @query_state)}
        >
          <div class="relative">
            <section
              id="catalog-acquisition-context"
              class="mb-4 space-y-4 rounded-xl border border-base-300 bg-base-200/35 p-4"
            >
              <div class="flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
                <div class="space-y-1">
                  <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                    Acquisition context
                  </p>
                  <h2 class="text-lg font-semibold text-base-content">
                    {acquisition_context_heading(@query_state)}
                  </h2>
                  <p class="text-sm text-base-content/68">
                    {acquisition_context_copy(@query_state)}
                  </p>
                </div>

                <div class="inline-flex rounded-full border border-base-300 bg-base-100 p-1">
                  <button
                    type="button"
                    phx-click="set_acquisition_context"
                    phx-value-context="single_card"
                    class={context_button_classes(@query_state.acquisition_context != "pack")}
                  >
                    Single-card add
                  </button>
                  <button
                    type="button"
                    phx-click="set_acquisition_context"
                    phx-value-context="pack"
                    class={context_button_classes(@query_state.acquisition_context == "pack")}
                  >
                    Pack add
                  </button>
                </div>
              </div>

              <.form
                :if={@query_state.acquisition_context == "pack"}
                for={%{}}
                id="pack-add-context-form"
                phx-change="select_pack_set"
                class="grid gap-4 lg:grid-cols-[minmax(0,16rem)_minmax(0,1fr)] lg:items-end"
              >
                <.input
                  name="pack[set_code]"
                  value={selected_pack_set(@query_state)}
                  type="select"
                  label="Opened set"
                  prompt="Choose the opened set"
                  options={pack_set_options(@filter_options.sets)}
                />
                <p class="text-sm text-base-content/68 lg:pb-3">
                  Pack add narrows the same browse/search flow to the opened set. You still review the exact print and then save owned-copy details on the full form.
                </p>
              </.form>
            </section>

            <section
              :if={recognition_surface_available?(@catalog_ready, @query_state)}
              id="catalog-recognition-panel"
              phx-hook="RecognitionCaptureCoach"
              data-recognition-upload-state={recognition_upload_state(@uploads.recognition_image)}
              data-recognition-coaching-state={
                recognition_capture_coaching_state(@recognition_capture_coaching)
              }
              data-recognition-retention-mode={
                recognition_retention_mode(@recognition_retention_policy)
              }
              class="mb-4 rounded-xl border border-primary/20 bg-primary/5 p-4"
            >
              <div class="space-y-2">
                <p class="text-xs font-semibold uppercase tracking-[0.2em] text-primary/80">
                  Recognition staging
                </p>
                <h2 class="text-lg font-semibold text-base-content">Stage one card photo</h2>
                <p class="text-sm text-base-content/72">
                  {recognition_intro_copy(@recognition_retention_policy)}
                </p>
                <p class="text-xs text-base-content/60">
                  Use one clear JPG, PNG, GIF, or WEBP image up to {recognition_size_label()}.
                </p>
              </div>

              <.form
                for={%{}}
                as={:recognition_upload}
                id="catalog-recognition-upload-form"
                phx-change="stage-recognition-upload"
                class="mt-4 space-y-4"
                phx-drop-target={@uploads.recognition_image.ref}
              >
                <label class="fieldset mb-0" for={@uploads.recognition_image.ref}>
                  <span class="label mb-1">Card photo</span>
                  <.live_file_input
                    upload={@uploads.recognition_image}
                    class="file-input file-input-bordered w-full"
                    capture="environment"
                  />
                </label>

                <p class="text-xs text-base-content/60">
                  Camera capture is only a browser hint. If it is unsupported, the file picker stays available.
                </p>

                <article
                  :for={entry <- @uploads.recognition_image.entries}
                  id={"catalog-recognition-entry-#{entry.ref}"}
                  data-recognition-entry-ref={entry.ref}
                  data-recognition-entry-valid={to_string(entry.valid?)}
                  data-recognition-entry-done={to_string(entry.done?)}
                  class="rounded-2xl border border-base-300 bg-base-100 p-4"
                >
                  <div :if={entry.valid?} class="flex flex-col gap-4 sm:flex-row sm:items-start">
                    <div
                      data-recognition-preview-container="true"
                      class="w-full shrink-0 overflow-hidden rounded-xl border border-base-300 bg-base-200 sm:w-36"
                    >
                      <.live_img_preview
                        entry={entry}
                        class="aspect-[3/4] h-full w-full object-cover"
                      />
                    </div>

                    <div class="flex-1 space-y-2">
                      <p class="font-medium text-base-content">Recognition photo staged</p>
                      <p class="text-sm text-base-content/70">
                        {recognition_staged_copy(@recognition_retention_policy)}
                      </p>
                      <p class="text-xs text-base-content/60">Upload progress: {entry.progress}%</p>

                      <button
                        type="button"
                        class="btn btn-sm btn-soft"
                        phx-click="remove-recognition-upload"
                        phx-value-ref={entry.ref}
                      >
                        Remove photo
                      </button>
                    </div>
                  </div>

                  <div :if={!entry.valid?} class="space-y-2">
                    <p class="font-medium text-base-content">Recognition photo needs attention</p>
                    <p class="text-sm text-base-content/70">
                      This upload was rejected before staging. Choose a different image and try again.
                    </p>
                  </div>

                  <p
                    :for={err <- upload_errors(@uploads.recognition_image, entry)}
                    class="mt-3 flex items-center gap-2 text-sm text-error"
                  >
                    <.icon name="hero-exclamation-circle" class="size-5" />
                    {recognition_upload_error_to_string(err)}
                  </p>
                </article>

                <p
                  :for={err <- upload_errors(@uploads.recognition_image)}
                  class="flex items-center gap-2 text-sm text-error"
                >
                  <.icon name="hero-exclamation-circle" class="size-5" />
                  {recognition_upload_error_to_string(err)}
                </p>
              </.form>

              <section
                id="catalog-recognition-coaching"
                class={[
                  "mt-4 rounded-2xl border p-4",
                  recognition_capture_coaching_classes(
                    @uploads.recognition_image,
                    @recognition_capture_coaching
                  )
                ]}
              >
                <div class="space-y-2">
                  <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/55">
                    Browser capture coaching
                  </p>
                  <h3 class="text-base font-semibold text-base-content">
                    {recognition_capture_coaching_title(
                      @uploads.recognition_image,
                      @recognition_capture_coaching
                    )}
                  </h3>
                  <p class="text-sm leading-6 text-base-content/75">
                    {recognition_capture_coaching_message(
                      @uploads.recognition_image,
                      @recognition_capture_coaching
                    )}
                  </p>

                  <p
                    :if={
                      measurements =
                        recognition_capture_measurements(@recognition_capture_coaching)
                    }
                    class="text-xs text-base-content/60"
                  >
                    {measurements}
                  </p>

                  <ul class="list-disc space-y-1 pl-5 text-xs text-base-content/60">
                    <li :for={
                      guidance <-
                        recognition_capture_guidance(
                          @uploads.recognition_image,
                          @recognition_capture_coaching
                        )
                    }>
                      {guidance}
                    </li>
                  </ul>
                </div>
              </section>

              <div class="mt-4 flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
                <button
                  type="button"
                  class="btn btn-primary"
                  phx-click="recognize-staged-card"
                  phx-disable-with="Recognizing staged photo..."
                >
                  Recognize staged photo
                </button>

                <p class="text-xs text-base-content/60 lg:max-w-md lg:text-right">
                  Recognition consumes the staged upload once. Upload a fresh photo if you want to retry.
                </p>
              </div>

              <section
                :if={@recognition_retention_feedback}
                id="catalog-recognition-retention-feedback"
                data-recognition-retention-feedback-state={@recognition_retention_feedback.state}
                class={[
                  "mt-4 rounded-2xl border p-4",
                  recognition_retention_feedback_classes(@recognition_retention_feedback)
                ]}
              >
                <div class="space-y-2">
                  <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/55">
                    Upload handling
                  </p>
                  <p class="text-sm leading-6 text-base-content/75">
                    {@recognition_retention_feedback.message}
                  </p>
                </div>
              </section>

              <section
                :if={@recognition_result || @recognition_error}
                id="catalog-recognition-feedback"
                data-recognition-feedback-state={
                  recognition_feedback_state(@recognition_result, @recognition_error)
                }
                class={[
                  "mt-4 rounded-2xl border p-4",
                  recognition_feedback_classes(@recognition_result, @recognition_error)
                ]}
              >
                <div class="space-y-2">
                  <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/55">
                    Recognition result
                  </p>
                  <h3 class="text-base font-semibold text-base-content">
                    {recognition_feedback_title(@recognition_result, @recognition_error)}
                  </h3>
                  <p class="text-sm leading-6 text-base-content/75">
                    {recognition_feedback_message(@recognition_result, @recognition_error)}
                  </p>

                  <ul class="list-disc space-y-1 pl-5 text-xs text-base-content/60">
                    <li :for={
                      guidance <-
                        recognition_recovery_guidance(
                          @recognition_result,
                          @recognition_error,
                          @recognition_candidate_query
                        )
                    }>
                      {guidance}
                    </li>
                  </ul>
                </div>

                <div class="mt-4 flex flex-wrap gap-2">
                  <.link
                    :if={@recognition_candidate_query}
                    patch={search_fallback_path(@query_state, @recognition_candidate_query)}
                    class="btn btn-sm btn-primary"
                  >
                    Search for {@recognition_candidate_query}
                  </.link>
                  <.button navigate={manual_add_path()} class="btn btn-sm btn-outline">
                    Manual add instead
                  </.button>
                </div>
              </section>
            </section>

            <div class="flex flex-col gap-3 lg:flex-row lg:items-center">
              <.form
                for={@search_form}
                id="catalog-search-form"
                class="min-w-0 flex-1"
                phx-change="change_query"
                phx-submit="submit_query"
              >
                <div class="relative">
                  <span class="pointer-events-none absolute inset-y-0 left-4 flex items-center text-base-content/45">
                    <.icon name="hero-magnifying-glass-mini" class="size-5" />
                  </span>
                  <.input
                    field={@search_form[:q]}
                    type="text"
                    placeholder="Search cards, leave blank to browse, or use * for everything"
                    autocomplete="off"
                    phx-debounce="650"
                    class="h-13 w-full rounded-lg border-base-300 bg-base-200 pl-12 pr-4 text-base"
                  />
                </div>
              </.form>

              <div class="flex shrink-0 flex-wrap items-center gap-2 lg:justify-end">
                <button
                  type="button"
                  phx-click="toggle_filters"
                  class="btn btn-outline rounded-lg"
                  aria-expanded={to_string(@filters_open?)}
                  aria-controls="catalog-filter-panel"
                >
                  <.icon name="hero-funnel-mini" class="size-4" /> Filters
                  <span
                    :if={active_filter_count(@query_state) > 0}
                    class="badge badge-primary badge-sm rounded-lg"
                  >
                    {active_filter_count(@query_state)}
                  </span>
                </button>
              </div>

              <.button navigate={manual_add_path()} class="rounded-lg lg:justify-self-end">
                Manual add
              </.button>
            </div>

            <div :if={active_filter_count(@query_state) > 0} class="mt-3 flex flex-wrap gap-2">
              <.filter_chip
                :for={chip <- active_filter_chips(@query_state, @filter_options)}
                label={chip.label}
                to={chip.to}
              />
              <.link
                patch={clear_filters_path(@query_state)}
                class="inline-flex items-center gap-2 rounded-lg border border-base-300 bg-base-100 px-3 py-1.5 text-sm font-medium text-base-content/72 transition hover:border-base-content/35 hover:text-base-content"
              >
                <.icon name="hero-x-mark-mini" class="size-4" /> Clear filters
              </.link>
            </div>

            <section
              :if={@filters_open?}
              id="catalog-filter-panel"
              phx-window-keydown="close_filters"
              phx-key="escape"
              class="catalog-filter-popover absolute inset-x-0 top-full z-30 mt-3 grid gap-4 rounded-xl border border-base-300 bg-base-100/96 p-4 shadow-2xl backdrop-blur-xl xl:grid-cols-[minmax(0,1.35fr)_minmax(0,1fr)]"
            >
              <div class="xl:col-span-2 flex items-center justify-between gap-3">
                <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                  Narrow results by local print and Oracle metadata.
                </p>
                <.link
                  :if={active_filter_count(@query_state) > 0}
                  patch={clear_filters_path(@query_state)}
                  class="btn btn-ghost btn-sm rounded-md"
                >
                  Clear filters
                </.link>
              </div>

              <div class="grid gap-4 lg:grid-cols-2">
                <div class="space-y-3 rounded-lg border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-1">
                    <h2 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
                      Sets
                    </h2>
                    <p class="text-xs text-base-content/60">
                      Match Oracle cards that have at least one local print from these sets.
                    </p>
                  </div>

                  <.form
                    for={%{}}
                    id="catalog-set-option-search"
                    phx-change="filter_option_search"
                  >
                    <.input
                      name="options[set_filter_search]"
                      value={@set_filter_search}
                      type="text"
                      placeholder="Search sets"
                      autocomplete="off"
                      phx-debounce="150"
                    />
                  </.form>

                  <.form
                    for={%{}}
                    id="catalog-set-filters"
                    phx-change="update_filters"
                    class="space-y-2"
                  >
                    <input
                      :for={rarity <- @query_state.rarities}
                      type="hidden"
                      name="filters[rarities][]"
                      value={rarity}
                    />
                    <input
                      :for={color <- @query_state.colors}
                      type="hidden"
                      name="filters[colors][]"
                      value={color}
                    />
                    <input
                      :for={type <- @query_state.types}
                      type="hidden"
                      name="filters[types][]"
                      value={type}
                    />

                    <div class="max-h-60 space-y-2 overflow-y-auto pr-1">
                      <label
                        :for={set <- filtered_set_options(@filter_options.sets, @set_filter_search)}
                        class="flex cursor-pointer items-center gap-3 rounded-lg border border-transparent px-3 py-2 transition hover:border-base-300 hover:bg-base-200/70"
                      >
                        <input
                          type="checkbox"
                          class="checkbox checkbox-sm"
                          name="filters[sets][]"
                          value={set.code}
                          checked={set.code in @query_state.sets}
                          aria-label={"#{set.name} #{String.upcase(set.code)}"}
                        />
                        <GrimoireWeb.CatalogComponents.set_badge
                          icon_svg_uri={set.icon_svg_uri}
                          set_code={set.code}
                          size="sm"
                        />
                        <span class="min-w-0 flex-1">
                          <span class="block truncate text-sm font-medium">{set.name}</span>
                          <span class="block text-xs uppercase tracking-[0.2em] text-base-content/50">
                            {set.code}
                          </span>
                        </span>
                      </label>
                    </div>
                  </.form>
                </div>

                <div class="space-y-3 rounded-lg border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-1">
                    <h2 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
                      Card type
                    </h2>
                    <p class="text-xs text-base-content/60">
                      Match the Oracle card concept by its top-level type.
                    </p>
                  </div>

                  <.form
                    for={%{}}
                    id="catalog-type-option-search"
                    phx-change="filter_option_search"
                  >
                    <.input
                      name="options[type_filter_search]"
                      value={@type_filter_search}
                      type="text"
                      placeholder="Search card types"
                      autocomplete="off"
                      phx-debounce="150"
                    />
                  </.form>

                  <.form
                    for={%{}}
                    id="catalog-type-filters"
                    phx-change="update_filters"
                    class="space-y-2"
                  >
                    <input
                      :for={set <- @query_state.sets}
                      type="hidden"
                      name="filters[sets][]"
                      value={set}
                    />
                    <input
                      :for={rarity <- @query_state.rarities}
                      type="hidden"
                      name="filters[rarities][]"
                      value={rarity}
                    />
                    <input
                      :for={color <- @query_state.colors}
                      type="hidden"
                      name="filters[colors][]"
                      value={color}
                    />

                    <div class="max-h-60 space-y-2 overflow-y-auto pr-1">
                      <label
                        :for={
                          type <- filtered_type_options(@filter_options.types, @type_filter_search)
                        }
                        class="flex cursor-pointer items-center gap-3 rounded-lg border border-transparent px-3 py-2 transition hover:border-base-300 hover:bg-base-200/70"
                      >
                        <input
                          type="checkbox"
                          class="checkbox checkbox-sm"
                          name="filters[types][]"
                          value={type}
                          checked={String.downcase(type) in @query_state.types}
                          aria-label={type}
                        />
                        <span class="rounded-md border border-base-300 bg-base-200 px-3 py-1 text-sm font-medium">
                          {type}
                        </span>
                      </label>
                    </div>
                  </.form>
                </div>
              </div>

              <div class="grid gap-4 md:grid-cols-2 xl:grid-cols-1">
                <div class="space-y-3 rounded-lg border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-1">
                    <h2 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
                      Rarity
                    </h2>
                    <p class="text-xs text-base-content/60">
                      Match Oracle cards when one of their prints uses these rarities.
                    </p>
                  </div>

                  <div id="catalog-rarity-filters">
                    <div class="flex flex-wrap gap-2">
                      <button
                        :for={rarity <- @filter_options.rarities}
                        type="button"
                        phx-click="toggle_rarity"
                        phx-value-rarity={rarity}
                        aria-pressed={to_string(rarity in @query_state.rarities)}
                        data-rarity={rarity}
                        class={[
                          "rounded-md border px-3 py-1.5 text-sm font-medium transition",
                          if(
                            rarity in @query_state.rarities,
                            do: "border-primary bg-primary/15 text-primary",
                            else:
                              "border-base-300 bg-base-200 text-base-content/75 hover:border-base-content/30"
                          )
                        ]}
                      >
                        {format_label(rarity)}
                      </button>
                    </div>
                  </div>
                </div>

                <div class="space-y-3 rounded-lg border border-base-300 bg-base-100 p-4 shadow-sm">
                  <div class="space-y-1">
                    <h2 class="text-sm font-semibold uppercase tracking-[0.2em] text-base-content/55">
                      Color identity
                    </h2>
                    <p class="text-xs text-base-content/60">
                      Match Oracle cards by color identity.
                    </p>
                  </div>

                  <div id="catalog-color-filters">
                    <div class="flex flex-wrap gap-2">
                      <button
                        :for={color <- @filter_options.colors}
                        type="button"
                        phx-click="toggle_color"
                        phx-value-color={color.code}
                        aria-pressed={to_string(color.code in @query_state.colors)}
                        data-color={color.code}
                        class={[
                          "rounded-md border px-3 py-1.5 text-sm font-semibold transition",
                          if(
                            color.code in @query_state.colors,
                            do: "border-primary bg-primary/15 text-primary",
                            else:
                              "border-base-300 bg-base-200 text-base-content/75 hover:border-base-content/30"
                          )
                        ]}
                        aria-label={color.label}
                      >
                        <GrimoireWeb.CatalogComponents.mana_symbols
                          tokens={color_filter_tokens(color.code)}
                          size="xs"
                        />
                      </button>
                    </div>
                  </div>
                </div>
              </div>
            </section>
          </div>
        </section>

        <section
          :if={@return_to_card_id}
          class="rounded-lg border border-warning/30 bg-warning/10 px-5 py-4 text-sm text-base-content"
        >
          Select the matching printing to continue editing that MTG collection entry.
        </section>

        <section
          :if={!@catalog_ready}
          class="rounded-xl border border-base-300 bg-base-100 p-6 shadow-sm"
        >
          <div class="space-y-3">
            <h2 class="text-lg font-semibold">Catalog not ready yet</h2>
            <div class="space-y-2 text-sm text-base-content/70">
              <p>
                In Docker, run
                <code>docker compose --profile catalog run --rm catalog-bootstrap</code>
                for the committed development seed before browsing.
              </p>
              <p>
                For the full local snapshot, use <code>docker compose --profile catalog run --rm catalog-sync</code>.
                In native Elixir, run <code>mix catalog.bootstrap mtg</code>
                or <code>mix catalog.sync mtg</code>.
              </p>
            </div>
            <div class="flex flex-wrap gap-3">
              <.button navigate={manual_add_path()}>Continue with manual entry</.button>
            </div>
          </div>
        </section>

        <section
          :if={@catalog_ready && pack_set_required?(@query_state)}
          id="pack-add-empty-state"
          class="rounded-xl border border-dashed border-base-300 bg-base-100 p-8 text-sm text-base-content/70 shadow-sm"
        >
          Choose the opened set to narrow the pack-add search before selecting the exact print.
        </section>

        <section :if={@catalog_ready && !pack_set_required?(@query_state)} class="space-y-3">
          <div class="flex flex-col gap-2 sm:flex-row sm:items-end sm:justify-between">
            <div>
              <h2 class="text-xl font-semibold">
                {results_heading(@result.mode, @query_state.q)}
              </h2>
              <p class="text-sm text-base-content/65">
                {results_subheading(@result)}
              </p>
            </div>
          </div>

          <div
            :if={Enum.empty?(@entries)}
            class="rounded-xl border border-dashed border-base-300 bg-base-100 p-8 text-sm text-base-content/65 shadow-sm"
          >
            {empty_state_copy(@result.mode)}
          </div>

          <div class={["relative", @loading_results && "pointer-events-none"]}>
            <div
              :if={!Enum.empty?(@entries)}
              id="catalog-results"
              class={[
                "catalog-results-grid transition-opacity duration-150",
                @loading_results && "opacity-45"
              ]}
            >
              <.link
                :for={{card, index} <- Enum.with_index(@entries)}
                id={"catalog-#{index}"}
                navigate={detail_path(card, @query_state)}
                aria-label={"View #{card.name}"}
                class="group block self-start focus:outline-none focus-visible:ring-2 focus-visible:ring-primary/45 focus-visible:ring-offset-2 focus-visible:ring-offset-base-100"
              >
                <article class="flex h-full flex-col overflow-hidden rounded-lg border border-base-300 bg-base-100 shadow-sm transition hover:-translate-y-0.5 hover:border-base-content/15 hover:shadow-lg">
                  <div class="relative overflow-hidden border-b border-base-300 bg-base-200">
                    <div class="aspect-[5/7] w-full overflow-hidden leading-none">
                      <img
                        :if={oracle_preview_image(card)}
                        src={oracle_preview_image(card)}
                        alt={"#{card.name} preview"}
                        class="block h-full w-full max-w-full object-cover transition duration-200 group-hover:scale-[1.02]"
                        loading="lazy"
                      />
                      <div
                        :if={!oracle_preview_image(card)}
                        class="flex h-full items-center justify-center text-xs text-base-content/55"
                      >
                        No image
                      </div>
                    </div>

                    <div class="pointer-events-none absolute inset-x-2 top-2 flex items-start justify-between gap-2">
                      <span
                        :if={!display_record_released?(card)}
                        class={[
                          "rounded-md border px-2 py-1 text-[0.6rem] font-semibold uppercase tracking-[0.16em] shadow-sm backdrop-blur-sm",
                          release_badge_classes(card)
                        ]}
                      >
                        {release_badge_label(card)}
                      </span>

                      <span
                        :if={multiple_faces?(card)}
                        class="ml-auto rounded-md border border-primary/25 bg-base-100/88 px-2 py-1 text-[0.6rem] font-semibold uppercase tracking-[0.16em] text-primary shadow-sm backdrop-blur-sm"
                      >
                        2 faces
                      </span>
                    </div>
                  </div>

                  <div class="catalog-card-footer grid grid-cols-[minmax(0,1fr)_auto] items-center gap-3 px-2.5 py-2.5">
                    <div class="min-w-0 space-y-1 overflow-hidden">
                      <p class="text-[0.58rem] font-semibold uppercase tracking-[0.16em] text-base-content/45">
                        Colors
                      </p>
                      <GrimoireWeb.CatalogComponents.color_identity
                        tokens={color_identity_symbols(card)}
                        size="xs"
                        class="catalog-card-colors"
                        wrap={false}
                      />
                    </div>

                    <div class="justify-self-end space-y-1 text-right whitespace-nowrap">
                      <p class="text-[0.58rem] font-semibold uppercase tracking-[0.16em] text-base-content/45">
                        Prints
                      </p>
                      <p class="text-[0.68rem] font-medium uppercase tracking-[0.08em] text-base-content/60">
                        {browse_card_stats(card)}
                      </p>
                    </div>
                  </div>
                </article>
              </.link>
            </div>

            <div
              :if={@loading_results}
              aria-hidden="true"
              class="catalog-results-loading pointer-events-none absolute inset-0 rounded-lg"
            >
              <div class="catalog-results-grid">
                <div
                  :for={_ <- 1..4}
                  class="h-[21rem] animate-pulse rounded-lg border border-base-300 bg-base-100/90 shadow-sm"
                >
                </div>
              </div>
            </div>
          </div>

          <div
            :if={@catalog_ready && !Enum.empty?(@entries)}
            id="catalog-load-more"
            phx-hook="InfiniteScroll"
            data-has-more={to_string(@has_more)}
            data-loading={to_string(@loading_more)}
            data-next-page={@next_page}
            class="space-y-3 pt-1"
          >
            <div :if={@loading_more} class="catalog-results-grid">
              <div
                :for={_ <- 1..3}
                class="h-52 animate-pulse rounded-xl border border-base-300 bg-base-100 shadow-sm"
              >
              </div>
            </div>

            <p
              :if={!@has_more && !@loading_more}
              class="pt-1 text-center text-sm text-base-content/55"
            >
              No more cards to load.
            </p>
          </div>
        </section>
      </div>
    </Layouts.app>
    """
  end

  @impl true
  def mount(_params, _session, socket) do
    {:ok,
     socket
     |> allow_upload(@recognition_upload,
       accept: @recognition_accept,
       auto_upload: true,
       max_entries: 1,
       max_file_size: @recognition_max_file_size
     )
     |> assign(:page_title, "MTG Catalog")
     |> assign(:device_class, Instrumentation.device_class_from_socket(socket))
     |> assign(:catalog_ready, false)
     |> assign(:entries, [])
     |> assign(:return_to, nil)
     |> assign(:return_to_card_id, nil)
     |> assign(:filters_open?, false)
     |> assign(:loading_more, false)
     |> assign(:loading_results, false)
     |> assign(:set_filter_search, nil)
     |> assign(:type_filter_search, nil)
     |> assign(:filter_options, %{sets: [], rarities: [], types: [], colors: @color_options})
     |> assign(:query_state, default_query_state())
     |> assign(:recognition_capture_coaching, nil)
     |> assign(:recognition_result, nil)
     |> assign(:recognition_error, nil)
     |> assign(:recognition_candidate_query, nil)
     |> assign(:recognition_retention_policy, default_recognition_retention_policy())
     |> assign(:recognition_retention_feedback, nil)
     |> assign(:result, @empty_result)
     |> assign(:has_more, false)
     |> assign(:next_page, nil)
     |> assign(:search_form, to_form(form_params(default_query_state()), as: :search))}
  end

  @impl true
  def handle_params(params, _uri, socket) do
    query_state = build_query_state(params)
    catalog_ready = Catalog.catalog_ready?()

    {result, entries, filter_options} =
      load_catalog_page_results(
        catalog_ready,
        query_state,
        socket.assigns.filter_options
      )

    {:noreply,
     socket
     |> assign(:catalog_ready, catalog_ready)
     |> assign(:query_state, query_state)
     |> assign(:return_to, query_state.return_to)
     |> assign(:return_to_card_id, query_state.return_to_card_id)
     |> assign(:entries, entries)
     |> assign(:result, result)
     |> assign(:has_more, result.has_more)
     |> assign(:next_page, result.next_page)
     |> assign(:loading_more, false)
     |> assign(:loading_results, false)
     |> assign(:filter_options, filter_options)
     |> assign(:recognition_retention_policy, load_recognition_retention_policy_summary())
     |> assign(:search_form, to_form(form_params(query_state), as: :search))
     |> maybe_reset_hidden_recognition_state(catalog_ready, query_state)}
  end

  defp load_catalog_page_results(false, _query_state, filter_options) do
    {@empty_result, [], %{filter_options | sets: [], rarities: [], types: []}}
  end

  defp load_catalog_page_results(true, query_state, filter_options) do
    filter_options = load_filter_options(filter_options)

    if pack_set_required?(query_state) do
      {@empty_result, [], filter_options}
    else
      result = search_catalog_page(query_state)
      {result, result.entries, filter_options}
    end
  end

  defp search_catalog_page(query_state) do
    case Catalog.search_mtg_oracle_cards(Map.put(query_state, :page, 1)) do
      {:ok, loaded_result} -> loaded_result
      {:error, :catalog_not_synced} -> @empty_result
    end
  end

  @impl true
  def handle_event("change_query", %{"search" => search_params}, socket) do
    schedule_results_patch(search_path(search_params, socket), socket, replace: true)
  end

  @impl true
  def handle_event("submit_query", %{"search" => search_params}, socket) do
    schedule_results_patch(search_path(search_params, socket), socket, replace: false)
  end

  @impl true
  def handle_event("set_acquisition_context", %{"context" => context}, socket) do
    normalized_context = normalize_optional_value(context)

    updated_query_state =
      socket.assigns.query_state
      |> Map.put(:acquisition_context, normalized_context)
      |> reset_pack_set_if_single_card(normalized_context)

    acquisition_context = Instrumentation.normalize_acquisition_context(context)

    if acquisition_context do
      _ =
        Instrumentation.track_add_context_selected(
          socket.assigns.current_scope,
          acquisition_context,
          surface: :catalog_index,
          device_class: socket.assigns.device_class,
          metadata: [from: :catalog_index]
        )
    end

    schedule_results_patch(
      query_state_path(updated_query_state),
      maybe_reset_recognition_for_context_change(socket, normalized_context),
      replace: true
    )
  end

  @impl true
  def handle_event("select_pack_set", %{"pack" => %{"set_code" => set_code}}, socket) do
    normalized_set_code = normalize_optional_value(set_code)

    updated_query_state =
      socket.assigns.query_state
      |> Map.put(:acquisition_context, "pack")
      |> Map.put(:sets, normalize_query_list(normalized_set_code, &String.upcase/1))

    if normalized_set_code do
      _ =
        Instrumentation.track_pack_set_selected(
          socket.assigns.current_scope,
          surface: :catalog_index,
          device_class: socket.assigns.device_class,
          set_code: String.upcase(normalized_set_code)
        )
    end

    schedule_results_patch(query_state_path(updated_query_state), socket, replace: true)
  end

  @impl true
  def handle_event("stage-recognition-upload", _params, socket) do
    {:noreply, clear_recognition_assigns(socket)}
  end

  @impl true
  def handle_event("recognition-capture-feedback", params, socket) do
    {:noreply,
     if recognition_capture_feedback_available?(socket) do
       socket
       |> clear_recognition_feedback_assigns()
       |> assign_recognition_capture_coaching(normalize_recognition_capture_coaching(params))
     else
       clear_recognition_capture_coaching(socket)
     end}
  end

  @impl true
  def handle_event("remove-recognition-upload", %{"ref" => ref}, socket) do
    {:noreply,
     socket
     |> clear_recognition_upload_entry(ref)
     |> clear_recognition_assigns()}
  end

  @impl true
  def handle_event("recognize-staged-card", _params, socket) do
    if recognition_surface_available?(socket.assigns.catalog_ready, socket.assigns.query_state) do
      {:noreply, recognize_staged_card(socket)}
    else
      {:noreply, socket}
    end
  end

  @impl true
  def handle_event("toggle_filters", _params, socket) do
    {:noreply, assign(socket, :filters_open?, !socket.assigns.filters_open?)}
  end

  @impl true
  def handle_event("close_filters", _params, socket) do
    {:noreply, assign(socket, :filters_open?, false)}
  end

  @impl true
  def handle_event("filter_option_search", %{"options" => params}, socket) do
    {:noreply,
     socket
     |> assign(
       :set_filter_search,
       if(Map.has_key?(params, "set_filter_search"),
         do: normalize_optional_value(params["set_filter_search"]),
         else: socket.assigns.set_filter_search
       )
     )
     |> assign(
       :type_filter_search,
       if(Map.has_key?(params, "type_filter_search"),
         do: normalize_optional_value(params["type_filter_search"]),
         else: socket.assigns.type_filter_search
       )
     )}
  end

  @impl true
  def handle_event("update_filters", %{"filters" => filter_params}, socket) do
    schedule_results_patch(filter_path(filter_params, socket), socket, replace: true)
  end

  @impl true
  def handle_event("toggle_rarity", %{"rarity" => rarity}, socket) do
    query_state =
      socket.assigns.query_state
      |> Map.update!(:rarities, &toggle_filter_value(&1, String.downcase(rarity)))

    schedule_results_patch(query_state_path(query_state), socket, replace: true)
  end

  @impl true
  def handle_event("toggle_color", %{"color" => color}, socket) do
    query_state =
      socket.assigns.query_state
      |> Map.update!(:colors, &toggle_filter_value(&1, String.upcase(color)))

    schedule_results_patch(query_state_path(query_state), socket, replace: true)
  end

  @impl true
  def handle_event("remove_filter", %{"type" => type, "value" => value}, socket) do
    query_state =
      case type do
        "sets" ->
          %{
            socket.assigns.query_state
            | sets: List.delete(socket.assigns.query_state.sets, value)
          }

        "rarities" ->
          %{
            socket.assigns.query_state
            | rarities: List.delete(socket.assigns.query_state.rarities, value)
          }

        "colors" ->
          %{
            socket.assigns.query_state
            | colors: List.delete(socket.assigns.query_state.colors, value)
          }

        "types" ->
          %{
            socket.assigns.query_state
            | types: List.delete(socket.assigns.query_state.types, value)
          }

        _ ->
          socket.assigns.query_state
      end

    schedule_results_patch(query_state_path(query_state), socket, replace: true)
  end

  @impl true
  def handle_event("clear_filters", _params, socket) do
    query_state =
      socket.assigns.query_state
      |> Map.put(:sets, [])
      |> Map.put(:rarities, [])
      |> Map.put(:colors, [])
      |> Map.put(:types, [])

    schedule_results_patch(query_state_path(query_state), socket, replace: true)
  end

  @impl true
  def handle_event("load_more", _params, %{assigns: %{catalog_ready: false}} = socket),
    do: {:noreply, socket}

  def handle_event("load_more", _params, %{assigns: %{loading_more: true}} = socket),
    do: {:noreply, socket}

  def handle_event("load_more", _params, %{assigns: %{has_more: false}} = socket),
    do: {:noreply, socket}

  @impl true
  def handle_event("load_more", _params, socket) do
    next_page = socket.assigns.next_page || 1
    send(self(), {:load_more_catalog_results, next_page})

    {:noreply, assign(socket, :loading_more, true)}
  end

  @impl true
  def handle_info({:load_more_catalog_results, next_page}, socket) do
    case Catalog.search_mtg_oracle_cards(Map.put(socket.assigns.query_state, :page, next_page)) do
      {:ok, result} ->
        {:noreply,
         socket
         |> assign(:entries, socket.assigns.entries ++ result.entries)
         |> assign(:result, result)
         |> assign(:has_more, result.has_more)
         |> assign(:next_page, result.next_page)
         |> assign(:loading_more, false)}

      {:error, _reason} ->
        {:noreply, assign(socket, :loading_more, false)}
    end
  end

  @impl true
  def handle_info({:catalog_results_patch, path, replace?}, socket) do
    {:noreply, push_patch(socket, to: path, replace: replace?)}
  end

  defp detail_path(card, query_state) do
    ~p"/catalog/mtg/cards/#{card.id}?#{query_state_params(query_state)}"
  end

  defp search_path(search_params, socket) do
    query_state =
      socket.assigns.query_state
      |> Map.put(:q, normalize_optional_value(search_params["q"]))

    query_state_path(query_state)
  end

  defp filter_path(filter_params, socket) do
    query_state =
      socket.assigns.query_state
      |> Map.put(:sets, normalize_query_list(filter_params["sets"], &String.upcase/1))
      |> Map.put(:rarities, normalize_query_list(filter_params["rarities"], &String.downcase/1))
      |> Map.put(:colors, normalize_query_list(filter_params["colors"], &String.upcase/1))
      |> Map.put(:types, normalize_query_list(filter_params["types"], &String.downcase/1))

    query_state_path(query_state)
  end

  defp query_state_path(query_state) do
    ~p"/catalog/mtg/cards?#{query_state_params(query_state)}"
  end

  defp query_state_params(query_state) do
    query_state
    |> Enum.reject(fn {_key, value} -> value in [nil, "", []] end)
    |> Map.new()
  end

  defp default_query_state do
    %{
      q: nil,
      sets: [],
      rarities: [],
      colors: [],
      types: [],
      return_to_card_id: nil,
      return_to: nil,
      acquisition_context: nil
    }
  end

  defp form_params(query_state), do: %{"q" => query_state.q || ""}

  defp maybe_reset_hidden_recognition_state(socket, catalog_ready, query_state) do
    if recognition_surface_available?(catalog_ready, query_state) do
      socket
    else
      reset_recognition_state(socket)
    end
  end

  defp maybe_reset_recognition_for_context_change(socket, "pack"),
    do: reset_recognition_state(socket)

  defp maybe_reset_recognition_for_context_change(socket, _context), do: socket

  defp recognition_capture_feedback_available?(socket) do
    recognition_surface_available?(socket.assigns.catalog_ready, socket.assigns.query_state) and
      recognition_valid_upload_staged?(socket.assigns.uploads[@recognition_upload])
  end

  defp clear_recognition_assigns(socket) do
    socket
    |> clear_recognition_capture_coaching()
    |> clear_recognition_feedback_assigns()
  end

  defp clear_recognition_feedback_assigns(socket) do
    socket
    |> assign(:recognition_result, nil)
    |> assign(:recognition_error, nil)
    |> assign(:recognition_candidate_query, nil)
    |> assign(:recognition_retention_feedback, nil)
  end

  defp clear_recognition_capture_coaching(socket) do
    assign_recognition_capture_coaching(socket, nil)
  end

  defp assign_recognition_capture_coaching(socket, coaching) do
    if socket.assigns.recognition_capture_coaching == coaching do
      socket
    else
      assign(socket, :recognition_capture_coaching, coaching)
    end
  end

  defp recognize_staged_card(socket) do
    attempt =
      socket
      |> consume_uploaded_entries(@recognition_upload, fn meta, entry ->
        {:ok, recognize_uploaded_entry(socket, meta, entry)}
      end)
      |> List.first()

    case attempt do
      %{outcome: {:match, result, oracle_card}, policy_summary: policy_summary} = attempt ->
        socket
        |> assign(:recognition_retention_policy, policy_summary)
        |> maybe_track_recognition_outcome({:match, result})
        |> clear_recognition_assigns()
        |> put_flash(
          :info,
          recognition_match_flash_message(oracle_card, attempt.retention_feedback)
        )
        |> push_navigate(to: detail_path(oracle_card, socket.assigns.query_state))

      %{outcome: {:no_match, result}, policy_summary: policy_summary} = attempt ->
        socket
        |> apply_recognition_attempt_feedback(policy_summary, attempt.retention_feedback)
        |> maybe_track_recognition_outcome({:no_match, result})
        |> assign(:recognition_result, result)
        |> assign(:recognition_error, nil)
        |> assign(:recognition_candidate_query, recognition_candidate_query(result))

      %{outcome: {:error, error}, policy_summary: policy_summary} = attempt ->
        socket
        |> apply_recognition_attempt_feedback(policy_summary, attempt.retention_feedback)
        |> maybe_track_recognition_outcome({:error, error})
        |> assign(:recognition_result, nil)
        |> assign(:recognition_error, error)
        |> assign(:recognition_candidate_query, nil)

      nil ->
        socket
        |> clear_recognition_assigns()
        |> assign(:recognition_retention_policy, load_recognition_retention_policy_summary())
        |> assign(:recognition_result, nil)
        |> assign(:recognition_error, missing_recognition_upload_error())
        |> assign(:recognition_candidate_query, nil)
    end
  end

  defp recognize_uploaded_entry(socket, meta, entry) do
    policy_summary = load_recognition_retention_policy_summary()

    {retained_artifact, retention_feedback} =
      maybe_retain_uploaded_entry(socket, meta, entry, policy_summary)

    outcome = perform_recognition_on_uploaded_entry(meta, entry)
    _ = maybe_record_retained_artifact_outcome(retained_artifact, outcome)

    %{
      outcome: outcome,
      policy_summary: policy_summary,
      retention_feedback: retention_feedback
    }
  end

  defp perform_recognition_on_uploaded_entry(meta, entry) do
    case Recognition.recognize(%{
           image_path: meta.path,
           mime_type: normalize_optional_value(entry.client_type),
           source: :upload
         }) do
      {:ok, %{status: :match} = result} ->
        case Catalog.fetch_mtg_oracle_card(result.oracle_card_id) do
          {:ok, oracle_card} -> {:match, result, oracle_card}
          {:error, :not_found} -> {:error, missing_local_card_error()}
        end

      {:ok, %{status: :no_match} = result} ->
        {:no_match, result}

      {:error, error} ->
        {:error, error}
    end
  end

  defp maybe_retain_uploaded_entry(_socket, _meta, _entry, %{retention_enabled?: false}) do
    {:ephemeral, nil}
  end

  defp maybe_retain_uploaded_entry(socket, meta, entry, policy_summary) do
    case safe_retain_uploaded_entry(recognition_retention_upload_attrs(socket, meta, entry)) do
      {:ok, %RetainedArtifact{} = artifact} ->
        {artifact, recognition_retention_feedback(:retained)}

      {:ok, :ephemeral} ->
        {:ephemeral, recognition_retention_feedback(:ephemeral_not_applied, policy_summary)}

      {:error, reason} ->
        _ = log_recognition_retention_fallback(reason)
        {:ephemeral, recognition_retention_feedback(:ephemeral_fallback, policy_summary)}
    end
  end

  defp safe_retain_uploaded_entry(attrs) do
    case retention_module().retain_upload(attrs) do
      {:ok, :ephemeral} = result -> result
      {:ok, %RetainedArtifact{} = artifact} -> {:ok, artifact}
      {:error, reason} -> {:error, reason}
      _other -> {:error, {:copy_failed, "temporary retention is unavailable"}}
    end
  rescue
    _error ->
      Logger.warning("catalog recognition retention copy raised")
      {:error, {:copy_failed, "temporary retention is unavailable"}}
  catch
    kind, _reason ->
      Logger.warning("catalog recognition retention copy crashed kind=#{kind}")
      {:error, {:copy_failed, "temporary retention is unavailable"}}
  end

  defp recognition_retention_upload_attrs(socket, meta, entry) do
    %{
      uploader_id: socket.assigns.current_scope.user.id,
      source_path: meta.path,
      filename: normalize_optional_value(entry.client_name) || "recognition-upload",
      content_type: normalize_optional_value(entry.client_type)
    }
  end

  defp maybe_record_retained_artifact_outcome(%RetainedArtifact{} = artifact, outcome) do
    case safe_record_retained_artifact_outcome(artifact, retained_artifact_outcome(outcome)) do
      {:ok, _updated_artifact} ->
        :ok

      {:error, reason} ->
        _ = log_recognition_retention_fallback(reason)
        :error
    end
  end

  defp maybe_record_retained_artifact_outcome(_artifact, _outcome), do: :ok

  defp safe_record_retained_artifact_outcome(artifact, outcome) do
    case retention_module().record_artifact_outcome(artifact, outcome) do
      {:ok, %RetainedArtifact{} = updated_artifact} -> {:ok, updated_artifact}
      {:error, reason} -> {:error, reason}
      _other -> {:error, {:persistence_failed, "retention outcome could not be recorded"}}
    end
  rescue
    _error ->
      Logger.warning("catalog recognition retention outcome recording raised")
      {:error, {:persistence_failed, "retention outcome could not be recorded"}}
  catch
    kind, _reason ->
      Logger.warning("catalog recognition retention outcome recording crashed kind=#{kind}")
      {:error, {:persistence_failed, "retention outcome could not be recorded"}}
  end

  defp retained_artifact_outcome({:match, result, _oracle_card}), do: {:match, result}
  defp retained_artifact_outcome({:no_match, result}), do: {:no_match, result}
  defp retained_artifact_outcome({:error, error}), do: {:error, error}

  defp apply_recognition_attempt_feedback(socket, policy_summary, retention_feedback) do
    socket
    |> assign(:recognition_retention_policy, policy_summary)
    |> clear_recognition_assigns()
    |> assign(:recognition_retention_feedback, retention_feedback)
  end

  defp recognition_match_flash_message(oracle_card, %{
         state: "ephemeral_fallback",
         message: message
       }) do
    "Recognized #{oracle_card.name}. Confirm the exact print before saving. #{message}"
  end

  defp recognition_match_flash_message(oracle_card, _retention_feedback) do
    "Recognized #{oracle_card.name}. Confirm the exact print before saving."
  end

  defp recognition_retention_feedback(:retained) do
    %{
      state: "retained",
      message:
        "This submitted photo is temporarily retained for up to 24 hours under the current admin policy."
    }
  end

  defp recognition_retention_feedback(kind, %{retention_enabled?: true})
       when kind in [:ephemeral_fallback, :ephemeral_not_applied] do
    %{
      state: "ephemeral_fallback",
      message: recognition_retention_fallback_message(kind)
    }
  end

  defp recognition_retention_feedback(_kind, _policy_summary), do: nil

  defp recognition_retention_fallback_message(:ephemeral_fallback) do
    "Temporary 24-hour retention was unavailable for this attempt. Recognition continued without saving the photo."
  end

  defp recognition_retention_fallback_message(:ephemeral_not_applied) do
    "Temporary 24-hour retention was not applied to this attempt. Recognition continued without saving the photo."
  end

  defp recognition_retention_fallback_message(_kind) do
    "Recognition continued without saving the photo."
  end

  defp log_recognition_retention_fallback(reason) do
    Logger.warning(
      "catalog recognition retention fallback summary=#{recognition_retention_failure_summary(reason)}"
    )

    :error
  end

  defp recognition_retention_failure_summary({:copy_failed, summary}) when is_binary(summary),
    do: summary

  defp recognition_retention_failure_summary({:persistence_failed, summary})
       when is_binary(summary),
       do: summary

  defp recognition_retention_failure_summary(%Ecto.Changeset{} = changeset) do
    fields =
      changeset.errors
      |> Keyword.keys()
      |> Enum.map(&to_string/1)
      |> Enum.uniq()
      |> Enum.sort()

    case fields do
      [] -> "retention request is invalid"
      _other -> "retention request is invalid for #{Enum.join(fields, ", ")}"
    end
  end

  defp recognition_retention_failure_summary(_reason),
    do: "temporary retention is unavailable"

  defp load_recognition_retention_policy_summary do
    retention_module()
    |> safe_effective_policy()
    |> Retention.normalize_policy_summary()
  end

  defp safe_effective_policy(retention_module) do
    retention_module.effective_policy()
  rescue
    _error ->
      default_recognition_retention_policy()
  catch
    _kind, _reason ->
      default_recognition_retention_policy()
  end

  defp default_recognition_retention_policy do
    Retention.normalize_policy_summary(nil)
  end

  defp missing_recognition_upload_error do
    {:error, error} = Recognition.recognize(%{})
    error
  end

  defp missing_local_card_error do
    %{
      reason: :catalog_oracle_card_not_found,
      message: "Recognition found a card, but it is missing from the local catalog.",
      details: %{}
    }
  end

  defp maybe_track_recognition_outcome(socket, outcome) do
    _ = safe_track_recognition_outcome(socket, outcome)
    socket
  end

  defp safe_track_recognition_outcome(socket, outcome) do
    case instrumentation_module().track_recognition_outcome(
           socket.assigns.current_scope,
           outcome,
           recognition_tracking_opts(socket)
         ) do
      {:ok, _event} ->
        :ok

      {:error, reason} ->
        Logger.warning(
          "catalog recognition outcome tracking failed outcome=#{recognition_outcome_name(outcome)} reason=#{inspect(reason)}"
        )

        :error
    end
  rescue
    error ->
      Logger.warning(
        "catalog recognition outcome tracking raised outcome=#{recognition_outcome_name(outcome)} error=#{Exception.message(error)}"
      )

      :error
  catch
    kind, reason ->
      Logger.warning(
        "catalog recognition outcome tracking crashed outcome=#{recognition_outcome_name(outcome)} kind=#{kind} reason=#{inspect(reason)}"
      )

      :error
  end

  defp recognition_tracking_opts(socket) do
    [
      surface: :catalog_index,
      device_class: socket.assigns.device_class,
      acquisition_context: recognition_tracking_acquisition_context(socket.assigns.query_state)
    ]
  end

  defp recognition_tracking_acquisition_context(%{acquisition_context: "pack"}), do: :pack
  defp recognition_tracking_acquisition_context(_query_state), do: :single_card

  defp recognition_outcome_name({outcome, _payload}), do: outcome
  defp recognition_outcome_name(_outcome), do: :unknown

  defp instrumentation_module do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(:instrumentation_module, Instrumentation)
  end

  defp retention_module do
    Application.get_env(:grimoire, __MODULE__, [])
    |> Keyword.get(:retention_module, Retention)
  end

  defp recognition_candidate_query(%{status: :no_match, raw: raw}) when is_map(raw) do
    fetch_recognition_raw_string(raw, "name")
  end

  defp recognition_candidate_query(_result), do: nil

  defp fetch_recognition_raw_string(raw, key) do
    case Map.get(raw, key) || Map.get(raw, String.to_atom(key)) do
      value when is_binary(value) and value != "" -> value
      _other -> nil
    end
  end

  defp discard_recognition_upload(socket) do
    socket.assigns.uploads
    |> Map.fetch!(@recognition_upload)
    |> Map.fetch!(:entries)
    |> Enum.reduce(socket, fn entry, acc ->
      clear_recognition_upload_entry(acc, entry.ref)
    end)
  end

  defp clear_recognition_upload_entry(socket, ref) do
    upload_conf = Map.fetch!(socket.assigns.uploads, @recognition_upload)

    case Enum.find(upload_conf.entries, &(&1.ref == ref)) do
      nil ->
        socket

      %{done?: true} ->
        Upload.drop_upload_entries(socket, upload_conf, [ref])

      _entry ->
        try do
          cancel_upload(socket, @recognition_upload, ref)
        catch
          :exit, _reason -> Upload.drop_upload_entries(socket, upload_conf, [ref])
        end
    end
  end

  defp reset_recognition_state(socket) do
    socket
    |> discard_recognition_upload()
    |> clear_recognition_assigns()
  end

  defp build_query_state(params) do
    %{
      q: normalize_optional_value(params["q"]),
      sets: normalize_query_list(params["sets"], &String.upcase/1),
      rarities: normalize_query_list(params["rarities"], &String.downcase/1),
      colors: normalize_query_list(params["colors"], &String.upcase/1),
      types: normalize_query_list(params["types"], &String.downcase/1),
      return_to_card_id: normalize_optional_value(params["return_to_card_id"]),
      return_to: normalize_optional_value(params["return_to"]),
      acquisition_context: normalize_optional_value(params["acquisition_context"])
    }
  end

  defp normalize_query_list(nil, _transform), do: []

  defp normalize_query_list(value, transform) when is_list(value) do
    value
    |> Enum.map(&normalize_optional_value/1)
    |> Enum.reject(&is_nil/1)
    |> Enum.map(transform)
    |> Enum.uniq()
  end

  defp normalize_query_list(value, transform) when is_binary(value) do
    normalize_query_list([value], transform)
  end

  defp normalize_query_list(_value, _transform), do: []

  defp normalize_optional_value(nil), do: nil

  defp normalize_optional_value(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_optional_value(value), do: value

  defp load_filter_options(%{sets: [_ | _], rarities: [_ | _], types: [_ | _]} = options),
    do: options

  defp load_filter_options(options) do
    %{
      options
      | sets: Catalog.list_mtg_set_filter_options(),
        rarities: Catalog.list_mtg_rarity_filter_options(),
        types: Catalog.list_mtg_card_type_filter_options()
    }
  end

  defp filtered_set_options(options, nil), do: Enum.take(options, 18)

  defp filtered_set_options(options, query) do
    downcased = String.downcase(query)

    options
    |> Enum.filter(fn set ->
      String.contains?(String.downcase(set.name), downcased) or
        String.contains?(String.downcase(set.code), downcased)
    end)
    |> Enum.take(24)
  end

  defp filtered_type_options(options, nil), do: options

  defp filtered_type_options(options, query) do
    downcased = String.downcase(query)
    Enum.filter(options, &String.contains?(String.downcase(&1), downcased))
  end

  defp active_filter_count(query_state) do
    Enum.count(query_state.sets) + Enum.count(query_state.rarities) +
      Enum.count(query_state.colors) +
      Enum.count(query_state.types)
  end

  defp pack_set_required?(query_state) do
    query_state.acquisition_context == "pack" and query_state.sets == []
  end

  defp selected_pack_set(query_state), do: List.first(query_state.sets)

  defp pack_set_options(set_options) do
    Enum.map(set_options, fn set -> {set.name, set.code} end)
  end

  defp recognition_surface_available?(catalog_ready, query_state) do
    catalog_ready and query_state.acquisition_context != "pack"
  end

  defp recognition_panel_state(catalog_ready, query_state) do
    if recognition_surface_available?(catalog_ready, query_state), do: "available", else: "hidden"
  end

  defp recognition_upload_state(%{entries: entries, errors: errors}) do
    cond do
      Enum.any?(entries, & &1.valid?) -> "staged"
      errors != [] or entries != [] -> "error"
      true -> "empty"
    end
  end

  defp recognition_retention_mode(policy_summary) do
    policy_summary
    |> Retention.normalize_policy_summary()
    |> Map.fetch!(:mode)
  end

  defp recognition_intro_copy(policy_summary) do
    case recognition_retention_mode(policy_summary) do
      "retain_for_24_hours" ->
        "Preview stays local until you explicitly continue. If you continue, the submitted recognition photo may be retained for up to 24 hours under the current admin policy."

      _other ->
        "Preview only. Nothing is saved, and recognition does not run until you explicitly continue."
    end
  end

  defp recognition_staged_copy(policy_summary) do
    case recognition_retention_mode(policy_summary) do
      "retain_for_24_hours" ->
        "Preview stays local to this browser session until you explicitly continue or remove it. If you continue now, the submitted photo may be retained for up to 24 hours under the current admin policy."

      _other ->
        "Ephemeral preview only. This upload stays local to the browser session until you explicitly continue or remove it."
    end
  end

  defp recognition_retention_feedback_classes(%{state: "retained"}),
    do: "border-info/35 bg-info/10"

  defp recognition_retention_feedback_classes(%{state: "ephemeral_fallback"}),
    do: "border-warning/35 bg-warning/10"

  defp recognition_retention_feedback_classes(_feedback), do: "border-base-300 bg-base-100"

  defp recognition_capture_coaching_state(%{state: state}) when is_binary(state), do: state
  defp recognition_capture_coaching_state(_coaching), do: "idle"

  defp recognition_capture_coaching_classes(upload, coaching) do
    cond do
      recognition_capture_waiting?(upload, coaching) ->
        "border-base-300 bg-base-100"

      recognition_capture_coaching_state(coaching) == "ready" ->
        "border-success/35 bg-success/10"

      recognition_capture_coaching_state(coaching) in ["quality_risk", "framing_risk"] ->
        "border-warning/35 bg-warning/10"

      true ->
        "border-base-300 bg-base-100"
    end
  end

  defp recognition_capture_coaching_title(upload, coaching) do
    cond do
      not recognition_valid_upload_staged?(upload) ->
        "Stage a photo to get browser coaching"

      recognition_capture_waiting?(upload, coaching) ->
        "Browser capture coaching is waiting on the staged preview"

      recognition_capture_coaching_state(coaching) == "ready" ->
        "This photo looks ready for recognition"

      recognition_capture_coaching_state(coaching) == "quality_risk" ->
        "Retake recommended before recognition"

      recognition_capture_coaching_state(coaching) == "framing_risk" ->
        "Retake recommended to improve framing"

      true ->
        "Browser capture coaching is unavailable"
    end
  end

  defp recognition_capture_coaching_message(upload, coaching) do
    cond do
      not recognition_valid_upload_staged?(upload) ->
        "Stage one card photo to get advisory browser coaching before you submit it."

      recognition_capture_waiting?(upload, coaching) ->
        "The browser will inspect the staged preview after the upload finishes. You can still continue without this hint."

      recognition_capture_coaching_state(coaching) == "ready" ->
        "This staged photo looks usable for a recognition attempt. Continue when the preview matches the card you want."

      recognition_capture_coaching_state(coaching) == "quality_risk" ->
        "The staged preview may be too reflective, dim, or soft for a dependable match."

      recognition_capture_coaching_state(coaching) == "framing_risk" ->
        "Recognition works best when the full card front fills the frame and stays square to the camera."

      true ->
        "This browser could not inspect the staged preview. You can still continue, but a fresh straight-on photo may help if recognition misses."
    end
  end

  defp recognition_capture_measurements(%{
         width: width,
         height: height,
         aspect_ratio: aspect_ratio
       }) do
    pieces =
      []
      |> maybe_prepend_dimensions(width, height)
      |> maybe_append_aspect_ratio(aspect_ratio)

    case pieces do
      [] -> nil
      _ -> "Preview check: #{Enum.join(pieces, " · ")}"
    end
  end

  defp recognition_capture_measurements(_coaching), do: nil

  defp recognition_capture_guidance(upload, coaching) do
    cond do
      not recognition_valid_upload_staged?(upload) ->
        []

      recognition_capture_waiting?(upload, coaching) ->
        [
          "Camera capture is still only a browser hint. Recognition stays explicit when you decide to continue."
        ]

      recognition_capture_coaching_state(coaching) == "ready" ->
        ["Recognition still waits for your explicit submit."]

      recognition_capture_coaching_state(coaching) in ["quality_risk", "framing_risk"] ->
        recognition_capture_warning_guidance(coaching.warnings)

      recognition_capture_coaching_state(coaching) == "analysis_unavailable" ->
        ["Recognition remains available if you want to continue without browser coaching."]

      true ->
        []
    end
  end

  defp recognition_capture_waiting?(upload, coaching) do
    recognition_valid_upload_staged?(upload) and is_nil(coaching)
  end

  defp recognition_valid_upload_staged?(%{entries: entries}) do
    Enum.any?(entries, & &1.valid?)
  end

  defp normalize_recognition_capture_coaching(params) when is_map(params) do
    normalized_state =
      params
      |> Map.get("state", Map.get(params, :state))
      |> normalize_recognition_capture_state()

    if normalized_state == "analysis_unavailable" do
      %{state: normalized_state, warnings: [], width: nil, height: nil, aspect_ratio: nil}
    else
      width = params |> Map.get("width", Map.get(params, :width)) |> normalize_positive_integer()

      height =
        params |> Map.get("height", Map.get(params, :height)) |> normalize_positive_integer()

      aspect_ratio =
        params
        |> Map.get("aspect_ratio", Map.get(params, :aspect_ratio))
        |> normalize_positive_number()
        |> normalize_aspect_ratio(width, height)

      %{
        state: normalized_state,
        warnings:
          params
          |> Map.get("warnings", Map.get(params, :warnings))
          |> normalize_recognition_capture_warnings(),
        width: width,
        height: height,
        aspect_ratio: aspect_ratio
      }
    end
  end

  defp normalize_recognition_capture_coaching(_params) do
    %{state: "analysis_unavailable", warnings: [], width: nil, height: nil, aspect_ratio: nil}
  end

  defp normalize_recognition_capture_state(state) when is_binary(state) do
    if state in @recognition_capture_states, do: state, else: "analysis_unavailable"
  end

  defp normalize_recognition_capture_state(_state), do: "analysis_unavailable"

  defp normalize_recognition_capture_warnings(warnings) when is_list(warnings) do
    warnings
    |> Enum.map(&normalize_optional_value/1)
    |> Enum.reject(&is_nil/1)
    |> Enum.filter(&Map.has_key?(@recognition_capture_warning_messages, &1))
    |> Enum.uniq()
    |> Enum.take(3)
  end

  defp normalize_recognition_capture_warnings(_warnings), do: []

  defp normalize_positive_integer(value) when is_integer(value) and value > 0, do: value

  defp normalize_positive_integer(value) when is_binary(value) do
    case Integer.parse(value) do
      {parsed, ""} when parsed > 0 -> parsed
      _other -> nil
    end
  end

  defp normalize_positive_integer(_value), do: nil

  defp normalize_positive_number(value) when is_float(value) and value > 0.0, do: value
  defp normalize_positive_number(value) when is_integer(value) and value > 0, do: value / 1

  defp normalize_positive_number(value) when is_binary(value) do
    case Float.parse(value) do
      {parsed, ""} when parsed > 0.0 -> parsed
      _other -> nil
    end
  end

  defp normalize_positive_number(_value), do: nil

  defp normalize_aspect_ratio(nil, width, height) when is_integer(width) and is_integer(height) do
    width / height
  end

  defp normalize_aspect_ratio(aspect_ratio, _width, _height), do: aspect_ratio

  defp recognition_capture_warning_guidance([]) do
    ["Retake with even light, a steady hand, and the full card frame visible."]
  end

  defp recognition_capture_warning_guidance(warnings) do
    Enum.map(warnings, &Map.fetch!(@recognition_capture_warning_messages, &1))
  end

  defp maybe_prepend_dimensions(pieces, width, height)
       when is_integer(width) and is_integer(height) do
    pieces ++ ["#{width} × #{height} px"]
  end

  defp maybe_prepend_dimensions(pieces, _width, _height), do: pieces

  defp maybe_append_aspect_ratio(pieces, aspect_ratio) when is_number(aspect_ratio) do
    pieces ++ ["aspect #{Float.round(aspect_ratio, 2)}"]
  end

  defp maybe_append_aspect_ratio(pieces, _aspect_ratio), do: pieces

  defp recognition_size_label, do: "2 MB"

  defp recognition_feedback_state(%{status: :no_match}, _error), do: "no_match"
  defp recognition_feedback_state(_result, error) when not is_nil(error), do: "error"
  defp recognition_feedback_state(_result, _error), do: "idle"

  defp recognition_feedback_classes(%{status: :no_match}, _error),
    do: "border-warning/35 bg-warning/10"

  defp recognition_feedback_classes(_result, error) when not is_nil(error),
    do: "border-error/35 bg-error/10"

  defp recognition_feedback_classes(_result, _error), do: "border-base-300 bg-base-100"

  defp recognition_feedback_title(
         %{status: :no_match, failure_reason: "degraded_quality"},
         _error
       ),
       do: "Recognition needs a clearer photo"

  defp recognition_feedback_title(
         %{status: :no_match, failure_reason: "ambiguous_match"},
         _error
       ),
       do: "Recognition found more than one likely card"

  defp recognition_feedback_title(
         %{status: :no_match, failure_reason: "framing_failure"},
         _error
       ),
       do: "Recognition needs the whole card in frame"

  defp recognition_feedback_title(%{status: :no_match}, _error),
    do: "Recognition could not confirm the card"

  defp recognition_feedback_title(_result, %{reason: :runtime_unavailable}),
    do: "Recognition is unavailable right now"

  defp recognition_feedback_title(_result, %{reason: :timeout}),
    do: "Recognition timed out"

  defp recognition_feedback_title(_result, %{reason: :catalog_oracle_card_not_found}),
    do: "Recognition found a card that is missing locally"

  defp recognition_feedback_title(_result, error) when not is_nil(error),
    do: "Recognition could not continue"

  defp recognition_feedback_title(_result, _error), do: "Recognition feedback"

  defp recognition_feedback_message(%{status: :no_match, message: message}, _error)
       when is_binary(message) and message != "",
       do: message

  defp recognition_feedback_message(%{status: :no_match, failure_reason: reason}, _error),
    do: recognition_failure_reason_to_string(reason)

  defp recognition_feedback_message(_result, %{message: message})
       when is_binary(message) and message != "",
       do: message

  defp recognition_feedback_message(_result, _error),
    do: "Recognition could not determine the card."

  defp recognition_recovery_guidance(
         %{status: :no_match, failure_reason: "degraded_quality"},
         _error,
         candidate_query
       ) do
    [
      "Retry with a brighter, glare-free photo that fills the frame.",
      recognition_search_guidance(candidate_query),
      recognition_manual_add_guidance()
    ]
  end

  defp recognition_recovery_guidance(
         %{status: :no_match, failure_reason: "ambiguous_match"},
         _error,
         candidate_query
       ) do
    [
      "Retry with the full card front square to the camera so recognition can separate similar cards.",
      recognition_search_guidance(candidate_query),
      recognition_manual_add_guidance()
    ]
  end

  defp recognition_recovery_guidance(
         %{status: :no_match, failure_reason: "framing_failure"},
         _error,
         candidate_query
       ) do
    [
      "Retry with the entire card frame visible against a simple background.",
      recognition_search_guidance(candidate_query),
      recognition_manual_add_guidance()
    ]
  end

  defp recognition_recovery_guidance(%{status: :no_match}, _error, candidate_query) do
    [
      "Retry with a fresh photo of a single card.",
      recognition_search_guidance(candidate_query),
      recognition_manual_add_guidance()
    ]
  end

  defp recognition_recovery_guidance(_result, %{reason: :runtime_unavailable}, _candidate_query) do
    [
      "Retry again later after the recognition service recovers.",
      "Search the catalog manually if you still want to add the card now.",
      recognition_manual_add_guidance()
    ]
  end

  defp recognition_recovery_guidance(_result, %{reason: :timeout}, _candidate_query) do
    [
      "Retry with a fresh photo in case the upload or runtime stalled.",
      "Search the catalog manually if you already know the card name.",
      recognition_manual_add_guidance()
    ]
  end

  defp recognition_recovery_guidance(
         _result,
         %{reason: :catalog_oracle_card_not_found},
         _candidate_query
       ) do
    [
      "Retry once with a fresh photo in case recognition locked onto the wrong reference.",
      "Search the catalog manually to choose the correct local card.",
      recognition_manual_add_guidance()
    ]
  end

  defp recognition_recovery_guidance(_result, error, _candidate_query) when not is_nil(error) do
    [
      "Retry once with a fresh photo.",
      "Search the catalog manually instead while recognition is unstable.",
      recognition_manual_add_guidance()
    ]
  end

  defp recognition_recovery_guidance(_result, _error, _candidate_query), do: []

  defp recognition_search_guidance(candidate_query)
       when is_binary(candidate_query) and candidate_query != "" do
    "Use Search for #{candidate_query} if that looks like the right card."
  end

  defp recognition_search_guidance(_candidate_query) do
    "Search the catalog manually if you already know the card name."
  end

  defp recognition_manual_add_guidance do
    "Continue with manual add if you want to skip recognition entirely."
  end

  defp recognition_failure_reason_to_string("degraded_quality") do
    "Recognition could not get a confident match from this photo."
  end

  defp recognition_failure_reason_to_string("ambiguous_match") do
    "Recognition found multiple close matches and could not separate them."
  end

  defp recognition_failure_reason_to_string("framing_failure") do
    "Recognition could not see the full card frame."
  end

  defp recognition_failure_reason_to_string("low_confidence") do
    "Recognition could not get a confident match from this photo."
  end

  defp recognition_failure_reason_to_string(reason) when is_binary(reason) do
    "Recognition returned #{String.replace(reason, "_", " ")}."
  end

  defp recognition_failure_reason_to_string(_reason) do
    "Recognition could not confidently match this photo."
  end

  defp recognition_upload_error_to_string(:not_accepted) do
    "Recognition photo must be a JPG, PNG, GIF, or WEBP image."
  end

  defp recognition_upload_error_to_string(:too_large) do
    "Recognition photo must be 2 MB or smaller."
  end

  defp recognition_upload_error_to_string(:too_many_files) do
    "Stage only one recognition photo at a time."
  end

  defp recognition_upload_error_to_string(_error) do
    "Recognition photo could not be staged."
  end

  defp acquisition_context_heading(%{acquisition_context: "pack"}), do: "Pack add"
  defp acquisition_context_heading(_query_state), do: "Single-card add"

  defp acquisition_context_copy(%{acquisition_context: "pack"}) do
    "Choose the opened set first so the catalog stays narrowed while you confirm each print."
  end

  defp acquisition_context_copy(_query_state) do
    "Search the catalog for one card at a time, then continue into the full collection form."
  end

  defp context_button_classes(true) do
    "rounded-full bg-primary px-4 py-2 text-sm font-semibold text-primary-content shadow-sm"
  end

  defp context_button_classes(false) do
    "rounded-full px-4 py-2 text-sm font-semibold text-base-content/75 transition hover:bg-base-200"
  end

  attr :label, :string, required: true
  attr :to, :string, required: true

  defp filter_chip(assigns) do
    ~H"""
    <.link
      patch={@to}
      class="inline-flex items-center gap-2 rounded-lg border border-base-300 bg-base-100 px-3 py-1.5 text-sm text-base-content/75 transition hover:border-base-content/35 hover:text-base-content"
    >
      <span>{@label}</span>
      <.icon name="hero-x-mark-mini" class="size-4" />
    </.link>
    """
  end

  defp active_filter_chips(query_state, filter_options) do
    set_lookup = Map.new(filter_options.sets, &{&1.code, &1})

    set_chips =
      Enum.map(query_state.sets, fn code ->
        %{
          label: Map.get(set_lookup, code, %{name: code}).name,
          to: remove_filter_path(query_state, "sets", code)
        }
      end)

    rarity_chips =
      Enum.map(query_state.rarities, fn rarity ->
        %{label: format_label(rarity), to: remove_filter_path(query_state, "rarities", rarity)}
      end)

    color_chips =
      Enum.map(query_state.colors, fn color ->
        %{label: color_label(color), to: remove_filter_path(query_state, "colors", color)}
      end)

    type_chips =
      Enum.map(query_state.types, fn type ->
        %{label: String.capitalize(type), to: remove_filter_path(query_state, "types", type)}
      end)

    set_chips ++ rarity_chips ++ color_chips ++ type_chips
  end

  defp results_heading(:browse, _query), do: "Browse cards"
  defp results_heading(:search, nil), do: "Browse cards"
  defp results_heading(:search, query), do: "Results for “#{query}”"

  defp results_subheading(result) do
    "#{result.total_entries} Oracle-card #{if(result.total_entries == 1, do: "match", else: "matches")}"
  end

  defp empty_state_copy(:browse), do: "No cards are available in the local catalog yet."

  defp empty_state_copy(:search),
    do:
      "No Oracle cards matched that search. Adjust the text or filters, or fall back to manual entry."

  defp manual_add_path, do: ~p"/cards/new?#{%{game: "other", acquisition_context: "manual"}}"

  defp search_fallback_path(query_state, candidate_query) do
    query_state
    |> Map.put(:q, normalize_optional_value(candidate_query))
    |> query_state_path()
  end

  defp oracle_preview_image(card) do
    CardPresentation.image_uri(display_record(card)) ||
      CardPresentation.thumbnail_uri(display_record(card))
  end

  defp color_identity_symbols(card), do: CardPresentation.color_identity_symbols(card)
  defp multiple_faces?(card), do: CardPresentation.multiple_faces?(card)

  defp browse_card_stats(card),
    do: "#{card.print_count} total · #{card.standard_family_print_count} std"

  defp release_badge_label(card) do
    cond do
      display_record_released?(card) -> "Released"
      match?(%Date{}, CardPresentation.release_date(display_record(card))) -> "Preview"
      true -> "Pending"
    end
  end

  defp release_badge_classes(card) do
    if display_record_released?(card) do
      "border-success/30 bg-success/10 text-success"
    else
      "border-warning/35 bg-warning/10 text-warning"
    end
  end

  defp color_label("W"), do: "White"
  defp color_label("U"), do: "Blue"
  defp color_label("B"), do: "Black"
  defp color_label("R"), do: "Red"
  defp color_label("G"), do: "Green"
  defp color_label("C"), do: "Colorless"
  defp color_label(value), do: value

  defp format_label(nil), do: "—"

  defp format_label(value) when is_binary(value) do
    value
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp toggle_filter_value(values, value) do
    if value in values do
      List.delete(values, value)
    else
      values ++ [value]
    end
  end

  defp color_filter_tokens(color), do: [Symbology.token("{#{color}}")]

  defp display_record(%{display_print: display_print}) when is_struct(display_print),
    do: display_print

  defp display_record(card), do: card

  defp display_record_released?(card) do
    CardPresentation.released?(display_record(card))
  end

  defp schedule_results_patch(path, socket, opts) do
    send(self(), {:catalog_results_patch, path, Keyword.get(opts, :replace, true)})
    {:noreply, assign(socket, :loading_results, true)}
  end

  defp remove_filter_path(query_state, type, value) do
    query_state
    |> remove_filter_query_state(type, value)
    |> query_state_path()
  end

  defp clear_filters_path(query_state) do
    query_state
    |> Map.put(:sets, [])
    |> Map.put(:rarities, [])
    |> Map.put(:colors, [])
    |> Map.put(:types, [])
    |> query_state_path()
  end

  defp reset_pack_set_if_single_card(query_state, context)
       when context in ["single_card", :single_card] do
    %{query_state | sets: []}
  end

  defp reset_pack_set_if_single_card(query_state, _context), do: query_state

  defp remove_filter_query_state(query_state, "sets", value),
    do: %{query_state | sets: List.delete(query_state.sets, value)}

  defp remove_filter_query_state(query_state, "rarities", value),
    do: %{query_state | rarities: List.delete(query_state.rarities, value)}

  defp remove_filter_query_state(query_state, "colors", value),
    do: %{query_state | colors: List.delete(query_state.colors, value)}

  defp remove_filter_query_state(query_state, "types", value),
    do: %{query_state | types: List.delete(query_state.types, value)}

  defp remove_filter_query_state(query_state, _type, _value), do: query_state
end
