defmodule Grimoire.Decks.Playtest.SessionState do
  @moduledoc """
  In-memory playtest session boundary.

  The raw rules-engine game is retained only inside this struct. Callers should
  use `player_view/2`, `public_view/1`, or `ai_decision_context/2` instead of
  placing the struct itself in rendered assigns.
  """

  alias Grimoire.Decks.Playtest.ActionLogEntry
  alias Grimoire.Decks.Playtest.OpponentPolicy
  alias Grimoire.Decks.Playtest.OpponentPolicy.Decision
  alias Grimoire.Decks.PlaytestSession
  alias Grimoire.Mtg.Rules

  alias Grimoire.Mtg.Rules.{
    Action,
    ActionInput,
    ActivationCostRequest,
    CostRequest,
    Game,
    SnapshotBundle
  }

  @enforce_keys [:session, :game]
  defstruct [:session, :game, status: :waiting, action_log: []]

  @doc """
  Starts an in-memory session from deterministic playtest inputs.
  """
  def new(%PlaytestSession{} = session) do
    with {:ok, %Game{} = game} <-
           Rules.new_game(
             session.snapshot_bundle,
             :commander,
             session.seats,
             session.request.seed
           ) do
      {:ok, %__MODULE__{session: session, game: game, status: game.status}}
    end
  end

  @doc """
  Appends a redactable action-log entry without mutating the engine game.
  """
  def append_action_log(%__MODULE__{} = state, attrs) when is_map(attrs) do
    entry = ActionLogEntry.new(length(state.action_log), attrs)
    %{state | action_log: state.action_log ++ [entry]}
  end

  @doc """
  Applies a human action by current legal action ID.

  This is the session-level safe path for browser-originated actions. It rejects
  non-human seats and stale selected-deck fingerprints before delegating action
  identity, state-hash, and caller-input validation to the rules engine.
  """
  def apply_human_action(
        %__MODULE__{} = state,
        player_id,
        action_id,
        expected_state_hash,
        input_args \\ %{},
        opts \\ []
      )
      when is_binary(player_id) and is_binary(action_id) and is_binary(expected_state_hash) and
             is_map(input_args) do
    with :ok <- ensure_session_actionable(state),
         :ok <- ensure_human_seat(state, player_id),
         :ok <-
           ensure_selected_decks_fresh(
             state,
             Keyword.get(opts, :deck_fingerprints, state.session.deck_fingerprints)
           ) do
      apply_current_human_action(state, player_id, action_id, expected_state_hash, input_args)
    else
      {:error, {:stale_selected_decks, stale_deck_ids}} ->
        {:error, {:stale_selected_decks, stale_deck_ids}, %{state | status: :stale}}

      {:error, reason} ->
        {:error, reason}
    end
  end

  defp ensure_session_actionable(%__MODULE__{status: :stale}),
    do: {:error, :stale_playtest_session}

  defp ensure_session_actionable(%__MODULE__{}), do: :ok

  @doc """
  Returns a public read model with all hidden zones redacted.
  """
  def public_view(%__MODULE__{} = state) do
    %{
      status: state.status,
      session_fingerprint: state.session.fingerprint,
      snapshot_digest: SnapshotBundle.digest(state.session.snapshot_bundle),
      table: Rules.view(state.game, :public),
      action_log: Enum.map(state.action_log, &ActionLogEntry.view(&1, nil))
    }
  end

  @doc """
  Returns a viewer-scoped read model for one player.
  """
  def player_view(%__MODULE__{} = state, player_id) when is_binary(player_id) do
    %{
      status: state.status,
      session_fingerprint: state.session.fingerprint,
      player_id: player_id,
      table: Rules.view(state.game, player_id),
      legal_actions:
        state.game
        |> Rules.legal_actions(player_id, player_id)
        |> Enum.map(&action_view(&1, state.game)),
      action_log: Enum.map(state.action_log, &ActionLogEntry.view(&1, player_id))
    }
  end

  @doc """
  Returns the redacted input shape an AI policy may inspect for one seat.
  """
  def ai_decision_context(%__MODULE__{} = state, player_id) when is_binary(player_id) do
    with :ok <- ensure_ai_seat(state, player_id) do
      {:ok,
       %{
         player_id: player_id,
         session_fingerprint: state.session.fingerprint,
         seed: state.session.request.seed,
         policy_settings: state.session.request.policy_settings,
         table: Rules.view(state.game, player_id),
         legal_actions:
           state.game
           |> Rules.legal_actions(player_id, player_id)
           |> Enum.map(&action_view(&1, state.game)),
         action_log: Enum.map(state.action_log, &ActionLogEntry.view(&1, player_id))
       }}
    end
  end

  @doc """
  Chooses one deterministic AI action for an AI-controlled seat.
  """
  def ai_decision(%__MODULE__{} = state, player_id, policy \\ OpponentPolicy) do
    with {:ok, context} <- ai_decision_context(state, player_id) do
      policy.choose_action(context)
    end
  end

  @doc """
  Advances AI seats until the next human choice, terminal state, or budget stop.
  """
  def advance_ai_until_human_choice(%__MODULE__{} = state, opts \\ []) do
    max_steps = Keyword.get(opts, :max_steps, 25)
    policy = Keyword.get(opts, :policy, OpponentPolicy)

    advance_ai_until_human_choice(state, policy, max_steps, 0)
  end

  @doc """
  Replays a session action log from the original deterministic session inputs.
  """
  def replay_action_log(%PlaytestSession{} = session, action_log) when is_list(action_log) do
    with {:ok, %__MODULE__{} = state} <- new(session) do
      Enum.reduce_while(action_log, {:ok, state}, &replay_action_log_entry/2)
    end
  end

  defp replay_action_log_entry(%ActionLogEntry{} = entry, {:ok, %__MODULE__{} = state}) do
    case replay_engine_action(state, entry) do
      {:ok, %Game{} = game} -> continue_replay_if_hash_matches(state, entry, game)
      {:error, reason} -> {:halt, {:error, {:replay_action_failed, entry.index, reason}}}
    end
  end

  defp replay_engine_action(%__MODULE__{} = state, %ActionLogEntry{} = entry) do
    Rules.apply_legal_action(
      state.game,
      entry.player_id,
      entry.player_id,
      entry.action_id,
      entry.state_hash_before,
      entry.engine_input
    )
  end

  defp continue_replay_if_hash_matches(%__MODULE__{} = state, %ActionLogEntry{} = entry, game) do
    if game.state_hash == entry.state_hash_after do
      {:cont,
       {:ok, %{state | game: game, status: game.status, action_log: state.action_log ++ [entry]}}}
    else
      {:halt, {:error, {:replay_state_hash_mismatch, entry.index}}}
    end
  end

  defp ensure_ai_seat(%__MODULE__{} = state, player_id) do
    case Enum.find(state.session.seats, &(&1.player_id == player_id)) do
      %{controller: :ai} -> :ok
      %{controller: :human} -> {:error, :not_ai_seat}
      nil -> {:error, :unknown_ai_seat}
    end
  end

  defp ensure_human_seat(%__MODULE__{} = state, player_id) do
    case Enum.find(state.session.seats, &(&1.player_id == player_id)) do
      %{controller: :human} -> :ok
      %{controller: :ai} -> {:error, :not_human_seat}
      nil -> {:error, :unknown_human_seat}
    end
  end

  defp ensure_selected_decks_fresh(%__MODULE__{} = state, deck_fingerprints)
       when is_map(deck_fingerprints) do
    stale_deck_ids =
      state.session.deck_fingerprints
      |> Enum.filter(fn {deck_id, fingerprint} ->
        Map.get(deck_fingerprints, deck_id) != fingerprint
      end)
      |> Enum.map(fn {deck_id, _fingerprint} -> deck_id end)
      |> Enum.sort()

    case stale_deck_ids do
      [] -> :ok
      stale_deck_ids -> {:error, {:stale_selected_decks, stale_deck_ids}}
    end
  end

  defp ensure_selected_decks_fresh(%__MODULE__{}, _deck_fingerprints) do
    {:error, {:stale_selected_decks, []}}
  end

  defp apply_current_human_action(state, player_id, action_id, expected_state_hash, input_args) do
    legal_action =
      state.game
      |> Rules.legal_actions(player_id, player_id)
      |> Enum.find(&(&1.id == action_id))

    case Rules.apply_legal_action(
           state.game,
           player_id,
           player_id,
           action_id,
           expected_state_hash,
           input_args
         ) do
      {:ok, %Game{} = game} ->
        state =
          %{state | game: game, status: game.status}
          |> append_action_log(%{
            player_id: player_id,
            action_id: action_id,
            action_type: action_type(legal_action),
            state_hash_before: state.game.state_hash,
            state_hash_after: game.state_hash,
            engine_input: input_args,
            public: %{result: :applied}
          })

        {:ok, state}

      {:error, reason} ->
        {:error, reason}
    end
  end

  defp action_type(%Action{type: type}), do: type
  defp action_type(nil), do: :unknown

  defp advance_ai_until_human_choice(%__MODULE__{} = state, _policy, max_steps, steps)
       when steps >= max_steps do
    {:ok, state, %{stop_reason: :budget_exhausted, steps: steps}}
  end

  defp advance_ai_until_human_choice(
         %__MODULE__{status: status} = state,
         _policy,
         _max_steps,
         steps
       )
       when status != :waiting do
    {:ok, state, %{stop_reason: :game_over, steps: steps}}
  end

  defp advance_ai_until_human_choice(%__MODULE__{} = state, policy, max_steps, steps) do
    case current_choice(state) do
      nil ->
        {:ok, state, %{stop_reason: :no_legal_actions, steps: steps}}

      %{controller: :human} ->
        {:ok, state, %{stop_reason: :human_choice, steps: steps}}

      %{controller: :ai, player_id: player_id, legal_actions: legal_actions} ->
        with {:ok, %Decision{} = decision} <- ai_decision(state, player_id, policy),
             :ok <- ensure_decision_input_complete(decision, legal_actions),
             {:ok, state} <- apply_ai_decision(state, player_id, decision) do
          advance_ai_until_human_choice(state, policy, max_steps, steps + 1)
        else
          {:error, reason} -> {:error, {:ai_advance_failed, player_id, reason}}
        end
    end
  end

  defp current_choice(%__MODULE__{} = state) do
    Enum.find_value(state.session.seats, fn seat ->
      legal_actions = Rules.legal_actions(state.game, seat.player_id, seat.player_id)

      if legal_actions == [] do
        nil
      else
        Map.put(seat, :legal_actions, Enum.map(legal_actions, &action_view(&1, state.game)))
      end
    end)
  end

  defp ensure_decision_input_complete(%Decision{} = decision, legal_actions) do
    legal_action = Enum.find(legal_actions, &(&1.id == decision.action_id))
    input_keys = required_input_keys(legal_action)
    provided_keys = Map.keys(decision.input_args || %{})

    if Enum.all?(input_keys, &input_provided?(&1, provided_keys)) do
      :ok
    else
      {:error, :ai_action_input_required}
    end
  end

  defp required_input_keys(nil), do: []

  defp required_input_keys(legal_action) do
    inputs = Map.get(legal_action, :inputs) || Map.get(legal_action, "inputs") || []

    if inputs == [] do
      Map.get(legal_action, :input_keys) || Map.get(legal_action, "input_keys") || []
    else
      inputs
      |> Enum.filter(&input_required?/1)
      |> Enum.map(&input_key/1)
      |> Enum.reject(&is_nil/1)
    end
  end

  defp input_required?(input) when is_map(input),
    do: Map.get(input, :required?, Map.get(input, "required?", true))

  defp input_required?(_input), do: true

  defp input_key(input) when is_map(input), do: Map.get(input, :key) || Map.get(input, "key")
  defp input_key(_input), do: nil

  defp input_provided?(key, provided_keys) when is_atom(key) do
    key in provided_keys or Atom.to_string(key) in provided_keys
  end

  defp input_provided?(key, provided_keys) when is_binary(key) do
    key in provided_keys or Enum.any?(provided_keys, &(is_atom(&1) and Atom.to_string(&1) == key))
  end

  defp input_provided?(key, provided_keys), do: key in provided_keys

  defp apply_ai_decision(%__MODULE__{} = state, player_id, %Decision{} = decision) do
    case Rules.apply_legal_action(
           state.game,
           player_id,
           player_id,
           decision.action_id,
           state.game.state_hash,
           decision.input_args
         ) do
      {:ok, %Game{} = game} ->
        state =
          %{state | game: game, status: game.status}
          |> append_action_log(%{
            player_id: player_id,
            action_id: decision.action_id,
            action_type: action_type_from_decision(state, player_id, decision),
            state_hash_before: state.game.state_hash,
            state_hash_after: game.state_hash,
            engine_input: decision.input_args,
            public: %{result: :applied, actor: :ai, reason: decision.reason}
          })

        {:ok, state}

      {:error, reason} ->
        {:error, reason}
    end
  end

  defp action_type_from_decision(%__MODULE__{} = state, player_id, %Decision{} = decision) do
    state.game
    |> Rules.legal_actions(player_id, player_id)
    |> Enum.find(&(&1.id == decision.action_id))
    |> action_type()
  end

  defp action_view(%Action{} = action, game) do
    %{
      id: action.id,
      player_id: action.player_id,
      type: action.type,
      args: action.args,
      input_keys: action.input_keys,
      inputs: Enum.map(action.inputs, &ActionInput.to_map/1),
      costs: Enum.map(action.costs, &action_cost_view/1),
      object_name: action_object_name(action, game)
    }
  end

  defp action_cost_view(%CostRequest{} = request), do: CostRequest.to_map(request)

  defp action_cost_view(%ActivationCostRequest{} = request),
    do: ActivationCostRequest.to_map(request)

  defp action_object_name(%Action{} = action, %Game{} = game) do
    action
    |> action_object_id()
    |> find_object(game)
    |> object_name()
  end

  defp action_object_name(%Action{}, _game), do: nil

  defp action_object_id(%Action{args: args} = action) do
    Map.get(args || %{}, :object_id) ||
      Map.get(args || %{}, "object_id") ||
      object_id_from_action_id(action.id, action.type)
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

  defp object_id_from_action_id(_action_id, _type), do: nil

  defp find_object(nil, %Game{}), do: nil

  defp find_object(object_id, %Game{} = game) do
    game.players
    |> Map.values()
    |> Enum.flat_map(fn player ->
      player.zones
      |> Map.take([:hand, :command, :battlefield, :graveyard, :exile])
      |> Map.values()
      |> List.flatten()
    end)
    |> Enum.find(&(Map.get(&1, :id) == object_id))
  end

  defp object_name(nil), do: nil

  defp object_name(object) do
    metadata = Map.get(object, :metadata) || %{}
    capability = Map.get(metadata, :capability) || Map.get(metadata, "capability") || %{}

    Map.get(object, :name) ||
      Map.get(metadata, :name) ||
      Map.get(metadata, "name") ||
      Map.get(capability, :name) ||
      Map.get(capability, "name") ||
      Map.get(object, :card_id)
  end
end
