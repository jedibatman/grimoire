defmodule GrimoireWeb.Openid.AuthorizeController do
  @behaviour Boruta.Oauth.AuthorizeApplication

  use GrimoireWeb, :controller

  alias Boruta.Oauth.AuthorizeResponse
  alias Boruta.Oauth.Error
  alias Boruta.Oauth.ResourceOwner
  alias GrimoireWeb.UserAuth

  def oauth_module, do: Application.get_env(:grimoire, :oauth_module, Boruta.Oauth)

  def authorize(%Plug.Conn{} = conn, _params) do
    resource_owner = get_resource_owner(conn)

    conn
    |> continue_with(&prompt_redirection/1)
    |> continue_with(&max_age_redirection(&1, resource_owner))
    |> continue_with(&login_redirection/1)
    |> case do
      {:halt, conn} -> conn
      {:continue, conn} -> oauth_module().authorize(conn, resource_owner, __MODULE__)
    end
  end

  @impl Boruta.Oauth.AuthorizeApplication
  def authorize_success(
        conn,
        %AuthorizeResponse{} = response
      ) do
    redirect(conn, external: AuthorizeResponse.redirect_to_url(response))
  end

  @impl Boruta.Oauth.AuthorizeApplication
  def authorize_error(
        %Plug.Conn{} = conn,
        %Error{status: :unauthorized, error: :login_required} = error
      ) do
    redirect(conn, external: Error.redirect_to_url(error))
  end

  def authorize_error(
        %Plug.Conn{} = conn,
        %Error{status: :unauthorized, error: :invalid_resource_owner}
      ) do
    redirect_to_login(conn)
  end

  def authorize_error(
        conn,
        %Error{
          format: format
        } = error
      )
      when not is_nil(format) do
    redirect(conn, external: Error.redirect_to_url(error))
  end

  def authorize_error(
        conn,
        %Error{status: status, error: error, error_description: error_description} = oauth_error
      ) do
    if invalid_client_error?(oauth_error) do
      redirect_invalid_client(conn, "OpenID Connect")
    else
      conn
      |> put_status(status)
      |> html("""
      <main style="font-family: sans-serif; margin: 3rem auto; max-width: 42rem; line-height: 1.5;">
        <h1>OpenID Connect error: #{error}</h1>
        <p>#{error_description}</p>
      </main>
      """)
    end
  end

  defp prompt_redirection(%Plug.Conn{query_params: %{"prompt" => "login"}} = conn) do
    {:halt, redirect_to_fresh_login(conn)}
  end

  defp prompt_redirection(%Plug.Conn{} = conn), do: {:continue, conn}

  defp max_age_redirection(
         %Plug.Conn{query_params: %{"max_age" => max_age}} = conn,
         %ResourceOwner{} = resource_owner
       ) do
    case login_expired?(resource_owner, max_age) do
      true ->
        {:halt, redirect_to_fresh_login(conn)}

      false ->
        {:continue, conn}
    end
  end

  defp max_age_redirection(%Plug.Conn{} = conn, _resource_owner), do: {:continue, conn}

  defp login_expired?(%ResourceOwner{last_login_at: last_login_at}, max_age) do
    now = DateTime.utc_now() |> DateTime.to_unix()

    with "" <> max_age <- max_age,
         {max_age, _} <- Integer.parse(max_age),
         true <- now - DateTime.to_unix(last_login_at) >= max_age do
      true
    else
      _ -> false
    end
  end

  defp login_redirection(%Plug.Conn{assigns: %{current_user: _current_user}} = conn) do
    {:continue, conn}
  end

  defp login_redirection(%Plug.Conn{query_params: %{"prompt" => "none"}} = conn) do
    {:continue, conn}
  end

  defp login_redirection(%Plug.Conn{} = conn) do
    {:halt, redirect_to_login(conn)}
  end

  defp get_resource_owner(conn) do
    case conn.assigns[:current_user] do
      nil ->
        %ResourceOwner{sub: nil}

      current_user ->
        %ResourceOwner{
          sub: to_string(current_user.id),
          username: current_user.email,
          last_login_at: current_user.last_login_at
        }
    end
  end

  defp redirect_to_login(conn) do
    conn
    |> UserAuth.store_authorize_return_to()
    |> redirect(to: UserAuth.authorize_login_path())
  end

  defp redirect_to_fresh_login(conn) do
    conn
    |> UserAuth.store_authorize_return_to()
    |> UserAuth.log_out_user(
      redirect_to: UserAuth.authorize_login_path(),
      preserve_session_keys: [:authorize_return_to]
    )
  end

  defp redirect_invalid_client(conn, protocol) do
    conn
    |> put_flash(:error, "#{protocol} client is invalid or its redirect URI is not allowed.")
    |> redirect(to: fallback_path(conn))
  end

  defp fallback_path(conn) do
    case conn.assigns[:current_user] do
      nil -> ~p"/users/log-in"
      _user -> UserAuth.signed_in_path(conn)
    end
  end

  defp invalid_client_error?(%Error{format: nil, error_description: error_description})
       when is_binary(error_description) do
    Enum.any?(
      ["Invalid client_id or redirect_uri", "#/client_id", "#/redirect_uri"],
      &String.contains?(error_description, &1)
    )
  end

  defp invalid_client_error?(_error), do: false

  defp continue_with({:halt, conn}, _step), do: {:halt, conn}
  defp continue_with({:continue, conn}, step), do: step.(conn)
  defp continue_with(%Plug.Conn{} = conn, step), do: step.(conn)
end
