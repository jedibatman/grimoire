# Read-only Phoenix reference for the catalog differential (design Decision 10, Task 4.1) and
# the Phoenix statement baseline for the performance budget (Task 4.2).
#
# Run from the repository root (the Mix project root) with `mix run --no-start`, against a
# disposable database only, connected as a read-only, non-superuser role:
#
#   MIX_ENV=dev DATABASE_URL=ecto://<reader>:<password>@127.0.0.1:<port>/<db> \
#     mix run --no-start scripts/target/catalog-parity/reference.exs \
#       --corpus scripts/target/catalog-parity/corpus.full.json --locale en-US \
#       --out .tmp/catalog-parity/reference.en-US.json
#
#   ... reference.exs --explain scripts/target/catalog-parity/workloads.json \
#       --runs 7 --out .tmp/catalog-parity/explain.json
#
# It starts only the Repo (one connection, no Oban, no endpoint), refuses to run unless the
# session is read-only and the role is not a superuser, and calls the Phoenix catalog context and
# `GrimoireWeb.CatalogJSON` exactly as `GrimoireWeb.CatalogController` does. No file under `src/`
# is read for anything but the frozen code it executes.
defmodule CatalogParity.Reference do
  @moduledoc false

  alias Grimoire.Catalog
  alias Grimoire.Repo
  alias GrimoireWeb.{CatalogJSON, ErrorJSON}

  @event [:grimoire, :repo, :query]
  @explain "EXPLAIN (ANALYZE, BUFFERS, SETTINGS, FORMAT JSON) "

  def main(argv) do
    {opts, rest, invalid} =
      OptionParser.parse(argv,
        strict: [
          corpus: :string,
          locale: :string,
          out: :string,
          explain: :string,
          runs: :integer,
          warmups: :integer
        ]
      )

    if invalid != [] or rest != [] do
      raise "Unsupported arguments: #{inspect(invalid ++ rest)}"
    end

    out = Keyword.fetch!(opts, :out)
    Logger.configure(level: :warning)
    start_repo!()
    session = read_only_guard!()
    :ok = :telemetry.attach("catalog-parity-capture", @event, &__MODULE__.handle_query/4, nil)

    document =
      case Keyword.fetch(opts, :explain) do
        {:ok, workloads_path} ->
          explain(workloads_path, Keyword.get(opts, :runs, 7), Keyword.get(opts, :warmups, 2))

        :error ->
          reference(Keyword.fetch!(opts, :corpus), Keyword.fetch!(opts, :locale))
      end

    File.mkdir_p!(Path.dirname(out))
    File.write!(out, Jason.encode_to_iodata!(Map.put(document, :session, session), pretty: true))
    IO.puts("wrote #{out}")
  end

  # -- Repo and guards ------------------------------------------------------------------------

  defp start_repo! do
    for app <- [:telemetry, :jason, :decimal, :postgrex, :ecto_sql] do
      {:ok, _} = Application.ensure_all_started(app)
    end

    {:ok, _} =
      Repo.start_link(
        pool_size: 1,
        log: false,
        after_connect:
          {Postgrex, :query!, ["SET SESSION CHARACTERISTICS AS TRANSACTION READ ONLY", []]}
      )
  end

  defp read_only_guard! do
    %{rows: [[user, read_only, default_read_only, superuser]]} =
      Repo.query!("""
      SELECT current_user,
             current_setting('transaction_read_only'),
             current_setting('default_transaction_read_only'),
             (SELECT rolsuper FROM pg_roles WHERE rolname = current_user)
      """)

    unless read_only == "on" and superuser == false do
      raise "Refusing: the session must be read-only and the role must not be a superuser."
    end

    %{
      role: user,
      transaction_read_only: read_only,
      default_transaction_read_only: default_read_only,
      superuser: superuser,
      utc_date: Date.utc_today()
    }
  end

  # -- Statement capture ----------------------------------------------------------------------

  def handle_query(_event, measurements, metadata, _config) do
    case Process.get(:catalog_parity_capture) do
      nil ->
        :ok

      captured ->
        query_ms =
          case measurements[:query_time] do
            nil -> nil
            native -> System.convert_time_unit(native, :native, :microsecond) / 1000
          end

        Process.put(:catalog_parity_capture, [
          %{sql: metadata.query, params: metadata.params, query_ms: query_ms} | captured
        ])
    end
  end

  defp capture(fun) do
    Process.put(:catalog_parity_capture, [])
    result = fun.()
    captured = Process.delete(:catalog_parity_capture) |> Enum.reverse()
    {result, captured}
  end

  # -- Reference run --------------------------------------------------------------------------

  defp reference(corpus_path, locale) do
    corpus = corpus_path |> File.read!() |> Jason.decode!()

    {results, statements} =
      Enum.reduce(corpus["entries"], {%{}, %{}}, fn entry, {results, statements} ->
        {result, captured} = capture(fn -> run_entry(entry, locale, results) end)

        {Map.put(results, entry["id"], result),
         Map.put(statements, entry["id"], Enum.map(captured, &Map.delete(&1, :params)))}
      end)

    %{
      side: "phoenix",
      corpus: corpus["name"],
      locale: locale,
      utc_date: Date.utc_today(),
      generated_at: DateTime.utc_now(),
      results: results,
      statements: statements
    }
  end

  defp run_entry(entry, locale, results) do
    dispatch(entry, locale, results)
  rescue
    exception -> error_result(exception)
  end

  defp dispatch(%{"kind" => "index", "params" => pairs}, locale, _results) do
    params = pairs |> encode_query() |> Plug.Conn.Query.decode()

    case Catalog.search_mtg_oracle_cards(params) do
      {:ok, result} -> ok(CatalogJSON.index(%{result: result, current_locale: locale}))
      {:error, :catalog_not_synced} -> not_synced()
    end
  end

  defp dispatch(%{"kind" => "show"} = entry, locale, results) do
    with_card(resolve(entry["cardId"], results), fn card ->
      ok(CatalogJSON.show(%{oracle_card: card, current_locale: locale}))
    end)
  end

  defp dispatch(%{"kind" => "prints"} = entry, locale, results) do
    with_card(resolve(entry["cardId"], results), fn card ->
      grouped = Catalog.list_grouped_mtg_prints(card)

      ok(
        CatalogJSON.prints(%{oracle_card: card, grouped_prints: grouped, current_locale: locale})
      )
    end)
  end

  defp dispatch(%{"kind" => "print"} = entry, locale, results) do
    id = resolve(entry["printId"], results)

    with true <- Catalog.catalog_ready?() || {:error, :catalog_not_synced},
         {:ok, print} <- Catalog.fetch_mtg_print(id) do
      ok(CatalogJSON.print_show(%{print: print, current_locale: locale}))
    else
      {:error, :not_found} -> not_found()
      {:error, :catalog_not_synced} -> not_synced()
    end
  end

  defp with_card(id, render) do
    with true <- Catalog.catalog_ready?() || {:error, :catalog_not_synced},
         {:ok, card} <- Catalog.fetch_mtg_oracle_card(id) do
      render.(card)
    else
      {:error, :not_found} -> not_found()
      {:error, :catalog_not_synced} -> not_synced()
    end
  end

  defp resolve(id, _results) when is_binary(id), do: id

  defp resolve(%{"from" => from, "index" => index} = reference, results) do
    field = Map.get(reference, "field", "id")

    case get_in(results, [from, :body, "data"]) do
      list when is_list(list) -> list |> Enum.at(index) |> Map.fetch!(field)
      _ -> raise "Cannot resolve #{inspect(reference)}"
    end
  end

  defp encode_query(pairs) do
    Enum.map_join(pairs, "&", fn [key, value] ->
      URI.encode_www_form(key) <> "=" <> URI.encode_www_form(value)
    end)
  end

  defp ok(body), do: %{status: 200, body: body |> Jason.encode!() |> Jason.decode!()}

  defp not_found,
    do: %{status: 404, body: ErrorJSON.render("404.json", %{}) |> Jason.encode!() |> Jason.decode!()}

  defp not_synced, do: %{status: 503, error: %{reason: "catalog_not_synced"}}

  defp error_result(exception) do
    postgres_code =
      case exception do
        %Postgrex.Error{postgres: %{pg_code: code}} -> code
        _ -> nil
      end

    %{
      status: Plug.Exception.status(exception),
      error: %{
        exception: inspect(exception.__struct__),
        postgres_code: postgres_code,
        message: exception |> Exception.message() |> String.slice(0, 300)
      }
    }
  end

  # -- Statement baseline ---------------------------------------------------------------------

  defp explain(workloads_path, runs, warmups) do
    workloads = workloads_path |> File.read!() |> Jason.decode!()
    corpus_path = Path.join(Path.dirname(workloads_path), workloads["corpus"])
    corpus = corpus_path |> File.read!() |> Jason.decode!()
    locale = workloads["locale"]

    timed =
      Enum.map(workloads["workloads"], fn workload ->
        entry = workload["entries"] |> expand(corpus["entries"]) |> hd()
        # Two plain runs warm the cache; the third run's statements are the ones timed.
        run_entry(entry, locale, %{})
        run_entry(entry, locale, %{})
        {result, captured} = capture(fn -> run_entry(entry, locale, %{}) end)

        statements =
          Enum.map(captured, fn statement -> time_statement(statement, runs, warmups) end)

        %{
          id: workload["id"],
          budget: workload["budget"],
          entry: entry["id"],
          status: result.status,
          statement_count: length(statements),
          summed_median_execution_ms:
            statements |> Enum.map(& &1.median_execution_ms) |> sum_ms(),
          summed_median_planning_ms:
            statements |> Enum.map(& &1.median_planning_ms) |> sum_ms(),
          statements: statements
        }
      end)

    %{
      side: "phoenix-explain",
      utc_date: Date.utc_today(),
      generated_at: DateTime.utc_now(),
      runs: runs,
      warmups: warmups,
      explain: String.trim(@explain),
      workloads: timed
    }
  end

  defp expand(patterns, entries) do
    Enum.flat_map(patterns, fn pattern ->
      if String.ends_with?(pattern, "*") do
        prefix = String.trim_trailing(pattern, "*")

        Enum.filter(entries, fn entry ->
          String.starts_with?(entry["id"], prefix) and
            not String.ends_with?(entry["id"], ["-not-found", "-malformed-id"])
        end)
      else
        Enum.filter(entries, &(&1["id"] == pattern))
      end
    end)
  end

  defp time_statement(%{sql: sql, params: params}, runs, warmups) do
    Enum.each(1..warmups//1, fn _ -> explain_once(sql, params) end)
    samples = Enum.map(1..runs, fn _ -> explain_once(sql, params) end)
    last = List.last(samples)

    %{
      sql: sql,
      execution_ms: Enum.map(samples, & &1["Execution Time"]),
      planning_ms: Enum.map(samples, & &1["Planning Time"]),
      median_execution_ms: samples |> Enum.map(& &1["Execution Time"]) |> median(),
      median_planning_ms: samples |> Enum.map(& &1["Planning Time"]) |> median(),
      root: plan_root(last["Plan"]),
      plan_notes: last["Plan"] |> plan_nodes() |> Enum.uniq(),
      plan: last["Plan"]
    }
  end

  defp explain_once(sql, params) do
    %{rows: [[document]]} = Repo.query!(@explain <> sql, params)
    document = if is_binary(document), do: Jason.decode!(document), else: document
    hd(document)
  end

  defp sum_ms(values), do: Float.round(Enum.sum(values) * 1.0, 3)

  defp median(values) do
    sorted = Enum.sort(values)
    count = length(sorted)
    middle = div(count, 2)

    if rem(count, 2) == 1,
      do: Enum.at(sorted, middle),
      else: (Enum.at(sorted, middle - 1) + Enum.at(sorted, middle)) / 2
  end

  defp plan_root(plan) do
    Map.take(plan, [
      "Node Type",
      "Actual Rows",
      "Actual Total Time",
      "Shared Hit Blocks",
      "Shared Read Blocks",
      "Temp Read Blocks",
      "Temp Written Blocks"
    ])
  end

  defp plan_nodes(plan) do
    note =
      case plan do
        %{"Node Type" => "Seq Scan", "Relation Name" => relation} ->
          "Seq Scan on #{relation} (rows #{plan["Actual Rows"]} x loops #{plan["Actual Loops"]})"

        %{"Node Type" => type, "Index Name" => index, "Relation Name" => relation} ->
          "#{type} using #{index} on #{relation}"

        %{"Node Type" => "Sort"} = sort ->
          "Sort (#{sort["Sort Method"]}, #{sort["Sort Space Type"]} #{sort["Sort Space Used"]} kB)"

        %{"Node Type" => type} ->
          type
      end

    [note | Enum.flat_map(Map.get(plan, "Plans", []), &plan_nodes/1)]
  end
end

CatalogParity.Reference.main(System.argv())
