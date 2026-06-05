defmodule Grimoire.Decks.Playtest.OpponentPolicy do
  @moduledoc """
  Deterministic baseline policy for AI-controlled Commander opponents.

  The policy accepts a seat-scoped decision context, not raw rules-engine game
  state. It only selects from legal actions already emitted by the engine.
  """

  alias Grimoire.Mtg.Rules.Game

  defmodule Decision do
    @moduledoc """
    Chosen AI action and debugging reason.
    """

    @enforce_keys [:player_id, :action_id, :reason, :score]
    defstruct [:player_id, :action_id, :reason, :score, input_args: %{}]
  end

  @doc """
  Chooses one legal action from a redacted AI decision context.
  """
  def choose_action(%{table: %Game{}}), do: {:error, :raw_game_state_not_allowed}

  def choose_action(%{player_id: player_id, legal_actions: legal_actions} = context)
      when is_binary(player_id) and is_list(legal_actions) do
    legal_actions
    |> Enum.map(&score_action(context, &1))
    |> Enum.sort_by(fn decision ->
      {-decision.score, tie_breaker(context, decision.action_id)}
    end)
    |> case do
      [decision | _rest] -> {:ok, decision}
      [] -> {:error, :no_legal_actions}
    end
  end

  def choose_action(_context), do: {:error, :invalid_decision_context}

  defp score_action(context, action) do
    type = action_value(action, :type)
    action_id = action_value(action, :id)
    {score, reason, input_args} = score_for_type(type, context, action)

    %Decision{
      player_id: context.player_id,
      action_id: action_id,
      reason: reason,
      score: score,
      input_args: input_args
    }
  end

  defp score_for_type(:keep_hand, _context, _action), do: {1_000, :keep_opening_hand, %{}}

  defp score_for_type(:bottom_hand, context, action) do
    args = action |> action_value(:args) |> Kernel.||(%{})
    required_count = Map.get(args, :required_count) || Map.get(args, "required_count") || 0
    object_ids = bottom_hand_object_ids(context, required_count)
    {990, :bottom_opening_hand, %{object_ids: object_ids}}
  end

  defp score_for_type(:draw, _context, _action), do: {900, :draw_required_card, %{}}

  defp score_for_type(:play_land, _context, action),
    do: {800, :play_available_land, reveal_land_input_args(action)}

  defp score_for_type(:activate_mana_ability, _context, _action),
    do: {700, :develop_mana, %{}}

  defp score_for_type(:activate_ability, context, action) do
    case activated_ability_input_args(context, action) do
      {:ok, args} when args == %{} -> {550, :activate_supported_ability, %{}}
      {:ok, args} -> {550, :activate_targeted_ability, args}
      {:error, :unsupported_required_input} -> {-2, :unsupported_required_input, %{}}
    end
  end

  defp score_for_type(:cast_spell, _context, action) do
    action_id = action_value(action, :id) || ""

    case cast_spell_input_args(action) do
      {:ok, input_args} ->
        if String.starts_with?(action_id, "cast_commander") do
          {650, :cast_commander, input_args}
        else
          {600, :cast_supported_spell, input_args}
        end

      {:error, :unsupported_required_input} ->
        {-2, :unsupported_required_input, %{}}
    end
  end

  defp score_for_type(:declare_attackers, _context, _action),
    do: {450, :decline_unmodeled_attacks, %{attackers: []}}

  defp score_for_type(:declare_blockers, _context, _action),
    do: {450, :decline_unmodeled_blocks, %{blockers: []}}

  defp score_for_type(:pass_priority, context, action) do
    case target_player_input_args(context, action) do
      args when args == %{} -> {0, :pass_no_useful_action, %{}}
      args -> {0, :pass_with_target_player, args}
    end
  end

  defp score_for_type(_type, _context, _action), do: {-1, :unknown_action_type, %{}}

  defp bottom_hand_object_ids(context, required_count) when required_count > 0 do
    context
    |> own_hand()
    |> Enum.sort_by(fn object -> tie_breaker(context, object_id(object)) end)
    |> Enum.take(required_count)
    |> Enum.map(&object_id/1)
  end

  defp bottom_hand_object_ids(_context, _required_count), do: []

  defp reveal_land_input_args(action) do
    action
    |> action_value(:inputs)
    |> case do
      inputs when is_list(inputs) ->
        inputs
        |> Enum.find(fn input ->
          action_value(input, :key) in [:reveal_card_id, "reveal_card_id"]
        end)
        |> reveal_input_arg()

      _missing ->
        %{}
    end
  end

  defp reveal_input_arg(nil), do: %{}

  defp reveal_input_arg(input) do
    input
    |> action_value(:options)
    |> case do
      options when is_list(options) -> options
      _missing -> []
    end
    |> Enum.sort_by(&option_id/1)
    |> case do
      [option | _rest] -> %{reveal_card_id: option_id(option)}
      [] -> %{}
    end
  end

  defp target_player_input_args(context, action) do
    action
    |> action_value(:inputs)
    |> case do
      inputs when is_list(inputs) ->
        inputs
        |> Enum.find(fn input ->
          action_value(input, :key) in [:target_player_id, "target_player_id"]
        end)
        |> target_player_input_arg(context)

      _missing ->
        %{}
    end
  end

  defp target_player_input_arg(nil, _context), do: %{}

  defp target_player_input_arg(input, context) do
    input
    |> action_value(:options)
    |> case do
      options when is_list(options) -> options
      _missing -> []
    end
    |> preferred_target_player_options(context)
    |> case do
      [option | _rest] -> %{target_player_id: option_id(option)}
      [] -> %{}
    end
  end

  defp preferred_target_player_options(options, context) do
    non_self_options = Enum.reject(options, &(option_id(&1) == context.player_id))
    candidate_options = if non_self_options == [], do: options, else: non_self_options

    if Enum.any?(candidate_options, &(option_graveyard_count(&1) > 0)) do
      Enum.sort_by(candidate_options, fn option ->
        {-option_graveyard_count(option), tie_breaker(context, option_id(option))}
      end)
    else
      candidate_options
    end
  end

  defp target_object_input_args(context, action) do
    action
    |> action_value(:inputs)
    |> case do
      inputs when is_list(inputs) ->
        inputs
        |> Enum.find(fn input ->
          action_value(input, :key) in [:target_object_id, "target_object_id"]
        end)
        |> target_object_input_arg(context)

      _missing ->
        %{}
    end
  end

  defp activated_ability_input_args(context, action) do
    action
    |> required_input_keys()
    |> Enum.uniq()
    |> case do
      [] ->
        {:ok, %{}}

      [:target_object_id] ->
        case target_object_input_args(context, action) do
          args when args == %{} -> {:error, :unsupported_required_input}
          args -> {:ok, args}
        end

      _unsupported_keys ->
        {:error, :unsupported_required_input}
    end
  end

  defp cast_spell_input_args(action) do
    action
    |> required_input_keys()
    |> Enum.uniq()
    |> case do
      [] ->
        {:ok, %{}}

      [:x_value] ->
        case x_value_input_args(action) do
          args when args == %{} -> {:error, :unsupported_required_input}
          args -> {:ok, args}
        end

      _unsupported_keys ->
        {:error, :unsupported_required_input}
    end
  end

  defp x_value_input_args(action) do
    action
    |> action_value(:inputs)
    |> case do
      inputs when is_list(inputs) ->
        inputs
        |> Enum.find(fn input ->
          action_value(input, :key) in [:x_value, "x_value"]
        end)
        |> x_value_input_arg()

      _missing ->
        %{}
    end
  end

  defp x_value_input_arg(nil), do: %{}

  defp x_value_input_arg(input) do
    input
    |> action_value(:options)
    |> case do
      options when is_list(options) -> options
      _missing -> []
    end
    |> Enum.map(&option_value/1)
    |> Enum.filter(&(is_integer(&1) and &1 >= 0))
    |> Enum.max(fn -> nil end)
    |> case do
      nil -> %{}
      x_value -> %{x_value: x_value}
    end
  end

  defp required_input_keys(action) do
    case action_value(action, :inputs) do
      inputs when is_list(inputs) and inputs != [] ->
        inputs
        |> Enum.filter(&input_required?/1)
        |> Enum.map(&input_key/1)
        |> Enum.reject(&is_nil/1)

      _inputs ->
        action
        |> action_value(:input_keys)
        |> normalize_input_keys()
    end
  end

  defp input_required?(input) when is_map(input) do
    case Map.fetch(input, :required?) do
      {:ok, required?} -> required? != false
      :error -> Map.get(input, "required?") != false
    end
  end

  defp input_required?(_input), do: true

  defp input_key(input) do
    input
    |> action_value(:key)
    |> normalize_input_key()
  end

  defp normalize_input_keys(keys) when is_list(keys) do
    keys
    |> Enum.map(&normalize_input_key/1)
    |> Enum.reject(&is_nil/1)
  end

  defp normalize_input_keys(_keys), do: []

  defp normalize_input_key(:target_object_id), do: :target_object_id
  defp normalize_input_key("target_object_id"), do: :target_object_id
  defp normalize_input_key(key) when is_atom(key), do: key
  defp normalize_input_key(key) when is_binary(key), do: key
  defp normalize_input_key(_key), do: nil

  defp target_object_input_arg(nil, _context), do: %{}

  defp target_object_input_arg(input, context) do
    input
    |> action_value(:options)
    |> case do
      options when is_list(options) -> options
      _missing -> []
    end
    |> preferred_target_object_options(context)
    |> case do
      [option | _rest] -> %{target_object_id: option_id(option)}
      [] -> %{}
    end
  end

  defp preferred_target_object_options(options, context) do
    Enum.sort_by(options, fn option ->
      {not option_tapped?(option), tie_breaker(context, option_id(option))}
    end)
  end

  defp option_id(option) when is_map(option),
    do: Map.get(option, :id) || Map.get(option, "id") || ""

  defp option_id(_option), do: ""

  defp option_value(option) when is_map(option), do: action_value(option, :value)
  defp option_value(option), do: option

  defp option_graveyard_count(option) when is_map(option) do
    case Map.get(option, :graveyard_count, Map.get(option, "graveyard_count", 0)) do
      count when is_integer(count) and count >= 0 -> count
      _count -> 0
    end
  end

  defp option_graveyard_count(_option), do: 0

  defp option_tapped?(option) when is_map(option) do
    case Map.get(option, :tapped?, Map.get(option, "tapped?")) do
      tapped? when is_boolean(tapped?) -> tapped?
      _tapped? -> false
    end
  end

  defp option_tapped?(_option), do: false

  defp own_hand(%{table: %{players: players}, player_id: player_id}) do
    players
    |> Map.get(player_id, %{})
    |> get_in([:zones, :hand])
    |> case do
      cards when is_list(cards) -> cards
      _not_visible -> []
    end
  end

  defp action_value(action, key) when is_map(action) do
    Map.get(action, key) || Map.get(action, to_string(key))
  end

  defp object_id(%_struct{} = object), do: Map.get(object, :id)
  defp object_id(object) when is_map(object), do: Map.get(object, :id) || Map.get(object, "id")

  defp tie_breaker(context, value) do
    seed = Map.get(context, :seed)
    player_id = Map.get(context, :player_id)

    :crypto.hash(:sha256, :erlang.term_to_binary({seed, player_id, value}))
    |> Base.encode16(case: :lower)
  end
end
