defmodule GrimoireWeb.DeckLive.Show do
  @moduledoc """
  Authenticated deck detail page with collection-aware deck lab surfaces.
  """

  use GrimoireWeb, :live_view

  alias Decimal, as: D
  alias Grimoire.Catalog
  alias Grimoire.Decks
  alias Grimoire.Decks.{CommanderValidationReport, Entry, Report, Simulation}
  alias Grimoire.Localization

  @default_search_params %{"q" => "", "section" => "mainboard", "quantity" => "1"}
  @rules_engine_blocking_warning_codes [
    :catalog_readiness_unverified,
    :unsupported_card_capabilities,
    :banlist_snapshot_missing,
    :banlist_unresolved_entries,
    :commander_legality_unavailable
  ]

  @impl true
  def render(assigns) do
    ~H"""
    <Layouts.app flash={@flash} current_scope={@current_scope}>
      <div class="mx-auto max-w-6xl space-y-8">
        <.header>
          {@deck.name}
          <:subtitle>
            {format_label(@deck.format)} deck owned by your Grimoire account.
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
          :if={commander_deck?(@deck)}
          id="deck-commanders"
          class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
        >
          <div class="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
            <div class="space-y-2">
              <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
                Commander
              </p>
              <h2 class="text-2xl font-semibold text-base-content">Command zone choices</h2>
              <p class="text-sm leading-6 text-base-content/70">
                Commander-designated cards are stored separately from deck entries and are excluded from the modeled library.
              </p>
            </div>

            <span class="badge badge-outline rounded-full px-3 py-3 text-xs font-medium">
              {pluralize(length(@deck.commanders || []), "commander", "commanders")}
            </span>
          </div>

          <div
            :if={@deck.commanders == []}
            class="mt-6 rounded-2xl border border-dashed border-base-300 bg-base-50 px-4 py-8 text-center"
          >
            <p class="font-medium text-base-content">No commander selected</p>
            <p class="mt-1 text-sm leading-6 text-base-content/65">
              Search below and choose Set as commander to move a card into the deck's commander designation list.
            </p>
          </div>

          <div :if={@deck.commanders != []} class="mt-6 grid gap-4 md:grid-cols-2">
            <article
              :for={commander <- @deck.commanders}
              id={"deck-commander-#{commander.id}"}
              class="rounded-2xl border border-base-300 bg-base-50 p-4"
            >
              <div class="flex items-start justify-between gap-4">
                <div class="space-y-1">
                  <p class="text-base font-semibold text-base-content">
                    {commander.oracle_card.name}
                  </p>
                  <p
                    :if={oracle_card_type_line(commander.oracle_card)}
                    class="text-sm text-base-content/70"
                  >
                    {oracle_card_type_line(commander.oracle_card)}
                  </p>
                  <p class="text-xs text-base-content/55">
                    Designation {commander.commander_designation_id}
                  </p>
                </div>

                <button
                  type="button"
                  class="btn btn-outline btn-error btn-sm"
                  phx-click="remove_commander"
                  phx-value-commander-id={commander.id}
                >
                  Remove
                </button>
              </div>
            </article>
          </div>

          <div
            :if={@commander_validation && @commander_validation.errors != []}
            id="commander-validation-errors"
            class="mt-6 space-y-3"
          >
            <article
              :for={issue <- @commander_validation.errors}
              class="rounded-2xl border border-error/40 bg-error/10 px-4 py-4"
            >
              <p class="text-sm font-semibold text-base-content">
                {validation_issue_label(issue.code)}
              </p>
              <p class="mt-1 text-sm leading-6 text-base-content/70">{issue.message}</p>
            </article>
          </div>

          <div
            :if={@commander_validation && @commander_validation.warnings != []}
            id="commander-validation-warnings"
            class="mt-6 space-y-3"
          >
            <article
              :for={issue <- @commander_validation.warnings}
              class="rounded-2xl border border-warning/40 bg-warning/10 px-4 py-4"
            >
              <p class="text-sm font-semibold text-base-content">
                {validation_issue_label(issue.code)}
              </p>
              <p class="mt-1 text-sm leading-6 text-base-content/70">{issue.message}</p>
            </article>
          </div>
        </section>

        <section
          id="deck-analytics"
          class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm"
        >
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
                  copy_ratio(@deck_report.total_owned_quantity, @deck_report.total_required_quantity)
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

                <p :if={@deck_report.curve_unavailable_quantity > 0} class="mt-4 text-sm text-warning">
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

                <p :if={@deck_report.color_unavailable_quantity > 0} class="mt-4 text-sm text-warning">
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
        </section>

        <section id="deck-lab" class="rounded-3xl border border-base-300 bg-base-100 p-6 shadow-sm">
          <div class="space-y-2">
            <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
              Deck lab
            </p>
            <h2 class="text-2xl font-semibold text-base-content">Playtest deck lab</h2>
            <p class="text-sm leading-6 text-base-content/70">
              This panel models the current deck composition for opening-hand and early-turn planning. It stays bounded: no full gameplay rules, no persistence, and no separate API surface.
            </p>
          </div>

          <div id="deck-lab-assumptions" class="mt-6 grid gap-4 md:grid-cols-2 xl:grid-cols-4">
            <article class="rounded-2xl border border-base-300 bg-base-50 p-4">
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                Mainboard only
              </p>
              <p class="mt-2 text-sm leading-6 text-base-content/70">
                Sideboard and maybeboard copies stay outside the playtest library on purpose.
              </p>
            </article>

            <article class="rounded-2xl border border-base-300 bg-base-50 p-4">
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                No mulligans
              </p>
              <p class="mt-2 text-sm leading-6 text-base-content/70">
                Opening hands assume seven cards on the play and stop there.
              </p>
            </article>

            <article class="rounded-2xl border border-base-300 bg-base-50 p-4">
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                Mana-value proxy only
              </p>
              <p class="mt-2 text-sm leading-6 text-base-content/70">
                Mana-value access is a draw proxy, not castability, color fixing, or full rules execution.
              </p>
            </article>

            <article class="rounded-2xl border border-base-300 bg-base-50 p-4">
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                Rules engine boundary
              </p>
              <p class="mt-2 text-sm leading-6 text-base-content/70">
                Commander runs require construction, catalog, banlist, and capability readiness.
              </p>
            </article>
          </div>

          <section
            :if={@rules_engine_readiness}
            id="rules-engine-readiness"
            class="mt-6 rounded-2xl border border-base-300 bg-base-50 p-5"
          >
            <div class="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
              <div class="space-y-1">
                <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                  Rules engine
                </p>
                <h3 class="text-lg font-semibold text-base-content">
                  {@rules_engine_readiness.title}
                </h3>
                <p class="text-sm leading-6 text-base-content/65">
                  {@rules_engine_readiness.summary}
                </p>
              </div>

              <span class={rules_engine_status_class(@rules_engine_readiness.status)}>
                {rules_engine_status_label(@rules_engine_readiness.status)}
              </span>
            </div>

            <div class="mt-4 grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
              <div class="rounded-xl border border-base-300 bg-base-100 px-3 py-3">
                <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/45">
                  Target
                </p>
                <p class="mt-1 text-sm font-medium text-base-content">
                  {@rules_engine_readiness.target}
                </p>
              </div>

              <div class="rounded-xl border border-base-300 bg-base-100 px-3 py-3">
                <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/45">
                  Validation
                </p>
                <p class="mt-1 text-sm font-medium text-base-content">
                  {@rules_engine_readiness.validation}
                </p>
              </div>

              <div class="rounded-xl border border-base-300 bg-base-100 px-3 py-3">
                <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/45">
                  Catalog
                </p>
                <p class="mt-1 text-sm font-medium text-base-content">
                  {@rules_engine_readiness.catalog}
                </p>
              </div>

              <div class="rounded-xl border border-base-300 bg-base-100 px-3 py-3">
                <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/45">
                  Capabilities
                </p>
                <p class="mt-1 text-sm font-medium text-base-content">
                  {@rules_engine_readiness.capabilities}
                </p>
              </div>
            </div>

            <div :if={@rules_engine_readiness.reasons != []} class="mt-4 space-y-3">
              <article
                :for={reason <- @rules_engine_readiness.reasons}
                id={"rules-engine-readiness-#{reason.dom_id}"}
                class="rounded-xl border border-warning/40 bg-warning/10 px-3 py-3"
              >
                <p class="text-sm font-semibold text-base-content">{reason.label}</p>
                <p class="mt-1 text-sm leading-6 text-base-content/70">{reason.message}</p>
              </article>

              <p
                :if={@rules_engine_readiness.hidden_reason_count > 0}
                class="text-sm leading-6 text-base-content/65"
              >
                {pluralize(
                  @rules_engine_readiness.hidden_reason_count,
                  "additional blocker",
                  "additional blockers"
                )} hidden from this summary.
              </p>
            </div>
          </section>

          <div
            :if={is_nil(@deck_simulation)}
            id="deck-lab-unavailable"
            class="mt-6 rounded-2xl border border-dashed border-base-300 bg-base-50 px-4 py-8 text-center"
          >
            <p class="font-medium text-base-content">Deck lab is unavailable right now</p>
            <p class="mt-1 text-sm leading-6 text-base-content/65">
              The current deck payload is incomplete, so Grimoire keeps the playtest surface explicit instead of inventing probabilities.
            </p>
          </div>

          <div :if={@deck_simulation} class="mt-6 space-y-6">
            <div id="deck-lab-overview" class="grid gap-4 md:grid-cols-2 xl:grid-cols-4">
              <.report_metric
                title="Modeled library"
                value={
                  copy_ratio(@deck_simulation.library_size, @deck_simulation.expected_library_size)
                }
                note={deck_lab_library_note(@deck_simulation)}
              />
              <.report_metric
                title="Opening hand sample"
                value={pluralize(@deck_simulation.opening_hand_sample_size, "card", "cards")}
                note={deck_lab_opening_hand_note(@deck_simulation)}
              />
              <.report_metric
                title="Classified lands"
                value={deck_lab_land_mix(@deck_simulation)}
                note={deck_lab_land_note(@deck_simulation)}
              />
              <.report_metric
                title="Mana-value buckets"
                value={pluralize(length(@deck_simulation.mana_value_access), "bucket", "buckets")}
                note={deck_lab_mana_value_note(@deck_simulation)}
              />
            </div>

            <div :if={@deck_simulation.warnings != []} id="deck-lab-warnings" class="space-y-3">
              <article
                :for={warning <- @deck_simulation.warnings}
                id={"deck-lab-warning-#{warning.code}"}
                class="rounded-2xl border border-warning/40 bg-warning/10 px-4 py-4"
              >
                <p class="text-sm font-semibold text-base-content">{warning_label(warning.code)}</p>
                <p class="mt-1 text-sm leading-6 text-base-content/70">{warning.message}</p>
              </article>
            </div>

            <div
              :if={deck_lab_empty?(@deck_simulation)}
              id="deck-lab-empty"
              class="rounded-2xl border border-dashed border-base-300 bg-base-50 px-4 py-8 text-center"
            >
              <p class="font-medium text-base-content">
                No mainboard copies are available to playtest
              </p>
              <p class="mt-1 text-sm leading-6 text-base-content/65">
                Add mainboard cards to unlock opening-hand and mana-value heuristics. Sideboard and maybeboard entries remain excluded on purpose.
              </p>
            </div>

            <div :if={!deck_lab_empty?(@deck_simulation)} class="grid gap-6 xl:grid-cols-3">
              <section
                id="deck-lab-opening-hand"
                class="rounded-2xl border border-base-300 bg-base-50 p-5"
              >
                <div class="space-y-1">
                  <h3 class="text-lg font-semibold text-base-content">Opening hand land mix</h3>
                  <p class="text-sm text-base-content/65">
                    Seven cards on the play, with no mulligans modeled.
                  </p>
                </div>

                <div
                  :if={@deck_simulation.opening_hand_land_distribution != []}
                  class="mt-4 space-y-2"
                >
                  <div
                    :for={row <- @deck_simulation.opening_hand_land_distribution}
                    class="flex items-center justify-between rounded-xl border border-base-300 bg-base-100 px-3 py-2 text-sm"
                  >
                    <span class="font-medium text-base-content">
                      {pluralize(row.lands, "land", "lands")}
                    </span>
                    <span class="text-base-content/70">{probability_text(row.probability)}</span>
                  </div>
                </div>

                <p
                  :if={@deck_simulation.opening_hand_land_distribution == []}
                  id="deck-lab-opening-hand-empty"
                  class="mt-4 text-sm leading-6 text-base-content/65"
                >
                  {deck_lab_opening_hand_empty_text(@deck_simulation)}
                </p>
              </section>

              <section
                id="deck-lab-land-drops"
                class="rounded-2xl border border-base-300 bg-base-50 p-5"
              >
                <div class="space-y-1">
                  <h3 class="text-lg font-semibold text-base-content">Early land drops</h3>
                  <p class="text-sm text-base-content/65">
                    Probability of making land drops on turns one through four from the current mainboard only.
                  </p>
                </div>

                <div :if={@deck_simulation.early_land_drop_odds != []} class="mt-4 space-y-2">
                  <div
                    :for={row <- @deck_simulation.early_land_drop_odds}
                    class="flex items-center justify-between rounded-xl border border-base-300 bg-base-100 px-3 py-2 text-sm"
                  >
                    <span class="font-medium text-base-content">Turn {row.turn}</span>
                    <span class="text-base-content/70">{probability_text(row.probability)}</span>
                  </div>
                </div>

                <p
                  :if={@deck_simulation.early_land_drop_odds == []}
                  id="deck-lab-land-drops-empty"
                  class="mt-4 text-sm leading-6 text-base-content/65"
                >
                  {deck_lab_land_drop_empty_text(@deck_simulation)}
                </p>
              </section>

              <section
                id="deck-lab-mana-value-access"
                class="rounded-2xl border border-base-300 bg-base-50 p-5"
              >
                <div class="space-y-1">
                  <h3 class="text-lg font-semibold text-base-content">Mana-value access</h3>
                  <p class="text-sm text-base-content/65">
                    Draw-proxy odds for seeing at least one nonland card in each mana-value bucket.
                  </p>
                </div>

                <div :if={@deck_simulation.mana_value_access != []} class="mt-4 space-y-2">
                  <div
                    :for={row <- @deck_simulation.mana_value_access}
                    class="rounded-xl border border-base-300 bg-base-100 px-3 py-3 text-sm"
                  >
                    <div class="flex items-center justify-between gap-3">
                      <span class="font-medium text-base-content">
                        Mana value {row.mana_value_bucket}
                      </span>
                      <span class="text-base-content/70">
                        {pluralize(row.quantity, "copy", "copies")}
                      </span>
                    </div>
                    <p class="mt-2 text-base-content/65">
                      Opening hand {probability_text(row.opening_hand_probability)} • By turn four {probability_text(
                        row.turn_four_probability
                      )}
                    </p>
                  </div>
                </div>

                <p
                  :if={@deck_simulation.mana_value_access == []}
                  id="deck-lab-mana-value-access-empty"
                  class="mt-4 text-sm leading-6 text-base-content/65"
                >
                  {deck_lab_mana_value_access_empty_text(@deck_simulation)}
                </p>
              </section>
            </div>
          </div>
        </section>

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
                  <p :if={search_result_print_line(oracle_card)} class="text-sm text-base-content/55">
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

        <div class="grid gap-6 xl:grid-cols-3">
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
                class="rounded-2xl border border-base-300 bg-base-50 p-4"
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
                    <div class="grid gap-3 sm:grid-cols-2 xl:grid-cols-4">
                      <div class="space-y-1">
                        <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                          Coverage
                        </p>
                        <p class="text-sm font-medium text-base-content">
                          {copy_ratio(entry_report.owned_quantity, entry_report.required_quantity)} owned
                        </p>
                        <p class="text-sm text-base-content/65">
                          {pluralize(entry_report.missing_quantity, "copy", "copies")} missing
                        </p>
                      </div>

                      <div class="space-y-1">
                        <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                          Price anchor
                        </p>
                        <p class="text-sm font-medium text-base-content">
                          {entry_price_text(entry_report, @current_locale)}
                        </p>
                        <p class="text-sm text-base-content/65">
                          {display_print_label(entry_report)}
                        </p>
                      </div>

                      <div class="space-y-1">
                        <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                          Current value
                        </p>
                        <p class="text-sm font-medium text-base-content">
                          {entry_value_text(entry_report.owned_value_usd, @current_locale)}
                        </p>
                        <p class="text-sm text-base-content/65">
                          {entry_current_value_note(entry_report)}
                        </p>
                      </div>

                      <div class="space-y-1">
                        <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                          {format_label(@deck.format)} legality
                        </p>
                        <p>
                          <span class={legality_badge_class(entry_report.format_legality_status)}>
                            {entry_report.format_legality_label}
                          </span>
                        </p>
                        <p class="text-sm text-base-content/65">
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
                          update_field_errors(@entry_update_errors, entry_report.entry.id, :quantity)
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
                    :if={update_field_errors(@entry_update_errors, entry_report.entry.id, :id) != []}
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
    </Layouts.app>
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

  defp deck_lab_empty?(%Simulation{library_size: 0}), do: true
  defp deck_lab_empty?(%Simulation{}), do: false

  defp deck_lab_library_note(%Simulation{
         library_gap: 0,
         expected_library_size: expected_library_size
       }) do
    "Mainboard matches the expected #{expected_library_size}-card library for this format."
  end

  defp deck_lab_library_note(%Simulation{
         library_size: library_size,
         library_gap: library_gap,
         expected_library_size: expected_library_size
       }) do
    "Mainboard has #{library_size} copies, leaving a #{library_gap}-card gap against the expected #{expected_library_size}-card library."
  end

  defp deck_lab_opening_hand_note(%Simulation{opening_hand_sample_size: opening_hand_sample_size}) do
    "Samples #{pluralize(opening_hand_sample_size, "card", "cards")} on the play, with no mulligans."
  end

  defp deck_lab_land_mix(%Simulation{land_count: land_count, nonland_count: nonland_count}) do
    "#{pluralize(land_count, "land", "lands")} • #{pluralize(nonland_count, "nonland", "nonlands")}"
  end

  defp deck_lab_land_note(%Simulation{type_line_unavailable_quantity: quantity})
       when quantity > 0 do
    "#{pluralize(quantity, "copy", "copies")} still lack usable type lines."
  end

  defp deck_lab_land_note(%Simulation{}) do
    "Land counts come only from current catalog type lines."
  end

  defp deck_lab_mana_value_note(%Simulation{mana_value_unavailable_quantity: quantity})
       when quantity > 0 do
    "#{pluralize(quantity, "copy", "copies")} still lack usable mana values."
  end

  defp deck_lab_mana_value_note(%Simulation{}) do
    "Draw-proxy only; castability and rules execution stay out of scope."
  end

  defp deck_lab_opening_hand_empty_text(%Simulation{library_size: 0}) do
    "No mainboard copies are available to playtest."
  end

  defp deck_lab_opening_hand_empty_text(%Simulation{type_line_unavailable_quantity: quantity})
       when quantity > 0 do
    "Land mix is unavailable until every mainboard copy has a usable type line."
  end

  defp deck_lab_opening_hand_empty_text(%Simulation{}) do
    "Opening-hand land mix is unavailable for the current list."
  end

  defp deck_lab_land_drop_empty_text(%Simulation{library_size: 0}) do
    "Add mainboard cards before the deck lab can estimate early land drops."
  end

  defp deck_lab_land_drop_empty_text(%Simulation{type_line_unavailable_quantity: quantity})
       when quantity > 0 do
    "Early land-drop odds stay unavailable until every mainboard copy has a usable type line."
  end

  defp deck_lab_land_drop_empty_text(%Simulation{}) do
    "Early land-drop odds are unavailable for the current list."
  end

  defp deck_lab_mana_value_access_empty_text(%Simulation{library_size: 0}) do
    "Add nonland mainboard cards with mana values to unlock mana-value access."
  end

  defp deck_lab_mana_value_access_empty_text(%Simulation{
         mana_value_unavailable_quantity: quantity
       })
       when quantity > 0 do
    "Mana-value access only includes nonland copies with a usable mana value."
  end

  defp deck_lab_mana_value_access_empty_text(%Simulation{}) do
    "No nonland mainboard copies with usable mana values are available yet."
  end

  defp build_rules_engine_readiness(%{format: :commander}, %CommanderValidationReport{} = report) do
    blocking_warnings = Enum.filter(report.warnings, &rules_engine_blocking_warning?/1)
    issue_count = length(report.errors) + length(blocking_warnings)

    status =
      cond do
        report.errors != [] ->
          :blocked

        Enum.any?(blocking_warnings, &(&1.code == :catalog_readiness_unverified)) ->
          :catalog_insufficient

        blocking_warnings != [] ->
          :blocked

        true ->
          :ready
      end

    reasons = rules_engine_reasons(report.errors ++ blocking_warnings)

    %{
      status: status,
      title: rules_engine_readiness_title(status),
      summary: rules_engine_readiness_summary(status),
      target: "Commander free-for-all",
      validation: if(report.status == :valid, do: "Passed", else: "Blocked"),
      catalog:
        if(Map.get(report.facts, :catalog_ready?, false), do: "Ready", else: "Insufficient"),
      capabilities: rules_engine_capability_status(report),
      reasons: reasons,
      hidden_reason_count: max(issue_count - length(reasons), 0)
    }
  end

  defp build_rules_engine_readiness(%{format: format}, _commander_validation) do
    %{
      status: :deferred,
      title: rules_engine_readiness_title(:deferred),
      summary: rules_engine_readiness_summary(:deferred),
      target: format_label(format),
      validation: "Not checked",
      catalog: "Not checked",
      capabilities: "Not checked",
      reasons: [],
      hidden_reason_count: 0
    }
  end

  defp rules_engine_blocking_warning?(%{code: code}),
    do: code in @rules_engine_blocking_warning_codes

  defp rules_engine_reasons(issues) do
    issues
    |> Enum.take(6)
    |> Enum.map_reduce(%{}, fn issue, counts ->
      occurrence = Map.get(counts, issue.code, 0) + 1

      reason = %{
        code: issue.code,
        dom_id: "#{issue.code}-#{occurrence}",
        label: validation_issue_label(issue.code),
        message: issue.message
      }

      {reason, Map.put(counts, issue.code, occurrence)}
    end)
    |> elem(0)
  end

  defp rules_engine_readiness_title(:ready), do: "Commander scenario inputs are ready"

  defp rules_engine_readiness_title(:catalog_insufficient),
    do: "Commander scenario waiting on catalog data"

  defp rules_engine_readiness_title(:blocked), do: "Commander scenario blocked"
  defp rules_engine_readiness_title(:deferred), do: "Rules engine target not selected"

  defp rules_engine_readiness_summary(:ready) do
    "The deck passes current construction and readiness checks; scripted scenario execution remains inside the library contract."
  end

  defp rules_engine_readiness_summary(:catalog_insufficient) do
    "Seed-only or partial catalog data is not enough for an honest Commander simulation."
  end

  defp rules_engine_readiness_summary(:blocked) do
    "Construction errors or missing versioned inputs block Commander simulation for this deck."
  end

  defp rules_engine_readiness_summary(:deferred) do
    "Commander is the first rules-engine runtime target; this format remains on composition heuristics."
  end

  defp rules_engine_capability_status(%CommanderValidationReport{} = report) do
    unsupported_count =
      Enum.count(report.warnings, &(&1.code == :unsupported_card_capabilities))

    case unsupported_count do
      0 -> "Covered"
      count -> pluralize(count, "unsupported card", "unsupported cards")
    end
  end

  defp rules_engine_status_label(:ready), do: "Ready"
  defp rules_engine_status_label(:catalog_insufficient), do: "Catalog insufficient"
  defp rules_engine_status_label(:blocked), do: "Blocked"
  defp rules_engine_status_label(:deferred), do: "Deferred"

  defp rules_engine_status_class(:ready),
    do: "badge badge-success rounded-full px-3 py-3 text-xs font-medium"

  defp rules_engine_status_class(:catalog_insufficient),
    do: "badge badge-warning rounded-full px-3 py-3 text-xs font-medium"

  defp rules_engine_status_class(:blocked),
    do: "badge badge-error rounded-full px-3 py-3 text-xs font-medium"

  defp rules_engine_status_class(:deferred),
    do: "badge badge-outline rounded-full px-3 py-3 text-xs font-medium"

  defp warning_label(:excluded_sections), do: "Mainboard-only boundary"
  defp warning_label(:commander_rules_not_modeled), do: "Commander readiness"
  defp warning_label(:undersized_library), do: "Undersized library"
  defp warning_label(:empty_library), do: "Empty library"
  defp warning_label(:type_line_unavailable), do: "Missing type lines"
  defp warning_label(:mana_value_unavailable), do: "Missing mana values"
  defp warning_label(_code), do: "Deck lab warning"

  defp validation_issue_label(:commander_missing), do: "Commander missing"
  defp validation_issue_label(:invalid_deck_size), do: "Deck size"
  defp validation_issue_label(:sideboard_not_allowed), do: "Sideboard"
  defp validation_issue_label(:commander_not_eligible), do: "Commander eligibility"
  defp validation_issue_label(:commander_catalog_missing), do: "Commander catalog"
  defp validation_issue_label(:commander_pair_not_supported), do: "Commander pairing"
  defp validation_issue_label(:commander_in_deck_entries), do: "Commander entry"
  defp validation_issue_label(:singleton_violation), do: "Singleton"
  defp validation_issue_label(:color_identity_violation), do: "Color identity"
  defp validation_issue_label(:basic_land_color_violation), do: "Basic land color"
  defp validation_issue_label(:commander_legality_violation), do: "Commander legality"
  defp validation_issue_label(:commander_legality_unavailable), do: "Commander legality"
  defp validation_issue_label(:banlist_violation), do: "Banlist"
  defp validation_issue_label(:banlist_snapshot_missing), do: "Banlist snapshot"
  defp validation_issue_label(:banlist_unresolved_entries), do: "Banlist resolution"
  defp validation_issue_label(:unsupported_card_capabilities), do: "Unsupported card"
  defp validation_issue_label(:catalog_readiness_unverified), do: "Catalog readiness"
  defp validation_issue_label(_code), do: "Commander validation"

  defp probability_text(%D{} = probability) do
    probability
    |> D.mult(D.new("100"))
    |> D.round(1)
    |> D.to_string(:normal)
    |> Kernel.<>("%")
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
     |> assign(:commander_validation, nil)
     |> assign(:rules_engine_readiness, nil)
     |> assign_deck(id)}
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
         |> assign_deck(socket.assigns.deck.id)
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
         |> assign_deck(socket.assigns.deck.id)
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
         |> clear_update_error(entry_id)
         |> assign_deck(socket.assigns.deck.id)
         |> put_flash(:info, "Deck entry removed.")}

      {:error, :not_found} ->
        {:noreply, missing_deck_redirect(socket)}
    end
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
         |> assign_deck(socket.assigns.deck.id)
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
         |> assign_deck(socket.assigns.deck.id)
         |> put_flash(:info, "Commander removed.")}

      {:error, :not_found} ->
        {:noreply, missing_deck_redirect(socket)}
    end
  end

  defp assign_deck(socket, id) do
    case Decks.fetch_deck_report(socket.assigns.current_scope, id) do
      {:ok, %Report{} = deck_report} ->
        socket
        |> assign(:deck, deck_report.deck)
        |> assign(:deck_report, deck_report)
        |> assign(:deck_simulation, build_deck_simulation(deck_report.deck))
        |> assign_commander_validation_and_readiness(deck_report.deck)
        |> assign(:page_title, deck_report.deck.name)

      {:error, :not_found} ->
        missing_deck_redirect(socket)
    end
  end

  defp build_deck_simulation(deck) do
    case Simulation.build(deck) do
      {:ok, %Simulation{} = simulation} -> simulation
      {:error, :unavailable_input} -> nil
    end
  end

  defp assign_commander_validation_and_readiness(socket, deck) do
    commander_validation = build_commander_validation(socket, deck)

    socket
    |> assign(:commander_validation, commander_validation)
    |> assign(:rules_engine_readiness, build_rules_engine_readiness(deck, commander_validation))
  end

  defp build_commander_validation(socket, %{format: :commander, id: id}) do
    case Decks.validate_commander_deck(socket.assigns.current_scope, id) do
      {:ok, %CommanderValidationReport{} = report} -> report
      {:error, :not_found} -> nil
    end
  end

  defp build_commander_validation(_socket, _deck), do: nil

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
