defmodule Grimoire.Collection.Export do
  @moduledoc """
  Exports logical collection backups as grouped JSON payloads.

  The export format is app-level and grouped by visible collection summary so it
  can be restored later without depending on the current one-row-per-copy
  storage layout.
  """

  import Ecto.Query, warn: false

  alias Grimoire.Accounts.{Scope, User}
  alias Grimoire.Collection
  alias Grimoire.Repo

  @type export_result :: %{
          path: String.t(),
          payload: map()
        }

  @doc """
  Exports grouped collection data to a timestamped JSON file.

  Options:

    * `:path` - explicit output path
    * `:user_email` - restrict the export to one user email
  """
  @spec export!(keyword()) :: export_result()
  def export!(opts \\ []) do
    payload = build_payload(opts)
    path = Keyword.get(opts, :path, default_export_path())

    File.mkdir_p!(Path.dirname(path))
    File.write!(path, Jason.encode_to_iodata!(payload, pretty: true))

    %{path: path, payload: payload}
  end

  @doc """
  Builds the grouped JSON payload without writing it to disk.
  """
  @spec build_payload(keyword()) :: map()
  def build_payload(opts \\ []) do
    %{
      format_version: 1,
      exported_at: DateTime.utc_now() |> DateTime.truncate(:second) |> DateTime.to_iso8601(),
      app: "grimoire",
      users: opts |> load_users() |> Enum.map(&export_user/1)
    }
  end

  @doc """
  Returns the default export path under `tmp/backups/`.
  """
  @spec default_export_path() :: String.t()
  def default_export_path do
    timestamp =
      DateTime.utc_now()
      |> DateTime.truncate(:second)
      |> Calendar.strftime("%Y%m%dT%H%M%SZ")

    "tmp/backups/collection-export-#{timestamp}.json"
  end

  defp load_users(opts) do
    user_email = opts |> Keyword.get(:user_email) |> normalize_optional_string()

    query =
      from(user in User,
        join: card in assoc(user, :cards),
        distinct: true,
        order_by: [asc: user.inserted_at]
      )

    query =
      if user_email do
        from(user in query, where: user.email == ^user_email)
      else
        query
      end

    Repo.all(query)
  end

  defp export_user(%User{} = user) do
    summaries = user |> Scope.for_user() |> Collection.list_cards()

    %{
      email: user.email,
      grouped_entry_count: length(summaries),
      total_copies: Enum.sum(Enum.map(summaries, & &1.copy_count)),
      cards: Enum.map(summaries, &export_summary/1)
    }
  end

  defp export_summary(summary) do
    %{
      game: summary.game,
      name: summary.name,
      set_code: summary.set_code,
      collector_number: summary.collector_number,
      catalog_print_id: summary.catalog_print_id,
      finish: summary.finish,
      condition: summary.condition,
      notes: summary.notes,
      quantity: summary.copy_count
    }
  end

  defp normalize_optional_string(nil), do: nil

  defp normalize_optional_string(value) when is_binary(value) do
    case String.trim(value) do
      "" -> nil
      normalized -> normalized
    end
  end

  defp normalize_optional_string(value), do: value
end
