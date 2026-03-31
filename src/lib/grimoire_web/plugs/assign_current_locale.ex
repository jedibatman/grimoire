defmodule GrimoireWeb.Plugs.AssignCurrentLocale do
  @moduledoc """
  Resolves and assigns the current display locale for browser and API requests.
  """

  import Plug.Conn

  alias Grimoire.Localization

  @session_key :preferred_locale

  def init(opts), do: opts

  def call(conn, _opts) do
    locale =
      Localization.resolve_locale(
        get_in(conn.assigns, [:current_scope, Access.key(:user), Access.key(:preferred_locale)]),
        session_locale(conn),
        accept_language(conn)
      )

    conn
    |> assign(:current_locale, locale)
    |> assign(:locale, locale)
    |> maybe_put_session_locale(locale)
  end

  defp accept_language(conn) do
    conn
    |> get_req_header("accept-language")
    |> List.first()
  end

  defp session_locale(conn) do
    if session_fetched?(conn), do: get_session(conn, @session_key), else: nil
  end

  defp maybe_put_session_locale(conn, locale) do
    if session_fetched?(conn) and get_session(conn, @session_key) != locale do
      put_session(conn, @session_key, locale)
    else
      conn
    end
  end

  defp session_fetched?(conn), do: conn.private[:plug_session_fetch] == :done
end
