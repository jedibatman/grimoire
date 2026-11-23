# Phoenix reference side of the collection differential: the Task 2.5 spike for
# `openspec/changes/archive/2026-11-23-migrate-collection/` design Decision 13.
#
# Run from the repository root (the Mix project root) with MIX_ENV=test and `mix run --no-start`,
# against the disposable parity database only, connected as its non-superuser owner role:
#
#   MIX_ENV=test DATABASE_URL=ecto://<owner>:<password>@127.0.0.1:<port>/grimoire_collection_parity \
#     mix run --no-start scripts/target/collection-parity/reference.exs [--mode endpoint|controller]
#
# MIX_ENV=test is required: the dev endpoint is compiled with `debug_errors: true`, so a raised
# cast error would render a Plug.Debugger page instead of `GrimoireWeb.ErrorJSON`. The test build
# also compiles `src/test/support`, whose `Grimoire.OauthFixtures` mints tokens as Phoenix's own
# controller tests do.
#
# It starts only what dispatch needs (see the README), refuses a superuser role or any database
# other than the parity database, creates one harness user, and prints one JSON object per line:
# `session`, `auth`, one `response` per request, and `result`. Other stdout lines (compiler output,
# logger errors) are not records. Exit status is nonzero when a status differs from the expected one.
#
# --mode endpoint (default): mints a `cards:read cards:write` Boruta token and dispatches each
#   request through `GrimoireWeb.Endpoint` with `Phoenix.ConnTest.dispatch/5`, so the router,
#   parsers, pipelines, controller, fallback, and `Phoenix.Endpoint.RenderErrors` all run.
# --mode controller: the Decision 13 fallback. Mints nothing, assigns what the `api_access_token`
#   pipeline assigns, runs `Plug.Parsers`, `accepts`, and `AssignCurrentLocale`, calls
#   `GrimoireWeb.CardController` directly, and renders an exception through
#   `Plug.Exception.status/1` and `GrimoireWeb.ErrorJSON`.
#
# Two further modes, both endpoint-only (Tasks 4.1 and 4.3):
#
# --corpus <corpus.json> --out <reference.jsonl>: the differential. Creates harness users `a`
#   and `b`, mints one token each, and runs every scenario from empty collections (each user's
#   `cards` rows deleted and saved locale cleared before it). It writes one JSON line per step,
#   with the response and both users' state after the step, read with `state.sql`, the same
#   statement run-target.mjs runs on the target. Placeholders follow lib/corpus.mjs.
# --explain --fixture <fixture.sql> --out <explain.json> [--runs 7]: context timing. Inserts the
#   synthetic owner, captures the statements `Grimoire.Collection.list_cards/1` sends, and times
#   each with `EXPLAIN (ANALYZE, BUFFERS)` after two warm-up runs.
defmodule CollectionParity.Reference do
  @moduledoc false

  import Plug.Conn

  alias Grimoire.Accounts
  alias Grimoire.Accounts.Scope
  alias Grimoire.Repo
  alias GrimoireWeb.Endpoint

  @default_database "grimoire_collection_parity"
  @scopes ["cards:read", "cards:write"]
  @locale "en-US"
  @apps [:ecto_sql, :postgrex, :phoenix, :boruta]

  @manual_card %{
    "card" => %{
      "game" => "pokemon",
      "name" => "Pikachu",
      "set_code" => "base1",
      "collector_number" => "58",
      "quantity" => 2,
      "finish" => "nonfoil",
      "condition" => "near_mint",
      "notes" => "collection-parity spike"
    }
  }

  def main(argv) do
    {opts, rest, invalid} =
      OptionParser.parse(argv,
        strict: [
          mode: :string,
          database: :string,
          corpus: :string,
          corpus_digest: :string,
          out: :string,
          explain: :boolean,
          fixture: :string,
          runs: :integer
        ]
      )

    if invalid != [] or rest != [] do
      raise "Unsupported arguments: #{inspect(invalid ++ rest)}"
    end

    mode = parse_mode(Keyword.get(opts, :mode, "endpoint"))
    Logger.configure(level: :error)
    environment_guard!()
    start!()
    session = database_guard!(Keyword.get(opts, :database, @default_database))

    cond do
      opts[:corpus] ->
        if mode != :endpoint, do: raise("The corpus runs in endpoint mode only.")
        run_corpus(session, opts[:corpus], required!(opts, :out), opts[:corpus_digest])

      opts[:explain] ->
        run_explain(
          session,
          required!(opts, :fixture),
          required!(opts, :out),
          Keyword.get(opts, :runs, 7)
        )

      true ->
        spike(mode, session)
    end
  end

  defp required!(opts, key) do
    Keyword.get(opts, key) || raise "--#{key} is required with this mode."
  end

  defp spike(mode, session) do

    emit(
      kind: "session",
      mode: mode,
      mix_env: Mix.env(),
      role: session.role,
      database: session.database,
      superuser: session.superuser,
      utc_date: Date.utc_today() |> Date.to_iso8601(),
      endpoint_server: Phoenix.Endpoint.server?(:grimoire, Endpoint),
      harness_children: harness_children(),
      started_applications: started_applications()
    )

    user = harness_user!()
    auth = authenticate!(mode, user)

    results = [
      request(mode, auth, "create", :post, "/api/v1/cards", @manual_card, 201),
      request(mode, auth, "list", :get, "/api/v1/cards", nil, 200),
      request(mode, auth, "malformed-id", :get, "/api/v1/cards/not-a-uuid", nil, 400)
    ]

    failed = for {step, false} <- results, do: step
    emit(kind: "result", mode: mode, ok: failed == [], failed_steps: failed)

    if failed != [] do
      raise "Spike expectations failed for: #{Enum.join(failed, ", ")}"
    end
  end

  defp parse_mode("endpoint"), do: :endpoint
  defp parse_mode("controller"), do: :controller

  defp parse_mode(other),
    do: raise("--mode must be endpoint or controller, got #{inspect(other)}")

  # -- Start and guards ------------------------------------------------------------------------

  defp environment_guard! do
    unless Mix.env() == :test do
      raise "Refusing: run with MIX_ENV=test. The dev endpoint is compiled with debug_errors, " <>
              "so exceptions would render Plug.Debugger pages instead of GrimoireWeb.ErrorJSON."
    end

    config = Application.get_env(:grimoire, Endpoint, [])

    if config[:debug_errors] || config[:code_reloader] do
      raise "Refusing: the endpoint is configured with debug_errors or code_reloader."
    end

    unless Code.ensure_loaded?(Grimoire.OauthFixtures) do
      raise "Refusing: Grimoire.OauthFixtures is not compiled; MIX_ENV=test compiles src/test/support."
    end
  end

  # Grimoire.Application starts Telemetry, Repo, the signing-credential gate, Oban, DNSCluster,
  # PubSub, and the Endpoint. Dispatch needs only Repo, PubSub, the Boruta application, and the
  # Endpoint's configuration and error rendering.
  defp start! do
    for app <- @apps do
      {:ok, _started} = Application.ensure_all_started(app)
    end

    # Application env overrides start options in Phoenix.Config.from_env/3, so a PHX_SERVER
    # setting would win over `server: false`; pin it in the env too.
    endpoint_env = Application.get_env(:grimoire, Endpoint, [])
    Application.put_env(:grimoire, Endpoint, Keyword.put(endpoint_env, :server, false))

    children = [
      # test.exs configures the SQL sandbox pool; the harness needs ordinary committed writes.
      {Repo, pool: DBConnection.ConnectionPool, pool_size: 2, log: false},
      {Phoenix.PubSub, name: Grimoire.PubSub},
      {Endpoint, server: false}
    ]

    {:ok, _pid} =
      Supervisor.start_link(children, strategy: :one_for_one, name: CollectionParity.Supervisor)
  end

  defp database_guard!(expected_database) do
    %{rows: [[role, database, superuser]]} =
      Repo.query!("""
      SELECT current_user,
             current_database(),
             (SELECT rolsuper FROM pg_roles WHERE rolname = current_user)
      """)

    cond do
      superuser != false ->
        raise "Refusing: the role must not be a superuser."

      database != expected_database ->
        raise "Refusing: connected to #{inspect(database)}, expected #{inspect(expected_database)}."

      true ->
        %{role: role, database: database, superuser: superuser}
    end
  end

  defp harness_children do
    CollectionParity.Supervisor
    |> Supervisor.which_children()
    |> Enum.map(fn {id, _pid, _type, _modules} -> inspect(id) end)
    |> Enum.sort()
  end

  defp started_applications do
    Application.started_applications()
    |> Enum.map(fn {app, _description, _version} -> app end)
    |> Enum.sort()
  end

  # -- Harness user and authentication --------------------------------------------------------

  defp harness_user! do
    email =
      "collection-parity-#{System.system_time(:millisecond)}-" <>
        "#{System.unique_integer([:positive])}@example.test"

    {:ok, user} = Accounts.register_user_from_verified_identity(%{"email" => email})
    user
  end

  # Grimoire.OauthFixtures.access_token_fixture/2 is what GrimoireWeb.CardControllerTest uses:
  # it ensures the scopes, creates a PKCE client through SigningCredentials.create_client/1, and
  # calls Boruta.AccessTokensAdapter.create/2. The token value is never printed.
  defp authenticate!(:endpoint, user) do
    token = Grimoire.OauthFixtures.access_token_fixture(user, @scopes)

    emit(
      kind: "auth",
      mode: :endpoint,
      user_id: user.id,
      client_id: token.client.id,
      scope: token.scope,
      sub_is_user: token.sub == user.id,
      expires_at: token.expires_at
    )

    %{headers: [{"authorization", "Bearer " <> token.value}], assigns: %{}}
  end

  # The assigns GrimoireWeb.Plugs.FetchApiActor sets for a valid token.
  defp authenticate!(:controller, user) do
    emit(kind: "auth", mode: :controller, user_id: user.id, scope: Enum.join(@scopes, " "))

    %{
      headers: [],
      assigns: %{
        current_scope: Scope.for_user(user),
        current_oauth_token: nil,
        current_oauth_scopes: MapSet.new(@scopes)
      }
    }
  end

  # -- Requests -------------------------------------------------------------------------------

  defp request(mode, auth, step, method, path, body, expected_status) do
    flush_sent()

    {response, raised} =
      try do
        {response_from_conn(send_request(mode, auth, method, path, body)), nil}
      catch
        kind, reason ->
          {kind, reason} = unwrap(kind, reason)
          {sent_response() || render_exception(mode, kind, reason), describe(kind, reason)}
      end

    flush_sent()
    ok = response.status == expected_status

    emit(
      kind: "response",
      step: step,
      mode: mode,
      method: method |> Atom.to_string() |> String.upcase(),
      path: path,
      expected_status: expected_status,
      status: response.status,
      ok: ok,
      content_type: header(response.headers, "content-type"),
      location: header(response.headers, "location"),
      www_authenticate: header(response.headers, "www-authenticate"),
      body: decode(response.body),
      rendered_by: response.rendered_by,
      raised: raised
    )

    {step, ok}
  end

  defp send_request(:endpoint, auth, method, path, body) do
    Phoenix.ConnTest.build_conn()
    |> put_headers(auth.headers ++ request_headers(body))
    |> Phoenix.ConnTest.dispatch(Endpoint, method, path, encode(body))
  end

  defp send_request(:controller, auth, method, path, body) do
    {action, path_params} = card_route!(method, path)

    conn =
      method
      |> Phoenix.ConnTest.build_conn(path, encode(body))
      |> put_headers(request_headers(body))
      # The endpoint's parser configuration, from src/lib/grimoire_web/endpoint.ex.
      |> Plug.Parsers.call(
        Plug.Parsers.init(
          parsers: [:urlencoded, :multipart, :json],
          pass: ["*/*"],
          json_decoder: Phoenix.json_library()
        )
      )
      |> Phoenix.Controller.accepts(["json"])
      |> put_private(:phoenix_endpoint, Endpoint)
      |> put_private(:phoenix_router, GrimoireWeb.Router)
      |> merge_assigns(Map.to_list(auth.assigns))
      |> GrimoireWeb.Plugs.AssignCurrentLocale.call([])

    conn = %{conn | path_params: path_params, params: Map.merge(conn.params, path_params)}
    GrimoireWeb.CardController.call(conn, GrimoireWeb.CardController.init(action))
  end

  defp card_route!(method, path) do
    verb = method |> Atom.to_string() |> String.upcase()

    case Phoenix.Router.route_info(GrimoireWeb.Router, verb, path, "www.example.com") do
      %{plug: GrimoireWeb.CardController, plug_opts: action, path_params: path_params} ->
        {action, path_params}

      other ->
        raise "No CardController route for #{verb} #{path}: #{inspect(other)}"
    end
  end

  defp request_headers(nil), do: [{"accept", "application/json"}, {"accept-language", @locale}]

  defp request_headers(_body),
    do: [{"content-type", "application/json"} | request_headers(nil)]

  defp put_headers(conn, headers) do
    Enum.reduce(headers, conn, fn {name, value}, conn -> put_req_header(conn, name, value) end)
  end

  defp encode(nil), do: nil
  defp encode(body) when is_binary(body), do: body
  defp encode(body), do: Jason.encode!(body)

  defp response_from_conn(conn) do
    %{
      status: conn.status,
      headers: conn.resp_headers,
      body: conn.resp_body,
      rendered_by: "phoenix"
    }
  end

  defp unwrap(_kind, %Plug.Conn.WrapperError{kind: kind, reason: reason}), do: {kind, reason}
  defp unwrap(kind, reason), do: {kind, reason}

  # Phoenix.Endpoint.RenderErrors sends the error response before re-raising; the Plug test
  # adapter delivers it to this process as {ref, {status, headers, body}}, the message
  # Phoenix.ConnTest.assert_error_sent/2 reads.
  defp sent_response do
    receive do
      {ref, {status, headers, body}} when is_reference(ref) and is_integer(status) ->
        %{status: status, headers: headers, body: body, rendered_by: "phoenix"}
    after
      0 -> nil
    end
  end

  # Endpoint mode: nothing was sent, so record the missing response. Controller mode: render as
  # Phoenix.Endpoint.RenderErrors would for a JSON request.
  defp render_exception(:endpoint, _kind, _reason),
    do: %{status: nil, headers: [], body: nil, rendered_by: "none"}

  defp render_exception(:controller, kind, reason) do
    status = if kind == :error, do: Plug.Exception.status(reason), else: 500
    body = GrimoireWeb.ErrorJSON.render("#{status}.json", %{})

    %{
      status: status,
      headers: [{"content-type", "application/json; charset=utf-8"}],
      body: Jason.encode!(body),
      rendered_by: "harness"
    }
  end

  # Only the first line of a message, truncated: some exceptions (Phoenix.ActionClauseError,
  # FunctionClauseError) inspect the conn, which holds the harness token and client secrets.
  defp describe(:error, %{__exception__: true} = exception) do
    %{
      kind: "error",
      exception: inspect(exception.__struct__),
      message: redact(Exception.message(exception))
    }
  end

  defp describe(kind, reason) do
    %{kind: Atom.to_string(kind), exception: nil, message: redact(inspect(reason, limit: 5))}
  end

  defp redact(message) do
    message |> String.split("\n", parts: 2) |> hd() |> String.slice(0, 200)
  end

  defp flush_sent do
    receive do
      {:plug_conn, :sent} ->
        flush_sent()

      {ref, {status, _headers, _body}} when is_reference(ref) and is_integer(status) ->
        flush_sent()
    after
      0 -> :ok
    end
  end

  defp header(headers, name) do
    case List.keyfind(headers, name, 0) do
      {^name, value} -> value
      nil -> nil
    end
  end

  defp decode(nil), do: nil

  defp decode(body) do
    case Jason.decode(body) do
      {:ok, value} -> value
      {:error, _error} -> body
    end
  end

  defp emit(pairs), do: IO.puts(Jason.encode!(Jason.OrderedObject.new(pairs)))

  # -- Differential corpus (Task 4.1) ---------------------------------------------------------

  @print_placeholder ~r/\{print:([a-z0-9_]+)(:upper)?\}/
  @ref_placeholder ~r/\{ref:([a-z0-9_-]+)(:upper)?\}/
  @uuid ~r/\A[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}\z/i

  defp run_corpus(session, corpus_path, out_path, corpus_digest) do
    corpus = corpus_path |> File.read!() |> Jason.decode!()
    prints = Map.get(corpus, "prints", %{})
    state_sql = File.read!(Path.join(__DIR__, "state.sql"))
    users = %{"a" => harness_user!(), "b" => harness_user!()}
    auths = Map.new(users, fn {key, user} -> {key, authenticate!(:endpoint, user)} end)

    File.mkdir_p!(Path.dirname(out_path))
    file = File.open!(out_path, [:write, :utf8])
    write = fn pairs -> IO.write(file, [Jason.encode!(Jason.OrderedObject.new(pairs)), "\n"]) end

    write.(
      kind: "session",
      side: "phoenix",
      corpus: corpus["name"],
      corpus_digest: corpus_digest,
      utc_date: Date.utc_today() |> Date.to_iso8601(),
      generated_at: DateTime.utc_now() |> DateTime.to_iso8601(),
      role: session.role,
      database: session.database,
      users: Map.new(users, fn {key, user} -> {key, user.id} end)
    )

    count =
      Enum.reduce(corpus["scenarios"], 0, fn scenario, count ->
        reset!(users)

        {_refs, steps} =
          Enum.reduce(Enum.with_index(scenario["steps"]), {%{}, 0}, fn {step, index},
                                                                        {refs, steps} ->
            {record, ref_id} = run_step(step, users, auths, prints, refs)

            state =
              Map.new(users, fn {key, user} -> {key, read_state(state_sql, user.id)} end)

            write.(
              [kind: "step", scenario: scenario["id"], step: step["id"], index: index] ++
                record ++ [ref_id: ref_id, state: state]
            )

            refs = if ref_id, do: Map.put(refs, step["id"], ref_id), else: refs
            {refs, steps + 1}
          end)

        count + steps
      end)

    write.(kind: "result", side: "phoenix", steps: count)
    File.close(file)
    IO.puts("Wrote #{count} steps to #{out_path}.")
  end

  defp reset!(users) do
    ids = Enum.map(users, fn {_key, user} -> Ecto.UUID.dump!(user.id) end)
    Repo.query!("DELETE FROM cards WHERE user_id = ANY($1)", [ids])
    Repo.query!("UPDATE users SET preferred_locale = NULL WHERE id = ANY($1)", [ids])
  end

  defp read_state(state_sql, user_id) do
    %{rows: [[text]]} = Repo.query!(resolve_owner(state_sql, user_id))
    Jason.decode!(text)
  end

  defp resolve_owner(sql, user_id) do
    unless Regex.match?(@uuid, user_id), do: raise("The owner id is not a hyphenated UUID.")
    String.replace(sql, ":'owner'", "'#{String.downcase(user_id)}'")
  end

  defp run_step(%{"action" => "set-locale"} = step, users, _auths, _prints, _refs) do
    user_key = step["user"] || "a"
    user = Map.fetch!(users, user_key)

    Repo.query!("UPDATE users SET preferred_locale = $1 WHERE id = $2", [
      step["locale"],
      Ecto.UUID.dump!(user.id)
    ])

    {[user: user_key, action: "set-locale", locale: step["locale"]], nil}
  end

  defp run_step(%{"action" => "sql"} = step, users, _auths, prints, _refs) do
    user_key = step["user"] || "a"
    user = Map.fetch!(users, user_key)
    sql = step["sql"] |> resolve_prints(prints) |> resolve_owner(user.id)
    %{rows: rows} = Repo.query!(sql)
    ids = rows |> List.flatten() |> Enum.sort()
    {[user: user_key, action: "sql", inserted: length(ids)], List.first(ids)}
  end

  defp run_step(step, _users, auths, prints, refs) do
    user_key = step["user"] || "a"
    auth = Map.fetch!(auths, user_key)

    body =
      cond do
        Map.has_key?(step, "rawBody") -> resolve_prints(step["rawBody"], prints)
        Map.has_key?(step, "body") -> step["body"] |> resolve_body(prints) |> Jason.encode!()
        true -> nil
      end

    content_type =
      if Map.has_key?(step, "contentType"),
        do: step["contentType"],
        else: if(body, do: "application/json", else: nil)

    accept_language =
      if Map.has_key?(step, "acceptLanguage"), do: step["acceptLanguage"], else: @locale

    headers =
      auth.headers ++
        [{"accept", "application/json"}] ++
        if(content_type, do: [{"content-type", content_type}], else: []) ++
        if(accept_language, do: [{"accept-language", accept_language}], else: [])

    base = [user: user_key, action: "request", method: step["method"]]

    case resolve_path(step["path"], refs) do
      {:error, message} ->
        {base ++ [path: step["path"], status: nil, harness_error: message], nil}

      {:ok, path} ->
        # The Plug test adapter refuses a binary body without a content-type. Over HTTP,
        # Plug.Parsers never reads a body that has no content-type, so sending none is the
        # same request as far as Phoenix can tell.
        {body, base} =
          if body != nil and content_type == nil,
            do: {nil, base ++ [body_dropped: "no content-type; Plug.Parsers would not read it"]},
            else: {body, base}

        {response, raised} = dispatch_step(step["method"], path, headers, body)
        decoded = if response.body in [nil, ""], do: nil, else: decode(response.body)

        record =
          base ++
            [
              path: path,
              status: response.status,
              location: header(response.headers, "location"),
              content_type: header(response.headers, "content-type"),
              body: decoded,
              rendered_by: response.rendered_by,
              raised: raised
            ]

        {record, response_id(decoded)}
    end
  end

  defp dispatch_step(method, path, headers, body) do
    flush_sent()
    verb = method |> String.downcase() |> String.to_existing_atom()

    result =
      try do
        conn =
          Phoenix.ConnTest.build_conn()
          |> put_headers(headers)
          |> Phoenix.ConnTest.dispatch(Endpoint, verb, path, body)

        {response_from_conn(conn), nil}
      catch
        kind, reason ->
          {kind, reason} = unwrap(kind, reason)
          {sent_response() || render_exception(:endpoint, kind, reason), describe(kind, reason)}
      end

    flush_sent()
    result
  end

  defp response_id(%{"data" => %{"id" => id}}) when is_binary(id), do: id
  defp response_id(_body), do: nil

  defp resolve_prints(text, prints) do
    Regex.replace(@print_placeholder, text, fn _match, key, upper ->
      id = get_in(prints, [key, "id"]) || raise "Unknown print placeholder #{key}."
      if upper == ":upper", do: String.upcase(id), else: id
    end)
  end

  defp resolve_body(value, prints) when is_binary(value), do: resolve_prints(value, prints)

  defp resolve_body(value, prints) when is_list(value),
    do: Enum.map(value, &resolve_body(&1, prints))

  defp resolve_body(value, prints) when is_map(value) do
    Map.new(value, fn {key, item} -> {resolve_prints(key, prints), resolve_body(item, prints)} end)
  end

  defp resolve_body(value, _prints), do: value

  defp resolve_path(path, refs) do
    missing =
      @ref_placeholder
      |> Regex.scan(path)
      |> Enum.map(fn [_match, ref | _rest] -> ref end)
      |> Enum.reject(&Map.has_key?(refs, &1))

    if missing == [] do
      {:ok,
       Regex.replace(@ref_placeholder, path, fn _match, ref, upper ->
         id = Map.fetch!(refs, ref)
         if upper == ":upper", do: String.upcase(id), else: id
       end)}
    else
      {:error, "Step #{Enum.join(missing, ", ")} returned no id on this side."}
    end
  end

  # -- EXPLAIN context timing (Task 4.3) ------------------------------------------------------

  @event [:grimoire, :repo, :query]

  def handle_query(_event, _measurements, metadata, _config) do
    case Process.get(:collection_parity_capture) do
      nil ->
        :ok

      captured ->
        Process.put(:collection_parity_capture, [
          %{sql: metadata.query, params: metadata.params} | captured
        ])
    end
  end

  defp run_explain(session, fixture_path, out_path, runs) do
    user = harness_user!()
    fixture = fixture_path |> File.read!() |> resolve_owner(user.id)
    %{num_rows: inserted} = Repo.query!(fixture)
    Repo.query!("ANALYZE cards")
    scope = Scope.for_user(user)

    :ok =
      :telemetry.attach("collection-parity-capture", @event, &__MODULE__.handle_query/4, nil)

    # Two plain calls warm the cache; the third call's statements are the ones timed.
    Grimoire.Collection.list_cards(scope)
    Grimoire.Collection.list_cards(scope)
    Process.put(:collection_parity_capture, [])
    summaries = Grimoire.Collection.list_cards(scope)
    captured = Process.delete(:collection_parity_capture) |> Enum.reverse()
    :telemetry.detach("collection-parity-capture")

    statements = Enum.map(captured, &time_statement(&1, runs))

    document = %{
      side: "phoenix-explain",
      utc_date: Date.utc_today(),
      generated_at: DateTime.utc_now(),
      role: session.role,
      database: session.database,
      fixture_rows: inserted,
      groups: length(summaries),
      copies: summaries |> Enum.map(& &1.copy_count) |> Enum.sum(),
      runs: runs,
      explain: "EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON)",
      statements: statements,
      summed_median_execution_ms:
        statements |> Enum.map(& &1.median_execution_ms) |> Enum.sum() |> Float.round(3)
    }

    File.mkdir_p!(Path.dirname(out_path))
    File.write!(out_path, Jason.encode_to_iodata!(document, pretty: true))

    IO.puts(
      "Timed #{length(statements)} statements for #{document.groups} groups and " <>
        "#{document.copies} copies; summed median execution #{document.summed_median_execution_ms} ms."
    )
  end

  defp time_statement(%{sql: sql, params: params}, runs) do
    Enum.each(1..2, fn _ -> explain_once(sql, params) end)
    samples = Enum.map(1..runs, fn _ -> explain_once(sql, params) end)
    %{rows: text_rows} = Repo.query!("EXPLAIN (ANALYZE, BUFFERS) " <> sql, params)

    %{
      sql: sql,
      execution_ms: Enum.map(samples, & &1["Execution Time"]),
      planning_ms: Enum.map(samples, & &1["Planning Time"]),
      median_execution_ms: samples |> Enum.map(& &1["Execution Time"]) |> median(),
      median_planning_ms: samples |> Enum.map(& &1["Planning Time"]) |> median(),
      text_plan: Enum.map(text_rows, &hd/1)
    }
  end

  defp explain_once(sql, params) do
    %{rows: [[document]]} =
      Repo.query!("EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) " <> sql, params)

    document = if is_binary(document), do: Jason.decode!(document), else: document
    hd(document)
  end

  defp median(values) do
    sorted = Enum.sort(values)
    count = length(sorted)
    middle = div(count, 2)

    if rem(count, 2) == 1,
      do: Enum.at(sorted, middle),
      else: (Enum.at(sorted, middle - 1) + Enum.at(sorted, middle)) / 2
  end
end

CollectionParity.Reference.main(System.argv())
