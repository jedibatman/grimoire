defmodule GrimoireWeb.DeckLive.PlaytesterPanel do
  @moduledoc """
  Render helpers for the deck-detail Commander playtester panel.
  """

  use GrimoireWeb, :html

  alias Grimoire.Decks.PlaytestReadiness

  attr :deck, :map, required: true
  attr :opponent_candidates, :list, required: true
  attr :selected_opponent_ids, :list, required: true
  attr :readiness, :any, default: nil
  attr :selection_error, :string, default: nil
  attr :session_view, :any, default: nil

  def panel(assigns) do
    assigns = assign(assigns, :selected_count, length(assigns.selected_opponent_ids))

    ~H"""
    <section
      id="deck-playtester"
      class="min-w-0 overflow-hidden rounded-3xl border border-base-300 bg-base-100 p-5 shadow-sm md:p-6"
    >
      <div class="flex min-w-0 flex-col gap-4 xl:flex-row xl:items-start xl:justify-between">
        <div class="min-w-0 space-y-2">
          <p class="text-xs font-semibold uppercase tracking-[0.28em] text-base-content/45">
            Playtester
          </p>
          <h2 class="text-2xl font-semibold text-base-content">Commander table setup</h2>
          <p class="max-w-4xl text-sm leading-6 text-base-content/70">
            Choose three Commander decks to pilot as local AI opponents. Start remains locked until every selected deck passes construction, catalog, banlist, and rules capability checks.
          </p>
        </div>

        <span class={playtest_status_class(@deck, @selected_count, @readiness)}>
          {playtest_status_label(@deck, @selected_count, @readiness)}
        </span>
      </div>

      <div
        :if={!commander_deck?(@deck)}
        id="deck-playtester-format-blocked"
        class="mt-5 rounded-2xl border border-dashed border-base-300 bg-base-50 px-4 py-8 text-center"
      >
        <p class="font-medium text-base-content">Commander decks only</p>
        <p class="mt-1 text-sm leading-6 text-base-content/65">
          The first playtester target is four-player Commander.
        </p>
      </div>

      <div
        :if={commander_deck?(@deck)}
        class="mt-5 grid min-w-0 gap-5 xl:grid-cols-[minmax(0,1fr)_24rem]"
      >
        <div class="min-w-0 space-y-4">
          <div class="flex min-w-0 flex-col gap-3 md:flex-row md:items-end md:justify-between">
            <div class="min-w-0">
              <h3 class="text-lg font-semibold text-base-content">AI opponent decks</h3>
              <p id="playtest-opponent-selection-count" class="mt-1 text-sm text-base-content/65">
                {playtest_selection_count_text(@selected_count)}
              </p>
            </div>

            <button
              type="button"
              class="btn btn-primary min-w-0 max-w-full justify-center md:w-auto"
              disabled={!playtest_start_enabled?(@deck, @selected_opponent_ids, @readiness)}
              phx-click="start_playtest"
            >
              <.icon name="hero-play" /> Start playtest
            </button>
          </div>

          <p
            :if={@selection_error}
            id="playtest-selection-error"
            class="text-sm font-medium text-error"
          >
            {@selection_error}
          </p>

          <div
            :if={@opponent_candidates == []}
            id="playtest-no-opponents"
            class="rounded-2xl border border-dashed border-base-300 bg-base-50 px-4 py-8 text-center"
          >
            <p class="font-medium text-base-content">No opponent decks available</p>
            <p class="mt-1 text-sm leading-6 text-base-content/65">
              Create at least three other Commander decks before starting a four-player table.
            </p>
          </div>

          <div
            :if={@opponent_candidates != []}
            id="playtest-opponent-candidates"
            class="grid min-w-0 gap-3 md:grid-cols-2 2xl:grid-cols-3"
          >
            <button
              :for={candidate <- @opponent_candidates}
              type="button"
              id={"playtest-opponent-#{candidate.id}"}
              class={playtest_opponent_candidate_class(candidate, @selected_opponent_ids)}
              disabled={
                @selected_count >= 3 and
                  !playtest_opponent_selected?(candidate, @selected_opponent_ids)
              }
              phx-click="toggle_playtest_opponent"
              phx-value-deck-id={candidate.id}
            >
              <span class="flex min-w-0 flex-col gap-3 sm:flex-row sm:items-start sm:justify-between">
                <span class="min-w-0 flex-1">
                  <span class="block truncate text-sm font-semibold text-base-content">
                    {candidate.name}
                  </span>
                  <span class="mt-1 block text-xs text-base-content/60">
                    Commander deck
                  </span>
                </span>
                <span class={
                  if playtest_opponent_selected?(candidate, @selected_opponent_ids),
                    do: "badge badge-primary max-w-full shrink-0 rounded-full px-3 py-3 text-xs",
                    else: "badge badge-outline max-w-full shrink-0 rounded-full px-3 py-3 text-xs"
                }>
                  {if playtest_opponent_selected?(candidate, @selected_opponent_ids),
                    do: "Selected",
                    else: "Choose"}
                </span>
              </span>
            </button>
          </div>
        </div>

        <aside id="playtest-readiness" class="rounded-2xl border border-base-300 bg-base-50 p-4">
          <div class="flex items-start justify-between gap-3">
            <div>
              <p class="text-xs font-semibold uppercase tracking-[0.2em] text-base-content/45">
                Readiness
              </p>
              <h3 class="mt-1 text-lg font-semibold text-base-content">
                {playtest_readiness_title(@selected_count, @readiness)}
              </h3>
            </div>
            <span class={playtest_readiness_badge_class(@selected_count, @readiness)}>
              {playtest_readiness_badge_label(@selected_count, @readiness)}
            </span>
          </div>

          <p class="mt-3 text-sm leading-6 text-base-content/65">
            {playtest_readiness_summary(@selected_count, @readiness)}
          </p>

          <div
            :if={@readiness && @readiness.facts}
            id="playtest-readiness-facts"
            class="mt-4 grid gap-2"
          >
            <div class="rounded-xl border border-base-300 bg-base-100 px-3 py-2 text-sm">
              <span class="font-medium text-base-content">Rules:</span>
              <span class="text-base-content/70">
                {playtest_fact_status(@readiness.facts.ruleset_status)}
              </span>
            </div>
            <div class="rounded-xl border border-base-300 bg-base-100 px-3 py-2 text-sm">
              <span class="font-medium text-base-content">Banlist:</span>
              <span class="text-base-content/70">
                {playtest_fact_status(@readiness.facts.banlist_status)}
              </span>
            </div>
            <div class="rounded-xl border border-base-300 bg-base-100 px-3 py-2 text-sm">
              <span class="font-medium text-base-content">Unsupported cards:</span>
              <span class="text-base-content/70">
                {@readiness.facts.unsupported_card_count}
              </span>
            </div>
          </div>

          <div :if={playtest_blockers(@readiness) != []} class="mt-4 space-y-3">
            <article
              :for={blocker <- playtest_blockers(@readiness)}
              id={"playtest-readiness-blocker-#{playtest_blocker_dom_id(blocker)}"}
              class="rounded-xl border border-warning/40 bg-warning/10 px-3 py-3"
            >
              <div class="flex items-start justify-between gap-3">
                <div>
                  <p class="text-sm font-semibold text-base-content">
                    {playtest_blocker_label(blocker)}
                  </p>
                  <p class="mt-1 text-xs font-medium uppercase tracking-[0.16em] text-base-content/45">
                    {playtest_blocker_scope_text(blocker)}
                  </p>
                </div>
                <span class="badge badge-outline rounded-full px-2 py-2 text-xs">
                  {playtest_blocker_count_text(blocker)}
                </span>
              </div>
              <p class="mt-2 text-sm leading-6 text-base-content/70">{blocker.message}</p>
              <details :if={playtest_blocker_detail_items(blocker) != []} class="mt-3 text-sm">
                <summary class="cursor-pointer font-medium text-base-content">
                  Show details
                </summary>
                <ul class="mt-2 space-y-1 text-base-content/70">
                  <li :for={detail <- playtest_blocker_detail_items(blocker)}>{detail}</li>
                </ul>
              </details>
            </article>
          </div>
        </aside>
      </div>

      <.session_summary
        :if={commander_deck?(@deck) && @session_view}
        session_view={@session_view}
      />
    </section>
    """
  end

  attr :session_view, :map, required: true

  defp session_summary(assigns) do
    assigns =
      assigns
      |> assign(:table, assigns.session_view.table)
      |> assign(:human_player, human_player(assigns.session_view))
      |> assign(:opponents, opponent_players(assigns.session_view))
      |> assign(:turn_status, turn_status_text(assigns.session_view.table))

    ~H"""
    <div
      id="playtest-session-board"
      class="mt-6 rounded-3xl border border-base-300 bg-base-50 p-4 md:p-5"
    >
      <div class="flex flex-col gap-4 lg:flex-row lg:items-start lg:justify-between">
        <div class="space-y-2">
          <p class="text-xs font-semibold uppercase tracking-[0.24em] text-base-content/45">
            Active playtest
          </p>
          <h3 class="text-xl font-semibold text-base-content">Table state</h3>
          <p id="playtest-turn-status" class="text-sm leading-6 text-base-content/70">
            {@turn_status}
          </p>
        </div>

        <div
          id="playtest-session-started"
          class="rounded-2xl border border-success/40 bg-success/10 px-3 py-2 text-sm"
        >
          <span class="font-semibold text-base-content">Session started</span>
          <span class="text-base-content/70">
            - {String.capitalize(to_string(@session_view.status))} - Human seat {@session_view.player_id}
          </span>
        </div>
      </div>

      <div class="mt-5 grid gap-4 xl:grid-cols-[minmax(0,1fr)_22rem]">
        <div class="space-y-4">
          <section
            id="playtest-human-zones"
            class="rounded-2xl border border-base-300 bg-base-100 p-4"
          >
            <div class="flex flex-col gap-3 md:flex-row md:items-start md:justify-between">
              <div>
                <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/45">
                  Your seat
                </p>
                <h4 class="mt-1 text-lg font-semibold text-base-content">
                  {player_label(@human_player)}
                </h4>
              </div>
              <div class="flex flex-wrap gap-2 text-xs">
                <span class="badge badge-outline rounded-full px-3 py-3">
                  Life {player_life(@human_player)}
                </span>
                <span class="badge badge-outline rounded-full px-3 py-3">
                  Library {zone_count(@human_player, :library)}
                </span>
              </div>
            </div>

            <div class="mt-4 grid gap-3 lg:grid-cols-2 2xl:grid-cols-3">
              <.zone_panel
                id="playtest-human-command"
                title="Command zone"
                objects={zone_objects(@human_player, :command)}
                empty_text="No commander visible"
              />
              <.zone_panel
                id="playtest-human-hand"
                title="Hand"
                objects={zone_objects(@human_player, :hand)}
                empty_text="No cards in hand"
              />
              <.zone_panel
                id="playtest-human-battlefield"
                title="Battlefield"
                objects={zone_objects(@human_player, :battlefield)}
                empty_text="No permanents"
              />
              <.zone_panel
                id="playtest-human-graveyard"
                title="Graveyard"
                objects={zone_objects(@human_player, :graveyard)}
                empty_text="No cards"
              />
              <.zone_panel
                id="playtest-human-exile"
                title="Exile"
                objects={zone_objects(@human_player, :exile)}
                empty_text="No cards"
              />
            </div>
          </section>

          <section
            id="playtest-opponent-zones"
            class="grid gap-3 lg:grid-cols-3"
          >
            <article
              :for={opponent <- @opponents}
              id={"playtest-opponent-seat-#{player_dom_id(opponent)}"}
              class="rounded-2xl border border-base-300 bg-base-100 p-4"
            >
              <div class="flex items-start justify-between gap-3">
                <div>
                  <p class="text-xs font-semibold uppercase tracking-[0.16em] text-base-content/45">
                    AI opponent
                  </p>
                  <h4 class="mt-1 text-sm font-semibold text-base-content">
                    {player_label(opponent)}
                  </h4>
                </div>
                <span class="badge badge-outline rounded-full px-2 py-2 text-xs">
                  Life {player_life(opponent)}
                </span>
              </div>

              <div class="mt-3 grid gap-2 text-sm text-base-content/70">
                <p>Hand {zone_count(opponent, :hand)} hidden</p>
                <p>Library {zone_count(opponent, :library)}</p>
                <p>Graveyard {zone_count(opponent, :graveyard)}</p>
                <p>Exile {zone_count(opponent, :exile)}</p>
              </div>

              <div class="mt-3 space-y-3">
                <.compact_zone
                  title="Command"
                  objects={zone_objects(opponent, :command)}
                  empty_text="No commander visible"
                />
                <.compact_zone
                  title="Battlefield"
                  objects={zone_objects(opponent, :battlefield)}
                  empty_text="No permanents"
                />
              </div>
            </article>
          </section>
        </div>

        <aside class="space-y-4">
          <section
            id="playtest-legal-actions"
            class="rounded-2xl border border-base-300 bg-base-100 p-4"
          >
            <div class="flex items-start justify-between gap-3">
              <div>
                <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/45">
                  Legal actions
                </p>
                <h4 class="mt-1 text-lg font-semibold text-base-content">
                  {legal_action_count_text(@session_view.legal_actions)}
                </h4>
              </div>
              <span class="badge badge-outline rounded-full px-2 py-2 text-xs">
                Priority {@table.priority_player_id || "none"}
              </span>
            </div>

            <div
              :if={@session_view.legal_actions == []}
              class="mt-4 rounded-xl border border-dashed border-base-300 bg-base-50 p-4 text-sm text-base-content/65"
            >
              No human actions are currently available.
            </div>

            <div :if={@session_view.legal_actions != []} class="mt-4 space-y-2">
              <div :for={action <- @session_view.legal_actions}>
                <button
                  :if={action_choice_buttons(action) == []}
                  type="button"
                  id={playtest_action_dom_id(action)}
                  class={[
                    "w-full rounded-xl border border-base-300 bg-base-50 px-3 py-3 text-left transition hover:border-primary/50 hover:bg-base-100 disabled:cursor-not-allowed disabled:opacity-55",
                    !action_requires_input?(action) && "hover:shadow-sm"
                  ]}
                  disabled={action_requires_input?(action)}
                  phx-click="apply_playtest_action"
                  phx-value-action-id={map_value(action, :id)}
                >
                  <span class="block text-sm font-semibold text-base-content">
                    {action_label(action, @table)}
                  </span>
                  <span class="mt-1 block text-xs leading-5 text-base-content/60">
                    {action_detail(action, @table)}
                  </span>
                </button>

                <div
                  :if={action_choice_buttons(action) != []}
                  id={playtest_action_dom_id(action)}
                  class="rounded-xl border border-base-300 bg-base-50 px-3 py-3"
                >
                  <span class="block text-sm font-semibold text-base-content">
                    {action_label(action, @table)}
                  </span>
                  <span class="mt-1 block text-xs leading-5 text-base-content/60">
                    {action_detail(action, @table)}
                  </span>
                  <div class="mt-3 grid gap-2 sm:grid-cols-2">
                    <button
                      :for={choice <- action_choice_buttons(action)}
                      type="button"
                      id={playtest_action_choice_dom_id(action, choice)}
                      class="rounded-lg border border-base-300 bg-base-100 px-3 py-2 text-left text-xs font-semibold text-base-content transition hover:border-primary/50 hover:bg-primary/10"
                      phx-click="apply_playtest_action"
                      phx-value-action-id={map_value(action, :id)}
                      phx-value-scry-bottom={action_choice_scry_value(choice)}
                      phx-value-target-player-id={action_choice_target_player_id(choice)}
                      phx-value-target-object-id={action_choice_target_object_id(choice)}
                      phx-value-pay-life={action_choice_pay_life_value(choice)}
                      phx-value-x-value={action_choice_x_value(choice)}
                    >
                      {action_choice_label(choice)}
                    </button>
                  </div>
                </div>
              </div>
            </div>
          </section>

          <section id="playtest-stack" class="rounded-2xl border border-base-300 bg-base-100 p-4">
            <div class="flex items-start justify-between gap-3">
              <div>
                <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/45">
                  Stack
                </p>
                <h4 class="mt-1 text-lg font-semibold text-base-content">
                  {stack_count_text(@table.stack)}
                </h4>
              </div>
            </div>

            <div
              :if={stack_items(@table) == []}
              class="mt-4 rounded-xl border border-dashed border-base-300 bg-base-50 p-4 text-sm text-base-content/65"
            >
              Stack empty
            </div>

            <div :if={stack_items(@table) != []} class="mt-4 space-y-2">
              <article
                :for={item <- stack_items(@table)}
                class="rounded-xl border border-base-300 bg-base-50 px-3 py-2"
              >
                <p class="text-sm font-semibold text-base-content">{stack_item_label(item)}</p>
                <p
                  :if={stack_item_target_text(item, @table)}
                  class="mt-1 text-xs text-base-content/60"
                >
                  {stack_item_target_text(item, @table)}
                </p>
                <p class="mt-1 text-xs text-base-content/60">
                  Controller {map_value(item, :controller_id) || "unknown"}
                </p>
              </article>
            </div>
          </section>

          <section
            :if={@session_view.action_log != []}
            id="playtest-action-log"
            class="rounded-2xl border border-base-300 bg-base-100 p-4"
          >
            <p class="text-xs font-semibold uppercase tracking-[0.18em] text-base-content/45">
              Action log
            </p>
            <ol class="mt-3 space-y-2 text-sm text-base-content/70">
              <li :for={entry <- Enum.reverse(@session_view.action_log)}>
                {action_log_line(entry)}
              </li>
            </ol>
          </section>
        </aside>
      </div>
    </div>
    """
  end

  attr :id, :string, required: true
  attr :title, :string, required: true
  attr :objects, :list, required: true
  attr :empty_text, :string, required: true

  defp zone_panel(assigns) do
    ~H"""
    <section id={@id} class="rounded-xl border border-base-300 bg-base-50 p-3">
      <div class="flex items-center justify-between gap-3">
        <h5 class="text-sm font-semibold text-base-content">{@title}</h5>
        <span class="text-xs text-base-content/55">{length(@objects)}</span>
      </div>

      <div
        :if={@objects == []}
        class="mt-3 rounded-lg border border-dashed border-base-300 bg-base-100 px-3 py-4 text-sm text-base-content/60"
      >
        {@empty_text}
      </div>

      <div :if={@objects != []} class="mt-3 space-y-2">
        <article
          :for={object <- @objects}
          id={"playtest-object-#{dom_id_fragment(map_value(object, :id))}"}
          class="rounded-lg border border-base-300 bg-base-100 px-3 py-2"
        >
          <p class="truncate text-sm font-medium text-base-content">{object_name(object)}</p>
          <p :if={object_status(object)} class="mt-1 text-xs text-base-content/55">
            {object_status(object)}
          </p>
        </article>
      </div>
    </section>
    """
  end

  attr :title, :string, required: true
  attr :objects, :list, required: true
  attr :empty_text, :string, required: true

  defp compact_zone(assigns) do
    ~H"""
    <div>
      <div class="flex items-center justify-between gap-3 text-xs">
        <span class="font-semibold uppercase tracking-[0.14em] text-base-content/45">
          {@title}
        </span>
        <span class="text-base-content/55">{length(@objects)}</span>
      </div>

      <p :if={@objects == []} class="mt-1 text-sm text-base-content/60">{@empty_text}</p>

      <div :if={@objects != []} class="mt-2 space-y-1">
        <p
          :for={object <- @objects}
          class="truncate rounded-lg bg-base-50 px-2 py-1 text-sm font-medium text-base-content"
        >
          {object_name(object)}
        </p>
      </div>
    </div>
    """
  end

  defp human_player(session_view) do
    session_view
    |> ordered_players()
    |> Enum.find(&(map_value(&1, :id) == map_value(session_view, :player_id)))
  end

  defp opponent_players(session_view) do
    player_id = map_value(session_view, :player_id)

    session_view
    |> ordered_players()
    |> Enum.reject(&(map_value(&1, :id) == player_id))
  end

  defp ordered_players(session_view) do
    session_view
    |> map_value(:table)
    |> map_value(:players)
    |> case do
      players when is_map(players) -> Map.values(players)
      _players -> []
    end
    |> Enum.sort_by(&(map_value(&1, :seat_index) || 99))
  end

  defp player_label(nil), do: "Unknown seat"

  defp player_label(player) do
    seat_index = map_value(player, :seat_index)
    player_id = map_value(player, :id) || "unknown"

    case seat_index do
      index when is_integer(index) -> "Seat #{index + 1} (#{player_id})"
      _index -> player_id
    end
  end

  defp player_dom_id(player) do
    player
    |> map_value(:id)
    |> dom_id_fragment()
  end

  defp player_life(nil), do: "?"
  defp player_life(player), do: map_value(player, :life) || "?"

  defp zone_objects(nil, _zone), do: []

  defp zone_objects(player, zone) do
    player
    |> map_value(:zones)
    |> map_value(zone)
    |> case do
      objects when is_list(objects) -> objects
      _objects -> []
    end
  end

  defp zone_count(nil, _zone), do: 0

  defp zone_count(player, :library) do
    player |> map_value(:zones) |> map_value(:library_count) ||
      length(zone_objects(player, :library))
  end

  defp zone_count(player, :hand) do
    player |> map_value(:zones) |> map_value(:hand_count) ||
      length(zone_objects(player, :hand))
  end

  defp zone_count(player, zone), do: length(zone_objects(player, zone))

  defp object_name(object) do
    metadata = map_value(object, :metadata) || %{}
    capability = map_value(metadata, :capability) || %{}

    map_value(object, :name) ||
      map_value(metadata, :name) ||
      map_value(capability, :name) ||
      map_value(object, :card_id) ||
      "Unknown card"
  end

  defp object_status(object) do
    metadata = map_value(object, :metadata) || %{}

    [
      map_value(metadata, :type_line),
      map_value(object, :tapped?) && "Tapped",
      damage_text(map_value(object, :damage)),
      counters_text(map_value(object, :counters))
    ]
    |> Enum.reject(&blank_value?/1)
    |> case do
      [] -> nil
      parts -> Enum.join(parts, " - ")
    end
  end

  defp damage_text(damage) when is_integer(damage) and damage > 0, do: "#{damage} damage"
  defp damage_text(_damage), do: nil

  defp counters_text(counters) when is_map(counters) and map_size(counters) > 0 do
    "Counters #{map_size(counters)}"
  end

  defp counters_text(_counters), do: nil

  defp turn_status_text(table) do
    turn = map_value(table, :turn) || %{}
    turn_number = map_value(turn, :number) || "?"
    phase = turn |> map_value(:phase) |> humanize_value()
    step = turn |> map_value(:step) |> humanize_value()
    priority = map_value(table, :priority_player_id) || "none"

    "Turn #{turn_number} - #{phase} / #{step} - Priority #{priority}"
  end

  defp legal_action_count_text(actions) when is_list(actions) do
    case length(actions) do
      0 -> "No actions"
      1 -> "1 action"
      count -> "#{count} actions"
    end
  end

  defp legal_action_count_text(_actions), do: "No actions"

  defp playtest_action_dom_id(action) do
    "playtest-action-#{dom_id_fragment(map_value(action, :id) || map_value(action, :type))}"
  end

  defp playtest_action_choice_dom_id(action, choice) do
    "#{playtest_action_dom_id(action)}-#{dom_id_fragment(action_choice_label(choice))}"
  end

  defp action_requires_input?(action) do
    case map_value(action, :inputs) do
      inputs when is_list(inputs) and inputs != [] ->
        Enum.any?(inputs, &action_input_required?/1)

      _inputs ->
        action
        |> map_value(:input_keys)
        |> case do
          keys when is_list(keys) -> keys != []
          _keys -> false
        end
    end
  end

  defp action_input_required?(input) when is_map(input) do
    case Map.fetch(input, :required?) do
      {:ok, required?} -> required? != false
      :error -> Map.get(input, "required?") != false
    end
  end

  defp action_input_required?(_input), do: true

  defp action_choice_buttons(action) do
    case target_player_choice_buttons(action) do
      [] ->
        case target_object_choice_buttons(action) do
          [] ->
            action
            |> x_value_choice_buttons()
            |> maybe_scry_choice_buttons(action)
            |> maybe_pay_life_choice_buttons(action)

          choices ->
            choices
        end

      choices ->
        choices
    end
  end

  defp target_player_choice_buttons(action) do
    action
    |> target_player_input()
    |> tagged_choice_buttons(:target_player, &target_player_choice_option?/1)
  end

  defp target_object_choice_buttons(action) do
    action
    |> target_object_input()
    |> tagged_choice_buttons(:target_object, &target_object_choice_option?/1)
  end

  defp scry_choice_buttons(action) do
    action
    |> scry_bottom_input()
    |> tagged_choice_buttons(:scry, &scry_choice_option?/1)
  end

  defp x_value_choice_buttons(action) do
    action
    |> x_value_input()
    |> tagged_choice_buttons(:x_value, &x_value_choice_option?/1)
  end

  defp tagged_choice_buttons(nil, _choice_kind, _filter), do: []

  defp tagged_choice_buttons(input, choice_kind, filter) do
    input
    |> map_value(:options)
    |> case do
      options when is_list(options) ->
        options
        |> Enum.filter(filter)
        |> Enum.map(&Map.put(&1, :choice_kind, choice_kind))

      _options ->
        []
    end
  end

  defp maybe_scry_choice_buttons([], action), do: scry_choice_buttons(action)
  defp maybe_scry_choice_buttons(choices, _action), do: choices

  defp maybe_pay_life_choice_buttons([], action), do: pay_life_choice_buttons(action)
  defp maybe_pay_life_choice_buttons(choices, _action), do: choices

  defp pay_life_choice_buttons(action) do
    case pay_life_input(action) do
      nil ->
        []

      input ->
        input
        |> map_value(:options)
        |> case do
          options when is_list(options) ->
            options
            |> Enum.filter(&pay_life_choice_option?/1)
            |> Enum.map(&pay_life_choice/1)

          _options ->
            []
        end
    end
  end

  defp target_player_input(action) do
    if map_value(action, :type) in [:pass_priority, "pass_priority"],
      do: find_target_player_input(map_value(action, :inputs))
  end

  defp find_target_player_input(inputs) when is_list(inputs),
    do: Enum.find(inputs, &target_player_input?/1)

  defp find_target_player_input(_inputs), do: nil

  defp target_player_input?(input) do
    map_value(input, :key) in [:target_player_id, "target_player_id"] and
      action_input_required?(input)
  end

  defp target_object_input(action) do
    if map_value(action, :type) in [:activate_ability, "activate_ability"],
      do: find_target_object_input(map_value(action, :inputs))
  end

  defp find_target_object_input(inputs) when is_list(inputs),
    do: Enum.find(inputs, &target_object_input?/1)

  defp find_target_object_input(_inputs), do: nil

  defp target_object_input?(input) do
    map_value(input, :key) in [:target_object_id, "target_object_id"] and
      action_input_required?(input)
  end

  defp scry_bottom_input(action) do
    if map_value(action, :type) in [:pass_priority, "pass_priority"],
      do: find_scry_bottom_input(map_value(action, :inputs))
  end

  defp find_scry_bottom_input(inputs) when is_list(inputs),
    do: Enum.find(inputs, &scry_bottom_input?/1)

  defp find_scry_bottom_input(_inputs), do: nil

  defp scry_bottom_input?(input) do
    map_value(input, :key) in [:scry_bottom, "scry_bottom"] and !action_input_required?(input)
  end

  defp pay_life_input(action) do
    if map_value(action, :type) in [:play_land, "play_land"],
      do: find_pay_life_input(map_value(action, :inputs))
  end

  defp find_pay_life_input(inputs) when is_list(inputs),
    do: Enum.find(inputs, &pay_life_input?/1)

  defp find_pay_life_input(_inputs), do: nil

  defp pay_life_input?(input) do
    map_value(input, :key) in [:pay_life, "pay_life"] and !action_input_required?(input)
  end

  defp x_value_input(action) do
    if map_value(action, :type) in [:cast_spell, "cast_spell"],
      do: find_x_value_input(map_value(action, :inputs))
  end

  defp find_x_value_input(inputs) when is_list(inputs),
    do: Enum.find(inputs, &x_value_input?/1)

  defp find_x_value_input(_inputs), do: nil

  defp x_value_input?(input) do
    map_value(input, :key) in [:x_value, "x_value"] and action_input_required?(input)
  end

  defp scry_choice_option?(choice) when is_map(choice), do: is_boolean(map_value(choice, :value))
  defp scry_choice_option?(_choice), do: false

  defp x_value_choice_option?(choice) when is_map(choice) do
    case map_value(choice, :value) do
      value when is_integer(value) and value >= 0 -> true
      _value -> false
    end
  end

  defp x_value_choice_option?(_choice), do: false

  defp pay_life_choice_option?(choice) when is_boolean(choice), do: true

  defp pay_life_choice_option?(choice) when is_map(choice),
    do: is_boolean(map_value(choice, :value))

  defp pay_life_choice_option?(_choice), do: false

  defp pay_life_choice(choice) when is_boolean(choice),
    do: %{choice_kind: :pay_life, value: choice}

  defp pay_life_choice(choice) when is_map(choice) do
    %{choice_kind: :pay_life, value: map_value(choice, :value)}
  end

  defp target_player_choice_option?(choice) when is_map(choice),
    do: is_binary(map_value(choice, :id) || map_value(choice, :value))

  defp target_player_choice_option?(_choice), do: false

  defp target_object_choice_option?(choice) when is_map(choice),
    do: is_binary(map_value(choice, :id) || map_value(choice, :value))

  defp target_object_choice_option?(_choice), do: false

  defp action_choice_label(choice) do
    case map_value(choice, :choice_kind) do
      :target_player ->
        target_player_choice_label(choice)

      :target_object ->
        target_object_choice_label(choice)

      :pay_life ->
        if map_value(choice, :value), do: "Pay 2 life", else: "Enter tapped"

      :x_value ->
        "X = #{map_value(choice, :value)}"

      _kind ->
        map_value(choice, :label) ||
          if map_value(choice, :value), do: "Put on bottom", else: "Keep on top"
    end
  end

  defp target_player_choice_label(choice) do
    player_label =
      map_value(choice, :label) || map_value(choice, :id) || map_value(choice, :value)

    graveyard_count = map_value(choice, :graveyard_count)

    if is_integer(graveyard_count) do
      "Target #{player_label} - graveyard #{graveyard_count}"
    else
      "Target #{player_label}"
    end
  end

  defp target_object_choice_label(choice) do
    name = map_value(choice, :name) || map_value(choice, :label) || map_value(choice, :id)
    tapped? = map_value(choice, :tapped?)

    if tapped? do
      "Target #{name} - tapped"
    else
      "Target #{name}"
    end
  end

  defp action_choice_scry_value(choice) do
    if map_value(choice, :choice_kind) == :scry do
      if map_value(choice, :value), do: "true", else: "false"
    end
  end

  defp action_choice_target_player_id(choice) do
    if map_value(choice, :choice_kind) == :target_player do
      map_value(choice, :id) || map_value(choice, :value)
    end
  end

  defp action_choice_target_object_id(choice) do
    if map_value(choice, :choice_kind) == :target_object do
      map_value(choice, :id) || map_value(choice, :value)
    end
  end

  defp action_choice_pay_life_value(choice) do
    if map_value(choice, :choice_kind) == :pay_life do
      if map_value(choice, :value), do: "true", else: "false"
    end
  end

  defp action_choice_x_value(choice) do
    if map_value(choice, :choice_kind) == :x_value do
      choice
      |> map_value(:value)
      |> to_string()
    end
  end

  defp action_label(action, table) do
    action
    |> map_value(:type)
    |> action_label_for_type(action, table)
  end

  defp action_label_for_type(:keep_hand, _action, _table), do: "Keep hand"
  defp action_label_for_type(:mulligan, _action, _table), do: "Take mulligan"
  defp action_label_for_type(:bottom_hand, _action, _table), do: "Bottom cards"
  defp action_label_for_type(:pass_priority, _action, _table), do: "Pass priority"
  defp action_label_for_type(:draw, _action, _table), do: "Draw card"

  defp action_label_for_type(:play_land, action, table),
    do: "Play #{action_object_name(action, table)}"

  defp action_label_for_type(:cast_spell, action, table),
    do: "Cast #{action_object_name(action, table)}"

  defp action_label_for_type(:cast_commander, action, table),
    do: "Cast #{action_object_name(action, table)}"

  defp action_label_for_type(:activate_mana_ability, action, table),
    do: "Activate #{action_object_name(action, table)}"

  defp action_label_for_type(:declare_attackers, _action, _table), do: "Declare attackers"
  defp action_label_for_type(:declare_blockers, _action, _table), do: "Declare blockers"
  defp action_label_for_type(:move_to_combat, _action, _table), do: "Move to combat"
  defp action_label_for_type(:move_to_next_phase, _action, _table), do: "Move to next phase"
  defp action_label_for_type(type, _action, _table), do: humanize_value(type)

  defp action_detail(action, table) do
    input_keys = required_action_input_keys(action)
    target_text = action_target_text(action, table)
    choice_buttons = action_choice_buttons(action)

    cond do
      choice_buttons != [] ->
        action_choice_detail(choice_buttons)

      input_keys != [] ->
        "Needs #{Enum.map_join(input_keys, ", ", &humanize_value/1)} before it can be applied."

      target_text ->
        target_text

      map_value(action, :type) == :keep_hand ->
        "Confirm this opening hand."

      map_value(action, :type) == :mulligan ->
        "Shuffle this hand away and draw a new hand."

      map_value(action, :type) == :pass_priority ->
        "Yield priority with the current stack state."

      true ->
        action
        |> map_value(:args)
        |> action_args_detail()
    end
  end

  defp action_choice_detail([choice | _rest]) do
    case map_value(choice, :choice_kind) do
      :target_player -> "Choose a target player."
      :target_object -> "Choose a target permanent."
      :scry -> "Resolve scry 1."
      :pay_life -> "Choose shock-land entry."
      _kind -> "Choose how to apply this action."
    end
  end

  defp action_object_name(action, table) do
    map_value(action, :object_name) ||
      action
      |> action_object_id()
      |> object_name_by_id(table)
  end

  defp action_object_id(action) do
    args_object_id = action |> map_value(:args) |> map_value(:object_id)

    args_object_id ||
      action
      |> map_value(:id)
      |> object_id_from_action_id(map_value(action, :type))
  end

  defp object_id_from_action_id("play_land:" <> object_id, _type), do: object_id

  defp object_id_from_action_id("activate_mana:" <> rest, _type) do
    rest
    |> String.split(":")
    |> case do
      [player_id, zone, index | _rest] -> Enum.join([player_id, zone, index], ":")
      _parts -> nil
    end
  end

  defp object_id_from_action_id(action_id, :cast_spell) when is_binary(action_id) do
    action_id
    |> String.split(":")
    |> case do
      ["cast", player_id, zone, index | _rest] ->
        Enum.join([player_id, zone, index], ":")

      ["cast_commander", player_id, zone, index | _rest] ->
        Enum.join([player_id, zone, index], ":")

      _parts ->
        nil
    end
  end

  defp object_id_from_action_id(action_id, "cast_spell") when is_binary(action_id) do
    object_id_from_action_id(action_id, :cast_spell)
  end

  defp object_id_from_action_id(_action_id, _type), do: nil

  defp action_target_text(action, table) do
    action
    |> map_value(:args)
    |> map_value(:targets)
    |> first_target()
    |> target_text(table)
  end

  defp first_target([target | _rest]), do: target
  defp first_target(_targets), do: nil

  defp target_text(nil, _table), do: nil

  defp target_text(target, table) do
    case map_value(target, :type) do
      :player -> "Target player #{target_player_label(table, map_value(target, :id))}"
      "player" -> "Target player #{target_player_label(table, map_value(target, :id))}"
      :object -> "Target #{object_name_by_id(table, map_value(target, :id))}"
      "object" -> "Target #{object_name_by_id(table, map_value(target, :id))}"
      :stack_item -> "Target spell #{stack_item_name_by_id(table, map_value(target, :id))}"
      "stack_item" -> "Target spell #{stack_item_name_by_id(table, map_value(target, :id))}"
      _type -> "Target #{map_value(target, :id) || "unknown"}"
    end
  end

  defp action_args_detail(args) when is_map(args) and map_size(args) > 0 do
    Enum.map_join(args, ", ", fn {key, value} -> "#{humanize_value(key)} #{value}" end)
  end

  defp action_args_detail(_args), do: "Apply this legal action."

  defp stack_items(table) do
    case map_value(table, :stack) do
      items when is_list(items) -> items
      _items -> []
    end
  end

  defp stack_count_text(items) when is_list(items) do
    case length(items) do
      0 -> "Empty"
      1 -> "1 item"
      count -> "#{count} items"
    end
  end

  defp stack_count_text(_items), do: "Empty"

  defp stack_item_label(item) do
    object = map_value(item, :object)

    cond do
      object -> object_name(object)
      map_value(item, :type) -> humanize_value(map_value(item, :type))
      true -> "Stack item"
    end
  end

  defp stack_item_target_text(item, table) do
    item
    |> map_value(:targets)
    |> first_target()
    |> target_text(table)
  end

  defp object_name_by_id(table, object_id) when is_binary(object_id) do
    table
    |> table_players()
    |> Enum.flat_map(fn player ->
      [:command, :hand, :battlefield, :graveyard, :exile]
      |> Enum.flat_map(&zone_objects(player, &1))
    end)
    |> Enum.find(&(map_value(&1, :id) == object_id))
    |> case do
      nil -> object_id
      object -> object_name(object)
    end
  end

  defp object_name_by_id(_table, _object_id), do: "Unknown card"

  defp stack_item_name_by_id(table, stack_item_id) when is_binary(stack_item_id) do
    table
    |> stack_items()
    |> Enum.find(&(map_value(&1, :id) == stack_item_id))
    |> case do
      nil -> stack_item_id
      item -> stack_item_label(item)
    end
  end

  defp stack_item_name_by_id(_table, _stack_item_id), do: "Unknown spell"

  defp target_player_label(table, player_id) when is_binary(player_id) do
    table
    |> table_players()
    |> Enum.find(&(map_value(&1, :id) == player_id))
    |> case do
      nil -> player_id
      player -> player_label(player)
    end
  end

  defp target_player_label(_table, _player_id), do: "unknown"

  defp table_players(table) do
    table
    |> map_value(:players)
    |> case do
      players when is_map(players) -> Map.values(players)
      _players -> []
    end
  end

  defp action_log_line(entry) do
    actor = map_value(entry, :player_id) || "unknown"
    action = map_value(entry, :action_type) |> humanize_value()
    public = map_value(entry, :public) || %{}
    result = public |> map_value(:result) |> humanize_value()
    reason = map_value(public, :reason)

    if reason do
      "#{actor} #{action} - #{result} (#{humanize_value(reason)})"
    else
      "#{actor} #{action} - #{result}"
    end
  end

  defp humanize_value(nil), do: "Unknown"

  defp humanize_value(value) do
    value
    |> to_string()
    |> String.replace("_", " ")
    |> String.replace("-", " ")
    |> String.capitalize()
  end

  defp dom_id_fragment(nil), do: "unknown"

  defp dom_id_fragment(value) do
    value
    |> to_string()
    |> String.downcase()
    |> String.replace(~r/[^a-z0-9]+/, "-")
    |> String.trim("-")
    |> case do
      "" -> "unknown"
      fragment -> fragment
    end
  end

  defp blank_value?(nil), do: true
  defp blank_value?(false), do: true
  defp blank_value?(""), do: true
  defp blank_value?(_value), do: false

  defp playtest_selection_count_text(3), do: "3 / 3 opponents selected"
  defp playtest_selection_count_text(count), do: "#{count} / 3 opponents selected"

  defp playtest_start_enabled?(
         %{format: :commander},
         selected_opponent_ids,
         %PlaytestReadiness{ready?: true}
       ) do
    length(selected_opponent_ids) == 3
  end

  defp playtest_start_enabled?(_deck, _selected_opponent_ids, _readiness), do: false

  defp playtest_status_label(%{format: format}, _count, _readiness)
       when format != :commander,
       do: "Commander only"

  defp playtest_status_label(_deck, _count, %PlaytestReadiness{ready?: true}), do: "Ready"
  defp playtest_status_label(_deck, 3, %PlaytestReadiness{}), do: "Blocked"
  defp playtest_status_label(_deck, _count, _readiness), do: "Select opponents"

  defp playtest_status_class(_deck, _count, %PlaytestReadiness{ready?: true}),
    do: "badge badge-success whitespace-nowrap rounded-full px-3 py-3 text-xs font-medium"

  defp playtest_status_class(_deck, 3, %PlaytestReadiness{}),
    do: "badge badge-error whitespace-nowrap rounded-full px-3 py-3 text-xs font-medium"

  defp playtest_status_class(_deck, _count, _readiness),
    do: "badge badge-outline whitespace-nowrap rounded-full px-3 py-3 text-xs font-medium"

  defp playtest_opponent_selected?(candidate, selected_opponent_ids) do
    candidate.id in selected_opponent_ids
  end

  defp playtest_opponent_candidate_class(candidate, selected_opponent_ids) do
    selected? = playtest_opponent_selected?(candidate, selected_opponent_ids)

    [
      "min-w-0 max-w-full overflow-hidden rounded-2xl border bg-base-50 p-4 text-left transition hover:border-primary/50 hover:bg-base-100 focus-visible:border-primary/50 disabled:cursor-not-allowed disabled:opacity-45",
      selected? && "border-primary/60 shadow-sm",
      !selected? && "border-base-300"
    ]
  end

  defp playtest_readiness_title(_count, %PlaytestReadiness{ready?: true}) do
    "All selected decks are ready"
  end

  defp playtest_readiness_title(3, %PlaytestReadiness{}), do: "Selected table is blocked"
  defp playtest_readiness_title(_count, _readiness), do: "Waiting for three opponents"

  defp playtest_readiness_summary(_count, %PlaytestReadiness{ready?: true}) do
    "The selected four-deck table can start a deterministic Commander playtest."
  end

  defp playtest_readiness_summary(3, %PlaytestReadiness{}) do
    "Resolve the grouped blockers before starting. Unsupported cards are not approximated."
  end

  defp playtest_readiness_summary(_count, _readiness) do
    "Select exactly three opponent decks to check the full table."
  end

  defp playtest_readiness_badge_label(_count, %PlaytestReadiness{ready?: true}), do: "Ready"
  defp playtest_readiness_badge_label(3, %PlaytestReadiness{}), do: "Blocked"
  defp playtest_readiness_badge_label(_count, _readiness), do: "Not checked"

  defp playtest_readiness_badge_class(_count, %PlaytestReadiness{ready?: true}),
    do: "badge badge-success whitespace-nowrap rounded-full px-3 py-3 text-xs font-medium"

  defp playtest_readiness_badge_class(3, %PlaytestReadiness{}),
    do: "badge badge-error whitespace-nowrap rounded-full px-3 py-3 text-xs font-medium"

  defp playtest_readiness_badge_class(_count, _readiness),
    do: "badge badge-outline whitespace-nowrap rounded-full px-3 py-3 text-xs font-medium"

  defp playtest_fact_status(nil), do: "Missing"
  defp playtest_fact_status(status) when is_binary(status), do: String.capitalize(status)
  defp playtest_fact_status(status), do: status |> to_string() |> String.capitalize()

  defp playtest_blockers(%PlaytestReadiness{blockers: blockers}) do
    Enum.sort_by(blockers, fn blocker ->
      {playtest_blocker_scope_order(blocker), blocker.deck_name || "", to_string(blocker.code)}
    end)
  end

  defp playtest_blockers(_readiness), do: []

  defp playtest_blocker_scope_order(%{scope: :table}), do: 0
  defp playtest_blocker_scope_order(%{scope: :deck}), do: 1
  defp playtest_blocker_scope_order(_blocker), do: 99

  defp playtest_blocker_dom_id(blocker) do
    [blocker.scope, blocker.deck_id, blocker.code]
    |> Enum.reject(&is_nil/1)
    |> Enum.join("-")
    |> String.downcase()
    |> String.replace(~r/[^a-z0-9]+/, "-")
    |> String.trim("-")
  end

  defp playtest_blocker_label(%{code: :ruleset_missing}), do: "Ruleset missing"
  defp playtest_blocker_label(%{code: :ruleset_incomplete}), do: "Ruleset incomplete"
  defp playtest_blocker_label(%{code: :banlist_snapshot_missing}), do: "Banlist missing"
  defp playtest_blocker_label(%{code: :banlist_snapshot_incomplete}), do: "Banlist incomplete"
  defp playtest_blocker_label(%{code: :banlist_unresolved_entries}), do: "Banlist unresolved"
  defp playtest_blocker_label(%{code: :catalog_insufficient}), do: "Catalog insufficient"
  defp playtest_blocker_label(%{code: :commander_missing}), do: "Commander missing"
  defp playtest_blocker_label(%{code: :invalid_deck_size}), do: "Deck size"
  defp playtest_blocker_label(%{code: :sideboard_not_allowed}), do: "Sideboard"
  defp playtest_blocker_label(%{code: :commander_not_eligible}), do: "Commander eligibility"
  defp playtest_blocker_label(%{code: :commander_catalog_missing}), do: "Commander catalog"
  defp playtest_blocker_label(%{code: :commander_pair_not_supported}), do: "Commander pairing"
  defp playtest_blocker_label(%{code: :commander_in_deck_entries}), do: "Commander entry"
  defp playtest_blocker_label(%{code: :singleton_violation}), do: "Singleton"
  defp playtest_blocker_label(%{code: :color_identity_violation}), do: "Color identity"
  defp playtest_blocker_label(%{code: :basic_land_color_violation}), do: "Basic land color"
  defp playtest_blocker_label(%{code: :commander_legality_violation}), do: "Commander legality"
  defp playtest_blocker_label(%{code: :commander_legality_unavailable}), do: "Commander legality"
  defp playtest_blocker_label(%{code: :banlist_violation}), do: "Banlist violation"
  defp playtest_blocker_label(%{code: :unsupported_card_capabilities}), do: "Unsupported cards"

  defp playtest_blocker_label(%{code: code}) do
    code
    |> to_string()
    |> String.replace("_", " ")
    |> String.capitalize()
  end

  defp playtest_blocker_scope_text(%{scope: :table}), do: "Table inputs"

  defp playtest_blocker_scope_text(%{deck_name: deck_name}) when is_binary(deck_name),
    do: deck_name

  defp playtest_blocker_scope_text(_blocker), do: "Selected deck"

  defp playtest_blocker_count_text(%{count: 1}), do: "1"
  defp playtest_blocker_count_text(%{count: count}), do: Integer.to_string(count)

  defp playtest_blocker_detail_items(%{details: details}) when is_map(details) do
    cards = map_value(details, :cards) || []
    issues = map_value(details, :issues) || []

    cond do
      cards != [] -> Enum.map(cards, &playtest_card_detail/1)
      issues != [] -> Enum.map(issues, &playtest_issue_detail/1)
      true -> []
    end
  end

  defp playtest_blocker_detail_items(_blocker), do: []

  defp playtest_card_detail(card) when is_map(card) do
    name = map_value(card, :name) || map_value(card, :oracle_card_id) || "Unknown card"
    reasons = map_value(card, :reasons) || []

    case reasons do
      [] -> to_string(name)
      reasons -> "#{name} (#{Enum.map_join(reasons, ", ", &playtest_reason_label/1)})"
    end
  end

  defp playtest_card_detail(card), do: to_string(card)

  defp playtest_issue_detail(issue) when is_map(issue) do
    cond do
      is_binary(map_value(issue, :name)) ->
        map_value(issue, :name)

      is_binary(map_value(issue, :oracle_card_id)) ->
        "Oracle card #{map_value(issue, :oracle_card_id)}"

      true ->
        "Commander construction issue"
    end
  end

  defp playtest_issue_detail(issue), do: to_string(issue)

  defp playtest_reason_label(reason) do
    reason
    |> to_string()
    |> String.replace("_", " ")
  end

  defp map_value(nil, _key), do: nil
  defp map_value(%_struct{} = map, key), do: Map.get(map, key)

  defp map_value(map, key) when is_map(map) do
    case Map.fetch(map, key) do
      {:ok, value} -> value
      :error -> Map.get(map, to_string(key))
    end
  end

  defp required_action_input_keys(action) do
    case map_value(action, :inputs) do
      inputs when is_list(inputs) and inputs != [] ->
        inputs
        |> Enum.filter(&action_input_required?/1)
        |> Enum.map(&map_value(&1, :key))
        |> Enum.reject(&is_nil/1)

      _inputs ->
        action
        |> map_value(:input_keys)
        |> case do
          keys when is_list(keys) -> keys
          _keys -> []
        end
    end
  end

  defp commander_deck?(%{format: :commander}), do: true
  defp commander_deck?(_deck), do: false
end
