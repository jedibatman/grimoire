defmodule GrimoireWeb.DeckLive.Show do
  @moduledoc """
  Authenticated deck detail page with collection-aware deck lab surfaces.
  """

  use GrimoireWeb, :live_view

  alias Decimal, as: D
  alias Grimoire.Catalog
  alias Grimoire.Catalog.CardPresentation
  alias Grimoire.Decks
  alias Grimoire.Decks.{Entry, PlaytestReadiness, Report}
  alias Grimoire.Decks.Import, as: DeckImport
  alias Grimoire.Decks.Playtest.SessionState
  alias Grimoire.Localization
  alias GrimoireWeb.DeckLive.PlaytesterPanel

  @default_search_params %{"q" => "", "section" => "mainboard", "quantity" => "1"}
  @stack_card_vertical_step 36
  @stack_card_visual_height 268

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope} content_width="wide">
      <div class="w-full max-w-none space-y-6 px-3 sm:px-4 lg:px-6">
        <.header>
          {@deck.name}
          <:subtitle>
            {format_label(@deck.format)} deck · {pluralize(
              @deck_report.total_required_quantity,
              "copy",
              "copies"
            )}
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

        <.deck_import_panel
          import_text={@import_text}
          import_mode={@import_mode}
          uploads={@uploads}
          import_upload_errors={@import_upload_errors}
          import_preview={@import_preview}
        />

        <.deck_canvas
          deck={@deck}
          deck_report={@deck_report}
          deck_view_mode={@deck_view_mode}
          deck_group_mode={@deck_group_mode}
          card_context_menu={@card_context_menu}
          current_locale={@current_locale}
        />

        <PlaytesterPanel.panel
          deck={@deck}
          opponent_candidates={@playtest_opponent_candidates}
          selected_opponent_ids={@playtest_selected_opponent_ids}
          readiness={@playtest_readiness}
          selection_error={@playtest_selection_error}
          session_view={@playtest_session_view}
        />

        <details
          id="deck-analytics"
          class="rounded-3xl border border-base-300 bg-base-100 shadow-sm"
        >
          <summary class="flex cursor-pointer list-none items-center justify-between gap-4 p-6">
            <div>
              <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
                Deck analytics
              </p>
              <h2 class="text-xl font-semibold text-base-content">Ownership and value</h2>
            </div>
            <span class="badge badge-outline rounded-full px-3 py-3 text-xs font-medium">
              {copy_ratio(@deck_report.total_owned_quantity, @deck_report.total_required_quantity)}
            </span>
          </summary>

          <div class="px-6 pb-6">
            <div class="space-y-2">
              <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
                Deck analytics
              </p>
              <h2 class="text-2xl font-semibold text-base-content">
                Current-state ownership and value
              </h2>
              <p class="text-sm leading-6 text-base-content/70">
                Coverage, price anchors, mana curve, color identity, and {format_label(@deck.format)} legality all come from the current deck entries, local catalog payloads, and your owned prints.
              </p>
            </div>

            <div
              :if={deck_empty?(@deck_report)}
              id="deck-analytics-empty"
              class="mt-6 rounded-2xl border border-dashed border-base-300 bg-base-50 px-4 py-8 text-center"
            >
              <p class="font-medium text-base-content">Add cards to unlock deck analytics</p>
              <p class="mt-1 text-sm leading-6 text-base-content/65">
                Once the deck has entries, this page will show owned vs. missing copies, display-print value anchors, mana-curve totals, color distribution, and {format_label(
                  @deck.format
                )} legality coverage.
              </p>
            </div>

            <div :if={!deck_empty?(@deck_report)} class="mt-6 space-y-6">
              <div id="deck-analytics-overview" class="grid gap-4 md:grid-cols-2 xl:grid-cols-4">
                <.report_metric
                  title="Owned copies"
                  value={
                    copy_ratio(
                      @deck_report.total_owned_quantity,
                      @deck_report.total_required_quantity
                    )
                  }
                  note="Owned prints are matched by Oracle card across every print you already have."
                />
                <.report_metric
                  title="Missing copies"
                  value={pluralize(@deck_report.total_missing_quantity, "copy", "copies")}
                  note={missing_coverage_note(@deck_report)}
                />
                <.report_metric
                  title="Current deck value"
                  value={
                    report_value_text(
                      @deck_report.current_value_usd,
                      @deck_report.owned_quantity_without_price,
                      @current_locale
                    )
                  }
                  note={current_value_note(@deck_report)}
                />
                <.report_metric
                  title="Missing value"
                  value={
                    report_value_text(
                      @deck_report.missing_value_usd,
                      @deck_report.missing_quantity_without_price,
                      @current_locale
                    )
                  }
                  note={missing_value_note(@deck_report)}
                />
              </div>

              <div class="grid gap-6 xl:grid-cols-3">
                <section
                  id="deck-analytics-curve"
                  class="rounded-2xl border border-base-300 bg-base-50 p-5"
                >
                  <div class="space-y-1">
                    <h3 class="text-lg font-semibold text-base-content">Mana curve</h3>
                    <p class="text-sm text-base-content/65">
                      Quantities are bucketed by Oracle-card mana value.
                    </p>
                  </div>

                  <div class="mt-4 space-y-2">
                    <div
                      :for={bucket <- @deck_report.curve_buckets}
                      class="flex items-center justify-between rounded-xl border border-base-300 bg-base-100 px-3 py-2 text-sm"
                    >
                      <span class="font-medium text-base-content">{bucket.label}</span>
                      <span class="text-base-content/70">
                        {pluralize(bucket.quantity, "copy", "copies")}
                      </span>
                    </div>
                  </div>

                  <p
                    :if={@deck_report.curve_unavailable_quantity > 0}
                    class="mt-4 text-sm text-warning"
                  >
                    {pluralize(@deck_report.curve_unavailable_quantity, "copy", "copies")} have no mana value in the current catalog payload.
                  </p>
                </section>

                <section
                  id="deck-analytics-colors"
                  class="rounded-2xl border border-base-300 bg-base-50 p-5"
                >
                  <div class="space-y-1">
                    <h3 class="text-lg font-semibold text-base-content">Color distribution</h3>
                    <p class="text-sm text-base-content/65">
                      Totals use Oracle-card color identity and count each required copy.
                    </p>
                  </div>

                  <div class="mt-4 space-y-2">
                    <div
                      :for={color <- @deck_report.color_totals}
                      class="flex items-center justify-between rounded-xl border border-base-300 bg-base-100 px-3 py-2 text-sm"
                    >
                      <div class="flex items-center gap-2">
                        <span class="badge badge-outline rounded-full px-2 py-2 text-[0.7rem] font-semibold">
                          {color.symbol}
                        </span>
                        <span class="font-medium text-base-content">{color.label}</span>
                      </div>
                      <span class="text-base-content/70">
                        {pluralize(color.quantity, "copy", "copies")}
                      </span>
                    </div>
                  </div>

                  <p
                    :if={@deck_report.color_unavailable_quantity > 0}
                    class="mt-4 text-sm text-warning"
                  >
                    {pluralize(@deck_report.color_unavailable_quantity, "copy", "copies")} have no usable color identity in the current catalog payload.
                  </p>
                </section>

                <section
                  id="deck-analytics-legality"
                  class="rounded-2xl border border-base-300 bg-base-50 p-5"
                >
                  <div class="space-y-1">
                    <h3 class="text-lg font-semibold text-base-content">
                      {@deck_report.legality.label} legality
                    </h3>
                    <p class="text-sm text-base-content/65">
                      Existing catalog legalities are summarized per required copy.
                    </p>
                  </div>

                  <div class="mt-4 space-y-2">
                    <div
                      :for={row <- @deck_report.legality.statuses}
                      class="flex items-center justify-between rounded-xl border border-base-300 bg-base-100 px-3 py-2 text-sm"
                    >
                      <span class={legality_badge_class(row.status)}>{row.label}</span>
                      <span class="text-base-content/70">
                        {pluralize(row.quantity, "copy", "copies")}
                      </span>
                    </div>
                  </div>
                </section>
              </div>
            </div>
          </div>
        </details>

        <section
          :if={deck_empty?(@deck_report)}
          id="deck-empty-shell"
          class="rounded-3xl border border-dashed border-base-300 bg-base-100 px-6 py-10 text-center shadow-sm"
        >
          <div class="mx-auto max-w-2xl space-y-3">
            <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
              Deck editor
            </p>
            <h2 class="text-2xl font-semibold text-base-content">No cards added yet</h2>
            <p class="text-sm leading-6 text-base-content/70">
              Search the MTG catalog below to start building your mainboard, sideboard, and maybeboard with Oracle-card entries.
            </p>
          </div>
        </section>

        <details
          id="deck-tools"
          class="rounded-3xl border border-base-300 bg-base-100 shadow-sm"
        >
          <summary class="flex cursor-pointer list-none items-center justify-between gap-4 p-6">
            <div>
              <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
                Deck tools
              </p>
              <h2 class="text-xl font-semibold text-base-content">Search and table edit</h2>
            </div>
            <span class="badge badge-outline rounded-full px-3 py-3 text-xs font-medium">
              Tools
            </span>
          </summary>

          <div class="space-y-6 px-6 pb-6">
            <section
              id="deck-entry-editor"
              class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
            >
              <div class="space-y-2">
                <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
                  Deck editor
                </p>
                <h2 class="text-2xl font-semibold text-base-content">Add Oracle-card entries</h2>
                <p class="text-sm leading-6 text-base-content/70">
                  Search the local MTG catalog, choose a section, and keep each deck row scoped to an Oracle concept plus quantity.
                </p>
              </div>

              <.form
                for={%{}}
                as={:search}
                id="deck-entry-search-form"
                phx-change="search_cards"
                phx-submit="add_entry"
                class="mt-6 space-y-4"
              >
                <div class="grid gap-4 lg:grid-cols-[minmax(0,1fr)_12rem_10rem]">
                  <.input
                    id="deck-search-query"
                    name="search[q]"
                    value={@search_params["q"]}
                    type="search"
                    label="Search MTG Oracle cards"
                    placeholder="Lightning Bolt"
                    phx-debounce="300"
                    maxlength="120"
                  />

                  <.input
                    id="deck-search-section"
                    name="search[section]"
                    value={@search_params["section"]}
                    type="select"
                    label="Section"
                    options={@entry_sections}
                    errors={translate_errors(@entry_errors, :section)}
                  />

                  <.input
                    id="deck-search-quantity"
                    name="search[quantity]"
                    value={@search_params["quantity"]}
                    type="number"
                    label="Quantity"
                    min="1"
                    errors={translate_errors(@entry_errors, :quantity)}
                  />
                </div>

                <div class="space-y-2">
                  <p
                    id="deck-entry-search-status"
                    class={[
                      "text-sm leading-6",
                      @search_state == :error && "text-error",
                      @search_state != :error && "text-base-content/70"
                    ]}
                  >
                    {search_status_text(@search_state, @search_results, @search_params["q"])}
                  </p>

                  <p
                    :if={add_entry_oracle_errors(@entry_errors) != []}
                    class="text-sm font-medium text-error"
                  >
                    {Enum.join(add_entry_oracle_errors(@entry_errors), ", ")}
                  </p>
                </div>

                <div :if={@search_results != []} id="deck-search-results" class="space-y-3">
                  <article
                    :for={oracle_card <- @search_results}
                    id={"search-result-#{oracle_card.id}"}
                    class="flex flex-col gap-4 rounded-2xl border border-base-300 bg-base-50 p-4 lg:flex-row lg:items-start lg:justify-between"
                  >
                    <div class="space-y-1">
                      <p class="text-base font-semibold text-base-content">{oracle_card.name}</p>
                      <p :if={oracle_card_type_line(oracle_card)} class="text-sm text-base-content/70">
                        {oracle_card_type_line(oracle_card)}
                      </p>
                      <p
                        :if={search_result_print_line(oracle_card)}
                        class="text-sm text-base-content/55"
                      >
                        {search_result_print_line(oracle_card)}
                      </p>
                    </div>

                    <button
                      type="submit"
                      class="btn btn-primary btn-sm w-full lg:w-auto"
                      name="search[oracle_card_id]"
                      value={oracle_card.id}
                    >
                      Add to {Entry.section_label(@search_params["section"])}
                    </button>

                    <button
                      :if={commander_deck?(@deck)}
                      type="button"
                      class="btn btn-outline btn-sm w-full lg:w-auto"
                      phx-click="set_commander"
                      phx-value-oracle-card-id={oracle_card.id}
                    >
                      Set as commander
                    </button>
                  </article>
                </div>
              </.form>
            </section>

            <div class="space-y-6">
              <section
                :for={section <- Decks.entry_sections()}
                id={"deck-section-#{section}"}
                class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
              >
                <div class="flex items-start justify-between gap-4">
                  <div>
                    <p class="text-xs font-semibold uppercase tracking-[0.22em] text-base-content/45">
                      Section
                    </p>
                    <h2 class="text-xl font-semibold text-base-content">
                      {Entry.section_label(section)}
                    </h2>
                  </div>

                  <span class="badge badge-outline rounded-full px-3 py-3 text-xs font-medium">
                    {section_summary(@deck_report, section)}
                  </span>
                </div>

                <div class="mt-5 space-y-3">
                  <div
                    :if={section_entries(@deck_report, section) == []}
                    class="rounded-2xl border border-dashed border-base-300 bg-base-50 px-4 py-6 text-center"
                  >
                    <p class="font-medium text-base-content">
                      No {section |> Entry.section_label() |> String.downcase()} cards yet
                    </p>
                    <p class="mt-1 text-sm leading-6 text-base-content/65">
                      Search above to add a concept-level Oracle-card entry to this section.
                    </p>
                  </div>

                  <article
                    :for={entry_report <- section_entries(@deck_report, section)}
                    id={"deck-entry-#{entry_report.entry.id}"}
                    class="rounded-2xl border border-base-300 bg-base-50 p-5"
                  >
                    <div class="space-y-4">
                      <div class="flex items-start justify-between gap-4">
                        <div class="space-y-1">
                          <p class="text-base font-semibold text-base-content">
                            {entry_report.entry.oracle_card.name}
                          </p>
                          <p
                            :if={oracle_card_type_line(entry_report.entry.oracle_card)}
                            class="text-sm text-base-content/70"
                          >
                            {oracle_card_type_line(entry_report.entry.oracle_card)}
                          </p>
                        </div>

                        <span class="badge badge-ghost rounded-full text-xs uppercase">
                          {Entry.section_label(entry_report.entry.section)}
                        </span>
                      </div>

                      <p
                        :if={oracle_text_excerpt(entry_report.entry.oracle_card)}
                        class="text-sm leading-6 text-base-content/65"
                      >
                        {oracle_text_excerpt(entry_report.entry.oracle_card)}
                      </p>

                      <div class="rounded-2xl border border-base-300 bg-base-100 p-4">
                        <div class="grid gap-4 md:grid-cols-2 2xl:grid-cols-4">
                          <div class="min-w-0 space-y-1">
                            <p class="text-xs font-semibold uppercase text-base-content/45">
                              Coverage
                            </p>
                            <p class="text-sm font-medium text-base-content">
                              {copy_ratio(entry_report.owned_quantity, entry_report.required_quantity)} owned
                            </p>
                            <p class="text-sm leading-6 text-base-content/65">
                              {pluralize(entry_report.missing_quantity, "copy", "copies")} missing
                            </p>
                          </div>

                          <div class="min-w-0 space-y-1">
                            <p class="text-xs font-semibold uppercase text-base-content/45">
                              Price anchor
                            </p>
                            <p class="text-sm font-medium text-base-content">
                              {entry_price_text(entry_report, @current_locale)}
                            </p>
                            <p class="text-sm leading-6 text-base-content/65">
                              {display_print_label(entry_report)}
                            </p>
                          </div>

                          <div class="min-w-0 space-y-1">
                            <p class="text-xs font-semibold uppercase text-base-content/45">
                              Current value
                            </p>
                            <p class="text-sm font-medium text-base-content">
                              {entry_value_text(entry_report.owned_value_usd, @current_locale)}
                            </p>
                            <p class="text-sm leading-6 text-base-content/65">
                              {entry_current_value_note(entry_report)}
                            </p>
                          </div>

                          <div class="min-w-0 space-y-1">
                            <p class="text-xs font-semibold uppercase text-base-content/45">
                              {format_label(@deck.format)} legality
                            </p>
                            <p>
                              <span class={legality_badge_class(entry_report.format_legality_status)}>
                                {entry_report.format_legality_label}
                              </span>
                            </p>
                            <p class="text-sm leading-6 text-base-content/65">
                              {entry_mana_and_color_text(entry_report)}
                            </p>
                          </div>
                        </div>
                      </div>

                      <.form
                        for={%{}}
                        as={:entry_update}
                        id={"deck-entry-#{entry_report.entry.id}-form"}
                        phx-submit="update_entry"
                        class="flex flex-col gap-3 sm:flex-row sm:items-end"
                      >
                        <input type="hidden" name="entry_update[id]" value={entry_report.entry.id} />

                        <div class="sm:max-w-[10rem] sm:flex-1">
                          <.input
                            id={"deck-entry-#{entry_report.entry.id}-quantity"}
                            name="entry_update[quantity]"
                            value={entry_report.entry.quantity}
                            type="number"
                            label="Quantity"
                            min="0"
                            errors={
                              update_field_errors(
                                @entry_update_errors,
                                entry_report.entry.id,
                                :quantity
                              )
                            }
                          />
                        </div>

                        <div class="flex gap-3">
                          <.button class="w-full sm:w-auto">Save</.button>
                          <.button
                            type="button"
                            class="w-full sm:w-auto btn-error btn-outline"
                            phx-click="remove_entry"
                            phx-value-entry-id={entry_report.entry.id}
                          >
                            Remove
                          </.button>
                        </div>
                      </.form>

                      <p
                        :if={
                          update_field_errors(@entry_update_errors, entry_report.entry.id, :id) != []
                        }
                        class="text-sm font-medium text-error"
                      >
                        {Enum.join(
                          update_field_errors(@entry_update_errors, entry_report.entry.id, :id),
                          ", "
                        )}
                      </p>
                    </div>
                  </article>
                </div>
              </section>
            </div>
          </div>
        </details>
      </div>
    </Layouts.app>
    """
  end

  attr :import_text, :string, required: true
  attr :import_mode, :string, required: true
  attr :uploads, :map, required: true
  attr :import_upload_errors, :list, required: true
  attr :import_preview, :any, default: nil

  defp deck_import_panel(assigns) do
    ~H"""
    <details
      id="deck-import-panel"
      class="rounded-3xl border border-base-300 bg-base-100 shadow-sm"
      open={@import_preview != nil}
    >
      <summary class="flex cursor-pointer list-none flex-col items-start gap-4 p-5 sm:flex-row sm:items-center sm:justify-between md:p-6">
        <div class="min-w-0">
          <p class="text-xs font-semibold uppercase tracking-[0.24em] text-base-content/45">
            Builder tools
          </p>
          <h2 class="text-xl font-semibold text-base-content">Import and bulk edit</h2>
        </div>
        <span class="badge badge-outline max-w-full whitespace-nowrap rounded-full px-3 py-3 text-xs font-medium">
          ManaBox, Moxfield, Archidekt
        </span>
      </summary>

      <div class="space-y-5 px-5 pb-5 md:px-6 md:pb-6">
        <div class="grid gap-5 xl:grid-cols-[minmax(0,1fr)_20rem]">
          <.form
            for={%{}}
            as={:deck_import}
            id="deck-import-paste-form"
            phx-submit="import_deck_text"
            class="space-y-4"
          >
            <.input
              id="deck-import-text"
              name="deck_import[text]"
              value={@import_text}
              type="textarea"
              label="Deck list"
              placeholder="// COMMANDER\n1 Kilo, Apogee Mind (EOC) 3 *F*\n\n1 Sol Ring (EOC) 57"
            />

            <div class="grid gap-4 md:grid-cols-[minmax(0,1fr)_auto] md:items-end">
              <.input
                id="deck-import-mode"
                name="deck_import[mode]"
                value={@import_mode}
                type="select"
                label="Save mode"
                options={import_mode_options()}
              />

              <.button type="submit" class="btn btn-primary w-full md:w-auto">
                <.icon name="hero-document-text" /> Import pasted list
              </.button>
            </div>
          </.form>

          <.form
            for={%{}}
            as={:deck_import_upload}
            id="deck-import-upload-form"
            phx-change="validate_import_upload"
            phx-submit="import_deck_file"
            class="space-y-4 rounded-2xl border border-base-300 bg-base-50 p-4"
          >
            <.input
              id="deck-import-upload-mode"
              name="deck_import_upload[mode]"
              value={@import_mode}
              type="select"
              label="Save mode"
              options={import_mode_options()}
            />

            <.live_file_input upload={@uploads.deck_import_file} class="file-input w-full" />

            <div
              :if={@import_upload_errors != []}
              id="deck-import-upload-errors"
              class="space-y-2"
            >
              <p :for={message <- @import_upload_errors} class="text-sm font-medium text-error">
                {message}
              </p>
            </div>

            <.button type="submit" class="btn btn-primary w-full">
              <.icon name="hero-arrow-up-tray" /> Import file
            </.button>
          </.form>
        </div>

        <div :if={@import_preview} id="deck-import-preview" class="space-y-4">
          <div class={[
            "rounded-2xl border px-4 py-4",
            @import_preview.complete? && "border-success/40 bg-success/10",
            !@import_preview.complete? && "border-error/40 bg-error/10"
          ]}>
            <div class="flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
              <div>
                <p class="text-sm font-semibold text-base-content">
                  {import_preview_title(@import_preview)}
                </p>
                <p class="mt-1 text-sm leading-6 text-base-content/70">
                  {import_mutation_summary_text(@import_preview)}
                </p>
                <p :if={@import_preview.complete?} class="mt-1 text-sm leading-6 text-base-content/60">
                  Nothing has been saved yet. Review the pending changes, then save them to update this deck.
                </p>
              </div>

              <.button
                type="button"
                class="btn btn-primary w-full lg:w-auto"
                disabled={!@import_preview.complete?}
                phx-click="save_import"
              >
                <.icon name="hero-check" /> Save changes
              </.button>
            </div>
          </div>

          <div
            :if={@import_preview.issues != []}
            id="deck-import-preview-issues"
            class="space-y-2"
          >
            <article :for={issue <- @import_preview.issues} class={import_issue_class(issue)}>
              <p class="text-sm font-semibold text-base-content">
                {import_issue_label(issue)}
              </p>
              <p class="mt-1 text-sm leading-6 text-base-content/70">{issue.message}</p>
            </article>
          </div>

          <div :if={@import_preview.rows != []} id="deck-import-preview-rows" class="space-y-2">
            <article
              :for={row <- @import_preview.rows}
              id={"deck-import-preview-row-#{row.line_number}"}
              class="flex flex-col gap-2 rounded-2xl border border-base-300 bg-base-50 px-4 py-3 text-sm md:flex-row md:items-center md:justify-between"
            >
              <div>
                <p class="font-medium text-base-content">{row.quantity} {row.name}</p>
                <p class="text-base-content/60">
                  {Entry.section_label(row.section)} · {import_row_status_label(row)}
                </p>
              </div>
              <span class={import_row_badge_class(row)}>
                {String.capitalize(to_string(row.status))}
              </span>
            </article>
          </div>
        </div>
      </div>
    </details>
    """
  end

  attr :deck, :map, required: true
  attr :deck_report, :any, required: true
  attr :deck_view_mode, :string, required: true
  attr :deck_group_mode, :string, required: true
  attr :card_context_menu, :map, default: nil
  attr :current_locale, :atom, required: true

  defp deck_canvas(assigns) do
    ~H"""
    <section
      id="deck-canvas"
      phx-hook="DeckCanvas"
      class="relative rounded-3xl border border-base-300 bg-base-100 p-5 shadow-sm md:p-6"
    >
      <div class="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
        <div class="space-y-2">
          <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
            Deck canvas
          </p>
          <h2 class="text-2xl font-semibold text-base-content">Cards</h2>
          <p class="max-w-3xl text-sm leading-6 text-base-content/70">
            Visual deck workspace. Hover or focus a card to bring it forward; right-click a card for actions.
          </p>
        </div>

        <div class="flex flex-wrap items-center gap-3">
          <form id="deck-canvas-group-form" phx-change="set_deck_group_mode">
            <label class="flex items-center gap-2 whitespace-nowrap text-xs font-semibold uppercase tracking-[0.16em] text-base-content/50">
              Group by
              <select
                id="deck-group-mode"
                name="group_mode"
                class="select select-bordered select-sm min-w-36 normal-case tracking-normal"
                autocomplete="off"
              >
                <option
                  :for={{label, mode} <- deck_group_mode_options()}
                  value={mode}
                  selected={@deck_group_mode == mode}
                >
                  {label}
                </option>
              </select>
            </label>
          </form>

          <div class="join">
            <button
              type="button"
              class={deck_view_button_class(@deck_view_mode, "stacks")}
              phx-click="set_deck_view_mode"
              phx-value-mode="stacks"
            >
              <.icon name="hero-square-3-stack-3d" /> Stacks
            </button>
            <button
              type="button"
              class={deck_view_button_class(@deck_view_mode, "grid")}
              phx-click="set_deck_view_mode"
              phx-value-mode="grid"
            >
              <.icon name="hero-squares-2x2" /> Grid
            </button>
            <button
              type="button"
              class={deck_view_button_class(@deck_view_mode, "list")}
              phx-click="set_deck_view_mode"
              phx-value-mode="list"
            >
              <.icon name="hero-bars-3" /> List
            </button>
          </div>
        </div>
      </div>

      <div class="mt-5 grid gap-3 sm:grid-cols-3">
        <div
          :for={section <- Decks.entry_sections()}
          class="rounded-2xl border border-base-300 bg-base-50 px-4 py-3"
        >
          <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/45">
            {Entry.section_label(section)}
          </p>
          <p class="mt-1 text-lg font-semibold text-base-content">
            {section_summary(@deck_report, section)}
          </p>
        </div>
      </div>

      <div
        :if={deck_canvas_empty?(@deck_report, @deck)}
        id="deck-canvas-empty"
        class="mt-6 flex min-h-[28rem] items-center justify-center rounded-3xl border border-dashed border-base-300 bg-base-50 p-8 text-center"
      >
        <div class="max-w-xl space-y-3">
          <h3 class="text-xl font-semibold text-base-content">No cards on the canvas</h3>
          <p class="text-sm leading-6 text-base-content/70">
            Use deck tools below to import a list or search the local catalog.
          </p>
        </div>
      </div>

      <div :if={deck_canvas_stack_board?(@deck_report, @deck, @deck_view_mode)} class="mt-6">
        <div
          id="deck-stack-board"
          class="rounded-3xl border border-base-300 bg-base-200/30"
        >
          <div class="deck-stack-board">
            <.deck_commander_slot :if={commander_deck?(@deck)} deck={@deck} />

            <section
              :for={group <- deck_stack_groups(@deck_report, @deck, @deck_group_mode)}
              id={"deck-stack-group-#{group.id}"}
              class="deck-stack-column"
            >
              <header class="space-y-1 border-b border-base-300 px-2 pb-3">
                <div class="flex items-start justify-between gap-3">
                  <div class="min-w-0">
                    <h3 class="truncate text-sm font-semibold text-base-content">
                      {group.label}
                    </h3>
                    <p class="text-xs text-base-content/60">
                      Qty: {group.copy_count}
                    </p>
                  </div>
                  <span class="text-xs text-base-content/50">
                    {stack_group_price_text(group, @current_locale)}
                  </span>
                </div>
              </header>

              <div
                class="deck-stack-column-stage"
                style={"height: #{stack_column_height(group.entries)}px;"}
              >
                <button
                  :for={{entry_report, index} <- Enum.with_index(group.entries)}
                  type="button"
                  id={"deck-card-#{entry_report.entry.id}"}
                  data-deck-entry-id={entry_report.entry.id}
                  class={[
                    "deck-stack-card absolute left-2 right-2 rounded-xl text-left outline-none",
                    card_context_entry?(@card_context_menu, entry_report) && "deck-card-active"
                  ]}
                  style={
                    "top: #{stack_card_top(index)}px; z-index: #{index + 1}; --deck-card-tilt: 0deg; --deck-card-y: 0px;"
                  }
                  aria-label={"#{entry_report.entry.oracle_card.name} card actions"}
                >
                  <span class="block overflow-hidden rounded-xl border border-base-300 bg-base-100 shadow-xl">
                    <span class="relative block aspect-[488/680] bg-base-200">
                      <img
                        :if={card_image_uri(entry_report)}
                        src={card_image_uri(entry_report)}
                        alt={entry_report.entry.oracle_card.name}
                        class="h-full w-full object-cover"
                        loading="lazy"
                      />
                      <span
                        :if={!card_image_uri(entry_report)}
                        class="flex h-full w-full items-center justify-center p-4 text-center text-sm font-semibold text-base-content/70"
                      >
                        {entry_report.entry.oracle_card.name}
                      </span>
                      <span class="absolute right-2 top-2 rounded-full bg-base-100/95 px-2 py-1 text-xs font-semibold text-base-content shadow">
                        x{entry_report.required_quantity}
                      </span>
                    </span>
                  </span>
                  <span class="sr-only">
                    {entry_report.entry.oracle_card.name}
                  </span>
                </button>
              </div>
            </section>
          </div>
        </div>
      </div>

      <div
        :if={!deck_empty?(@deck_report) && @deck_view_mode == "grid"}
        id="deck-canvas-grid"
        class="mt-6 grid gap-4 sm:grid-cols-2 md:grid-cols-3 lg:grid-cols-4 xl:grid-cols-5"
      >
        <button
          :for={entry_report <- @deck_report.entries}
          type="button"
          data-deck-entry-id={entry_report.entry.id}
          class={[
            "group rounded-2xl border border-base-300 bg-base-50 p-3 text-left outline-none transition hover:-translate-y-1 hover:border-primary/50 hover:shadow-xl focus-visible:-translate-y-1 focus-visible:border-primary/50 focus-visible:shadow-xl",
            card_context_entry?(@card_context_menu, entry_report) && "border-primary/70 shadow-xl"
          ]}
        >
          <div class="overflow-hidden rounded-xl border border-base-300 bg-base-100">
            <div class="relative aspect-[488/680] bg-base-200">
              <img
                :if={card_image_uri(entry_report)}
                src={card_image_uri(entry_report)}
                alt={entry_report.entry.oracle_card.name}
                class="h-full w-full object-cover"
                loading="lazy"
              />
              <div
                :if={!card_image_uri(entry_report)}
                class="flex h-full w-full items-center justify-center p-4 text-center text-sm font-semibold text-base-content/70"
              >
                {entry_report.entry.oracle_card.name}
              </div>
              <span class="absolute right-2 top-2 rounded-full bg-base-100/95 px-2 py-1 text-xs font-semibold text-base-content shadow">
                x{entry_report.required_quantity}
              </span>
            </div>
          </div>
          <p class="deck-card-title mt-3 text-sm font-semibold leading-5 text-base-content">
            {entry_report.entry.oracle_card.name}
          </p>
          <p class="mt-1 text-xs text-base-content/60">
            {Entry.section_label(entry_report.entry.section)} · {entry_mana_and_color_text(
              entry_report
            )}
          </p>
        </button>
      </div>

      <div
        :if={!deck_empty?(@deck_report) && @deck_view_mode == "list"}
        id="deck-canvas-list"
        class="mt-6 overflow-hidden rounded-2xl border border-base-300"
      >
        <button
          :for={entry_report <- @deck_report.entries}
          type="button"
          data-deck-entry-id={entry_report.entry.id}
          class={[
            "grid w-full gap-3 border-b border-base-300 bg-base-50 px-4 py-3 text-left last:border-b-0 hover:bg-base-100 focus-visible:bg-base-100 md:grid-cols-[4rem_minmax(0,1fr)_8rem_12rem]",
            card_context_entry?(@card_context_menu, entry_report) && "bg-base-100"
          ]}
        >
          <span class="text-sm font-semibold text-base-content">
            x{entry_report.required_quantity}
          </span>
          <span class="min-w-0">
            <span class="block truncate text-sm font-semibold text-base-content">
              {entry_report.entry.oracle_card.name}
            </span>
            <span class="block truncate text-xs text-base-content/60">
              {oracle_card_type_line(entry_report.entry.oracle_card)}
            </span>
          </span>
          <span class="text-sm text-base-content/70">
            {Entry.section_label(entry_report.entry.section)}
          </span>
          <span class="text-sm text-base-content/70">
            {entry_price_text(entry_report, @current_locale)}
          </span>
        </button>
      </div>

      <.deck_card_context_menu
        deck={@deck}
        deck_report={@deck_report}
        card_context_menu={@card_context_menu}
      />
    </section>
    """
  end

  attr :deck, :map, required: true

  defp deck_commander_slot(assigns) do
    ~H"""
    <section id="deck-commander-slot" class="deck-stack-column deck-commander-column">
      <header class="space-y-1 border-b border-primary/30 px-2 pb-3">
        <div class="flex items-start justify-between gap-3">
          <div class="min-w-0">
            <h3 class="truncate text-sm font-semibold text-base-content">Commander</h3>
            <p class="text-xs text-base-content/60">
              {pluralize(length(@deck.commanders || []), "card", "cards")}
            </p>
          </div>
          <span class="rounded-full bg-primary/15 px-2 py-1 text-xs font-semibold text-primary">
            Command zone
          </span>
        </div>
      </header>

      <div
        :if={@deck.commanders == []}
        class="flex min-h-[18rem] items-center justify-center rounded-2xl border border-dashed border-primary/40 bg-primary/5 p-4 text-center"
      >
        <div class="space-y-2">
          <p class="text-sm font-semibold text-base-content">No commander selected</p>
          <p class="text-xs leading-5 text-base-content/65">
            Right-click a card or use search below to set the commander.
          </p>
        </div>
      </div>

      <div
        :if={@deck.commanders != []}
        class="deck-stack-column-stage"
        style={"height: #{commander_slot_height(@deck.commanders)}px;"}
      >
        <article
          :for={{commander, index} <- Enum.with_index(@deck.commanders || [])}
          id={"deck-commander-card-#{commander.id}"}
          class="deck-stack-card absolute left-2 right-2 rounded-xl text-left outline-none"
          style={
            "top: #{stack_card_top(index)}px; z-index: #{index + 1}; --deck-card-tilt: 0deg; --deck-card-y: 0px;"
          }
        >
          <div class="block overflow-hidden rounded-xl border border-primary/40 bg-base-100 shadow-xl">
            <div class="relative aspect-[488/680] bg-base-200">
              <img
                :if={commander_card_image_uri(commander)}
                src={commander_card_image_uri(commander)}
                alt={commander.oracle_card.name}
                class="h-full w-full object-cover"
                loading="lazy"
              />
              <div
                :if={!commander_card_image_uri(commander)}
                class="flex h-full w-full items-center justify-center p-4 text-center text-sm font-semibold text-base-content/70"
              >
                {commander.oracle_card.name}
              </div>
            </div>
            <div class="space-y-2 border-t border-base-300 p-3">
              <p class="deck-card-title text-sm font-semibold leading-5 text-base-content">
                {commander.oracle_card.name}
              </p>
              <button
                type="button"
                class="btn btn-outline btn-error btn-xs w-full"
                phx-click="remove_commander"
                phx-value-commander-id={commander.id}
              >
                Remove commander
              </button>
            </div>
          </div>
        </article>
      </div>
    </section>
    """
  end

  attr :deck, :map, required: true
  attr :deck_report, :any, required: true
  attr :card_context_menu, :map, default: nil

  defp deck_card_context_menu(%{card_context_menu: nil} = assigns), do: ~H""

  defp deck_card_context_menu(assigns) do
    assigns =
      assign(
        assigns,
        :entry_report,
        entry_report_by_id(assigns.deck_report, assigns.card_context_menu.entry_id)
      )

    ~H"""
    <div
      :if={@entry_report}
      id="deck-card-context-menu"
      class="fixed z-[1000] w-60 rounded-2xl border border-base-300 bg-base-100 p-2 text-sm shadow-2xl"
      style={"left: #{@card_context_menu.x}px; top: #{@card_context_menu.y}px;"}
      phx-click-away="close_card_context_menu"
    >
      <div class="border-b border-base-300 px-3 py-2">
        <p class="truncate font-semibold text-base-content">
          {@entry_report.entry.oracle_card.name}
        </p>
        <p class="text-xs text-base-content/60">
          {Entry.section_label(@entry_report.entry.section)} · x{@entry_report.required_quantity}
        </p>
      </div>

      <button
        :if={commander_deck?(@deck)}
        type="button"
        class="flex w-full items-center gap-2 rounded-xl px-3 py-2 text-left hover:bg-base-200"
        phx-click="set_commander_from_entry"
        phx-value-entry-id={@entry_report.entry.id}
      >
        <.icon name="hero-star" /> Set as commander
      </button>
      <button
        type="button"
        class="flex w-full items-center gap-2 rounded-xl px-3 py-2 text-left hover:bg-base-200"
        phx-click="increment_entry"
        phx-value-entry-id={@entry_report.entry.id}
      >
        <.icon name="hero-plus" /> Add one copy
      </button>
      <button
        type="button"
        class="flex w-full items-center gap-2 rounded-xl px-3 py-2 text-left hover:bg-base-200"
        phx-click="decrement_entry"
        phx-value-entry-id={@entry_report.entry.id}
      >
        <.icon name="hero-minus" /> Remove one copy
      </button>
      <button
        type="button"
        class="flex w-full items-center gap-2 rounded-xl px-3 py-2 text-left text-error hover:bg-error/10"
        phx-click="remove_entry"
        phx-value-entry-id={@entry_report.entry.id}
      >
        <.icon name="hero-trash" /> Remove card
      </button>
    </div>
    """
  end

  attr :title, :string, required: true
  attr :value, :string, required: true
  attr :note, :string, required: true

  defp report_metric(assigns) do
    ~H"""
    <article class="rounded-2xl border border-base-300 bg-base-50 p-4">
      <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">{@title}</p>
      <p class="mt-2 text-2xl font-semibold text-base-content">{@value}</p>
      <p class="mt-2 text-sm leading-6 text-base-content/65">{@note}</p>
    </article>
    """
  end

  @impl true
  def mount(%{"id" => id}, _session, socket) do
    {:ok,
     socket
     |> assign(:page_title, "Deck")
     |> assign(:entry_sections, Decks.entry_section_options())
     |> assign(:search_params, default_search_params())
     |> assign(:search_results, [])
     |> assign(:search_state, :idle)
     |> assign(:entry_errors, [])
     |> assign(:entry_update_errors, %{})
     |> assign(:deck_view_mode, "stacks")
     |> assign(:deck_group_mode, "role")
     |> assign(:card_context_menu, nil)
     |> assign(:import_text, "")
     |> assign(:import_mode, "merge_add")
     |> assign(:import_preview, nil)
     |> assign(:import_upload_errors, [])
     |> assign(:playtest_opponent_candidates, [])
     |> assign(:playtest_selected_opponent_ids, [])
     |> assign(:playtest_readiness, nil)
     |> assign(:playtest_selection_error, nil)
     |> assign(:playtest_session_state, nil)
     |> assign(:playtest_session_view, nil)
     |> allow_upload(:deck_import_file,
       accept: :any,
       max_entries: 1,
       max_file_size: DeckImport.max_upload_bytes()
     )
     |> assign_deck(id)}
  end

  @impl true
  def handle_event("set_deck_view_mode", %{"mode" => mode}, socket) do
    {:noreply,
     socket
     |> assign(:deck_view_mode, normalize_deck_view_mode(mode))
     |> assign(:card_context_menu, nil)}
  end

  @impl true
  def handle_event("set_deck_group_mode", %{"group_mode" => mode}, socket) do
    {:noreply,
     socket
     |> assign(:deck_group_mode, normalize_deck_group_mode(mode))
     |> assign(:card_context_menu, nil)}
  end

  @impl true
  def handle_event("open_card_context_menu", params, socket) do
    entry_id = params["entry_id"] || params["entry-id"]

    if entry_report_by_id(socket.assigns.deck_report, entry_id) do
      {:noreply,
       assign(socket, :card_context_menu, %{
         entry_id: entry_id,
         x: normalize_screen_coordinate(params["x"]),
         y: normalize_screen_coordinate(params["y"])
       })}
    else
      {:noreply, assign(socket, :card_context_menu, nil)}
    end
  end

  @impl true
  def handle_event("close_card_context_menu", _params, socket) do
    {:noreply, assign(socket, :card_context_menu, nil)}
  end

  @impl true
  def handle_event("toggle_playtest_opponent", params, socket) do
    deck_id = params["deck_id"] || params["deck-id"]

    {selected_opponent_ids, selection_error} =
      update_playtest_opponent_selection(socket.assigns.playtest_selected_opponent_ids, deck_id)

    {:noreply,
     socket
     |> assign(:playtest_selected_opponent_ids, selected_opponent_ids)
     |> assign(:playtest_selection_error, selection_error)
     |> assign(:playtest_session_state, nil)
     |> assign(:playtest_session_view, nil)
     |> assign_playtester_panel(socket.assigns.deck)}
  end

  @impl true
  def handle_event("start_playtest", params, socket) do
    with {:ok, request} <-
           Decks.build_playtest_request(
             socket.assigns.current_scope,
             socket.assigns.deck.id,
             socket.assigns.playtest_selected_opponent_ids,
             playtest_request_options(params)
           ),
         {:ok, state} <- Decks.start_playtest_session(socket.assigns.current_scope, request) do
      {:noreply,
       socket
       |> assign_playtest_session_state(state)
       |> assign(:playtest_selection_error, nil)
       |> assign_playtester_panel(socket.assigns.deck)
       |> put_flash(:info, "Playtest session started.")}
    else
      {:error, {:playtest_not_ready, %PlaytestReadiness{} = readiness}} ->
        {:noreply,
         socket
         |> assign(:playtest_readiness, readiness)
         |> assign(:playtest_session_state, nil)
         |> assign(:playtest_session_view, nil)
         |> put_flash(:error, "Resolve playtester readiness blockers before starting.")}

      {:error, reason} ->
        {:noreply,
         socket
         |> assign(:playtest_session_state, nil)
         |> assign(:playtest_session_view, nil)
         |> assign(:playtest_selection_error, playtest_request_error_message(reason))
         |> assign_playtester_panel(socket.assigns.deck)}
    end
  end

  @impl true
  def handle_event(
        "apply_playtest_action",
        %{"action-id" => action_id} = params,
        %{assigns: %{playtest_session_state: %SessionState{} = state}} = socket
      ) do
    expected_state_hash = socket.assigns.playtest_session_view.table.state_hash

    with {:ok, action} <- fetch_playtest_browser_action(socket, action_id),
         {:ok, input_args} <- playtest_browser_action_input_args(action, params),
         :ok <- ensure_playtest_action_browser_input_satisfied(action, input_args),
         {:ok, deck_fingerprints} <-
           Decks.current_playtest_deck_fingerprints(
             socket.assigns.current_scope,
             state.session.request
           ),
         {:ok, %SessionState{} = state} <-
           SessionState.apply_human_action(
             state,
             "p1",
             action_id,
             expected_state_hash,
             input_args,
             deck_fingerprints: deck_fingerprints
           ),
         {:ok, %SessionState{} = state, _advance_result} <-
           SessionState.advance_ai_until_human_choice(state) do
      {:noreply,
       socket
       |> assign_playtest_session_state(state)
       |> put_flash(:info, "Playtest action applied.")}
    else
      {:error, {:stale_selected_decks, _stale_deck_ids}, %SessionState{}} ->
        {:noreply, stale_playtest_session_response(socket)}

      {:error, {:deck_not_found, _deck_id}} ->
        {:noreply, stale_playtest_session_response(socket)}

      {:error, {:unsupported_playtest_format, _deck_id, _format}} ->
        {:noreply, stale_playtest_session_response(socket)}

      {:error, reason} ->
        {:noreply, put_flash(socket, :error, playtest_action_error_message(reason))}
    end
  end

  def handle_event("apply_playtest_action", _params, socket) do
    {:noreply, put_flash(socket, :error, "Start a playtest before taking actions.")}
  end

  @impl true
  def handle_event("search_cards", %{"search" => search_params}, socket) do
    {:noreply,
     socket
     |> assign(:entry_errors, [])
     |> assign_search(normalize_search_params(search_params))}
  end

  @impl true
  def handle_event("add_entry", %{"search" => search_params}, socket) do
    normalized_search_params = normalize_search_params(search_params)
    entry_attrs = entry_attrs(search_params, normalized_search_params)

    case Decks.add_or_update_entry(socket.assigns.current_scope, socket.assigns.deck, entry_attrs) do
      {:ok, _entry} ->
        {:noreply,
         socket
         |> assign(:entry_errors, [])
         |> assign_search(reset_search_params(normalized_search_params["section"]))
         |> clear_update_errors()
         |> refresh_deck_after_mutation()
         |> put_flash(:info, "Deck entry saved.")}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply,
         socket
         |> assign(:entry_errors, changeset.errors)
         |> assign_search(normalized_search_params)}

      {:error, :not_found} ->
        {:noreply, missing_deck_redirect(socket)}
    end
  end

  @impl true
  def handle_event("import_deck_text", %{"deck_import" => params}, socket) do
    text = params["text"] || ""
    mode = params["mode"] || "merge_add"

    {:noreply, preview_import(socket, text, mode)}
  end

  @impl true
  def handle_event("validate_import_upload", _params, socket) do
    {:noreply, assign(socket, :import_upload_errors, current_import_upload_errors(socket))}
  end

  @impl true
  def handle_event("import_deck_file", %{"deck_import_upload" => params}, socket) do
    mode = params["mode"] || "merge_add"

    case consume_import_upload(socket) do
      {:ok, socket, text} ->
        {:noreply, preview_import(socket, text, mode)}

      {:error, socket, messages} ->
        {:noreply,
         socket
         |> assign(:import_mode, mode)
         |> assign(:import_preview, nil)
         |> assign(:import_upload_errors, messages)}
    end
  end

  @impl true
  def handle_event("save_import", _params, %{assigns: %{import_preview: nil}} = socket) do
    {:noreply, put_flash(socket, :error, "Import a deck list before saving changes.")}
  end

  @impl true
  def handle_event("save_import", _params, socket) do
    case Decks.apply_import(
           socket.assigns.current_scope,
           socket.assigns.deck,
           socket.assigns.import_preview
         ) do
      {:ok, _result} ->
        {:noreply,
         socket
         |> assign(:import_preview, nil)
         |> assign(:import_upload_errors, [])
         |> refresh_deck_after_mutation()
         |> put_flash(:info, "Deck import saved.")}

      {:error, :stale_preview} ->
        {:noreply,
         socket
         |> assign(:import_preview, nil)
         |> put_flash(
           :error,
           "Deck changed after import. Import the deck list again before saving."
         )}

      {:error, :incomplete_preview} ->
        {:noreply, put_flash(socket, :error, "Resolve import issues before saving.")}

      {:error, :preview_mode_mismatch} ->
        {:noreply, put_flash(socket, :error, "Import the selected save mode again.")}

      {:error, :not_found} ->
        {:noreply, missing_deck_redirect(socket)}
    end
  end

  @impl true
  def handle_event("update_entry", %{"entry_update" => params}, socket) do
    entry_id = params["id"]
    quantity = params["quantity"]

    case Decks.update_entry_quantity(
           socket.assigns.current_scope,
           socket.assigns.deck,
           entry_id,
           quantity
         ) do
      {:ok, _entry} ->
        {:noreply,
         socket
         |> clear_update_error(entry_id)
         |> refresh_deck_after_mutation()
         |> put_flash(:info, update_success_message(quantity))}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply,
         assign(
           socket,
           :entry_update_errors,
           Map.put(socket.assigns.entry_update_errors, to_string(entry_id), changeset.errors)
         )}

      {:error, :not_found} ->
        {:noreply, missing_deck_redirect(socket)}
    end
  end

  @impl true
  def handle_event("remove_entry", params, socket) do
    entry_id = params["entry-id"] || params["entry_id"]

    case Decks.remove_entry(socket.assigns.current_scope, socket.assigns.deck, entry_id) do
      {:ok, _entry} ->
        {:noreply,
         socket
         |> assign(:card_context_menu, nil)
         |> clear_update_error(entry_id)
         |> refresh_deck_after_mutation()
         |> put_flash(:info, "Deck entry removed.")}

      {:error, :not_found} ->
        {:noreply, missing_deck_redirect(socket)}
    end
  end

  @impl true
  def handle_event("increment_entry", %{"entry-id" => entry_id}, socket) do
    update_entry_from_canvas(socket, entry_id, &(&1 + 1), "Added one copy.")
  end

  def handle_event("increment_entry", %{"entry_id" => entry_id}, socket) do
    update_entry_from_canvas(socket, entry_id, &(&1 + 1), "Added one copy.")
  end

  @impl true
  def handle_event("decrement_entry", %{"entry-id" => entry_id}, socket) do
    update_entry_from_canvas(socket, entry_id, &max(&1 - 1, 0), "Removed one copy.")
  end

  def handle_event("decrement_entry", %{"entry_id" => entry_id}, socket) do
    update_entry_from_canvas(socket, entry_id, &max(&1 - 1, 0), "Removed one copy.")
  end

  @impl true
  def handle_event("set_commander_from_entry", %{"entry-id" => entry_id}, socket) do
    case entry_report_by_id(socket.assigns.deck_report, entry_id) do
      nil ->
        {:noreply, assign(socket, :card_context_menu, nil)}

      entry_report ->
        case Decks.add_commander(socket.assigns.current_scope, socket.assigns.deck, %{
               "oracle_card_id" => entry_report.entry.oracle_card_id,
               "catalog_print_id" => entry_report.entry.catalog_print_id
             }) do
          {:ok, _commander} ->
            {:noreply,
             socket
             |> assign(:entry_errors, [])
             |> assign(:card_context_menu, nil)
             |> assign_search(reset_search_params(socket.assigns.search_params["section"]))
             |> clear_update_errors()
             |> refresh_deck_after_mutation()
             |> put_flash(:info, "Commander saved.")}

          {:error, %Ecto.Changeset{} = changeset} ->
            {:noreply,
             socket
             |> assign(:entry_errors, changeset.errors)
             |> assign(:card_context_menu, nil)
             |> put_flash(:error, "Commander could not be saved.")}

          {:error, :not_found} ->
            {:noreply, missing_deck_redirect(socket)}
        end
    end
  end

  def handle_event("set_commander_from_entry", %{"entry_id" => entry_id}, socket) do
    handle_event("set_commander_from_entry", %{"entry-id" => entry_id}, socket)
  end

  @impl true
  def handle_event("set_commander", %{"oracle-card-id" => oracle_card_id}, socket) do
    case Decks.add_commander(socket.assigns.current_scope, socket.assigns.deck, %{
           "oracle_card_id" => oracle_card_id
         }) do
      {:ok, _commander} ->
        {:noreply,
         socket
         |> assign(:entry_errors, [])
         |> assign_search(reset_search_params(socket.assigns.search_params["section"]))
         |> clear_update_errors()
         |> refresh_deck_after_mutation()
         |> put_flash(:info, "Commander saved.")}

      {:error, %Ecto.Changeset{} = changeset} ->
        {:noreply,
         socket
         |> assign(:entry_errors, changeset.errors)
         |> put_flash(:error, "Commander could not be saved.")}

      {:error, :not_found} ->
        {:noreply, missing_deck_redirect(socket)}
    end
  end

  @impl true
  def handle_event("remove_commander", %{"commander-id" => commander_id}, socket) do
    case Decks.remove_commander(socket.assigns.current_scope, socket.assigns.deck, commander_id) do
      {:ok, _commander} ->
        {:noreply,
         socket
         |> refresh_deck_after_mutation()
         |> put_flash(:info, "Commander removed.")}

      {:error, :not_found} ->
        {:noreply, missing_deck_redirect(socket)}
    end
  end

  defp update_entry_from_canvas(socket, entry_id, quantity_fun, success_message)
       when is_function(quantity_fun, 1) do
    case entry_report_by_id(socket.assigns.deck_report, entry_id) do
      nil ->
        {:noreply, assign(socket, :card_context_menu, nil)}

      entry_report ->
        quantity = quantity_fun.(entry_report.entry.quantity)

        case Decks.update_entry_quantity(
               socket.assigns.current_scope,
               socket.assigns.deck,
               entry_id,
               quantity
             ) do
          {:ok, _entry} ->
            {:noreply,
             socket
             |> assign(:card_context_menu, nil)
             |> clear_update_error(entry_id)
             |> refresh_deck_after_mutation()
             |> put_flash(:info, success_message)}

          {:error, %Ecto.Changeset{} = changeset} ->
            {:noreply,
             socket
             |> assign(:card_context_menu, nil)
             |> assign(
               :entry_update_errors,
               Map.put(socket.assigns.entry_update_errors, to_string(entry_id), changeset.errors)
             )}

          {:error, :not_found} ->
            {:noreply, missing_deck_redirect(socket)}
        end
    end
  end

  defp refresh_deck_after_mutation(socket) do
    socket
    |> assign(:playtest_session_state, nil)
    |> assign(:playtest_session_view, nil)
    |> assign_deck(socket.assigns.deck.id)
  end

  defp assign_deck(socket, id) do
    case Decks.fetch_deck_report(socket.assigns.current_scope, id) do
      {:ok, %Report{} = deck_report} ->
        socket
        |> assign(:deck, deck_report.deck)
        |> assign(:deck_report, deck_report)
        |> assign(:page_title, deck_report.deck.name)
        |> assign(:playtest_session_state, nil)
        |> assign(:playtest_session_view, nil)
        |> assign_playtester_panel(deck_report.deck)

      {:error, :not_found} ->
        missing_deck_redirect(socket)
    end
  end

  defp assign_playtester_panel(socket, %{format: :commander} = deck) do
    candidates = Decks.list_playtest_opponent_candidates(socket.assigns.current_scope, deck.id)
    selected_opponent_ids = prune_selected_playtest_opponents(socket, candidates)

    {readiness, selection_error} =
      playtest_readiness_for_selection(socket, deck, selected_opponent_ids)

    socket
    |> assign(:playtest_opponent_candidates, candidates)
    |> assign(:playtest_selected_opponent_ids, selected_opponent_ids)
    |> assign(:playtest_readiness, readiness)
    |> assign(:playtest_selection_error, selection_error)
  end

  defp assign_playtester_panel(socket, _deck) do
    socket
    |> assign(:playtest_opponent_candidates, [])
    |> assign(:playtest_selected_opponent_ids, [])
    |> assign(:playtest_readiness, nil)
    |> assign(:playtest_selection_error, nil)
    |> assign(:playtest_session_state, nil)
    |> assign(:playtest_session_view, nil)
  end

  defp assign_playtest_session_state(socket, %SessionState{} = state) do
    socket
    |> assign(:playtest_session_state, state)
    |> assign(:playtest_session_view, SessionState.player_view(state, "p1"))
  end

  defp clear_playtest_session(socket) do
    socket
    |> assign(:playtest_session_state, nil)
    |> assign(:playtest_session_view, nil)
  end

  defp stale_playtest_session_response(socket) do
    socket
    |> clear_playtest_session()
    |> put_flash(:error, playtest_action_error_message(:stale_playtest_session))
  end

  defp fetch_playtest_browser_action(socket, action_id) do
    case Enum.find(
           socket.assigns.playtest_session_view.legal_actions,
           &(playtest_action_value(&1, :id) == action_id)
         ) do
      nil -> {:error, :unknown_action}
      action -> {:ok, action}
    end
  end

  defp ensure_playtest_action_browser_input_satisfied(action, input_args) do
    if playtest_action_requires_browser_input?(action) and input_args == %{},
      do: {:error, :action_requires_input},
      else: :ok
  end

  defp playtest_browser_action_input_args(action, params) do
    case playtest_browser_action_input(action) do
      {:target_object, input} ->
        playtest_target_object_input_args(input, params)

      {:target_player, input} ->
        playtest_target_player_input_args(input, params)

      :scry_bottom ->
        playtest_scry_bottom_input_args(params)

      :pay_life ->
        playtest_pay_life_input_args(params)

      {:x_value, input} ->
        playtest_x_value_input_args(input, params)

      nil ->
        playtest_no_browser_input_args(params)
    end
  end

  defp playtest_browser_action_input(action) do
    cond do
      input = playtest_target_object_input(action) -> {:target_object, input}
      input = playtest_target_player_input(action) -> {:target_player, input}
      playtest_scry_bottom_input(action) -> :scry_bottom
      playtest_pay_life_input(action) -> :pay_life
      input = playtest_x_value_input(action) -> {:x_value, input}
      true -> nil
    end
  end

  defp playtest_no_browser_input_args(params) do
    if playtest_browser_params?(params) do
      {:error, :unexpected_action_args}
    else
      {:ok, %{}}
    end
  end

  defp playtest_browser_params?(params) do
    Enum.any?(
      ["scry-bottom", "target-player-id", "target-object-id", "pay-life", "x-value"],
      fn key -> Map.has_key?(params, key) end
    )
  end

  defp playtest_target_player_input_args(input, params) do
    cond do
      Map.has_key?(params, "scry-bottom") or Map.has_key?(params, "pay-life") or
        Map.has_key?(params, "target-object-id") or Map.has_key?(params, "x-value") ->
        {:error, :unexpected_action_args}

      Map.has_key?(params, "target-player-id") ->
        params
        |> Map.fetch!("target-player-id")
        |> validate_playtest_target_player_arg(playtest_target_player_option_ids(input))

      true ->
        {:error, :target_player_required}
    end
  end

  defp validate_playtest_target_player_arg(target_player_id, target_player_ids)
       when is_binary(target_player_id) do
    if target_player_id in target_player_ids do
      {:ok, %{target_player_id: target_player_id}}
    else
      {:error, :invalid_target_player}
    end
  end

  defp validate_playtest_target_player_arg(_target_player_id, _target_player_ids) do
    {:error, :invalid_target_player}
  end

  defp playtest_target_object_input_args(input, params) do
    cond do
      Map.has_key?(params, "scry-bottom") or Map.has_key?(params, "pay-life") or
        Map.has_key?(params, "target-player-id") or Map.has_key?(params, "x-value") ->
        {:error, :unexpected_action_args}

      Map.has_key?(params, "target-object-id") ->
        params
        |> Map.fetch!("target-object-id")
        |> validate_playtest_target_object_arg(playtest_target_object_option_ids(input))

      true ->
        {:error, :target_object_required}
    end
  end

  defp validate_playtest_target_object_arg(target_object_id, target_object_ids)
       when is_binary(target_object_id) do
    if target_object_id in target_object_ids do
      {:ok, %{target_object_id: target_object_id}}
    else
      {:error, :invalid_target_object}
    end
  end

  defp validate_playtest_target_object_arg(_target_object_id, _target_object_ids) do
    {:error, :invalid_target_object}
  end

  defp playtest_scry_bottom_input_args(params) do
    if Map.has_key?(params, "target-player-id") or Map.has_key?(params, "target-object-id") or
         Map.has_key?(params, "pay-life") or Map.has_key?(params, "x-value") do
      {:error, :unexpected_action_args}
    else
      case Map.fetch(params, "scry-bottom") do
        {:ok, "true"} -> {:ok, %{scry_bottom: true}}
        {:ok, "false"} -> {:ok, %{scry_bottom: false}}
        :error -> {:ok, %{}}
        {:ok, _value} -> {:error, :invalid_scry_choice}
      end
    end
  end

  defp playtest_pay_life_input_args(params) do
    if Map.has_key?(params, "target-player-id") or Map.has_key?(params, "target-object-id") or
         Map.has_key?(params, "scry-bottom") or Map.has_key?(params, "x-value") do
      {:error, :unexpected_action_args}
    else
      case Map.fetch(params, "pay-life") do
        {:ok, "true"} -> {:ok, %{pay_life: true}}
        {:ok, "false"} -> {:ok, %{pay_life: false}}
        :error -> {:ok, %{}}
        {:ok, _value} -> {:error, :invalid_pay_life_choice}
      end
    end
  end

  defp playtest_x_value_input_args(input, params) do
    cond do
      Map.has_key?(params, "target-player-id") or Map.has_key?(params, "target-object-id") or
        Map.has_key?(params, "scry-bottom") or Map.has_key?(params, "pay-life") ->
        {:error, :unexpected_action_args}

      Map.has_key?(params, "x-value") ->
        params
        |> Map.fetch!("x-value")
        |> validate_playtest_x_value_arg(playtest_x_value_options(input))

      true ->
        {:error, :x_value_required}
    end
  end

  defp validate_playtest_x_value_arg(x_value, legal_values) when is_binary(x_value) do
    case Integer.parse(x_value) do
      {integer, ""} ->
        if integer in legal_values do
          {:ok, %{x_value: integer}}
        else
          {:error, :invalid_x_value}
        end

      _invalid ->
        {:error, :invalid_x_value}
    end
  end

  defp validate_playtest_x_value_arg(_x_value, _legal_values), do: {:error, :invalid_x_value}

  defp playtest_target_player_input(action) do
    if playtest_action_value(action, :type) in [:pass_priority, "pass_priority"],
      do: find_playtest_target_player_input(playtest_action_value(action, :inputs))
  end

  defp find_playtest_target_player_input(inputs) when is_list(inputs),
    do: Enum.find(inputs, &playtest_target_player_input?/1)

  defp find_playtest_target_player_input(_inputs), do: nil

  defp playtest_target_player_input?(input) do
    playtest_action_value(input, :key) in [:target_player_id, "target_player_id"] and
      playtest_action_input_required?(input)
  end

  defp playtest_target_player_option_ids(input) do
    input
    |> playtest_action_value(:options)
    |> case do
      options when is_list(options) ->
        options
        |> Enum.map(&(playtest_action_value(&1, :id) || playtest_action_value(&1, :value)))
        |> Enum.filter(&is_binary/1)

      _options ->
        []
    end
  end

  defp playtest_target_object_input(action) do
    if playtest_action_value(action, :type) in [:activate_ability, "activate_ability"],
      do: find_playtest_target_object_input(playtest_action_value(action, :inputs))
  end

  defp find_playtest_target_object_input(inputs) when is_list(inputs),
    do: Enum.find(inputs, &playtest_target_object_input?/1)

  defp find_playtest_target_object_input(_inputs), do: nil

  defp playtest_target_object_input?(input) do
    playtest_action_value(input, :key) in [:target_object_id, "target_object_id"] and
      playtest_action_input_required?(input)
  end

  defp playtest_target_object_option_ids(input) do
    input
    |> playtest_action_value(:options)
    |> case do
      options when is_list(options) ->
        options
        |> Enum.map(&(playtest_action_value(&1, :id) || playtest_action_value(&1, :value)))
        |> Enum.filter(&is_binary/1)

      _options ->
        []
    end
  end

  defp playtest_scry_bottom_input(action) do
    if playtest_action_value(action, :type) in [:pass_priority, "pass_priority"],
      do: find_playtest_scry_bottom_input(playtest_action_value(action, :inputs))
  end

  defp find_playtest_scry_bottom_input(inputs) when is_list(inputs),
    do: Enum.find(inputs, &playtest_scry_bottom_input?/1)

  defp find_playtest_scry_bottom_input(_inputs), do: nil

  defp playtest_scry_bottom_input?(input) do
    playtest_action_value(input, :key) in [:scry_bottom, "scry_bottom"] and
      !playtest_action_input_required?(input)
  end

  defp playtest_pay_life_input(action) do
    if playtest_action_value(action, :type) in [:play_land, "play_land"],
      do: find_playtest_pay_life_input(playtest_action_value(action, :inputs))
  end

  defp find_playtest_pay_life_input(inputs) when is_list(inputs),
    do: Enum.find(inputs, &playtest_pay_life_input?/1)

  defp find_playtest_pay_life_input(_inputs), do: nil

  defp playtest_pay_life_input?(input) do
    playtest_action_value(input, :key) in [:pay_life, "pay_life"] and
      !playtest_action_input_required?(input)
  end

  defp playtest_x_value_input(action) do
    if playtest_action_value(action, :type) in [:cast_spell, "cast_spell"],
      do: find_playtest_x_value_input(playtest_action_value(action, :inputs))
  end

  defp find_playtest_x_value_input(inputs) when is_list(inputs),
    do: Enum.find(inputs, &playtest_x_value_input?/1)

  defp find_playtest_x_value_input(_inputs), do: nil

  defp playtest_x_value_input?(input) do
    playtest_action_value(input, :key) in [:x_value, "x_value"] and
      playtest_action_input_required?(input)
  end

  defp playtest_x_value_options(input) do
    input
    |> playtest_action_value(:options)
    |> case do
      options when is_list(options) ->
        options
        |> Enum.map(&(playtest_action_value(&1, :value) || &1))
        |> Enum.filter(&(is_integer(&1) and &1 >= 0))

      _options ->
        []
    end
  end

  defp playtest_action_requires_browser_input?(action) do
    case playtest_action_value(action, :inputs) do
      inputs when is_list(inputs) and inputs != [] ->
        Enum.any?(inputs, &playtest_action_input_required?/1)

      _inputs ->
        playtest_action_value(action, :input_keys) not in [nil, []]
    end
  end

  defp playtest_action_input_required?(input) when is_map(input) do
    case Map.fetch(input, :required?) do
      {:ok, required?} -> required? != false
      :error -> Map.get(input, "required?") != false
    end
  end

  defp playtest_action_input_required?(_input), do: true

  defp playtest_action_value(map, key) when is_map(map) do
    case Map.fetch(map, key) do
      {:ok, value} -> value
      :error -> Map.get(map, to_string(key))
    end
  end

  defp prune_selected_playtest_opponents(socket, candidates) do
    candidate_ids = candidates |> Enum.map(& &1.id) |> MapSet.new()

    socket.assigns.playtest_selected_opponent_ids
    |> Enum.filter(&MapSet.member?(candidate_ids, &1))
    |> Enum.take(3)
  end

  defp playtest_readiness_for_selection(_socket, _deck, selected_opponent_ids)
       when length(selected_opponent_ids) != 3 do
    {nil, nil}
  end

  defp playtest_readiness_for_selection(socket, deck, selected_opponent_ids) do
    with {:ok, request} <-
           Decks.build_playtest_request(
             socket.assigns.current_scope,
             deck.id,
             selected_opponent_ids
           ),
         {:ok, %PlaytestReadiness{} = readiness} <-
           Decks.validate_playtest_readiness(socket.assigns.current_scope, request) do
      {readiness, nil}
    else
      {:error, reason} -> {nil, playtest_request_error_message(reason)}
    end
  end

  defp update_playtest_opponent_selection(selected_opponent_ids, deck_id)
       when is_binary(deck_id) do
    cond do
      deck_id in selected_opponent_ids ->
        {Enum.reject(selected_opponent_ids, &(&1 == deck_id)), nil}

      length(selected_opponent_ids) < 3 ->
        {selected_opponent_ids ++ [deck_id], nil}

      true ->
        {selected_opponent_ids, "Remove an opponent before choosing another deck."}
    end
  end

  defp update_playtest_opponent_selection(selected_opponent_ids, _deck_id),
    do: {selected_opponent_ids, "Choose a valid opponent deck."}

  defp playtest_request_options(%{"seed" => seed}) when is_binary(seed) do
    case String.trim(seed) do
      "" -> []
      seed -> [seed: seed]
    end
  end

  defp playtest_request_options(_params), do: []

  defp playtest_request_error_message(:invalid_opponent_count),
    do: "Choose exactly three opponent decks."

  defp playtest_request_error_message(:duplicate_opponent_deck),
    do: "Choose three different opponent decks."

  defp playtest_request_error_message(:human_deck_selected_as_opponent),
    do: "The active deck cannot also be an opponent."

  defp playtest_request_error_message({:deck_not_found, _deck_id}),
    do: "One selected opponent deck is no longer available."

  defp playtest_request_error_message({:deck_not_commander, _deck_id}),
    do: "Every selected deck must use the Commander format."

  defp playtest_request_error_message(:not_found), do: "One selected deck is no longer available."
  defp playtest_request_error_message(_reason), do: "The selected table cannot be checked."

  defp playtest_action_error_message(:stale_playtest_session),
    do: "This playtest is stale. Restart it before taking more actions."

  defp playtest_action_error_message(:not_human_seat),
    do: "Only the human seat can be controlled here."

  defp playtest_action_error_message(:action_requires_input),
    do: "That action needs an additional choice before it can be applied."

  defp playtest_action_error_message(:unknown_action),
    do: "That action is no longer legal."

  defp playtest_action_error_message(:unexpected_action_args),
    do: "That action rejected an unexpected input."

  defp playtest_action_error_message(:target_player_required),
    do: "Choose a target player before applying that action."

  defp playtest_action_error_message(:invalid_target_player),
    do: "Choose one of the legal target players for that action."

  defp playtest_action_error_message(:target_object_required),
    do: "Choose a target permanent before applying that action."

  defp playtest_action_error_message(:invalid_target_object),
    do: "Choose one of the legal target permanents for that action."

  defp playtest_action_error_message(:invalid_pay_life_choice),
    do: "Choose whether to pay life for that action."

  defp playtest_action_error_message(:x_value_required),
    do: "Choose an X value before applying that action."

  defp playtest_action_error_message(:invalid_x_value),
    do: "Choose one of the legal X values for that action."

  defp playtest_action_error_message({:unexpected_input, _key}),
    do: "That action rejected an unexpected input."

  defp playtest_action_error_message({:missing_input, _key}),
    do: "That action needs an additional choice before it can be applied."

  defp playtest_action_error_message({:ai_advance_failed, _player_id, _reason}),
    do: "An AI opponent could not finish its automatic action."

  defp playtest_action_error_message(_reason), do: "The playtest action could not be applied."

  defp assign_search(socket, search_params) do
    {search_state, search_results} = search_catalog(search_params["q"])

    socket
    |> assign(:search_params, search_params)
    |> assign(:search_state, search_state)
    |> assign(:search_results, search_results)
  end

  defp search_catalog(query) do
    case normalize_optional_value(query) do
      nil ->
        {:idle, []}

      normalized_query ->
        try do
          case Catalog.search_mtg_oracle_cards(%{"q" => normalized_query}) do
            {:ok, %{entries: []}} -> {:empty, []}
            {:ok, %{entries: entries}} -> {:ready, entries}
            {:error, _reason} -> {:error, []}
          end
        rescue
          _error -> {:error, []}
        end
    end
  end

  defp preview_import(socket, text, mode) do
    case Decks.preview_import(socket.assigns.current_scope, socket.assigns.deck, %{
           text: text,
           mode: mode
         }) do
      {:ok, preview} ->
        socket
        |> assign(:import_text, text)
        |> assign(:import_mode, Atom.to_string(preview.mode))
        |> assign(:import_preview, preview)
        |> assign(:import_upload_errors, [])

      {:error, :not_found} ->
        missing_deck_redirect(socket)
    end
  end

  defp consume_import_upload(socket) do
    case current_import_upload_errors(socket) do
      [] ->
        socket
        |> consume_import_upload_entries()
        |> uploaded_import_text(socket)

      messages ->
        {:error, socket, messages}
    end
  end

  defp consume_import_upload_entries(socket) do
    consume_uploaded_entries(socket, :deck_import_file, fn %{path: path}, entry ->
      if supported_import_upload_name?(entry.client_name) do
        {:ok, File.read(path)}
      else
        {:ok, {:error, :unsupported_upload_extension}}
      end
    end)
  end

  defp uploaded_import_text([{:ok, text}], socket), do: {:ok, socket, text}

  defp uploaded_import_text([{:error, :unsupported_upload_extension}], socket) do
    {:error, socket, [import_upload_error_message(:unsupported_upload_extension)]}
  end

  defp uploaded_import_text([{:error, reason}], socket),
    do: {:error, socket, ["Could not read deck import file: #{inspect(reason)}."]}

  defp uploaded_import_text([], socket),
    do: {:error, socket, ["Choose a .txt, .dec, .deck, or .list deck-list file."]}

  defp current_import_upload_errors(socket) do
    upload = socket.assigns.uploads.deck_import_file

    entry_errors =
      upload.entries
      |> Enum.flat_map(fn entry ->
        upload_errors(upload, entry)
        |> Enum.map(&import_upload_error_message/1)
      end)

    upload_errors(upload)
    |> Enum.map(&import_upload_error_message/1)
    |> Kernel.++(entry_errors)
    |> Enum.uniq()
  end

  defp import_upload_error_message(:not_accepted),
    do: "Upload a .txt, .dec, .deck, or .list deck-list file."

  defp import_upload_error_message(:too_large),
    do: "Deck import files must be 128 KB or smaller."

  defp import_upload_error_message(:too_many_files), do: "Upload one deck-list file at a time."

  defp import_upload_error_message(:unsupported_upload_extension),
    do: "Upload a .txt, .dec, .deck, or .list deck-list file."

  defp import_upload_error_message(error), do: "Upload failed: #{inspect(error)}."

  defp supported_import_upload_name?(name) when is_binary(name) do
    name
    |> Path.extname()
    |> String.downcase()
    |> then(&(&1 in DeckImport.supported_upload_extensions()))
  end

  defp supported_import_upload_name?(_name), do: false

  defp import_mode_options do
    [
      {"Add to existing quantities", "merge_add"},
      {"Replace imported sections", "replace_touched_sections"},
      {"Replace entire deck", "replace_all"}
    ]
  end

  defp import_preview_title(%DeckImport.Preview{complete?: true}), do: "Pending import ready"
  defp import_preview_title(%DeckImport.Preview{}), do: "Import needs attention"

  defp import_mutation_summary_text(%DeckImport.Preview{mutation_summary: summary}) do
    [
      import_summary_piece(summary.entries_to_insert, "entry to add", "entries to add"),
      import_summary_piece(summary.entries_to_update, "entry to update", "entries to update"),
      import_summary_piece(summary.entries_to_delete, "entry to delete", "entries to delete"),
      import_summary_piece(summary.commanders_to_insert, "commander to add", "commanders to add"),
      import_summary_piece(
        summary.commanders_to_delete,
        "commander to delete",
        "commanders to delete"
      )
    ]
    |> Enum.reject(&is_nil/1)
    |> case do
      [] -> "No deck mutations are ready."
      pieces -> Enum.join(pieces, " · ")
    end
  end

  defp import_summary_piece(0, _singular, _plural), do: nil
  defp import_summary_piece(1, singular, _plural), do: "1 #{singular}"
  defp import_summary_piece(count, _singular, plural), do: "#{count} #{plural}"

  defp import_issue_class(%DeckImport.Issue{severity: :warning}),
    do: "rounded-2xl border border-warning/40 bg-warning/10 px-4 py-3"

  defp import_issue_class(%DeckImport.Issue{}),
    do: "rounded-2xl border border-error/40 bg-error/10 px-4 py-3"

  defp import_issue_label(%DeckImport.Issue{line_number: line_number, severity: severity})
       when is_integer(line_number) do
    "#{severity |> to_string() |> String.capitalize()} on line #{line_number}"
  end

  defp import_issue_label(%DeckImport.Issue{severity: severity}) do
    severity |> to_string() |> String.capitalize()
  end

  defp import_row_status_label(%DeckImport.ResolvedLine{
         status: :resolved,
         oracle_card: oracle_card
       })
       when not is_nil(oracle_card),
       do: "Matched #{oracle_card.name}"

  defp import_row_status_label(%DeckImport.ResolvedLine{message: message})
       when is_binary(message),
       do: message

  defp import_row_status_label(%DeckImport.ResolvedLine{}), do: "Pending"

  defp import_row_badge_class(%DeckImport.ResolvedLine{status: :resolved}),
    do: "badge badge-success rounded-full px-3 py-3 text-xs font-medium"

  defp import_row_badge_class(%DeckImport.ResolvedLine{status: :ambiguous}),
    do: "badge badge-warning rounded-full px-3 py-3 text-xs font-medium"

  defp import_row_badge_class(%DeckImport.ResolvedLine{}),
    do: "badge badge-error rounded-full px-3 py-3 text-xs font-medium"

  defp normalize_deck_view_mode(mode) when mode in ~w(stacks grid list), do: mode
  defp normalize_deck_view_mode(_mode), do: "stacks"

  defp normalize_deck_group_mode(mode)
       when mode in ~w(role type mana_value color_identity section),
       do: mode

  defp normalize_deck_group_mode(_mode), do: "role"

  defp deck_group_mode_options do
    [
      {"Role", "role"},
      {"Card type", "type"},
      {"Mana value", "mana_value"},
      {"Color identity", "color_identity"},
      {"Section", "section"}
    ]
  end

  defp normalize_screen_coordinate(value) when is_integer(value), do: value
  defp normalize_screen_coordinate(value) when is_float(value), do: round(value)

  defp normalize_screen_coordinate(value) when is_binary(value) do
    case Float.parse(value) do
      {coordinate, _rest} -> round(coordinate)
      :error -> 12
    end
  end

  defp normalize_screen_coordinate(_value), do: 12

  defp deck_view_button_class(current_mode, mode) do
    [
      "btn btn-sm join-item",
      current_mode == mode && "btn-primary",
      current_mode != mode && "btn-outline"
    ]
  end

  defp deck_stack_groups(%Report{} = deck_report, deck, group_mode) do
    group_mode = normalize_deck_group_mode(group_mode)
    commander_oracle_ids = commander_oracle_ids(deck)

    deck_report.entries
    |> Enum.group_by(&stack_group(group_mode, &1, commander_oracle_ids))
    |> Enum.map(fn {{group_id, label, order}, entries} ->
      sorted_entries = Enum.sort_by(entries, &stack_entry_sort_key/1)

      %{
        id: stack_group_dom_id(group_mode, group_id),
        label: label,
        order: order,
        entries: sorted_entries,
        card_count: length(entries),
        copy_count: Enum.reduce(entries, 0, &(&1.required_quantity + &2))
      }
    end)
    |> Enum.sort_by(fn group -> {group.order, String.downcase(group.label)} end)
  end

  defp commander_oracle_ids(%{commanders: commanders}) when is_list(commanders) do
    commanders
    |> Enum.map(& &1.oracle_card_id)
    |> MapSet.new()
  end

  defp commander_oracle_ids(_deck), do: MapSet.new()

  defp stack_group("section", entry_report, _commander_oracle_ids) do
    section = entry_report.entry.section
    {section, Entry.section_label(section), stack_section_order(section)}
  end

  defp stack_group("type", entry_report, _commander_oracle_ids) do
    stack_type_group(entry_report)
  end

  defp stack_group("mana_value", %{mana_value: nil}, _commander_oracle_ids),
    do: {"unavailable", "Mana value unavailable", 99}

  defp stack_group("mana_value", %{mana_value: mana_value}, _commander_oracle_ids)
       when mana_value >= 6,
       do: {"6-plus", "Mana value 6+", 6}

  defp stack_group("mana_value", %{mana_value: mana_value}, _commander_oracle_ids),
    do: {Integer.to_string(mana_value), "Mana value #{mana_value}", mana_value}

  defp stack_group("color_identity", %{color_identity: []}, _commander_oracle_ids),
    do: {"unavailable", "Color unavailable", 99}

  defp stack_group("color_identity", %{color_identity: ["C"]}, _commander_oracle_ids),
    do: {"colorless", "Colorless", 0}

  defp stack_group("color_identity", %{color_identity: colors}, _commander_oracle_ids) do
    label = Enum.join(colors, "/")
    {String.downcase(label), label, color_identity_order(colors)}
  end

  defp stack_group("role", entry_report, commander_oracle_ids) do
    stack_role_group(entry_report, commander_oracle_ids)
  end

  defp stack_group(_mode, entry_report, commander_oracle_ids) do
    stack_group("role", entry_report, commander_oracle_ids)
  end

  defp stack_role_group(entry_report, commander_oracle_ids) do
    context = stack_group_context(entry_report, commander_oracle_ids)

    role_group_specs()
    |> Enum.find(&role_group_match?(&1, context))
    |> group_spec_tuple()
  end

  defp stack_type_group(entry_report) do
    context = stack_group_context(entry_report, MapSet.new())

    type_group_specs()
    |> Enum.find(&type_group_match?(&1, context))
    |> group_spec_tuple()
  end

  defp stack_group_context(entry_report, commander_oracle_ids) do
    %{
      entry_report: entry_report,
      commander_oracle_ids: commander_oracle_ids,
      type_line: entry_report.entry.oracle_card |> oracle_card_type_line() |> normalize_text(),
      oracle_text: entry_report.entry.oracle_card |> oracle_text_excerpt() |> normalize_text()
    }
  end

  defp role_group_specs do
    [
      {"commander", "Commander", 0, :commander},
      {"land", "Land", 900, {:type, "land"}},
      {"tutor", "Tutor", 20, {:text, "search your library"}},
      {"ramp", "Ramp", 30, :ramp},
      {"proliferate", "Proliferate", 40, {:text, "proliferate"}},
      {"clones", "Clones", 50, :clone},
      {"protection", "Protection", 60, :protection},
      {"recursion", "Recursion", 70, :recursion},
      {"tokens", "Tokens", 80, :token},
      {"removal", "Removal", 90, :removal},
      {"draw", "Draw", 100, {:text, "draw"}},
      {"counters", "Counters", 110, :counters},
      {"finisher", "Finisher", 120, :finisher},
      {"creature", "Creature", 130, {:type, "creature"}},
      {"artifact", "Artifact", 140, {:type, "artifact"}},
      {"other", "Other", 999, :always}
    ]
  end

  defp type_group_specs do
    [
      {"land", "Land", 900, {:type, "land"}},
      {"creature", "Creature", 10, {:type, "creature"}},
      {"planeswalker", "Planeswalker", 20, {:type, "planeswalker"}},
      {"instant", "Instant", 30, {:type, "instant"}},
      {"sorcery", "Sorcery", 40, {:type, "sorcery"}},
      {"artifact", "Artifact", 50, {:type, "artifact"}},
      {"enchantment", "Enchantment", 60, {:type, "enchantment"}},
      {"battle", "Battle", 70, {:type, "battle"}},
      {"other", "Other", 999, :always}
    ]
  end

  defp role_group_match?({_id, _label, _order, :commander}, context) do
    MapSet.member?(
      context.commander_oracle_ids,
      context.entry_report.entry.oracle_card_id
    )
  end

  defp role_group_match?({_id, _label, _order, {:type, pattern}}, context),
    do: text_contains?(context.type_line, pattern)

  defp role_group_match?({_id, _label, _order, {:text, pattern}}, context),
    do: text_contains?(context.oracle_text, pattern)

  defp role_group_match?({_id, _label, _order, :ramp}, context),
    do: ramp_text?(context.oracle_text)

  defp role_group_match?({_id, _label, _order, :clone}, context),
    do: clone_text?(context.oracle_text)

  defp role_group_match?({_id, _label, _order, :protection}, context),
    do: protection_text?(context.oracle_text)

  defp role_group_match?({_id, _label, _order, :recursion}, context),
    do: recursion_text?(context.oracle_text)

  defp role_group_match?({_id, _label, _order, :token}, context),
    do: token_text?(context.oracle_text)

  defp role_group_match?({_id, _label, _order, :removal}, context),
    do: removal_text?(context.oracle_text)

  defp role_group_match?({_id, _label, _order, :counters}, context),
    do: counters_text?(context.oracle_text)

  defp role_group_match?({_id, _label, _order, :finisher}, context),
    do: finisher_text?(context.entry_report, context.oracle_text, context.type_line)

  defp role_group_match?({_id, _label, _order, :always}, _context), do: true

  defp type_group_match?({_id, _label, _order, {:type, pattern}}, context),
    do: text_contains?(context.type_line, pattern)

  defp type_group_match?({_id, _label, _order, :always}, _context), do: true

  defp group_spec_tuple({id, label, order, _matcher}), do: {id, label, order}

  defp stack_section_order(:mainboard), do: 0
  defp stack_section_order(:sideboard), do: 10
  defp stack_section_order(:maybeboard), do: 20
  defp stack_section_order(_section), do: 999

  defp color_identity_order(colors) do
    order = %{"W" => 1, "U" => 2, "B" => 3, "R" => 4, "G" => 5, "C" => 0}

    Enum.reduce(colors, 0, fn color, acc ->
      acc * 10 + Map.get(order, color, 9)
    end)
  end

  defp stack_entry_sort_key(entry_report) do
    {
      entry_report.mana_value || 99,
      String.downcase(entry_report.entry.oracle_card.name || ""),
      entry_report.entry.id
    }
  end

  defp stack_group_dom_id(mode, group_id) do
    group_id =
      group_id
      |> to_string()
      |> String.downcase()
      |> String.replace(~r/[^a-z0-9]+/, "-")
      |> String.trim("-")

    "#{mode}-#{group_id}"
  end

  defp stack_group_price_text(%{entries: entries}, locale) do
    entries
    |> Enum.reduce_while(D.new("0"), fn
      %{unit_price_usd: %D{} = price, required_quantity: quantity}, total ->
        {:cont, D.add(total, D.mult(price, D.new(quantity)))}

      _entry_report, _total ->
        {:halt, nil}
    end)
    |> case do
      %D{} = value -> "Price: #{Localization.format_currency(value, :usd, locale)}"
      nil -> "Price: n/a"
    end
  end

  defp stack_card_top(index), do: index * @stack_card_vertical_step

  defp stack_column_height(entries) do
    @stack_card_visual_height + max(length(entries) - 1, 0) * @stack_card_vertical_step + 16
  end

  defp commander_slot_height(commanders) do
    @stack_card_visual_height + 56 +
      max(length(commanders || []) - 1, 0) * @stack_card_vertical_step
  end

  defp normalize_text(value) when is_binary(value), do: String.downcase(value)
  defp normalize_text(_value), do: ""

  defp text_contains?(text, pattern), do: String.contains?(text, pattern)

  defp ramp_text?(oracle_text) do
    text_contains?(oracle_text, "add ") or
      (text_contains?(oracle_text, "cost") and text_contains?(oracle_text, "less to cast"))
  end

  defp clone_text?(oracle_text),
    do: text_contains?(oracle_text, "copy of") or text_contains?(oracle_text, "becomes a copy")

  defp protection_text?(oracle_text) do
    Enum.any?(["hexproof", "indestructible", "phase out", "protection from"], fn pattern ->
      text_contains?(oracle_text, pattern)
    end)
  end

  defp recursion_text?(oracle_text) do
    text_contains?(oracle_text, "from your graveyard") or
      text_contains?(oracle_text, "from a graveyard")
  end

  defp token_text?(oracle_text),
    do: text_contains?(oracle_text, "token") or text_contains?(oracle_text, "incubate")

  defp removal_text?(oracle_text) do
    Enum.any?(
      ["destroy", "exile target", "counter target", "deals", "damage to"],
      fn pattern -> text_contains?(oracle_text, pattern) end
    )
  end

  defp counters_text?(oracle_text),
    do: text_contains?(oracle_text, "counter")

  defp finisher_text?(entry_report, oracle_text, type_line) do
    text_contains?(oracle_text, "you win the game") or
      (text_contains?(type_line, "creature") and (entry_report.mana_value || 0) >= 6)
  end

  defp card_context_entry?(%{entry_id: entry_id}, entry_report),
    do: entry_report.entry.id == entry_id

  defp card_context_entry?(_context_menu, _entry_report), do: false

  defp entry_report_by_id(%Report{} = deck_report, entry_id) when is_binary(entry_id) do
    Enum.find(deck_report.entries, &(to_string(&1.entry.id) == entry_id))
  end

  defp entry_report_by_id(%Report{}, _entry_id), do: nil

  defp card_image_uri(%{display_print: nil, entry: %{oracle_card: oracle_card}}) do
    CardPresentation.image_uri(oracle_card)
  end

  defp card_image_uri(%{display_print: display_print}) do
    CardPresentation.image_uri(display_print)
  end

  defp commander_card_image_uri(%{catalog_print: catalog_print}) when not is_nil(catalog_print) do
    CardPresentation.image_uri(catalog_print)
  end

  defp commander_card_image_uri(%{oracle_card: oracle_card}) do
    CardPresentation.image_uri(oracle_card)
  end

  defp section_entries(%Report{} = deck_report, section) do
    deck_report.entries
    |> Enum.filter(&(&1.entry.section == section))
    |> Enum.sort_by(fn entry_report ->
      {String.downcase(entry_report.entry.oracle_card.name || ""), entry_report.entry.id}
    end)
  end

  defp section_summary(%Report{} = deck_report, section) do
    entries = section_entries(deck_report, section)
    card_count = length(entries)
    copy_count = Enum.reduce(entries, 0, &(&1.entry.quantity + &2))

    "#{pluralize(card_count, "card", "cards")} • #{pluralize(copy_count, "copy", "copies")}"
  end

  defp report_value_text(_value, unavailable_quantity, _locale) when unavailable_quantity > 0,
    do: "Unavailable"

  defp report_value_text(%D{} = value, _unavailable_quantity, locale),
    do: Localization.format_currency(value, :usd, locale)

  defp current_value_note(%Report{} = deck_report) do
    if deck_report.owned_quantity_without_price > 0 do
      "#{pluralize(deck_report.owned_quantity_without_price, "owned copy", "owned copies")} are missing a USD price anchor."
    else
      "Uses current display-print USD anchors only."
    end
  end

  defp missing_value_note(%Report{} = deck_report) do
    cond do
      deck_report.total_missing_quantity == 0 ->
        "Collection ownership already covers every required copy."

      deck_report.missing_quantity_without_price > 0 ->
        "#{pluralize(deck_report.missing_quantity_without_price, "missing copy", "missing copies")} have no USD price anchor yet."

      true ->
        "Shows the current gap between required and owned copies."
    end
  end

  defp missing_coverage_note(%Report{} = deck_report) do
    if deck_report.total_missing_quantity == 0 do
      "All required copies are covered by owned prints of the same Oracle cards."
    else
      "Missing copies stay explicit even when the catalog lacks price data."
    end
  end

  defp entry_price_text(%{unit_price_usd: %D{} = value}, locale),
    do: Localization.format_currency(value, :usd, locale)

  defp entry_price_text(_entry_report, _locale), do: "Unavailable"

  defp entry_value_text(%D{} = value, locale),
    do: Localization.format_currency(value, :usd, locale)

  defp entry_value_text(_value, _locale), do: "Unavailable"

  defp display_print_label(%{
         display_print: %{set_name: set_name, set_code: set_code, price_usd: %D{}}
       })
       when is_binary(set_name) and is_binary(set_code) do
    "Display print #{set_name} • #{String.upcase(set_code)}"
  end

  defp display_print_label(%{display_print: %{set_name: set_name, set_code: set_code}})
       when is_binary(set_name) and is_binary(set_code) do
    "Display print #{set_name} • #{String.upcase(set_code)} • USD anchor unavailable"
  end

  defp display_print_label(%{display_print: %{set_code: set_code}}) when is_binary(set_code) do
    "Display print #{String.upcase(set_code)} • USD anchor unavailable"
  end

  defp display_print_label(_entry_report), do: "Display print unavailable"

  defp entry_current_value_note(%{missing_quantity: 0}), do: "No missing copies."

  defp entry_current_value_note(%{missing_quantity: missing_quantity}) do
    "#{pluralize(missing_quantity, "copy", "copies")} still missing."
  end

  defp entry_mana_and_color_text(%{mana_value: mana_value, color_identity: colors}) do
    [mana_value_text(mana_value), color_identity_text(colors)]
    |> Enum.reject(&is_nil/1)
    |> Enum.join(" • ")
  end

  defp mana_value_text(nil), do: "Mana value unavailable"
  defp mana_value_text(mana_value), do: "Mana value #{mana_value}"

  defp color_identity_text([]), do: "Color identity unavailable"
  defp color_identity_text(colors), do: "Color identity #{Enum.join(colors, "/")}"

  defp copy_ratio(left, right), do: "#{left} / #{right}"

  defp legality_badge_class("legal"),
    do: "badge badge-success rounded-full px-3 py-3 text-xs font-medium"

  defp legality_badge_class("restricted"),
    do: "badge badge-warning rounded-full px-3 py-3 text-xs font-medium"

  defp legality_badge_class("banned"),
    do: "badge badge-error rounded-full px-3 py-3 text-xs font-medium"

  defp legality_badge_class("not_legal"),
    do: "badge badge-ghost rounded-full px-3 py-3 text-xs font-medium"

  defp legality_badge_class("unavailable"),
    do: "badge badge-outline rounded-full px-3 py-3 text-xs font-medium"

  defp legality_badge_class(_status),
    do: "badge badge-outline rounded-full px-3 py-3 text-xs font-medium"

  defp search_status_text(:idle, _entries, _query) do
    "Type a card name to search the local MTG catalog."
  end

  defp search_status_text(:ready, entries, _query) do
    "#{pluralize(length(entries), "Oracle card", "Oracle cards")} ready to add."
  end

  defp search_status_text(:empty, _entries, query) do
    "No MTG Oracle cards matched “#{query}”."
  end

  defp search_status_text(:error, _entries, _query) do
    "Catalog search is unavailable right now. Retry after the MTG catalog sync completes."
  end

  defp search_result_print_line(%{display_print: %{set_name: set_name, set_code: set_code}})
       when is_binary(set_name) and is_binary(set_code) do
    "#{set_name} • #{String.upcase(set_code)}"
  end

  defp search_result_print_line(_oracle_card), do: nil

  defp add_entry_oracle_errors(entry_errors) do
    translate_errors(entry_errors, :oracle_card_id)
  end

  defp oracle_card_type_line(%{payload: %{"type_line" => type_line}}) when is_binary(type_line),
    do: type_line

  defp oracle_card_type_line(_oracle_card), do: nil

  defp oracle_text_excerpt(%{payload: %{"oracle_text" => oracle_text}})
       when is_binary(oracle_text) do
    oracle_text
    |> String.trim()
    |> case do
      "" -> nil
      trimmed -> trimmed
    end
  end

  defp oracle_text_excerpt(_oracle_card), do: nil

  defp update_success_message(quantity) do
    case Ecto.Type.cast(:integer, quantity) do
      {:ok, 0} -> "Deck entry removed."
      _ -> "Deck entry updated."
    end
  end

  defp update_field_errors(entry_update_errors, entry_id, field) do
    entry_update_errors
    |> Map.get(to_string(entry_id), [])
    |> translate_errors(field)
  end

  defp default_search_params do
    @default_search_params
  end

  defp reset_search_params(section) do
    %{
      "q" => "",
      "section" => normalize_section(section),
      "quantity" => "1"
    }
  end

  defp normalize_search_params(params) do
    params = Map.new(params)

    %{
      "q" => normalize_optional_value(params["q"]) || "",
      "section" => normalize_section(params["section"]),
      "quantity" => normalize_quantity(params["quantity"])
    }
  end

  defp normalize_section(section) when section in ~w(mainboard sideboard maybeboard), do: section
  defp normalize_section(_section), do: "mainboard"

  defp normalize_quantity(nil), do: "1"
  defp normalize_quantity(value) when is_integer(value), do: Integer.to_string(value)

  defp normalize_quantity(value) when is_binary(value) do
    String.trim(value)
  end

  defp normalize_quantity(value), do: to_string(value)

  defp entry_attrs(search_params, normalized_search_params) do
    raw_search_params = Map.new(search_params)

    %{
      "oracle_card_id" => normalize_optional_value(raw_search_params["oracle_card_id"]),
      "section" =>
        normalize_optional_value(raw_search_params["section"]) ||
          normalized_search_params["section"],
      "quantity" => Map.get(raw_search_params, "quantity", normalized_search_params["quantity"])
    }
  end

  defp clear_update_error(socket, entry_id) do
    assign(
      socket,
      :entry_update_errors,
      Map.delete(socket.assigns.entry_update_errors, to_string(entry_id))
    )
  end

  defp clear_update_errors(socket) do
    assign(socket, :entry_update_errors, %{})
  end

  defp missing_deck_redirect(socket) do
    socket
    |> put_flash(:error, "Deck not found.")
    |> push_navigate(to: ~p"/decks")
  end

  defp deck_empty?(%Report{entries: []}), do: true
  defp deck_empty?(%Report{}), do: false

  defp deck_canvas_empty?(%Report{} = deck_report, deck) do
    deck_empty?(deck_report) and not commander_deck?(deck)
  end

  defp deck_canvas_stack_board?(%Report{} = deck_report, deck, "stacks") do
    not deck_empty?(deck_report) or commander_deck?(deck)
  end

  defp deck_canvas_stack_board?(%Report{}, _deck, _view_mode), do: false

  defp pluralize(1, singular, _plural), do: "1 #{singular}"
  defp pluralize(count, _singular, plural), do: "#{count} #{plural}"

  defp format_label(:oathbreaker), do: "Oathbreaker"

  defp format_label(format) when is_atom(format) do
    format
    |> Atom.to_string()
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp commander_deck?(%{format: :commander}), do: true
  defp commander_deck?(_deck), do: false

  defp normalize_optional_value(value) when is_binary(value) do
    value
    |> String.trim()
    |> case do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_optional_value(value), do: value
end
