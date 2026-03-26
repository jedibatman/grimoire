defmodule GrimoireWeb.Oauth.AuthorizeController do
  @behaviour Boruta.Oauth.AuthorizeApplication

  use GrimoireWeb, :controller

  alias Boruta.Oauth.AuthorizeResponse
  alias Boruta.Oauth.Error
  alias Boruta.Oauth.ResourceOwner
  alias GrimoireWeb.UserAuth

  def oauth_module, do: Application.get_env(:grimoire, :oauth_module, Boruta.Oauth)

  def authorize(%Plug.Conn{} = conn, _params) do
    current_user = conn.assigns[:current_user]

    authorize_response(
      conn,
      current_user
    )
  end

  defp authorize_response(conn, %_{} = current_user) do
    conn
    |> oauth_module().authorize(
      %ResourceOwner{sub: to_string(current_user.id), username: current_user.email},
      __MODULE__
    )
  end

  defp authorize_response(conn, _params) do
    redirect_to_login(conn)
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
        %Error{status: :unauthorized}
      ) do
    redirect_to_login(conn)
  end

  def authorize_error(
        conn,
        %Error{format: format} = error
      )
      when not is_nil(format) do
    conn
    |> redirect(external: Error.redirect_to_url(error))
  end

  def authorize_error(
        conn,
        %Error{status: status, error: error, error_description: error_description} = oauth_error
      ) do
    if invalid_client_error?(oauth_error) do
      redirect_invalid_client(conn, "OAuth")
    else
      conn
      |> put_status(status)
      |> html("""
      <main style="font-family: sans-serif; margin: 3rem auto; max-width: 42rem; line-height: 1.5;">
        <h1>OAuth error: #{error}</h1>
        <p>#{error_description}</p>
      </main>
      """)
    end
  end

  @impl Boruta.Oauth.AuthorizeApplication
  def preauthorize_success(_conn, _response), do: :ok

  @impl Boruta.Oauth.AuthorizeApplication
  def preauthorize_error(_conn, _response), do: :ok

  defp redirect_to_login(conn) do
    conn
    |> put_flash(:error, "You must log in to continue the OAuth authorization flow.")
    |> UserAuth.store_authorize_return_to()
    |> redirect(to: UserAuth.authorize_login_path())
  end

  defp redirect_invalid_client(conn, protocol) do
    destination =
      case conn.assigns[:current_user] do
        nil -> ~p"/users/log-in"
        _user -> UserAuth.signed_in_path(conn)
      end

    conn
    |> put_flash(:error, "#{protocol} client is invalid or its redirect URI is not allowed.")
    |> redirect(to: destination)
  end

  defp invalid_client_error?(%Error{format: nil, error_description: error_description})
       when is_binary(error_description) do
    Enum.any?(
      ["Invalid client_id or redirect_uri", "#/client_id", "#/redirect_uri"],
      &String.contains?(error_description, &1)
    )
  end

  defp invalid_client_error?(_error), do: false
end
