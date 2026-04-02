defmodule GrimoireWeb.UserAuth do
  @moduledoc """
  Session and LiveView authentication helpers built on top of `phx.gen.auth`.
  """

  use GrimoireWeb, :verified_routes

  require Logger

  import Plug.Conn
  import Phoenix.Controller

  alias Grimoire.Accounts
  alias Grimoire.Accounts.Scope
  alias Grimoire.Localization

  @live_view_product_capabilities %{
    GrimoireWeb.AnalyticsLive.Index => :analytics
  }

  # Make the remember me cookie valid for 14 days. This should match
  # the session validity setting in UserToken.
  @max_cookie_age_in_days 14
  @remember_me_cookie "_grimoire_web_user_remember_me"
  @remember_me_options [
    sign: true,
    max_age: @max_cookie_age_in_days * 24 * 60 * 60,
    same_site: "Lax"
  ]

  # How old the session token should be before a new one is issued. When a request is made
  # with a session token older than this value, then a new session token will be created
  # and the session and remember-me cookies (if set) will be updated with the new token.
  # Lowering this value will result in more tokens being created by active users. Increasing
  # it will result in less time before a session token expires for a user to get issued a new
  # token. This can be set to a value greater than `@max_cookie_age_in_days` to disable
  # the reissuing of tokens completely.
  @session_reissue_age_in_days 7
  @authorize_return_to_session_key :authorize_return_to
  @authorize_return_to_validity_in_seconds 15 * 60
  @authorize_return_to_prefixes ["/openid/authorize", "/oauth/authorize"]

  @doc """
  Logs the user in.

  Redirects to a stored first-party OAuth/OIDC continuation when present,
  otherwise falls back to the session's `:user_return_to` path or `signed_in_path/1`.
  """
  def log_in_user(conn, user, params \\ %{}) do
    {authorize_return_to, conn} = pop_authorize_return_to(conn)
    user_return_to = get_session(conn, :user_return_to)

    locale =
      Localization.resolve_locale(
        user.preferred_locale,
        get_session(conn, :preferred_locale),
        request_accept_language(conn)
      )

    user =
      user
      |> Accounts.maybe_seed_user_locale(locale)
      |> Accounts.mark_user_authenticated()

    redirect_to = authorize_return_to || user_return_to || signed_in_path(conn)

    conn
    |> create_or_extend_session(user, params, locale)
    |> delete_session(@authorize_return_to_session_key)
    |> delete_session(:user_return_to)
    |> redirect(to: redirect_to)
  end

  @doc """
  Logs the user out.

  It clears all session data for safety. See renew_session.
  """
  def log_out_user(conn, opts \\ []) do
    user_token = get_session(conn, :user_token)
    user_token && Accounts.delete_user_session_token(user_token)

    if live_socket_id = get_session(conn, :live_socket_id) do
      GrimoireWeb.Endpoint.broadcast(live_socket_id, "disconnect", %{})
    end

    redirect_to = Keyword.get(opts, :redirect_to, ~p"/users/log-in")

    preserve_session_keys =
      opts
      |> Keyword.get(:preserve_session_keys, [])
      |> Kernel.++([:preferred_locale])

    conn
    |> renew_session(nil, preserve_session_keys)
    |> delete_resp_cookie(@remember_me_cookie, @remember_me_options)
    |> redirect(to: redirect_to)
  end

  @doc """
  Stores a validated first-party OAuth/OIDC continuation in the session.
  """
  def store_authorize_return_to(conn), do: store_authorize_return_to(conn, current_path(conn))

  def store_authorize_return_to(conn, path) when is_binary(path) do
    case authorize_return_to_payload(path) do
      {:ok, payload} -> put_session(conn, @authorize_return_to_session_key, payload)
      :error -> delete_session(conn, @authorize_return_to_session_key)
    end
  end

  @doc """
  Returns the login path used when a first-party OAuth/OIDC request needs browser auth.
  """
  def authorize_login_path, do: ~p"/users/log-in?continue=authorize"

  @doc """
  Authenticates the user by looking into the session and remember me token.

  Will reissue the session token if it is older than the configured age.
  """
  def fetch_current_scope_for_user(conn, _opts) do
    with {token, conn} <- ensure_user_token(conn),
         {user, token_inserted_at} <- Accounts.get_user_by_session_token(token) do
      conn
      |> assign(:current_scope, Scope.for_user(user))
      |> maybe_reissue_user_session_token(user, token_inserted_at)
    else
      nil -> assign(conn, :current_scope, Scope.for_user(nil))
    end
  end

  defp ensure_user_token(conn) do
    if token = get_session(conn, :user_token) do
      {token, conn}
    else
      conn = fetch_cookies(conn, signed: [@remember_me_cookie])

      if token = conn.cookies[@remember_me_cookie] do
        {token, conn |> put_token_in_session(token) |> put_session(:user_remember_me, true)}
      else
        nil
      end
    end
  end

  # Reissue the session token if it is older than the configured reissue age.
  defp maybe_reissue_user_session_token(conn, user, token_inserted_at) do
    token_age = DateTime.diff(DateTime.utc_now(:second), token_inserted_at, :day)

    if token_age >= @session_reissue_age_in_days do
      create_or_extend_session(
        conn,
        user,
        %{},
        Localization.resolve_locale(
          user.preferred_locale,
          get_session(conn, :preferred_locale),
          nil
        )
      )
    else
      conn
    end
  end

  # This function is the one responsible for creating session tokens
  # and storing them safely in the session and cookies. It may be called
  # either when logging in, during sudo mode, or to renew a session which
  # will soon expire.
  #
  # When the session is created, rather than extended, the renew_session
  # function will clear the session to avoid fixation attacks. See the
  # renew_session function to customize this behaviour.
  defp create_or_extend_session(conn, user, params, locale) do
    token = Accounts.generate_user_session_token(user)
    remember_me = get_session(conn, :user_remember_me)

    conn
    |> renew_session(user, [:preferred_locale])
    |> put_session(:preferred_locale, locale)
    |> put_token_in_session(token)
    |> maybe_write_remember_me_cookie(token, params, remember_me)
  end

  defp renew_session(conn, user, []) do
    if same_user?(conn, user) do
      conn
    else
      delete_csrf_token()

      conn
      |> configure_session(renew: true)
      |> clear_session()
    end
  end

  # This function renews the session ID and erases the whole
  # session to avoid fixation attacks. If there is any data
  # in the session you may want to preserve after log in/log out,
  # you must explicitly fetch the session data before clearing
  # and then immediately set it after clearing, for example:
  #
  #     defp renew_session(conn, _user) do
  #       delete_csrf_token()
  #       preferred_locale = get_session(conn, :preferred_locale)
  #
  #       conn
  #       |> configure_session(renew: true)
  #       |> clear_session()
  #       |> put_session(:preferred_locale, preferred_locale)
  #     end
  #
  defp renew_session(conn, user, preserve_session_keys) do
    if same_user?(conn, user) do
      conn
    else
      delete_csrf_token()

      preserved_session_values =
        preserve_session_keys
        |> Enum.uniq()
        |> Enum.map(fn key -> {key, get_session(conn, key)} end)
        |> Enum.reject(fn {_key, value} -> is_nil(value) end)

      conn
      |> configure_session(renew: true)
      |> clear_session()
      |> restore_session_values(preserved_session_values)
    end
  end

  defp maybe_write_remember_me_cookie(conn, token, %{"remember_me" => "true"}, _),
    do: write_remember_me_cookie(conn, token)

  defp maybe_write_remember_me_cookie(conn, token, _params, true),
    do: write_remember_me_cookie(conn, token)

  defp maybe_write_remember_me_cookie(conn, _token, _params, _), do: conn

  defp write_remember_me_cookie(conn, token) do
    conn
    |> put_session(:user_remember_me, true)
    |> put_resp_cookie(@remember_me_cookie, token, @remember_me_options)
  end

  defp put_token_in_session(conn, token) do
    conn
    |> put_session(:user_token, token)
    |> put_session(:live_socket_id, user_session_topic(token))
  end

  @doc """
  Disconnects existing sockets for the given tokens.
  """
  def disconnect_sessions(tokens) do
    Enum.each(tokens, fn %{token: token} ->
      GrimoireWeb.Endpoint.broadcast(user_session_topic(token), "disconnect", %{})
    end)
  end

  defp user_session_topic(token), do: "users_sessions:#{Base.url_encode64(token)}"

  @doc """
  Handles mounting and authenticating the current_scope in LiveViews.

  ## `on_mount` arguments

    * `:mount_current_scope` - Assigns current_scope
      to socket assigns based on user_token, or nil if
      there's no user_token or no matching user.

    * `:require_authenticated` - Authenticates the user from the session,
      and assigns the current_scope to socket assigns based
      on user_token.
      Redirects to login page if there's no logged user.

    * `:require_admin_user` - Authenticates the user from the session,
      requires `current_scope.user.is_admin`, and redirects safely when
      the browser session is anonymous or signed in without admin access.

      When the mounted LiveView is mapped in `@live_view_product_capabilities`,
      `:require_authenticated` also enforces that product capability through the
      shared Accounts seam before allowing the mount to continue.

  ## Examples

  Use the `on_mount` lifecycle macro in LiveViews to mount or authenticate
  the `current_scope`:

      defmodule GrimoireWeb.PageLive do
        use GrimoireWeb, :live_view

        on_mount {GrimoireWeb.UserAuth, :mount_current_scope}
        ...
      end

  Or use the `live_session` of your router to invoke the on_mount callback:

      live_session :authenticated, on_mount: [{GrimoireWeb.UserAuth, :require_authenticated}] do
        live "/profile", ProfileLive, :index
      end
  """
  def on_mount(:mount_current_scope, _params, session, socket) do
    {:cont, mount_current_scope(socket, session)}
  end

  def on_mount(:require_authenticated, _params, session, socket) do
    socket = mount_current_scope(socket, session)

    case get_in(socket.assigns, [:current_scope, Access.key(:user)]) do
      %Accounts.User{} ->
        case authorize_live_view_capability(socket) do
          :ok ->
            {:cont, socket}

          {:error, message} ->
            socket =
              socket
              |> Phoenix.LiveView.put_flash(:error, message)
              |> Phoenix.LiveView.redirect(to: ~p"/cards")

            {:halt, socket}
        end

      _ ->
        socket =
          socket
          |> Phoenix.LiveView.put_flash(:error, "You must log in to access this page.")
          |> Phoenix.LiveView.redirect(to: ~p"/users/log-in")

        {:halt, socket}
    end
  end

  def on_mount(:require_admin_user, _params, session, socket) do
    socket = mount_current_scope(socket, session)

    case get_in(socket.assigns, [:current_scope, Access.key(:user)]) do
      %Accounts.User{is_admin: true} ->
        {:cont, socket}

      %Accounts.User{} ->
        socket =
          socket
          |> Phoenix.LiveView.put_flash(
            :error,
            "You must be an internal admin to access this page."
          )
          |> Phoenix.LiveView.redirect(to: ~p"/cards")

        {:halt, socket}

      _ ->
        socket =
          socket
          |> Phoenix.LiveView.put_flash(:error, "You must log in to access this page.")
          |> Phoenix.LiveView.redirect(to: ~p"/users/log-in")

        {:halt, socket}
    end
  end

  def on_mount(:require_sudo_mode, _params, session, socket) do
    socket = mount_current_scope(socket, session)

    if Accounts.sudo_mode?(socket.assigns.current_scope.user, -10) do
      {:cont, socket}
    else
      socket =
        socket
        |> Phoenix.LiveView.put_flash(:error, "You must re-authenticate to access this page.")
        |> Phoenix.LiveView.redirect(to: ~p"/users/log-in")

      {:halt, socket}
    end
  end

  defp mount_current_scope(socket, session) do
    socket =
      Phoenix.Component.assign_new(socket, :current_scope, fn ->
        {user, _} =
          if user_token = session["user_token"] do
            Accounts.get_user_by_session_token(user_token)
          end || {nil, nil}

        Scope.for_user(user)
      end)

    locale =
      Localization.resolve_locale(
        get_in(socket.assigns, [:current_scope, Access.key(:user), Access.key(:preferred_locale)]),
        session["preferred_locale"],
        nil
      )

    socket
    |> Phoenix.Component.assign(:current_locale, locale)
    |> Phoenix.Component.assign(:locale, locale)
  end

  defp request_accept_language(conn) do
    conn
    |> get_req_header("accept-language")
    |> List.first()
  end

  @doc "Returns the path to redirect to after log in."
  # the user was already logged in, redirect to the collection
  def signed_in_path(%Plug.Conn{assigns: %{current_scope: %Scope{user: %Accounts.User{}}}}) do
    ~p"/cards"
  end

  def signed_in_path(_), do: ~p"/"

  @doc """
  Plug for routes that require the user to be authenticated.
  """
  def require_authenticated_user(conn, _opts) do
    if conn.assigns.current_scope && conn.assigns.current_scope.user do
      conn
    else
      conn
      |> put_flash(:error, "You must log in to access this page.")
      |> maybe_store_return_to()
      |> redirect(to: ~p"/users/log-in")
      |> halt()
    end
  end

  @doc """
  Plug for browser routes that require the user to be an internal admin.
  """
  def require_admin_user(conn, _opts) do
    case get_in(conn.assigns, [:current_scope, Access.key(:user)]) do
      %Accounts.User{is_admin: true} ->
        conn

      %Accounts.User{} ->
        conn
        |> put_flash(:error, "You must be an internal admin to access this page.")
        |> redirect(to: signed_in_path(conn))
        |> halt()

      _ ->
        conn
        |> put_flash(:error, "You must log in to access this page.")
        |> maybe_store_return_to()
        |> redirect(to: ~p"/users/log-in")
        |> halt()
    end
  end

  @doc """
  Plug for browser routes that require a product capability.
  """
  def require_product_capability(conn, capability) when is_atom(capability) do
    case authorize_product_capability(Map.get(conn.assigns, :current_scope), capability) do
      :ok ->
        conn

      {:error, message} ->
        conn
        |> put_flash(:error, message)
        |> redirect(to: signed_in_path(conn))
        |> halt()

      :unauthenticated ->
        conn
        |> put_flash(:error, "You must log in to access this page.")
        |> maybe_store_return_to()
        |> redirect(to: ~p"/users/log-in")
        |> halt()
    end
  end

  defp authorize_live_view_capability(socket) do
    case Map.get(@live_view_product_capabilities, socket.view) do
      nil -> :ok
      capability -> authorize_product_capability(socket.assigns.current_scope, capability)
    end
  end

  defp authorize_product_capability(scope, capability) when is_atom(capability) do
    case get_in(scope, [Access.key(:user)]) do
      %Accounts.User{} = user ->
        if Accounts.has_product_capability?(scope, capability) do
          :ok
        else
          log_product_capability_denied(user, capability)
          {:error, product_capability_denied_message(capability)}
        end

      _ ->
        :unauthenticated
    end
  end

  defp product_capability_denied_message(:analytics) do
    "Premium analytics are not enabled for your account yet. Ask an operator to grant analytics access."
  end

  defp product_capability_denied_message(capability) do
    "Your account does not have the #{capability} capability required for this page."
  end

  defp log_product_capability_denied(%Accounts.User{id: user_id}, capability) do
    Logger.warning("product capability denied user_id=#{user_id} capability=#{capability}")
  end

  defp maybe_store_return_to(%{method: "GET"} = conn) do
    put_session(conn, :user_return_to, current_path(conn))
  end

  defp maybe_store_return_to(conn), do: conn

  defp pop_authorize_return_to(conn) do
    case get_session(conn, @authorize_return_to_session_key) do
      %{"path" => path, "inserted_at" => inserted_at} = _payload ->
        conn = delete_session(conn, @authorize_return_to_session_key)

        if valid_authorize_return_to?(path, inserted_at) do
          {path, conn}
        else
          {nil, conn}
        end

      _ ->
        {nil, delete_session(conn, @authorize_return_to_session_key)}
    end
  end

  defp authorize_return_to_payload(path) do
    sanitized_path = sanitize_authorize_path(path)

    if valid_authorize_path?(sanitized_path) do
      {:ok,
       %{
         "path" => sanitized_path,
         "inserted_at" => DateTime.utc_now(:second) |> DateTime.to_unix()
       }}
    else
      :error
    end
  end

  defp valid_authorize_return_to?(path, inserted_at)
       when is_binary(path) and is_integer(inserted_at) do
    valid_authorize_path?(path) and
      System.system_time(:second) - inserted_at <= @authorize_return_to_validity_in_seconds
  end

  defp valid_authorize_return_to?(_, _), do: false

  defp valid_authorize_path?(path) when is_binary(path) do
    Enum.any?(@authorize_return_to_prefixes, &String.starts_with?(path, &1))
  end

  defp valid_authorize_path?(_path), do: false

  defp sanitize_authorize_path(path) when is_binary(path) do
    uri = URI.parse(path)

    query =
      uri.query
      |> decode_query()
      |> Map.drop(["max_age"])
      |> drop_prompt_param()
      |> encode_query()

    uri
    |> Map.put(:query, query)
    |> URI.to_string()
  end

  defp decode_query(nil), do: %{}
  defp decode_query(query), do: URI.decode_query(query)

  defp encode_query(query_params) when map_size(query_params) == 0, do: nil
  defp encode_query(query_params), do: URI.encode_query(query_params)

  defp drop_prompt_param(params) do
    case Map.get(params, "prompt") do
      value when value in ["login", "none"] -> Map.delete(params, "prompt")
      _ -> params
    end
  end

  defp restore_session_values(conn, preserved_session_values) do
    Enum.reduce(preserved_session_values, conn, fn {key, value}, conn ->
      put_session(conn, key, value)
    end)
  end

  defp same_user?(conn, %Accounts.User{id: user_id}) do
    get_in(conn.assigns, [:current_scope, Access.key(:user), Access.key(:id)]) == user_id
  end

  defp same_user?(_conn, _user), do: false
end
