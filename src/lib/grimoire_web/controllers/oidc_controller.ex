defmodule GrimoireWeb.OIDCController do
  @moduledoc """
  Handles browser-based external OIDC login and account linking flows.
  """

  use GrimoireWeb, :controller

  alias Grimoire.Accounts
  alias Grimoire.Accounts.User
  alias Grimoire.OIDC
  alias GrimoireWeb.UserAuth

  @login_intent "login"
  @link_intent "link"

  def request(conn, %{"provider" => provider}) do
    start_authorization(conn, provider, @login_intent, nil, UserAuth.signed_in_path(conn))
  end

  def request_link(conn, %{"provider" => provider}) do
    current_user = conn.assigns.current_scope.user
    start_authorization(conn, provider, @link_intent, current_user, ~p"/users/settings")
  end

  def callback(conn, %{"provider" => provider} = params) do
    with {:ok, payload, conn} <- pop_session_payload(conn, provider),
         redirect_uri <- url(~p"/auth/#{provider}/callback"),
         {:ok, %{user: claims}} <-
           OIDC.callback(provider, redirect_uri, params, payload["session_params"]),
         {:ok, provider_config} <- OIDC.fetch_provider(provider),
         {:ok, subject} <- fetch_subject(claims) do
      issuer = provider_config.base_url

      case handle_callback(provider, issuer, subject, claims, payload) do
        {:ok, %User{} = user, flash} ->
          conn
          |> put_flash(:info, flash)
          |> UserAuth.log_in_user(user)

        {:linked, flash} ->
          conn
          |> put_flash(:info, flash)
          |> redirect(to: payload["return_to"] || ~p"/users/settings")

        {:merge_pending, flash} ->
          conn
          |> put_flash(:info, flash)
          |> redirect(to: ~p"/users/log-in")

        {:error, flash} ->
          conn
          |> put_flash(:error, flash)
          |> redirect(to: payload["return_to"] || ~p"/users/log-in")
      end
    else
      :error ->
        conn
        |> put_flash(:error, "The requested identity provider is not configured.")
        |> redirect(to: ~p"/users/log-in")

      {:error, :unknown_provider} ->
        conn
        |> put_flash(:error, "The requested identity provider is not configured.")
        |> redirect(to: ~p"/users/log-in")

      {:error, :invalid_state} ->
        conn
        |> put_flash(
          :error,
          "The identity provider response could not be validated. Please try again."
        )
        |> redirect(to: ~p"/users/log-in")

      {:error, _reason} ->
        conn
        |> put_flash(:error, "The identity provider did not complete sign-in successfully.")
        |> redirect(to: ~p"/users/log-in")
    end
  end

  def confirm_link(conn, %{"token" => token}) do
    case Accounts.confirm_external_identity_link(token) do
      {:ok, {user, _identity}} ->
        conn
        |> put_flash(:info, "The external identity was linked and you are now signed in.")
        |> UserAuth.log_in_user(user)

      {:error, :identity_already_linked} ->
        conn
        |> put_flash(:error, "That external identity is already linked to another account.")
        |> redirect(to: ~p"/users/log-in")

      {:error, :not_found} ->
        conn
        |> put_flash(:error, "The external identity confirmation link is invalid or expired.")
        |> redirect(to: ~p"/users/log-in")

      {:error, _reason} ->
        conn
        |> put_flash(:error, "The external identity could not be linked.")
        |> redirect(to: ~p"/users/log-in")
    end
  end

  def unlink(conn, %{"provider" => provider}) do
    current_user = conn.assigns.current_scope.user

    case Accounts.unlink_external_identity(current_user, provider) do
      {:ok, _identity} ->
        conn
        |> put_flash(:info, "The external identity was unlinked.")
        |> redirect(to: ~p"/users/settings")

      {:error, :last_sign_in_method} ->
        conn
        |> put_flash(:error, "You must keep at least one sign-in method linked to your account.")
        |> redirect(to: ~p"/users/settings")

      _ ->
        conn
        |> put_flash(:error, "The external identity could not be unlinked.")
        |> redirect(to: ~p"/users/settings")
    end
  end

  defp start_authorization(conn, provider, intent, current_user, return_to) do
    redirect_uri = url(~p"/auth/#{provider}/callback")

    case OIDC.authorize_url(provider, redirect_uri) do
      {:ok, %{url: provider_url, session_params: session_params}} ->
        payload = %{
          "intent" => intent,
          "current_user_id" => current_user && current_user.id,
          "return_to" => return_to,
          "session_params" => session_params
        }

        conn
        |> put_session(session_key(provider), payload)
        |> redirect(external: provider_url)

      :error ->
        conn
        |> put_flash(:error, "The requested identity provider is not configured.")
        |> redirect(to: return_to)

      {:error, _reason} ->
        conn
        |> put_flash(:error, "The identity provider could not be reached.")
        |> redirect(to: return_to)
    end
  end

  defp handle_callback(provider, issuer, subject, claims, payload) do
    attrs = external_identity_attrs(provider, issuer, subject, claims)
    current_user_id = payload["current_user_id"]
    intent = payload["intent"]

    case Accounts.get_external_identity_by_issuer_and_subject(issuer, subject) do
      %{user: %User{} = user} = identity ->
        case intent do
          @link_intent when current_user_id != user.id ->
            {:error, "That identity is already linked to another account."}

          @link_intent ->
            {:ok, _identity} = Accounts.touch_external_identity(identity, attrs)
            {:linked, "That identity is already linked to your account."}

          _ ->
            {:ok, _identity} = Accounts.touch_external_identity(identity, attrs)
            {:ok, user, "Signed in with #{provider_label(provider)}."}
        end

      nil ->
        case intent do
          @link_intent ->
            link_identity(current_user_id, attrs, provider)

          _ ->
            sign_in_or_provision(attrs, provider)
        end
    end
  end

  defp link_identity(nil, _attrs, _provider),
    do: {:error, "Please sign in locally before linking an external identity."}

  defp link_identity(user_id, attrs, provider) do
    case Accounts.get_user(user_id) do
      %User{} = user ->
        case Accounts.link_external_identity(user, attrs) do
          {:ok, _identity} -> {:linked, "Linked #{provider_label(provider)} to your account."}
          {:error, _changeset} -> {:error, "That identity could not be linked to your account."}
        end

      _ ->
        {:error, "Please sign in locally before linking an external identity."}
    end
  end

  defp sign_in_or_provision(attrs, provider) do
    case Accounts.provision_user_from_external_identity(attrs) do
      {:ok, user, _identity} ->
        {:ok, user, "Signed in with #{provider_label(provider)}."}

      {:error, :email_not_verified} ->
        {:error,
         "The provider did not return a verified email address, so the account was not created."}

      {:error, :existing_user_requires_link} ->
        deliver_merge_confirmation(attrs, provider)

      {:error, :email_missing} ->
        {:error, "The provider did not return an email address, so the account was not created."}

      {:error, _reason} ->
        {:error, "The external identity could not be used to sign in."}
    end
  end

  defp deliver_merge_confirmation(attrs, provider) do
    email = attrs[:email] || attrs["email"]
    provider_label = provider_label(provider)

    with email when is_binary(email) <- email,
         %User{} = user <- Accounts.get_user_by_email(email),
         {:ok, _email} <-
           Accounts.deliver_external_identity_link_instructions(
             user,
             provider_label,
             attrs,
             &url(~p"/users/external-identities/confirm/#{&1}")
           ) do
      {:merge_pending,
       "A Grimoire account already uses that email address. Check your email to finish linking #{provider_label} and sign in."}
    else
      _ ->
        {:error, "The external identity could not be used to sign in."}
    end
  end

  defp external_identity_attrs(provider, issuer, subject, claims) do
    %{
      provider: provider,
      issuer: issuer,
      subject: subject,
      email: normalize_email(claims["email"]),
      email_verified: truthy?(claims["email_verified"]),
      claims: claims,
      last_used_at: DateTime.utc_now(:second)
    }
  end

  defp fetch_subject(%{"sub" => subject}) when is_binary(subject) and subject != "",
    do: {:ok, subject}

  defp fetch_subject(_claims), do: {:error, :missing_subject}

  defp pop_session_payload(conn, provider) do
    case get_session(conn, session_key(provider)) do
      %{} = payload ->
        {:ok, payload, delete_session(conn, session_key(provider))}

      _ ->
        {:error, :invalid_state}
    end
  end

  defp session_key(provider), do: "oidc:#{provider}"

  defp provider_label(provider) do
    case OIDC.fetch_provider(provider) do
      {:ok, %{label: label}} -> label
      _ -> provider
    end
  end

  defp normalize_email(email) when is_binary(email) do
    email
    |> String.trim()
    |> String.downcase()
  end

  defp normalize_email(_email), do: nil

  defp truthy?(value) when value in [true, "true", "TRUE", 1, "1"], do: true
  defp truthy?(_value), do: false
end
