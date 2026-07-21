defmodule Grimoire.Oauth.SigningCredentialsArchitectureTest do
  use ExUnit.Case, async: true

  @owned_seam "src/lib/grimoire/oauth/signing_credentials.ex"
  @this_test "src/test/grimoire/oauth/signing_credentials_architecture_test.exs"
  @sentinel "src/test/support/signing_credentials_architecture_sentinel.ex"

  @forbidden_calls %{
    [:Boruta, :Ecto, :Admin] => %{create_client: [1], regenerate_client_key_pair: [1, 2, 3]},
    [:Boruta, :Ecto, :Admin, :Clients] => %{
      create_client: [1],
      regenerate_client_key_pair: [1, 2, 3]
    },
    [:Boruta, :Ecto, :Clients] => %{create_client: [1]},
    [:Boruta, :Adapters, :Clients] => %{create_client: [1]},
    [:Boruta, :ClientsAdapter] => %{create_client: [1]},
    [:Boruta, :Openid] => %{register_client: [3]}
  }

  @restricted_client_module [:Boruta, :Ecto, :Client]
  @restricted_client_calls %{create_changeset: [2], key_pair_changeset: [1, 2]}
  @definitions [:def, :defp, :defmacro, :defmacrop]

  test "repository source can reach Boruta key creation only through the explicit-pair seam" do
    violations =
      source_files()
      |> Enum.reject(&(&1 == @this_test))
      |> Enum.flat_map(&file_violations/1)

    assert violations == [],
           "weak Boruta signing-credential entry points found: #{Enum.join(violations, ", ")}"
  end

  test "detector catches every forbidden and restricted entry point" do
    signatures =
      for {module, functions} <- @forbidden_calls,
          {function, arities} <- functions,
          arity <- arities do
        {module, function, arity}
      end

    restricted_signatures =
      for {function, arities} <- @restricted_client_calls,
          arity <- arities do
        {@restricted_client_module, function, arity}
      end

    for {module, function, arity} <- signatures ++ restricted_signatures do
      source = "defmodule Sentinel do\n#{remote_call(module, function, arity)}\nend"

      assert violations_in_source(source, @sentinel) != [],
             "detector missed #{module_name(module)}.#{function}/#{arity}"
    end
  end

  test "detector traverses macro bodies, module attributes, defaults, and top-level macros" do
    call = "Boruta.Ecto.Admin.create_client(%{})"

    sources = [
      "defmodule Sentinel do\nsetup do\n#{call}\nend\nend",
      "defmodule Sentinel do\ntest \"sentinel\" do\n#{call}\nend\nend",
      "defmodule Sentinel do\n@sentinel #{call}\nend",
      "defmodule Sentinel do\ndef run(value \\\\ #{call}), do: value\nend",
      "defmodule Sentinel do\nif true do\n#{call}\nend\nend"
    ]

    for source <- sources do
      assert violations_in_source(source, @sentinel) != [],
             "detector missed a full-AST sentinel:\n#{source}"
    end
  end

  test "detector resolves aliases, imports, captures, apply, and pipelines" do
    sources = [
      "defmodule Sentinel do\nalias Boruta.Ecto.Admin\nAdmin.create_client(%{})\nend",
      "defmodule Sentinel do\nalias Boruta.Ecto.Admin, as: WeakAdmin\nWeakAdmin.create_client(%{})\nend",
      "defmodule Sentinel do\nalias Boruta.Ecto.{Admin, Client}\nAdmin.create_client(%{})\nend",
      "defmodule Sentinel do\n&Boruta.Ecto.Admin.create_client/1\nend",
      "defmodule Sentinel do\nalias Boruta.Ecto.Admin\n&Admin.create_client/1\nend",
      "defmodule Sentinel do\nimport Boruta.Ecto.Admin, only: [create_client: 1]\ncreate_client(%{})\nend",
      "defmodule Sentinel do\nimport Boruta.Ecto.Admin, only: [create_client: 1]\n&create_client/1\nend",
      "defmodule Sentinel do\napply(Boruta.Ecto.Admin, :create_client, [%{}])\nend",
      "defmodule Sentinel do\n%{} |> Boruta.Ecto.Admin.create_client()\nend"
    ]

    for source <- sources do
      assert violations_in_source(source, @sentinel) != [],
             "detector missed an invocation form:\n#{source}"
    end
  end

  test "detector permits only the exact owned calls and avoids lookalike false positives" do
    safe_seam = """
    defmodule Grimoire.Oauth.SigningCredentials do
      alias Boruta.Ecto.Client

      def client_changeset(attrs, pair) do
        Client.create_changeset(%Client{}, attrs)
      end

      def explicit_pair_changeset(client, pair) do
        Client.key_pair_changeset(client, pair)
      end
    end
    """

    assert violations_in_source(safe_seam, @owned_seam) == []

    unsafe_default_arity = """
    defmodule Grimoire.Oauth.SigningCredentials do
      alias Boruta.Ecto.Client
      def explicit_pair_changeset(client), do: Client.key_pair_changeset(client)
    end
    """

    assert violations_in_source(unsafe_default_arity, @owned_seam) != []

    lookalikes = """
    defmodule Sentinel do
      alias Other.Admin
      import Boruta.Ecto.Admin, only: [list_clients: 0]

      def create_client(attrs), do: attrs
      def run(attrs), do: {create_client(attrs), Admin.create_client(attrs), list_clients()}
      def safe_admin_call, do: Boruta.Ecto.Admin.list_clients()
    end
    """

    assert violations_in_source(lookalikes, @sentinel) == []
  end

  defp source_files do
    root = project_root()

    ["src/**/*.ex", "src/**/*.exs"]
    |> Enum.flat_map(&Path.wildcard(Path.join(root, &1)))
    |> Enum.map(&Path.relative_to(&1, root))
    |> Enum.sort()
  end

  defp file_violations(relative_path) do
    relative_path
    |> then(&File.read!(Path.join(project_root(), &1)))
    |> violations_in_source(relative_path)
  end

  defp violations_in_source(source, relative_path) do
    case Code.string_to_quoted(source, file: relative_path) do
      {:ok, ast} ->
        {violations, _env} =
          scan(ast, %{aliases: %{}, imports: [], definition: nil, path: relative_path})

        violations

      {:error, _parse_error} ->
        ["#{relative_path}:unparseable"]
    end
  end

  defp scan({:__block__, _meta, expressions}, env) when is_list(expressions) do
    Enum.reduce(expressions, {[], env}, fn expression, {violations, current_env} ->
      {new_violations, next_env} = scan(expression, current_env)
      {violations ++ new_violations, next_env}
    end)
  end

  defp scan({:defmodule, _meta, [_module, options]}, env) when is_list(options) do
    {violations, _module_env} = scan(Keyword.get(options, :do), %{env | definition: nil})
    {violations, env}
  end

  defp scan({:alias, _meta, [module_ast | options]}, env) do
    {[], put_aliases(env, module_ast, List.first(options) || [])}
  end

  defp scan({:import, _meta, [module_ast | options]}, env) do
    module = resolve_module(module_ast, env.aliases)
    opts = List.first(options) || []

    import = %{
      module: module,
      only: import_filter(opts[:only]),
      except: import_filter(opts[:except])
    }

    {[], %{env | imports: [import | env.imports]}}
  end

  defp scan({kind, _meta, [head, options]}, env)
       when kind in @definitions and is_list(options) do
    definition = definition_name(head)
    definition_env = %{env | definition: definition}
    {head_violations, _head_env} = scan_definition_head(head, definition_env)
    {body_violations, _body_env} = scan(Keyword.get(options, :do), definition_env)
    {head_violations ++ body_violations, env}
  end

  defp scan({:&, meta, [{:/, _slash_meta, [target, arity]}]}, env)
       when is_integer(arity) do
    {List.wrap(capture_violation(target, arity, meta, env)) |> Enum.reject(&is_nil/1), env}
  end

  defp scan({:|>, _meta, [left, right]}, env) do
    {left_violations, _left_env} = scan(left, env)
    call_violation = invocation_violation(right, env, 1)
    {argument_violations, _argument_env} = scan_call_arguments(right, env)

    {left_violations ++ List.wrap(call_violation) ++ argument_violations, env}
  end

  defp scan(node, env) when is_tuple(node) do
    call_violation = invocation_violation(node, env, 0)

    {nested_violations, _nested_env} =
      node
      |> Tuple.to_list()
      |> scan_list(env)

    {List.wrap(call_violation) ++ nested_violations, env}
  end

  defp scan(nodes, env) when is_list(nodes), do: scan_list(nodes, env)
  defp scan(_literal, env), do: {[], env}

  defp scan_list(nodes, env) do
    Enum.reduce(nodes, {[], env}, fn node, {violations, current_env} ->
      {new_violations, _discarded_env} = scan(node, current_env)
      {violations ++ new_violations, current_env}
    end)
  end

  defp scan_definition_head({:when, _meta, [head | guards]}, env) do
    {head_violations, _head_env} = scan_function_arguments(head, env)
    {guard_violations, _guard_env} = scan_list(guards, env)
    {head_violations ++ guard_violations, env}
  end

  defp scan_definition_head(head, env), do: scan_function_arguments(head, env)

  defp scan_function_arguments({_name, _meta, args}, env) when is_list(args),
    do: scan_list(args, env)

  defp scan_function_arguments(_head, env), do: {[], env}

  defp scan_call_arguments({{:., _dot_meta, [_receiver, _function]}, _meta, args}, env)
       when is_list(args),
       do: scan_list(args, env)

  defp scan_call_arguments({_function, _meta, args}, env) when is_list(args),
    do: scan_list(args, env)

  defp scan_call_arguments(other, env), do: scan(other, env)

  defp invocation_violation(
         {{:., _dot_meta, [receiver, function]}, meta, args},
         env,
         arity_offset
       )
       when is_atom(function) and is_list(args) do
    receiver
    |> resolve_module(env.aliases)
    |> violation_for(function, length(args) + arity_offset, meta, env)
  end

  defp invocation_violation({:apply, meta, [module_ast, function, args]}, env, arity_offset)
       when is_atom(function) and is_list(args) do
    module_ast
    |> resolve_module(env.aliases)
    |> violation_for(function, length(args) + arity_offset, meta, env)
  end

  defp invocation_violation({function, meta, args}, env, arity_offset)
       when is_atom(function) and is_list(args) do
    case imported_module(env.imports, function, length(args) + arity_offset) do
      nil -> nil
      module -> violation_for(module, function, length(args) + arity_offset, meta, env)
    end
  end

  defp invocation_violation(_node, _env, _arity_offset), do: nil

  defp capture_violation(
         {{:., _dot_meta, [receiver, function]}, _call_meta, []},
         arity,
         meta,
         env
       )
       when is_atom(function) do
    receiver
    |> resolve_module(env.aliases)
    |> violation_for(function, arity, meta, env)
  end

  defp capture_violation({function, _meta, _context}, arity, meta, env)
       when is_atom(function) do
    case imported_module(env.imports, function, arity) do
      nil -> nil
      module -> violation_for(module, function, arity, meta, env)
    end
  end

  defp capture_violation(_target, _arity, _meta, _env), do: nil

  defp violation_for(module, function, arity, meta, env) do
    cond do
      forbidden_call?(module, function, arity) ->
        finding(env.path, meta, module, function, arity)

      restricted_client_call?(module, function, arity) and
          not allowed_client_call?(env.path, env.definition, function, arity) ->
        finding(env.path, meta, module, function, arity)

      true ->
        nil
    end
  end

  defp forbidden_call?(module, function, arity) do
    module
    |> then(&Map.get(@forbidden_calls, &1, %{}))
    |> Map.get(function, [])
    |> Enum.member?(arity)
  end

  defp restricted_client_call?(@restricted_client_module, function, arity) do
    @restricted_client_calls
    |> Map.get(function, [])
    |> Enum.member?(arity)
  end

  defp restricted_client_call?(_module, _function, _arity), do: false

  defp allowed_client_call?(@owned_seam, :client_changeset, :create_changeset, 2), do: true

  defp allowed_client_call?(
         @owned_seam,
         :explicit_pair_changeset,
         :key_pair_changeset,
         2
       ),
       do: true

  defp allowed_client_call?(_path, _definition, _function, _arity), do: false

  defp put_aliases(env, module_ast, opts) do
    aliases =
      module_ast
      |> alias_entries(opts, env.aliases)
      |> Enum.reduce(env.aliases, fn {name, module}, aliases -> Map.put(aliases, name, module) end)

    %{env | aliases: aliases}
  end

  defp alias_entries(
         {{:., _dot_meta, [prefix_ast, :{}]}, _call_meta, members},
         _opts,
         aliases
       ) do
    prefix = resolve_module(prefix_ast, aliases)

    Enum.map(members, fn member ->
      segments = prefix ++ alias_segments(member)
      {List.last(segments), segments}
    end)
  end

  defp alias_entries(module_ast, opts, aliases) do
    module = resolve_module(module_ast, aliases)

    name =
      case opts[:as] do
        {:__aliases__, _meta, segments} -> List.last(segments)
        name when is_atom(name) and not is_nil(name) -> name
        _other -> List.last(module)
      end

    [{name, module}]
  end

  defp import_filter(nil), do: :all

  defp import_filter(signatures) when is_list(signatures) do
    signatures
    |> Enum.filter(fn {function, arity} -> is_atom(function) and is_integer(arity) end)
    |> MapSet.new()
  end

  defp import_filter(_other), do: :all

  defp imported_module(imports, function, arity) do
    Enum.find_value(imports, fn import ->
      if import_allows?(import, function, arity), do: import.module
    end)
  end

  defp import_allows?(%{only: only, except: except}, function, arity) do
    signature = {function, arity}
    allowed = only == :all or MapSet.member?(only, signature)
    excluded = except != :all and MapSet.member?(except, signature)
    allowed and not excluded
  end

  defp resolve_module(module_ast, aliases) do
    case alias_segments(module_ast) do
      [:"Elixir" | segments] -> segments
      [head | tail] -> Map.get(aliases, head, [head]) ++ tail
      [] -> []
    end
  end

  defp alias_segments({:__aliases__, _meta, segments}) when is_list(segments), do: segments

  defp alias_segments(module) when is_atom(module) do
    if module |> Atom.to_string() |> String.starts_with?("Elixir.") do
      module
      |> Module.split()
      |> Enum.map(&String.to_atom/1)
    else
      [module]
    end
  end

  defp alias_segments(_other), do: []

  defp definition_name({:when, _meta, [head | _guards]}), do: definition_name(head)
  defp definition_name({name, _meta, _args}) when is_atom(name), do: name
  defp definition_name(_head), do: nil

  defp finding(relative_path, meta, module, function, arity) do
    "#{relative_path}:#{meta[:line] || 0}:#{module_name(module)}.#{function}/#{arity}"
  end

  defp remote_call(module, function, arity) do
    args = Enum.map_join(1..arity//1, ", ", fn index -> "arg#{index}" end)
    "#{module_name(module)}.#{function}(#{args})"
  end

  defp module_name(segments), do: Enum.map_join(segments, ".", &Atom.to_string/1)

  defp project_root do
    Path.expand("../../../..", __DIR__)
  end
end
